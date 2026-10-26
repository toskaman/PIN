using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Threading.Tasks;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using GameServer.Systems.World;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Serilog;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Multiplayer;

/// <summary>
/// Release gate 2026-09-28: one shard per zone / per party instance. Simulated players only
/// (no FirefallClient.exe): they prove server-side isolation, not client rendering.
/// </summary>
public sealed class ShardHostIsolationTests : IDisposable
{
    private readonly List<FakeShard> _created = [];
    private readonly ShardHost _host;
    private ulong _nextCharacter = 0x1000;

    public ShardHostIsolationTests()
    {
        _host = new ShardHost(CreateFakeShard, new LoggerConfiguration().CreateLogger(), runShards: false);
    }

    private IShard CreateFakeShard(uint zoneId, ulong serial)
    {
        var shard = new FakeShard { ZoneId = zoneId, InstanceId = 0xF000 + serial };
        shard.Settings.LoadZoneEntities = true; // only SpawnInstanceBossIfNeeded reads it: FakeShard never ticks
        shard.EntityMan = new EntityManager(shard);
        shard.EncounterMan = new EncounterManager(shard);
        _created.Add(shard);
        return shard;
    }

    private TestPlayer NewPlayer(IShard shard, ulong squadId = 0)
    {
        ulong id = _nextCharacter += 0x100;
        var player = new TestPlayer(shard) { PlayerId = id, CharacterId = id, SocketId = (uint)id };
        var character = new CharacterEntity(shard, id) { Position = new Vector3(10, 10, 10), SquadId = squadId };
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);
        shard.Clients[player.SocketId] = player;
        shard.Entities[character.EntityId] = character;
        return player;
    }

    public void Dispose()
    {
        _host.Dispose();
        foreach (var s in _created)
        {
            s.Dispose();
        }
    }

    [Fact]
    public void TwoPlayers_InDifferentOpenWorldZones_DoNotShareWorldState()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var a = NewPlayer(newEden);
        var b = NewPlayer(newEden);

        var sertao = _host.Transfer(a, 1030);

        Assert.NotSame(newEden, sertao);
        Assert.Equal(448u, newEden.ZoneId);   // B's world did not switch
        Assert.Equal(1030u, sertao.ZoneId);
        Assert.Same(sertao, a.AssignedShard);
        Assert.Same(sertao, a.CharacterEntity!.Shard);
        Assert.Same(newEden, b.AssignedShard);
        Assert.False(newEden.Clients.ContainsKey(a.SocketId));
        Assert.False(newEden.Entities.ContainsKey(a.CharacterEntity.EntityId));
        Assert.True(sertao.Clients.ContainsKey(a.SocketId));
        Assert.True(newEden.Clients.ContainsKey(b.SocketId));
        Assert.True(newEden.Entities.ContainsKey(b.CharacterEntity!.EntityId));
    }

    [Fact]
    public void Transfer_ToCurrentZone_IsNoOp_AndOpenWorldShardIsReused()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var a = NewPlayer(newEden);
        Assert.Same(newEden, _host.Transfer(a, 448));
        Assert.True(newEden.Clients.ContainsKey(a.SocketId));

        var tusk1 = _host.Transfer(a, 162);
        var back = _host.Transfer(a, 448);
        var tusk2 = _host.Transfer(a, 162);
        Assert.Same(newEden, back);
        Assert.Same(tusk1, tusk2);
        Assert.Equal(2, _host.Shards.Count);
    }

    [Fact]
    public void Instances_ArePerSquad_AndSquadmatesShareTheirs()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var squad1a = NewPlayer(newEden, squadId: 11);
        var squad1b = NewPlayer(newEden, squadId: 11);
        var squad2 = NewPlayer(newEden, squadId: 22);
        var solo = NewPlayer(newEden);

        var i1a = _host.Transfer(squad1a, 1051);
        var i1b = _host.Transfer(squad1b, 1051);
        var i2 = _host.Transfer(squad2, 1051);
        var iSolo = _host.Transfer(solo, 1051);

        Assert.Same(i1a, i1b);
        Assert.NotSame(i1a, i2);
        Assert.NotSame(i1a, iSolo);
        Assert.NotSame(i2, iSolo);
        Assert.All(new[] { i1a, i2, iSolo }, s => Assert.Equal(1051u, s.ZoneId));
        Assert.Equal(2, i1a.Clients.Count);
    }

    [Fact]
    public void EachInstance_GetsItsOwnBoss()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var a = NewPlayer(newEden, squadId: 1);
        var b = NewPlayer(newEden, squadId: 2);

        var ia = _host.Transfer(a, 1069);
        var ib = _host.Transfer(b, 1069);

        var bossA = Assert.Single(ia.Encounters.Values.OfType<TitanBossEncounter>());
        var bossB = Assert.Single(ib.Encounters.Values.OfType<TitanBossEncounter>());
        Assert.NotSame(bossA, bossB);
        Assert.Empty(newEden.Encounters.Values.OfType<TitanBossEncounter>());
    }

    [Fact]
    public void ReenteringAnEmptyInstanceAfterItsBossWasBeaten_RespawnsTheBoss_BUG0144()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var a = NewPlayer(newEden, squadId: 7);
        var b = NewPlayer(newEden, squadId: 7);
        var instance = _host.Transfer(a, 1069);
        var first = Assert.Single(instance.Encounters.Values.OfType<TitanBossEncounter>());
        _host.Transfer(b, 1069);

        // boss beaten while both are inside: a squadmate joining an occupied instance does not bring it back
        instance.Encounters.Remove(instance.Encounters.First(e => ReferenceEquals(e.Value, first)).Key);
        _host.Transfer(b, 448);
        _host.Transfer(b, 1069);
        Assert.Empty(instance.Encounters.Values.OfType<TitanBossEncounter>());

        // everybody leaves; the party comes back for a new run before the idle release: same shard, new boss
        _host.Transfer(a, 448);
        _host.Transfer(b, 448);
        Assert.Same(instance, _host.Transfer(a, 1069));
        var second = Assert.Single(instance.Encounters.Values.OfType<TitanBossEncounter>());
        Assert.NotSame(first, second);

        // a boss still alive is never duplicated by re-entries
        _host.Transfer(a, 448);
        _host.Transfer(a, 1069);
        Assert.Same(second, Assert.Single(instance.Encounters.Values.OfType<TitanBossEncounter>()));
    }

    [Fact]
    public void IdleInstances_AreReleased_OpenWorldIsKept()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var a = NewPlayer(newEden);
        var instance = _host.Transfer(a, 833);
        _host.Transfer(a, 448);

        var t0 = new DateTime(2026, 9, 28, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(0, _host.ReleaseIdleInstances(t0, TimeSpan.FromSeconds(120)));
        Assert.Equal(0, _host.ReleaseIdleInstances(t0.AddSeconds(60), TimeSpan.FromSeconds(120)));
        Assert.Equal(1, _host.ReleaseIdleInstances(t0.AddSeconds(121), TimeSpan.FromSeconds(120)));
        Assert.DoesNotContain(instance, _host.Shards);
        Assert.Contains(newEden, _host.Shards);

        // A new run gets a fresh instance
        Assert.NotSame(instance, _host.Transfer(a, 833));
    }

    [Fact]
    public void OccupiedInstance_IsNeverReleased()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var a = NewPlayer(newEden);
        var instance = _host.Transfer(a, 833);
        var t0 = DateTime.UtcNow;
        Assert.Equal(0, _host.ReleaseIdleInstances(t0.AddHours(5), TimeSpan.FromSeconds(1)));
        Assert.Contains(instance, _host.Shards);
    }

    [Fact]
    public void ParallelTransfers_KeepEveryPlayerInExactlyOneShard()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var players = Enumerable.Range(0, 40).Select(i => NewPlayer(newEden, squadId: (ulong)(i % 5))).ToList();
        var zones = new uint[] { 448, 1030, 162, 1051, 833 };

        Parallel.For(0, 400, i =>
        {
            var p = players[i % players.Count];
            _host.Transfer(p, zones[(i * 7) % zones.Length]);
        });

        foreach (var p in players)
        {
            int count = _host.Shards.Count(s => s.Clients.ContainsKey(p.SocketId));
            Assert.Equal(1, count);
            Assert.True(p.AssignedShard.Clients.ContainsKey(p.SocketId));
            Assert.Same(p.AssignedShard, p.CharacterEntity!.Shard);
        }
    }
}

[Collection("StaticDB")]
public sealed class ShardHostRealShardTests
{
    [Fact]
    public void RealShards_ShareSquadsFriendsAndSeeGlobalClients()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
        var logger = new LoggerConfiguration().CreateLogger();
        var shards = new List<Shard>();
        ShardHost host = null!;
        host = new ShardHost((zone, serial) =>
        {
            var s = new Shard(60.0, 0xAB00 + serial, new GameServerSettings { ZoneId = zone, LoadMapsCollision = false, LoadZoneEntities = false }, new NullSender(), logger) { Host = host };
            shards.Add(s);
            return s;
        }, logger, runShards: false);

        var newEden = host.GetOrCreate(448, 0);
        var sertao = host.GetOrCreate(1030, 0);
        Assert.Same(newEden.Squads, sertao.Squads);
        Assert.Same(newEden.Friends, sertao.Friends);

        var p = new TestPlayer(sertao) { PlayerId = 0x5500, CharacterId = 0x5500, SocketId = 0x5500 };
        sertao.Clients[p.SocketId] = p;
        Assert.Contains(p, newEden.GlobalClients);
        Assert.DoesNotContain(p, newEden.Clients.Values);

        foreach (var s in shards)
        {
            s.Dispose();
        }
    }

    private sealed class NullSender : IPacketSender
    {
        public Task<bool> SendAsync(Memory<byte> packet, IPEndPoint endPoint) => Task.FromResult(true);
    }
}
