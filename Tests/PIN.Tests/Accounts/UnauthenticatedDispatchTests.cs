using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using Aero.Protocol;
using GameServer;
using GameServer.Data;
using GameServer.Enums;
using GameServer.Packets;
using PIN.Tests.TestHelpers;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Accounts;

// One collection for every test that sets the static LocalCharacterPersistence.CustomStoragePath: in different
// collections xUnit ran them in parallel and they overwrote each other's storage path (flaky lifecycle tests).
[Collection("StaticDB")]
public class UnauthenticatedDispatchTests
{
    [Fact]
    public void StrictSocket_RejectsGameplayAndZoneEntryBeforeLogin()
    {
        var previous = LocalCharacterPersistence.CustomStoragePath;
        var root = Path.Combine(Path.GetTempPath(), "pin-dispatch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "accounts.json"), "{\"Mode\":\"strict\"}");
            File.WriteAllText(Path.Combine(root, "characters.json"), "[]");
            LocalCharacterPersistence.CustomStoragePath = Path.Combine(root, "characters.json");
            using var shard = new FakeShard();
            var player = new TestPlayer(shard);
            var sink = new Events();
            var client = new Client(new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger());
            client.Init(player, shard, shard);
            Dispatch(client, "GSS_PacketAvailable", new byte[9]);
            Dispatch(client, "Matrix_PacketAvailable", new[] { (byte)MatrixTables.GetMessageId(shard.Settings.MatrixProtocolVersion, MatrixMessage.EnterZoneAck) });
            Assert.Equal(IPlayer.PlayerStatus.Connected, player.Status);
            Assert.Equal(2, sink.Values.Count);
            Assert.All(sink.Values, value => Assert.Contains("before account authentication", value.RenderMessage()));
        }
        finally
        {
            LocalCharacterPersistence.CustomStoragePath = previous;
            Directory.Delete(root, true);
        }
    }

    private static void Dispatch(NetworkClient client, string method, byte[] data)
        => typeof(NetworkClient).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(client, new object[] { new GamePacket(default, data) });

    private sealed class Client : NetworkClient
    {
        public Client(ILogger logger) : base(new IPEndPoint(IPAddress.Loopback, 12345), 123, logger) { }
    }

    private sealed class Events : ILogEventSink
    {
        public List<LogEvent> Values { get; } = new();
        public void Emit(LogEvent value) => Values.Add(value);
    }
}
