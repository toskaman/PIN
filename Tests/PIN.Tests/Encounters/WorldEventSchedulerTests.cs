using System.Linq;
using System.Numerics;
using GameServer.Entities.Character;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Encounters;

/// <summary>
/// Release gate 2026-09-28: crashed LGV / crashed thumper / Melding tornado now have a production scheduler,
/// and an instance boss can be fought again once the previous run's encounter is gone.
/// </summary>
[Collection("CrashedLgvRoll")]
public class WorldEventSchedulerTests
{
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;

    public WorldEventSchedulerTests()
    {
        _shard = new FakeShard();
        _shard.Settings.LoadZoneEntities = false;
        _shard.EntityMan = new EntityManager(_shard);
        _shard.EncounterMan = new EncounterManager(_shard);
        _shard.ZoneId = 448;

        _player = new TestPlayer(_shard);
        var character = new CharacterEntity(_shard, 1001) { Position = new Vector3(500f, 500f, 400f) };
        character.SetControllingPlayer(_player);
        _player.CharacterEntity = character;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _player, character);
        _shard.Clients[(uint)_player.PlayerId] = _player;
        _shard.Entities[character.EntityId] = character;
    }

    [Theory]
    [InlineData(0, typeof(CrashedLgv))]
    [InlineData(1, typeof(CrashedThumper))]
    [InlineData(2, typeof(MeldingTornado))]
    public void Scheduler_SpawnsEachWorldEventKind(int kind, System.Type expected)
    {
        var encounter = _shard.EncounterMan.TryScheduleWorldEvent(kind);
        Assert.NotNull(encounter);
        Assert.IsType(expected, encounter);
        Assert.Contains(encounter, _shard.Encounters.Values);
    }

    [Fact]
    public void Scheduler_SpreadsEventsOverDifferentAreas_UpToTheCap()
    {
        // Round 7: twice as many events, up to four at once, each in its own area (>= 300 m apart).
        AddPlayer(2002, new Vector3(2500f, 500f, 400f));
        AddPlayer(2003, new Vector3(500f, 2500f, 400f));
        AddPlayer(2004, new Vector3(2500f, 2500f, 400f));
        AddPlayer(2005, new Vector3(-1500f, 2500f, 400f));

        for (int i = 0; i < EncounterManager.MaxConcurrentWorldEvents; i++)
        {
            Assert.NotNull(_shard.EncounterMan.TryScheduleWorldEvent());
        }

        Assert.Null(_shard.EncounterMan.TryScheduleWorldEvent());
        var events = _shard.Encounters.Values.Where(EncounterManager.IsWorldEvent).ToList();
        Assert.Equal(EncounterManager.MaxConcurrentWorldEvents, events.Count);
        var positions = events.Select(e => e switch
        {
            CrashedLgv l => l.WreckPosition,
            CrashedThumper c => c.ThumperPosition,
            MeldingTornado m => m.TornadoCenter,
            _ => Vector3.Zero,
        }).ToList();
        for (int a = 0; a < positions.Count; a++)
        {
            for (int b = a + 1; b < positions.Count; b++)
            {
                Assert.True(Vector2.Distance(new Vector2(positions[a].X, positions[a].Y), new Vector2(positions[b].X, positions[b].Y)) >= EncounterManager.MinWorldEventSpacing);
            }
        }

        // A finished event frees its slot.
        _shard.EncounterMan.Remove(events[0]);
        Assert.NotNull(_shard.EncounterMan.TryScheduleWorldEvent());
    }

    private void AddPlayer(ulong id, Vector3 position)
    {
        var player = new TestPlayer(_shard) { PlayerId = id, CharacterId = id, SocketId = (uint)id };
        var character = new CharacterEntity(_shard, id) { Position = position };
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        _shard.Clients[player.SocketId] = player;
        _shard.Entities[character.EntityId] = character;
    }

    [Theory]
    [InlineData(833u)]
    [InlineData(1051u)]
    [InlineData(99999u)]
    public void Scheduler_DoesNotSpawnInInstanceOrUnknownZone(uint zoneId)
    {
        _shard.ZoneId = zoneId;
        Assert.Null(_shard.EncounterMan.TryScheduleWorldEvent());
        Assert.DoesNotContain(_shard.Encounters.Values, e => e is CrashedLgv or CrashedThumper or MeldingTornado);
    }

    [Fact]
    public void Scheduler_DoesNotSpawnForPlayerInSafeZone()
    {
        _player.CharacterEntity.Position = new Vector3(-360f, -400f, 400f); // Copacabana
        Assert.Null(_shard.EncounterMan.TryScheduleWorldEvent());
    }

    [Fact]
    public void InstanceBoss_RespawnsForNextRun_ButNotWhileAlive()
    {
        _shard.Settings.LoadZoneEntities = true;
        _shard.EncounterMan.SpawnInstanceBossIfNeeded(1051);
        var first = Assert.Single(_shard.Encounters.Values.OfType<TitanBossEncounter>());

        _shard.EncounterMan.SpawnInstanceBossIfNeeded(1051);
        Assert.Single(_shard.Encounters.Values.OfType<TitanBossEncounter>());

        _shard.EncounterMan.Remove(first);
        Assert.Empty(_shard.Encounters.Values.OfType<TitanBossEncounter>());

        _shard.EncounterMan.SpawnInstanceBossIfNeeded(1051);
        var second = Assert.Single(_shard.Encounters.Values.OfType<TitanBossEncounter>());
        Assert.NotSame(first, second);
    }
}
