using System.Collections.Generic;
using System.Numerics;

namespace GameServer.Systems.World.Navigation;

public class NavNode
{
    public NavNode(uint id, Vector3 position, string name = "")
    {
        Id = id;
        Position = position;
        Name = name;
        NeighborIds = new List<uint>();
    }

    public uint Id { get; }
    public Vector3 Position { get; set; }
    public string Name { get; set; }
    public List<uint> NeighborIds { get; }
}
