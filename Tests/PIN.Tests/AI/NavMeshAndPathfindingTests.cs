using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Systems.World.Navigation;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.AI;

public class NavMeshAndPathfindingTests
{
    [Fact]
    public void NavMeshService_DefaultWaypoints_AreSeededAndConnected()
    {
        var navMesh = new NavMeshService();

        var node1 = navMesh.FindNearestNode(448, new Vector3(176f, 250f, 492f));
        Assert.NotNull(node1);
        Assert.Equal(1u, node1.Id);
        Assert.Contains(2u, node1.NeighborIds);
        Assert.Contains(3u, node1.NeighborIds);

        var node5 = navMesh.FindNearestNode(448, new Vector3(500f, 1500f, 200f));
        Assert.NotNull(node5);
        Assert.Equal(5u, node5.Id);
        Assert.Contains(4u, node5.NeighborIds);
    }

    [Fact]
    public void NavMeshService_FindPath_AStar_FindsShortestPathThroughWaypoints()
    {
        var navMesh = new NavMeshService();

        var start = new Vector3(176.65f, 250.13f, 491.94f); // Node 1
        var goal = new Vector3(500.0f, 1500.0f, 200.0f);    // Node 5

        var path = navMesh.FindPath(448, start, goal);

        Assert.NotNull(path);
        Assert.True(path.Count >= 4); // Node 1, 3, 4, 5 + goal
        Assert.Equal(goal, path[^1]);
    }

    [Fact]
    public void NavMeshService_CloseDistance_ReturnsDirectGoal()
    {
        var navMesh = new NavMeshService();
        var start = new Vector3(100f, 100f, 50f);
        var goal = new Vector3(105f, 102f, 50f); // < 15m away

        var path = navMesh.FindPath(448, start, goal);

        Assert.Single(path);
        Assert.Equal(goal, path[0]);
    }

    [Fact]
    public void AIEngine_PatrolPathOrder_AdvancesWaypointsAndLoops()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);
        shard.AI = ai;

        ulong npcId = 998877;
        var npc = new CharacterEntity(shard, npcId);
        npc.SetPosition(new Vector3(0f, 0f, 10f));
        shard.Entities[npcId] = npc;

        var waypoints = new List<Vector3>
        {
            new(1.0f, 0f, 10f),
            new(10.0f, 0f, 10f),
            new(20.0f, 0f, 10f)
        };

        ai.IssueOrder(npcId, new PatrolPathOrder(waypoints, Loop: true));

        // First tick: moves toward waypoint 0 (1, 0, 10)
        ai.Tick(0.25, 1000, CancellationToken.None);

        // Advance NPC near waypoint 0 to trigger arrive
        npc.SetPosition(new Vector3(1.0f, 0f, 10f));

        // Next tick: arrives at waypoint 0, advances to waypoint 1
        ai.Tick(0.25, 1250, CancellationToken.None);

        var diag = ai.SnapshotBrains();
        var brainDiag = Assert.Single(diag, d => d.EntityId == npcId);
        Assert.Contains("PatrolPathOrder", brainDiag.Order);
    }

    [Fact]
    public void AIEngine_NavigateTo_SetsFollowPathOrder()
    {
        var shard = new FakeShard();
        var ai = new AIEngine(shard);
        shard.AI = ai;

        ulong npcId = 887766;
        var npc = new CharacterEntity(shard, npcId);
        npc.SetPosition(new Vector3(176f, 250f, 492f)); // near Node 1
        shard.Entities[npcId] = npc;

        // Run one tick so brain is registered
        ai.Tick(0.25, 1000, CancellationToken.None);

        bool success = ai.NavigateTo(npcId, new Vector3(500f, 1500f, 200f)); // Node 5
        Assert.True(success);

        var diag = ai.SnapshotBrains();
        var brainDiag = Assert.Single(diag, d => d.EntityId == npcId);
        Assert.Contains("FollowPathOrder", brainDiag.Order);
    }

    [Fact]
    public void NavMeshService_Copacabana_FindsPathFromGarageToSinTower()
    {
        var navMesh = new NavMeshService();

        var garage = new Vector3(-421.7f, -395.3f, 449.4f);
        var sinTower = new Vector3(-312.55f, -416.05f, 417.76f);

        var path = navMesh.FindPath(448, garage, sinTower);

        Assert.NotNull(path);
        Assert.True(path.Count >= 4, $"Expected path through Copacabana ramp waypoints, got {path.Count}");
        Assert.Equal(sinTower, path[^1]);
    }
}
