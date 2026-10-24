using System.Collections.Generic;
using System.Linq;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Round 26: 497 "Upgrade to an Advanced Battleframe" must not soft-lock a player who already owns one.</summary>
[Collection("StaticDB")]
public sealed class AdvancedFrameRowTests : System.IDisposable
{
    private readonly SdbTableGuard _guard = new();

    public void Dispose() => _guard.Dispose();

    [Theory]
    [InlineData(true, (byte)3)]
    [InlineData(false, (byte)2)]
    public void AdvancedFrameRow_CompletesAtOnceOnlyWhenAnAdvancedFrameIsOwned(bool ownsAdvanced, byte expectedStatus)
    {
        _ = AuditSdb.Raw;
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { PlayerId = 0x9300, CharacterId = 0x9300 };
        var character = new CharacterEntity(shard, player.CharacterId);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);
        if (ownsAdvanced)
        {
            Assert.True(player.Inventory.EnsureBattleframeLoadout(76331));
        }

        var controller = new MissionAndMarkerController();
        controller.Init(player, player, shard, new LoggerConfiguration().CreateLogger());
        var service = new MissionService(shard, shard.EventBus);
        shard.Missions = service;
        shard.Clients[(uint)player.PlayerId] = player;
        SDBInterface.SetMissionsForTesting(new Dictionary<uint, Mission> { [9497] = new() { Id = 9497 } });
        SDBInterface.SetMissionObjectivesForTesting(new Dictionary<uint, List<MissionObjective>>
        {
            [9497] =
            [
                new() { MissionId = 9497, Order = 0, Name = "Kill 1 Chosen", Description = "Kill 1 Chosen" },
                new() { MissionId = 9497, Order = 1, Name = "Complete Advanced Battlelab", Description = "Upgrade to an Advanced Battleframe" },
            ],
        });

        Assert.True(service.ActivateMission(player, 9497));
        var state = service.GetPlayerMission(player.PlayerId, 9497);
        service.AdvanceObjective(player, 9497, state.Objectives.Values.First(o => o.Order == 0).ObjectiveIdx);
        Assert.Equal(expectedStatus, state.Status);
    }
}
