using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Serilog;

namespace GameServer.Systems.World.Navigation;

public class NavMeshService
{
    private readonly ILogger _logger = Log.ForContext<NavMeshService>();
    private readonly ConcurrentDictionary<uint, ConcurrentDictionary<uint, NavNode>> _nodesByZone = new();

    public NavMeshService()
    {
        SeedDefaultWaypoints();
    }

    public void AddNode(uint zoneId, NavNode node)
    {
        var zoneNodes = _nodesByZone.GetOrAdd(zoneId, _ => new ConcurrentDictionary<uint, NavNode>());
        zoneNodes[node.Id] = node;
    }

    public void ConnectNodes(uint zoneId, uint nodeAId, uint nodeBId)
    {
        if (_nodesByZone.TryGetValue(zoneId, out var zoneNodes))
        {
            if (zoneNodes.TryGetValue(nodeAId, out var a) && !a.NeighborIds.Contains(nodeBId))
            {
                a.NeighborIds.Add(nodeBId);
            }

            if (zoneNodes.TryGetValue(nodeBId, out var b) && !b.NeighborIds.Contains(nodeAId))
            {
                b.NeighborIds.Add(nodeAId);
            }
        }
    }

    public NavNode FindNearestNode(uint zoneId, Vector3 position, float maxRadius = 300f)
    {
        if (!_nodesByZone.TryGetValue(zoneId, out var zoneNodes) || zoneNodes.IsEmpty)
        {
            return null;
        }

        NavNode closest = null;
        float bestDistSq = maxRadius * maxRadius;

        foreach (var node in zoneNodes.Values)
        {
            float distSq = Vector3.DistanceSquared(position, node.Position);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                closest = node;
            }
        }

        return closest;
    }

    public IReadOnlyList<Vector3> FindPath(uint zoneId, Vector3 start, Vector3 goal)
    {
        float directDist = Vector3.Distance(start, goal);
        if (directDist < 15.0f)
        {
            return [goal];
        }

        var startNode = FindNearestNode(zoneId, start);
        var goalNode = FindNearestNode(zoneId, goal);

        if (startNode == null || goalNode == null || startNode.Id == goalNode.Id)
        {
            return [goal];
        }

        var pathNodes = RunAStar(zoneId, startNode, goalNode);
        if (pathNodes == null || pathNodes.Count == 0)
        {
            return [goal];
        }

        var result = new List<Vector3>(pathNodes.Count + 1);
        foreach (var node in pathNodes)
        {
            result.Add(node.Position);
        }

        result.Add(goal);
        return result;
    }

    private List<NavNode> RunAStar(uint zoneId, NavNode start, NavNode goal)
    {
        if (!_nodesByZone.TryGetValue(zoneId, out var zoneNodes))
        {
            return null;
        }

        var openSet = new PriorityQueue<uint, float>();
        var cameFrom = new Dictionary<uint, uint>();
        var gScore = new Dictionary<uint, float> { [start.Id] = 0f };
        var fScore = new Dictionary<uint, float> { [start.Id] = Vector3.Distance(start.Position, goal.Position) };

        openSet.Enqueue(start.Id, fScore[start.Id]);
        var inOpenSet = new HashSet<uint> { start.Id };

        while (openSet.Count > 0)
        {
            uint currentId = openSet.Dequeue();
            inOpenSet.Remove(currentId);

            if (currentId == goal.Id)
            {
                return ReconstructPath(zoneNodes, cameFrom, currentId);
            }

            if (!zoneNodes.TryGetValue(currentId, out var currentNode))
            {
                continue;
            }

            float currentG = gScore[currentId];

            foreach (uint neighborId in currentNode.NeighborIds)
            {
                if (!zoneNodes.TryGetValue(neighborId, out var neighborNode))
                {
                    continue;
                }

                float tentativeG = currentG + Vector3.Distance(currentNode.Position, neighborNode.Position);
                if (!gScore.TryGetValue(neighborId, out float neighborG) || tentativeG < neighborG)
                {
                    cameFrom[neighborId] = currentId;
                    gScore[neighborId] = tentativeG;
                    float f = tentativeG + Vector3.Distance(neighborNode.Position, goal.Position);
                    fScore[neighborId] = f;

                    if (!inOpenSet.Contains(neighborId))
                    {
                        openSet.Enqueue(neighborId, f);
                        inOpenSet.Add(neighborId);
                    }
                }
            }
        }

        return null;
    }

    private List<NavNode> ReconstructPath(ConcurrentDictionary<uint, NavNode> zoneNodes, Dictionary<uint, uint> cameFrom, uint currentId)
    {
        var totalPath = new List<NavNode>();
        if (zoneNodes.TryGetValue(currentId, out var node))
        {
            totalPath.Add(node);
        }

        while (cameFrom.TryGetValue(currentId, out uint prevId))
        {
            currentId = prevId;
            if (zoneNodes.TryGetValue(currentId, out var prevNode))
            {
                totalPath.Add(prevNode);
            }
        }

        totalPath.Reverse();
        return totalPath;
    }

    private void SeedDefaultWaypoints()
    {
        // Zone 448 (New Eden / Copacabana)
        var n1 = new NavNode(1, new Vector3(176.65f, 250.13f, 491.94f), "Copa Central");
        var n2 = new NavNode(2, new Vector3(200.0f, 180.0f, 485.0f), "Copa South Gate");
        var n3 = new NavNode(3, new Vector3(150.0f, 320.0f, 500.0f), "Copa North Gate");
        var n4 = new NavNode(4, new Vector3(300.0f, 450.0f, 420.0f), "Trans-Hub Road Junction");
        var n5 = new NavNode(5, new Vector3(500.0f, 1500.0f, 200.0f), "Sertao Border Outpost");

        AddNode(448, n1);
        AddNode(448, n2);
        AddNode(448, n3);
        AddNode(448, n4);
        AddNode(448, n5);

        ConnectNodes(448, 1, 2);
        ConnectNodes(448, 1, 3);
        ConnectNodes(448, 3, 4);
        ConnectNodes(448, 4, 5);

        // Copacabana POIs and Walkways
        AddNode(448, new NavNode(101, new Vector3(-312.55f, -416.05f, 417.76f), "Copacabana SIN Tower"));
        AddNode(448, new NavNode(102, new Vector3(-304.80f, -416.40f, 417.20f), "Copacabana Lower Plaza East"));
        AddNode(448, new NavNode(103, new Vector3(-340.00f, -445.80f, 417.80f), "Copacabana Lower Plaza South"));
        AddNode(448, new NavNode(104, new Vector3(-350.00f, -415.00f, 418.00f), "Copacabana Lower Plaza West"));
        AddNode(448, new NavNode(105, new Vector3(-386.40f, -430.00f, 428.40f), "Copacabana Mid-Ramp Lower"));
        AddNode(448, new NavNode(106, new Vector3(-405.90f, -416.40f, 433.60f), "Copacabana Mid-Ramp Upper"));
        AddNode(448, new NavNode(107, new Vector3(-421.70f, -395.30f, 449.40f), "Copacabana Battleframe Garage Terrace"));
        AddNode(448, new NavNode(108, new Vector3(-432.20f, -389.60f, 449.40f), "Copacabana Battleframe Garage Interior"));
        AddNode(448, new NavNode(109, new Vector3(-415.80f, -462.00f, 450.10f), "Copacabana South Upper Terrace"));
        AddNode(448, new NavNode(110, new Vector3(-458.10f, -419.90f, 459.20f), "Copacabana West Upper Overlook"));
        AddNode(448, new NavNode(111, new Vector3(-414.30f, -350.90f, 444.80f), "Copacabana North Pathway"));
        AddNode(448, new NavNode(112, new Vector3(-457.90f, -329.70f, 463.00f), "Copacabana Medical Clinic"));
        AddNode(448, new NavNode(113, new Vector3(-388.40f, -362.40f, 439.30f), "Copacabana North Slope to Plaza"));
        AddNode(448, new NavNode(114, new Vector3(-280.00f, -370.00f, 445.00f), "Copacabana East Road to Landing Pad"));
        AddNode(448, new NavNode(115, new Vector3(-240.70f, -322.70f, 471.80f), "Copacabana Drop Pod Landing Pad"));
        AddNode(448, new NavNode(116, new Vector3(-200.00f, -298.10f, 462.20f), "Copacabana East Gate"));
        AddNode(448, new NavNode(117, new Vector3(-60.00f, -100.00f, 470.00f), "Copacabana Outskirts East"));
        AddNode(448, new NavNode(118, new Vector3(60.00f, 80.00f, 480.00f), "Copacabana Plains Road"));

        ConnectNodes(448, 101, 102);
        ConnectNodes(448, 101, 103);
        ConnectNodes(448, 101, 104);
        ConnectNodes(448, 103, 104);
        ConnectNodes(448, 104, 105);
        ConnectNodes(448, 105, 106);
        ConnectNodes(448, 106, 107);
        ConnectNodes(448, 107, 108);
        ConnectNodes(448, 106, 109);
        ConnectNodes(448, 107, 110);
        ConnectNodes(448, 107, 111);
        ConnectNodes(448, 111, 112);
        ConnectNodes(448, 111, 113);
        ConnectNodes(448, 113, 104);
        ConnectNodes(448, 102, 114);
        ConnectNodes(448, 114, 115);
        ConnectNodes(448, 115, 116);
        ConnectNodes(448, 116, 117);
        ConnectNodes(448, 117, 118);
        ConnectNodes(448, 118, 1);
    }
}
