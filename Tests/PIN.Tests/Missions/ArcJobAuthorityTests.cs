using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.Missions;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Missions;

[Collection("StaticDB")]
public sealed class ArcJobAuthorityTests
{
    private static int _nextCharacterId = 200_000;

    public ArcJobAuthorityTests()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
    }

    [Fact]
    public void StartArc_RejectsRequestWithoutAuthorizedBoard()
    {
        var (shard, player, _) = CreatePlayer(authorized: false);
        var arc = ArcJobService.Offers(448, 10001, 20, DateTime.UtcNow).First();

        Assert.False(ArcJobService.StartArc(player, shard, arc.Id, 10001));
        Assert.Empty(shard.Encounters);
        Assert.Null(ArcJobService.ActiveArc(player.CharacterId));
    }

    [Fact]
    public void StartArc_AcceptsOnlyCurrentLocalOffer_AndOnceAtATime()
    {
        var (shard, player, board) = CreatePlayer();
        var offers = ArcJobService.Offers(448, 10001, 20, DateTime.UtcNow);
        var unoffered = ArcJobService.Jobs.First(j => j.Zone == 448 && offers.All(o => o.Id != j.Id));
        ArcJobService.SendBoard(player, shard, board.EntityId, board.Position);

        Assert.False(ArcJobService.StartArc(player, shard, unoffered.Id, 10001));
        Assert.False(ArcJobService.StartArc(player, shard, offers[0].Id, 10004));
        Assert.True(ArcJobService.StartArc(player, shard, offers[0].Id, 10001));
        Assert.False(ArcJobService.StartArc(player, shard, offers[0].Id, 10001));
        Assert.Single(shard.Encounters);
    }

    [Fact]
    public void StartArc_RejectsBoardAfterPlayerMovesAway()
    {
        var (shard, player, board) = CreatePlayer();
        var arc = ArcJobService.Offers(448, 10001, 20, DateTime.UtcNow).First();
        ArcJobService.SendBoard(player, shard, board.EntityId, board.Position);
        player.CharacterEntity!.Position = new Vector3(500, 500, 0);

        Assert.False(ArcJobService.StartArc(player, shard, arc.Id, 10001));
        Assert.Empty(shard.Encounters);
    }

    [Fact]
    public void StartArc_RejectsJobFromAnotherZone()
    {
        var (shard, player, board) = CreatePlayer();
        var otherZoneJob = ArcJobService.Jobs.First(j => j.Zone != shard.ZoneId);
        ArcJobService.SendBoard(player, shard, board.EntityId, board.Position);

        Assert.False(ArcJobService.StartArc(player, shard, otherZoneJob.Id, 10001));
        Assert.Empty(shard.Encounters);
    }

    [Fact]
    public void CancelArc_EndsEncounterWithoutRewardOrCompletion()
    {
        var (shard, player, board) = CreatePlayer();
        var arc = ArcJobService.Offers(448, 10001, 20, DateTime.UtcNow).First();
        ArcJobService.SendBoard(player, shard, board.EntityId, board.Position);
        Assert.True(ArcJobService.StartArc(player, shard, arc.Id, 10001));
        var encounter = Assert.IsType<DynamicAmbushEncounter>(Assert.Single(shard.Encounters.Values));

        Assert.True(ArcJobService.HandleUiMessage(player, shard, "CancelArc", string.Empty, string.Empty));
        Assert.True(encounter.IsCompleted);
        Assert.Null(ArcJobService.ActiveArc(player.CharacterId));
        encounter.OnSuccess();
        Assert.Null(ArcJobService.ActiveArc(player.CharacterId));
    }

    [Fact]
    public void FailedArc_ReleasesPlayerForAnotherJob()
    {
        var (shard, player, board) = CreatePlayer();
        var arc = ArcJobService.Offers(448, 10001, 20, DateTime.UtcNow).First();
        ArcJobService.SendBoard(player, shard, board.EntityId, board.Position);
        Assert.True(ArcJobService.StartArc(player, shard, arc.Id, 10001));
        var encounter = Assert.IsType<DynamicAmbushEncounter>(Assert.Single(shard.Encounters.Values));

        encounter.OnFailure();

        Assert.Null(ArcJobService.ActiveArc(player.CharacterId));
        Assert.True(ArcJobService.StartArc(player, shard, arc.Id, 10001));
    }

    [Fact]
    public void ShardDeparture_AbandonsArcAndReleasesActiveJob()
    {
        var (shard, player, board) = CreatePlayer();
        var arc = ArcJobService.Offers(448, 10001, 20, DateTime.UtcNow).First();
        ArcJobService.SendBoard(player, shard, board.EntityId, board.Position);
        Assert.True(ArcJobService.StartArc(player, shard, arc.Id, 10001));
        var encounter = Assert.IsType<DynamicAmbushEncounter>(Assert.Single(shard.Encounters.Values));

        shard.EncounterMan.OnPlayerLeft(player);
        shard.EncounterMan.ProcessDepartures();

        Assert.True(encounter.IsCompleted);
        Assert.Null(ArcJobService.ActiveArc(player.CharacterId));
    }

    [Fact]
    public void StartArc_HandlesOversizedNumericPayload()
    {
        var (shard, player, _) = CreatePlayer();

        Assert.False(ArcJobService.HandleUiMessage(player, shard, "StartArc", string.Empty,
            "{\"arc\":999999999999999999999999,\"board\":10001}"));
        Assert.Empty(shard.Encounters);
    }

    private static (FakeShard Shard, TestPlayer Player, DeployableEntity Board) CreatePlayer(bool authorized = true)
    {
        var shard = new FakeShard();
        shard.EncounterMan = new EncounterManager(shard);
        var id = (ulong)Interlocked.Increment(ref _nextCharacterId);
        var player = new TestPlayer(shard) { CharacterId = id, PlayerId = id };
        var character = new CharacterEntity(shard, id) { Position = Vector3.Zero };
        character.SetControllingPlayer(player);
        character.SetLevel(20);
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);
        var board = new DeployableEntity(shard, shard.GetNextGuid(), 3046, 0) { Position = new Vector3(2, 0, 0) };
        shard.Entities[board.EntityId] = board;
        if (authorized)
        {
            character.SetAuthorizedTerminal(new AuthorizedTerminalData
            {
                TerminalType = 15,
                TerminalId = 0,
                TerminalEntityId = board.AeroEntityId.Backing,
            });
        }
        return (shard, player, board);
    }
}
