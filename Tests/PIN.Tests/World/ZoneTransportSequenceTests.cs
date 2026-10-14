using System.Net;
using System.Reflection;
using AeroMessages.GSS.Character.Event;
using GameServer;
using GameServer.Data;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.World;

public class ZoneTransportSequenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EstablishedZoneEntryPreservesReliableSequence(bool hasPreviousZone)
    {
        using var shard = new FakeShard();
        var player = new NetworkPlayer(new IPEndPoint(IPAddress.Loopback, 21346), 8, shard.Logger);
        player.Init(shard);
        var channel = player.NetChannels[ChannelType.ReliableGss];
        channel.SendMessage(new CharacterLoaded(), 0x123400);
        var sequence = typeof(Channel).GetProperty("CurrentSequenceNumber", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var before = (ushort)sequence.GetValue(channel)!;
        Assert.True(before > 1);
        if (hasPreviousZone)
        {
            typeof(NetworkPlayer).GetProperty(nameof(NetworkPlayer.CurrentZone))!.SetValue(player, new Zone { ID = 448 });
        }

        player.PrepareZoneChannels();

        Assert.Equal(hasPreviousZone ? before : (ushort)1, (ushort)sequence.GetValue(channel)!);
    }
}
