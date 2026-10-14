using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using CommandType = GameServer.Systems.Aptitude.CommandType;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>AUDIT: evidence for RemoveEffectByTag - the tags of every status effect around each occurrence.</summary>
[Collection("StaticDB")]
public class EffectTagEvidenceTests
{
    [Fact]
    public void Dump_RemoveEffectByTag_Evidence()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var tagNames = AuditSdb.Load<StatusEffectTagTypes>("apt::StatusEffectTagTypes").ToDictionary(t => t.Id, t => t.UiKey?.Trim('\0'));
        var tagsOf = AuditSdb.Load<StatusEffectTags>("apt::StatusEffectTags").GroupBy(t => t.StatusfxId).ToDictionary(g => g.Key, g => g.Select(t => t.TagtypeId).ToList());
        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        var role = new Dictionary<uint, (uint Effect, string Kind)>();
        foreach (var se in effects.Values)
        {
            if (se.ApplyChain != 0) role.TryAdd(se.ApplyChain, (se.Id, "APPLY"));
            if (se.UpdateChain != 0) role.TryAdd(se.UpdateChain, (se.Id, "UPDATE"));
            if (se.DurationChain != 0) role.TryAdd(se.DurationChain, (se.Id, "DURATION"));
            if (se.RemoveChain != 0) role.TryAdd(se.RemoveChain, (se.Id, "REMOVE"));
        }

        string Tags(uint effect) => tagsOf.TryGetValue(effect, out var l) ? string.Join(",", l.Select(t => $"{t}:{tagNames.GetValueOrDefault(t)}")) : "-";

        var walker = new AptitudeGraphWalker();
        var abilities = AuditSdb.SdbDict<AbilityData>("_abilityData");
        var seen = new HashSet<uint>();
        var table = new List<object>();
        int exclusive = 0, own = 0, none = 0, checkedTag = 0;
        var sb = new StringBuilder("# RemoveEffectByTag evidence (generated)\n\n");
        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            foreach (var chain in walker.WalkAbility(ad.Id, false, false).Chains)
            {
                var cmds = walker.LoadChainCommands(chain);
                for (int i = 0; i < cmds.Count; i++)
                {
                    if ((CommandType)cmds[i].Subtype != CommandType.RemoveEffectByTag || !seen.Add(cmds[i].CmdId))
                    {
                        continue;
                    }

                    var r = role.GetValueOrDefault(chain);

                    // Reconstruction: (1) exclusive - the next ImpactApplyEffect of the chain is tagged: effects sharing its
                    // tags are removed before it is applied (melding chambers); (2) own - the chain belongs to a tagged
                    // effect: effects with that tag, including itself, are removed (one-shot listeners such as fireworks).
                    List<uint>? tags = null;
                    string rule = string.Empty;

                    // (0) checked - the chain itself tests/targets a tag right before (RequireHasEffectTag / TargetByEffectTag).
                    for (int j = i - 1; j >= 0 && tags == null; j--)
                    {
                        var d = cmds[j].Cmd != null ? AptitudeGraphWalker.GetDef(cmds[j].Cmd!) : null;
                        uint t = d switch
                        {
                            RequireHasEffectTagCommandDef rt when rt.Negate == 0 => rt.TagId,
                            TargetByEffectTagCommandDef tt => tt.TagId,
                            _ => 0,
                        };
                        if (t != 0)
                        {
                            tags = [t];
                            rule = $"checked: {(CommandType)cmds[j].Subtype} tag {t}";
                        }
                    }

                    for (int j = i + 1; j < cmds.Count && tags == null; j++)
                    {
                        if (cmds[j].Cmd != null && AptitudeGraphWalker.GetDef(cmds[j].Cmd!) is ImpactApplyEffectCommandDef next && tagsOf.TryGetValue(next.EffectId, out var nt))
                        {
                            tags = nt;
                            rule = $"exclusive: next ImpactApplyEffect {next.EffectId}";
                        }
                    }

                    if (tags == null && r.Effect != 0 && tagsOf.TryGetValue(r.Effect, out var ot))
                    {
                        tags = ot;
                        rule = $"own: chain of effect {r.Effect} ({r.Kind})";
                    }

                    if (tags != null)
                    {
                        table.Add(new { id = cmds[i].CmdId, tags, rule, ability = ad.Id });
                        if (rule.StartsWith("exclusive")) exclusive++; else if (rule.StartsWith("own")) own++; else checkedTag++;
                    }
                    else
                    {
                        none++;
                    }

                    sb.Append($"## cmd {cmds[i].CmdId} ability {ad.Id} '{AuditSdb.AbilityName(ad.Id)}' chain {chain}");
                    sb.Append(r.Effect != 0 ? $" [effect {r.Effect} {r.Kind} tags {Tags(r.Effect)}]\n" : "\n");
                    for (int j = 0; j < cmds.Count; j++)
                    {
                        var def = cmds[j].Cmd != null ? AptitudeGraphWalker.GetDef(cmds[j].Cmd!) : null;
                        uint eff = def switch
                        {
                            ImpactApplyEffectCommandDef a => a.EffectId,
                            RequireHasEffectCommandDef h => h.EffectId,
                            _ => 0,
                        };
                        sb.Append($"   {(j == i ? ">>" : "  ")} {ChainContextDumpTests.Describe(cmds[j].Cmd, cmds[j].Subtype)}{(eff != 0 ? $"  tags[{Tags(eff)}]" : string.Empty)}\n");
                    }
                }
            }
        }

        sb.Append("\n## Tag types\n\n");
        foreach (var (id, key) in tagNames.OrderBy(k => k.Key))
        {
            sb.Append($"- {id} {key} ({tagsOf.Count(kv => kv.Value.Contains(id))} effects)\n");
        }

        sb.Insert(0, $"Reconstructed: {checkedTag} checked-tag, {exclusive} exclusive, {own} own-tag, {none} without evidence (of {seen.Count})\n\n");
        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "REMOVE_EFFECT_BY_TAG_EVIDENCE.md"), sb.ToString());
        var repo = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        var dir = Path.Combine(repo, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "remove_effect_by_tag.json"), System.Text.Json.JsonSerializer.Serialize(table, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
