using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
#nullable enable
using GameServer.Systems.Aptitude;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: evidence for the server-only TinyObjectCreate.Type (575 commands, 1 with a type in the aptgss dump).
/// Output: research/audit/TINY_OBJECTS.md.
/// </summary>
[Collection("StaticDB")]
public class TinyObjectReconstructionTests
{
    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint Type { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    [Fact]
    public void Dump_TinyObject_Evidence()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var abilities = AuditSdb.SdbDict<GameServer.StaticDB.Records.apt.AbilityData>("_abilityData");
        var tiny = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.TinyObject>("dbcharacter::TinyObject");
        var sb = new StringBuilder("# TinyObject evidence (generated)\n\n## dbcharacter::TinyObject\n\n| Id | Size | Flags | SpawnPfx | Pfx | Posefile | SpawnStatusfx | HitStatusfx |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var t in tiny.OrderBy(t => t.Id))
        {
            sb.Append($"| {t.Id} | {t.Size} | {t.Flags} | {t.SpawnPfxId} | {t.PfxId} | {t.PosefileId} | {EffectLabel(t.SpawnStatusfxId)} | {EffectLabel(t.HitStatusfxId)} |\n");
        }

        // Each TinyObject type is driven by its spawn/hit status effect. The link creator ↔ type is the missing
        // server parameter; evidence = effects, abilities and item stats that both graphs reference (weighted by rarity).
        var modules = AuditSdb.SdbDict<GameServer.StaticDB.Records.dbitems.AbilityModule>("_abilityModule");
        var itemsByAbility = modules.Values.Where(m => m.AbilityChainId != 0).GroupBy(m => m.AbilityChainId).ToDictionary(g => g.Key, g => g.Select(m => m.Id).ToHashSet());
        // client-side ParticleEffectAsset commands: their asset id column is hashed in the SDB, so it is found by value
        // (the column whose values hit the TinyObject pfx ids the most), and the id column by the known command ids.
        var pfxOfCommand = new Dictionary<uint, uint>();
        {
            var tinyPfx = tiny.SelectMany(t => new[] { t.PfxId, t.SpawnPfxId }).Where(p => p != 0).ToHashSet();
            var rows = AuditSdb.Rows("apttf::tfParticleEffectAssetCommandDef");
            if (rows.Count > 0)
            {
                var cols = rows[0].Keys.ToList();
                string assetCol = cols.OrderByDescending(c => rows.Count(r => tinyPfx.Contains(AuditSdb.U(r, c)))).First();
                string idCol = cols.OrderByDescending(c => rows.Select(r => AuditSdb.U(r, c)).Distinct().Count()).First(c => c != assetCol);
                foreach (var r in rows)
                {
                    pfxOfCommand[AuditSdb.U(r, idCol)] = AuditSdb.U(r, assetCol);
                }

                sb.Append($"\nParticleEffectAsset columns: id={idCol}, asset={assetCol} ({rows.Count(r => tinyPfx.Contains(AuditSdb.U(r, assetCol)))} rows use a TinyObject pfx).\n");
            }
        }

        var typeKeys = new Dictionary<uint, HashSet<string>>();
        foreach (var t in tiny.Where(t => t.SpawnStatusfxId != 0 || t.HitStatusfxId != 0))
        {
            var keys = new HashSet<string>();
            foreach (var e in new[] { t.SpawnStatusfxId, t.HitStatusfxId }.Where(e => e != 0))
            {
                Collect(walker.WalkEffect(e), keys);
            }

            foreach (var p in new[] { t.PfxId, t.SpawnPfxId }.Where(p => p != 0))
            {
                keys.Add($"pfx:{p}");
            }

            typeKeys[t.Id] = keys;
        }

        // Types that share the same spawn/hit effects behave identically (they differ only in visuals), so the evidence
        // is scored per behaviour group; inside a group the type whose pfx the creator also plays wins, else the lowest id.
        var tinyById = tiny.ToDictionary(t => t.Id);
        var groupOf = typeKeys.Keys.ToDictionary(id => id, id => $"{tinyById[id].SpawnStatusfxId}/{tinyById[id].HitStatusfxId}");
        var groupKeys = typeKeys.GroupBy(kv => groupOf[kv.Key]).ToDictionary(g => g.Key, g => g.SelectMany(kv => kv.Value.Where(k => !k.StartsWith("pfx:"))).ToHashSet());
        foreach (var (id, keys) in typeKeys)
        {
            foreach (var k in keys.Where(k => k.StartsWith("pfx:")))
            {
                groupKeys[groupOf[id]].Add(k);
            }
        }

        var typeCmdIds = typeKeys.Keys.ToDictionary(id => id, id =>
        {
            var set = new HashSet<uint>();
            foreach (var e in new[] { tinyById[id].SpawnStatusfxId, tinyById[id].HitStatusfxId }.Where(e => e != 0))
            {
                var se = GameServer.StaticDB.SDBInterface.GetStatusEffectData(e);
                foreach (var ch in se == null ? [] : new[] { se.ApplyChain, se.DurationChain, se.UpdateChain, se.RemoveChain }.Where(c => c != 0))
                {
                    set.UnionWith(walker.LoadChainCommands(ch).Select(c => c.CmdId));
                }
            }

            return set;
        });

        var df = groupKeys.Values.SelectMany(k => k).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        var entries = new List<Entry>();
        int proxChecks = 0, proxDecided = 0, proxAgree = 0;
        var proxLog = new List<string>();
        var unresolved = new List<string>();

        sb.Append("\n## TinyObjectCreate commands by ability\n\n");
        var seen = new HashSet<uint>();
        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            var report = walker.WalkAbility(ad.Id, followProjectiles: true, followDeployables: false);
            HashSet<string>? creatorKeys = null;
            foreach (var chain in report.Chains)
            {
                var cmds = walker.LoadChainCommands(chain);
                for (int i = 0; i < cmds.Count; i++)
                {
                    if ((CommandType)cmds[i].Subtype != CommandType.TinyObjectCreate || !seen.Add(cmds[i].CmdId))
                    {
                        continue;
                    }

                    var around = string.Join(" ; ", cmds.Skip(Math.Max(0, i - 3)).Take(8).Select(c => (c.CmdId == cmds[i].CmdId ? ">>" : string.Empty) + ChainContextDumpTests.Describe(c.Cmd, c.Subtype)));
                    sb.Append($"- cmd {cmds[i].CmdId} — ability {ad.Id} '{AuditSdb.Text(ad.LocalizedNameId).Trim()}' chain {chain}: {around}\n");

                    if (creatorKeys == null)
                    {
                        creatorKeys = new HashSet<string>();
                        Collect(report, creatorKeys);
                        foreach (var item in itemsByAbility.GetValueOrDefault(ad.Id) ?? [])
                        {
                            foreach (var attr in GameServer.StaticDB.SDBInterface.GetItemAttributeRange(item)?.Keys ?? Enumerable.Empty<ushort>())
                            {
                                creatorKeys.Add($"stat:{attr}");
                            }
                        }
                    }

                    var scored = groupKeys
                        .Select(kv => (Type: PickType(kv.Key, creatorKeys), Shared: kv.Value.Intersect(creatorKeys).ToList()))
                        .Select(x => (x.Type, x.Shared, Score: x.Shared.Sum(k => 1.0 / df[k])))
                        .Where(x => x.Score > 0)
                        .OrderByDescending(x => x.Score)
                        .ToList();
                    string label = $"cmd {cmds[i].CmdId} (ability {ad.Id} '{AuditSdb.Text(ad.LocalizedNameId).Trim()}')";
                    uint cmdId = cmds[i].CmdId;
                    long Dist(uint type) => typeCmdIds[type].Where(x => x != cmdId).Select(x => Math.Abs((long)x - cmdId)).DefaultIfEmpty(long.MaxValue).Min();

                    // proximity-only candidate: the nearest type, if every type with another spawn effect is ≥3× farther
                    var byDist = typeKeys.Keys.OrderBy(Dist).ToList();
                    uint near = byDist[0];
                    uint nextOther = byDist.FirstOrDefault(t => tinyById[t].SpawnStatusfxId != tinyById[near].SpawnStatusfxId);
                    // Measured against the evidence-resolved commands, the nearest type has the same behaviour 4/4 times
                    // within 10 ids but only 7/19 within 50 (see "Id-proximity vs evidence"), so only ≤10 is accepted.
                    bool proxOnly = Dist(near) <= 10 && (nextOther == 0 || Dist(nextOther) > (3 * Dist(near)) + 20);

                    // Tie between equally supported candidates: the designers authored a TinyObjectCreate together with
                    // the tiny object's own effect chains, so their command ids are close (Pulsar 1587909 ↔ type 346
                    // chain 1587990; Afterburner 1619000 ↔ type 111 chain 1615364).
                    var top = scored.Where(x => scored.Count > 0 && x.Score >= scored[0].Score - 1e-9).OrderBy(x => Dist(x.Type)).ToList();
                    bool unique = scored.Count > 0 && scored[0].Score >= 1.0 && (scored.Count == 1 || scored[0].Score > scored[1].Score);
                    bool proximity = !unique && top.Count > 1 && scored[0].Score >= 0.5 && Dist(top[0].Type) < 20000 && Dist(top[0].Type) * 20 < Dist(top[1].Type);
                    if (unique)
                    {
                        proxChecks++;
                        proxLog.Add($"{cmdId}: nearest {near} d={Dist(near)} group-agrees={groupOf.GetValueOrDefault(near) == groupOf.GetValueOrDefault(scored[0].Type)} (evidence {scored[0].Type})");
                        if (proxOnly)
                        {
                            proxAgree += groupOf.GetValueOrDefault(near) == groupOf.GetValueOrDefault(scored[0].Type) ? 1 : 0;
                            proxDecided++;
                        }
                    }

                    // Tie where one candidate's behaviour is part of every other tied candidate (Poison Trail: type 73's
                    // spawn effect 347 applies type 8's spawn effect 298): the common behaviour is certain either way.
                    uint common = 0;
                    if (!unique && !proximity && top.Count > 1 && scored[0].Score >= 0.5)
                    {
                        common = top.Select(x => x.Type).FirstOrDefault(a => top.All(b => b.Type == a || typeKeys[b.Type].Contains($"effect:{tinyById[a].SpawnStatusfxId}")));
                    }

                    if (common != 0)
                    {
                        var best = top.First(x => x.Type == common);
                        entries.Add(new Entry
                        {
                            Id = cmdId,
                            Type = common,
                            Rule = "shared-graph+common-behaviour",
                            Evidence = $"{label} ↔ TinyObject {common}: shares {string.Join(", ", best.Shared.OrderByDescending(k => 1.0 / df[k]).Take(4))} (score {best.Score:0.##}); the tied types {string.Join(",", top.Where(x => x.Type != common).Select(x => x.Type))} all apply its spawn effect {tinyById[common].SpawnStatusfxId}",
                        });
                    }
                    else if (!unique && !proximity && proxOnly)
                    {
                        entries.Add(new Entry
                        {
                            Id = cmdId,
                            Type = PickType(groupOf[near], creatorKeys),
                            Rule = "id-proximity",
                            Evidence = $"{label} ↔ TinyObject {PickType(groupOf[near], creatorKeys)} (behaviour of {near}): its effect chains were authored next to this command (id distance {Dist(near)}; nearest other behaviour {(nextOther == 0 ? "none" : $"{nextOther} at {Dist(nextOther)}")})",
                        });
                    }
                    else if (unique || proximity)
                    {
                        var best = unique ? scored[0] : top[0];
                        entries.Add(new Entry
                        {
                            Id = cmdId,
                            Type = best.Type,
                            Rule = unique ? "shared-graph" : "shared-graph+id-proximity",
                            Evidence = $"{label} ↔ TinyObject {best.Type}: shares {string.Join(", ", best.Shared.OrderByDescending(k => 1.0 / df[k]).Take(4))} (score {best.Score:0.##}" + (proximity ? $", tied with {top[1].Type} {top[1].Score:0.##}" : scored.Count > 1 ? $", next {scored[1].Type} {scored[1].Score:0.##}" : string.Empty) + (proximity ? $"; tie broken by command-id distance {Dist(top[0].Type)} vs {Dist(top[1].Type)}" : string.Empty) + ")",
                        });
                    }
                    else
                    {
                        unresolved.Add(label + (scored.Count > 0 ? $" — best {scored[0].Type} {scored[0].Score:0.##}" + (scored.Count > 1 ? $", next {scored[1].Type} {scored[1].Score:0.##}" : string.Empty) : " — no shared evidence"));
                    }
                }
            }
        }

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        File.WriteAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "tiny_object_create.json"),
            System.Text.Json.JsonSerializer.Serialize(entries.OrderBy(e => e.Id), new System.Text.Json.JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower }));
        sb.Insert(0, $"Id-proximity check against the evidence-resolved commands: decided {proxDecided} of {proxChecks}, same behaviour {proxAgree}/{proxDecided}.\n\n");
        sb.Insert(0, $"Resolved {entries.Count} of {seen.Count} TinyObjectCreate commands (by rule: {string.Join(", ", entries.GroupBy(e => e.Rule).Select(g => $"{g.Key} {g.Count()}"))});  (known retail pair: cmd 1090883 → type 64: {(entries.FirstOrDefault(e => e.Id == 1090883)?.Type.ToString() ?? "unresolved")}).\n\n");
        sb.Append("\n## Resolved\n\n");
        foreach (var e in entries.OrderBy(e => e.Id))
        {
            sb.Append($"- {e.Evidence}\n");
        }

        sb.Append("\n## Id-proximity vs evidence\n\n");
        foreach (var p in proxLog)
        {
            sb.Append($"- {p}\n");
        }

        sb.Append("\n## Unresolved\n\n");
        foreach (var u in unresolved)
        {
            sb.Append($"- {u}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "TINY_OBJECTS.md"), sb.ToString());

        uint PickType(string group, HashSet<string> creator)
        {
            var members = groupOf.Where(g => g.Value == group).Select(g => g.Key).OrderBy(id => id).ToList();
            // pfx played by the creator first; then, for types with a hit effect, one that has a hitbox (posefile) so
            // it can be hit at all (Fuel Cloud: 454 has one, 395 does not); then the lowest id.
            var ordered = members
                .OrderBy(id => typeKeys[id].Any(k => k.StartsWith("pfx:") && creator.Contains(k)) ? 0 : 1)
                .ThenBy(id => tinyById[id].HitStatusfxId != 0 && tinyById[id].PosefileId == 0 ? 1 : 0)
                .ThenBy(id => id);
            return ordered.First();
        }

        void Collect(AptitudeGraphWalker.Report r, HashSet<string> keys)
        {
            foreach (var e in r.Effects)
            {
                keys.Add($"effect:{e}");
            }

            foreach (var a in r.Abilities)
            {
                keys.Add($"ability:{a}");
            }

            foreach (var ch in r.Chains)
            {
                foreach (var c in walker.LoadChainCommands(ch))
                {
                    if (c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is GameServer.StaticDB.Records.apt.LoadRegisterFromItemStatCommandDef st && st.Stat != 0)
                    {
                        keys.Add($"stat:{st.Stat}");
                    }

                    if ((CommandType)c.Subtype == CommandType.ParticleEffectAsset && pfxOfCommand.TryGetValue(c.CmdId, out var pfx) && pfx != 0)
                    {
                        keys.Add($"pfx:{pfx}");
                    }
                }
            }
        }

        string EffectLabel(uint id)
        {
            if (id == 0)
            {
                return "0";
            }

            var se = GameServer.StaticDB.SDBInterface.GetStatusEffectData(id);
            if (se == null)
            {
                return $"{id} (missing)";
            }

            var cmds = new List<string>();
            foreach (var ch in new[] { se.ApplyChain, se.DurationChain, se.UpdateChain, se.RemoveChain }.Where(c => c != 0))
            {
                cmds.AddRange(walker.LoadChainCommands(ch).Take(6).Select(c => ChainContextDumpTests.Describe(c.Cmd, c.Subtype)));
            }

            return $"{id} '{AuditSdb.Text(se.NameId).Trim()}' [{string.Join(" ; ", cmds.Take(8))}]".Replace("|", "/");
        }
    }
}
