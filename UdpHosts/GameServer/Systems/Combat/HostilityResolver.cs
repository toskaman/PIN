using AeroMessages.GSS;
using GameServer.Entities;
using GameServer.Systems.Aptitude;
using Serilog;

namespace GameServer.Systems.Combat;

public class HostilityResolver
{
    private static readonly FactionHostility _staticFactionHostility = new();
    private readonly ILogger _logger;
    private readonly FactionHostility _factionHostility;

    public HostilityResolver()
    {
        _logger = Log.ForContext<HostilityResolver>();
        _factionHostility = _staticFactionHostility;
    }

    public static HostilityStance GetStance(IAptitudeTarget source, IAptitudeTarget target)
    {
        if (source == null || target == null)
        {
            return HostilityStance.Neutral;
        }

        if (source.EntityId == target.EntityId)
        {
            return HostilityStance.Self;
        }

        return _staticFactionHostility.GetFactionStance(source.HostilityInfo.FactionId, target.HostilityInfo.FactionId);
    }

    public static bool IsHostile(IAptitudeTarget source, IAptitudeTarget target)
    {
        if (source == null || target == null || source.EntityId == target.EntityId)
        {
            return false;
        }

        uint sourceFaction = source.HostilityInfo.FactionId;
        uint targetFaction = target.HostilityInfo.FactionId;

        if (sourceFaction != 0 && sourceFaction == targetFaction)
        {
            return false;
        }

        if (sourceFaction != 0 && targetFaction != 0)
        {
            return _staticFactionHostility.IsHostileFaction(sourceFaction, targetFaction);
        }

        return true;
    }

    public static bool IsFriendly(IAptitudeTarget source, IAptitudeTarget target)
    {
        if (source == null || target == null)
        {
            return false;
        }

        if (source.EntityId == target.EntityId)
        {
            return true;
        }

        uint sourceFaction = source.HostilityInfo.FactionId;
        uint targetFaction = target.HostilityInfo.FactionId;

        if (sourceFaction != 0 && sourceFaction == targetFaction)
        {
            return true;
        }

        if (sourceFaction != 0 && targetFaction != 0)
        {
            return _staticFactionHostility.IsFriendlyFaction(sourceFaction, targetFaction);
        }

        return false;
    }

    public bool CanDamage(IEntity attacker, IEntity target)
    {
        return GetStance(attacker.HostilityInfo, target.HostilityInfo) == HostilityStance.Hostile;
    }

    public HostilityStance GetStance(HostilityInfoData aInfo, HostilityInfoData bInfo)
    {
        // Duel overrides
        if (IsDueling(aInfo, bInfo))
        {
            return HostilityStance.Hostile;
        }

        // Default faction relationship
        return _factionHostility.GetFactionStance(aInfo.FactionId, bInfo.FactionId);
    }

    public bool IsDueling(HostilityInfoData a, HostilityInfoData b)
    {
        return false;
    }
}