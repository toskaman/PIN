using System;
using System.Collections.Generic;
using System.Numerics;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.Combat;
using GameServer.Systems.NpcDeath;
using GameServer.Systems.PlayerRespawn;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.RuntimeBugs;

public class RuntimeRestorationAuditTests
{
    [Fact]
    public void Test_BleedoutAndRevive_ManagesRespawnInputPermissionAndTimes()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 1001, null) { Player = player };
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var lifecycleRules = new StandardCharacterLifecycleRules { BleedoutEnabled = true };
        var lifecycle = new CharacterLifecycleService(shard, shard.EventBus, lifecycleRules);
        var respawnRules = new StandardPlayerRespawnRules { RespawnEnabled = true };
        var respawn = new PlayerRespawnService(shard, shard.EventBus, respawnRules, lifecycle);

        lifecycle.OnCharacterCreated(character);

        // Initially alive
        character.Alive = true;
        Assert.True(character.IsAlive);
        Assert.False(character.CurrentPermissions.GetValueOrDefault(PermissionFlagsData.CharacterPermissionFlags.respawn_input));
        Assert.Null(character.RespawnTimes);

        // Force into bleedout
        lifecycle.ForceBleedout(character);

        // Respawn input permission must be active and respawn times populated
        Assert.True(character.CurrentPermissions.GetValueOrDefault(PermissionFlagsData.CharacterPermissionFlags.respawn_input));
        Assert.NotNull(character.RespawnTimes);

        // Revive character
        lifecycle.TryRevive(character);

        // Character should be alive, respawn_input false, and respawn times cleared
        Assert.True(character.IsAlive);
        Assert.Equal(CharacterStateData.CharacterStatus.Living, character.CharacterState.State);
        Assert.False(character.CurrentPermissions.GetValueOrDefault(PermissionFlagsData.CharacterPermissionFlags.respawn_input));
        Assert.Null(character.RespawnTimes);
    }

    [Fact]
    public void Test_ForceRespawn_ClearsRespawnTimesAndInputFlag()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 1002, null) { Player = player };
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var lifecycle = new CharacterLifecycleService(shard, shard.EventBus, new StandardCharacterLifecycleRules());
        var respawn = new PlayerRespawnService(shard, shard.EventBus, new StandardPlayerRespawnRules(), lifecycle);
        lifecycle.OnCharacterCreated(character);

        lifecycle.ForceDeath(character);
        Assert.True(character.CurrentPermissions.GetValueOrDefault(PermissionFlagsData.CharacterPermissionFlags.respawn_input));
        Assert.NotNull(character.RespawnTimes);

        respawn.ForceRespawn(character);
        Assert.False(character.CurrentPermissions.GetValueOrDefault(PermissionFlagsData.CharacterPermissionFlags.respawn_input));
        Assert.Null(character.RespawnTimes);
    }

    [Fact]
    public void Test_XpRewardTypes_KillAndAssistDispatchedCorrectly()
    {
        var shard = new FakeShard();
        var playerA = new TestPlayer(shard);
        var charA = new CharacterEntity(shard, 2001, null) { Player = playerA };
        playerA.CharacterEntity = charA;
        shard.Entities[charA.EntityId] = charA;

        var playerB = new TestPlayer(shard);
        var charB = new CharacterEntity(shard, 2002, null) { Player = playerB };
        playerB.CharacterEntity = charB;
        shard.Entities[charB.EntityId] = charB;

        var npc = new CharacterEntity(shard, 5002, null);
        npc.SetMaxHealth(1000, true);
        npc.SetCurrentHealth(1000);
        shard.Entities[npc.EntityId] = npc;

        var damageSystem = new DamageSystem(shard.EventBus, shard, new StandardNpcDeathRules());

        // Player A deals 600 damage, Player B deals 400 damage and lands the final blow
        damageSystem.ApplyDamage(npc, 600, charA);
        damageSystem.ApplyDamage(npc, 400, charB);

        var deathService = new NpcDeathService(shard, shard.EventBus, new StandardNpcDeathRules());
        shard.EventBus.Publish(new CharacterDiedEvent(npc));

        // Total 60 XP: Player A gets 60% (36 XP), Player B gets 40% (24 XP)
        Assert.Equal(36u, charA.ProgressionXp);
        Assert.Equal(24u, charB.ProgressionXp);
    }

    [Fact]
    public void Test_VehicleReplication_BroadcastVehiclePose_DoesNotThrow()
    {
        var shard = new FakeShard();
        var vehicle = new VehicleEntity(shard, 7001, null);
        shard.Entities[vehicle.EntityId] = vehicle;

        // Verify vehicle movement relay broadcasting does not throw exceptions
        var exception = Record.Exception(() => shard.Movement.BroadcastVehiclePose(vehicle));
        Assert.Null(exception);
    }

    [Fact]
    public void Test_MonsterLoading_SetsNPCType()
    {
        var shard = new FakeShard();
        var monster = new CharacterEntity(shard, 8001, null);
        monster.SetNpcType(504);

        Assert.Equal(504, monster.Character_ObserverView.NPCTypeProp);
    }
}
