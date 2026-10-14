using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.SystemEvents;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

// Server authority component checks; no authored dungeon traversal is certified.
[Collection("StaticDB")]
public sealed class TitanEncounterAuthorityTests : IDisposable
{
    private readonly FakeShard _shard = new();
    private readonly Vector3 _center = new(100, 100, 10);
    private readonly List<TitanBossEncounter> _encounters = [];
    private readonly string? _previousPath = LocalCharacterPersistence.CustomStoragePath;
    private readonly string _path = Path.Combine(Path.GetTempPath(), "titan-authority-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly TestPlayer _player;

    public TitanEncounterAuthorityTests()
    {
        LocalCharacterPersistence.CustomStoragePath = _path;
        File.WriteAllText(_path, "[{\"CharacterGuid\":2002,\"Name\":\"Titan authority QA\"}]");
        DataUtils.Init();
        _player = Player(1001, 2002, _center);
    }

    private TestPlayer Player(ulong playerId, ulong characterId, Vector3 position)
    {
        var player = new TestPlayer(_shard)
        {
            PlayerId = playerId, CharacterId = characterId,
            CurrentZone = new Zone { ID = _shard.ZoneId }
        };
        var character = new CharacterEntity(_shard, characterId) { Position = position };
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(_shard, player, character);
        _shard.Clients[(uint)playerId] = player;
        _shard.Entities[characterId] = character;
        return player;
    }

    private TitanBossEncounter Encounter(TitanType type = TitanType.Baneclaw, bool enrolled = true)
    {
        var config = TitanBossEncounter.GetDefaultConfig(type) with { RewardXp = 0, RewardCrystite = 17, RewardAmp = 0 };
        var encounter = new TitanBossEncounter(_shard, _shard.GetNextGuid(), enrolled ? [_player] : [], _center, config);
        _encounters.Add(encounter);
        _shard.Encounters[encounter.EntityId] = encounter;
        return encounter;
    }

    private static uint Crystite(TestPlayer player) => player.Inventory.GetResourceQuantity(10);
    private static void ZeroAll(TitanBossEncounter encounter)
    {
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.SecondaryBossEntity?.SetCurrentHealth(0);
    }

    [Fact]
    public void DirectSuccessWithLivingBossCannotGrantRewards()
    {
        var encounter = Encounter();
        encounter.OnSuccess();
        Assert.NotEqual(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void MissingSpawnFailsWithoutNullBossVictory()
    {
        _shard.EntityMan = null!; // The configured spawn service is unavailable.
        var encounter = Encounter();
        Assert.Null(encounter.BossEntity);
        encounter.OnSuccess();
        encounter.OnUpdate(_shard.CurrentTimeLong + 1);
        Assert.Equal(TitanPhase.Failed, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void DespawnWithoutDeathCannotBeVictory()
    {
        var encounter = Encounter();
        _shard.Entities.Remove(encounter.BossEntity!.EntityId);
        encounter.OnSuccess();
        encounter.OnUpdate(_shard.CurrentTimeLong + 1);
        Assert.Equal(TitanPhase.Failed, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void RemovedBossWithZeroHealthButNoDeathEvidenceCannotBeVictory()
    {
        var encounter = Encounter();
        ZeroAll(encounter);
        _shard.Entities.Remove(encounter.BossEntity!.EntityId);
        encounter.OnSuccess();
        Assert.NotEqual(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void DuoWithLivingSecondaryCannotBeForcedToSuccess()
    {
        var encounter = Encounter(TitanType.AliyanTarantus);
        encounter.BossEntity!.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.NotEqual(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
        encounter.SecondaryBossEntity!.SetCurrentHealth(0);
        encounter.OnSuccess();
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(17u, Crystite(_player));
    }

    [Fact]
    public void DuoMinionPhaseCompletionUnlocksBothBossShields()
    {
        var encounter = Encounter(TitanType.AliyanTarantus);
        encounter.TransitionToPhase(TitanPhase.ShieldedMinionPhase2);
        Assert.True(encounter.BossEntity!.CurrentShields >= 900_000);
        Assert.True(encounter.SecondaryBossEntity!.CurrentShields >= 900_000);
        Assert.NotEmpty(encounter.MinionEntityIds);
        foreach (ulong id in encounter.MinionEntityIds.ToArray())
        {
            _shard.Entities.Remove(id);
        }

        encounter.OnUpdate(_shard.CurrentTimeLong + 1);
        Assert.Equal(TitanPhase.CombatPhase3, encounter.CurrentPhase);
        Assert.Equal(0, encounter.BossEntity.CurrentShields);
        Assert.Equal(0, encounter.SecondaryBossEntity.CurrentShields);
    }

    [Fact]
    public void DuoSecondaryDespawnCannotSubstituteForDeath()
    {
        var encounter = Encounter(TitanType.AliyanTarantus);
        encounter.BossEntity!.SetCurrentHealth(0);
        _shard.Entities.Remove(encounter.SecondaryBossEntity!.EntityId);
        encounter.OnUpdate(_shard.CurrentTimeLong + 1);
        Assert.Equal(TitanPhase.Failed, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void ActualSpawnDeathEventsRemainEvidenceAfterPrimaryEntityRemoval()
    {
        var encounter = Encounter(TitanType.AliyanTarantus);
        var primary = encounter.BossEntity!;
        primary.SetCurrentHealth(0);
        _shard.EventBus.Publish(new CharacterDiedEvent(primary));
        _shard.Entities.Remove(primary.EntityId);
        Assert.NotEqual(TitanPhase.Victory, encounter.CurrentPhase);
        var secondary = encounter.SecondaryBossEntity!;
        secondary.SetCurrentHealth(0);
        _shard.EventBus.Publish(new CharacterDiedEvent(secondary));
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(17u, Crystite(_player));
    }

    [Fact]
    public void SameIdSameShardCloneDeathDoesNotCreditLivingActualSpawn()
    {
        var encounter = Encounter();
        var clone = new CharacterEntity(_shard, encounter.BossEntity!.EntityId);
        clone.SetCurrentHealth(0);
        _shard.EventBus.Publish(new CharacterDiedEvent(clone));
        Assert.NotEqual(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.True(encounter.BossEntity.CurrentHealth > 0);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void NeverEnrolledPlayerGetsNoRewardEvenInSameZoneAndArena()
    {
        var encounter = Encounter(enrolled: false);
        ZeroAll(encounter);
        encounter.OnSuccess(); // No earlier arena-enrollment tick occurred.
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void OrdinaryArenaEnrollmentBeforeVictoryStillReceivesReward()
    {
        var encounter = Encounter(enrolled: false);
        encounter.OnUpdate(_shard.CurrentTimeLong + 1);
        Assert.Contains(_player, encounter.Participants);
        ZeroAll(encounter);
        encounter.OnSuccess();
        Assert.Equal(17u, Crystite(_player));
    }

    [Fact]
    public void SameZoneBystanderOutsideArenaIsNotAddedAtRewardTime()
    {
        var bystander = Player(1002, 2003, _center + new Vector3(500, 0, 0));
        var encounter = Encounter();
        encounter.OnUpdate(_shard.CurrentTimeLong + 1);
        Assert.DoesNotContain(bystander, encounter.Participants);
        ZeroAll(encounter);
        encounter.OnSuccess();
        Assert.Equal(17u, Crystite(_player));
        Assert.Equal(0u, Crystite(bystander));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DepartedOrOtherZoneEnrolledPlayerCannotReceiveReward(bool disconnected)
    {
        var encounter = Encounter();
        if (disconnected) _shard.Clients.Remove((uint)_player.PlayerId);
        else _player.CurrentZone = new Zone { ID = 1030 };
        ZeroAll(encounter);
        encounter.OnSuccess();
        Assert.Contains(_player, encounter.Participants); // Simulate departure queue not drained yet.
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void EnrolledDeadSquadmateStillGetsRewardForCompletedEncounter()
    {
        var encounter = Encounter();
        _player.CharacterEntity!.SetCurrentHealth(0);
        ZeroAll(encounter);
        encounter.OnSuccess();
        Assert.Equal(17u, Crystite(_player));
    }

    [Fact]
    public void VictoryIsIdempotentEvenAfterAttemptedPhaseReset()
    {
        var encounter = Encounter();
        ZeroAll(encounter);
        encounter.OnSuccess();
        encounter.TransitionToPhase(TitanPhase.CombatPhase1);
        encounter.OnSuccess();
        encounter.OnUpdate(_shard.CurrentTimeLong + 1);
        Assert.Equal(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(17u, Crystite(_player));
    }

    [Fact]
    public void FailedEncounterCannotBeRevivedByPhaseResetOrDelayedDeath()
    {
        var encounter = Encounter();
        var boss = encounter.BossEntity!;
        encounter.OnFailure();
        boss.SetCurrentHealth(0);
        encounter.TransitionToPhase(TitanPhase.CombatPhase1);
        _shard.EventBus.Publish(new CharacterDiedEvent(boss));
        encounter.OnSuccess();
        Assert.Equal(TitanPhase.Failed, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void ExplicitDisposeReleasesDeathSubscriptionAndRejectsDelayedEvent()
    {
        int initial = DeathSubscriptions();
        var encounter = Encounter();
        Assert.Equal(initial + 1, DeathSubscriptions());
        var boss = encounter.BossEntity!;
        encounter.Dispose();
        encounter.Dispose();
        Assert.Equal(initial, DeathSubscriptions());
        boss.SetCurrentHealth(0);
        _shard.EventBus.Publish(new CharacterDiedEvent(boss));
        encounter.OnSuccess();
        Assert.NotEqual(TitanPhase.Victory, encounter.CurrentPhase);
        Assert.Equal(0u, Crystite(_player));
    }

    [Fact]
    public void ManagerRemovalReleasesSubscriptionWithoutSuccess()
    {
        _shard.EncounterMan = new EncounterManager(_shard);
        int initial = DeathSubscriptions();
        var encounter = Encounter();
        Assert.Equal(initial + 1, DeathSubscriptions());
        _shard.EncounterMan.Remove(encounter);
        Assert.Equal(initial, DeathSubscriptions());
        Assert.DoesNotContain(encounter.EntityId, _shard.Encounters.Keys);
        ZeroAll(encounter);
        encounter.OnSuccess();
        Assert.Equal(0u, Crystite(_player));
    }

    private int DeathSubscriptions()
    {
        // Count actual EventBus registrations so harmless-but-leaked callbacks also fail.
        var field = typeof(EventBus).GetField("_handlers", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var handlers = (Dictionary<Type, List<Delegate>>)field.GetValue(_shard.EventBus)!;
        return handlers.TryGetValue(typeof(CharacterDiedEvent), out var list) ? list.Count : 0;
    }

    public void Dispose()
    {
        foreach (var encounter in _encounters) encounter.Dispose();
        _shard.Dispose();
        LocalCharacterPersistence.CustomStoragePath = _previousPath;
        // Retain unique inventory fixture; background writes may still own its .tmp.
    }
}
