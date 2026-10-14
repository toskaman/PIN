using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Custom;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// Evidence dump used to infer semantics of parameterless server commands: for every placeholder command type
/// reachable from in-scope content, show sample chains (with neighbour command params) and neighbour statistics.
/// Output: research/audit/context/&lt;CommandType&gt;.txt
/// </summary>
[Collection("StaticDB")]
public class ChainContextDumpTests
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = false };

    public static string Describe(ICommand? cmd, uint subtype)
    {
        var name = ((CommandType)subtype).ToString();
        if (cmd == null)
        {
            return $"{name}(LOAD-ERROR)";
        }

        if (cmd is CustomPlaceholderCommand)
        {
            return $"**{name}**#{cmd.Id}";
        }

        if (cmd is CustomNOOPCommand)
        {
            return $"~{name}#{cmd.Id}";
        }

        var def = AptitudeGraphWalker.GetDef(cmd);
        string p = string.Empty;
        if (def != null)
        {
            try
            {
                var d = JsonSerializer.SerializeToElement(def, def.GetType(), Json);
                p = string.Join(",", d.EnumerateObject().Where(o => o.Name != "Id" && o.Value.ToString() is not ("0" or "" or "0.0")).Select(o => $"{o.Name}={o.Value}"));
            }
            catch
            {
                p = "?";
            }
        }

        return $"{name}#{cmd.Id}({p})";
    }

    [Fact]
    public void Dump_Placeholder_Contexts()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var scope = StaticAbilityAuditTests.CollectScope();
        var walker = new AptitudeGraphWalker();
        var dir = Path.Combine(AuditSdb.OutDir, "context");
        Directory.CreateDirectory(dir);

        // chainId -> owning ability (first seen), for labeling
        var chainOwner = new Dictionary<uint, (uint Ability, string Cat)>();
        foreach (var e in scope.Values.OrderBy(e => e.Category.StartsWith("frame") ? 0 : 1))
        {
            var r = walker.WalkAbility(e.AbilityId);
            foreach (var c in r.Chains)
            {
                chainOwner.TryAdd(c, (e.AbilityId, e.Category));
            }
        }

        var role = new Dictionary<uint, string>();
        foreach (var se in AuditSdb.SdbDict<GameServer.StaticDB.Records.apt.StatusEffectData>("_statusEffectData").Values)
        {
            var nm = AuditSdb.Text(se.NameId);
            if (se.ApplyChain != 0) role.TryAdd(se.ApplyChain, $"effect {se.Id} '{nm}' APPLY");
            if (se.DurationChain != 0) role.TryAdd(se.DurationChain, $"effect {se.Id} '{nm}' DURATION(freq {se.UpdateFrequency})");
            if (se.UpdateChain != 0) role.TryAdd(se.UpdateChain, $"effect {se.Id} '{nm}' UPDATE(freq {se.UpdateFrequency})");
            if (se.RemoveChain != 0) role.TryAdd(se.RemoveChain, $"effect {se.Id} '{nm}' REMOVE");
        }

        foreach (var ad in AuditSdb.SdbDict<GameServer.StaticDB.Records.apt.AbilityData>("_abilityData").Values)
        {
            if (ad.Chain != 0) role.TryAdd(ad.Chain, $"ability {ad.Id} '{AuditSdb.Text(ad.LocalizedNameId)}' ROOT");
        }

        var byType = new Dictionary<string, List<(uint Chain, int Index)>>();
        foreach (var chain in chainOwner.Keys)
        {
            var cmds = walker.LoadChainCommands(chain);
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].Cmd is CustomPlaceholderCommand || (cmds[i].Cmd is { } c && c.GetType().Name is "PassiveInitiationCommand" or "ReviveCommand" or "UpdateWaitCommand" or "UpdateYieldCommand" or "RequireJumpedCommand" or "TurretControlCommand"))
                {
                    var n = ((CommandType)cmds[i].Subtype).ToString();
                    if (!byType.TryGetValue(n, out var l))
                    {
                        byType[n] = l = new();
                    }

                    l.Add((chain, i));
                }
            }
        }

        foreach (var (type, occ) in byType)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# {type}: {occ.Count} occurrences in {occ.Select(o => o.Chain).Distinct().Count()} chains");
            var prev = occ.Select(o => o.Index > 0 ? ((CommandType)walker.LoadChainCommands(o.Chain)[o.Index - 1].Subtype).ToString() : "<start>").GroupBy(x => x).OrderByDescending(g => g.Count()).Take(12);
            var next = occ.Select(o => o.Index + 1 < walker.LoadChainCommands(o.Chain).Count ? ((CommandType)walker.LoadChainCommands(o.Chain)[o.Index + 1].Subtype).ToString() : "<end>").GroupBy(x => x).OrderByDescending(g => g.Count()).Take(12);
            sb.AppendLine("prev: " + string.Join(", ", prev.Select(g => $"{g.Key}={g.Count()}")));
            sb.AppendLine("next: " + string.Join(", ", next.Select(g => $"{g.Key}={g.Count()}")));
            sb.AppendLine();
            foreach (var o in occ.OrderBy(o => chainOwner[o.Chain].Cat.StartsWith("frame") ? 0 : 1).Take(25))
            {
                var (ab, cat) = chainOwner[o.Chain];
                var data = SDBInterface.GetAbilityData(ab);
                sb.AppendLine($"## chain {o.Chain} [{role.GetValueOrDefault(o.Chain, "sub-chain")}] (from {cat} ability {ab} '{AuditSdb.AbilityName(ab)}': {AuditSdb.Text(data?.LocalizedDescriptionId ?? 0).Replace('\n', ' ')})");
                var cmds = walker.LoadChainCommands(o.Chain);
                for (int i = 0; i < cmds.Count; i++)
                {
                    sb.AppendLine($"  {(i == o.Index ? ">>" : "  ")} {Describe(cmds[i].Cmd, cmds[i].Subtype)}");
                }
            }

            File.WriteAllText(Path.Combine(dir, type + ".txt"), sb.ToString());
        }
    }
}
