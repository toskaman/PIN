using System;
using System.Collections.Generic;
using System.Linq;
using Aero.Protocol;
using AeroMessages.GSS.Character.Command;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using PIN.Tests.TestHelpers;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public sealed class NativeMissionUiRouteTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly FakeShard _shard = new();
    private readonly TestPlayer _player;
    private readonly MissionService _missions;
    private readonly ReceiptLogSink _sink = new();
    private readonly Logger _logger;

    public NativeMissionUiRouteTests()
    {
        _logger = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.Sink(_sink).CreateLogger();
        _shard.Logger = _logger;
        _shard.Settings.GssProtocolVersion = GssVersion.V74;
        _player = new TestPlayer(_shard) { CharacterId = 0 };
        _player.CharacterEntity = new CharacterEntity(_shard, _player.PlayerId);
        _player.CharacterEntity.SetControllingPlayer(_player);
        _missions = new MissionService(_shard, _shard.EventBus);
        _shard.Missions = _missions;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NativeAndCompatibilityRoutes_DecodeReceiptAndAdvanceEligibleObjective(bool native)
    {
        var state = Activate(501, "Use your jumpjets");
        Dispatch(native, Receipt("jumpjet"));
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Equal((byte)1, state.Objectives[2].Status);
        Assert.Contains(_sink.Events, e => e.MessageTemplate.Text.StartsWith("ClientUIEvent received") &&
            e.Properties["Event"].ToString() == "\"jumpjet\"");
        Assert.DoesNotContain(_sink.Events, e => e.MessageTemplate.Text.StartsWith("Unhandled message"));
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(true, "   ")]
    [InlineData(true, "jumpjet;complete")]
    [InlineData(true, "jumpjet\n")]
    [InlineData(false, "jumpjet;complete")]
    public void BothRoutes_RejectInvalidReceiptStrings(bool native, string value)
    {
        var state = Activate(501, "Use your jumpjets");
        Dispatch(native, Receipt(value));
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Contains(_sink.Events, e => e.MessageTemplate.Text.StartsWith("ClientUIEvent rejected"));
        Assert.DoesNotContain(_sink.Events, e => e.MessageTemplate.Text.StartsWith("ClientUIEvent received"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothRoutes_RejectExcessiveReceiptLength(bool native)
    {
        var state = Activate(501, "Use your jumpjets");
        Dispatch(native, Receipt("jumpjet" + new string('a', 64)));
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Contains(_sink.Events, e => e.MessageTemplate.Text.StartsWith("ClientUIEvent rejected"));
    }

    [Theory]
    [InlineData(425u, "terminal_garage")]
    [InlineData(469u, "sin_uplink")]
    [InlineData(636u, "terminal_sin")]
    public void NativeRoute_UsesUntrustedReceiptPathForProtectedTutorials(uint missionId, string value)
    {
        var state = Activate(missionId, "Interact with the Garage or SIN uplink");
        Dispatch(true, Receipt(value));
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Contains(_sink.Events, e => e.MessageTemplate.Text.StartsWith("ClientUIEvent received"));
        Assert.DoesNotContain(missionId, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothRoutes_MalformedPayloadDoesNotAdvanceAndDispatchContainsDecodeFailure(bool native)
    {
        var state = Activate(501, "Use your jumpjets");
        var exception = Record.Exception(() => Dispatch(native, new GamePacket(default, Array.Empty<byte>())));
        Assert.Null(exception);
        Assert.Equal((byte)1, state.Objectives[1].Status);
        Assert.Contains(_sink.Events, e => e.Level == LogEventLevel.Error ||
            e.MessageTemplate.Text.StartsWith("ClientUIEvent rejected"));
        Assert.DoesNotContain(_sink.Events, e => e.MessageTemplate.Text.StartsWith("ClientUIEvent received"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoadoutReceipt_AdvancesOpeningOnlyAndCannotCompleteWeaponUpgrade(bool native)
    {
        var state = Activate(635, "Open Loadout Menu");
        state.Objectives[2].Title = "Slot Weapon Upgrade";
        state.Objectives[2].Description = "Upgrade Primary Weapon";
        Dispatch(native, Receipt("loadout"));
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Assert.Equal((byte)1, state.Objectives[2].Status);
        Dispatch(native, Receipt("loadout"));
        Assert.Equal((byte)1, state.Objectives[2].Status);
        Assert.DoesNotContain(635u, _player.CharacterEntity!.CompletedMissions);
    }

    [Theory]
    [InlineData(true, "slot_gear")]
    [InlineData(false, "slot_gear")]
    [InlineData(true, "equip_weapon")]
    [InlineData(false, "equip_weapon")]
    [InlineData(true, "upgrade_primary_weapon")]
    [InlineData(false, "upgrade_primary_weapon")]
    public void WeaponUpgradeCannotBeClaimedByUntrustedUiReceipt(bool native, string receipt)
    {
        var state = Activate(635, "Open Loadout Menu");
        state.Objectives[2].Title = "Slot Weapon Upgrade";
        state.Objectives[2].Description = "Upgrade Primary Weapon";
        Dispatch(native, Receipt("loadout"));
        Assert.Equal((byte)2, state.Objectives[1].Status);
        Dispatch(native, Receipt(receipt));
        Assert.Equal((byte)1, state.Objectives[2].Status);
        Assert.DoesNotContain(635u, _player.CharacterEntity!.CompletedMissions);
    }

    private PlayerMissionState Activate(uint missionId, string title)
    {
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [missionId] = new() { Id = missionId } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [missionId] = [new() { MissionId = missionId, Order = 1, Name = title },
                new() { MissionId = missionId, Order = 2, Name = "Return to your contact" }]
        });
        _missions.ActivateMission(_player, missionId);
        var state = _missions.GetPlayerMission(_player.PlayerId, missionId)!;
        state.ActivatedAtMs = 0;
        return state;
    }

    private static GamePacket Receipt(string value)
    {
        new ClientUIEvent { Unk = value }.SerializeToMemory(out var memory);
        return new GamePacket(default, memory);
    }

    private void Dispatch(bool native, GamePacket packet)
    {
        Base controller = native ? new MissionAndMarkerController() : new BaseController();
        controller.Init(_player, _player, _shard, _logger);
        var messageId = GssTables.GetMessageId(_shard.Settings.GssProtocolVersion, GssTables.Ns.Character,
            GssTables.Kind.Command, (int)GssCharacterCommand.ClientUIEvent);
        if (native)
        {
            Assert.Equal((byte)4, GssTables.GetMessageId(_shard.Settings.GssProtocolVersion,
                GssTables.Ns.Character, GssTables.Kind.View, controller.ViewOrdinal));
            Assert.Equal((byte)196, messageId);
        }
        controller.HandlePacket(_player, _player, _player.CharacterEntity!.EntityId, messageId, packet, _logger);
    }

    public void Dispose()
    {
        _guard.Dispose();
        _logger.Dispose();
        _shard.Dispose();
    }

    private sealed class ReceiptLogSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];
        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
