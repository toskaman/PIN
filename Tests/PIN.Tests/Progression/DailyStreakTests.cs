using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character.Command;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Packets;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Progression;

[Collection("StaticDB")]
public sealed class DailyStreakTests : IDisposable
{
    // The claim tests assert the fallback reward (500 Crystite): no calendar may be left loaded by another test.
    private readonly IDisposable _noCalendar = GameServer.Systems.Economy.DailyLoginCalendar.Override([], []);

    public void Dispose() => _noCalendar.Dispose();

    [Fact]
    public void CalculateLoginStreak_FirstLogin_ReturnsDayOne()
    {
        var now = new DateTime(2026, 9, 15, 12, 0, 0, DateTimeKind.Utc);
        var (streak, claimed, dailyClaimed) = LocalCharacterPersistence.CalculateLoginStreak(null, 0, 0, false, now);

        Assert.Equal(1, streak);
        Assert.Equal(0, claimed);
        Assert.False(dailyClaimed);
    }

    [Fact]
    public void CalculateLoginStreak_SameDay_PreservesState()
    {
        var nowMorning = new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Utc);
        var nowEvening = new DateTime(2026, 9, 15, 20, 0, 0, DateTimeKind.Utc);

        var (streak, claimed, dailyClaimed) = LocalCharacterPersistence.CalculateLoginStreak(
            nowMorning.ToString("yyyy-MM-dd"),
            3,
            2,
            true,
            nowEvening);

        Assert.Equal(3, streak);
        Assert.Equal(2, claimed);
        Assert.True(dailyClaimed);
    }

    [Fact]
    public void CalculateLoginStreak_ConsecutiveDay_IncrementsStreakAndResetsDailyClaim()
    {
        var day1 = new DateTime(2026, 9, 15, 12, 0, 0, DateTimeKind.Utc);
        var day2 = new DateTime(2026, 9, 16, 10, 0, 0, DateTimeKind.Utc);

        var (streak, claimed, dailyClaimed) = LocalCharacterPersistence.CalculateLoginStreak(
            day1.ToString("yyyy-MM-dd"),
            2,
            2,
            true,
            day2);

        Assert.Equal(3, streak);
        Assert.Equal(2, claimed); // previous claims kept until user claims new day
        Assert.False(dailyClaimed); // new day requires new check-in
    }

    [Fact]
    public void CalculateLoginStreak_CyclesAfterDaySeven()
    {
        var day7 = new DateTime(2026, 9, 21, 12, 0, 0, DateTimeKind.Utc);
        var day8 = new DateTime(2026, 9, 22, 10, 0, 0, DateTimeKind.Utc);

        var (streak, claimed, dailyClaimed) = LocalCharacterPersistence.CalculateLoginStreak(
            day7.ToString("yyyy-MM-dd"),
            7,
            7,
            true,
            day8);

        Assert.Equal(1, streak);
        Assert.Equal(0, claimed);
        Assert.False(dailyClaimed);
    }

    [Fact]
    public void CalculateLoginStreak_MissedDay_ResetsToDayOne()
    {
        var day1 = new DateTime(2026, 9, 15, 12, 0, 0, DateTimeKind.Utc);
        var day3 = new DateTime(2026, 9, 17, 10, 0, 0, DateTimeKind.Utc); // 2-day gap

        var (streak, claimed, dailyClaimed) = LocalCharacterPersistence.CalculateLoginStreak(
            day1.ToString("yyyy-MM-dd"),
            4,
            4,
            true,
            day3);

        Assert.Equal(1, streak);
        Assert.Equal(0, claimed);
        Assert.False(dailyClaimed);
    }

    [Fact]
    public void ClaimDailyReward_Lifecycle_AwardsResourcesAndUpdatesState()
    {
        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var player = new TestPlayer(shard) { PlayerId = 4001, CharacterId = 4001 };
        var character = new CharacterEntity(shard, 4001, null) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character)
        {
            EnablePartialUpdates = false
        };

        var controller = new BaseController();
        controller.Init(client, player, shard, new LoggerConfiguration().CreateLogger());

        // Player starts with 0 resources
        Assert.Equal(0u, player.Inventory.GetResourceQuantity(10));

        // Claim daily item
        player.ConsecutiveLoginDays = 2;
        player.ClaimedStreakDay = 1;
        player.DailyItemClaimed = false;

        var itemPacket = CreatePacket(new ClaimDailyRewardItem { Unk1 = 1 });
        controller.ClaimDailyRewardItem(client, player, player.EntityId, itemPacket);

        Assert.True(player.DailyItemClaimed);
        Assert.Equal(500u, player.Inventory.GetResourceQuantity(10)); // 500 Crystite awarded

        // Claim streak day 2
        var streakPacket = CreatePacket(new ClaimDailyRewardStreak { StreakLength = 2 });
        controller.ClaimDailyRewardStreak(client, player, player.EntityId, streakPacket);

        Assert.Equal(2, player.ClaimedStreakDay);
    }

    [Fact]
    public void ClaimDailyReward_DuplicateItemClaim_IsRejectedAndDoesNotGrantExtraReward()
    {
        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var player = new TestPlayer(shard) { PlayerId = 4002, CharacterId = 4002 };
        var character = new CharacterEntity(shard, 4002, null) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character)
        {
            EnablePartialUpdates = false
        };

        var controller = new BaseController();
        controller.Init(client, player, shard, new LoggerConfiguration().CreateLogger());

        player.ConsecutiveLoginDays = 1;
        player.ClaimedStreakDay = 0;
        player.DailyItemClaimed = false;

        // First claim: successful
        var itemPacket = CreatePacket(new ClaimDailyRewardItem { Unk1 = 1 });
        controller.ClaimDailyRewardItem(client, player, player.EntityId, itemPacket);
        Assert.True(player.DailyItemClaimed);
        Assert.Equal(500u, player.Inventory.GetResourceQuantity(10));

        // Second claim attempt on the same day: must be rejected, no additional resources
        controller.ClaimDailyRewardItem(client, player, player.EntityId, itemPacket);
        Assert.True(player.DailyItemClaimed);
        Assert.Equal(500u, player.Inventory.GetResourceQuantity(10));
    }

    [Fact]
    public void ClaimDailyReward_DuplicateStreakClaim_IsRejectedAndDoesNotGrantExtraReward()
    {
        var shard = new FakeShard();
        var client = new TestNetworkClient(shard);
        var player = new TestPlayer(shard) { PlayerId = 4003, CharacterId = 4003 };
        var character = new CharacterEntity(shard, 4003, null) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character)
        {
            EnablePartialUpdates = false
        };

        var controller = new BaseController();
        controller.Init(client, player, shard, new LoggerConfiguration().CreateLogger());

        player.ConsecutiveLoginDays = 2;
        player.ClaimedStreakDay = 1;

        // Claim streak day 2: successful
        var streakPacket = CreatePacket(new ClaimDailyRewardStreak { StreakLength = 2 });
        controller.ClaimDailyRewardStreak(client, player, player.EntityId, streakPacket);
        Assert.Equal(2, player.ClaimedStreakDay);

        // Attempt to claim streak day 2 again: rejected, ClaimedStreakDay stays 2
        controller.ClaimDailyRewardStreak(client, player, player.EntityId, streakPacket);
        Assert.Equal(2, player.ClaimedStreakDay);

        // Attempt to claim streak day 3 when player has only 2 consecutive login days: rejected
        var streakPacket3 = CreatePacket(new ClaimDailyRewardStreak { StreakLength = 3 });
        controller.ClaimDailyRewardStreak(client, player, player.EntityId, streakPacket3);
        Assert.Equal(2, player.ClaimedStreakDay);
    }

    [Fact]
    public void WebHost_GetDailyRewards_ReturnsAuthenticSevenDays()
    {
        var controller = new WebHost.ClientApi.Login.LoginController();
        var rewards = controller.GetDailyRewards() as Dictionary<string, List<WebHost.ClientApi.Login.Models.DailyRewards>>;
        Assert.NotNull(rewards);
        Assert.Equal(7, rewards.Count);

        for (uint i = 1; i <= 7; i++)
        {
            var key = i.ToString();
            Assert.True(rewards.ContainsKey(key));
            var list = rewards[key];
            Assert.NotNull(list);
            Assert.Single(list);
            var dayReward = list[0];
            Assert.Equal(i, dayReward.Day);
            Assert.True(dayReward.ItemType > 0);
            Assert.True(dayReward.Quantity >= 1);
            Assert.Equal(dayReward.ItemType, dayReward.ItemId);
            Assert.Equal(dayReward.ItemType, dayReward.ItemSdbId);
        }
    }

    [Fact]
    public void WebHost_GetLoginStreak_ReturnsValidStreak()
    {
        var controller = new WebHost.ClientApi.Login.LoginController();
        var response = controller.GetLoginStreak("123456789") as WebHost.ClientApi.Login.Models.LoginStreak;
        Assert.NotNull(response);
        Assert.Equal(123456789UL, response.CharacterGuid);
        Assert.True(response.Streak >= 1);
        Assert.False(string.IsNullOrEmpty(response.FirstLogin));
        Assert.False(string.IsNullOrEmpty(response.LastUpdated));
        Assert.Contains("item_type", response.LootResult);
    }

    private static GamePacket CreatePacket<T>(T message)
        where T : Aero.Gen.IAero
    {
        byte[] buffer = new byte[512];
        int size = message.Pack(buffer.AsSpan());
        return new GamePacket(default, buffer.AsMemory(0, size));
    }
}
