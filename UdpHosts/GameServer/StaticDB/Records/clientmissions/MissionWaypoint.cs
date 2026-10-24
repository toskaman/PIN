using System.Collections.Generic;
using FauFau.Util.CommmonDataTypes;

namespace GameServer.StaticDB.Records.clientmissions;

public record class MissionWaypoint
{
    public Vector3 Location { get; set; }
    public uint ChunkId { get; set; }
    public uint LocalizedNameId { get; set; }
    public List<Vector2> AreaPolygon { get; set; }
    public uint MapMarkerType { get; set; }
    public uint Id { get; set; }
}