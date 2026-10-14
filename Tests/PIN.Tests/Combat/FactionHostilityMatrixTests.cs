using System.Collections.Generic;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.Combat;
using Xunit;

namespace PIN.Tests.Combat;

[Collection("StaticDB")]
public class FactionHostilityMatrixTests
{
    public FactionHostilityMatrixTests()
    {
        EnsureSDBLoaded();
    }

    private static void EnsureSDBLoaded()
    {
        var sdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
        if (System.IO.File.Exists(sdbPath) && GameServer.StaticDB.SDBInterface.GetMonster(528) == null)
        {
            var sdb = new FauFau.Formats.StaticDB();
            sdb.Read(sdbPath);
            GameServer.StaticDB.SDBInterface.Init(sdb);
        }
    }

    [Fact]
    public void Native_Wildlife_NeverInfights()
    {
        var hostility = new FactionHostility();

        // Gaea Wildlife (7) vs Gaea Wildlife (7) (e.g. Aranha vs Thresher)
        Assert.False(hostility.IsHostileFaction(7, 7));
        Assert.True(hostility.IsFriendlyFaction(7, 7));

        // Generic Monster (5) vs Generic Monster (5)
        Assert.False(hostility.IsHostileFaction(5, 5));
        Assert.True(hostility.IsFriendlyFaction(5, 5));
    }

    [Fact]
    public void Bandits_Versus_Bandits_NeverInfights()
    {
        var hostility = new FactionHostility();

        // Bandit (8) vs Tanken (17)
        Assert.False(hostility.IsHostileFaction(8, 17));

        // Tanken (17) vs Black Hills Bandits (22)
        Assert.False(hostility.IsHostileFaction(17, 22));

        // Rebels (45) vs Reapers (46)
        Assert.False(hostility.IsHostileFaction(45, 46));
    }

    [Fact]
    public void Wildlife_And_Bandits_DoNotInfightAmbiently()
    {
        var hostility = new FactionHostility();

        // Wildlife (7) vs Bandit (8)
        Assert.False(hostility.IsHostileFaction(7, 8));

        // Wildlife (7) vs Tanken Bandit (17)
        Assert.False(hostility.IsHostileFaction(7, 17));

        // Bandit (8) vs Chosen (2)
        Assert.False(hostility.IsHostileFaction(8, 2));

        // Canon SDB: Chosen (2) exterminate native Earth wildlife (7)
        Assert.True(hostility.IsHostileFaction(2, 7));
        Assert.True(hostility.IsHostileFaction(7, 2));

        // Canon SDB: Melded Fauna (6) are allied to Chosen (2)
        Assert.True(hostility.IsFriendlyFaction(2, 6));
        Assert.False(hostility.IsHostileFaction(2, 6));
    }

    [Fact]
    public void HostileFactions_AreHostileToAccordAndPlayers()
    {
        var hostility = new FactionHostility();

        // Accord (1) vs Chosen (2)
        Assert.True(hostility.IsHostileFaction(1, 2));
        Assert.True(hostility.IsHostileFaction(2, 1));

        // Accord (1) vs Wildlife (7)
        Assert.True(hostility.IsHostileFaction(1, 7));
        Assert.True(hostility.IsHostileFaction(7, 1));

        // Accord (1) vs Melded Fauna (6)
        Assert.True(hostility.IsHostileFaction(1, 6));
        Assert.True(hostility.IsHostileFaction(6, 1));

        // Accord (1) vs Bandits (8, 17, 22, 45, 46, 48)
        Assert.True(hostility.IsHostileFaction(1, 8));
        Assert.True(hostility.IsHostileFaction(1, 17));
        Assert.True(hostility.IsHostileFaction(1, 22));
    }

    [Fact]
    public void Accord_Allies_AreFriendlyToAccord()
    {
        var hostility = new FactionHostility();

        // Accord (1) vs Citizen (3)
        Assert.False(hostility.IsHostileFaction(1, 3));
        Assert.True(hostility.IsFriendlyFaction(1, 3));

        // Accord (1) vs Friendly summons (4)
        Assert.False(hostility.IsHostileFaction(1, 4));
        Assert.True(hostility.IsFriendlyFaction(1, 4));

        // Accord (1) vs Corporate Allies (10, 11, 12)
        Assert.False(hostility.IsHostileFaction(1, 10));
        Assert.False(hostility.IsHostileFaction(1, 11));
        Assert.False(hostility.IsHostileFaction(1, 12));
    }

    [Fact]
    public void FactionGroup_Resolution_MatchesCanonDesignations()
    {
        Assert.Equal(FactionHostility.FactionGroup.Accord, FactionHostility.GetFactionGroup(1));
        Assert.Equal(FactionHostility.FactionGroup.Accord, FactionHostility.GetFactionGroup(3));
        Assert.Equal(FactionHostility.FactionGroup.Accord, FactionHostility.GetFactionGroup(4));
        Assert.Equal(FactionHostility.FactionGroup.Chosen, FactionHostility.GetFactionGroup(2));
        Assert.Equal(FactionHostility.FactionGroup.Chosen, FactionHostility.GetFactionGroup(47));
        Assert.Equal(FactionHostility.FactionGroup.Bandit, FactionHostility.GetFactionGroup(8));
        Assert.Equal(FactionHostility.FactionGroup.Bandit, FactionHostility.GetFactionGroup(17));
        Assert.Equal(FactionHostility.FactionGroup.Bandit, FactionHostility.GetFactionGroup(22));
        Assert.Equal(FactionHostility.FactionGroup.Wildlife, FactionHostility.GetFactionGroup(5));
        Assert.Equal(FactionHostility.FactionGroup.Wildlife, FactionHostility.GetFactionGroup(6));
        Assert.Equal(FactionHostility.FactionGroup.Wildlife, FactionHostility.GetFactionGroup(7));
        Assert.Equal(FactionHostility.FactionGroup.Neutral, FactionHostility.GetFactionGroup(9));
        Assert.Equal(FactionHostility.FactionGroup.Neutral, FactionHostility.GetFactionGroup(30));
    }
}
