using System;
using System.Linq;
using GameServer.StaticDB;
using GameServer.Systems.Missions;
using PIN.Tests.Audit;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Round 9: real bounty board (SDB category-0 missions) and story NPC resolution.</summary>
[Collection("StaticDB")]
public sealed class Round9BountyNpcTests
{
    public Round9BountyNpcTests()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
    }

    [Fact]
    public void BountyOffers_AreRealBountyMissions_PerCategory_StablePerPeriod()
    {
        var now = new DateTime(2026, 9, 29, 10, 30, 0, DateTimeKind.Utc);
        foreach (var (category, count) in BountyBoard.Categories)
        {
            var offers = BountyBoard.Offers(0x1234_0000_0000_0100ul, category, now);
            Assert.Equal(count, offers.Count);
            Assert.All(offers, o => Assert.True(BountyBoard.IsBountyMission(o.MissionId)));
            Assert.Equal(offers, BountyBoard.Offers(0x1234_0000_0000_0100ul, category, now.AddMinutes(20)));
        }

        Assert.All(BountyBoard.SoloPool, p => Assert.Equal((uint)0, SDBInterface.GetMission(p.Id)!.Category));
        var json = BountyBoard.CategoryJson("Daily", now, [BountyBoard.ToJson(870, "Daily", false, "available")]);
        Assert.Contains("\"bountyDefId\":870", json);
        Assert.Contains("\"bountyType\":\"Daily\"", json);
    }

    [Fact]
    public void MeetObjectives_ResolveToPlacedStoryNpc_OrStayAutomatic()
    {
        var draper = MissionNpcs.Resolve(new ObjectiveProgress { Title = "Meet with Lieutenant Draper", Description = "Meet Lt. Draper at Accord HQ in Copa" });
        Assert.NotNull(draper);
        Assert.Equal(2478u, draper!.MonsterId);
        Assert.Equal(23u, draper.OutpostId);

        Assert.Equal(2578u, MissionNpcs.Resolve(new ObjectiveProgress { Title = "Speak to Sgt. LeVvy", Description = "Speak to Sergeant Levvy" })!.MonsterId);
        var unknown = new ObjectiveProgress { Title = "Meet with Old Man Bill", Description = "Meet with Ol' Man Bill" };
        Assert.Null(MissionNpcs.Resolve(unknown));
        Assert.True(MissionService.IsInternalScriptObjective(unknown));
        Assert.False(MissionService.IsInternalScriptObjective(new ObjectiveProgress { Title = "Meet with Lieutenant Draper" }));
    }

    [Fact]
    public void AmbientEncounters_CoverEveryBountyEncounterName_WithSdbMonsters()
    {
        string[] names = ["super bugs", "wounded tanken", "campfire", "aranha infestation", "crossfire", "firefight", "bandit cache", "brontodon carcass", "bird ambush", "loot pinata", "ambush", "captive civilian", "brontodon king"];
        foreach (var n in names)
        {
            var c = GameServer.Systems.Encounters.Encounters.AmbientEncounterCatalog.All.Single(e => e.Keyword == n);
            Assert.All(c.MonsterTypeIds, id => Assert.NotNull(SDBInterface.GetMonster(id)));
        }
    }

    [Fact]
    public void Holdout_WavesGrow_AndRewardsScale()
    {
        Assert.True(GameServer.Systems.Encounters.Encounters.HoldoutEncounter.WaveXp(5) > GameServer.Systems.Encounters.Encounters.HoldoutEncounter.WaveXp(1));
        Assert.True(GameServer.Systems.Encounters.Encounters.HoldoutEncounter.WaveCrystite(5) > GameServer.Systems.Encounters.Encounters.HoldoutEncounter.WaveCrystite(1));
    }
}

[Collection("StaticDB")]
public sealed class Round9ArcJobTests
{
    public Round9ArcJobTests()
    {
        Assert.True(PIN.Tests.Audit.AuditSdb.Available);
        _ = PIN.Tests.Audit.AuditSdb.Raw;
    }

    [Fact]
    public void JobBoard_Json_MatchesClientParser()
    {
        Assert.NotEmpty(ArcJobService.Jobs);
        var offers = ArcJobService.Offers(448, 10001, 20, new System.DateTime(2026, 9, 29, 0, 0, 0, System.DateTimeKind.Utc));
        Assert.InRange(offers.Count, 1, ArcJobService.JobsPerBoard);
        Assert.All(offers, j => Assert.Equal(448u, j.Zone));
        var json = ArcJobService.BoardJson(10001, offers, 0x5555_0000_0000_0100ul);
        Assert.StartsWith("{\"10001\":[{\"arc\":", json);
        Assert.Contains("\"pr\":true", json);
        Assert.Contains("\"rep\":true", json);
    }

    [Fact]
    public void SeasonalBounties_OnlyInTheirWindow()
    {
        var feb = new System.DateTime(2027, 2, 10, 12, 0, 0, System.DateTimeKind.Utc);
        var sep = new System.DateTime(2026, 9, 29, 12, 0, 0, System.DateTimeKind.Utc);
        Assert.Contains(BountyBoard.Pool(feb), p => p.Id == 1033);
        Assert.Contains(BountyBoard.Pool(feb), p => p.Id == 1037);
        Assert.DoesNotContain(BountyBoard.Pool(sep), p => p.Id == 1033 || p.Id == 1037);
        Assert.Contains(BountyBoard.Pool(sep), p => p.Id == 1046);
    }
}

public sealed class Round10JobProviderTests
{
    [Fact]
    public void ProvidersJson_MatchesClientKeys()
    {
        var json = ArcJobService.ProvidersJson([(123UL, 10001u, new System.Numerics.Vector3(1, 2, 3))]);
        Assert.Contains("\"added\":[{\"guid\":123,\"jobBoardId\":10001,\"location\":{\"x\":1,\"y\":2,\"z\":3}}]", json);
        Assert.Contains("\"removed\":[]", json);
    }
}
