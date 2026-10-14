#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

[Collection("CrashedLgvRoll")]
public class DynamicWorldEventsTests
{
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly Vector3 _eventCenter = new(600f, 600f, 350f);

    public DynamicWorldEventsTests()
    {
        _shard = new FakeShard();
        _shard.Settings.LoadZoneEntities = false;
        _shard.EntityMan = new EntityManager(_shard);
        _shard.EncounterMan = new EncounterManager(_shard);

        _player = new TestPlayer(_shard);
        var character = new CharacterEntity(_shard, 2001)
        {
            Position = _eventCenter
        };
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, character);
        _shard.Clients[(uint)_player.PlayerId] = _player;
        _shard.Entities[_player.CharacterEntity.EntityId] = _player.CharacterEntity;

        // Deterministic: no Cobra roll, defend variant when an interaction rolls.
        CrashedLgv.Roll = () => 0.99;
    }

    [Fact]
    public void CrashedLgv_StartsStalled_AndWaitsForAnInteraction()
    {
        var lgv = _shard.EncounterMan.SpawnCrashedLgv(_eventCenter, [_player]);
        ulong t = _shard.CurrentTimeLong;

        Assert.Equal(CrashedLgv.LgvPhase.Stalled, lgv.Phase);
        Assert.Empty(lgv.ActiveWaveMobIds);
        Assert.NotNull(lgv.Wreck);
        Assert.Same(lgv, lgv.Wreck!.Encounter.Instance);

        lgv.OnUpdate(t + 60_000);
        Assert.False(lgv.IsCompleted);

        // Interaction (EndInteractionCommand -> IInteractionHandler) picks the variant from Roll.
        CrashedLgv.Roll = () => 0.99;
        lgv.OnInteraction(_player.CharacterEntity!, lgv.Wreck);
        Assert.Equal(CrashedLgv.LgvVariant.Defend, lgv.Variant);
        Assert.Equal(CrashedLgv.LgvPhase.Extracting, lgv.Phase);
    }

    [Fact]
    public void CrashedLgv_Defend_DataWormExtractsForThreeMinutes_WhileWavesAreKilled()
    {
        var lgv = _shard.EncounterMan.SpawnCrashedLgv(_eventCenter, [_player]);
        lgv.Begin(_player, CrashedLgv.LgvVariant.Defend);
        ulong t = _shard.CurrentTimeLong;

        Assert.NotNull(lgv.DataWorm);
        Assert.Equal(4000, lgv.DataWorm!.MaxHealth); // SDB deployable 744 start_hitpoints
        Assert.Equal(1, lgv.CurrentWave);

        var initialXp = _player.CharacterEntity!.ProgressionXp;
        int seconds = 0;
        for (; seconds < 400 && !lgv.IsCompleted; seconds++)
        {
            foreach (var id in lgv.ActiveWaveMobIds.ToList())
            {
                _shard.Entities.Remove(id);
            }

            lgv.OnUpdate(t += 1000);
        }

        Assert.True(lgv.Succeeded);
        Assert.InRange(seconds, 179, 181);
        Assert.True(_player.CharacterEntity.ProgressionXp > initialXp);
        Assert.Null(lgv.DataWorm);
        Assert.DoesNotContain(lgv, _shard.Encounters.Values);
    }

    [Fact]
    public void CrashedLgv_Defend_FailsWhenBanditsKillTheDataWorm()
    {
        var lgv = _shard.EncounterMan.SpawnCrashedLgv(_eventCenter, [_player]);
        lgv.Begin(_player, CrashedLgv.LgvVariant.Defend);
        ulong t = _shard.CurrentTimeLong;
        foreach (var id in lgv.ActiveWaveMobIds)
        {
            _shard.Entities[id].Position = lgv.DataWorm!.Position;
        }

        var xp = _player.CharacterEntity!.ProgressionXp;
        for (int s = 0; s < 400 && !lgv.IsCompleted; s++)
        {
            lgv.OnUpdate(t += 1000);
        }

        Assert.True(lgv.IsCompleted);
        Assert.False(lgv.Succeeded);
        Assert.Equal(0f, lgv.WormHealth);
        Assert.Equal(xp, _player.CharacterEntity.ProgressionXp);
        Assert.Empty(lgv.ActiveWaveMobIds);
    }

    [Fact]
    public void CrashedLgv_Courier_DeliveringTheParcel_Succeeds()
    {
        var lgv = _shard.EncounterMan.SpawnCrashedLgv(_eventCenter, [_player]);
        lgv.Begin(_player, CrashedLgv.LgvVariant.Courier);
        ulong t = _shard.CurrentTimeLong;

        Assert.Equal(CrashedLgv.LgvPhase.Courier, lgv.Phase);
        Assert.True(Vector3.Distance(lgv.Destination, _eventCenter) >= lgv.MinCourierDistance);
        Assert.Empty(lgv.ActiveWaveMobIds);

        lgv.OnUpdate(t += 1000);
        Assert.False(lgv.IsCompleted);

        var xp = _player.CharacterEntity!.ProgressionXp;
        _player.CharacterEntity.Position = lgv.Destination; // no Courier Cycle without SDB vehicle data: on foot counts
        lgv.OnUpdate(t += 1000);

        Assert.True(lgv.Succeeded);
        Assert.True(_player.CharacterEntity.ProgressionXp > xp);
        lgv.OnUpdate(t += (ulong)(lgv.SelfDestructSeconds * 1000) + 1000); // bike self-destruct delay, then cleanup
        Assert.DoesNotContain(lgv, _shard.Encounters.Values);
    }

    [Fact]
    public void CrashedLgv_Courier_TimesOutWithoutReward()
    {
        var lgv = _shard.EncounterMan.SpawnCrashedLgv(_eventCenter, [_player]);
        lgv.Begin(_player, CrashedLgv.LgvVariant.Courier);
        ulong t = _shard.CurrentTimeLong;
        var xp = _player.CharacterEntity!.ProgressionXp;

        lgv.OnUpdate(t + 301_000); // courier limit is clamped to 90..300 s

        Assert.True(lgv.IsCompleted);
        Assert.False(lgv.Succeeded);
        Assert.Equal(xp, _player.CharacterEntity.ProgressionXp);
    }

    [Fact]
    public void CrashedLgv_Success_CanAwardOneUseCobra()
    {
        var lgv = _shard.EncounterMan.SpawnCrashedLgv(_eventCenter, [_player]);
        lgv.Begin(_player, CrashedLgv.LgvVariant.Courier);
        CrashedLgv.Roll = () => 0.0; // Cobra roll wins
        _player.CharacterEntity!.Position = lgv.Destination;
        lgv.OnUpdate(_shard.CurrentTimeLong + 1000);
        CrashedLgv.Roll = () => 0.99;

        Assert.True(lgv.Succeeded);
        Assert.True(_player.Inventory.HasItem(CrashedLgv.OneUseCobraLgvSdbId));
    }

    [Fact]
    public void CrashedThumper_Spawn_WaveProgression_And_Defense()
    {
        var thumper = _shard.EncounterMan.SpawnCrashedThumper(_eventCenter, [_player]);

        Assert.NotNull(thumper);
        Assert.Equal(1, thumper.CurrentWave);
        Assert.True(thumper.ActiveWaveMobIds.Count > 0);
        Assert.Equal(15000, thumper.MaxHealth);
        Assert.Equal(15000, thumper.CurrentHealth);
        Assert.False(thumper.IsCompleted);

        // Simulate taking damage
        thumper.TakeDamage(1000);
        Assert.Equal(14000, thumper.CurrentHealth);

        // Clear Wave 1
        foreach (var mobId in thumper.ActiveWaveMobIds)
        {
            if (_shard.Entities.TryGetValue(mobId, out var entity) && entity is CharacterEntity c)
            {
                c.SetCurrentHealth(0);
            }
        }
        thumper.OnUpdate(_shard.CurrentTimeLong);
        Assert.Equal(2, thumper.CurrentWave);

        // Clear Wave 2
        foreach (var mobId in thumper.ActiveWaveMobIds)
        {
            if (_shard.Entities.TryGetValue(mobId, out var entity) && entity is CharacterEntity c)
            {
                c.SetCurrentHealth(0);
            }
        }
        thumper.OnUpdate(_shard.CurrentTimeLong);
        Assert.Equal(3, thumper.CurrentWave);

        // Clear Wave 3
        var initialXp = _player.CharacterEntity.ProgressionXp;
        var initialLevel = _player.CharacterEntity.CurrentLevel;
        foreach (var mobId in thumper.ActiveWaveMobIds)
        {
            if (_shard.Entities.TryGetValue(mobId, out var entity) && entity is CharacterEntity c)
            {
                c.SetCurrentHealth(0);
            }
        }
        thumper.OnUpdate(_shard.CurrentTimeLong);

        Assert.True(thumper.IsCompleted);
        Assert.True(_player.CharacterEntity.CurrentLevel > initialLevel || _player.CharacterEntity.ProgressionXp > initialXp);
    }

    [Fact]
    public void MeldingTornado_CrystalShatter_And_BossDefeat()
    {
        var tornado = _shard.EncounterMan.SpawnMeldingTornado(_eventCenter, [_player]);

        Assert.NotNull(tornado);
        Assert.Equal(4, tornado.RequiredCrystals);
        Assert.Equal(4, tornado.CrystalPositions.Count);
        Assert.Equal(0, tornado.CrystalsDestroyed);
        Assert.False(tornado.BossSpawned);
        Assert.False(tornado.IsCompleted);

        // Destroy 3 crystals
        Assert.True(tornado.TryDestroyCrystal(0));
        Assert.True(tornado.TryDestroyCrystal(1));
        Assert.True(tornado.TryDestroyCrystal(2));
        Assert.Equal(3, tornado.CrystalsDestroyed);
        Assert.False(tornado.BossSpawned);

        // Destroy 4th crystal -> Boss spawns
        Assert.True(tornado.TryDestroyCrystal(3));
        Assert.Equal(4, tornado.CrystalsDestroyed);
        Assert.True(tornado.BossSpawned);
        Assert.NotNull(tornado.BossEntityId);

        // Boss is alive, tornado not completed yet
        tornado.OnUpdate(_shard.CurrentTimeLong);
        Assert.False(tornado.IsCompleted);

        // Defeat boss
        if (_shard.Entities.TryGetValue(tornado.BossEntityId.Value, out var entity) && entity is CharacterEntity boss)
        {
            boss.SetCurrentHealth(0);
        }

        var initialXp = _player.CharacterEntity.ProgressionXp;
        tornado.OnUpdate(_shard.CurrentTimeLong);

        Assert.True(tornado.BossDefeated);
        Assert.True(tornado.IsCompleted);
        Assert.True(_player.CharacterEntity.ProgressionXp > initialXp);
    }
}
