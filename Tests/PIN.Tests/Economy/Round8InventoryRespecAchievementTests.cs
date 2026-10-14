using System;
using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.Systems.Achievements;
using GameServer.Systems.Transactions;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Shared.Common.Economy;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>
/// Round 8 (2026-09-29): perk respecs are spent by lock-ins, gear pickups respect the inventory capacity and counted
/// achievements (crashed LGV, world events, faction kills, levels, squads) unlock at their SDB thresholds.
/// </summary>
[Collection("StaticDB")]
public sealed class Round8InventoryRespecAchievementTests
{
    private const uint Assault = 76164;

    public Round8InventoryRespecAchievementTests()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
        EconomyLedger.Directory = null;
        EconomyLedger.ResetMemory();
        AchievementTracker.ResetCache();
    }

    private static (TestPlayer Player, CharacterInventory Inventory, int LoadoutId) NewCharacter(ulong id, uint level = 30)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { CharacterId = id, PlayerId = id, SocketId = (uint)(id >> 8) };
        var character = new CharacterEntity(shard, id) { Player = player };
        player.CharacterEntity = character;
        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        inventory.LoadHardcodedInventory();
        character.FrameProgression.LoadFromFile(null, 0, Assault, (int)level, 0);
        character.BindFrameProgression(Assault);
        return (player, inventory, inventory.GetLoadoutIdForChassis(Assault));
    }

    [Fact]
    public void LockIn_SpendsARespec_WhileAnyRemain()
    {
        var (player, _, loadoutId) = NewCharacter(0x7801_0000_0000_0100ul);
        var now = new DateTime(2026, 9, 29, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(TransactionService.SetPerks(player, loadoutId, [85810], now).Success);
        Assert.True(TransactionService.SetPerks(player, loadoutId, [85815], now.AddMinutes(1)).Success); // timer running, respec spent

        var entry = EconomyLedger.Get(player.CharacterId);
        Assert.Equal(2u, entry.PerkRespecsUsed);
        Assert.Equal(EconomyLedger.BasePerkRespecs - 2, EconomyLedger.RemainingPerkRespecs(entry));
        Assert.Equal(86400u - 60u, EconomyLedger.PerkLockRemainingSeconds(entry, loadoutId, now.AddMinutes(2)));
    }

    [Fact]
    public void WithoutRespecs_TheTimerGatesLockIn_AndPurchasesReopenIt()
    {
        var (player, _, loadoutId) = NewCharacter(0x7802_0000_0000_0100ul);
        var now = new DateTime(2026, 9, 29, 12, 0, 0, DateTimeKind.Utc);
        EconomyLedger.Update(player.CharacterId, e => e.PerkRespecsUsed = EconomyLedger.BasePerkRespecs);

        Assert.True(TransactionService.SetPerks(player, loadoutId, [85810], now).Success); // free: no timer yet
        var blocked = TransactionService.SetPerks(player, loadoutId, [85815], now.AddHours(1));
        Assert.Equal("ERR_INSUFFICIENT_RESPECS", blocked.Code);

        Assert.True(TransactionService.SetPerks(player, loadoutId, [85815], now.AddHours(24).AddSeconds(1)).Success);

        EconomyLedger.Update(player.CharacterId, e => e.PerkRespecsPurchased += 1);
        Assert.True(TransactionService.SetPerks(player, loadoutId, [85810], now.AddHours(25)).Success);
        Assert.Equal(0u, EconomyLedger.RemainingPerkRespecs(EconomyLedger.Get(player.CharacterId)));
    }

    [Fact]
    public void InvalidLockIn_DoesNotSpendARespec()
    {
        var (player, _, loadoutId) = NewCharacter(0x7803_0000_0000_0100ul);
        Assert.False(TransactionService.SetPerks(player, loadoutId, [85807, 85808, 85809]).Success);
        Assert.Equal(0u, EconomyLedger.Get(player.CharacterId).PerkRespecsUsed);
    }

    [Fact]
    public void GearPickup_IsRefusedAtCapacity_ResourcesAreNot_ExpansionsRaiseIt()
    {
        var (player, inventory, _) = NewCharacter(0x7804_0000_0000_0100ul);
        uint gearSdb = inventory.Items.Values.Select(i => i.SdbId).First(inventory.IsWeightedGear);

        int starting = inventory.GetGearWeight();
        Assert.True(starting < InventoryCapacity.Capacity(player.CharacterEntity), $"starter gear weight {starting}");
        Assert.Equal(155, InventoryCapacity.Capacity(player.CharacterEntity));
        Assert.False(InventoryCapacity.BlocksPickup(player, gearSdb));

        for (int i = starting; i < 155; i++)
        {
            inventory.CreateItem(gearSdb);
        }

        Assert.Equal(155, inventory.GetGearWeight());
        Assert.True(InventoryCapacity.BlocksPickup(player, gearSdb));
        Assert.False(InventoryCapacity.BlocksPickup(player, 10)); // Crystite

        player.CharacterEntity!.GrantUnlocks(StoreCatalog.InventoryExpansionUnlockGroup, [1001]);
        Assert.Equal(165, InventoryCapacity.Capacity(player.CharacterEntity));
        Assert.False(InventoryCapacity.BlocksPickup(player, gearSdb));
    }

    [Fact]
    public void SlottedGearAndBattleframes_AreWeightless()
    {
        var (_, inventory, _) = NewCharacter(0x7805_0000_0000_0100ul);
        uint chassisCount = (uint)inventory.Items.Values.Count(i => SDBInterface.GetRootItem(i.SdbId)?.Type == (byte)ItemType.Chassis);
        Assert.True(chassisCount > 0);
        int unslottedGear = inventory.Items.Values.Count(i => i.SubInventory == (byte)InventoryType.Gear && SDBInterface.GetRootItem(i.SdbId)?.Type != (byte)ItemType.Chassis);
        Assert.True(inventory.GetGearWeight() <= unslottedGear);
    }

    [Fact]
    public void CrashedLgvDefense_Unlocks381_At25_CourierOnlyFeedsWorldEvents()
    {
        var (player, _, _) = NewCharacter(0x7806_0000_0000_0100ul);
        var character = player.CharacterEntity!;
        for (int i = 0; i < 24; i++)
        {
            AchievementTracker.OnWorldEvent(character, AchievementCounter.CrashedLgvDefend);
        }

        Assert.DoesNotContain(381u, character.CompletedAchievements);
        AchievementTracker.OnWorldEvent(character, AchievementCounter.CrashedLgvDefend);
        Assert.Contains(381u, character.CompletedAchievements);

        for (int i = 0; i < 75; i++)
        {
            AchievementTracker.OnWorldEvent(character, AchievementCounter.CrashedLgvCourier);
        }

        Assert.Equal(75u, AchievementTracker.Get(player.CharacterId, AchievementCounter.CrashedLgvCourier));
        Assert.Contains(266u, character.CompletedAchievements); // Legend of the Accord: 100 world events
        Assert.Equal(100u, EconomyLedger.Get(player.CharacterId).AchievementCounters["WorldEvent"]);
    }

    [Fact]
    public void CountedAchievements_ExistInTheSdb_WithTheDescribedThresholds()
    {
        foreach (var (_, list) in AchievementTracker.Counted)
        {
            foreach (var (id, _) in list)
            {
                var mission = SDBInterface.GetMission(id);
                Assert.NotNull(mission);
                Assert.Equal((byte)1, mission!.IsAchievement);
            }
        }

        foreach (var id in AchievementTracker.FrameLevelAchievements.Select(a => a.AchievementId)
                     .Concat(AchievementTracker.EliteRankAchievements.Select(a => a.AchievementId))
                     .Concat([AchievementTracker.JoinSquadAchievement, 690u, 290u]))
        {
            Assert.Equal((byte?)1, SDBInterface.GetMission(id)?.IsAchievement);
        }
    }

    [Fact]
    public void FactionKills_LevelsAndEliteRanks_Unlock()
    {
        var (player, _, _) = NewCharacter(0x7807_0000_0000_0100ul);
        var character = player.CharacterEntity!;
        AchievementTracker.Record(character, AchievementCounter.ChosenKill, 999);
        Assert.DoesNotContain(175u, character.CompletedAchievements);
        AchievementTracker.OnKill(character, 47); // Ophanim count as Chosen
        Assert.Contains(175u, character.CompletedAchievements);
        AchievementTracker.OnKill(character, 1); // Accord: not counted
        Assert.Equal(1000u, AchievementTracker.Get(player.CharacterId, AchievementCounter.ChosenKill));

        AchievementTracker.Record(character, AchievementCounter.MeldingKill, 4000);
        Assert.Contains(690u, character.CompletedAchievements);
        Assert.Contains(281u, character.CompletedAchievements);

        AchievementTracker.OnFrameLevel(character, 30);
        Assert.Contains(525u, character.CompletedAchievements);
        Assert.DoesNotContain(526u, character.CompletedAchievements);

        AchievementTracker.OnEliteRank(character, 10);
        Assert.Contains(906u, character.CompletedAchievements);
        Assert.Contains(907u, character.CompletedAchievements);
        Assert.DoesNotContain(908u, character.CompletedAchievements);
    }
}
