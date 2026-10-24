using System;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Threading;
using Shared.Udp;

namespace GameServer;

public enum ClientStatus
{
    Unknown = 0,
    Connecting = 1,
    Connected,
    Idle,
    Disconnecting,
    Aborted
}

public interface INetworkClient
{
    ClientStatus NetClientStatus { get; }
    uint SocketId { get; }
    IPEndPoint RemoteEndpoint { get; }
    DateTime NetLastActive { get; }
    ImmutableDictionary<ChannelType, Channel> NetChannels { get; }
    IShard AssignedShard { get; }
    ConcurrentQueue<Memory<byte>> SequencedMessages { get; }

    void Init(IPlayer player, IShard shard, IPacketSender sender);

    /// <summary>Points the client at another shard without touching its channels (zone transfer).</summary>
    void ReassignShard(IShard shard);
    void HandlePacket(ReadOnlyMemory<byte> data, Packet packet);
    void NetworkTick(double deltaTime, ulong currentTime, CancellationToken ct);
    void Send(Memory<byte> packet);
    void SendAck(ChannelType forChannel, ushort forSequenceNumber, DateTime? received = null);

    void SendDebugChat(string message);
    void SendDebugLog(string log);
    void SendChat(string message, Enums.ChatChannel channel = Enums.ChatChannel.Say);
    void SendConsoleCommand(string command);
}