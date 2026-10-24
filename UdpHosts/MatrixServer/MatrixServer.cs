using System;
using System.Threading;
using Aero.Protocol;
using MatrixServer.Packets;
using Serilog;
using Shared.Udp;

namespace MatrixServer;

internal class MatrixServer : PacketServer
{
    public MatrixServer(MatrixServerSettings matrixServerSettings,
                        ILogger logger)
        : base(matrixServerSettings.Port, logger)
    {
    }

    protected override void HandlePacket(Packet packet, CancellationToken ct)
    {
        // Release 2026-10-03: per-packet traces are attacker-controlled volume; keep them out of production logs.
        if (Logger.IsEnabled(Serilog.Events.LogEventLevel.Verbose))
        {
            Logger.Verbose("[MATRIX] Incoming packet from {RemoteEndpoint} (Length={Length}): {Hex}",
                packet.RemoteEndpoint, packet.PacketData.Length, Convert.ToHexString(packet.PacketData.Span));
        }

        if (packet.PacketData.Length < 4)
        {
            Logger.Debug("[MATRIX] Discarding malformed packet from {RemoteEndpoint}: length {Length} < 4 bytes.", packet.RemoteEndpoint, packet.PacketData.Length);
            return;
        }

        try
        {
            var mem = packet.PacketData;
            var socketId = Deserializer.ReadStruct<uint>(mem);
            if (socketId != 0)
            {
                Logger.Debug("[MATRIX] Dropping packet with non-zero SocketID {SocketId:X8} from {RemoteEndpoint}", socketId, packet.RemoteEndpoint);
                return;
            }

            var matrixPkt = Deserializer.ReadStruct<MatrixPacketBase>(mem);
            Logger.Debug("[MATRIX] Packet type '{Type}' from {RemoteEndpoint}", matrixPkt.Type, packet.RemoteEndpoint);

            switch (matrixPkt.Type)
            {
                case "POKE":
                    var nextSocketId = GenerateSocketId();
                    Logger.Information("[MATRIX] Assigning SocketID [{SocketID:X8}] to [{RemoteEndpoint}]", nextSocketId, packet.RemoteEndpoint);

                    var poke = Deserializer.ReadStruct<MatrixPacketPoke>(mem);
                    var knownProtocol = ProtocolVersions.TryGetMatrixVersion(poke.ProtocolVersion, out var matrixVersion);
                    if (!knownProtocol)
                    {
                        Logger.Warning("[MATRIX] SocketID [{SocketID:X8}] Unknown ProtocolVersion: {ProtocolVersion}", poke.SocketID, poke.ProtocolVersion);
                    }
                    else
                    {
                        Logger.Information("[MATRIX] SocketID [{SocketID:X8}] Matrix Protocol {MatrixVersion} ({ProtocolVersion})", nextSocketId, matrixVersion, poke.ProtocolVersion);
                    }

                    var hehe = new MatrixPacketHehe(nextSocketId);
                    Logger.Information("[MATRIX] Sending HEHE with SocketID [{SocketID:X8}] to {RemoteEndpoint}", nextSocketId, packet.RemoteEndpoint);
                    _ = SendAsync(Serializer.WriteStruct(hehe), packet.RemoteEndpoint);
                    break;
                case "KISS":
                    var kiss = Deserializer.ReadStruct<MatrixPacketKiss>(mem);
                    var knownStreamingProtocol = ProtocolVersions.TryGetGssVersion(kiss.StreamingProtocolVersion, out var gssVersion);
                    if (!knownStreamingProtocol)
                    {
                        Logger.Warning("[MATRIX] SocketID [{SocketID:X8}] Unknown StreamingProtocolVersion {StreamingProtocolVersion}", kiss.ReceivedSocketID, kiss.StreamingProtocolVersion);
                    }
                    else
                    {
                        Logger.Information("[MATRIX] SocketID [{SocketID:X8}] GSS Protocol {GssVersion} ({StreamingProtocolVersion})", kiss.ReceivedSocketID, gssVersion, kiss.StreamingProtocolVersion);
                    }

                    var gamePort = Shared.Common.PublicPorts.GameServer();
                    var hugg = new MatrixPacketHugg(1, gamePort);
                    Logger.Information("[MATRIX] Sending HUGG (GameServerPort={Port}) to {RemoteEndpoint}", gamePort, packet.RemoteEndpoint);
                    _ = SendAsync(Serializer.WriteStruct(hugg), packet.RemoteEndpoint);
                    break;
                case "ABRT":
                    var abrt = Deserializer.ReadStruct<MatrixPacketAbrt>(mem);
                    Logger.Information("[MATRIX] Received abort with reason: {AbortCode} from {RemoteEndpoint}", abrt.Code, packet.RemoteEndpoint);
                    break;
                default:
                    Logger.Debug("[MATRIX] Unknown Matrix Packet Type: '{Type}' ({Length} bytes) from {RemoteEndpoint}",
                        matrixPkt.Type, packet.PacketData.Length, packet.RemoteEndpoint);
                    return;
            }
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "[MATRIX] Failed to deserialize matrix packet from {RemoteEndpoint}", packet.RemoteEndpoint);
        }
    }

    /// <summary>
    /// Release 2026-10-03: the inherited generator produced 0xFF00FFxx, i.e. only 256 identifiers. The game server
    /// keys sessions by this value, so concurrent players collided and any peer could enumerate every session.
    /// The value is opaque to the client: use 32 cryptographically random bits, never 0 (reserved for Matrix).
    /// </summary>
    internal static uint GenerateSocketId()
    {
        uint id;
        do
        {
            id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4));
        }
        while (id == 0);

        return id;
    }
}