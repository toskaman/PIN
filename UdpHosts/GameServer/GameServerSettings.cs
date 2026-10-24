using System;
using Aero.Protocol;
using Serilog.Core;
using Serilog.Events;

namespace GameServer;

/// <summary>
///     Holds the settings for the server`
/// </summary>
public class GameServerSettings
{
    [Flags]
    public enum LogOutput
    {
        None = 0,
        Console = 1,
        Seq = 2,
        File = 4,
    }

    /// <summary>
    ///     The log level to use for the logger. Any messages below this level won't be printed to console.
    /// </summary>
    public LogEventLevel? LogLevel { get; set; } = LogEventLevel.Debug;

    /// <summary>
    ///     Comma separated list of log outputs to use: Console, Files, Seq
    /// </summary>
    public LogOutput LogOutputs { get; set; } = LogOutput.Console;

    public LoggingLevelSwitch LevelSwitch { get; set; } = new();

    /// <summary>
    ///    UDP port the game server should be listening on
    /// </summary>
    public ushort Port { get; set; } = 25001;

    /// <summary>
    ///    Firefall client version this server instance serves. Used to resolve the network protocol.
    /// </summary>
    public string ClientVersion { get; set; } = "1962";

    /// <summary>
    ///    Firefall client environment this server instance serves. Used to resolve the network protocol.
    /// </summary>
    public string ClientEnvironment { get; set; } = "production";

    /// <summary>
    ///    Firefall client branch this server instance serves. Used to resolve the network protocol.
    /// </summary>
    public string ClientBranch { get; set; } = "prod";

    /// <summary>
    ///    GSS protocol version resolved from <see cref="ClientVersion" />, <see cref="ClientBranch" />, and <see cref="ClientEnvironment" /> at startup
    /// </summary>
    public GssVersion GssProtocolVersion { get; set; } = GssVersion.V67;

    /// <summary>
    ///    Matrix protocol version resolved from <see cref="ClientVersion" />, <see cref="ClientBranch" />, and <see cref="ClientEnvironment" /> at startup
    /// </summary>
    public MatrixVersion MatrixProtocolVersion { get; set; } = MatrixVersion.V26;

    /// <summary>
    ///    Address to use to connect to RIN.InternalAPI for GRPC. If the connection fails, GRPC will not be used.
    /// </summary>
    public string GrpcChannelAddress { get; set; } = "http://localhost:5201";

    /// <summary>
    ///    File path to "clientdb.sd2" located in the "db" folder of the Firefall installation
    /// </summary>
    public string StaticDBPath { get; set; } = @"C:\Program Files\Steam\steamapps\common\Firefall\system\db\clientdb.sd2";

    /// <summary>
    ///    Directory path to the "maps" folder of the Firefall installation
    /// </summary>
    public string MapsPath { get; set; } = @"C:\Program Files\Steam\steamapps\common\Firefall\system\maps";

    /// <summary>
    ///    Directory path to the "assetdb" folder of the Firefall installation
    /// </summary>
    public string AssetDBPath { get; set; } = @"C:\Program Files\Steam\steamapps\common\Firefall\system\assetdb";

    /// <summary>
    ///    Directory path for collision cache files (.bincache, .rbcache). The cache can be pregenerated with the CollisionGenerator tool.
    /// </summary>
    public string CachePath { get; set; } = string.Empty;

    /// <summary>
    ///    ZoneId to load
    /// </summary>
    public uint ZoneId { get; set; } = 448;

    /// <summary>
    ///    Enable loading zone collision data
    /// </summary>
    public bool LoadMapsCollision { get; set; }

    /// <summary>
    ///    Enable loading entities on zone startup
    /// </summary>
    public bool LoadZoneEntities { get; set; } = true;

    /// <summary>
    ///    Force reload zone from source files, bypassing cache.
    /// </summary>
    public bool ForceReloadZone { get; set; }

    /// <summary>
    ///    Batch multiple outgoing game messages into a single packet (up to the MTU budget).
    /// </summary>
    public bool BatchOutgoingPackets { get; set; } = true;

    /// <summary>
    ///    PIN RECONSTRUCTION AUDIT FIX (M-13): SQL Node Number used in snowflake-style server ID
    ///    generation. Corresponds to the database node assigned to this server instance.
    ///    Range: 0-1023 (10 bits). Default: 1 (single-server setup).
    ///    Reference: https://gist.github.com/SilentCLD/881839a9f45578f1618db012fc789a71
    /// </summary>
    public ushort SqlNodeNumber { get; set; } = 1;

    /// <summary>
    ///    Release gate 2026-09-28: host one shard per zone (and one per party for instance zones) instead of
    ///    switching the single shard's zone for everybody. Disable only to fall back to the legacy single-shard mode.
    /// </summary>
    public bool MultiShardZones { get; set; } = true;

    /// <summary>
    ///    Create the open-world shards (New Eden, Sertao, Devil's Tusk) at startup so zone changes need no load.
    /// </summary>
    public bool PreloadOpenWorldZones { get; set; } = true;

    /// <summary>
    ///    An instance shard (dungeon/raid) with no player for this long is stopped and released.
    /// </summary>
    public int InstanceIdleTimeoutSeconds { get; set; } = 120;

    /// <summary>
    ///    Round 6 (release security): character names allowed to run admin commands from the Admin chat channel
    ///    (createitem, teleport, spawn...).
    /// </summary>
    public string[] AdminCharacterNames { get; set; } = [];

    /// <summary>
    ///    Release 2026-10-03: account UIDs (the "Uid" field of ServerData/accounts.json) allowed to run admin commands.
    ///    In strict account mode this is the only accepted grant: character names can be chosen by any player.
    /// </summary>
    public string[] AdminAccountUids { get; set; } = [];

    /// <summary>Release 2026-10-03: maximum simultaneous UDP sessions on this game server.</summary>
    public int MaxClients { get; set; } = 1000;

    /// <summary>Release 2026-10-03: maximum simultaneous UDP sessions from one IP address (players behind one NAT).</summary>
    public int MaxSessionsPerAddress { get; set; } = 16;

    /// <summary>Release 2026-10-03: maximum sessions that have not completed the Matrix Login yet.</summary>
    public int MaxPendingSessions { get; set; } = 128;

    /// <summary>Release 2026-10-03: a session without Login is evicted after this many seconds of silence.</summary>
    public int PendingSessionTimeoutSeconds { get; set; } = 15;

    /// <summary>
    ///    Development convenience: every character may run admin chat commands. Must stay false on a public server.
    /// </summary>
    public bool AdminCommandsForEveryone { get; set; }

    /// <summary>
    ///    Enable the local admin_command.txt test bridge. Disabled by default for release servers.
    /// </summary>
    public bool EnableLocalAdminCommandBridge { get; set; }

    /// <summary>
    ///    TestDrive (2026-10-03): start the loopback hub that drives the real client in tandem with this server
    ///    (see Docs/TESTDRIVE.md). Development/test only - keep false on a public server. Environment variable
    ///    PIN_TESTDRIVE_ENABLE=1 overrides it for a test run without editing App.config.
    /// </summary>
    public bool EnableTestDrive { get; set; }

    /// <summary>TestDrive hub TCP port (PIN_TESTDRIVE_PORT overrides).</summary>
    public int TestDrivePort { get; set; } = 4499;

    /// <summary>TestDrive shared secret; empty = random per run, written to %TEMP%\pin_testdrive_hub.json (PIN_TESTDRIVE_TOKEN overrides).</summary>
    public string TestDriveToken { get; set; } = string.Empty;

    /// <summary>TestDrive bind address; loopback by default (PIN_TESTDRIVE_BIND overrides).</summary>
    public string TestDriveBindAddress { get; set; } = "127.0.0.1";

    /// <summary>Record every client/server protocol message into the TestDrive timeline (PIN_TESTDRIVE_WIRETAP overrides).</summary>
    public bool TestDriveWireTap { get; set; } = true;

    /// <summary>Wire tap detail: 0 names only, 1 message fields, 2 view/controller deltas too.</summary>
    public int TestDriveWireDetail { get; set; } = 1;

    /// <summary>Copy of these settings for a shard that hosts <paramref name="zoneId"/>.</summary>
    public GameServerSettings CloneForZone(uint zoneId)
    {
        var copy = (GameServerSettings)MemberwiseClone();
        copy.ZoneId = zoneId;
        return copy;
    }
}
