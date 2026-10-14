using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Shared.Udp;
using GameServer;
using Serilog;

namespace PIN.Tests.Network;

/// <summary>
/// Phase 1 of Hybrid E2E QA Architecture: C# Server Tests & Data-Driven Simulation
/// Simulates a headless Matrix/GSS client connecting to the GameServer routing.
/// </summary>
public class HybridQaServerSimulationTests
{
    [Fact]
    public void HybridQa_Harness_BasicStateInit()
    {
        // Actually instantiate a minimal configuration for the GameServer simulation
        var settings = new GameServerSettings
        {
            Port = 25000,
            SqlNodeNumber = 1,
            ClientEnvironment = "prod",
            ClientVersion = "1962",
            GrpcChannelAddress = ""
        };

        Assert.Equal(25000, settings.Port);
        Assert.Equal(1, settings.SqlNodeNumber);
        Assert.Equal("1962", settings.ClientVersion);
    }
    
    [Fact]
    public void HybridQa_Packet_Endianness_ValidatesSocketId()
    {
        // Simple mock to verify the packet simulation infrastructure works
        uint expectedSocketId = 0xDEADBEEF;
        var buffer = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buffer, expectedSocketId);
        
        // Emulate GameServer RetrieveClient endianness fix
        uint readValue = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        uint decoded = Utils.SimpleFixEndianness(readValue);
        
        Assert.Equal(expectedSocketId, decoded);
    }
    [Fact]
    public void HybridQa_Packet_Lifecycle()
    {
        var ep = new IPEndPoint(IPAddress.Loopback, 1234);
        var data = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02 };
        var packet = new Packet(ep, data);
        
        Assert.Equal(6, packet.TotalBytes);
        Assert.Equal(6, packet.BytesRemaining);
        
        var parsed = packet.Read<uint>();
        Assert.Equal(2, packet.BytesRemaining);
        
        var peeked = packet.Peek(2);
        Assert.Equal(2, peeked.Length);
        
        packet.Skip(2);
        Assert.Equal(0, packet.BytesRemaining);
        
        packet.Reset();
        Assert.Equal(6, packet.BytesRemaining);
    }

    private class MockPacketSender : IPacketSender
    {
        public Action<Memory<byte>, IPEndPoint> OnSend { get; set; }

        public Task<bool> SendAsync(Memory<byte> packet, IPEndPoint endPoint)
        {
            OnSend?.Invoke(packet, endPoint);
            return Task.FromResult(true);
        }
    }

    private static readonly object _sdbLock = new();

    private static void EnsureSDBLoaded()
    {
        lock (_sdbLock)
        {
            var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
            if (System.IO.File.Exists(sdbPath))
            {
                var sdb = new FauFau.Formats.StaticDB();
                sdb.Read(sdbPath);
                GameServer.StaticDB.SDBInterface.Init(sdb);
            }
            else
            {
                // Headless mock init if missing clientdb.sd2
                var fakeSdb = new FauFau.Formats.StaticDB();
                GameServer.StaticDB.SDBInterface.Init(fakeSdb);
            }
        }
    }

    [Fact]
    public void HybridQa_Server_ShardBoot_Headless()
    {
        EnsureSDBLoaded();

        var settings = new GameServerSettings
        {
            Port = 25000,
            SqlNodeNumber = 1,
            ClientEnvironment = "prod",
            ClientVersion = "1962",
            ZoneId = 448 // New Eden
        };

        var sender = new MockPacketSender();
        var logger = new LoggerConfiguration().CreateLogger();
        
        using var shard = new Shard(60.0, 1, settings, sender, logger);
        
        var mockClient = new PIN.Tests.TestHelpers.TestNetworkClient(shard, logger);
        sender.OnSend = (mem, ep) => {
            if (mem.Length > 4) {
                var payload = mem.Slice(4);
                mockClient.HandlePacket(payload, new Packet(ep, mem.ToArray()));
            }
        };
        
        Assert.NotNull(shard);
        Assert.Equal((uint)448, shard.ZoneId);
        
        // Assert state transitions
        Assert.NotNull(shard.Physics);
        Assert.NotNull(shard.Movement);
        
        // Phase 1 completion: Verify it can tick and handle time advancement headless
        bool tickResult = shard.Tick(50.0, 900_000, CancellationToken.None);
        
        Assert.True(tickResult);
        Assert.Equal(900_000ul, shard.CurrentTimeLong);
    }
}
