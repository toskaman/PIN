using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using GameServer.Controllers;
using GameServer.Data;
using GameServer.GRPC;
using GameServer.StaticDB;
using GameServer.Test;
using Serilog;
using Shared.Udp;
using GameServer.Systems.Admin;
using SDB = FauFau.Formats.StaticDB;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace GameServer;

internal class GameServer : PacketServer
{
    private const double _gameTickRate = 1.0 / 60.0;

    private readonly ConcurrentDictionary<uint, INetworkPlayer> _clientMap;

    // Release 2026-10-03: last datagram received per socket (NetLastActive also moves on sends, so it cannot
    // detect a silent spoofed session) and a gate that serialises session admission.
    private readonly ConcurrentDictionary<uint, DateTime> _lastReceived = new();
    private readonly object _admissionGate = new();
    private long _rejectedEndpointPackets;

    private readonly ulong _serverId;
    private readonly GameServerSettings  _settings;

    private IShard _shard;
    private Systems.World.ShardHost _host;
    private bool _isReady;

    public static readonly ActivitySource ActivitySource = new("GameServer");
    public static readonly Meter Meter = new("GameServer");
    public static readonly Counter<long> PacketCounter = Meter.CreateCounter<long>("packets_received", description: "Number of packets received");
    public static readonly Histogram<double> PacketLatency = Meter.CreateHistogram<double>("packet_latency_ms", description: "Latency of packet handling in ms");

    private TracerProvider _tracerProvider;
    private MeterProvider _meterProvider;

    public GameServer(GameServerSettings serverSettings,
                      ILogger logger,
                      SDB sdb)
        : base(serverSettings.Port, logger)
    {
        _clientMap = new ConcurrentDictionary<uint, INetworkPlayer>();

        _serverId = GenerateServerId(serverSettings.SqlNodeNumber);

        _settings = serverSettings;

        Logger.Information("Serving client {Environment}/{Branch} version {ClientVersion}: GSS protocol {GssVersion}, Matrix protocol {MatrixVersion}", serverSettings.ClientEnvironment, serverSettings.ClientBranch, serverSettings.ClientVersion, serverSettings.GssProtocolVersion, serverSettings.MatrixProtocolVersion);

        Logger.ForContext<SDBInterface>().Information("Reading from SDB");
        SDBInterface.Init(sdb);

        Logger.ForContext<SDBInterface>().Information("Reading custom data");
        CustomDBInterface.Init();

        Logger.ForContext(typeof(GRPCService)).Information("Initializing GRPC");
        GRPCService.Init(serverSettings.GrpcChannelAddress);

        _tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource("GameServer")
            .AddConsoleExporter()
            .Build();

        _meterProvider = Sdk.CreateMeterProviderBuilder()
            .AddMeter("GameServer")
            .AddPrometheusHttpListener()
            .Build();
    }

    protected override void Startup(CancellationToken ct)
    {
        DataUtils.Init();
        Factory.Init();

        _shard = CreateShard(_settings.ZoneId, 0);
        _shard.Run(ct);

        // Release gate 2026-09-28: one shard per zone / per party instance (see ShardHost).
        if (_settings.MultiShardZones)
        {
            _host = new Systems.World.ShardHost(CreateShard, Logger, runShards: true, hostToken: ct);
            ((Shard)_shard).Host = _host;
            _host.Register(_shard);
            if (_settings.PreloadOpenWorldZones)
            {
                _host.PreloadOpenWorld();
            }

            _ = ReleaseIdleInstancesAsync(ct);
        }

        LocalCharacterPersistence.StartWatching(characterGuid =>
        {
            Logger.Information("GameServer: Character update notification received for Guid {Guid}", characterGuid);
            foreach (var client in _clientMap.Values)
            {
                if (client is INetworkPlayer player)
                {
                    if (characterGuid == 0 ||
                        player.CharacterId == characterGuid ||
                        (player.CharacterId & 0xffffffffffffff00ul) == (characterGuid & 0xffffffffffffff00ul) ||
                        (player is NetworkPlayer np && np.PlayerId == characterGuid))
                    {
                        Logger.Information("GameServer: Reloading visuals for player {CharId} (guid match with {UpdatedGuid})", player.CharacterId, characterGuid);
                        player.ReloadVisualsFromPersistence();
                    }
                }
            }
        });
        ct.Register(LocalCharacterPersistence.StopWatching);

        if (_settings.EnableLocalAdminCommandBridge)
        {
            AdminCommandBridge.StartWatching((Shard)_shard, _clientMap);
            ct.Register(AdminCommandBridge.StopWatching);
        }

        Systems.Fabrication.FabricationBridge.StartWatching((Shard)_shard, _clientMap);
        ct.Register(Systems.Fabrication.FabricationBridge.StopWatching);

        Systems.Transactions.TransactionBridge.StartWatching(_clientMap);
        ct.Register(Systems.Transactions.TransactionBridge.StopWatching);

        if (_settings.GrpcChannelAddress != string.Empty)
        {
            _ = ListenGrpcAsync(ct);
        }

        // TestDrive (2026-10-03): loopback hub that drives the real client in tandem with this server. Off unless
        // EnableTestDrive=true or PIN_TESTDRIVE_ENABLE=1; see Docs/TESTDRIVE.md.
        try
        {
            var testDrive = Systems.TestDrive.TestDriveHub.StartIfEnabled(_settings, () => _clientMap.Values, Logger);
            if (testDrive != null)
            {
                ct.Register(testDrive.Dispose);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "TestDrive hub failed to start; continuing without it");
        }

        _isReady = true;
        Logger.Information("Server is ready to accept connections.");
    }

    private IShard CreateShard(uint zoneId, ulong serial)
    {
        var shardId = ((_serverId ^ (serial << 20)) & ~0xFFFFul) | (1u << 8) | (byte)GuidService.AdditionalTypes.Instance;
        var shard = new Shard(_gameTickRate, shardId, serial == 0 ? _settings : _settings.CloneForZone(zoneId), this, Logger);
        shard.Host = _host;
        shard.PlayerDisconnected += player =>
        {
            _ = _clientMap.TryRemove(player.SocketId, out _);
            _ = _lastReceived.TryRemove(player.SocketId, out _);
            Logger.Information("Pruned client [{SocketId}] from active client map", player.SocketId);
        };
        return shard;
    }

    private async Task ReleaseIdleInstancesAsync(CancellationToken ct)
    {
        var timeout = TimeSpan.FromSeconds(Math.Max(10, _settings.InstanceIdleTimeoutSeconds));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                _host?.ReleaseIdleInstances(DateTime.UtcNow, timeout);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "ShardHost idle instance cleanup failed");
            }
        }
    }

    protected override void HandlePacket(Packet packet, CancellationToken ct)
    {
        PacketCounter.Add(1);
        using var activity = ActivitySource.StartActivity("HandlePacket");
        var sw = Stopwatch.StartNew();

        try
        {
            if (packet.PacketData.Length < 4)
            {
                Logger.Warning("[GAME] Discarding malformed packet from {RemoteEndpoint}: length {Length} < 4 bytes.", packet.RemoteEndpoint, packet.PacketData.Length);
                return;
            }

            if (Logger.IsEnabled(Serilog.Events.LogEventLevel.Verbose))
            {
                Logger.Verbose("[GAME] {RemoteEndpoint} sent {PacketLength} bytes.", packet.RemoteEndpoint, packet.PacketData.Length);
                Logger.Verbose(">  {PacketData}", BitConverter.ToString(packet.PacketData.ToArray()).Replace("-", " "));
            }

            var client = RetrieveClient(packet);
            if (client == null)
            {
                return;
            }

            client.HandlePacket(packet.PacketData[4..], packet);
        }
        finally
        {
            sw.Stop();
            PacketLatency.Record(sw.Elapsed.TotalMilliseconds);
        }
    }

    protected override void Shutdown(CancellationToken ct)
    {
        var missionFlush = Data.LocalCharacterPersistence.FlushAllMissionWritesAsync();
        if (!missionFlush.Wait(TimeSpan.FromSeconds(5)) || !missionFlush.Result)
            Logger.Error("Mission checkpoint shutdown flush did not complete successfully");
        _host?.Dispose();
        base.Shutdown(ct);
        _meterProvider?.Dispose();
        _tracerProvider?.Dispose();
    }

    /// <summary>
    ///     PIN RECONSTRUCTION AUDIT FIX (M-13): Generate the Server Id incorporating the SQL Node Number
    ///     as a snowflake-style ID to prevent collisions in multi-server deployments.
    ///     Layout (little-endian ulong):
    ///       bits  0-9   : random low bits (256 values per node per ms for uniqueness)
    ///       bits 10-19  : sqlNodeNumber (0-1023)
    ///       bits 20-63  : random high bits (timestamp-like entropy)
    ///     Reference: https://gist.github.com/SilentCLD/881839a9f45578f1618db012fc789a71
    /// </summary>
    private static ulong GenerateServerId(ushort sqlNodeNumber)
    {
        Span<byte> ranSpan = stackalloc byte[8];
        System.Security.Cryptography.RandomNumberGenerator.Fill(ranSpan);
        ulong raw = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(ranSpan);

        // Embed the node number in bits 10-19 (10 bits = 0-1023)
        ushort node = (ushort)(sqlNodeNumber & 0x3FF);
        raw = (raw & ~(0x3FFUL << 10)) | ((ulong)node << 10);

        return raw;
    }

    private INetworkClient RetrieveClient(Packet packet)
    {
        var socketId = Utils.SimpleFixEndianness(packet.Read<uint>());

        if (_clientMap.TryGetValue(socketId, out var existing))
        {
            // Release 2026-10-03: a session belongs to the endpoint that opened it. Sessions were looked up by the
            // 32-bit socket id alone, so any peer knowing (or guessing) an id could inject into a logged-in session.
            if (!SameEndpoint(existing.RemoteEndpoint, packet.RemoteEndpoint))
            {
                if (Interlocked.Increment(ref _rejectedEndpointPackets) % 1000 == 1)
                {
                    Logger.Warning("Dropped datagram for socket {SocketId:X8} from {Endpoint}: session is bound to another endpoint ({Count} so far)", socketId, packet.RemoteEndpoint, _rejectedEndpointPackets);
                }

                return null;
            }

            _lastReceived[socketId] = DateTime.UtcNow;
            return existing;
        }

        if (!_isReady)
        {
            Logger.Debug("Rejected connection from {Endpoint}: server not ready.", packet.RemoteEndpoint);
            return null;
        }

        lock (_admissionGate)
        {
            if (_clientMap.TryGetValue(socketId, out existing))
            {
                return SameEndpoint(existing.RemoteEndpoint, packet.RemoteEndpoint) ? existing : null;
            }

            var now = DateTime.UtcNow;
            var evict = new System.Collections.Generic.List<INetworkPlayer>();
            var admission = EvaluateNewSession(_clientMap.Values, _lastReceived, packet.RemoteEndpoint.Address, _settings, now, evict);
            foreach (var stale in evict)
            {
                Logger.Debug("Evicting session {SocketId:X8} from {Endpoint}: no Login after {Timeout}s", stale.SocketId, stale.RemoteEndpoint, _settings.PendingSessionTimeoutSeconds);
                try
                {
                    stale.AssignedShard?.MigrateOut(stale);
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "Pending session eviction failed for {SocketId:X8}", stale.SocketId);
                }

                _ = _clientMap.TryRemove(stale.SocketId, out _);
                _ = _lastReceived.TryRemove(stale.SocketId, out _);
            }

            if (admission != SessionAdmission.Accept)
            {
                Logger.Debug("Refused new session {SocketId:X8} from {Endpoint}: {Reason}", socketId, packet.RemoteEndpoint, admission);
                return null;
            }

            var newClient = new NetworkPlayer(packet.RemoteEndpoint, socketId, Logger);
            _clientMap[socketId] = newClient;
            _lastReceived[socketId] = now;
            _shard.MigrateIn(newClient);
            return newClient;
        }
    }

    internal enum SessionAdmission
    {
        Accept,
        ServerFull,
        AddressLimit,
        PendingLimit,
    }

    /// <summary>
    /// Release 2026-10-03: admission policy for a datagram opening a new session (pure, unit tested).
    /// Sessions that have not logged in and stayed silent past <see cref="GameServerSettings.PendingSessionTimeoutSeconds"/>
    /// are listed in <paramref name="evict"/> and excluded from the counts.
    /// </summary>
    internal static SessionAdmission EvaluateNewSession(
        System.Collections.Generic.IEnumerable<INetworkPlayer> sessions,
        System.Collections.Generic.IReadOnlyDictionary<uint, DateTime> lastReceivedUtc,
        System.Net.IPAddress address,
        GameServerSettings settings,
        DateTime utcNow,
        System.Collections.Generic.List<INetworkPlayer> evict)
    {
        var pendingTimeout = TimeSpan.FromSeconds(Math.Max(1, settings.PendingSessionTimeoutSeconds));
        int total = 0, fromAddress = 0, pending = 0;
        var normalized = Normalize(address);
        foreach (var session in sessions)
        {
            bool isPending = session.CharacterId == 0;
            if (isPending)
            {
                var last = lastReceivedUtc.TryGetValue(session.SocketId, out var seen) ? seen : DateTime.MinValue;
                if (utcNow - last > pendingTimeout)
                {
                    evict.Add(session);
                    continue;
                }

                pending++;
            }

            total++;
            if (session.RemoteEndpoint != null && Normalize(session.RemoteEndpoint.Address).Equals(normalized))
            {
                fromAddress++;
            }
        }

        if (total >= settings.MaxClients)
        {
            return SessionAdmission.ServerFull;
        }

        if (fromAddress >= settings.MaxSessionsPerAddress)
        {
            return SessionAdmission.AddressLimit;
        }

        if (pending >= settings.MaxPendingSessions)
        {
            return SessionAdmission.PendingLimit;
        }

        return SessionAdmission.Accept;
    }

    internal static bool SameEndpoint(System.Net.IPEndPoint a, System.Net.IPEndPoint b)
        => a != null && b != null && a.Port == b.Port && Normalize(a.Address).Equals(Normalize(b.Address));

    private static System.Net.IPAddress Normalize(System.Net.IPAddress address)
        => address != null && address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private async Task ListenGrpcAsync(CancellationToken ct)
    {
        var firstAttempt = true;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await GRPCService.ListenAsync(_clientMap, ct);
                firstAttempt = true;
            }
            catch (Exception)
            {
                if (firstAttempt)
                {
                    Logger.ForContext(typeof(GRPCService)).Information("Optional GRPC stream not connected ({Address}); operating with local persistence", _settings.GrpcChannelAddress);
                    firstAttempt = false;
                }
                else
                {
                    Logger.ForContext(typeof(GRPCService)).Debug("Optional GRPC stream unavailable ({Address}), retrying in 30 seconds", _settings.GrpcChannelAddress);
                }

                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
        }
    }
}
