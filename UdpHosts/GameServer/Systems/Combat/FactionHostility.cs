using System.Collections.Generic;
using System.Linq;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbcharacter;
using Serilog;

namespace GameServer.Systems.Combat;

public class FactionHostility
{
    private readonly Dictionary<(uint, uint), bool> _factionFriendlyDict;
    private readonly Dictionary<(uint, uint), bool> _factionHostileDict;
    private readonly ILogger _logger;
    private bool _isInitialized;

    public FactionHostility()
    {
        _logger = Log.ForContext<FactionHostility>();
        _factionFriendlyDict = [];
        _factionHostileDict = [];
        LoadFromSDB();
    }

    public FactionHostility(IEnumerable<Faction> factions, IEnumerable<FactionRelations> relations)
    {
        _logger = Log.ForContext<FactionHostility>();
        _factionFriendlyDict = [];
        _factionHostileDict = [];
        Initialize(factions, relations);
    }

    public void LoadFromSDB()
    {
        var factions = SDBInterface.GetFactions() ?? [];
        var relations = SDBInterface.GetFactionRelations() ?? [];
        Initialize(factions, relations);
    }

    public enum FactionGroup : byte
    {
        Unknown = 0,
        Accord = 1,       // Players (1), Citizen (3), Friendly (4), Corporations (10, 11, 12), Civilian (15)
        Chosen = 2,       // Chosen (2), Ophanim (47)
        Bandit = 3,       // Bandit (8), Tanken (17), Black Hills Bandits (22), Rebels (45), Reapers (46), Blackhats (48)
        Wildlife = 4,     // Monster (5), Melding Wildlife (6), Gaea Wildlife (7)
        Neutral = 5       // Neutral (9), Neutral Fauna (30)
    }

    public static FactionGroup GetFactionGroup(uint factionId)
    {
        return factionId switch
        {
            1 or 3 or 4 or 10 or 11 or 12 or 15 => FactionGroup.Accord,
            2 or 47 => FactionGroup.Chosen,
            8 or 17 or 19 or 22 or 45 or 46 or 48 => FactionGroup.Bandit,
            5 or 6 or 7 => FactionGroup.Wildlife,
            9 or 30 => FactionGroup.Neutral,
            _ => FactionGroup.Unknown
        };
    }

    public void Initialize(IEnumerable<Faction> factions, IEnumerable<FactionRelations> relations)
    {
        _factionFriendlyDict.Clear();
        _factionHostileDict.Clear();

        var factionList = factions?.ToList() ?? [];
        if (factionList.Count == 0)
        {
            return;
        }

        var factionsById = factionList.ToDictionary(f => f.Id);

        // 1. Initialize default baseline hostility for every faction pair based on FactionGroup and DefaultStance
        foreach (var primary in factionList)
        {
            var pGroup = GetFactionGroup(primary.Id);
            foreach (var secondary in factionList)
            {
                var sGroup = GetFactionGroup(secondary.Id);
                var key = (primary.Id, secondary.Id);
                if (primary.Id == secondary.Id)
                {
                    _factionFriendlyDict[key] = true;
                    _factionHostileDict[key] = false;
                }
                else if (pGroup != FactionGroup.Unknown && pGroup == sGroup)
                {
                    // Entities within the same group (e.g. Wildlife vs Wildlife, Bandit vs Bandit, Accord vs Accord) never infight
                    _factionFriendlyDict[key] = true;
                    _factionHostileDict[key] = false;
                }
                else if (pGroup == FactionGroup.Neutral || sGroup == FactionGroup.Neutral)
                {
                    // Ambient / neutral critters do not attack or draw aggression
                    _factionFriendlyDict[key] = false;
                    _factionHostileDict[key] = false;
                }
                else if ((pGroup == FactionGroup.Accord && (sGroup is FactionGroup.Chosen or FactionGroup.Bandit or FactionGroup.Wildlife)) ||
                         (sGroup == FactionGroup.Accord && (pGroup is FactionGroup.Chosen or FactionGroup.Bandit or FactionGroup.Wildlife)))
                {
                    // Canon enemies of Accord / Players
                    _factionFriendlyDict[key] = false;
                    _factionHostileDict[key] = true;
                }
                else if ((pGroup == FactionGroup.Chosen && sGroup == FactionGroup.Wildlife) ||
                         (sGroup == FactionGroup.Chosen && pGroup == FactionGroup.Wildlife))
                {
                    if (primary.Id == 6 || secondary.Id == 6)
                    {
                        // Canon SDB: Melded creatures (6) are allied with Chosen
                        _factionFriendlyDict[key] = true;
                        _factionHostileDict[key] = false;
                    }
                    else
                    {
                        // Canon SDB: Chosen exterminate native Earth wildlife (7)
                        _factionFriendlyDict[key] = false;
                        _factionHostileDict[key] = true;
                    }
                }
                else if (pGroup is FactionGroup.Wildlife or FactionGroup.Bandit &&
                         sGroup is FactionGroup.Wildlife or FactionGroup.Bandit)
                {
                    // Ambient coexistence between Wildlife and Bandits
                    _factionFriendlyDict[key] = false;
                    _factionHostileDict[key] = false;
                }
                else if (pGroup is FactionGroup.Bandit or FactionGroup.Chosen &&
                         sGroup is FactionGroup.Bandit or FactionGroup.Chosen)
                {
                    // Ambient coexistence between Bandits and Chosen
                    _factionFriendlyDict[key] = false;
                    _factionHostileDict[key] = false;
                }
                else if (primary.DefaultStance <= -1 || secondary.DefaultStance <= -1)
                {
                    _factionFriendlyDict[key] = false;
                    _factionHostileDict[key] = true;
                }
                else if (primary.DefaultStance >= 1 && secondary.DefaultStance >= 1)
                {
                    _factionFriendlyDict[key] = true;
                    _factionHostileDict[key] = false;
                }
                else
                {
                    _factionFriendlyDict[key] = false;
                    _factionHostileDict[key] = false;
                }
            }
        }

        // 2. Apply explicit relations from SDB.
        // Sort so that wildcard relations (0 or 1 specific ID) are evaluated first,
        // and specific pairs (FactionA != 0 and FactionB != 0) are evaluated last, overriding wildcards.
        var relationList = relations?.ToList() ?? [];
        var sortedRelations = relationList.OrderBy(r => (r.FactionA != 0 ? 1 : 0) + (r.FactionB != 0 ? 1 : 0));

        foreach (var relation in sortedRelations)
        {
            if (relation.FactionA == 0)
            {
                foreach (var primaryFaction in factionList)
                {
                    if (relation.FactionB == 0)
                    {
                        foreach (var secondaryFaction in factionList)
                        {
                            ProcessFactionRelation(primaryFaction, secondaryFaction, relation);
                        }
                    }
                    else if (factionsById.TryGetValue(relation.FactionB, out var secondaryFaction))
                    {
                        ProcessFactionRelation(primaryFaction, secondaryFaction, relation);
                    }
                }
            }
            else if (factionsById.TryGetValue(relation.FactionA, out var primaryFaction))
            {
                if (relation.FactionB == 0)
                {
                    foreach (var secondaryFaction in factionList)
                    {
                        ProcessFactionRelation(primaryFaction, secondaryFaction, relation);
                    }
                }
                else if (factionsById.TryGetValue(relation.FactionB, out var secondaryFaction))
                {
                    ProcessFactionRelation(primaryFaction, secondaryFaction, relation);
                }
            }
        }

        _isInitialized = true;
        Log.Debug(
            "FactionHostility initialized: {FriendlyCount} friendly, {HostileCount} hostile pairs",
            _factionFriendlyDict.Count(kvp => kvp.Value),
            _factionHostileDict.Count(kvp => kvp.Value));
    }

    public bool IsFriendlyFaction(uint sourceFactionId, uint targetFactionId)
    {
        if (sourceFactionId != 0 && sourceFactionId == targetFactionId)
        {
            return true;
        }

        EnsureLoaded();

        var key = (sourceFactionId, targetFactionId);
        if (_factionFriendlyDict.TryGetValue(key, out bool result))
        {
            return result;
        }

        var pGroup = GetFactionGroup(sourceFactionId);
        var sGroup = GetFactionGroup(targetFactionId);
        if (pGroup != FactionGroup.Unknown && pGroup == sGroup)
        {
            return true;
        }

        return false;
    }

    public bool IsHostileFaction(uint sourceFactionId, uint targetFactionId)
    {
        if (sourceFactionId != 0 && sourceFactionId == targetFactionId)
        {
            return false;
        }

        EnsureLoaded();

        var key = (sourceFactionId, targetFactionId);
        if (_factionHostileDict.TryGetValue(key, out bool result))
        {
            return result;
        }

        var pGroup = GetFactionGroup(sourceFactionId);
        var sGroup = GetFactionGroup(targetFactionId);

        if (pGroup != FactionGroup.Unknown && pGroup == sGroup)
        {
            return false;
        }

        if ((pGroup == FactionGroup.Chosen && sGroup == FactionGroup.Wildlife) ||
            (sGroup == FactionGroup.Chosen && pGroup == FactionGroup.Wildlife))
        {
            // Canon SDB: Melded creatures (6) are allied with Chosen (2); native wildlife (7) is attacked
            if (sourceFactionId == 6 || targetFactionId == 6)
            {
                return false;
            }

            return true;
        }

        if (pGroup is FactionGroup.Wildlife or FactionGroup.Bandit &&
            sGroup is FactionGroup.Wildlife or FactionGroup.Bandit)
        {
            return false;
        }

        if (pGroup is FactionGroup.Bandit or FactionGroup.Chosen &&
            sGroup is FactionGroup.Bandit or FactionGroup.Chosen)
        {
            return false;
        }

        if ((pGroup == FactionGroup.Accord && (sGroup is FactionGroup.Chosen or FactionGroup.Bandit or FactionGroup.Wildlife)) ||
            (sGroup == FactionGroup.Accord && (pGroup is FactionGroup.Chosen or FactionGroup.Bandit or FactionGroup.Wildlife)))
        {
            return true;
        }

        // Any non-Accord, non-Neutral entity interacting with Accord is hostile by default
        if ((sourceFactionId == 1 && sGroup != FactionGroup.Accord && sGroup != FactionGroup.Neutral) ||
            (targetFactionId == 1 && pGroup != FactionGroup.Accord && pGroup != FactionGroup.Neutral))
        {
            return true;
        }

        var srcFaction = SDBInterface.GetFaction(sourceFactionId);
        var tgtFaction = SDBInterface.GetFaction(targetFactionId);
        if ((srcFaction != null && srcFaction.DefaultStance <= -1) ||
            (tgtFaction != null && tgtFaction.DefaultStance <= -1))
        {
            return true;
        }

        return sourceFactionId != 0 && targetFactionId != 0 && sourceFactionId != targetFactionId;
    }

    public HostilityStance GetFactionStance(uint sourceFactionId, uint targetFactionId)
    {
        bool isFriendly = IsFriendlyFaction(sourceFactionId, targetFactionId);
        if (isFriendly)
        {
            return HostilityStance.Friendly;
        }

        bool isHostile = IsHostileFaction(sourceFactionId, targetFactionId);
        if (isHostile)
        {
            return HostilityStance.Hostile;
        }

        return HostilityStance.Neutral;
    }

    private void ProcessFactionRelation(Faction primaryFaction, Faction secondaryFaction, FactionRelations relation)
    {
        var key = (primaryFaction.Id, secondaryFaction.Id);
        bool friendly = false;
        bool hostile = false;

        var pGroup = GetFactionGroup(primaryFaction.Id);
        var sGroup = GetFactionGroup(secondaryFaction.Id);

        if (primaryFaction.Id == secondaryFaction.Id)
        {
            friendly = true;
            hostile = false;
        }
        else if (pGroup != FactionGroup.Unknown && pGroup == sGroup)
        {
            // Same faction group (e.g. Wildlife vs Wildlife, Bandit vs Bandit, Accord vs Accord Allies) never infight
            friendly = true;
            hostile = false;
        }
        else if (relation.FactionA == 0 || relation.FactionB == 0)
        {
            // WILDCARD relation (e.g. Accord 1 vs 0):
            // Wildcards must NEVER make canon enemies of Accord friendly
            if ((pGroup == FactionGroup.Accord && (sGroup is FactionGroup.Chosen or FactionGroup.Bandit or FactionGroup.Wildlife)) ||
                (sGroup == FactionGroup.Accord && (pGroup is FactionGroup.Chosen or FactionGroup.Bandit or FactionGroup.Wildlife)))
            {
                friendly = false;
                hostile = true;
            }
            else if (relation.HostilityStance >= 1)
            {
                friendly = true;
                hostile = false;
            }
            else if (relation.HostilityStance <= -1)
            {
                friendly = false;
                hostile = true;
            }
        }
        else if ((primaryFaction.Id == 19 && secondaryFaction.Id == 1) || (primaryFaction.Id == 1 && secondaryFaction.Id == 19))
        {
            // Specific historical SDB defect: SDB has (19, 1, Stance=1), but Hellhounds are hostile bandits to players
            friendly = false;
            hostile = true;
        }
        else
        {
            // SPECIFIC pair (relation.FactionA != 0 && relation.FactionB != 0):
            // SDB explicit pair takes precedence!
            if (relation.HostilityStance >= 1)
            {
                friendly = true;
                hostile = false;
            }
            else if (relation.HostilityStance <= -1)
            {
                friendly = false;
                hostile = true;
            }
            else
            {
                friendly = false;
                hostile = false;
            }
        }

        ProcessFactionRelationSet(key, friendly, hostile);

        if (relation.HostilityBidirectional != 0)
        {
            var bikey = (secondaryFaction.Id, primaryFaction.Id);
            ProcessFactionRelationSet(bikey, friendly, hostile);
        }
    }

    private void ProcessFactionRelationSet((uint, uint) key, bool friendly, bool hostile)
    {
        _factionFriendlyDict[key] = friendly;
        _factionHostileDict[key] = hostile;
    }

    private void EnsureLoaded()
    {
        if (!_isInitialized && _factionFriendlyDict.Count == 0 && _factionHostileDict.Count == 0)
        {
            LoadFromSDB();
        }
    }
}