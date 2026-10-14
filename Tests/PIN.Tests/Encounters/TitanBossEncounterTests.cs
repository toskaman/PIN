using System;
using System.Collections.Generic;
using System.Numerics;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Systems.Admin;
using GameServer.Systems.Admin.Commands;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

public class TitanBossEncounterTests
{
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly Vector3 _arenaCenter = new(100, 100, 10);

    public TitanBossEncounterTests()
    {
        _shard = new FakeShard();
        _player = new TestPlayer(_shard);
        _player.CurrentZone = new GameServer.Data.Zone { ID = _shard.ZoneId };
        var character = new CharacterEntity(_shard, 1001)
        {
            Position = _arenaCenter
        };
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, character);
        _shard.Clients[(uint)_player.PlayerId] = _player;
        _shard.Entities[_player.CharacterEntity.EntityId] = _player.CharacterEntity;
    }

    [Fact]
    public void TitanBossEncounter_SpawnsBossWithConfigHealth()
    {
        var participants = new HashSet<INetworkPlayer> { _player };
        var encounter = new TitanBossEncounter(_shard, 9001, participants, _arenaCenter, TitanBossEncounter.GetDefaultConfig(TitanType.Baneclaw));

        Assert.Equal(TitanPhase.CombatPhase1, encounter.CurrentPhase);
        Assert.NotNull(encounter.BossEntity);
        Assert.Equal(100_000, encounter.BossEntity.MaxHealth.Value);
        Assert.Equal(100_000, encounter.BossEntity.CurrentHealth);
    }

    [Fact]
    public void TitanBossEncounter_TransitionsToShieldedPhase_WhenHealthDropsTo75Percent()
    {
        var participants = new HashSet<INetworkPlayer> { _player };
        var encounter = new TitanBossEncounter(_shard, 9002, participants, _arenaCenter, TitanBossEncounter.GetDefaultConfig(TitanType.Baneclaw));

        // Reduce boss health to 74%
        encounter.BossEntity.SetCurrentHealth(74_000);
        encounter.OnUpdate(_shard.CurrentTimeLong + 100);

        Assert.Equal(TitanPhase.ShieldedMinionPhase2, encounter.CurrentPhase);
        Assert.True(encounter.BossEntity.CurrentShields >= 900_000);
        Assert.NotEmpty(encounter.MinionEntityIds);
    }

    [Fact]
    public void TitanBossEncounter_MinionsDefeated_BreaksShieldAndTransitionsToPhase3()
    {
        var participants = new HashSet<INetworkPlayer> { _player };
        var encounter = new TitanBossEncounter(_shard, 9003, participants, _arenaCenter, TitanBossEncounter.GetDefaultConfig(TitanType.Baneclaw));

        // Force to Phase 2
        encounter.TransitionToPhase(TitanPhase.ShieldedMinionPhase2);
        Assert.Equal(TitanPhase.ShieldedMinionPhase2, encounter.CurrentPhase);
        Assert.NotEmpty(encounter.MinionEntityIds);

        // Simulate killing all minions
        foreach (var id in encounter.MinionEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        encounter.OnUpdate(_shard.CurrentTimeLong + 200);

        // Shield broken and entered Phase 3
        Assert.Equal(TitanPhase.CombatPhase3, encounter.CurrentPhase);
        Assert.Equal(0, encounter.BossEntity.CurrentShields);
    }

    [Fact]
    public void TitanBossEncounter_TransitionsToEnragePhase_WhenHealthDropsTo25Percent()
    {
        var participants = new HashSet<INetworkPlayer> { _player };
        var encounter = new TitanBossEncounter(_shard, 9004, participants, _arenaCenter, TitanBossEncounter.GetDefaultConfig(TitanType.Baneclaw));

        // Skip to Phase 3 then drop to 24% HP
        encounter.TransitionToPhase(TitanPhase.CombatPhase3);
        encounter.BossEntity.SetCurrentHealth(24_000);
        encounter.OnUpdate(_shard.CurrentTimeLong + 300);

        Assert.Equal(TitanPhase.EnragePhase4, encounter.CurrentPhase);
    }

    [Fact]
    public void TitanBossEncounter_Victory_GrantsRewardsAndCleansUp()
    {
        var participants = new HashSet<INetworkPlayer> { _player };
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.Baneclaw);
        var encounter = new TitanBossEncounter(_shard, 9005, participants, _arenaCenter, config);

        var initialXp = _player.CharacterEntity.ProgressionXp;

        // Boss killed (0 HP)
        encounter.BossEntity.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 400);

        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(initialXp + config.RewardXp, _player.CharacterEntity.ProgressionXp);
        Assert.True(_player.Inventory.GetResourceQuantity(10) > 0); // Crystite awarded
    }

    [Fact]
    public void SosEncounter_AliyanAndTarantusBothMustBeDefeated()
    {
        var participants = new HashSet<INetworkPlayer> { _player };
        var config = TitanBossEncounter.GetDefaultConfig(TitanType.AliyanTarantus);
        var encounter = new TitanBossEncounter(_shard, 9006, participants, _arenaCenter, config);

        Assert.NotNull(encounter.BossEntity);
        Assert.NotNull(encounter.SecondaryBossEntity);
        Assert.NotEqual(encounter.BossEntity.EntityId, encounter.SecondaryBossEntity.EntityId);

        encounter.BossEntity.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 100);
        Assert.NotEqual(TitanPhase.Victory, encounter.CurrentPhase);

        encounter.SecondaryBossEntity.SetCurrentHealth(0);
        encounter.OnUpdate(_shard.CurrentTimeLong + 200);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
    }

    [Fact]
    public void TitanServerCommand_SpawnAndManage_ExecutesSuccessfully()
    {
        var command = new TitanServerCommand();
        var context = new ServerCommandContext
        {
            Shard = _shard,
            SourcePlayer = _player,
            Service = null,
            Target = null
        };

        // Status when empty
        command.Execute(["status"], context);

        // Spawn Baneclaw
        command.Execute(["spawn", "baneclaw"], context);
        Assert.Single(_shard.Encounters);

        // Status when active
        command.Execute(["status"], context);

        // Phase change
        command.Execute(["phase", "2"], context);
        var enc = (TitanBossEncounter)System.Linq.Enumerable.First(_shard.Encounters.Values);
        Assert.Equal(TitanPhase.ShieldedMinionPhase2, enc.CurrentPhase);

        // Kill
        command.Execute(["kill"], context);
        Assert.Equal(TitanPhase.Victory, enc.CurrentPhase);
    }
}
