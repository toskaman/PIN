#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aero.Gen;
using Aero.Gen.Attributes;
using Aero.Protocol;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.Protocol;
using Serilog;
using Shared.Udp;

namespace GameServer;

public class PendingReliablePacket
{
    public ushort SequenceNumber;
    public Memory<byte> Data;
    public DateTime SentTime;
    public int ResendCount;
}

public class Channel
{
    private const int _protocolHeaderSize = 80; // UDP + IP
    private const int _gameSocketHeaderSize = 4;
    private const int _totalHeaderSize = _protocolHeaderSize + _gameSocketHeaderSize;
    private const int _maxPacketSize = PacketServer.MTU - _totalHeaderSize;

    private static readonly byte[] _xorByte = [0xFF, 0xAA, 0xCC];

    private readonly ILogger _logger;

    private readonly INetworkClient _client;
    private readonly ConcurrentQueue<GamePacket> _incomingPackets;
    private readonly ConcurrentQueue<Memory<byte>> _outgoingPackets;
    private readonly SortedDictionary<ushort, GamePacket> _incomingSplitMessagePackets;
    private readonly HashSet<ushort> _processedSequenceNumbers;
    private readonly ConcurrentDictionary<ushort, PendingReliablePacket> _unackedPackets;
    private readonly Lock _sendGate = new();

    private Channel(ChannelType channelType, bool isSequenced, bool isReliable,  bool isGSS, INetworkClient networkClient, ILogger logger, GssVersion gssProtocolVersion, MatrixVersion matrixProtocolVersion)
    {
        Type = channelType;
        IsSequenced = isSequenced;
        IsReliable = isReliable;
        IsGSS = isGSS;
        _client = networkClient;
        _logger = logger;
        GssProtocolVersion = gssProtocolVersion;
        MatrixProtocolVersion = matrixProtocolVersion;
        CurrentSequenceNumber = 1;
        LastAck = 0;

        _incomingPackets = new ConcurrentQueue<GamePacket>();
        _outgoingPackets = new ConcurrentQueue<Memory<byte>>();
        _incomingSplitMessagePackets = [];
        _processedSequenceNumbers = new HashSet<ushort>();
        _unackedPackets = new ConcurrentDictionary<ushort, PendingReliablePacket>();
    }

    public delegate void PacketAvailableDelegate(GamePacket packet);

    public event PacketAvailableDelegate? PacketAvailable;

    private ChannelType Type { get; }
    private bool IsSequenced { get; }
    private bool IsReliable { get; }
    private bool IsGSS { get; }
    private GssVersion GssProtocolVersion { get; }
    private MatrixVersion MatrixProtocolVersion { get; }
    private ushort CurrentSequenceNumber { get; set; }
    private DateTime LastActivity { get; set; }
    private ushort LastAck { get; set; }
    private bool InSplitMode { get; set; }

    public static Dictionary<ChannelType, Channel> GetChannels(INetworkClient client, ILogger logger, GssVersion gssProtocolVersion, MatrixVersion matrixProtocolVersion)
    {
        return new Dictionary<ChannelType, Channel>
               {
                   { ChannelType.Control, new Channel(ChannelType.Control, false, false, false, client, logger, gssProtocolVersion, matrixProtocolVersion) },
                   { ChannelType.Matrix, new Channel(ChannelType.Matrix, true, true,  false, client, logger, gssProtocolVersion, matrixProtocolVersion) },
                   { ChannelType.ReliableGss, new Channel(ChannelType.ReliableGss, true, true, true, client, logger, gssProtocolVersion, matrixProtocolVersion) },
                   { ChannelType.UnreliableGss, new Channel(ChannelType.UnreliableGss, true, false, true, client, logger, gssProtocolVersion, matrixProtocolVersion) }
               };
    }

    public void ResetState()
    {
        lock (_sendGate)
        {
            CurrentSequenceNumber = 1;
            LastAck = 0;
            InSplitMode = false;
            _incomingSplitMessagePackets.Clear();
            _processedSequenceNumbers.Clear();
            _unackedPackets.Clear();
        }
    }

    public void HandleAck(ushort sequenceNumber)
    {
        // Evict acknowledged sequence numbers and any preceding ones that might have been skipped
        var keysToRemove = _unackedPackets.Keys.Where(k => (ushort)(sequenceNumber - k) < 32768).ToList();
        foreach (var k in keysToRemove)
        {
            _unackedPackets.TryRemove(k, out _);
        }
    }

    public void HandlePacket(GamePacket packet)
    {
        _incomingPackets.Enqueue(packet);
    }

    public void Process(CancellationToken ct)
    {
        // Handle retransmissions
        if (IsReliable)
        {
            var now = DateTime.Now;
            foreach (var kvp in _unackedPackets)
            {
                var pending = kvp.Value;
                if ((now - pending.SentTime).TotalMilliseconds > 250) // RTO
                {
                    if (pending.ResendCount < 3)
                    {
                        pending.ResendCount++;
                    }
                    pending.SentTime = now;
                    
                    var oldData = pending.Data.ToArray();
                    var xorIndex = pending.ResendCount - 1;
                    if (xorIndex >= 0)
                    {
                        for (int i = 0; i < oldData.Length - 4; i++) // Don't XOR header
                        {
                            oldData[i + 4] ^= _xorByte[xorIndex];
                        }
                    }
                    
                    // Increment resend count in header
                    var headerBytes = oldData.AsSpan(0, 2);
                    var oldHeader = new GamePacketHeader(Utils.SimpleFixEndianness(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(headerBytes)));
                    var newHeader = new GamePacketHeader(oldHeader.Channel, (byte)pending.ResendCount, oldHeader.IsSplit, oldHeader.Length);
                    Serializer.WritePrimitive(Utils.SimpleFixEndianness(newHeader.PacketHeader)).CopyTo(oldData);

                    if (IsGSS)
                    {
                        _client.SequencedMessages.Enqueue(new Memory<byte>(oldData));
                    }
                    else
                    {
                        _outgoingPackets.Enqueue(new Memory<byte>(oldData));
                    }
                }
            }
        }

        while (_outgoingPackets.TryDequeue(out var qi))
        {
            _client.Send(qi);
            LastActivity = DateTime.Now;
        }

        while (_incomingPackets.TryDequeue(out var packet))
        {
            ushort sequenceNumber = 0;
            if (IsSequenced)
            {
                if (packet.BytesRemaining < 2)
                {
                    _logger.Warning("Malformed packet on channel {Channel}: requires 2 bytes for sequence number, but only has {BytesRemaining}", Type, packet.BytesRemaining);
                    continue;
                }

                sequenceNumber = Utils.SimpleFixEndianness(packet.Read<ushort>());
            }

            if (packet.Header.ResendCount > 0)
            {
                var xorIndex = packet.Header.ResendCount - 1;
                if (xorIndex >= 0 && xorIndex < _xorByte.Length)
                {
                    var data = packet.Peek(packet.BytesRemaining).ToArray();
                    for (var i = 0; i < data.Length; i++)
                    {
                        data[i] ^= _xorByte[xorIndex];
                    }

                    packet = new GamePacket(packet.Header, new ReadOnlyMemory<byte>(data));
                    _logger.Debug("---> Resent packet!!! C:{Channel}: {PacketBytes} bytes", Type, packet.TotalBytes);
                }
                else
                {
                    _logger.Warning("Discarding packet with invalid ResendCount {ResendCount} on channel {Channel}", packet.Header.ResendCount, Type);
                    continue;
                }
            }

            if (InSplitMode)
            {
                _incomingSplitMessagePackets[sequenceNumber] = packet;
                if (!packet.Header.IsSplit)
                {
                    // Finish split mode
                    InSplitMode = false;

                    var combined = _incomingSplitMessagePackets
                    .SelectMany((pair) => pair.Value.Peek(pair.Value.BytesRemaining).ToArray())
                    .ToArray();
                    _incomingSplitMessagePackets.Clear();

                    var combinedPacket = new GamePacket(packet.Header, new ReadOnlyMemory<byte>(combined));

                    _client.SendAck(Type, sequenceNumber, packet.Received);
                    LastAck = sequenceNumber;
                    PacketAvailable?.Invoke(combinedPacket);
                }
            }
            else if (packet.Header.IsSplit)
            {
                // Enter split mode
                InSplitMode = true;
                _incomingSplitMessagePackets[sequenceNumber] = packet;
                _client.SendAck(Type, sequenceNumber, packet.Received);
                LastAck = sequenceNumber;
            }
            else
            {
                if (IsReliable)
                {
                    if (_processedSequenceNumbers.Add(sequenceNumber))
                    {
                        // Clean up old sequence numbers to prevent memory leak
                        if (_processedSequenceNumbers.Count > 1024)
                        {
                            var oldSeqNum = unchecked((ushort)(sequenceNumber - 1024));
                            _processedSequenceNumbers.Remove(oldSeqNum);
                        }
                        
                        _client.SendAck(Type, sequenceNumber, packet.Received);
                        PacketAvailable?.Invoke(packet);
                    }
                    else
                    {
                        // Duplicate or retransmitted packet: resend ACK so client clears its send queue, but do NOT invoke PacketAvailable again
                        _client.SendAck(Type, sequenceNumber, packet.Received);
                    }
                }
                else
                {
                    PacketAvailable?.Invoke(packet);
                }
            }

            LastActivity = DateTime.Now;
        }
    }

    /// <summary>
    ///     Send a GSS Update message (View or Controller) using Aero's change tracking
    /// </summary>
    /// <typeparam name="TViewOrController">The Aero Class of AeroGenTypes.View or AeroGenTypes.Controller</typeparam>
    /// <param name="view">The Aero View or Controller</param>
    /// <param name="entityId">Id of the entity the View represents</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="ArgumentException">The passed view does not have the AeroMessageIdAttribute</exception>
    public bool SendChanges<TViewOrController>(TViewOrController view, ulong entityId)
        where TViewOrController : class, IAeroViewInterface
    {
        if (typeof(TViewOrController).GetCustomAttributes(typeof(AeroMessageIdAttribute), false).FirstOrDefault() is not AeroMessageIdAttribute)
        {
            throw new ArgumentException($"The passed Aero class is required to be annotated with {nameof(AeroMessageIdAttribute)} (Type: {typeof(TViewOrController).FullName})");
        }

        if (!WireIds.TryGetGssWireIds(typeof(TViewOrController), GssProtocolVersion, out var typecode, out _))
        {
            _logger.Error("Could not resolve GSS wire id for {Type} in protocol version {Version}", typeof(TViewOrController).FullName, GssProtocolVersion);
            return false;
        }

        // Generate and send
        Systems.TestDrive.TestDriveWire.OutboundView(_client, Type, "changes", view, typeof(TViewOrController).Name, entityId);
        view.SerializeChangesToMemory(out var packetMemory);
        return SendPacketMemory(entityId, 1, typecode, ref packetMemory);
    }

    /// <summary>
    ///     Send a custom GSS View Update message (View or Controller)
    /// </summary>
    /// <typeparam name="TViewOrController">The Aero Class of AeroGenTypes.View or AeroGenTypes.Controller</typeparam>
    /// <param name="view">The Aero View</param>
    /// <param name="entityId">Id of the entity the View represents</param>
    /// <param name="packetMemory">The update message</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="ArgumentException">The passed view does not have the AeroMessageIdAttribute</exception>
    public bool SendChanges<TViewOrController>(TViewOrController view, ulong entityId, Memory<byte> packetMemory)
        where TViewOrController : class, IAeroViewInterface
    {
        if (typeof(TViewOrController).GetCustomAttributes(typeof(AeroMessageIdAttribute), false).FirstOrDefault() is not AeroMessageIdAttribute)
        {
            throw new ArgumentException($"The passed Aero class is required to be annotated with {nameof(AeroMessageIdAttribute)} (Type: {typeof(TViewOrController).FullName})");
        }

        if (!WireIds.TryGetGssWireIds(typeof(TViewOrController), GssProtocolVersion, out var typecode, out _))
        {
            _logger.Error("Could not resolve GSS wire id for {Type} in protocol version {Version}", typeof(TViewOrController).FullName, GssProtocolVersion);
            return false;
        }

        // Send
        return SendPacketMemory(entityId, 1, typecode, ref packetMemory);
    }

    /// <summary>
    ///     Send a GSS View Checksum message
    /// </summary>
    /// <param name="entityId">Id of the entity the View represents</param>
    /// <param name="typecode">View type the checksum is for</param>
    /// <param name="checksum">Checksum value</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    public bool SendChecksum(ulong entityId, byte typecode, uint checksum)
    {
        var messageData = Serializer.WritePrimitive(checksum);
        return SendPacketMemory(entityId, 2, typecode, ref messageData);
    }

    /// <summary>
    ///     Send a GSS View Keyframe message
    /// </summary>
    /// <typeparam name="TView">The Aero Class of AeroGenTypes.View</typeparam>
    /// <param name="view">The Aero View</param>
    /// <param name="entityId">Id of the entity the View represents</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="ArgumentException">The passed view does not have the AeroMessageIdAttribute or AeroAttribute, or it is not a AeroGenTypes.View</exception>
    public bool SendViewKeyframe<TView>(TView view, ulong entityId)
        where TView : class, IAero
    {
        if (typeof(TView).GetCustomAttributes(typeof(AeroMessageIdAttribute), false).FirstOrDefault() is not AeroMessageIdAttribute)
        {
            throw new ArgumentException($"The passed Aero view is required to be annotated with {nameof(AeroMessageIdAttribute)} (Type: {typeof(TView).FullName})");
        }

        if (typeof(TView).GetCustomAttributes(typeof(AeroAttribute), false).FirstOrDefault() is not AeroAttribute aeroAttr)
        {
            throw new ArgumentException($"The passed Aero view is required to be annotated with {nameof(AeroAttribute)} (Type: {typeof(TView).FullName})");
        }

        if (aeroAttr.AeroType != AeroGenTypes.View)
        {
            throw new ArgumentException($"The AeroType should be View to send View Keyframe. Received {aeroAttr.AeroType} instead. (Type: {typeof(TView).FullName})");
        }

        if (!WireIds.TryGetGssWireIds(typeof(TView), GssProtocolVersion, out var wireTypecode, out _))
        {
            _logger.Error("Could not resolve GSS wire id for {Type} in protocol version {Version}", typeof(TView).FullName, GssProtocolVersion);
            return false;
        }

        // Generate and send
        Systems.TestDrive.TestDriveWire.OutboundView(_client, Type, "keyframe", view, typeof(TView).Name, entityId);
        view.SerializeToMemory(out var packetMemory);
        return SendPacketMemory(entityId, 3, wireTypecode, ref packetMemory);
    }

    /// <summary>
    ///     Send a GSS View ScopeOut/Remove message
    /// </summary>
    /// <typeparam name="TView">The Aero Class of AeroGenTypes.View</typeparam>
    /// <param name="view">The Aero View</param>
    /// <param name="entityId">Id of the entity the View represents</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="ArgumentException">The passed view does not have the AeroMessageIdAttribute or AeroAttribute, or it is not a AeroGenTypes.View</exception>
    public bool SendViewScopeOut<TView>(TView view, ulong entityId)
        where TView : class, IAero
    {
        if (typeof(TView).GetCustomAttributes(typeof(AeroMessageIdAttribute), false).FirstOrDefault() is not AeroMessageIdAttribute)
        {
            throw new ArgumentException($"The passed Aero view is required to be annotated with {nameof(AeroMessageIdAttribute)} (Type: {typeof(TView).FullName})");
        }

        if (typeof(TView).GetCustomAttributes(typeof(AeroAttribute), false).FirstOrDefault() is not AeroAttribute aeroAttr)
        {
            throw new ArgumentException($"The passed Aero view is required to be annotated with {nameof(AeroAttribute)} (Type: {typeof(TView).FullName})");
        }

        if (aeroAttr.AeroType != AeroGenTypes.View)
        {
            throw new ArgumentException($"The AeroType should be View to send View ScopeOut. Received {aeroAttr.AeroType} instead. (Type: {typeof(TView).FullName})");
        }

        if (!WireIds.TryGetGssWireIds(typeof(TView), GssProtocolVersion, out var wireTypecode, out _))
        {
            _logger.Error("Could not resolve GSS wire id for {Type} in protocol version {Version}", typeof(TView).FullName, GssProtocolVersion);
            return false;
        }

        // Generate and send
        Systems.TestDrive.TestDriveWire.OutboundView(_client, Type, "scope_out", null, typeof(TView).Name, entityId);
        var messageData = new Memory<byte>([]);
        return SendPacketMemory(entityId, 6, wireTypecode, ref messageData);
    }

    public bool SendScopeOut(ulong entityId, byte wireTypecode)
    {
        var messageData = new Memory<byte>([]);
        return SendPacketMemory(entityId, 6, wireTypecode, ref messageData);
    }

    public bool SendControllerRemoveByTypecode(ulong entityId, byte wireTypecode, ulong playerId)
    {
        var messageData = new Memory<byte>(new byte[8]);
        Serializer.WritePrimitive(playerId).CopyTo(messageData);
        return SendPacketMemory(entityId, 5, wireTypecode, ref messageData);
    }

    /// <summary>
    ///     Send a GSS Controller Keyframe message
    /// </summary>
    /// <typeparam name="TController">The Aero Class of AeroGenTypes.Controller</typeparam>
    /// <param name="controller">The Aero Controller</param>
    /// <param name="entityId">Id of the entity the View represents</param>
    /// <param name="playerId">Player id (?) used in controller messages</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="ArgumentException">The passed controller does not have the AeroMessageIdAttribute or AeroAttribute, or it is not a AeroGenTypes.Controller</exception>
    public bool SendControllerKeyframe<TController>(TController controller, ulong entityId, ulong playerId)
        where TController : class, IAero
    {
        if (typeof(TController).GetCustomAttributes(typeof(AeroMessageIdAttribute), false).FirstOrDefault() is not AeroMessageIdAttribute)
        {
            throw new ArgumentException($"The passed Aero controller is required to be annotated with {nameof(AeroMessageIdAttribute)} (Type: {typeof(TController).FullName})");
        }

        if (typeof(TController).GetCustomAttributes(typeof(AeroAttribute), false).FirstOrDefault() is not AeroAttribute aeroAttr)
        {
            throw new ArgumentException($"The passed Aero controller is required to be annotated with {nameof(AeroAttribute)} (Type: {typeof(TController).FullName})");
        }

        if (aeroAttr.AeroType != AeroGenTypes.Controller)
        {
            throw new ArgumentException($"The AeroType should be Controller to send Controller Keyframe. Received {aeroAttr.AeroType} instead. (Type: {typeof(TController).FullName})");
        }

        if (!WireIds.TryGetGssWireIds(typeof(TController), GssProtocolVersion, out var wireTypecode, out _))
        {
            _logger.Error("Could not resolve GSS wire id for {Type} in protocol version {Version}", typeof(TController).FullName, GssProtocolVersion);
            return false;
        }

        // Generate and send
        Systems.TestDrive.TestDriveWire.OutboundView(_client, Type, "keyframe", controller, typeof(TController).Name, entityId);
        controller.SerializeToMemory(out var packetMemory);
        var messageData = new Memory<byte>(new byte[8 + packetMemory.Length]);
        packetMemory.CopyTo(messageData[8..]);
        Serializer.WritePrimitive(playerId).CopyTo(messageData);
        return SendPacketMemory(entityId, 4, wireTypecode, ref messageData);
    }

    /// <summary>
    ///     Send a GSS Controller Remove message
    /// </summary>
    /// <typeparam name="TController">The Aero Class of AeroGenTypes.Controller</typeparam>
    /// <param name="controller">The Aero Controller</param>
    /// <param name="entityId">Id of the entity the View represents</param>
    /// <param name="playerId">Player id (?) used in controller messages</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="ArgumentException">The passed controller does not have the AeroMessageIdAttribute or AeroAttribute, or it is not a AeroGenTypes.Controller</exception>
    public bool SendControllerRemove<TController>(TController controller, ulong entityId, ulong playerId)
        where TController : class, IAero
    {
        if (typeof(TController).GetCustomAttributes(typeof(AeroMessageIdAttribute), false).FirstOrDefault() is not AeroMessageIdAttribute)
        {
            throw new ArgumentException($"The passed Aero controller is required to be annotated with {nameof(AeroMessageIdAttribute)} (Type: {typeof(TController).FullName})");
        }

        if (typeof(TController).GetCustomAttributes(typeof(AeroAttribute), false).FirstOrDefault() is not AeroAttribute aeroAttr)
        {
            throw new ArgumentException($"The passed Aero controller is required to be annotated with {nameof(AeroAttribute)} (Type: {typeof(TController).FullName})");
        }

        if (aeroAttr.AeroType != AeroGenTypes.Controller)
        {
            throw new ArgumentException($"The AeroType should be Controller to send Controller Keyframe. Received {aeroAttr.AeroType} instead. (Type: {typeof(TController).FullName})");
        }

        if (!WireIds.TryGetGssWireIds(typeof(TController), GssProtocolVersion, out var wireTypecode, out _))
        {
            _logger.Error("Could not resolve GSS wire id for {Type} in protocol version {Version}", typeof(TController).FullName, GssProtocolVersion);
            return false;
        }

        // Generate and send
        var messageData = new Memory<byte>(new byte[8]);
        Serializer.WritePrimitive(playerId).CopyTo(messageData);
        return SendPacketMemory(entityId, 5, wireTypecode, ref messageData);
    }

    /// <summary>
    ///     Send a Control, Matrix or Normal GSS Message
    /// </summary>
    /// <typeparam name="TNormal">The Aero class of AeroGenTypes.Normal</typeparam>
    /// <param name="message">The Aero message</param>
    /// <param name="entityId">For GSS Messages, Id of the entity the message is for</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="ArgumentException">The passed message does not have the AeroMessageIdAttribute, AeroAttribute, or it is not a AeroGenTypes.Normal</exception>
    public bool SendMessage<TNormal>(TNormal message, ulong entityId = 0)
        where TNormal : class, IAero
    {
        if (typeof(TNormal).GetCustomAttributes(typeof(AeroMessageIdAttribute), false).FirstOrDefault() is not AeroMessageIdAttribute aeroMessageIdAttribute)
        {
            throw new ArgumentException($"The passed package is required to be annotated with {nameof(AeroMessageIdAttribute)} (Type: {typeof(TNormal).FullName})");
        }

        if (typeof(TNormal).GetCustomAttributes(typeof(AeroAttribute), false).FirstOrDefault() is not AeroAttribute aeroAttr)
        {
            throw new ArgumentException($"The passed Aero controller is required to be annotated with {nameof(AeroAttribute)} (Type: {typeof(TNormal).FullName})");
        }

        if (aeroAttr.AeroType != AeroGenTypes.Normal)
        {
            throw new ArgumentException($"The AeroType should be Normal if it should be sent as a message. Received {aeroAttr.AeroType} instead. (Type: {typeof(TNormal).FullName})");
        }

        var type = aeroMessageIdAttribute.Typ;

        Systems.TestDrive.TestDriveWire.OutboundMessage(_client, Type, message, entityId);
        message.SerializeToMemory(out var packetMemory);

        switch (type)
        {
            case AeroMessageIdAttribute.MsgType.Matrix:
                if (!WireIds.TryGetMatrixWireId(typeof(TNormal), MatrixProtocolVersion, out var matrixMessageId))
                {
                    _logger.Error("Could not resolve Matrix wire id for {Type} in protocol version {Version}", typeof(TNormal).FullName, MatrixProtocolVersion);
                    return false;
                }

                return SendPacketMemoryMatrix(matrixMessageId, ref packetMemory);
            case AeroMessageIdAttribute.MsgType.GSS:
                if (!WireIds.TryGetGssWireIds(typeof(TNormal), GssProtocolVersion, out var typecode, out var gssMessageId))
                {
                    _logger.Error("Could not resolve GSS wire id for {Type} in protocol version {Version}", typeof(TNormal).FullName, GssProtocolVersion);
                    return false;
                }

                return SendPacketMemory(entityId, gssMessageId, typecode, ref packetMemory);
            case AeroMessageIdAttribute.MsgType.Control:
                return SendPacketMemoryMatrix((byte)aeroMessageIdAttribute.MessageId, ref packetMemory); // Everything's gonna be just fine
            default:
                throw new ArgumentException("Message type not implemented");
        }
    }

    public bool SendGssPreSerialized(ulong entityId, byte messageId, byte typecode, Memory<byte> packetToSend)
    {
        return SendPacketMemory(entityId, messageId, typecode, ref packetToSend);
    }

    /// <summary>
    ///     Send serialized data of a gss channel packet to the client
    /// </summary>
    /// <param name="entityId">Id of the entity the packet is for</param>
    /// <param name="messageId">Message Id relative to the typecode</param>
    /// <param name="typecode">Typecode of the entity matching the view or controller</param>
    /// <param name="packetToSend">Memory buffer</param>
    /// <param name="msgEnumType">Optionally, the enum type containing the message id may be specified for enhanced verbose-level logging</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    /// <exception cref="InvalidOperationException">If <see cref="msgEnumType" /> is not null and does not contain an element with a value equal to <see cref="messageId" /> </exception>
    private bool SendPacketMemory(ulong entityId,
                                  byte messageId,
                                  byte typecode,
                                  ref Memory<byte> packetToSend,
                                  Type? msgEnumType = null)
    {
        // Other players' parallel network ticks may broadcast into this same channel.
        // Keep sequence allocation, reliable tracking and enqueueing in one ordered operation.
        lock (_sendGate)
        {
            return SendPacketMemoryLocked(entityId, messageId, typecode, ref packetToSend, msgEnumType);
        }
    }

    private bool SendPacketMemoryLocked(ulong entityId,
                                        byte messageId,
                                        byte typecode,
                                        ref Memory<byte> packetToSend,
                                        Type? msgEnumType)
    {
        const int GssHeaderByteSize = 9;
        var headerLength = IsSequenced ? 4 : 2;
        var totalLength = headerLength + GssHeaderByteSize + packetToSend.Length;

        if (totalLength <= _maxPacketSize)
        {
            var buf = new byte[totalLength];
            var mem = new Memory<byte>(buf);

            // Copy payload
            packetToSend.CopyTo(mem[(headerLength + GssHeaderByteSize)..]);

            // Write 8-byte EntityId, overwrite byte 0 with typecode, and byte 8 with messageId
            Serializer.WritePrimitive(entityId).CopyTo(mem[headerLength..]);
            Serializer.WritePrimitive(typecode).CopyTo(mem[headerLength..]);
            Serializer.WritePrimitive(messageId).CopyTo(mem[(headerLength + 8)..]);

            // Write sequence number if sequenced
            ushort seqNumForPacket = 0;
            if (IsSequenced)
            {
                if (IsReliable)
                {
                    _logger.Verbose("<- {Channel} SeqNum =  {SeqNum}", Type, CurrentSequenceNumber);
                }

                seqNumForPacket = CurrentSequenceNumber;
                Serializer.WritePrimitive(Utils.SimpleFixEndianness(CurrentSequenceNumber)).CopyTo(mem.Slice(2, 2));
                unchecked
                {
                    CurrentSequenceNumber++;
                }
            }

            // Write GamePacketHeader
            var header = new GamePacketHeader(Type, 0, false, (ushort)totalLength);
            Serializer.WritePrimitive(Utils.SimpleFixEndianness(header.PacketHeader)).CopyTo(mem);

            if (msgEnumType == null)
            {
                _logger.Verbose("<-- {Channel}: Typecode = {Typecode} Entity = 0x{EntityId:X16} MsgID = 0x{MessageId:X2}",
                                Type,
                                typecode,
                                entityId,
                                messageId);
            }
            else
            {
                _logger.Verbose("<-- {Channel}: Typecode = {Typecode} Entity = 0x{EntityId:X16} MsgID = {Message} (0x{MessageId:X2})",
                                Type,
                                typecode,
                                entityId,
                                Enum.Parse(msgEnumType,
                                           Enum.GetName(msgEnumType, messageId) ?? throw new InvalidOperationException($"Message enum type {msgEnumType.FullName} has no element with a value of {messageId}")),
                                messageId);
            }

            if (IsReliable && IsSequenced)
            {
                _unackedPackets[seqNumForPacket] = new PendingReliablePacket
                {
                    SequenceNumber = seqNumForPacket,
                    Data = mem,
                    SentTime = DateTime.Now,
                    ResendCount = 0
                };
            }

            if (IsGSS)
            {
                _client.SequencedMessages.Enqueue(mem);
            }
            else
            {
                _outgoingPackets.Enqueue(mem);
            }

            return true;
        }

        var serializedData = new Memory<byte>(new byte[GssHeaderByteSize + packetToSend.Length]);
        packetToSend.CopyTo(serializedData[GssHeaderByteSize..]);

        Serializer.WritePrimitive(entityId).CopyTo(serializedData);

        // Intentionally overwrite first byte of Entity ID
        Serializer.WritePrimitive(typecode).CopyTo(serializedData);
        Serializer.WritePrimitive(messageId).CopyTo(serializedData[8..]);

        if (msgEnumType == null)
        {
            _logger.Verbose("<-- {Channel}: Typecode = {Typecode} Entity = 0x{EntityId:X16} MsgID = 0x{MessageId:X2}",
                            Type,
                            typecode,
                            entityId,
                            messageId);
        }
        else
        {
            _logger.Verbose("<-- {Channel}: Typecode = {Typecode} Entity = 0x{EntityId:X16} MsgID = {Message} (0x{MessageId:X2})",
                            Type,
                            typecode,
                            entityId,
                            Enum.Parse(msgEnumType,
                                       Enum.GetName(msgEnumType, messageId) ?? throw new InvalidOperationException($"Message enum type {msgEnumType.FullName} has no element with a value of {messageId}")),
                            messageId);
        }

        return Send(serializedData);
    }

    /// <summary>
    ///     Send serialized data of a matrix channel packet to the client
    /// </summary>
    /// <param name="messageId">Id of the matrix message being sent</param>
    /// <param name="packetMemory">Memory buffer</param>
    /// <param name="msgEnumType">Optionally, the enum type containing the message id may be specified for enhanced verbose-level logging</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    private bool SendPacketMemoryMatrix(byte messageId, ref Memory<byte> packetMemory, Type? msgEnumType = null)
    {
        const int HeaderByteSize = 1;
        var serializedData = new Memory<byte>(new byte[HeaderByteSize + packetMemory.Length]);
        packetMemory.CopyTo(serializedData[HeaderByteSize..]);
        Serializer.WritePrimitive(messageId).CopyTo(serializedData);
        return Send(serializedData);
    }

    /// <summary>
    ///     Send data to the client
    /// </summary>
    /// <param name="packetData">Memory buffer</param>
    /// <returns>true if the operation succeeded, false in all other cases</returns>
    public bool Send(Memory<byte> packetData)
    {
        lock (_sendGate)
        {
            return SendLocked(packetData);
        }
    }

    private bool SendLocked(Memory<byte> packetData)
    {
        var headerLength = 2;
        if (IsSequenced)
        {
            headerLength += 2;
        }

        if (Type == ChannelType.UnreliableGss && packetData.Length + headerLength > _maxPacketSize)
        {
            return _client.NetChannels[ChannelType.ReliableGss].Send(packetData);
        }

        while (packetData.Length > 0)
        {
            var length = Math.Min(packetData.Length + headerLength, _maxPacketSize);

            var t = new Memory<byte>(new byte[length]);
            packetData[..(length - headerLength)].CopyTo(t[headerLength..]);

            ushort seqNumForPacket = 0;
            if (IsSequenced)
            {
                if (IsReliable)
                {
                    _logger.Verbose("<- {Channel} SeqNum =  {SeqNum}", Type, CurrentSequenceNumber);
                }

                seqNumForPacket = CurrentSequenceNumber;
                Serializer.WritePrimitive(Utils.SimpleFixEndianness(seqNumForPacket)).CopyTo(t.Slice(2, 2));
                unchecked
                {
                    CurrentSequenceNumber++;
                }
            }

            var header = new GamePacketHeader(Type, 0, packetData.Length + headerLength > _maxPacketSize, (ushort)t.Length);
            var headerData = Serializer.WritePrimitive(Utils.SimpleFixEndianness(header.PacketHeader));
            headerData.CopyTo(t);

            if (IsReliable)
            {
                _unackedPackets[seqNumForPacket] = new PendingReliablePacket
                {
                    SequenceNumber = seqNumForPacket,
                    Data = t,
                    SentTime = DateTime.Now,
                    ResendCount = 0
                };
            }

            if (IsGSS)
            {
                _client.SequencedMessages.Enqueue(t);
            }
            else
            {
                _outgoingPackets.Enqueue(t);
            }

            packetData = packetData[(length - headerLength)..];
        }

        return true;
    }
}
