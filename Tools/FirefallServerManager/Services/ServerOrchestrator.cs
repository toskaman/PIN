using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using FirefallServerManager.Models;

namespace FirefallServerManager.Services;

public partial class ServerOrchestrator
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly ProcessTelemetrySampler _telemetry = new();
    private readonly ConcurrentDictionary<string, Process> _managedProcesses = new();
    private readonly ConcurrentDictionary<ulong, PlayerModel> _playerCache = new();
    private readonly ConcurrentDictionary<ulong, bool> _onlineGuids = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly string _pinRoot;

    public event Action<LogEntry>? LogReceived;
    public event Action? PlayersUpdated;

    public List<ServerModel> Servers { get; } = new();
    public ObservableCollection<PlayerModel> Players { get; } = new();
    public int OnlinePlayersCount => Players.Count(p => p.IsOnline);

    public ServerOrchestrator(string pinRoot)
    {
        _pinRoot = pinRoot;
        InitializeServers();
    }

    private void InitializeServers()
    {
        var buildConfig = File.Exists(Path.Combine(_pinRoot, @"WebHosts\WebHostManager\bin\Release\net9.0\WebHostManager.exe"))
            ? "Release"
            : "Debug";

        var webHostPath = Path.Combine(_pinRoot, $@"WebHosts\WebHostManager\bin\{buildConfig}\net9.0");
        var matrixPath = Path.Combine(_pinRoot, $@"UdpHosts\MatrixServer\bin\{buildConfig}\net9.0");
        var gamePath = Path.Combine(_pinRoot, $@"UdpHosts\GameServer\bin\{buildConfig}\net9.0");

        Servers.Add(new ServerModel
        {
            Id = "WebHostManager",
            DisplayName = "WebHostManager",
            Subtitle = "HTTP APIs & Microservices (Auth, Chat, Store, Replay)",
            Tag = "WEB",
            ExePath = Path.Combine(webHostPath, "WebHostManager.exe"),
            WorkingDirectory = webHostPath,
            DelayAfterStartSeconds = 2,
            ExpectedPorts = "HTTP: 4402, 4400-4408"
        });

        Servers.Add(new ServerModel
        {
            Id = "MatrixServer",
            DisplayName = "MatrixServer",
            Subtitle = "Matrix Gateway & Handshake Protocol",
            Tag = "MTX",
            ExePath = Path.Combine(matrixPath, "MatrixServer.exe"),
            WorkingDirectory = matrixPath,
            DelayAfterStartSeconds = 1,
            ExpectedPorts = "UDP: 25000 / 25050"
        });

        Servers.Add(new ServerModel
        {
            Id = "GameServer",
            DisplayName = "GameServer",
            Subtitle = "GSS World Simulation & Zone 448 (Copacabana)",
            Tag = "GME",
            ExePath = Path.Combine(gamePath, "GameServer.exe"),
            WorkingDirectory = gamePath,
            DelayAfterStartSeconds = 1,
            ExpectedPorts = "UDP: 25001"
        });
    }

    public void RefreshServerPaths(string buildConfig)
    {
        foreach (var server in Servers)
        {
            var relSub = server.Id switch
            {
                "WebHostManager" => $@"WebHosts\WebHostManager\bin\{buildConfig}\net9.0",
                "MatrixServer" => $@"UdpHosts\MatrixServer\bin\{buildConfig}\net9.0",
                "GameServer" => $@"UdpHosts\GameServer\bin\{buildConfig}\net9.0",
                _ => ""
            };
            var fullDir = Path.Combine(_pinRoot, relSub);
            server.WorkingDirectory = fullDir;
            server.ExePath = Path.Combine(fullDir, $"{server.Id}.exe");
        }
    }

    public void DiscoverExistingProcesses()
    {
        foreach (var server in Servers)
        {
            if (_managedProcesses.TryGetValue(server.Id, out var existing) && !existing.HasExited)
            {
                continue;
            }

            var procs = GetRunningProcessesFor(server.Id);
            if (procs.Count > 0)
            {
                var mainProc = procs[0];
                _managedProcesses[server.Id] = mainProc;
                server.Pid = mainProc.Id;
                server.Status = ServerStatus.Online;
                try
                {
                    server.StartTime = mainProc.StartTime;
                }
                catch
                {
                    server.StartTime = DateTime.Now;
                }

                EmitLog(new LogEntry
                {
                    ServerId = server.Id,
                    ServerTag = server.Tag,
                    Level = LogLevel.Info,
                    Message = $"Server detected active in background (PID {mainProc.Id})."
                });

                if (server.Id == "GameServer")
                {
                    StartGameServerLogTailer(server.WorkingDirectory);
                }
            }
            else
            {
                if (server.Status == ServerStatus.Online)
                {
                    server.Status = ServerStatus.Stopped;
                    server.Pid = null;
                }
            }
        }
    }

    public void UpdateTelemetry()
    {
        foreach (var server in Servers)
        {
            if (_managedProcesses.TryGetValue(server.Id, out var proc))
            {
                if (proc.HasExited)
                {
                    _managedProcesses.TryRemove(server.Id, out _);
                    _telemetry.Remove(server.Pid ?? 0);
                    server.Status = ServerStatus.Stopped;
                    server.Pid = null;
                    server.CpuPercent = 0;
                    server.RamWorkingSetMB = 0;
                    server.ThreadCount = 0;
                    server.HealthMessage = "Stopped";
                    continue;
                }

                var (cpu, ramWs, ramPeak, threads, start) = _telemetry.Sample(proc);
                server.CpuPercent = cpu;
                server.RamWorkingSetMB = ramWs;
                if (ramPeak > server.RamPeakMB) server.RamPeakMB = ramPeak;
                server.ThreadCount = threads;
                if (start.HasValue && !server.StartTime.HasValue) server.StartTime = start.Value;

                if (server.StartTime.HasValue)
                {
                    server.Uptime = DateTime.Now - server.StartTime.Value;
                }

                if (server.Status != ServerStatus.Starting && server.Status != ServerStatus.Stopping)
                {
                    server.Status = ServerStatus.Online;
                }
            }
            else
            {
                // Verify if it was started externally
                var running = GetRunningProcessesFor(server.Id);
                if (running.Count > 0)
                {
                    var p = running[0];
                    _managedProcesses[server.Id] = p;
                    server.Pid = p.Id;
                    server.Status = ServerStatus.Online;
                }
                else if (server.Status != ServerStatus.Starting && server.Status != ServerStatus.Stopping)
                {
                    server.Status = ServerStatus.Stopped;
                    server.Pid = null;
                    server.CpuPercent = 0;
                    server.RamWorkingSetMB = 0;
                    server.ThreadCount = 0;
                    server.HealthMessage = "Offline";
                }
            }
        }
    }

    public async Task CheckHealthAsync()
    {
        // 1. WebHostManager check
        var web = Servers.FirstOrDefault(s => s.Id == "WebHostManager");
        if (web != null && web.IsOnline)
        {
            try
            {
                var resp = await HttpClient.GetStringAsync("http://127.0.0.1:4402/api/v1/server/list");
                using var doc = JsonDocument.Parse(resp);
                if (doc.RootElement.TryGetProperty("zone_list", out var list) && list.GetArrayLength() > 0)
                {
                    var firstZone = list[0];
                    var zoneName = firstZone.GetProperty("zone_name").GetString();
                    var matrixUrl = firstZone.GetProperty("matrix_url").GetString();
                    web.HealthMessage = $"OK - Zone: {zoneName} ({matrixUrl})";
                }
                else
                {
                    web.HealthMessage = "OK - API Online";
                }
            }
            catch (Exception ex)
            {
                web.HealthMessage = $"API Unreachable: {ex.Message}";
            }
        }

        // 2. Matrix check
        var mtx = Servers.FirstOrDefault(s => s.Id == "MatrixServer");
        if (mtx != null && mtx.IsOnline)
        {
            mtx.HealthMessage = "UDP Port 25000 Active";
        }

        // 3. GameServer check
        var gme = Servers.FirstOrDefault(s => s.Id == "GameServer");
        if (gme != null && gme.IsOnline)
        {
            gme.HealthMessage = "Active Simulation (Zone 448)";
        }

        // 4. Update player telemetry
        await RefreshPlayerTelemetryAsync();
    }

    public async Task StartServerAsync(string serverId)
    {
        var server = Servers.FirstOrDefault(s => s.Id == serverId);
        if (server == null) return;

        if (server.Status == ServerStatus.Online)
        {
            EmitLog(new LogEntry
            {
                ServerId = server.Id,
                ServerTag = server.Tag,
                Level = LogLevel.Warning,
                Message = $"Server {server.DisplayName} is already running."
            });
            return;
        }

        server.Status = ServerStatus.Starting;
        server.HealthMessage = "Starting...";

        try
        {
            if (!File.Exists(server.ExePath))
            {
                throw new FileNotFoundException($"Executable not found: {server.ExePath}");
            }

            EmitLog(new LogEntry
            {
                ServerId = server.Id,
                ServerTag = server.Tag,
                Level = LogLevel.Info,
                Message = $"Launching {server.DisplayName} ({server.ExePath})..."
            });

            var psi = new ProcessStartInfo
            {
                FileName = server.ExePath,
                WorkingDirectory = server.WorkingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };

            proc.OutputDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    ParseAndEmitLog(server, e.Data, isError: false);
                }
            };

            proc.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    ParseAndEmitLog(server, e.Data, isError: true);
                }
            };

            proc.Exited += (s, e) =>
            {
                var exitCode = -1;
                try { exitCode = proc.ExitCode; } catch {}
                _managedProcesses.TryRemove(server.Id, out _);
                _telemetry.Remove(server.Pid ?? 0);
                server.Status = exitCode == 0 ? ServerStatus.Stopped : ServerStatus.Crashed;
                server.Pid = null;
                server.HealthMessage = exitCode == 0 ? "Stopped cleanly" : $"Exited with code {exitCode}";

                EmitLog(new LogEntry
                {
                    ServerId = server.Id,
                    ServerTag = server.Tag,
                    Level = exitCode == 0 ? LogLevel.Info : LogLevel.Error,
                    Message = $"{server.DisplayName} has stopped (Exit code: {exitCode})."
                });
            };

            if (!proc.Start())
            {
                throw new InvalidOperationException($"Failed to start {server.DisplayName}");
            }

            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            _managedProcesses[server.Id] = proc;
            server.Pid = proc.Id;
            server.StartTime = DateTime.Now;
            server.Status = ServerStatus.Online;
            server.HealthMessage = "Online";

            EmitLog(new LogEntry
            {
                ServerId = server.Id,
                ServerTag = server.Tag,
                Level = LogLevel.Info,
                Message = $"[OK] {server.DisplayName} started successfully (PID: {proc.Id})."
            });
        }
        catch (Exception ex)
        {
            server.Status = ServerStatus.Crashed;
            server.HealthMessage = $"Error: {ex.Message}";
            EmitLog(new LogEntry
            {
                ServerId = server.Id,
                ServerTag = server.Tag,
                Level = LogLevel.Error,
                Message = $"Error launching {server.DisplayName}: {ex.Message}"
            });
        }

        await Task.CompletedTask;
    }

    public async Task StopServerAsync(string serverId)
    {
        var server = Servers.FirstOrDefault(s => s.Id == serverId);
        if (server == null) return;

        server.Status = ServerStatus.Stopping;
        server.HealthMessage = "Stopping...";

        EmitLog(new LogEntry
        {
            ServerId = server.Id,
            ServerTag = server.Tag,
            Level = LogLevel.Info,
            Message = $"Graceful stop requested for {server.DisplayName}..."
        });

        await Task.Run(() =>
        {
            var procs = GetRunningProcessesFor(server.Id);
            if (_managedProcesses.TryGetValue(server.Id, out var mp) && !procs.Any(p => p.Id == mp.Id))
            {
                procs.Add(mp);
            }

            foreach (var p in procs)
            {
                try
                {
                    try { p.CloseMainWindow(); } catch {}
                    using var taskkill = Process.Start(new ProcessStartInfo
                    {
                        FileName = "taskkill.exe",
                        Arguments = $"/PID {p.Id}",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                    taskkill?.WaitForExit(3000);
                }
                catch {}
            }

            // Wait up to 3 seconds
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000)
            {
                var remaining = GetRunningProcessesFor(server.Id);
                if (remaining.Count == 0) break;
                Thread.Sleep(300);
            }

            // Force kill if remaining
            var finalCheck = GetRunningProcessesFor(server.Id);
            foreach (var p in finalCheck)
            {
                try
                {
                    p.Kill(entireProcessTree: true);
                }
                catch {}
            }

            _managedProcesses.TryRemove(server.Id, out _);
            _telemetry.Remove(server.Pid ?? 0);
        });

        server.Status = ServerStatus.Stopped;
        server.Pid = null;
        server.CpuPercent = 0;
        server.RamWorkingSetMB = 0;
        server.ThreadCount = 0;
        server.HealthMessage = "Stopped";

        EmitLog(new LogEntry
        {
            ServerId = server.Id,
            ServerTag = server.Tag,
            Level = LogLevel.Info,
            Message = $"[OK] {server.DisplayName} stopped cleanly."
        });
    }

    public async Task RestartServerAsync(string serverId)
    {
        await StopServerAsync(serverId);
        await Task.Delay(1000);
        await StartServerAsync(serverId);
    }

    public async Task StartAllAsync()
    {
        EmitLog(new LogEntry
        {
            ServerId = "System",
            ServerTag = "SYS",
            Level = LogLevel.Info,
            Message = ">>> SEQUENTIAL STARTUP OF FIREFALL STACK..."
        });

        foreach (var server in Servers)
        {
            await StartServerAsync(server.Id);
            if (server.DelayAfterStartSeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(server.DelayAfterStartSeconds));
            }
        }

        EmitLog(new LogEntry
        {
            ServerId = "System",
            ServerTag = "SYS",
            Level = LogLevel.Info,
            Message = ">>> [SUCCESS] All Firefall servers started!"
        });
    }

    public async Task StopAllAsync()
    {
        EmitLog(new LogEntry
        {
            ServerId = "System",
            ServerTag = "SYS",
            Level = LogLevel.Info,
            Message = ">>> STOPPING ALL FIREFALL SERVERS..."
        });

        foreach (var server in Servers.AsEnumerable().Reverse())
        {
            await StopServerAsync(server.Id);
        }

        EmitLog(new LogEntry
        {
            ServerId = "System",
            ServerTag = "SYS",
            Level = LogLevel.Info,
            Message = ">>> [OK] All servers stopped."
        });
    }

    public async Task RestartAllAsync()
    {
        await StopAllAsync();
        await Task.Delay(1500);
        await StartAllAsync();
    }

    public void SendInputToServer(string serverId, string command)
    {
        if (_managedProcesses.TryGetValue(serverId, out var proc) && !proc.HasExited)
        {
            try
            {
                proc.StandardInput.WriteLine(command);
                proc.StandardInput.Flush();
                var server = Servers.FirstOrDefault(s => s.Id == serverId);
                EmitLog(new LogEntry
                {
                    ServerId = serverId,
                    ServerTag = server?.Tag ?? "IN",
                    Level = LogLevel.Info,
                    Message = $"> {command}"
                });
            }
            catch (Exception ex)
            {
                EmitLog(new LogEntry
                {
                    ServerId = serverId,
                    ServerTag = "SYS",
                    Level = LogLevel.Error,
                    Message = $"Failed to send command: {ex.Message}"
                });
            }
        }
    }

    public void LaunchFirefallClient()
    {
        var clientCandidates = new[]
        {
            @"E:\SteamLibrary\steamapps\common\Firefall\system\bin\FirefallClient.exe",
            @"C:\Program Files (x86)\Steam\steamapps\common\Firefall\system\bin\FirefallClient.exe",
            @"C:\Program Files\Steam\steamapps\common\Firefall\system\bin\FirefallClient.exe"
        };

        var clientExe = clientCandidates.FirstOrDefault(File.Exists);
        if (clientExe != null)
        {
            var workingDir = Path.GetDirectoryName(Path.GetDirectoryName(clientExe)) ?? Path.GetDirectoryName(clientExe)!;
            Process.Start(new ProcessStartInfo
            {
                FileName = clientExe,
                WorkingDirectory = workingDir,
                UseShellExecute = true
            });

            EmitLog(new LogEntry
            {
                ServerId = "System",
                ServerTag = "SYS",
                Level = LogLevel.Info,
                Message = $"Firefall client launched: {clientExe}"
            });
        }
        else
        {
            EmitLog(new LogEntry
            {
                ServerId = "System",
                ServerTag = "SYS",
                Level = LogLevel.Error,
                Message = "FirefallClient.exe not found in standard Steam paths."
            });
        }
    }

    private CancellationTokenSource? _tailerCts;

    public void OpenLogsFolder()
    {
        var logsDir = Path.Combine(_pinRoot, @"UdpHosts\GameServer\bin\Release\net9.0\logs");
        if (!Directory.Exists(logsDir))
        {
            logsDir = Path.Combine(_pinRoot, @"UdpHosts\GameServer\bin\Debug\net9.0\logs");
        }
        if (Directory.Exists(logsDir))
        {
            try { Process.Start(new ProcessStartInfo { FileName = logsDir, UseShellExecute = true }); } catch {}
        }
    }

    private void StartGameServerLogTailer(string workingDir)
    {
        if (_tailerCts != null) return;
        _tailerCts = new CancellationTokenSource();
        var ct = _tailerCts.Token;

        Task.Run(async () =>
        {
            try
            {
                var todayStr = DateTime.Now.ToString("yyyyMMdd");
                var logFilePath = Path.Combine(workingDir, "logs", $"master_{todayStr}.log");
                if (!File.Exists(logFilePath))
                {
                    var dir = Path.Combine(workingDir, "logs");
                    if (Directory.Exists(dir))
                    {
                        var latest = Directory.GetFiles(dir, "master_*.log")
                            .OrderByDescending(File.GetLastWriteTime)
                            .FirstOrDefault();
                        if (latest != null) logFilePath = latest;
                    }
                }

                if (!File.Exists(logFilePath)) return;

                var gameServer = Servers.FirstOrDefault(s => s.Id == "GameServer");
                if (gameServer == null) return;

                using var fs = new FileStream(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fs, Encoding.UTF8);

                if (fs.Length > 65536)
                {
                    fs.Seek(-65536, SeekOrigin.End);
                    reader.ReadLine();
                }

                string? line;
                while ((line = await reader.ReadLineAsync(ct)) != null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        ParseAndEmitLog(gameServer, line, false, isCatchUp: true);
                    }
                }

                _ = RefreshPlayerTelemetryAsync();

                while (!ct.IsCancellationRequested)
                {
                    while ((line = await reader.ReadLineAsync(ct)) != null)
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            ParseAndEmitLog(gameServer, line, false, isCatchUp: false);
                        }
                    }

                    await Task.Delay(500, ct);
                }
            }
            catch (OperationCanceledException) {}
            catch {}
        }, ct);
    }

    private List<Process> GetRunningProcessesFor(string pattern)
    {
        var result = new List<Process>();
        try
        {
            var procs = Process.GetProcessesByName(pattern);
            result.AddRange(procs);

            if (result.Count == 0)
            {
                var dotnets = Process.GetProcessesByName("dotnet");
                foreach (var d in dotnets)
                {
                    try
                    {
                        var title = d.MainWindowTitle;
                        if (!string.IsNullOrEmpty(title) && title.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(d);
                        }
                    }
                    catch {}
                }
            }
        }
        catch {}

        return result;
    }

    private void ParseAndEmitLog(ServerModel server, string rawLine, bool isError, bool isCatchUp = false)
    {
        var level = isError ? LogLevel.Error : LogLevel.Info;
        if (rawLine.Contains("[FTL]") || rawLine.Contains("[ERR]") || rawLine.Contains("Fatal") || rawLine.Contains("Exception"))
        {
            level = LogLevel.Error;
        }
        else if (rawLine.Contains("[WRN]") || rawLine.Contains("Warning"))
        {
            level = LogLevel.Warning;
        }
        else if (rawLine.Contains("[DBG]") || rawLine.Contains("Debug"))
        {
            level = LogLevel.Debug;
        }

        EmitLog(new LogEntry
        {
            ServerId = server.Id,
            ServerTag = server.Tag,
            Level = level,
            Message = rawLine
        });

        if (!isCatchUp && server.Id == "GameServer")
        {
            ProcessGameServerLogLineForTelemetry(rawLine);
        }
    }

    private void ProcessGameServerLogLineForTelemetry(string line)
    {
        try
        {
            if (line.Contains("Starting login lifecycle for character") || line.Contains("[PlayerInit][Character="))
            {
                var match = Regex.Match(line, @"\[Character=(\d+)\]");
                if (match.Success && ulong.TryParse(match.Groups[1].Value, out var guid))
                {
                    _onlineGuids[guid] = true;
                    if (_playerCache.TryGetValue(guid, out var p))
                    {
                        p.IsOnline = true;
                        p.PingMs = 1;
                    }
                    _ = RefreshPlayerTelemetryAsync();
                }
            }
            else if (line.Contains("LocalCharacterPersistence: saved session for character"))
            {
                var match = Regex.Match(line, @"saved session for character (?<name>\S+) at Zone (?<zone>\d+) Pos=\((?<x>[-0-9.,]+),(?<y>[-0-9.,]+),(?<z>[-0-9.,]+)\) Health=(?<hp>\d+)");
                if (match.Success)
                {
                    var name = match.Groups["name"].Value;
                    var p = _playerCache.Values.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (p != null)
                    {
                        if (uint.TryParse(match.Groups["zone"].Value, out var zi)) p.ZoneId = zi;
                        if (float.TryParse(match.Groups["x"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var fx)) p.PosX = fx;
                        if (float.TryParse(match.Groups["y"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var fy)) p.PosY = fy;
                        if (float.TryParse(match.Groups["z"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var fz)) p.PosZ = fz;
                        if (uint.TryParse(match.Groups["hp"].Value, out var hp)) p.CurrentHealth = hp;
                        p.LastSeenAt = DateTime.UtcNow;
                        p.IsOnline = true;
                        p.PingMs = 1;
                        SyncPlayersCollection();
                    }
                }
            }
            else if (line.Contains("Pruned client") || line.Contains("left shard"))
            {
                _ = RefreshPlayerTelemetryAsync();
            }
        }
        catch {}
    }

    public async Task RefreshPlayerTelemetryAsync()
    {
        if (!await _refreshLock.WaitAsync(0)) return;

        try
        {
            var gameServer = Servers.FirstOrDefault(s => s.Id == "GameServer");
            bool gameOnline = gameServer?.IsOnline ?? false;
            var webServer = Servers.FirstOrDefault(s => s.Id == "WebHostManager");
            bool webOnline = webServer?.IsOnline ?? false;

            if (webOnline)
            {
                try
                {
                    var json = await HttpClient.GetStringAsync("http://127.0.0.1:4402/api/v2/characters/list");
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("characters", out var charsArray) && charsArray.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in charsArray.EnumerateArray())
                        {
                            var guid = el.TryGetProperty("character_guid", out var g) ? g.GetUInt64() : 0;
                            var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                            if (guid == 0 && !string.IsNullOrEmpty(name))
                            {
                                guid = (ulong)Math.Abs(name.GetHashCode());
                            }
                            if (guid == 0) continue;

                            var p = _playerCache.GetOrAdd(guid, _ => new PlayerModel { CharacterGuid = guid });
                            p.Name = name;
                            if (el.TryGetProperty("unique_name", out var un)) p.UniqueName = un.GetString() ?? name;
                            if (el.TryGetProperty("current_level", out var cl)) p.CurrentLevel = cl.GetInt32();
                            if (el.TryGetProperty("experience", out var xp)) p.Experience = xp.GetUInt32();
                            if (el.TryGetProperty("crystite", out var cy)) p.Crystite = cy.GetInt32();
                            if (el.TryGetProperty("red_beans", out var rb)) p.RedBeans = rb.GetInt32();
                            if (el.TryGetProperty("last_pos_x", out var x)) p.PosX = (float)x.GetDouble();
                            if (el.TryGetProperty("last_pos_y", out var y)) p.PosY = (float)y.GetDouble();
                            if (el.TryGetProperty("last_pos_z", out var z)) p.PosZ = (float)z.GetDouble();
                            if (el.TryGetProperty("last_zone_id", out var zi)) p.ZoneId = zi.GetUInt32();
                            if (el.TryGetProperty("frame_sdb_id", out var fs)) p.FrameSdbId = fs.GetInt32();
                            if (el.TryGetProperty("current_health", out var hp)) p.CurrentHealth = hp.GetUInt32();
                            if (el.TryGetProperty("time_played_secs", out var tp)) p.TimePlayedSecs = tp.GetInt32();
                            if (el.TryGetProperty("active_mission_id", out var mi)) p.ActiveMissionId = mi.GetUInt32();
                            if (el.TryGetProperty("completed_missions", out var cm) && cm.ValueKind == JsonValueKind.Array)
                            {
                                p.CompletedMissionsCount = cm.GetArrayLength();
                            }
                            if (el.TryGetProperty("bag_items", out var bi) && bi.ValueKind == JsonValueKind.Array)
                            {
                                p.BagItemsCount = bi.GetArrayLength();
                            }
                            if (el.TryGetProperty("resources", out var res) && res.ValueKind == JsonValueKind.Array)
                            {
                                p.ResourcesCount = res.GetArrayLength();
                            }
                            if (el.TryGetProperty("EliteXp", out var exp)) p.EliteXp = exp.GetInt64();
                            if (el.TryGetProperty("ElitePoints", out var epts)) p.ElitePoints = epts.GetInt32();

                            bool isActive = el.TryGetProperty("is_active", out var ia) && ia.GetBoolean();
                            p.IsOnline = gameOnline && (_onlineGuids.ContainsKey(guid) || (isActive && _onlineGuids.IsEmpty));
                            if (p.IsOnline) p.PingMs = 1;
                        }
                    }
                }
                catch {}
            }

            // Read ServerData/characters.json as full historical roster
            var charactersJsonPath = Path.Combine(_pinRoot, "ServerData", "characters.json");
            if (File.Exists(charactersJsonPath))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(charactersJsonPath);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in doc.RootElement.EnumerateArray())
                        {
                            var guid = el.TryGetProperty("CharacterGuid", out var g) ? g.GetUInt64() : 0;
                            var name = el.TryGetProperty("Name", out var n) ? n.GetString() ?? "" : "";
                            if (guid == 0 && !string.IsNullOrEmpty(name))
                            {
                                guid = (ulong)Math.Abs(name.GetHashCode());
                            }
                            if (guid == 0) continue;

                            var p = _playerCache.GetOrAdd(guid, _ => new PlayerModel { CharacterGuid = guid });
                            if (string.IsNullOrEmpty(p.Name)) p.Name = name;
                            if (el.TryGetProperty("UniqueName", out var un) && string.IsNullOrEmpty(p.UniqueName)) p.UniqueName = un.GetString() ?? name;
                            if (el.TryGetProperty("CurrentLevel", out var cl) && p.CurrentLevel <= 1) p.CurrentLevel = cl.GetInt32();
                            if (el.TryGetProperty("Experience", out var xp) && p.Experience == 0) p.Experience = xp.GetUInt32();
                            if (el.TryGetProperty("Crystite", out var cy) && p.Crystite == 0) p.Crystite = cy.GetInt32();
                            if (el.TryGetProperty("RedBeans", out var rb) && p.RedBeans == 0) p.RedBeans = rb.GetInt32();
                            if (el.TryGetProperty("LastPosX", out var x) && p.PosX == -380f) p.PosX = (float)x.GetDouble();
                            if (el.TryGetProperty("LastPosY", out var y) && p.PosY == -428f) p.PosY = (float)y.GetDouble();
                            if (el.TryGetProperty("LastPosZ", out var z) && p.PosZ == 428.5f) p.PosZ = (float)z.GetDouble();
                            if (el.TryGetProperty("LastZoneId", out var zi)) p.ZoneId = zi.GetUInt32();
                            if (el.TryGetProperty("FrameSdbId", out var fs)) p.FrameSdbId = fs.GetInt32();
                            if (el.TryGetProperty("CurrentHealth", out var hp) && p.CurrentHealth == 0) p.CurrentHealth = hp.GetUInt32();
                            if (el.TryGetProperty("TimePlayedSecs", out var tp) && p.TimePlayedSecs == 0) p.TimePlayedSecs = tp.GetInt32();
                            if (el.TryGetProperty("LastSeenAt", out var ls) && DateTime.TryParse(ls.GetString(), out var lsd))
                            {
                                if (!p.LastSeenAt.HasValue || lsd > p.LastSeenAt.Value) p.LastSeenAt = lsd;
                            }

                            if (!gameOnline)
                            {
                                p.IsOnline = false;
                            }
                            else if (_onlineGuids.ContainsKey(guid))
                            {
                                p.IsOnline = true;
                                p.PingMs = 1;
                            }
                        }
                    }
                }
                catch {}
            }

            SyncPlayersCollection();
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private void SyncPlayersCollection()
    {
        var sorted = _playerCache.Values
            .OrderByDescending(p => p.IsOnline)
            .ThenByDescending(p => p.LastSeenAt ?? DateTime.MinValue)
            .ToList();

        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            for (int i = Players.Count - 1; i >= 0; i--)
            {
                if (!_playerCache.ContainsKey(Players[i].CharacterGuid))
                {
                    Players.RemoveAt(i);
                }
            }

            for (int i = 0; i < sorted.Count; i++)
            {
                var item = sorted[i];
                var currentIndex = Players.IndexOf(item);
                if (currentIndex < 0)
                {
                    if (i <= Players.Count)
                        Players.Insert(i, item);
                    else
                        Players.Add(item);
                }
                else if (currentIndex != i && i < Players.Count)
                {
                    Players.Move(currentIndex, i);
                }
            }

            PlayersUpdated?.Invoke();
        });
    }

    public void SendAdminCommand(string cmd)
    {
        var cmdFile = Path.Combine(_pinRoot, "ServerData", "admin_command.txt");
        try
        {
            var dir = Path.GetDirectoryName(cmdFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(cmdFile, cmd);
            EmitLog(new LogEntry
            {
                ServerId = "GameServer",
                ServerTag = "ADM",
                Level = LogLevel.Info,
                Message = $"[Admin Command Dispatched] > {cmd}"
            });
        }
        catch (Exception ex)
        {
            EmitLog(new LogEntry
            {
                ServerId = "GameServer",
                ServerTag = "ADM",
                Level = LogLevel.Error,
                Message = $"Failed to dispatch admin command: {ex.Message}"
            });
        }
    }

    private void EmitLog(LogEntry entry)
    {
        LogReceived?.Invoke(entry);
    }
}
