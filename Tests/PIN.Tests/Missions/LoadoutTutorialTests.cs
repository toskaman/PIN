using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using PIN.Tests.TestHelpers;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Round 31: mission 635 follows the prod-1962 NPE_LOADOUT_TUTORIAL encounter path.</summary>
[Collection("StaticDB")]
public sealed class LoadoutTutorialTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly FakeShard _shard = new();
    private readonly TestPlayer _player;
    private readonly MissionService _missions;
    private readonly Sink _sink = new();
    private readonly Logger _logger;

    public LoadoutTutorialTests()
    {
        _logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(_sink).CreateLogger();
        _shard.Logger = _logger;
        _player = new TestPlayer(_shard) { PlayerId = 0x6350, CharacterId = 0x6350 };
        _player.CharacterEntity = new CharacterEntity(_shard, _player.CharacterId);
        _player.CharacterEntity.SetControllingPlayer(_player);
        _missions = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _missions;
        _shard.Clients[(uint)_player.PlayerId] = _player;
    }

    [Fact]
    public void ActiveMission_StartsTheClientTutorialOnce()
    {
        Activate();
        Tick(2000);
        Tick(3000);
        Tick(30000);
        Assert.Equal(1, _missions.LoadoutTutorialStarts);

        Tick(70000); // retry after the client's 30 s timeout window
        Assert.Equal(2, _missions.LoadoutTutorialStarts);
    }

    [Fact]
    public void OpenedLoadout_ClosesRowZeroOnlyAfterTheTutorialWasStarted()
    {
        var state = Activate();
        Assert.True(_missions.HandleLoadoutTutorialMessage(_player, "", "OpenedLoadout", "{success=true}"));
        Assert.Equal((byte)1, state.Objectives.Values.Single(o => o.Order == 0).Status);

        Tick(2000);
        Assert.True(_missions.HandleLoadoutTutorialMessage(_player, "", "OpenedLoadout", "{success=true}"));
        Assert.Equal((byte)2, state.Objectives.Values.Single(o => o.Order == 0).Status);
        Assert.Equal((byte)1, state.Objectives.Values.Single(o => o.Order == 1).Status);
    }

    [Fact]
    public void ItemEquippedUiMessage_CannotCloseTheUpgradeRow()
    {
        var state = Activate();
        Tick(2000);
        _missions.HandleLoadoutTutorialMessage(_player, "", "OpenedLoadout", "{}");
        Assert.True(_missions.HandleLoadoutTutorialMessage(_player, "", "ItemEquipped", "{success=true}"));
        Assert.Equal((byte)1, state.Objectives.Values.Single(o => o.Order == 1).Status);
        Assert.DoesNotContain(635u, _player.CharacterEntity!.CompletedMissions);
    }

    [Fact]
    public void OtherMessages_AreNotClaimed_WhenTheMissionIsNotActive()
    {
        Assert.False(_missions.HandleLoadoutTutorialMessage(_player, "", "StartArc", "{arc: 1, board: 2}"));
        Assert.False(_missions.HandleLoadoutTutorialMessage(_player, "", "OpenedLoadout", "{}"));
    }

    private PlayerMissionState Activate()
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [635] = new() { Id = 635 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [635] = [new() { MissionId = 635, Order = 0, Name = "Open Loadout Menu", Description = "Access the Battleframe Loadout" },
                new() { MissionId = 635, Order = 1, Name = "Slot Weapon Upgrade", Description = "Upgrade Primary Weapon" }],
        });
        Assert.True(_missions.ActivateMission(_player, 635));
        var state = _missions.GetPlayerMission(_player.PlayerId, 635)!;
        state.ActivatedAtMs = 0;
        return state;
    }

    private void Tick(ulong now)
    {
        _shard.CurrentTimeLong = now;
        _missions.Tick(1.0, now, default);
    }

    public void Dispose()
    {
        _guard.Dispose();
        _logger.Dispose();
        _shard.Dispose();
    }

    private sealed class Sink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
