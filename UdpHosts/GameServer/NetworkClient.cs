using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using Aero.Protocol;
using AeroMessages.Control;
using AeroMessages.GSS.Generic;
using AeroMessages.Matrix;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Entities;
using GameServer.Enums;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.Protocol;
using Serilog;
using Shared.Udp;

namespace GameServer;

public class NetworkClient : INetworkClient
{
    protected readonly ILogger Logger;

    // UDP + IP overhead, matching the budget used by Channel. A datagram payload is the
    // socket id plus zero or more game-message sub-packets; keep the whole thing under MTU.
    private const int _protocolHeaderSize = 80;
    private const int _socketIdSize = 4;
    private const int _maxDatagramPayload = PacketServer.MTU - _protocolHeaderSize;

    private readonly List<Memory<byte>> _outgoingBatch = [];
    private readonly Channel[] _channelLookup = new Channel[4];
    private bool _batchOutgoing;
    private ulong? _authenticatedCharacter;
    private bool _requiresAuthentication = true;
    private bool _loggedOrphanGss;

    protected internal NetworkClient(IPEndPoint endPoint, uint socketId, ILogger logger)
    {
        Logger = logger;
        SocketId = socketId;
        RemoteEndpoint = endPoint;
        NetClientStatus = ClientStatus.Unknown;
        NetLastActive = DateTime.Now;
        NetLastReceived = DateTime.Now;
    }

    public ClientStatus NetClientStatus { get; internal set; }
    public uint SocketId { get; }
    public IPEndPoint RemoteEndpoint { get; }
    public DateTime NetLastActive { get; private set; }

    /// <summary>BUG-0145: last datagram RECEIVED from the client (NetLastActive also moves on sends).</summary>
    public DateTime NetLastReceived { get; internal set; }
    public ImmutableDictionary<ChannelType, Channel> NetChannels { get; private set; }
    public IShard AssignedShard { get; private set; }
    public ConcurrentQueue<Memory<byte>> SequencedMessages { get; private set; }

    protected IPacketSender Sender { get; private set; }
    protected IPlayer Player { get; private set; }

    public void Init(IPlayer player, IShard shard, IPacketSender sender)
    {
        Player = player;
        Sender = sender;
        NetClientStatus = ClientStatus.Connecting;
        AssignedShard = shard;
        _requiresAuthentication = Shared.Common.Accounts.LoginGrants.IsStrictMode(
            System.IO.Path.GetDirectoryName(Data.LocalCharacterPersistence.FindStoragePath() ?? string.Empty));
        _batchOutgoing = shard.Settings.BatchOutgoingPackets;
        SequencedMessages = new();

        NetChannels = Channel.GetChannels(this, Logger, AssignedShard.Settings.GssProtocolVersion, AssignedShard.Settings.MatrixProtocolVersion).ToImmutableDictionary();
        _channelLookup[(int)ChannelType.Control] = NetChannels[ChannelType.Control];
        _channelLookup[(int)ChannelType.Matrix] = NetChannels[ChannelType.Matrix];
        _channelLookup[(int)ChannelType.ReliableGss] = NetChannels[ChannelType.ReliableGss];
        _channelLookup[(int)ChannelType.UnreliableGss] = NetChannels[ChannelType.UnreliableGss];

        NetChannels[ChannelType.Control].PacketAvailable += Control_PacketAvailable;
        NetChannels[ChannelType.Matrix].PacketAvailable += Matrix_PacketAvailable;
        NetChannels[ChannelType.ReliableGss].PacketAvailable += GSS_PacketAvailable;
        NetChannels[ChannelType.UnreliableGss].PacketAvailable += GSS_PacketAvailable;
    }

    public void ReassignShard(IShard shard)
    {
        AssignedShard = shard ?? throw new ArgumentNullException(nameof(shard));
        Sender = shard;
    }

    public void ResetChannels()
    {
        foreach (var channel in NetChannels.Values)
        {
            if (channel != NetChannels[ChannelType.Control] && channel != NetChannels[ChannelType.Matrix])
            {
                channel.ResetState();
            }
        }
        
        // Also clear any sequenced outgoing messages queued up
        SequencedMessages.Clear();
    }

    public void HandlePacket(ReadOnlyMemory<byte> data, Packet packet)
    {
        NetLastReceived = DateTime.Now;
        if (NetClientStatus == ClientStatus.Connecting)
        {
            NetClientStatus = ClientStatus.Connected; // the connection must have been established in order to receive a packet, so we must now be connected
        }

        if (NetClientStatus != ClientStatus.Connected && NetClientStatus != ClientStatus.Idle)
        {
            return; // can't do anything if we're not ready yet!
        }

        var index = 0;
        var headerSize = Unsafe.SizeOf<GamePacketHeader>();
        while (index + 2 <= data.Length)
        {
            var header = new GamePacketHeader(BinaryPrimitives.ReadUInt16BigEndian(data.Span.Slice(index, 2)));

            if (header.Length < headerSize || data.Length < header.Length + index)
            {
                break;
            }

            var channelIdx = (byte)header.Channel;
            if (channelIdx >= 4)
            {
                Logger.Warning("Discarding game packet on unconfigured channel {Channel}", header.Channel);
                index += header.Length;
                continue;
            }

            var targetChannel = _channelLookup[channelIdx];
            if (targetChannel == null)
            {
                Logger.Warning("Discarding game packet on unconfigured channel {Channel}", header.Channel);
                index += header.Length;
                continue;
            }

            var gamePacket = new GamePacket(header, data.Slice(index + headerSize, header.Length - headerSize), packet.Received);

            // Logger.Verbose("-> {0} = R:{1} S:{2} L:{3}", header.Channel, header.ResendCount, header.IsSplit, header.Length);
            targetChannel.HandlePacket(gamePacket);

            index += header.Length;
        }

        NetLastActive = DateTime.Now;
    }

    public virtual void NetworkTick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        while (SequencedMessages.TryDequeue(out var qi))
        {
            Send(qi);
        }

        foreach (var channel in NetChannels.Values)
        {
            channel.Process(ct);
        }

        FlushOutgoing();
    }

    public void SendDebugChat(string message)
    {
        if (AssignedShard != null)
        {
            AssignedShard.Chat.SendToPlayer(message, ChatChannel.Debug, this);
        }
    }

    public void SendChat(string message, ChatChannel channel = ChatChannel.Say)
    {
        if (AssignedShard != null)
        {
            AssignedShard.Chat.SendToPlayer(message, channel, this);
        }
    }

    public void SendDebugLog(string message)
    {
        if (AssignedShard != null)
        {
            if (message.Length > 200)
            {
                List<string> splits = SplitConsoleMessage(message);
                foreach (var split in splits)
                {
                    var response = new TempConsoleMessage()
                    {
                        ConsoleNoticeMessage = split,
                        ConsoleCommand = string.Empty,
                        ChatNotification = string.Empty,
                        DebugReportArgType = string.Empty,
                        DebugReportArgData = string.Empty,
                    };
                    NetChannels[ChannelType.UnreliableGss].SendMessage(response, AssignedShard.InstanceId);
                }
            }
            else
            {
                var response = new TempConsoleMessage()
                {
                    ConsoleNoticeMessage = message,
                    ConsoleCommand = string.Empty,
                    ChatNotification = string.Empty,
                    DebugReportArgType = string.Empty,
                    DebugReportArgData = string.Empty,
                };
                NetChannels[ChannelType.UnreliableGss].SendMessage(response, AssignedShard.InstanceId);
            }
        }
    }

    public void SendConsoleCommand(string command)
    {
        if (AssignedShard != null && !string.IsNullOrWhiteSpace(command))
        {
            var response = new TempConsoleMessage()
            {
                ConsoleCommand = command,
                ChatNotification = string.Empty,
                ConsoleNoticeMessage = string.Empty,
                DebugReportArgType = string.Empty,
                DebugReportArgData = string.Empty,
            };
            NetChannels[ChannelType.ReliableGss].SendMessage(response, AssignedShard.InstanceId);
        }
    }

    public void Send(Memory<byte> packet)
    {
        if (NetClientStatus == ClientStatus.Disconnecting || NetClientStatus == ClientStatus.Aborted)
        {
            return;
        }

        if (_batchOutgoing)
        {
            _outgoingBatch.Add(packet);
            return;
        }

        SendDatagram(packet);
    }

    public void SendAck(ChannelType forChannel, ushort forSequenceNumber, DateTime? received = null)
    {
        if (received != null)
        {
            Logger.Verbose("<-- {Channel} Ack for {SeqNum} on {ForChannel} after {ElapsedTime}ms.", ChannelType.Control, forSequenceNumber, forChannel, (DateTime.Now - received.Value).TotalMilliseconds);
        }
        else
        {
            Logger.Verbose("<-- {Channel} Ack for {SeqNum} on {ForChannel}.", ChannelType.Control, forSequenceNumber, forChannel);
        }

        var forNum = Utils.SimpleFixEndianness(forSequenceNumber);
        var nextNum = Utils.SimpleFixEndianness(unchecked((ushort)(forSequenceNumber + 1)));

        if (forChannel == ChannelType.Matrix)
        {
            NetChannels[ChannelType.Control].SendMessage(new MatrixAck { AckForNum = forNum, NextSeqNum = nextNum });
        }
        else if (forChannel == ChannelType.ReliableGss)
        {
            NetChannels[ChannelType.Control].SendMessage(new GSSAck { AckForNum = forNum, NextSeqNum = nextNum });
        }
    }

    private void GSS_PacketAvailable(GamePacket packet)
    {
        if (_requiresAuthentication && !_authenticatedCharacter.HasValue)
        {
            Logger.Warning("Refused GSS before account authentication on socket {SocketId}", SocketId);
            return;
        }

        // QA 2026-10-06 (multi-client): a session whose character was taken over by a newer Login (same character
        // from another client) or already migrated out has no CharacterEntity; its leftover GSS traffic used to
        // throw NullReferenceException in every handler (MovementInput, ClientQueryInteractionStatus...).
        if (Player?.CharacterEntity == null)
        {
            if (!_loggedOrphanGss)
            {
                _loggedOrphanGss = true;
                Logger.Warning("Dropping GSS on socket {SocketId}: no character entity (session superseded or not in world)", SocketId);
            }

            return;
        }

        try
        {
            if (packet.BytesRemaining < 9)
            {
                Logger.Warning("Malformed GSS packet: requires at least 9 bytes (1 typecode + 7 entityId + 1 messageId), but had {Remaining}", packet.BytesRemaining);
                return;
            }

            var typecode = packet.Read<byte>();
            Span<byte> entity = stackalloc byte[8];
            packet.Read(7).ToArray().CopyTo(entity);
            var entityId = BitConverter.ToUInt64(entity) << 8;
            var messageId = packet.Read<byte>();

            WireIds.ResolveGssRoute(AssignedShard.Settings.GssProtocolVersion, typecode, out var ns, out var viewOrdinal);
            var connection = Factory.Get(ns, viewOrdinal);

            if (connection == null)
            {
                Logger.Verbose("---> No controller for GSS typecode; Typecode = {Typecode} (ns-{Ns} view-{ViewOrdinal}) Entity = 0x{EntityId:X16} MsgID = {MessageId}!", typecode, ns, viewOrdinal, entityId, messageId);
                Logger.Warning(">  {PacketData}", BitConverter.ToString(packet.PacketData.ToArray()).Replace("-", " "));
                return;
            }

            Logger.Verbose("--> {Channel}: Typecode = {Typecode} ({TypecodeName}) Entity = 0x{EntityId:X16} MsgID = {MessageId}", packet.Header.Channel, typecode, connection.TypecodeName, entityId, messageId);
            connection.HandlePacket(this, Player, entityId, messageId, packet, Logger);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Error processing GSS packet on channel {Channel}", packet.Header.Channel);
        }
    }

    private void Matrix_PacketAvailable(GamePacket packet)
    {
        try
        {
            if (packet.BytesRemaining < 1)
            {
                Logger.Warning("Malformed Matrix packet: requires at least 1 byte wireId, had 0");
                return;
            }

            var wireId = packet.Read<byte>();
            var ordinal = MatrixTables.FindMessage(AssignedShard.Settings.MatrixProtocolVersion, wireId);

            if (ordinal < 0)
            {
                Logger.Warning("---> Unrecognized Matrix Packet (mid-{MessageId}) on protocol {Version}!!!", wireId, AssignedShard.Settings.MatrixProtocolVersion);
                Logger.Warning(">  {PacketData}", BitConverter.ToString(packet.PacketData.ToArray()).Replace("-", " "));
                return;
            }

            var messageId = (MatrixMessage)ordinal;
            if (_requiresAuthentication && !_authenticatedCharacter.HasValue && messageId != MatrixMessage.Login)
            {
                Logger.Warning("Refused Matrix {Message} before account authentication on socket {SocketId}", messageId, SocketId);
                return;
            }

            Logger.Verbose("--> {Channel}: MsgID = {Message} ({MessageId})", ChannelType.Matrix, messageId, wireId);

            switch (messageId)
            {
                case MatrixMessage.Login:
                    var aeroLogin = packet.Unpack<Login>();

                    // Strict login requires the account's opaque Oracle ticket plus current character ownership.
                    var storage = System.IO.Path.GetDirectoryName(Data.LocalCharacterPersistence.FindStoragePath() ?? string.Empty);
                    if (Shared.Common.Accounts.LoginGrants.IsStrictMode(storage) &&
                        !Shared.Common.Accounts.LoginGrants.IsTicketGranted(storage, aeroLogin.CharacterGuid, aeroLogin.Ticket, RemoteEndpoint?.Address, DateTime.UtcNow))
                    {
                        Logger.Warning("Refused Login for character {CharacterGuid:x} from {Endpoint}: no valid account ticket", aeroLogin.CharacterGuid, RemoteEndpoint);
                        break;
                    }

                    if (_authenticatedCharacter.HasValue)
                    {
                        if ((_authenticatedCharacter.Value & 0xffffffffffffff00ul) != (aeroLogin.CharacterGuid & 0xffffffffffffff00ul))
                        {
                            Logger.Warning("Refused character switch on authenticated socket {SocketId}", SocketId);
                        }

                        break; // Reliable retransmission must not restart the player lifecycle.
                    }

                    Player.Login(aeroLogin.CharacterGuid);
                    _authenticatedCharacter = aeroLogin.CharacterGuid;
                    break;
                case MatrixMessage.EnterZoneAck:
                    Factory.Get<BaseController>().Init(this, Player, AssignedShard, Logger);
                    Factory.Get<CombatController>().Init(this, Player, AssignedShard, Logger);
                    Factory.Get<MissionAndMarkerController>().Init(this, Player, AssignedShard, Logger);
                    Player.EnterZoneAck();
                    break;
                case MatrixMessage.ExitZoneAck:
                    Player.ExitZoneAck();
                    break;
                case MatrixMessage.KeyframeRequest:
                    var query = packet.Unpack<KeyframeRequest>();
                    Logger.Verbose("KeyframeRequest with {EntityRequests} entity requests and {RefRequests} ref requests. Total scoped for player: {ScopedEntitiesForPlayer}",
                        query.EntityRequests?.Length ?? 0,
                        query.RefRequests?.Length ?? 0,
                        AssignedShard.EntityMan.GetNumberOfScopedEntities(Player));
                    foreach (var request in query.EntityRequests)
                    {
                        byte typecode = (byte)(request.Entity & 0x00000000000000FFul);
                        var entityId = request.Entity & 0xffffffffffffff00;
                        AssignedShard.EntityMan.KeyframeRequest(this, Player, entityId, typecode, request.Checksum);
                    }

                    break;
                case MatrixMessage.ClientStatus:
                    NetChannels[ChannelType.Matrix].SendMessage(new MatrixStatus
                    {
                        MatrixBytesPerSecond = 0,
                        GameShapedBytes = 0,
                        PacketUploss = 0,
                        PacketDownloss = 0,
                        Unk5 = 0,
                        IsEverlastingGobsocket = 0,
                        HaveUnk7 = 0,
                        Unk8 = []
                    });
                    break;
                case MatrixMessage.SynchronizationRequest:
                    NetChannels[ChannelType.Matrix].SendMessage(new SynchronizationResponse());
                    break;
                case MatrixMessage.DEV_ExecuteCommand:
                    var devCmd = packet.Unpack<DEVExecuteCommand>();
                    Logger.Information("Matrix DEV_ExecuteCommand type={Type} args={Args}", devCmd.Type, string.Join(' ', devCmd.Arguments ?? []));
                    break;
                case MatrixMessage.LogInstrumentation:
                    var logInstr = packet.Unpack<LogInstrumentation>();
                    Logger.Information("Client Instrumentation [{Type}] {Action}: {Message} | UI: {UIComponentName} | Data: {Data}", logInstr.Type, logInstr.Action, logInstr.Message, logInstr.UIComponentName, logInstr.Data);
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Error processing Matrix packet");
        }
    }

    private void Control_PacketAvailable(GamePacket packet)
    {
        try
        {
            if (packet.BytesRemaining < 1)
            {
                Logger.Warning("Malformed Control packet: requires at least 1 byte messageId, had 0");
                return;
            }

            var messageId = packet.Read<ControlPacketType>();
            Logger.Verbose("--> {Channel}: MsgID = {Message} ({MessageId})", ChannelType.Control, messageId, (byte)messageId);

            switch (messageId)
            {
                case ControlPacketType.CloseConnection:
                    Logger.Information("RECEIVED CloseConnection");
                    NetClientStatus = ClientStatus.Disconnecting;
                    AssignedShard.MigrateOut((INetworkPlayer)this);
                    break;
                case ControlPacketType.MatrixAck:
                    var matrixAckPackage = packet.Unpack<MatrixAck>();
                    var matrixSeq = Utils.SimpleFixEndianness(matrixAckPackage.AckForNum);
                    Logger.Verbose("--> {Channel} Ack for {AckForNum} on {ForChannel}.", ChannelType.Control, matrixSeq, ChannelType.Matrix);
                    NetChannels[ChannelType.Matrix].HandleAck(matrixSeq);
                    break;
                case ControlPacketType.ReliableGSSAck:
                    var reliableGssAckPackage = packet.Unpack<GSSAck>();
                    var gssSeq = Utils.SimpleFixEndianness(reliableGssAckPackage.AckForNum);
                    Logger.Verbose("--> {Channel} Ack for {AckForNum} on {ForChannel}.", ChannelType.Control, gssSeq, ChannelType.ReliableGss);
                    NetChannels[ChannelType.ReliableGss].HandleAck(gssSeq);
                    break;
                case ControlPacketType.TimeSyncRequest:
                    var timeSyncRequestPackage = packet.Unpack<TimeSyncRequest>();
                    uint clientMs = unchecked((uint)(timeSyncRequestPackage.ClientTime / 1000));
                    if (Player != null && clientMs > Player.RequestedClientTime)
                    {
                        Player.RequestedClientTime = clientMs;
                    }

                    NetChannels[ChannelType.Control].SendMessage(new TimeSyncResponse()
                    {
                        ClientTime = timeSyncRequestPackage.ClientTime,
                        ServerTime = unchecked(AssignedShard.CurrentTimeLong * 1000)
                    });
                    break;
                case ControlPacketType.MTUProbe:
                    Logger.Verbose("MTUProbe received, size: {Size}", packet.BytesRemaining);
                    break;
                default:
                    Logger.Warning("---> Unrecognized Control Packet {Message} ({MessageId:X2})!!!", messageId, (byte)messageId);
                    Logger.Warning(">  {PacketData}", BitConverter.ToString(packet.PacketData.ToArray()).Replace("-", " "));
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Error processing Control packet");
        }
    }

    /// <summary>
    ///     Send a single game-message sub-packet as its own UDP datagram (socket id + sub-packet).
    ///     Used when <see cref="GameServerSettings.BatchOutgoingPackets" /> is disabled.
    /// </summary>
    private void SendDatagram(Memory<byte> packet)
    {
        NetLastActive = DateTime.Now;

        var t = new Memory<byte>(new byte[_socketIdSize + packet.Length]);
        packet.CopyTo(t[_socketIdSize..]);
        Serializer.WriteStruct(Utils.SimpleFixEndianness(SocketId)).CopyTo(t);

        Sender.SendAsync(t, RemoteEndpoint);
    }

    /// <summary>
    ///     Flush any accumulated game-message sub-packets to the client, packing as many as fit
    ///     into each UDP datagram (socket id + sub-packets, capped at the MTU budget). Called once
    ///     at the end of <see cref="NetworkTick" />; all sub-packets were enqueued on the same thread.
    /// </summary>
    private void FlushOutgoing()
    {
        if (_outgoingBatch.Count == 0)
        {
            return;
        }

        NetLastActive = DateTime.Now;

        var socketIdBytes = Serializer.WriteStruct(Utils.SimpleFixEndianness(SocketId));

        var datagram = new Memory<byte>(new byte[_maxDatagramPayload]);
        socketIdBytes.CopyTo(datagram);
        var currentSize = _socketIdSize;

        foreach (var packet in _outgoingBatch)
        {
            if (currentSize + packet.Length > _maxDatagramPayload)
            {
                Sender.SendAsync(datagram[..currentSize], RemoteEndpoint);

                datagram = new Memory<byte>(new byte[_maxDatagramPayload]);
                socketIdBytes.CopyTo(datagram);
                currentSize = _socketIdSize;
            }

            packet.CopyTo(datagram[currentSize..]);
            currentSize += packet.Length;
        }

        Sender.SendAsync(datagram[..currentSize], RemoteEndpoint);

        _outgoingBatch.Clear();
    }

    private List<string> SplitConsoleMessage(string input)
    {
        List<string> result = [];

        int index = 0;

        while (index < input.Length)
        {
            int endIndex = index + 700;
            if (endIndex >= input.Length)
            {
                endIndex = input.Length;
            }
            else
            {
                endIndex = FindSplitIndex(input, endIndex);
            }

            result.Add($"\n\n{input.Substring(index, endIndex - index).Trim()}");
            index = endIndex;
        }

        return result;
    }

    private int FindSplitIndex(string input, int endIndex)
    {
        int splitIndex = endIndex;
        while (splitIndex > endIndex - 745 && splitIndex > 0)
        {
            if (input[splitIndex] == '\n')
            {
                return splitIndex + 1;
            }

            splitIndex--;
        }

        return endIndex;
    }
}
