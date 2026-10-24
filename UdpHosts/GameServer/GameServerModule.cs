using System;
using System.Configuration;
using System.IO;
using System.Linq;
using Aero.Protocol;
using Autofac;
using GameServer.Logging;
using GameServer.StaticDB;
using Serilog;
using Serilog.Events;
using Shared.Common;
using SDB = FauFau.Formats.StaticDB;

namespace GameServer;

public class GameServerModule : Module
{
    protected override void Load(ContainerBuilder builder)
    {
        RegisterTypes(builder);
        RegisterInstances(builder);

        base.Load(builder);
    }

    private static void RegisterTypes(ContainerBuilder builder)
    {
        builder.RegisterType<GameServerSettings>().SingleInstance();
        builder.RegisterType<GameServer>();
    }

    private static void RegisterInstances(ContainerBuilder builder)
    {
        builder.Register(ctx =>
        {
            var settings = new GameServerSettings();

            if (ConfigurationManager.AppSettings["Port"] != null)
            {
                settings.Port = ushort.Parse(ConfigurationManager.AppSettings["Port"]);
            }

            if (ConfigurationManager.AppSettings["ClientVersion"] != null)
            {
                settings.ClientVersion = ConfigurationManager.AppSettings["ClientVersion"];
            }

            if (ConfigurationManager.AppSettings["ClientEnvironment"] != null)
            {
                settings.ClientEnvironment = ConfigurationManager.AppSettings["ClientEnvironment"];
            }

            if (ConfigurationManager.AppSettings["ClientBranch"] != null)
            {
                settings.ClientBranch = ConfigurationManager.AppSettings["ClientBranch"];
            }

            if (ConfigurationManager.AppSettings["serilog:minimum-level"] != null)
            {
                if (Enum.TryParse(ConfigurationManager.AppSettings["serilog:minimum-level"], out LogEventLevel result))
                {
                    settings.LogLevel = result;
                }
            }

            // PIN_LOG_LEVEL overrides the configured level without editing App.config (e.g. Information for long test
            // runs: Debug writes every aptitude command synchronously to the console, ~850 MB per release run, and
            // stalls the shard ticks long enough for clients to show "CONNECTION PROBLEMS").
            if (Enum.TryParse(Environment.GetEnvironmentVariable("PIN_LOG_LEVEL"), true, out LogEventLevel envLevel))
            {
                settings.LogLevel = envLevel;
            }

            var logOutputs = ConfigurationManager.AppSettings["serilog:write-to"];
            if (logOutputs != null)
            {
                if (Enum.TryParse(logOutputs, true, out GameServerSettings.LogOutput outputs))
                {
                    settings.LogOutputs = outputs;
                }
            }

            if (ConfigurationManager.AppSettings["GrpcChannelAddress"] != null)
            {
                settings.GrpcChannelAddress = ConfigurationManager.AppSettings["GrpcChannelAddress"];
            }

            if (ConfigurationManager.AppSettings["StaticDBPath"] != null)
            {
                settings.StaticDBPath = ConfigurationManager.AppSettings["StaticDBPath"];
            }

            if (ConfigurationManager.AppSettings["ZoneId"] != null)
            {
                settings.ZoneId = uint.Parse(ConfigurationManager.AppSettings["ZoneId"]);
            }

            if (ConfigurationManager.AppSettings["MapsPath"] != null)
            {
                settings.MapsPath = ConfigurationManager.AppSettings["MapsPath"];

                if (ConfigurationManager.AppSettings["LoadMapsCollision"] != null)
                {
                    if (bool.TryParse(ConfigurationManager.AppSettings["LoadMapsCollision"], out bool value))
                    {
                        settings.LoadMapsCollision = value;
                    }
                    else
                    {
                        Log.Error($"Cannot parse LoadMapsCollision setting value");
                    }
                }
            }

            if (ConfigurationManager.AppSettings["LoadZoneEntities"] != null)
            {
                if (bool.TryParse(ConfigurationManager.AppSettings["LoadZoneEntities"], out bool value))
                {
                    settings.LoadZoneEntities = value;
                }
                else
                {
                    Log.Error($"Cannot parse LoadZoneEntities setting value");
                }
            }

            if (ConfigurationManager.AppSettings["AssetDBPath"] != null)
            {
                settings.AssetDBPath = ConfigurationManager.AppSettings["AssetDBPath"];
            }

            if (ConfigurationManager.AppSettings["CachePath"] != null)
            {
                settings.CachePath = ConfigurationManager.AppSettings["CachePath"];
            }

            if (ConfigurationManager.AppSettings["ForceReloadZone"] != null)
            {
                if (bool.TryParse(ConfigurationManager.AppSettings["ForceReloadZone"], out bool forceReload))
                {
                    settings.ForceReloadZone = forceReload;
                }
            }

            if (ConfigurationManager.AppSettings["BatchOutgoingPackets"] != null)
            {
                if (bool.TryParse(ConfigurationManager.AppSettings["BatchOutgoingPackets"], out bool batchOutgoingPackets))
                {
                    settings.BatchOutgoingPackets = batchOutgoingPackets;
                }
                else
                {
                    Log.Error($"Cannot parse BatchOutgoingPackets setting value");
                }
            }

            if (ConfigurationManager.AppSettings["AdminCharacterNames"] is { } adminNames)
            {
                settings.AdminCharacterNames = adminNames.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }

            if (ConfigurationManager.AppSettings["AdminAccountUids"] is { } adminUids)
            {
                settings.AdminAccountUids = adminUids.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }

            if (int.TryParse(ConfigurationManager.AppSettings["MaxClients"], out int maxClients) && maxClients > 0)
            {
                settings.MaxClients = maxClients;
            }

            if (int.TryParse(ConfigurationManager.AppSettings["MaxSessionsPerAddress"], out int maxPerAddress) && maxPerAddress > 0)
            {
                settings.MaxSessionsPerAddress = maxPerAddress;
            }

            if (int.TryParse(ConfigurationManager.AppSettings["MaxPendingSessions"], out int maxPending) && maxPending > 0)
            {
                settings.MaxPendingSessions = maxPending;
            }

            if (int.TryParse(ConfigurationManager.AppSettings["PendingSessionTimeoutSeconds"], out int pendingTimeout) && pendingTimeout > 0)
            {
                settings.PendingSessionTimeoutSeconds = pendingTimeout;
            }

            if (bool.TryParse(ConfigurationManager.AppSettings["AdminCommandsForEveryone"], out bool adminForEveryone))
            {
                settings.AdminCommandsForEveryone = adminForEveryone;
            }

            if (bool.TryParse(ConfigurationManager.AppSettings["EnableLocalAdminCommandBridge"], out bool enableLocalAdminCommandBridge))
            {
                settings.EnableLocalAdminCommandBridge = enableLocalAdminCommandBridge;
            }

            if (bool.TryParse(ConfigurationManager.AppSettings["EnableTestDrive"], out bool enableTestDrive))
            {
                settings.EnableTestDrive = enableTestDrive;
            }

            if (int.TryParse(ConfigurationManager.AppSettings["TestDrivePort"], out int testDrivePort) && testDrivePort > 0)
            {
                settings.TestDrivePort = testDrivePort;
            }

            if (ConfigurationManager.AppSettings["TestDriveToken"] is { } testDriveToken)
            {
                settings.TestDriveToken = testDriveToken;
            }

            if (ConfigurationManager.AppSettings["TestDriveBindAddress"] is { Length: > 0 } testDriveBind)
            {
                settings.TestDriveBindAddress = testDriveBind;
            }

            if (bool.TryParse(ConfigurationManager.AppSettings["TestDriveWireTap"], out bool testDriveWireTap))
            {
                settings.TestDriveWireTap = testDriveWireTap;
            }

            if (int.TryParse(ConfigurationManager.AppSettings["TestDriveWireDetail"], out int testDriveWireDetail))
            {
                settings.TestDriveWireDetail = testDriveWireDetail;
            }

            if (!File.Exists(settings.StaticDBPath))
            {
                string[] candidateBases =
                [
                    @"E:\SteamLibrary\steamapps\common\Firefall",
                    @"D:\SteamLibrary\steamapps\common\Firefall",
                    @"C:\SteamLibrary\steamapps\common\Firefall",
                    @"C:\Program Files (x86)\Steam\steamapps\common\Firefall",
                    @"C:\Program Files\Steam\steamapps\common\Firefall"
                ];

                foreach (var basePath in candidateBases)
                {
                    var testSdb = Path.Combine(basePath, "system", "db", "clientdb.sd2");
                    if (File.Exists(testSdb))
                    {
                        Log.Information("Auto-detected Firefall installation at {BasePath}", basePath);
                        settings.StaticDBPath = testSdb;
                        if (!Directory.Exists(settings.MapsPath))
                        {
                            settings.MapsPath = Path.Combine(basePath, "system", "maps");
                        }

                        if (!Directory.Exists(settings.AssetDBPath))
                        {
                            settings.AssetDBPath = Path.Combine(basePath, "system", "assetdb");
                        }

                        break;
                    }
                }
            }

            ResolveProtocolVersions(settings);

            return settings;
        })
        .As<GameServerSettings>().SingleInstance();

        builder.Register(ctx =>
        {
            var settings = ctx.Resolve<GameServerSettings>();
            var initialLevel = settings.LogLevel ?? LogEventLevel.Debug;
            settings.LevelSwitch.MinimumLevel = initialLevel;
            var appSettings = ConfigurationManager.AppSettings;

            var loggerConfig = new LoggerConfiguration()
                .ReadFrom.AppSettings()
                .Enrich.FromLogContext()
                .Enrich.With<LogSystemEnricher>();

            if (settings.LogOutputs.HasFlag(GameServerSettings.LogOutput.Console))
            {
                var minLevelConsole = initialLevel;
                if (Enum.TryParse(appSettings["serilog:write-to:Console.restrictedToMinimumLevel"], out LogEventLevel result))
                {
                    minLevelConsole = result;
                }

                loggerConfig = loggerConfig.WriteTo.Console(theme: SerilogTheme.Custom, restrictedToMinimumLevel: minLevelConsole);
            }

            if (settings.LogOutputs.HasFlag(GameServerSettings.LogOutput.Seq))
            {
                var minLevelSeq = initialLevel;
                if (Enum.TryParse(appSettings["serilog:write-to:Seq.restrictedToMinimumLevel"],
                                  out LogEventLevel result))
                {
                    minLevelSeq = result;
                }

                var seqUrl = appSettings["serilog:write-to:Seq.serverUrl"] ?? "http://localhost:5341";
                loggerConfig = loggerConfig
                    .Enrich.With(new EntityIdEnricher())
                    .WriteTo.Seq(seqUrl, controlLevelSwitch: settings.LevelSwitch, restrictedToMinimumLevel: minLevelSeq);
            }

            if (settings.LogOutputs.HasFlag(GameServerSettings.LogOutput.File))
            {
                var minLevelFile = initialLevel;
                if (Enum.TryParse(appSettings["serilog:write-to:File.restrictedToMinimumLevel"], out LogEventLevel result))
                {
                    minLevelFile = result;
                }

                string LogTemplate(bool withSystem)
                    => $"[{{Timestamp:HH:mm:ss.fff}}] [{{Level:u3}}] {(withSystem ? "[{System}] " : string.Empty)}{{Message:lj}}{{NewLine}}{{Exception}}";

                loggerConfig = loggerConfig
                    .WriteTo.File(
                        "logs/master_.log",
                        outputTemplate: LogTemplate(true),
                        rollingInterval: RollingInterval.Day,
                        rollOnFileSizeLimit: true,
 retainedFileCountLimit: null,
 retainedFileTimeLimit: System.TimeSpan.FromDays(30) /* RGPD: logs hold IP addresses; keep 30 days */,
                        restrictedToMinimumLevel: minLevelFile)
                    .WriteTo.Map(
                        "System",
                        "General",
                        (system, wt) => wt.File(
                            $"logs/systems/{system}_.log",
                            outputTemplate: LogTemplate(false),
                            rollingInterval: RollingInterval.Day,
                            rollOnFileSizeLimit: true,
 retainedFileCountLimit: null,
 retainedFileTimeLimit: System.TimeSpan.FromDays(30) /* RGPD: logs hold IP addresses; keep 30 days */,
                            restrictedToMinimumLevel: minLevelFile));
            }

            const string SystemLevelPrefix = "serilog:system-level:";

            foreach (string key in appSettings.AllKeys)
            {
                if (key == null || !key.StartsWith(SystemLevelPrefix, StringComparison.InvariantCulture))
                {
                    continue;
                }

                var systemName = key[SystemLevelPrefix.Length..];
                var levelStr   = appSettings[key];
                if (!Enum.TryParse<LogEventLevel>(levelStr, out var systemLevel))
                {
                    continue;
                }

                loggerConfig = loggerConfig.Filter.ByExcluding(logEvent =>
                {
                    if (!logEvent.Properties.TryGetValue("System", out var val) ||
                        val is not ScalarValue { Value: string system })
                    {
                        return false;
                    }

                    return system == systemName && logEvent.Level < systemLevel;
                });
            }

            var logger = loggerConfig.CreateLogger();
            Log.Logger = logger;

            return logger;
        })
        .As<ILogger>().SingleInstance();

        builder.Register(ctx =>
        {
            var settings = ctx.Resolve<GameServerSettings>();

            Log.ForContext<SDBInterface>().Information("Opening SDB from {StaticDBPath}", settings.StaticDBPath);
            var sdb = new SDB();
            sdb.Read(settings.StaticDBPath);

            return sdb;
        })
        .As<SDB>().ExternallyOwned();
    }

    /// <summary>
    ///     Resolve the configured <see cref="GameServerSettings.ClientEnvironment" />,
    ///     <see cref="GameServerSettings.ClientBranch" /> and <see cref="GameServerSettings.ClientVersion" />
    ///     to the GSS/matrix protocol versions this server instance should speak.
    /// </summary>
    private static void ResolveProtocolVersions(GameServerSettings settings)
    {
        var environment = settings.ClientEnvironment.Trim();
        var branch = settings.ClientBranch.Trim();
        var clientVersion = settings.ClientVersion.Trim();

        var versionMatches = Patches.All
            .Where(p => string.Equals(p.Version, clientVersion, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.Version, $"{clientVersion}.0", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Patches.PatchInfo? patch = null;
        foreach (var p in versionMatches)
        {
            if (string.Equals(p.Environment, environment, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(p.Branch, branch, StringComparison.OrdinalIgnoreCase))
            {
                patch = p;
                break;
            }
        }

        if (patch == null)
        {
            if (versionMatches.Count > 0)
            {
                var where = string.Join(", ", versionMatches
                    .Select(p => $"{p.Environment}/{p.Branch}")
                    .Distinct()
                    .OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
                throw new InvalidOperationException($"ClientVersion '{clientVersion}' was not found in environment '{environment}', branch '{branch}'. It exists in: {where}");
            }

            throw new InvalidOperationException($"Unknown ClientVersion '{clientVersion}' in environment '{environment}', branch '{branch}'. {KnownVersionsHint(environment, branch)}");
        }

        var info = patch.Value;
        if (!ProtocolVersions.TryGetGssVersion(info.GssProtocolVersion, out var gssVersion) ||
            !ProtocolVersions.TryGetMatrixVersion(info.MatrixProtocolVersion, out var matrixVersion))
        {
            throw new InvalidOperationException($"ClientVersion '{clientVersion}' maps to unknown protocol versions (GSS raw {info.GssProtocolVersion}, Matrix raw {info.MatrixProtocolVersion})");
        }

        settings.GssProtocolVersion = gssVersion;
        settings.MatrixProtocolVersion = matrixVersion;
    }

    /// <summary>
    ///     Build the "known versions" part of the unknown-version error: the latest versions of the
    ///     configured environment/branch, or the available environment/branch combinations when the
    ///     configured combination itself is unknown.
    /// </summary>
    private static string KnownVersionsHint(string environment, string branch)
    {
        var versions = Patches.All
            .Where(p => string.Equals(p.Environment, environment, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(p.Branch, branch, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Version)
            .Distinct()
            .ToList();

        if (versions.Count == 0)
        {
            var combos = string.Join(", ", Patches.All
                .GroupBy(p => $"{p.Environment}/{p.Branch}")
                .Select(g => g.Key)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
            return $"Environment '{environment}', branch '{branch}' is unknown. Known combinations: {combos}";
        }

        return $"Known versions include: {string.Join(", ", versions.TakeLast(10))}";
    }
}
