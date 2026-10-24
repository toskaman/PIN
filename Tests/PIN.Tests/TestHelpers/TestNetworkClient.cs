using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Net;
using System.Threading;
using Aero.Gen.Attributes;
using GameServer;
using Serilog;
using Shared.Udp;

namespace PIN.Tests.TestHelpers;

public class TestNetworkClient : INetworkClient
{
    public TestNetworkClient(IShard shard, ILogger? logger = null)
    {
        AssignedShard = shard;
        var log = logger ?? new LoggerConfiguration().CreateLogger();
        NetChannels = Channel.GetChannels(this, log, shard.Settings.GssProtocolVersion, shard.Settings.MatrixProtocolVersion).ToImmutableDictionary();
    }

    public ClientStatus NetClientStatus { get; set; } = ClientStatus.Connected;
    public uint SocketId { get; set; } = 1;
    public IPEndPoint RemoteEndpoint { get; set; } = new(IPAddress.Loopback, 12345);
    public DateTime NetLastActive { get; set; } = DateTime.UtcNow;
    public ImmutableDictionary<ChannelType, Channel> NetChannels { get; set; }
    public IShard AssignedShard { get; set; }

    public void ReassignShard(IShard shard) => AssignedShard = shard;
    public ConcurrentQueue<Memory<byte>> SequencedMessages { get; } = new();
    public List<Memory<byte>> SentPackets { get; } = new();

    public void Init(IPlayer player, IShard shard, IPacketSender sender)
    {
        AssignedShard = shard;
    }

    public void HandlePacket(ReadOnlyMemory<byte> data, Packet packet)
    {
    }

    public void NetworkTick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
    }

    public void Send(Memory<byte> packet)
    {
        SentPackets.Add(packet);
    }

    public void SendAck(ChannelType forChannel, ushort forSequenceNumber, DateTime? received = null)
    {
    }

    public void SendDebugChat(string message)
    {
    }

    public void SendDebugLog(string log)
    {
    }

    public List<string> SentChatMessages { get; } = new();

    public void SendChat(string message, GameServer.Enums.ChatChannel channel = GameServer.Enums.ChatChannel.Say)
    {
        SentChatMessages.Add(message);
    }

    public List<string> SentConsoleCommands { get; } = new();

    public void SendConsoleCommand(string command)
    {
        SentConsoleCommands.Add(command);
    }
}
