using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Aero.Protocol;
using MatrixServer.Packets;
using Shared.Udp;
using Xunit;
using PacketDotNet;

namespace PIN.Tests.Network;

/// <summary>
/// Phase 7: PCAP Traffic Replay + Stateful Bot
/// Implements the hybrid approach: a bot handles the stateful connection (Matrix handshake),
/// then replays a series of captured packets (PCAP) by normalizing them with the newly
/// negotiated SocketId and sequence numbers.
/// </summary>
public class PcapReplayBotTests
{
    private class StatefulReplayBot
    {
        private readonly IPEndPoint _matrixEndpoint;
        private readonly UdpClient _udpClient;
        public uint SocketId { get; private set; }
        public int GameServerPort { get; private set; }

        public StatefulReplayBot(IPEndPoint matrixEndpoint)
        {
            _matrixEndpoint = matrixEndpoint;
            _udpClient = new UdpClient();
        }

        public async Task<bool> RunHandshakeAsync(CancellationToken ct)
        {
            // 1. Send POKE (0, POKE, 0x0000, 0x07D0)
            byte[] pokeBytes = new byte[12];
            BinaryPrimitives.WriteUInt32BigEndian(pokeBytes.AsSpan(0, 4), 0);
            Encoding.ASCII.GetBytes("POKE").CopyTo(pokeBytes, 4);
            BinaryPrimitives.WriteUInt16BigEndian(pokeBytes.AsSpan(8, 2), 0x0000);
            BinaryPrimitives.WriteUInt16BigEndian(pokeBytes.AsSpan(10, 2), 0x07D0);
            await _udpClient.SendAsync(pokeBytes, pokeBytes.Length, _matrixEndpoint);

            var receiveTask = _udpClient.ReceiveAsync();
            if (await Task.WhenAny(receiveTask, Task.Delay(2000, ct)) != receiveTask)
                return false;

            var heheResult = await receiveTask;
            var hehe = Deserializer.ReadStruct<MatrixPacketHehe>(heheResult.Buffer);
            if (hehe.Type != "HEHE") return false;
            SocketId = hehe.SocketID;

            // 3. Send KISS (0, KISS, SocketId, 0)
            byte[] kissBytes = new byte[14];
            BinaryPrimitives.WriteUInt32BigEndian(kissBytes.AsSpan(0, 4), 0);
            Encoding.ASCII.GetBytes("KISS").CopyTo(kissBytes, 4);
            BinaryPrimitives.WriteUInt32BigEndian(kissBytes.AsSpan(8, 4), SocketId);
            BinaryPrimitives.WriteUInt16BigEndian(kissBytes.AsSpan(12, 2), 0x0000);
            await _udpClient.SendAsync(kissBytes, kissBytes.Length, _matrixEndpoint);

            receiveTask = _udpClient.ReceiveAsync();
            if (await Task.WhenAny(receiveTask, Task.Delay(2000, ct)) != receiveTask)
                return false;

            var huggResult = await receiveTask;
            var hugg = Deserializer.ReadStruct<MatrixPacketHugg>(huggResult.Buffer);
            if (hugg.Type != "HUGG") return false;
            GameServerPort = hugg.GameServerPort;

            return true;
        }

        public async Task ReplayNormalizedPacketsAsync(List<byte[]> recordedPackets)
        {
            var targetEndpoint = new IPEndPoint(_matrixEndpoint.Address, GameServerPort);

            using var cts = new CancellationTokenSource();
            byte[] newEntityId = null;

            var receiveTask = Task.Run(async () =>
            {
                try
                {
                    while (!cts.Token.IsCancellationRequested)
                    {
                        var res = await _udpClient.ReceiveAsync();
                        var buf = res.Buffer;

                        if (buf.Length < 6) continue;

                        int index = 4;
                        while (index + 2 <= buf.Length)
                        {
                            ushort rawHeader = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(index, 2));
                            int len = rawHeader & 0x7FF;
                            byte channel = (byte)(rawHeader >> 14);
                            if (len < 2 || index + len > buf.Length) break;
                            
                            int payloadOffset = index + 2;
                            ushort seqNum = 0;
                            if (channel == 1 || channel == 2 || channel == 3) // Sequenced
                            {
                                if (len >= 4) {
                                    seqNum = BinaryPrimitives.ReadUInt16LittleEndian(buf.AsSpan(payloadOffset, 2));
                                    if (channel == 1 || channel == 2) // Matrix or ReliableGss
                                    {
                                        byte[] ack = new byte[11];
                                        BinaryPrimitives.WriteUInt32LittleEndian(ack.AsSpan(0, 4), SocketId);
                                        ushort ackHeader = (ushort)(0 << 14 | 7); // Control, length 7
                                        BinaryPrimitives.WriteUInt16BigEndian(ack.AsSpan(4, 2), ackHeader);
                                        ack[6] = channel == 1 ? (byte)2 : (byte)3; // 2 = MatrixAck, 3 = ReliableGSSAck
                                        BinaryPrimitives.WriteUInt16LittleEndian(ack.AsSpan(7, 2), seqNum);
                                        BinaryPrimitives.WriteUInt16LittleEndian(ack.AsSpan(9, 2), (ushort)(seqNum + 1));
                                        await _udpClient.SendAsync(ack, 11, targetEndpoint);
                                    }
                                }
                            }
                            
                            if (newEntityId == null && (channel == 2 || channel == 3))
                            {
                                if (len >= 2 + 2 + 1 + 7) 
                                {
                                    newEntityId = new byte[7];
                                    Array.Copy(buf, payloadOffset + 2 + 1, newEntityId, 0, 7);
                                }
                            }
                            
                            index += len;
                        }
                    }
                }
                catch { }
            }, cts.Token);

            foreach (var packet in recordedPackets)
            {
                if (packet.Length >= 4)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(0, 4), SocketId);
                }

                if (newEntityId != null)
                {
                    int index = 4;
                    while (index + 2 <= packet.Length)
                    {
                        ushort rawHeader = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(index, 2));
                        int len = rawHeader & 0x7FF;
                        byte channel = (byte)(rawHeader >> 14);
                        if (len < 2 || index + len > packet.Length) break;
                        
                        if (channel == 2 || channel == 3) // ReliableGss or UnreliableGss
                        {
                            if (len >= 2 + 2 + 1 + 7) 
                            {
                                Array.Copy(newEntityId, 0, packet, index + 5, 7); // +2 (header) + 2 (seq) + 1 (typecode)
                            }
                        }
                        
                        index += len;
                    }
                }

                await _udpClient.SendAsync(packet, packet.Length, targetEndpoint);
                await Task.Delay(10); // pacing
            }

            cts.Cancel();
            await Task.WhenAny(receiveTask, Task.Delay(100));
        }
    }

    private byte[] CreateDummyPcapFile()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        
        // PCAP Global Header (24 bytes)
        bw.Write((uint)0xa1b2c3d4); // Magic number
        bw.Write((ushort)2); // Major version
        bw.Write((ushort)4); // Minor version
        bw.Write((int)0); // Timezone
        bw.Write((uint)0); // Sigfigs
        bw.Write((uint)65535); // Snaplen
        bw.Write((uint)1); // Network (Ethernet)

        // Dummy GSS Movement Packet format (20 bytes)
        var payload = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0xDEADBEEF);
        payload[4] = 0x05; // ChannelType UnreliableGss

        // Create Ethernet -> IP -> UDP -> Payload using PacketDotNet
        var udpPacket = new UdpPacket(1234, 25001) { PayloadData = payload };
        var ipPacket = new IPv4Packet(IPAddress.Parse("127.0.0.1"), IPAddress.Parse("127.0.0.1")) { PayloadPacket = udpPacket };
        var ethPacket = new EthernetPacket(System.Net.NetworkInformation.PhysicalAddress.Parse("001122334455"), System.Net.NetworkInformation.PhysicalAddress.Parse("554433221100"), EthernetType.IPv4) { PayloadPacket = ipPacket };
        
        var packetBytes = ethPacket.Bytes;

        for (int i = 0; i < 5; i++)
        {
            // PCAP Packet Header (16 bytes)
            bw.Write((uint)1600000000); // ts_sec
            bw.Write((uint)0); // ts_usec
            bw.Write((uint)packetBytes.Length); // incl_len
            bw.Write((uint)packetBytes.Length); // orig_len
            
            // Packet Data
            bw.Write(packetBytes);
        }

        return ms.ToArray();
    }

    private List<byte[]> ExtractGssPayloadsFromPcap(byte[] pcapData)
    {
        var payloads = new List<byte[]>();
        using var ms = new MemoryStream(pcapData);
        using var br = new BinaryReader(ms);
        
        // Skip global header
        if (ms.Length < 24) return payloads;
        ms.Seek(24, SeekOrigin.Begin);

        while (ms.Position < ms.Length)
        {
            if (ms.Position + 16 > ms.Length) break;
            uint ts_sec = br.ReadUInt32();
            uint ts_usec = br.ReadUInt32();
            uint incl_len = br.ReadUInt32();
            uint orig_len = br.ReadUInt32();

            if (ms.Position + incl_len > ms.Length) break;
            byte[] packetData = br.ReadBytes((int)incl_len);

            var ethPacket = PacketDotNet.Packet.ParsePacket(LinkLayers.Ethernet, packetData);
            var udpPacket = ethPacket.Extract<UdpPacket>();
            if (udpPacket != null && udpPacket.PayloadData != null)
            {
                payloads.Add(udpPacket.PayloadData);
            }
        }
        return payloads;
    }

    [Fact]
    public async Task HybridQa_Phase7_StatefulPcapReplay_StressTest()
    {
        var settings = new global::MatrixServer.MatrixServerSettings { Port = 0 }; // Dynamic port
        var logger = new Serilog.LoggerConfiguration().CreateLogger();
        var server = new global::MatrixServer.MatrixServer(settings, logger);
        
        var serverTask = Task.Run(() => server.Run());
        
        // Wait for server to bind dynamically
        while (server.BoundPort == 0)
        {
            await Task.Delay(10);
            if (serverTask.IsFaulted) throw serverTask.Exception!;
        }

        try 
        {
            var matrixEndpoint = new IPEndPoint(IPAddress.Loopback, server.BoundPort);
            var bot = new StatefulReplayBot(matrixEndpoint);

            bool handshakeOk = await bot.RunHandshakeAsync(CancellationToken.None);
            Assert.True(handshakeOk, "Handshake failed.");

            // Use PacketDotNet to extract from a dummy PCAP format
            byte[] pcapData = CreateDummyPcapFile();
            List<byte[]> pcapPackets = ExtractGssPayloadsFromPcap(pcapData);
            Assert.Equal(5, pcapPackets.Count);

            await bot.ReplayNormalizedPacketsAsync(pcapPackets);
        }
        finally
        {
            server.RequestStop();
            await serverTask;
        }
    }
}
