using AeroMessages.GSS;
using GameServer.Entities;
using GameServer.Entities.Character;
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

    private static bool CheckDuelHostility(IAptitudeTarget source, IAptitudeTarget target)
    {
        if (source is CharacterEntity a && target is CharacterEntity b)
        {
            if (a.CurrentDuelState == global::GameServer.Enums.DuelState.Dueling && b.CurrentDuelState == global::GameServer.Enums.DuelState.Dueling)
            {
                if (a.DuelOpponentId == b.EntityId && b.DuelOpponentId == a.EntityId)
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static HostilityStance GetStance(IAptitudeTarget source, IAptitudeTarget target)
    {
        if (source == null || target == null)
        {
            return HostilityStance.Neutral;
        }

        if (CheckDuelHostility(source, target))
        {
            return HostilityStance.Hostile;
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

        if (CheckDuelHostility(source, target))
        {
            return true;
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

        if (CheckDuelHostility(source, target))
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
        if (attacker is IAptitudeTarget a && target is IAptitudeTarget t)
        {
            return GetStance(a, t) == HostilityStance.Hostile;
        }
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