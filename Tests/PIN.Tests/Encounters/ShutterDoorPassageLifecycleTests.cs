using System.Numerics;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

public class ShutterDoorPassageLifecycleTests
{
    private static (FakeShard Shard, TestPlayer Player, CharacterEntity Character, DeployableEntity Door) Setup()
    {
        var shard = new FakeShard { Abilities = null! };
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 0x7100) { Position = Vector3.Zero };
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        shard.Clients[player.SocketId] = player;
        var door = new DeployableEntity(shard, 0x7200, 0, 0) { Position = new Vector3(2, 0, 0) };
        return (shard, player, character, door);
    }

    [Fact]
    public void CarryWaitsThreeSeconds_AndOccursOnlyOnce()
    {
        var (shard, player, character, door) = Setup();
        var passage = new ShutterDoorPassage(shard, 0x7300, player, door);
        passage.OnUpdate(shard.CurrentTimeLong + 2999);
        Assert.Equal(Vector3.Zero, character.Position);
        passage.OnUpdate(shard.CurrentTimeLong + 3000);
        Assert.NotEqual(Vector3.Zero, character.Position);
        character.Position = new Vector3(9, 9, 9);
        passage.OnUpdate(shard.CurrentTimeLong + 6000);
        Assert.Equal(new Vector3(9, 9, 9), character.Position);
        Assert.False(passage.IsActiveFor(character));
    }

    [Fact]
    public void CleanupPreservesPreviousAndNewerRestrictions()
    {
        var (shard, player, character, door) = Setup();
        var weapon = PermissionFlagsData.CharacterPermissionFlags.weapon;
        var abilities = PermissionFlagsData.CharacterPermissionFlags.abilities;
        var movement = PermissionFlagsData.CharacterPermissionFlags.movement;
        character.SetPermissionFlag(weapon, false);
        var passage = new ShutterDoorPassage(shard, 0x7300, player, door);
        character.SetPermissionFlag(abilities, false); // New owner even though value already false.
        passage.OnFailure();
        Assert.False(character.CurrentPermissions[weapon]);
        Assert.False(character.CurrentPermissions[abilities]);
        Assert.True(character.CurrentPermissions[movement]);
        var version = character.GetPermissionWriteVersion(movement);
        passage.OnFailure();
        passage.OnUpdate(shard.CurrentTimeLong + 5000);
        Assert.Equal(version, character.GetPermissionWriteVersion(movement));
        Assert.Equal(Vector3.Zero, character.Position);
    }

    [Theory]
    [InlineData(CharacterStateData.CharacterStatus.Dead)]
    [InlineData(CharacterStateData.CharacterStatus.Incapacitated)]
    public void DeathOrBleedoutCancelsCarryBeforeDeadline(CharacterStateData.CharacterStatus status)
    {
        var (shard, player, character, door) = Setup();
        var passage = new ShutterDoorPassage(shard, 0x7300, player, door);
        character.SetCharacterState(status, shard.CurrentTime);
        var weapon = PermissionFlagsData.CharacterPermissionFlags.weapon;
        character.SetPermissionFlag(weapon, false); // Lifecycle owns the newer restriction.

        passage.OnUpdate(shard.CurrentTimeLong + 1);
        Assert.False(passage.IsActiveFor(character));
        passage.OnUpdate(shard.CurrentTimeLong + 3000);
        Assert.Equal(Vector3.Zero, character.Position);
        Assert.False(character.CurrentPermissions[weapon]);
        Assert.Equal(status, character.CharacterStatus);
    }

    [Theory]
    [InlineData("transfer")]
    [InlineData("disconnect")]
    [InlineData("replace")]
    [InlineData("departure")]
    [InlineData("zone")]
    public void DepartedOrReplacedPlayerIsNeverCarried(string reason)
    {
        var (shard, player, character, door) = Setup();
        var passage = new ShutterDoorPassage(shard, 0x7300, player, door);
        switch (reason)
        {
            case "transfer": player.ReassignShard(new FakeShard()); break;
            case "disconnect": shard.Clients.Remove(player.SocketId); break;
            case "replace": player.CharacterEntity = new CharacterEntity(shard, 0x7400); break;
            case "departure": passage.Participants.Clear(); break;
            case "zone": shard.ZoneId = 1030; break;
        }

        // Cancellation must happen on the first tick, before the carry deadline.
        passage.OnUpdate(shard.CurrentTimeLong + 1);
        Assert.False(passage.IsActiveFor(character));
        passage.OnUpdate(shard.CurrentTimeLong + 3000);
        Assert.Equal(Vector3.Zero, character.Position);
        Assert.True(character.CurrentPermissions[PermissionFlagsData.CharacterPermissionFlags.movement]);
    }
}
