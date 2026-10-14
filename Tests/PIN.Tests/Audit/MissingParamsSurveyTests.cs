using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.Systems.Aptitude;
using Xunit;
using CommandType = GameServer.Systems.Aptitude.CommandType;

#nullable enable

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: which in-scope abilities reach a command that is implemented but has no server parameters in this build
/// (it then does nothing). Output: research/audit/MISSING_PARAMS.md.
/// </summary>
[Collection("StaticDB")]
public class MissingParamsSurveyTests
{
    private static bool Missing(CommandType t, object? def)
    {
        if (def == null)
        {
            return false;
        }

        uint? U(string p) => def.GetType().GetProperty(p)?.GetValue(def) is { } v ? Convert.ToUInt32(v) : null;
        return t switch
        {
            CommandType.ImpactRemoveEffect => U("EffectId") is null or 0,
            CommandType.DeployableSpawn => U("DeployableTypeId") is null or 0 && GameServer.StaticDB.DeployableSpawnParams.TypeFor(U("Id") ?? 0) == 0,
            CommandType.NPCSpawn => U("MonsterId") is null or 0 && GameServer.StaticDB.NpcSpawnParams.MonsterFor(U("Id") ?? 0) == 0,
            CommandType.TinyObjectCreate => U("Type") is null or 0 && GameServer.StaticDB.TinyObjectCreateParams.TypeFor(U("Id") ?? 0) == 0,
            CommandType.TemporaryEquipment => GameServer.StaticDB.TemporaryEquipmentParams.Get(U("Id") ?? 0) == null,
            CommandType.ModifyPermission => def.GetType().GetProperties().Where(p => p.Name is not "Id").All(p => p.GetValue(def) == null),
            _ => false,
        };
    }

    [Fact]
    public void Survey_Missing_Params()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var scope = StaticAbilityAuditTests.CollectScope();
        var walker = new AptitudeGraphWalker();
        var hits = new Dictionary<CommandType, List<string>>();
        foreach (var e in scope.Values.Where(e => e.Category.StartsWith("frame:")).OrderBy(e => e.Category).ThenBy(e => e.AbilityId))
        {
            var r = walker.WalkAbility(e.AbilityId);
            var types = new HashSet<CommandType>();
            foreach (var ch in r.Chains)
            {
                foreach (var c in walker.LoadChainCommands(ch))
                {
                    var t = (CommandType)c.Subtype;
                    if (c.Cmd != null && Missing(t, AptitudeGraphWalker.GetDef(c.Cmd)))
                    {
                        types.Add(t);
                    }
                }
            }

            // other deployable/NPC spawns of the same ability that do carry their id (the missing one may be a secondary)
            var withIds = r.Chains.SelectMany(ch => walker.LoadChainCommands(ch))
                .Where(c => c.Cmd != null && (CommandType)c.Subtype is CommandType.DeployableSpawn or CommandType.DeployableCalldown or CommandType.NPCSpawn && !Missing((CommandType)c.Subtype, AptitudeGraphWalker.GetDef(c.Cmd)))
                .Select(c => ChainContextDumpTests.Describe(c.Cmd, c.Subtype)).Distinct().Take(4).ToList();
            var missingCmds = r.Chains.SelectMany(ch => walker.LoadChainCommands(ch))
                .Where(c => c.Cmd != null && Missing((CommandType)c.Subtype, AptitudeGraphWalker.GetDef(c.Cmd)))
                .GroupBy(c => (CommandType)c.Subtype).ToDictionary(g => g.Key, g => string.Join(",", g.Select(c => c.CmdId).Distinct().Take(6)));
            foreach (var t in types)
            {
                if (!hits.TryGetValue(t, out var l))
                {
                    hits[t] = l = [];
                }

                l.Add($"{e.Category} {e.AbilityId} '{AuditSdb.AbilityName(e.AbilityId)}' — cmds {missingCmds.GetValueOrDefault(t)}" + (t is CommandType.DeployableSpawn or CommandType.NPCSpawn && withIds.Count > 0 ? $" — has with id: {string.Join(" ", withIds)}" : string.Empty));
            }
        }

        var sb = new StringBuilder("# Frame skills reaching implemented commands without server parameters (generated)\n\n");
        foreach (var (t, l) in hits.OrderByDescending(h => h.Value.Count))
        {
            sb.Append($"## {t}: {l.Count} frame abilities\n\n");
            foreach (var x in l)
            {
                sb.Append($"- {x}\n");
            }

            sb.Append('\n');
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "MISSING_PARAMS.md"), sb.ToString());
    }
}
