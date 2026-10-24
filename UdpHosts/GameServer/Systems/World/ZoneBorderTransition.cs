using System.Numerics;

namespace GameServer.Systems.World;

public record ZoneBorderTransition(
    uint Id,
    string Name,
    uint SourceZoneId,
    uint TargetZoneId,
    Vector3 TriggerCenter,
    float TriggerRadius,
    uint TargetOutpostId = 0,
    Vector3? TargetSpawnPosition = null,
    uint RequiredLevel = 0);
