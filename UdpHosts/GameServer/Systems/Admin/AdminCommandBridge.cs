#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using GameServer.Data;
using Serilog;

namespace GameServer.Systems.Admin;

public static class AdminCommandBridge
{
    private static readonly ILogger Logger = Log.ForContext(typeof(AdminCommandBridge));
    private static FileSystemWatcher? _watcher;
    private static Shard? _shard;
    private static ConcurrentDictionary<uint, INetworkPlayer>? _clientMap;
    private static readonly object _lock = new();

    public static void StartWatching(Shard shard, ConcurrentDictionary<uint, INetworkPlayer> clientMap)
    {
        _shard = shard;
        _clientMap = clientMap;

        var path = LocalCharacterPersistence.FindStoragePath();
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return;
        }

        var cmdFile = Path.Combine(directory, "admin_command.txt");
        try
        {
            _watcher?.Dispose();
            _watcher = new FileSystemWatcher(directory, "admin_command.txt")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
            };

            _watcher.Changed += (_, _) => ProcessCommandFile(cmdFile);
            _watcher.Created += (_, _) => ProcessCommandFile(cmdFile);
            _watcher.EnableRaisingEvents = true;

            Logger.Information("AdminCommandBridge: Watching {Path} for live test commands", cmdFile);

            if (File.Exists(cmdFile))
            {
                ProcessCommandFile(cmdFile);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "AdminCommandBridge: Failed to start watching {Path}", cmdFile);
        }
    }

    public static void StopWatching()
    {
        try
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "AdminCommandBridge: Error stopping watcher");
        }
    }

    public static void ProcessCommandFile(string cmdFile)
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(cmdFile))
                {
                    return;
                }

                System.Threading.Thread.Sleep(50);
                var content = File.ReadAllText(cmdFile).Trim();
                if (string.IsNullOrWhiteSpace(content))
                {
                    return;
                }

                try
                {
                    File.Delete(cmdFile);
                }
                catch
                {
                    File.WriteAllText(cmdFile, string.Empty);
                }

                var player = _clientMap?.Values.OfType<INetworkPlayer>().FirstOrDefault(p => p.CharacterEntity != null);
                if (player == null)
                {
                    Logger.Warning("AdminCommandBridge: Received command '{Command}' but no active player character connected.", content);
                    WriteResult(cmdFile, "ERROR: No active player character connected.");
                    return;
                }

                Logger.Information("AdminCommandBridge: Executing live command '{Command}' for player {PlayerId}", content, player.PlayerId);

                var lower = content.ToLowerInvariant().Trim();
                string result = "OK";

                if (lower == "screenshot" || lower.StartsWith("screenshot "))
                {
                    player.SendConsoleCommand("screenshot");
                    result = "OK: screenshot requested";
                }
                else if (lower.StartsWith("cmd "))
                {
                    var clientCmd = content[4..].Trim();
                    player.SendConsoleCommand(clientCmd);
                    result = $"OK: sent client command '{clientCmd}'";
                }
                else
                {
                    // Multi-shard: run the command on the shard the player actually lives in.
                    var targetShard = player.AssignedShard ?? (IShard?)_shard;
                    targetShard?.Admin.ExecuteCommand(content, player);
                    result = $"OK: executed '{content}'";
                }

                WriteResult(cmdFile, result);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "AdminCommandBridge: Failed to process command file");
                WriteResult(cmdFile, $"ERROR: {ex.Message}");
            }
        }
    }

    private static void WriteResult(string cmdFile, string result)
    {
        try
        {
            var dir = Path.GetDirectoryName(cmdFile);
            if (!string.IsNullOrEmpty(dir))
            {
                var resFile = Path.Combine(dir, "admin_response.txt");
                File.WriteAllText(resFile, $"{DateTime.UtcNow:O} | {result}\n");
            }
        }
        catch { }
    }
}
