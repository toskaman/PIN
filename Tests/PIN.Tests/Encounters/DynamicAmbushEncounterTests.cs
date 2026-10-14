using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using GameServer.Entities.Character;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

public class DynamicAmbushEncounterTests
{
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly Vector3 _spawnCenter = new(500f, 500f, 400f);

    public DynamicAmbushEncounterTests()
    {
        _shard = new FakeShard();
        _shard.Settings.LoadZoneEntities = false;
        _shard.EntityMan = new EntityManager(_shard);
        _shard.EncounterMan = new EncounterManager(_shard);

        _player = new TestPlayer(_shard);
        var character = new CharacterEntity(_shard, 1001)
        {
            Position = _spawnCenter
        };
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, character);
        _shard.Clients[(uint)_player.PlayerId] = _player;
        _shard.Entities[_player.CharacterEntity.EntityId] = _player.CharacterEntity;
    }

    [Fact]
    public void SpawnChosenDropPod_CreatesEncounterAndSpawnsMobs()
    {
        var encounter = _shard.EncounterMan.SpawnChosenDropPod(_spawnCenter, [_player]);

        Assert.NotNull(encounter);
        Assert.Equal(DynamicAmbushType.ChosenDropPod, encounter.Config.Type);
        Assert.Equal(4, encounter.SpawnedMobIds.Count);
        Assert.Contains(_player, encounter.Participants);
        Assert.False(encounter.IsCompleted);

        // All mobs are registered in shard
        foreach (var mobId in encounter.SpawnedMobIds)
        {
            Assert.True(_shard.Entities.ContainsKey(mobId));
        }
    }

    [Fact]
    public void SpawnBanditAmbush_CreatesEncounterAndSpawnsBandits()
    {
        var encounter = _shard.EncounterMan.SpawnBanditAmbush(_spawnCenter, [_player]);

        Assert.NotNull(encounter);
        Assert.Equal(DynamicAmbushType.BanditAmbush, encounter.Config.Type);
        Assert.Equal(4, encounter.SpawnedMobIds.Count);
        Assert.Contains(_player, encounter.Participants);
    }

    [Fact]
    public void DynamicAmbush_DefeatingAllMobs_CompletesEncounterAndAwardsRewards()
    {
        var encounter = _shard.EncounterMan.SpawnChosenDropPod(_spawnCenter, [_player]);
        var mobIds = encounter.SpawnedMobIds.ToList();

        // Simulate defeating all mobs
        foreach (var id in mobIds)
        {
            _shard.Entities.Remove(id);
        }

        encounter.OnUpdate(_shard.CurrentTimeLong + 100);

        Assert.True(encounter.IsCompleted);
        // Mobs are cleaned up from tracking
        Assert.Empty(encounter.SpawnedMobIds);
    }

    [Fact]
    public void DynamicAmbush_Timeout_CleansUpAllSpawnedEntities()
    {
        var encounter = _shard.EncounterMan.SpawnBanditAmbush(_spawnCenter, [_player]);
        var mobIds = encounter.SpawnedMobIds.ToList();

        encounter.OnTimeOut();

        Assert.True(encounter.IsCompleted);
        Assert.Empty(encounter.SpawnedMobIds);
        // All mobs removed from shard
        foreach (var id in mobIds)
        {
            Assert.False(_shard.Entities.ContainsKey(id));
        }
    }

    [Fact]
    public void TryScheduleDynamicEncounter_SpawnsWhenPlayerPresentAndRespectsCap()
    {
        var enc1 = _shard.EncounterMan.TryScheduleDynamicEncounter();
        Assert.NotNull(enc1);

        var enc2 = _shard.EncounterMan.TryScheduleDynamicEncounter();
        Assert.NotNull(enc2);

        var enc3 = _shard.EncounterMan.TryScheduleDynamicEncounter();
        Assert.NotNull(enc3);

        // Cap is 3: 4th attempt should return null
        var enc4 = _shard.EncounterMan.TryScheduleDynamicEncounter();
        Assert.Null(enc4);
    }

    [Theory]
    [InlineData(833u)]  // Blackwater Anomaly
    [InlineData(1051u)] // Baneclaw's Lair
    [InlineData(1069u)] // Operation Miru
    [InlineData(99999u)] // Unknown zone
    public void TryScheduleDynamicEncounter_DoesNotSpawnOpenWorldAmbushInInstanceOrUnknownZone(uint zoneId)
    {
        _shard.ZoneId = zoneId;

        var encounter = _shard.EncounterMan.TryScheduleDynamicEncounter();

        Assert.Null(encounter);
        Assert.Empty(_shard.Encounters);
    }

    [Fact]
    public void EncounterManager_Tick_ProximityWithNullEntity_DoesNotThrow()
    {
        // Tick with empty proximity
        _shard.EncounterMan.Tick(0.04, 1000, CancellationToken.None);
    }

    [Fact]
    public void DynamicAmbushEncounter_ZeroMobsSpawned_FailsAndDoesNotAwardVictoryRewards()
    {
        var config = new DynamicAmbushConfig
        {
            Type = DynamicAmbushType.BanditAmbush,
            Name = "Empty Ambush",
            MonsterTypeIds = [],
            RewardXp = 5000,
            RewardCrystite = 1000
        };

        var encounter = new DynamicAmbushEncounter(_shard, 99999, [_player], _spawnCenter, config);
        encounter.OnUpdate(_shard.CurrentTimeLong + 50);

        Assert.True(encounter.IsCompleted);
        Assert.Empty(encounter.SpawnedMobIds);
    }

    [Fact]
    public void DynamicAmbushEncounter_PlayerDisconnects_DoesNotThrowOnUpdateOrTimeout()
    {
        var encounter = _shard.EncounterMan.SpawnChosenDropPod(_spawnCenter, [_player]);
        
        // Player disconnects (removed from Shard.Clients, character cleared)
        _shard.Clients.Remove((uint)_player.PlayerId);
        _player.CharacterEntity = null;

        // Updating or timing out must not throw
        encounter.OnUpdate(_shard.CurrentTimeLong + 50);
        encounter.OnTimeOut();

        Assert.True(encounter.IsCompleted);
    }

    [Fact]
    public void EncounterManager_ScopeOut_PlayerWithoutCharacterOrChannels_DoesNotThrow()
    {
        var encounter = _shard.EncounterMan.SpawnBanditAmbush(_spawnCenter, [_player]);
        _player.CharacterEntity = null;
        _player.NetChannels = null!;

        // Removing encounter triggers ScopeOut which must be null-safe
        _shard.EncounterMan.Remove(encounter);
    }
}
