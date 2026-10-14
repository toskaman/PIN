using System;
using System.Collections.Generic;
using System.Numerics;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Entities.Thumper;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using GameServer.Systems.World;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Multiplayer;

/// <summary>
/// Release gate 2026-09-28 (multi-shard): what a player leaves behind when changing zone. Simulated players only.
/// </summary>
public sealed class ShardDepartureCleanupTests : IDisposable
{
    private readonly List<FakeShard> _created = [];
    private readonly ShardHost _host;

    public ShardDepartureCleanupTests()
    {
        _host = new ShardHost(CreateFakeShard, new LoggerConfiguration().CreateLogger(), runShards: false);
    }

    [Fact]
    public void Transfer_RemovesCalledDownVehicle_FromTheZoneLeft()
    {
        var newEden = _host.GetOrCreate(448, 0);
        var player = NewPlayer(newEden, 0x7100);
        var vehicle = new VehicleEntity(newEden, 0x7190, player.CharacterEntity);
        vehicle.SetOwningPlayer(player);
        newEden.Entities[vehicle.EntityId] = vehicle;
        var strangers = new VehicleEntity(newEden, 0x7191);
        newEden.Entities[strangers.EntityId] = strangers;

        _host.Transfer(player, 1030);

        Assert.False(newEden.Entities.ContainsKey(vehicle.EntityId));
        Assert.True(newEden.Entities.ContainsKey(strangers.EntityId));
    }

    [Fact]
    public void Transfer_AbandonsSoloThumper_AndDropsParticipation()
    {
        var newEden = (FakeShard)_host.GetOrCreate(448, 0);
        var player = NewPlayer(newEden, 0x7200);
        var thumper = NewThumper(newEden, player, 0x7280);

        _host.Transfer(player, 1030);
        int abandoned = newEden.EncounterMan.ProcessDepartures();

        Assert.Equal(1, abandoned);
        Assert.DoesNotContain(player, thumper.Participants);
        Assert.False(newEden.Entities.ContainsKey(0x7281));
    }

    [Fact]
    public void Transfer_KeepsSquadThumper_WhileADefenderRemains()
    {
        var newEden = (FakeShard)_host.GetOrCreate(448, 0);
        var caller = NewPlayer(newEden, 0x7300);
        var mate = NewPlayer(newEden, 0x7400);
        var thumper = NewThumper(newEden, caller, 0x7380);
        thumper.Participants.Add(mate);

        _host.Transfer(caller, 1030);
        int abandoned = newEden.EncounterMan.ProcessDepartures();

        Assert.Equal(0, abandoned);
        Assert.DoesNotContain(caller, thumper.Participants);
        Assert.Contains(mate, thumper.Participants);
        Assert.True(newEden.Entities.ContainsKey(0x7381));
    }

    private Thumper NewThumper(FakeShard shard, TestPlayer owner, ulong encounterId)
    {
        var def = new ResourceNodeBeaconCalldownCommandDef { ResourceNodeBeaconId = 1, LandedAbility = 100, CompletedAbility = 101, CalldownTimeMs = 5000, Health = 2000 };
        var entity = new ThumperEntity(shard, encounterId + 1, 1, new Vector3(50, 50, 0), owner.CharacterEntity, def);
        shard.Entities[entity.EntityId] = entity;
        var thumper = new Thumper(shard, encounterId, new HashSet<INetworkPlayer> { owner }, entity);
        shard.Encounters[encounterId] = thumper;
        return thumper;
    }

    private IShard CreateFakeShard(uint zoneId, ulong serial)
    {
        var shard = new FakeShard { ZoneId = zoneId, InstanceId = 0xE000 + serial };
        shard.EntityMan = new EntityManager(shard);
        shard.EncounterMan = new EncounterManager(shard);
        _created.Add(shard);
        return shard;
    }

    private static TestPlayer NewPlayer(IShard shard, ulong id)
    {
        var player = new TestPlayer(shard) { PlayerId = id, CharacterId = id, SocketId = (uint)id };
        var character = new CharacterEntity(shard, id) { Position = new Vector3(10, 10, 10) };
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
}
