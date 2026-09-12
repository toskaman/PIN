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

        // 1. Initialize default baseline hostility for every faction pair based on DefaultStance
        foreach (var primary in factionList)
        {
            foreach (var secondary in factionList)
            {
                var key = (primary.Id, secondary.Id);
                if (primary.Id == secondary.Id)
                {
                    _factionFriendlyDict[key] = true;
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
            Log.Debug(
                "FactionHostility {SourceFactionId} is {Status} Friendly with {TargetFactionId}",
                sourceFactionId,
                result ? string.Empty : "NOT",
                targetFactionId);
            return result;
        }

        Log.Debug(
            "IsFriendlyFaction Failed to get relation {SourceFactionId} - {TargetFactionId}",
            sourceFactionId,
            targetFactionId);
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
            Log.Debug(
                "FactionHostility {SourceFactionId} is {Status} Hostile with {TargetFactionId}",
                sourceFactionId,
                result ? string.Empty : "NOT",
                targetFactionId);
            return result;
        }

        Log.Debug(
            "IsHostileFaction Failed to get relation {SourceFactionId} - {TargetFactionId}, using default stances",
            sourceFactionId,
            targetFactionId);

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

        if (primaryFaction.Id == secondaryFaction.Id)
        {
            friendly = true;
            hostile = false;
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
        else if (primaryFaction.DefaultStance <= -1 || secondaryFaction.DefaultStance <= -1)
        {
            friendly = false;
            hostile = true;
        }
        else if (primaryFaction.DefaultStance >= 1 && secondaryFaction.DefaultStance >= 1)
        {
            friendly = true;
            hostile = false;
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