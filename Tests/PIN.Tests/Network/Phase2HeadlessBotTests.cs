using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Aero.Protocol;
using MatrixServer.Packets;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Network;

public class Phase2HeadlessBotTests
{
    private class HeadlessUdpBot
    {
        private readonly IPEndPoint _matrixEndpoint;
        private readonly UdpClient _udpClient;
        public uint SocketId { get; private set; }
        public int GameServerPort { get; private set; }

        public HeadlessUdpBot(IPEndPoint matrixEndpoint)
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

            // 2. Receive HEHE
            var receiveTask = _udpClient.ReceiveAsync();
            if (await Task.WhenAny(receiveTask, Task.Delay(2000, ct)) != receiveTask)
                return false; // Timeout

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

            // 4. Receive HUGG
            receiveTask = _udpClient.ReceiveAsync();
            if (await Task.WhenAny(receiveTask, Task.Delay(2000, ct)) != receiveTask)
                return false;

            var huggResult = await receiveTask;
            var hugg = Deserializer.ReadStruct<MatrixPacketHugg>(huggResult.Buffer);
            if (hugg.Type != "HUGG") return false;
            GameServerPort = hugg.GameServerPort;

            return true;
        }

        public async Task SendBaseControllerSyncAsync()
        {
            // Spoof GameServer Packet: [SocketId 4 bytes] + [GSS Envelope] + [MovementInput]
            // We just send dummy bytes representing a MovementInput for stress-testing GameServer routing
            var movementBytes = new byte[20];

            // Allocate payload
            var payload = new byte[4 + 1 + movementBytes.Length];

            // GameServer expects SocketId in first 4 bytes
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), SocketId); 

            // Envelope - dummy channel (4 = ReliableGSS)
            payload[4] = 0x04; 

            movementBytes.CopyTo(payload.AsSpan(5));

            var targetEndpoint = new IPEndPoint(_matrixEndpoint.Address, GameServerPort);
            await _udpClient.SendAsync(payload, payload.Length, targetEndpoint);
        }
    }

    [Fact]
    public async Task HybridQa_Phase2_NetworkBot_StressTest()
    {
        // Actually spin up a MatrixServer locally to test the UDP handshake
        var settings = new global::MatrixServer.MatrixServerSettings { Port = 25000 };
        var logger = new Serilog.LoggerConfiguration().CreateLogger();
        var server = new global::MatrixServer.MatrixServer(settings, logger);
        
        var serverTask = Task.Run(() => server.Run());

        // Wait a brief moment for the server to bind
        await Task.Delay(100);

        var matrixEndpoint = new IPEndPoint(IPAddress.Loopback, 25000);

        var bots = new List<HeadlessUdpBot>();
        var handshakeTasks = new List<Task<bool>>();
        for (int i = 0; i < 100; i++)
        {
            var bot = new HeadlessUdpBot(matrixEndpoint);
            bots.Add(bot);
            handshakeTasks.Add(bot.RunHandshakeAsync(CancellationToken.None));
        }

        // We assert all 100 sockets completed the handshake
        var results = await Task.WhenAll(handshakeTasks);
        foreach(var res in results)
        {
            Assert.True(res, "Handshake failed for a bot.");
        }

        // Clean up
        server.RequestStop();
        await serverTask;
    }
}
