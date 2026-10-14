using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using GameServer.Entities.Character;
using GameServer.Entities.Outpost;
using GameServer.Systems.Warfront;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Warfront;

public class WarfrontDirectorTests
{
    private readonly FakeShard _shard;
    private readonly OutpostEntity _outpost;
    private readonly uint _outpostId = 101;

    public WarfrontDirectorTests()
    {
        _shard = new FakeShard();

        // Create a test outpost record (Accord controlled, faction 1)
        var record = new GameServer.StaticDB.Records.customdata.Outpost
        {
            OutpostName = 10001,
            Position = new Vector3(100, 200, 10),
            FactionId = 1,
            SinUnlockIndex = (byte)_outpostId,
            Radius = 30f,
            LevelBandId = 1,
            MarkerType = 1,
            OutpostType = 1,
            SpawnPoints = [new() { Position = new Vector3(100, 200, 10) }]
        };

        _outpost = new OutpostEntity(_shard, 5001, record);
        var zoneOutposts = new ConcurrentDictionary<uint, OutpostEntity>();
        zoneOutposts[_outpostId] = _outpost;
        _shard.Outposts[_shard.ZoneId] = zoneOutposts;
        _shard.Entities[_outpost.EntityId] = _outpost;
    }

    [Fact]
    public void TriggerIncursion_StartsIncursionAndSpawnsInvaders()
    {
        Assert.Equal((byte)1, _outpost.Outpost_ObserverView.FactionIdProp);
        Assert.Equal((byte)0, _outpost.Outpost_ObserverView.UnderAttackProp);

        bool triggered = _shard.Warfront.TriggerIncursion(_outpostId);

        Assert.True(triggered);
        Assert.Equal((byte)1, _outpost.Outpost_ObserverView.UnderAttackProp);

        var active = _shard.Warfront.GetActiveIncursions();
        Assert.True(active.TryGetValue(_outpostId, out var incursion));
        Assert.Equal(IncursionPhase.UnderAttack, incursion.Phase);
        Assert.NotEmpty(incursion.InvaderEntityIds);
    }

    [Fact]
    public void Tick_DefenseVictory_WhenInvadersDefeated()
    {
        _shard.Warfront.TriggerIncursion(_outpostId);
        var active = _shard.Warfront.GetActiveIncursions();
        Assert.True(active.TryGetValue(_outpostId, out var incursion));

        // Simulate all invaders killed by removing them from shard entities
        foreach (var id in incursion.InvaderEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        // Tick director
        _shard.Warfront.Tick(0.05, _shard.CurrentTimeLong + 1000, CancellationToken.None);

        // Outpost defended: UnderAttack reset, Faction remains Accord (1), incursion removed
        Assert.Equal((byte)0, _outpost.Outpost_ObserverView.UnderAttackProp);
        Assert.Equal((byte)1, _outpost.Outpost_ObserverView.FactionIdProp);
        Assert.Equal(0f, _outpost.Outpost_ObserverView.ProgressProp);
        Assert.False(_shard.Warfront.GetActiveIncursions().ContainsKey(_outpostId));
    }

    [Fact]
    public void Tick_DefenseFailed_WhenTimerExpires_CapturesOutpostForChosen()
    {
        _shard.Warfront.TriggerIncursion(_outpostId);
        var active = _shard.Warfront.GetActiveIncursions();
        Assert.True(active.TryGetValue(_outpostId, out var incursion));

        // Advance time past 3-minute defense expiration (180,000ms)
        ulong expiredTime = incursion.DefenseExpiresAt + 1000;
        _shard.Warfront.Tick(0.05, expiredTime, CancellationToken.None);

        // Outpost should now be captured by Chosen (Faction 2)
        Assert.Equal((byte)0, _outpost.Outpost_ObserverView.UnderAttackProp);
        Assert.Equal((byte)2, _outpost.Outpost_ObserverView.FactionIdProp);
        Assert.Equal(1.0f, _outpost.Outpost_ObserverView.ProgressProp);
        Assert.Equal(IncursionPhase.CapturedByChosen, incursion.Phase);
        Assert.NotEmpty(incursion.GarrisonEntityIds);
    }

    [Fact]
    public void Tick_Recapture_WhenGarrisonDefeated_RestoresAccordControl()
    {
        _shard.Warfront.TriggerIncursion(_outpostId);
        var active = _shard.Warfront.GetActiveIncursions();
        Assert.True(active.TryGetValue(_outpostId, out var incursion));

        // Let incursion expire so Chosen capture it
        _shard.Warfront.Tick(0.05, incursion.DefenseExpiresAt + 1000, CancellationToken.None);
        Assert.Equal((byte)2, _outpost.Outpost_ObserverView.FactionIdProp);

        // Simulate players clearing the Chosen garrison
        foreach (var id in incursion.GarrisonEntityIds)
        {
            _shard.Entities.Remove(id);
        }

        // Tick director
        _shard.Warfront.Tick(0.05, incursion.DefenseExpiresAt + 5000, CancellationToken.None);

        // Outpost liberated and returned to Accord (1)
        Assert.Equal((byte)1, _outpost.Outpost_ObserverView.FactionIdProp);
        Assert.Equal(0f, _outpost.Outpost_ObserverView.ProgressProp);
        Assert.False(_shard.Warfront.GetActiveIncursions().ContainsKey(_outpostId));
    }

    [Fact]
    public void RecaptureOutpost_ForcesLiberation()
    {
        _shard.Warfront.TriggerIncursion(_outpostId);
        _shard.Warfront.Tick(0.05, _shard.CurrentTimeLong + 200_000, CancellationToken.None);
        Assert.Equal((byte)2, _outpost.Outpost_ObserverView.FactionIdProp);

        bool recaptured = _shard.Warfront.RecaptureOutpost(_outpostId);

        Assert.True(recaptured);
        Assert.Equal((byte)1, _outpost.Outpost_ObserverView.FactionIdProp);
        Assert.Equal((byte)0, _outpost.Outpost_ObserverView.UnderAttackProp);
        Assert.False(_shard.Warfront.GetActiveIncursions().ContainsKey(_outpostId));
    }
}
