using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Requirement;
using GameServer.Systems.Missions;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Spawners;

public class StoryInstanceZoneRequirementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Taken_AllowsAdventureGatedEffectsForNpcAndPlayer(bool playerControlled)
    {
        using var shard = new FakeShard { ZoneId = 1099 };
        var character = new CharacterEntity(shard, 1001);
        if (playerControlled)
        {
            character.Player = new TestPlayer { CurrentZone = new Zone { ID = 1099 } };
        }

        var command = new RequireZoneTypeCommand(new RequireZoneTypeCommandDef { Adventure = 1 });
        var result = new CommandResult();
        command.Execute(new Context(shard, character), ref result);

        Assert.True(result.Success);
    }

    [Fact]
    public void EveryMappedStoryInstance_IsEligibleForAdventureGatedEffects()
    {
        foreach (var zoneId in MissionService.ZoneToMissionMap.Keys)
        {
            Assert.Contains(zoneId, Zone.AdventureZones);
        }
    }

    [Theory]
    [InlineData(448u)]
    [InlineData(1030u)]
    [InlineData(162u)]
    public void OpenWorld_DoesNotPassAdventureOnlyRequirement(uint zoneId)
    {
        using var shard = new FakeShard { ZoneId = zoneId };
        var character = new CharacterEntity(shard, 1001);
        var command = new RequireZoneTypeCommand(new RequireZoneTypeCommandDef { Adventure = 1 });
        var result = new CommandResult();
        command.Execute(new Context(shard, character), ref result);

        Assert.False(result.Success);
    }
}
