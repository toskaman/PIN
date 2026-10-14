using GameServer.Entities.Character;
using GameServer.Systems.Combat;
using GameServer.Systems.Missions;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>
/// BUG-0079: objectives that used to complete by keyword guessing now need the right trigger.
/// </summary>
public class ObjectiveTriggerTests
{
    [Fact]
    public void DefendObjectives_AreNoLongerTreatedAsKillObjectives()
    {
        // Mission 473's real objective text.
        const string defendTitle = "Defend the Accord Thumpers";
        const string defendDescription = "Defend the Accord's Thumpers for 3 Minutes";

        Assert.False(MissionService.IsKillObjective(defendTitle), "Defending is not killing");
        Assert.True(MissionService.IsDefendObjective(defendTitle));
        Assert.Equal(180_000u, MissionService.GetDefendDurationMs(defendTitle, defendDescription));
    }

    [Theory]
    [InlineData("Defend the Relay for 5 Minutes", 300_000u)]
    [InlineData("Hold the position for 90 seconds", 90_000u)]
    [InlineData("Protect the convoy", 180_000u)] // no duration stated -> classic default
    public void DefendDuration_IsReadFromTheObjectiveText(string title, uint expectedMs)
    {
        Assert.Equal(expectedMs, MissionService.GetDefendDurationMs(title, string.Empty));
    }

    [Fact]
    public void KillObjectives_StillRecogniseTheUsualVerbs()
    {
        Assert.True(MissionService.IsKillObjective("Kill 5 Chosen Soldiers"));
        Assert.True(MissionService.IsKillObjective("Destroy the Chosen Artillery"));
        Assert.True(MissionService.IsKillObjective("Eliminate the Bandit Leader"));
        Assert.False(MissionService.IsKillObjective("Speak to Corporal Platt"));
    }

    [Theory]
    [InlineData("Kill 5 Chosen Soldiers", FactionHostility.FactionGroup.Chosen)]
    [InlineData("Plant Explosives on Chosen Strifebringers", FactionHostility.FactionGroup.Chosen)]
    [InlineData("Eliminate the Bandit Leader", FactionHostility.FactionGroup.Bandit)]
    [InlineData("Cull the Aranha nest", FactionHostility.FactionGroup.Wildlife)]
    public void TargetFaction_IsResolvedFromTheObjectiveText(string title, FactionHostility.FactionGroup expected)
    {
        Assert.Equal(expected, MissionService.ResolveTargetFactionGroup(title));
    }

    [Fact]
    public void ObjectivesThatNameNoEnemy_AcceptAnyKill()
    {
        Assert.Null(MissionService.ResolveTargetFactionGroup("Clear the area"));

        var shard = new FakeShard();
        var victim = new CharacterEntity(shard, 5001, null);

        Assert.True(MissionService.KillCreditMatchesObjective("Clear the area", string.Empty, victim));
    }

    [Fact]
    public void KillingTheWrongFaction_DoesNotCreditTheObjective()
    {
        var shard = new FakeShard();

        var wildlife = new CharacterEntity(shard, 5002, null);
        wildlife.SetHostilityInfo(new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 5 // Monster -> Wildlife
        });

        var chosen = new CharacterEntity(shard, 5003, null);
        chosen.SetHostilityInfo(new AeroMessages.GSS.HostilityInfoData
        {
            Flags = AeroMessages.GSS.HostilityInfoData.HostilityFlags.Faction,
            FactionId = 2 // Chosen
        });

        Assert.False(MissionService.KillCreditMatchesObjective("Kill 5 Chosen Soldiers", string.Empty, wildlife));
        Assert.True(MissionService.KillCreditMatchesObjective("Kill 5 Chosen Soldiers", string.Empty, chosen));
    }
}
