using System;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.Economy;
using GameServer.Systems.NpcDeath;
using PIN.Tests.TestHelpers;
using Shared.Common.Economy;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>Round 7: Red Bean and Pilot Token drops (owner rates).</summary>
[Collection("EconomyRewardsRoll")]
public sealed class EconomyRewardsTests : IDisposable
{
    private readonly Func<double> _savedRoll = EconomyRewards.Roll;

    public void Dispose() => EconomyRewards.Roll = _savedRoll;

    private static TestPlayer NewPlayer(ulong id)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { CharacterId = id, PlayerId = id, SocketId = (uint)(id >> 8) };
        var character = new CharacterEntity(shard, id) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);
        return player;
    }

    [Theory]
    [InlineData(RewardSource.Thumper, 0.01)]
    [InlineData(RewardSource.Tornado, 0.10)]
    [InlineData(RewardSource.Boss, 0.20)]
    [InlineData(RewardSource.Kill, 0.00001)]
    public void RedBeanRates_AreTheOwnerRates(RewardSource source, double expected)
        => Assert.Equal(expected, EconomyRewards.RedBeanChance(source), 10);

    [Fact]
    public void PilotTokens_AreRare_AndOnlyFromHardContent()
    {
        Assert.Equal(0, EconomyRewards.PilotTokenChance(RewardSource.Kill));
        Assert.Equal(0, EconomyRewards.PilotTokenChance(RewardSource.Thumper));
        Assert.True(EconomyRewards.PilotTokenChance(RewardSource.Boss) <= 0.01);
        Assert.True(EconomyRewards.PilotTokenChance(RewardSource.Tornado) < EconomyRewards.PilotTokenChance(RewardSource.Boss));
        Assert.True(EconomyRewards.PilotTokenChance(RewardSource.CrashedLgv) < EconomyRewards.PilotTokenChance(RewardSource.Tornado));
    }

    [Fact]
    public void Roll_UnderTheRate_Pays_OverTheRate_DoesNot()
    {
        var player = NewPlayer(0x7781_0000_0000_0100ul);
        EconomyRewards.Roll = () => 0.05; // < 10 % tornado, > 1 % thumper
        Assert.Equal((false, false), EconomyRewards.OnActivity(player, RewardSource.Thumper));
        Assert.True(EconomyRewards.OnActivity(player, RewardSource.Tornado).RedBean);
        Assert.Equal(1u, player.CharacterEntity!.RedBeans);

        EconomyRewards.Roll = () => 0.0;
        var boss = EconomyRewards.OnActivity(player, RewardSource.Boss);
        Assert.True(boss.RedBean);
        Assert.True(boss.PilotToken);
        Assert.Equal(2u, player.CharacterEntity.RedBeans);
        Assert.Equal(1u, player.Inventory!.GetResourceQuantity(StoreCatalog.PilotTokenSdbId));

        EconomyRewards.Roll = () => 0.000005; // 0.0005 % < 0.001 %
        Assert.True(EconomyRewards.OnActivity(player, RewardSource.Kill).RedBean);
    }

    [Fact]
    public void FrameMastery_PaysOneTokenPerFrame_Once()
    {
        var player = NewPlayer(0x7782_0000_0000_0100ul);
        Assert.False(EconomyRewards.OnFrameLevel(player, 76164, 43, 44));
        Assert.True(EconomyRewards.OnFrameLevel(player, 76164, 44, 45));
        Assert.False(EconomyRewards.OnFrameLevel(player, 76164, 44, 45));
        Assert.True(EconomyRewards.OnFrameLevel(player, 75772, 30, 45));
        Assert.Equal(2u, player.Inventory!.GetResourceQuantity(StoreCatalog.PilotTokenSdbId));
    }

    [Fact]
    public void Bosses_AreBigMonsters()
    {
        var shard = new FakeShard();
        var big = new CharacterEntity(shard, 0x9001);
        big.SetMaxHealth(50_000, true);
        var small = new CharacterEntity(shard, 0x9002);
        small.SetMaxHealth(900, true);
        Assert.True(NpcDeathService.IsBoss(big, null));
        Assert.False(NpcDeathService.IsBoss(small, null));
    }
}
