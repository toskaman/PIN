using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: reconstructs the server-only parameter of NPCEquipMonster (which dbcharacter::Monster the entity turns into).
/// Evidence: the polymorph consumables ("Polymorph: Crab Norris, Developer", "Activate - Polymorph - Pantheon Event
/// Boss") apply a status effect whose APPLY chain runs NPCEquipMonster and whose REMOVE chain runs NPCEquipMonster
/// alone (turn back). The monster is the one named like the ability / activating item. Anything else stays unresolved.
/// Output: UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/npc_equip_monster.json and
/// research/audit/NPC_EQUIP_MONSTER.md.
/// </summary>
public class NpcEquipMonsterReconstructionTests
{
    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint MonsterId { get; set; }
        public bool Revert { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    public sealed class LoadoutEntry
    {
        public uint Id { get; set; }
        public uint ChassisId { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    private static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", string.Empty);

    private static IEnumerable<string> Cores(string name)
    {
        var n = name.Trim();
        yield return n;
        n = Regex.Replace(n, @"^Activate\s*-\s*", string.Empty, RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"^Polymorph\s*[:\-]\s*", string.Empty, RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @",\s*Developer$", string.Empty, RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\s*\[\d+\s*min\]$", string.Empty, RegexOptions.IgnoreCase);
        yield return n.Trim();
    }

    [Fact]
    public void Reconstruct_NpcEquipMonster()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var abilities = AuditSdb.SdbDict<GameServer.StaticDB.Records.apt.AbilityData>("_abilityData");
        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var modules = AuditSdb.SdbDict<AbilityModule>("_abilityModule");
        var itemNamesByAbility = modules.Values
            .Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id))
            .GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => AuditSdb.Text(roots[m.Id].NameId).Trim()).Where(n => n.Length > 0).Distinct().ToList());

        var monsters = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.Monster>("dbcharacter::Monster")
            .Select(m => (m.Id, Name: AuditSdb.Text(m.LocalizedNameId).Trim()))
            .Where(m => m.Name.Length > 0)
            .ToList();
        var byNorm = monsters.GroupBy(m => Norm(m.Name)).ToDictionary(g => g.Key, g => g.Select(m => m.Id).Distinct().ToList());

        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_monsters.tsv"), AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.Monster>("dbcharacter::Monster").OrderBy(m => m.Id)
            .Select(m => $"{m.Id}\t{AuditSdb.Text(m.LocalizedNameId).Trim()}\tchassis={m.ChassisId}\tcharinfo={m.CharinfoId}\tw1={m.Weapon1Id}\tw2={m.Weapon2Id}\tfaction={m.FactionId}"));

        var chassisByNorm = roots.Values.Where(r => r.Type == 2)
            .Select(r => (r.SdbId, Name: AuditSdb.Text(r.NameId).Trim()))
            .Where(r => r.Name.Length > 0)
            .GroupBy(r => Norm(r.Name))
            .ToDictionary(g => g.Key, g => g.Select(r => r.SdbId).Distinct().ToList());
        var loadouts = new Dictionary<uint, LoadoutEntry>();
        var spawnSeen = new Dictionary<uint, string>();
        var loadoutSeen = new Dictionary<uint, string>();

        var result = new Dictionary<uint, Entry>();
        var seen = new Dictionary<uint, string>();

        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            string abilityName = AuditSdb.Text(ad.LocalizedNameId).Trim();
            var names = new List<string> { abilityName };
            names.AddRange(itemNamesByAbility.GetValueOrDefault(ad.Id) ?? []);
            names = names.Where(n => n.Length > 0).Distinct().ToList();
            string label = $"{ad.Id} '{abilityName}'" + (itemNamesByAbility.TryGetValue(ad.Id, out var inames) ? $" (items: {string.Join(" / ", inames.Take(3))})" : string.Empty);

            var report = walker.WalkAbility(ad.Id, followProjectiles: false, followDeployables: false);
            (uint Monster, string Matched)? target = null;
            (uint Chassis, string Matched)? chassis = null;
            foreach (var core in names.SelectMany(Cores).Distinct())
            {
                // retail made player variants of the polymorph monsters ("Player Chosen Fiend" 3251)
                if (target == null && ((byNorm.TryGetValue(Norm("Player " + core), out var ids) && ids.Count >= 1) || (byNorm.TryGetValue(Norm(core), out ids) && ids.Count >= 1)))
                {
                    target = (ids.Min(), core);
                }

                if (chassis == null && chassisByNorm.TryGetValue(Norm("Polymorph: " + core + " Battleframe"), out var cids) && cids.Count == 1)
                {
                    chassis = (cids[0], core);
                }
            }

            if (ad.Chain != 0)
            {
                CollectEquipLoadout(ad.Chain, $"ability {label}: root chain");
            }

            foreach (var effectId in report.Effects)
            {
                var ed0 = GameServer.StaticDB.SDBInterface.GetStatusEffectData(effectId);
                if (ed0 != null && ed0.ApplyChain != 0)
                {
                    CollectEquipLoadout(ed0.ApplyChain, $"ability {label}: APPLY chain of effect {effectId}");
                }
            }

            void CollectEquipLoadout(uint chainId, string where)
            {
                foreach (var (cmdId, subtype, _, _) in walker.LoadChainCommands(chainId))
                {
                    if ((CommandType)subtype != CommandType.EquipLoadout || loadouts.ContainsKey(cmdId))
                    {
                        continue;
                    }

                    loadoutSeen.TryAdd(cmdId, where);
                    if (chassis != null)
                    {
                        loadouts[cmdId] = new LoadoutEntry { Id = cmdId, ChassisId = chassis.Value.Chassis, Rule = "name", Evidence = $"{where} ↔ chassis item {chassis.Value.Chassis} 'Polymorph: {chassis.Value.Matched} Battleframe'" };
                    }
                }
            }

            // effect APPLY / REMOVE chains
            foreach (var effectId in report.Effects)
            {
                var ed = GameServer.StaticDB.SDBInterface.GetStatusEffectData(effectId);
                if (ed == null)
                {
                    continue;
                }

                foreach (var (chain, isRemove) in new[] { (ed.ApplyChain, false), (ed.RemoveChain, true) })
                {
                    if (chain == 0)
                    {
                        continue;
                    }

                    foreach (var (cmdId, subtype, _, _) in walker.LoadChainCommands(chain))
                    {
                        if ((CommandType)subtype != CommandType.NPCEquipMonster || result.ContainsKey(cmdId))
                        {
                            continue;
                        }

                        seen.TryAdd(cmdId, $"ability {label}, effect {effectId} {(isRemove ? "REMOVE" : "APPLY")}");
                        bool applyAlsoEquips = ed.ApplyChain != 0 && walker.LoadChainCommands(ed.ApplyChain).Any(c => (CommandType)c.Subtype == CommandType.NPCEquipMonster);
                        if (isRemove && applyAlsoEquips)
                        {
                            // the effect's APPLY turns the entity into a monster, its REMOVE turns it back
                        }
                        else if (target == null || isRemove)
                        {
                            continue;
                        }

                        result[cmdId] = isRemove
                            ? new Entry { Id = cmdId, Revert = true, Rule = "remove-chain", Evidence = $"ability {label}: REMOVE chain of effect {effectId} (the polymorph ends)" }
                            : new Entry { Id = cmdId, MonsterId = target!.Value.Monster, Rule = "name", Evidence = $"ability {label}: APPLY chain of effect {effectId} ↔ monster {target.Value.Monster} named '{target.Value.Matched}'" };
                    }
                }
            }

            // spawn-table commands: evidence listing only (the tables themselves are server-only)
            foreach (var chainId in report.Chains)
            {
                foreach (var (cmdId, subtype, _, _) in walker.LoadChainCommands(chainId))
                {
                    var ct = (CommandType)subtype;
                    if (ct is CommandType.ActivateSpawnTable or CommandType.UpdateSpawnTable or CommandType.CreateSpawnPoint or CommandType.NPCDespawn)
                    {
                        spawnSeen.TryAdd(cmdId, $"{ct} — ability {label} — \"{AuditSdb.Text(ad.LocalizedDescriptionId).Trim().Replace("\n", " ")}\"");
                    }
                }
            }

            // ability root chain (no effect: permanent until another NPCEquipMonster)
            if (ad.Chain != 0)
            {
                foreach (var (cmdId, subtype, _, _) in walker.LoadChainCommands(ad.Chain))
                {
                    if ((CommandType)subtype != CommandType.NPCEquipMonster || result.ContainsKey(cmdId))
                    {
                        continue;
                    }

                    seen.TryAdd(cmdId, $"ability {label}, root chain");
                    if (target != null)
                    {
                        result[cmdId] = new Entry { Id = cmdId, MonsterId = target.Value.Monster, Rule = "name", Evidence = $"ability {label}: root chain ↔ monster {target.Value.Monster} named '{target.Value.Matched}'" };
                    }
                }
            }
        }

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        var jsonDir = Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed");
        Directory.CreateDirectory(jsonDir);
        File.WriteAllText(Path.Combine(jsonDir, "npc_equip_monster.json"), JsonSerializer.Serialize(result.Values.OrderBy(e => e.Id), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));

        File.WriteAllText(Path.Combine(jsonDir, "equip_loadout.json"), JsonSerializer.Serialize(loadouts.Values.OrderBy(e => e.Id), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));

        var sb = new StringBuilder("# NPCEquipMonster reconstruction (generated)\n\nGenerated by `NpcEquipMonsterReconstructionTests` from the retail client SDB. Output: `UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/npc_equip_monster.json`.\n\n");
        sb.Append($"Resolved {result.Count} of {seen.Count} NPCEquipMonster commands reachable from abilities.\n\n## Resolved\n\n");
        foreach (var e in result.Values.OrderBy(e => e.Id))
        {
            sb.Append($"- cmd {e.Id} → {(e.Revert ? "revert to own appearance" : $"monster {e.MonsterId}")} ({e.Rule}: {e.Evidence})\n");
        }

        sb.Append("\n## Unresolved (no evidence in the client data)\n\n");
        foreach (var (id, where) in seen.Where(s => !result.ContainsKey(s.Key)).OrderBy(s => s.Key))
        {
            sb.Append($"- cmd {id} — {where}\n");
        }

        sb.Append($"\n# EquipLoadout (polymorph battleframes)\n\nOutput: `equip_loadout.json`. Resolved {loadouts.Count} of {loadoutSeen.Count} EquipLoadout commands reachable from abilities.\n\n## Resolved\n\n");
        foreach (var e in loadouts.Values.OrderBy(e => e.Id))
        {
            sb.Append($"- cmd {e.Id} → chassis {e.ChassisId} ({e.Rule}: {e.Evidence})\n");
        }

        sb.Append("\n## Unresolved\n\n");
        foreach (var (id, where) in loadoutSeen.Where(s => !loadouts.ContainsKey(s.Key)).OrderBy(s => s.Key))
        {
            sb.Append($"- cmd {id} — {where}\n");
        }

        sb.Append("\n# Spawn-table commands (evidence listing, not reconstructed)\n\n");
        foreach (var (id, where) in spawnSeen.OrderBy(s => s.Key))
        {
            sb.Append($"- cmd {id} — {where}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "NPC_EQUIP_MONSTER.md"), sb.ToString());
        Assert.NotEmpty(seen);
    }
}
