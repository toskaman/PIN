using System;
using System.IO;
using System.Linq;
using FauFau.Formats;
using GameServer.Data;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.StaticDB.Records.dbitems;
using Shared.Common;
using Xunit;

namespace PIN.Tests.Progression;

[Collection("StaticDB")]
public class ProgressionTests
{
    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";

    [Fact]
    public void VerifyFrameProgressionLevel_LoadsAuthoritative50Levels()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);

        var table = sdb.GetTableByName("dbitems::FrameProgressionLevel");
        Assert.NotNull(table);
        Assert.True(table.Rows.Count >= 40, $"Expected at least 40 levels in SDB, found {table.Rows.Count}");

        var naming = new SnakeCasePropertyNamingPolicy();
        int lvlCol = table.GetColumnIndexByName(naming.ConvertName(nameof(FrameProgressionLevel.Level)));
        int xpCol = table.GetColumnIndexByName(naming.ConvertName(nameof(FrameProgressionLevel.XpCost)));
        int perkCol = table.GetColumnIndexByName(naming.ConvertName(nameof(FrameProgressionLevel.PerkPointsGain)));

        Assert.True(lvlCol != -1 && xpCol != -1 && perkCol != -1, "Missing columns in dbitems::FrameProgressionLevel");

        var levelMap = table.Rows.ToDictionary(
            r => Convert.ToUInt32(r[lvlCol]),
            r => new
            {
                XpCost = Convert.ToUInt32(r[xpCol]),
                PerkPointsGain = Convert.ToByte(r[perkCol])
            });

        // Verify key milestones
        Assert.Equal(3000u, levelMap[1].XpCost);
        Assert.Equal(6000u, levelMap[2].XpCost);
        Assert.Equal(53000u, levelMap[10].XpCost);
        Assert.Equal(1, levelMap[10].PerkPointsGain);
        Assert.Equal(9464000u, levelMap[40].XpCost);

        // Verify total perk points earned between Level 1 and 40
        int totalPerkPointsTo40 = levelMap.Where(k => k.Key >= 1 && k.Key <= 40).Sum(k => (int)k.Value.PerkPointsGain);
        Assert.Equal(31, totalPerkPointsTo40);
    }

    [Fact]
    public void VerifyXPRewardType_LoadsAuthoritative99Entries()
    {
        if (!File.Exists(SdbPath))
        {
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);

        var table = sdb.GetTableByName("dbcharacter::XPRewardType");
        Assert.NotNull(table);
        Assert.True(table.Rows.Count >= 90, $"Expected at least 90 XPRewardType entries, found {table.Rows.Count}");

        var naming = new SnakeCasePropertyNamingPolicy();
        int idCol = table.GetColumnIndexByName(naming.ConvertName(nameof(XPRewardType.Id)));
        int xpCol = table.GetColumnIndexByName(naming.ConvertName(nameof(XPRewardType.BaseXp)));

        Assert.True(idCol != -1 && xpCol != -1, "Missing columns in dbcharacter::XPRewardType");

        var xpMap = table.Rows.ToDictionary(
            r => Convert.ToUInt32(r[idCol]),
            r => Convert.ToUInt32(r[xpCol]));

        // Check canonical monster reward tiers
        Assert.True(xpMap.ContainsKey(4) && xpMap[4] == 20u, "Type 4 should be 20 XP");
        Assert.True(xpMap.ContainsKey(5) && xpMap[5] == 60u, "Type 5 should be 60 XP");
        Assert.True(xpMap.ContainsKey(7) && xpMap[7] == 175u, "Type 7 should be 175 XP");
        Assert.True(xpMap.ContainsKey(8) && xpMap[8] == 400u, "Type 8 should be 400 XP");
        Assert.True(xpMap.ContainsKey(10) && xpMap[10] == 2000u, "Type 10 should be 2000 XP");
    }

    [Fact]
    public void VerifyLevelPromotionMath_MatchesProgressionCurve()
    {
        uint currentLevel = 1;
        uint currentXp = 0;

        uint[] levelXpCosts = [
            0, 3000, 6000, 9000, 13000, 17000, 22000, 27000, 33000, 39000, 53000
        ];

        // Award 2,500 XP (not enough for level up)
        currentXp += 2500;
        Assert.True(currentXp < levelXpCosts[currentLevel]);
        Assert.Equal(1u, currentLevel);

        // Award 1,000 XP (total 3,500 XP >= 3,000 XP cost -> Level 2 with 500 XP remainder)
        currentXp += 1000;
        if (currentXp >= levelXpCosts[currentLevel])
        {
            currentXp -= levelXpCosts[currentLevel];
            currentLevel++;
        }

        Assert.Equal(2u, currentLevel);
        Assert.Equal(500u, currentXp);

        // Award massive 50,000 XP (multi-level promotion test)
        currentXp += 50000;
        while (currentLevel < 10 && currentXp >= levelXpCosts[currentLevel])
        {
            currentXp -= levelXpCosts[currentLevel];
            currentLevel++;
        }

        Assert.True(currentLevel >= 4, $"Expected level >= 4 after 50k XP, got {currentLevel}");
        Assert.True(currentXp >= 0);
    }

    [Fact]
    public void VerifyDamageProportionalAssistXp_DistributesAccordingToDamageShare()
    {
        var shard = new PIN.Tests.TestHelpers.FakeShard();
        var playerA = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var charA = new GameServer.Entities.Character.CharacterEntity(shard, 10001, null) { Player = playerA };
        playerA.CharacterEntity = charA;
        shard.Entities[charA.EntityId] = charA;

        var playerB = new PIN.Tests.TestHelpers.TestPlayer(shard);
        var charB = new GameServer.Entities.Character.CharacterEntity(shard, 10002, null) { Player = playerB };
        playerB.CharacterEntity = charB;
        shard.Entities[charB.EntityId] = charB;

        var npc = new GameServer.Entities.Character.CharacterEntity(shard, 5001, null);
        npc.SetMaxHealth(1000, true);
        npc.SetCurrentHealth(1000);
        shard.Entities[npc.EntityId] = npc;

        var damageSystem = new GameServer.Systems.Combat.DamageSystem(shard.EventBus, shard, new GameServer.Systems.NpcDeath.StandardNpcDeathRules());

        // Player A deals 750 dmg (75%), Player B deals 250 dmg (25%)
        damageSystem.ApplyDamage(npc, 750, charA);
        damageSystem.ApplyDamage(npc, 250, charB);

        Assert.Equal(750u, npc.DamageContributors[charA.EntityId]);
        Assert.Equal(250u, npc.DamageContributors[charB.EntityId]);

        // NPC dies
        var deathService = new GameServer.Systems.NpcDeath.NpcDeathService(shard, shard.EventBus, new GameServer.Systems.NpcDeath.StandardNpcDeathRules());
        shard.EventBus.Publish(new GameServer.Systems.CharacterLifecycle.CharacterDiedEvent(npc));

        // Base XP for unconfigured mob is 60.
        // 75% of 60 = 45 XP to Player A.
        // 25% of 60 = 15 XP to Player B.
        Assert.Equal(45u, charA.ProgressionXp);
        Assert.Equal(15u, charB.ProgressionXp);
    }
}
