using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using Xunit;
using CommandType = GameServer.Systems.Aptitude.CommandType;

#nullable enable

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: reconstructs the server-only DeployableSpawn.DeployableTypeId (329 of 356 commands have none; the Engineer
/// Supply Station / Deployable Shield, Recon SIN Beacon / Decoy / Remote Explosive / Teleport Beacon, Biotech Healing
/// Generator... spawned nothing). Rules, measured against the 27 community-filled ids:
/// 1. name: the ability (or the item that activates it) is named like one dbcharacter::Deployable;
/// 2. shared graph: the creator's ability graph and the deployable's own abilities (spawn/constructed/powered/death/hit/
///    interact) reference the same effects, abilities or item stats, weighted by rarity.
/// Output: UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/deployable_spawn.json, research/audit/DEPLOYABLE_SPAWN.md.
/// </summary>
[Collection("StaticDB")]
public class DeployableSpawnReconstructionTests
{
    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint DeployableTypeId { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    private static string Norm(string s)
    {
        s = Regex.Replace(s.ToLowerInvariant(), @"^_?(pvp|npc)\s*-?\s*", string.Empty);
        return Regex.Replace(s, "[^a-z0-9]", string.Empty);
    }

    [Fact]
    public void Reconstruct_DeployableSpawn()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var abilities = AuditSdb.SdbDict<AbilityData>("_abilityData");
        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var modules = AuditSdb.SdbDict<AbilityModule>("_abilityModule");
        var deployables = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.Deployable>("dbcharacter::Deployable");
        var itemNamesByAbility = modules.Values.Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id)).GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => AuditSdb.Text(roots[m.Id].NameId).Trim()).Where(n => n.Length > 0).Distinct().ToList());
        var itemsByAbility = modules.Values.Where(m => m.AbilityChainId != 0).GroupBy(m => m.AbilityChainId).ToDictionary(g => g.Key, g => g.Select(m => m.Id).ToHashSet());

        var depName = deployables.ToDictionary(d => d.Id, d => AuditSdb.Text(d.LocalizedNameId).Trim());
        var byName = deployables.Where(d => depName[d.Id].Length > 0).GroupBy(d => Norm(depName[d.Id])).ToDictionary(g => g.Key, g => g.Select(d => d.Id).ToList());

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
                    if (c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is LoadRegisterFromItemStatCommandDef st && st.Stat != 0)
                    {
                        keys.Add($"stat:{st.Stat}");
                    }
                }
            }
        }

        var depKeys = new Dictionary<uint, HashSet<string>>();
        foreach (var d in deployables)
        {
            var keys = new HashSet<string>();
            foreach (var a in new[] { d.SpawnAbilityid, d.ConstructedAbilityid, d.PoweredOnAbility, d.PoweredOffAbility, d.DeathAbilityid, d.HitAbilityid, d.InteractCompletedAbilityid }.Where(a => a != 0))
            {
                Collect(walker.WalkAbility(a, false, false), keys);
            }

            if (keys.Count > 0)
            {
                depKeys[d.Id] = keys;
            }
        }

        // a deployable never spawns itself from its own ability (cmd 1101223 runs in deployable 3472's spawn ability and
        // shares its effects, which made it spawn 3472 recursively)
        var ownAbilities = deployables.ToDictionary(d => d.Id, d => new[] { d.SpawnAbilityid, d.ConstructedAbilityid, d.PoweredOnAbility, d.PoweredOffAbility, d.DeathAbilityid, d.HitAbilityid, d.InteractCompletedAbilityid }.Where(a => a != 0).ToHashSet());

        var df = depKeys.Values.SelectMany(k => k).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        var known = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "aptgss_agsDeployableSpawnCommandDef.json"))).RootElement
            .EnumerateArray().Where(e => e.TryGetProperty("deployable_type_id", out var v) && v.GetUInt32() != 0).ToDictionary(e => e.GetProperty("id").GetUInt32(), e => e.GetProperty("deployable_type_id").GetUInt32());

        // pass 8: elemental deployable families. dbitems::ItemAttributeTransfer lists the deployables that inherit each
        // "... Element Type" item stat (1793 Energy Shield → 3156 Energy / 3735 Thermal / 3736 Cryogenic / 3737 Chemical /
        // 3738 Melding Shield; 1814 Shielded Crater → 1330 / 3775–3778; 1807 Energy Walls → 940 / 3759–3762). The
        // spawning ability loads that stat and branches on it (RegisterComparison 0..4 or an unconditional default).
        string[] elementWords = ["Thermal", "Cryo", "Chemical", "Melding"];
        var elementStats = new HashSet<uint> { 1791, 1793, 1794, 1795, 1805, 1806, 1807, 1814 };
        var families = AuditSdb.Load<GameServer.StaticDB.Records.dbitems.ItemAttributeTransfer>("dbitems::ItemAttributeTransfer")
            .Where(x => elementStats.Contains(x.FromStat) && depName.ContainsKey(x.ObjectId))
            .GroupBy(x => x.FromStat).ToDictionary(g => g.Key, g => g.Select(x => x.ObjectId).Distinct().OrderBy(x => x).ToList());

        // pass 8: damage-type branches ("Gatling Alt Fire Deployed Forcefield Impact": RequireItemAttribute 1918 "I'm the
        // melding autocannon" / RequireDamageType Energy / Melding / Chemical / Thermal / Cryogenic → DeployableSpawn):
        // the deployables sharing one constructed ability form a family ("Micro Energy / Melding / Chemical / Thermal /
        // Cryo Shield" + "Melding Autocannon Crystal Shield", constructed 39443); each branch spawns the member named after
        // its damage type / attribute
        var damageTypeName = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.DamageType>("dbcharacter::DamageType").ToDictionary(d => (uint)d.Id, d => d.Name ?? string.Empty);
        var attributeName = AuditSdb.Load<AttributeDefinition>("dbitems::AttributeDefinition").ToDictionary(a => a.Id, a => a.Name ?? string.Empty);
        var constructedGroups = deployables.Where(d => d.ConstructedAbilityid != 0 && depName[d.Id].Length > 0).GroupBy(d => d.ConstructedAbilityid)
            .ToDictionary(g => g.Key, g => g.Select(d => d.Id).OrderBy(x => x).ToList());
        static string ElementWord(string damageType) => damageType.StartsWith("Cryo", StringComparison.OrdinalIgnoreCase) ? "Cryo" : damageType;

        var result = new Dictionary<uint, Entry>();
        var unresolved = new List<string>();
        var checks = new List<string>();
        var seen = new HashSet<uint>();
        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            var report = walker.WalkAbility(ad.Id, followProjectiles: true, followDeployables: false);
            HashSet<string>? creatorKeys = null;
            string abilityName = AuditSdb.Text(ad.LocalizedNameId).Trim();
            var names = new List<string> { abilityName };
            names.AddRange(itemNamesByAbility.GetValueOrDefault(ad.Id) ?? []);
            names = names.Where(n => n.Length > 0).Distinct().ToList();

            foreach (var ch in report.Chains)
            {
                foreach (var c in walker.LoadChainCommands(ch))
                {
                    if ((CommandType)c.Subtype != CommandType.DeployableSpawn || !seen.Add(c.CmdId))
                    {
                        continue;
                    }

                    string label = $"cmd {c.CmdId} (ability {ad.Id} '{abilityName}'" + (itemNamesByAbility.TryGetValue(ad.Id, out var inames) ? $", items: {string.Join(" / ", inames.Take(2))}" : string.Empty) + ")";
                    Entry? entry = null;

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

                        creatorKeys.Remove($"ability:{ad.Id}");
                    }

                    double Score(uint dep) => depKeys.TryGetValue(dep, out var k) ? k.Intersect(creatorKeys).Sum(x => 1.0 / df[x]) : 0;
                    bool pvpAbility = names.Any(n => n.StartsWith("PvP", StringComparison.OrdinalIgnoreCase));

                    // PvP abilities spawn the "PvP ..." deployable, the others never spawn a PvP/NPC/internal one
                    bool FitsMode(uint dep)
                    {
                        if (ownAbilities[dep].Contains(ad.Id))
                        {
                            return false;
                        }

                        var dn = depName[dep];
                        bool pvpDep = dn.StartsWith("PvP", StringComparison.OrdinalIgnoreCase) || dn.StartsWith("_PvP", StringComparison.OrdinalIgnoreCase);
                        bool npcDep = dn.StartsWith("NPC", StringComparison.OrdinalIgnoreCase) || dn.Contains("NPC Deployed", StringComparison.OrdinalIgnoreCase);
                        return pvpAbility ? !npcDep : !pvpDep && !npcDep;
                    }

                    // rule 0 (pass 8): elemental family branch
                    // the DeployableSpawn must sit in a branch of the LogicOrChain that follows the element-stat load
                    uint elemStat = 0;
                    foreach (var ch2 in report.Chains)
                    {
                        uint loaded = 0;
                        foreach (var x in walker.LoadChainCommands(ch2))
                        {
                            var d2 = x.Cmd != null ? AptitudeGraphWalker.GetDef(x.Cmd) : null;
                            if (d2 is LoadRegisterFromItemStatCommandDef ls && families.ContainsKey(ls.Stat))
                            {
                                loaded = ls.Stat;
                            }
                            else if (d2 is LogicOrChainCommandDef orc && loaded != 0
                                     && walker.LoadChainCommands(orc.OrChain).Select(y => y.Cmd != null ? AptitudeGraphWalker.GetDef(y.Cmd) : null).OfType<LogicAndChainCommandDef>().Any(a => a.AndChain == ch))
                            {
                                elemStat = loaded;
                            }
                        }
                    }

                    if (elemStat != 0)
                    {
                        var branch = walker.LoadChainCommands(ch).Select(x => x.Cmd != null ? AptitudeGraphWalker.GetDef(x.Cmd) : null).OfType<GameServer.StaticDB.Records.apt.RegisterComparisonCommandDef>().FirstOrDefault(x => x.EqualTo == 1);
                        int value = branch == null ? 0 : (int)Math.Round(branch.CompareVal);
                        var fam = families[elemStat].Where(d => !depName[d].StartsWith("PvP", StringComparison.OrdinalIgnoreCase) && !depName[d].StartsWith("_PvP", StringComparison.OrdinalIgnoreCase)).ToList();
                        var baseDep = fam.FirstOrDefault(d => depName[d].Length > 0 && !elementWords.Any(w => depName[d].Contains(w, StringComparison.OrdinalIgnoreCase)));
                        var elemental = fam.Where(d => elementWords.Any(w => depName[d].Contains(w, StringComparison.OrdinalIgnoreCase))).Take(4).ToList();
                        uint pick = value == 0 ? baseDep : value <= elemental.Count ? elemental[value - 1] : 0u;
                        if (pick != 0)
                        {
                            entry = new Entry
                            {
                                Id = c.CmdId,
                                DeployableTypeId = pick,
                                Rule = value == 0 ? "element-family" : "element-family+order",
                                Evidence = $"{label}: branch element value {value} of item stat {elemStat}; ItemAttributeTransfer family {string.Join("/", fam.Select(d => $"{d} '{depName[d]}'"))} → {pick} '{depName[pick]}'" + (value == 0 ? string.Empty : " (values 1–4 follow the elemental deployables' id order, the same Thermal/Cryo/Chemical/Melding order in every family)"),
                            };
                        }
                    }

                    // rule 0b (pass 8): damage-type / item-attribute branch
                    if (entry == null)
                    {
                        // every branch of the ability (chains whose first command is RequireDamageType / RequireItemAttribute
                        // followed by a DeployableSpawn)
                        var branches = new List<(uint Chain, uint Cmd, string Key)>();
                        foreach (var ch3 in report.Chains)
                        {
                            var cc = walker.LoadChainCommands(ch3).ToList();
                            if (cc.Count < 2 || (CommandType)cc[1].Subtype != CommandType.DeployableSpawn || cc[0].Cmd == null)
                            {
                                continue;
                            }

                            var first = AptitudeGraphWalker.GetDef(cc[0].Cmd);
                            string? key = first switch
                            {
                                RequireDamageTypeCommandDef rd when rd.Negate == 0 => ElementWord(damageTypeName.GetValueOrDefault((uint)rd.Damagetype) ?? string.Empty),
                                GameServer.StaticDB.Records.aptfs.RequireItemAttributeCommandDef ra => "attr:" + Regex.Replace(attributeName.GetValueOrDefault(AptitudeGraphWalker.GetU(ra, "AttributeId")) ?? string.Empty, @"^I'?m the\s+", string.Empty, RegexOptions.IgnoreCase),
                                _ => null,
                            };
                            if (!string.IsNullOrEmpty(key) && key != "attr:")
                            {
                                branches.Add((ch3, cc[1].CmdId, key));
                            }
                        }

                        if (branches.Any(x => x.Cmd == c.CmdId) && branches.Count >= 2)
                        {
                            uint Member(List<uint> group, string key) =>
                                (key.StartsWith("attr:")
                                    ? group.Where(d => Regex.Split(key[5..], @"\W+").Where(w => w.Length > 3).All(w => depName[d].Contains(w, StringComparison.OrdinalIgnoreCase)))
                                    : group.Where(d => Regex.IsMatch(depName[d], $@"\b{key}", RegexOptions.IgnoreCase)))
                                .OrderBy(d => depName[d].Length).ThenBy(d => d).FirstOrDefault();

                            var fits = constructedGroups.Values.Select(g => (Group: g, Map: branches.Select(x => (x.Cmd, Dep: Member(g, x.Key))).ToList()))
                                .Where(x => x.Map.All(m => m.Dep != 0) && x.Map.Select(m => m.Dep).Distinct().Count() == x.Map.Count).ToList();
                            if (fits.Count == 1)
                            {
                                uint dep = fits[0].Map.First(m => m.Cmd == c.CmdId).Dep;
                                var brKey = branches.First(x => x.Cmd == c.CmdId).Key;
                                entry = new Entry
                                {
                                    Id = c.CmdId,
                                    DeployableTypeId = dep,
                                    Rule = "damage-type-branch",
                                    Evidence = $"{label}: branch '{brKey}'; the only family (same constructed ability) with one member per branch: {string.Join("/", fits[0].Map.Select(m => $"{m.Dep} '{depName[m.Dep]}'"))} → {dep} '{depName[dep]}'",
                                };
                            }
                        }
                    }

                    // rule 1: name (the ability or its item, without Stock/Regulation/Accord/tier words), ties by graph
                    var nameCands = new HashSet<uint>();
                    foreach (var n in names)
                    {
                        var cores = new List<string> { n };
                        var bare = Regex.Replace(n, @"^(PvP\s+)?(Stock|Regulation|Accord|Deploy|Place|Throw|Activate:?|Unpack)\s+", "$1", RegexOptions.IgnoreCase);
                        cores.Add(bare);
                        cores.Add(Regex.Replace(bare, @"\s*(Placement|Calldown|Deploy|Activation|Ability|Rental.*|\d+ Days?|I{1,3}|IV)$", string.Empty, RegexOptions.IgnoreCase));
                        foreach (var core in cores.Distinct())
                        {
                            if (byName.TryGetValue(Norm(core), out var ids))
                            {
                                nameCands.UnionWith(ids);
                            }
                        }
                    }

                    var fitting = nameCands.Where(FitsMode)
                        .OrderBy(d => pvpAbility && !depName[d].TrimStart('_').StartsWith("PvP", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                        .ThenByDescending(Score).ThenBy(d => d).ToList();
                    if (entry == null && fitting.Count > 0)
                    {
                        uint dep = fitting[0];
                        entry = new Entry { Id = c.CmdId, DeployableTypeId = dep, Rule = fitting.Count == 1 ? "name" : "name+graph", Evidence = $"{label} ↔ deployable {dep} '{depName[dep]}'" + (fitting.Count > 1 ? $" (of {fitting.Count} same-named, graph score {Score(dep):0.##})" : string.Empty) };
                    }

                    // rule 1b (pass 8): a distinctive word or word pair of the creator's name that exactly one named
                    // deployable carries ("Desecrated Ammo Impact" ↔ 3903 'Desecrated Fungus', "Tether Field - Create field"
                    // ↔ 981 'Tether Field - Area')
                    if (entry == null)
                    {
                        var generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ammo", "impact", "create", "ability", "spawn", "deploy", "deployed", "deployable", "the", "pvp", "alt", "fire", "effect", "effects", "npc", "field", "shield", "turret", "energy", "wall", "mine", "station", "generator", "constructed", "death", "projectile", "quick", "stock", "regulation", "accord" };
                        // word pairs anywhere; a single word only as the first word of both names (single words elsewhere
                        // matched "general", "calldown", "personal"… and disagreed with 2 of 4 community ids)
                        var creatorTokens = names.Select(n => Regex.Split(n.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 3).ToList()).ToList();
                        var phrases = creatorTokens.SelectMany(ws => ws.Zip(ws.Skip(1), (a, b2) => $"{a} {b2}").Where(p => !p.Split(' ').All(generic.Contains))).Select(p => (Text: p, First: false))
                            .Concat(names.Where(n => !n.TrimStart().StartsWith("[")).Select(n => Regex.Match(n.ToLowerInvariant(), "^[a-z]+").Value).Where(w => w.Length >= 6 && !generic.Contains(w)).Select(w => (Text: w, First: true)))
                            .Distinct().ToList();
                        foreach (var (ph, firstWord) in phrases)
                        {
                            // the deployable name must start with the phrase, and the word after it must not contradict the
                            // creator's ("Hacked Chosen Drone" is not "Hacked Chosen Turret": community id 930)
                            bool Agrees(string dn)
                            {
                                static List<string> Tok(string s) => Regex.Split(Regex.Replace(s.ToLowerInvariant(), @"\[[^\]]*\]", " ").TrimStart('_', ' '), "[^a-z0-9]+").Where(w => w.Length > 0 && w != "npc" && w != "pvp").ToList();
                                var dt = Tok(dn);
                                var pt = ph.Split(' ');
                                if (dt.Count < pt.Length || !dt.Take(pt.Length).SequenceEqual(pt) || (firstWord && dt.Count < 2))
                                {
                                    return false;
                                }

                                // the phrase starts the creator's name too, and the words that follow do not contradict
                                foreach (var ct in names.Select(Tok))
                                {
                                    int at = Enumerable.Range(0, Math.Max(0, ct.Count - pt.Length + 1)).FirstOrDefault(i => ct.Skip(i).Take(pt.Length).SequenceEqual(pt), -1);
                                    if (at < 0)
                                    {
                                        continue;
                                    }

                                    if (ct.Take(at).Any(w => w.Length > 3 && !generic.Contains(w)))
                                    {
                                        return false;
                                    }

                                    var cRest = ct.Skip(at + pt.Length).ToList();
                                    var dRest = dt.Skip(pt.Length).ToList();
                                    for (int i = 0; i < Math.Min(3, Math.Min(cRest.Count, dRest.Count)); i++)
                                    {
                                        if (generic.Contains(cRest[i]))
                                        {
                                            break;
                                        }

                                        if (cRest[i] != dRest[i])
                                        {
                                            return false;
                                        }
                                    }

                                    return true;
                                }

                                return false;
                            }

                            var hits = depName.Where(kv => kv.Value.Length > 0 && FitsMode(kv.Key) && Agrees(kv.Value)).Select(kv => kv.Key).ToList();
                            if (hits.Count == 1)
                            {
                                entry = new Entry { Id = c.CmdId, DeployableTypeId = hits[0], Rule = "name-word", Evidence = $"{label}: \"{ph}\" is in exactly one deployable name: {hits[0]} '{depName[hits[0]]}'" };
                                break;
                            }
                        }
                    }

                    // rule 1c (pass 8): same design batch. "Quick Deploy Forcefield" (abilities 34651 / 34652) ↔ the
                    // deployables whose constructed ability is 34655 (254 'Forcefield III', 612 'Energy Shield'); of those,
                    // the one whose own spawn ability is named like the creator (612: 38025 "Quick Deploy Shield Spawn")
                    if (entry == null)
                    {
                        var creatorIds = report.Abilities.Append(ad.Id).ToHashSet();
                        var batch = deployables.Where(d => FitsMode(d.Id) && new[] { d.SpawnAbilityid, d.ConstructedAbilityid }.Any(a => a != 0 && creatorIds.Any(x => Math.Abs((long)a - x) <= 4) && !creatorIds.Contains(a))).Select(d => d.Id).ToList();
                        // one DeployableSpawn in the whole ability ("1-Use Glider" has two, the pad and the boost: community id
                        // 530500 = 1601 '_Glider Boost')
                        int spawnCount = report.Chains.SelectMany(walker.LoadChainCommands).Count(x => (CommandType)x.Subtype == CommandType.DeployableSpawn);
                        if (batch.Count > 0 && spawnCount == 1)
                        {
                            var creatorPairs = names.SelectMany(n => { var ws = Regex.Split(n.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 0).ToList(); return ws.Zip(ws.Skip(1), (a, b2) => $"{a} {b2}"); }).ToHashSet();
                            // id adjacency alone is not enough (it matched a "Glass Window" and an "Ophanim Totem" to unrelated
                            // abilities): the deployable's name or own ability names must also share a word pair with the creator
                            var named = batch.Where(d => deployables.First(x => x.Id == d) is var dd && new[] { dd.SpawnAbilityid, dd.ConstructedAbilityid }.Where(a => a != 0).Select(AuditSdb.AbilityName).Append(depName[d])
                                .Any(s => { var ws = Regex.Split(s.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 0).ToList(); return ws.Zip(ws.Skip(1), (x1, x2) => $"{x1} {x2}").Any(creatorPairs.Contains); })).ToList();
                            var pick = named;
                            if (pick.Count == 1)
                            {
                                entry = new Entry { Id = c.CmdId, DeployableTypeId = pick[0], Rule = "ability-batch", Evidence = $"{label}: deployables whose spawn/constructed ability is next to the creator's abilities: {string.Join("/", batch.Select(d => $"{d} '{depName[d]}'"))}" + $"; only {pick[0]}'s name or own abilities share a word pair with the creator" };
                            }
                        }
                    }

                    // rule 2: shared graph (ties: the only candidate that fits the ability's PvP/PvE mode)
                    if (entry == null)
                    {
                        var scored = depKeys.Select(kv => (Dep: kv.Key, Shared: kv.Value.Intersect(creatorKeys).ToList()))
                            .Select(x => (x.Dep, x.Shared, Score: x.Shared.Sum(k => 1.0 / df[k])))
                            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ToList();
                        var top = scored.Count == 0 ? scored : scored.Where(x => x.Score >= scored[0].Score - 1e-9).ToList();
                        var topFit = top.Where(x => FitsMode(x.Dep)).ToList();

                        // a PvP ability tied between a deployable and its "PvP ..." twin spawns the PvP one (as rule 1 does)
                        bool IsPvpDep(uint dep) => depName[dep].TrimStart('_').StartsWith("PvP", StringComparison.OrdinalIgnoreCase);
                        if (pvpAbility && topFit.Count > 1 && topFit.Count(x => IsPvpDep(x.Dep)) == 1)
                        {
                            topFit = topFit.Where(x => IsPvpDep(x.Dep)).ToList();
                        }

                        // a named creator and a named deployable must share a word ("Dog Bait" is not a "Remote Explosive")
                        var generic = new HashSet<string> { "pvp", "npc", "the", "stock", "regulation", "accord", "impact", "ability", "deploy", "tossed" };
                        var creatorTokens = names.SelectMany(n => Regex.Split(n.ToLowerInvariant(), "[^a-z0-9]+")).Where(t => t.Length > 2 && !generic.Contains(t)).ToHashSet();
                        bool NamesAgree(uint dep)
                        {
                            var dt = Regex.Split(depName[dep].ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 2 && !generic.Contains(t)).ToHashSet();
                            // same word, or one word starts the other ("Teleport" Grenade ↔ "Teleportal")
                            return creatorTokens.Count == 0 || dt.Count == 0 || creatorTokens.Overlaps(dt)
                                || creatorTokens.Any(a => a.Length >= 6 && dt.Any(b => b.Length >= 6 && (a.StartsWith(b) || b.StartsWith(a))));
                        }

                        // tie inside one family ("Teleportal" / "PvP Teleportal"): the member that fits the mode
                        bool family = top.Count > 1 && top.Select(x => Norm(depName[x.Dep])).Distinct().Count() == 1 && top.All(x => depName[x.Dep].Length > 0);
                        bool accepted = scored.Count > 0 && topFit.Count == 1 && NamesAgree(topFit[0].Dep)
                            && ((scored[0].Score >= 1.0 && (top.Count == 1 || topFit.Count == 1)) || (family && scored[0].Score >= 0.25));
                        if (accepted)
                        {
                            var b = topFit[0];
                            entry = new Entry { Id = c.CmdId, DeployableTypeId = b.Dep, Rule = top.Count == 1 ? "shared-graph" : family ? "shared-graph+family" : "shared-graph+mode", Evidence = $"{label} ↔ deployable {b.Dep} '{depName[b.Dep]}': shares {string.Join(", ", b.Shared.OrderByDescending(k => 1.0 / df[k]).Take(4))} (score {b.Score:0.##}" + (scored.Count > 1 ? $", next {scored[1].Dep} {scored[1].Score:0.##})" : ")") };
                        }
                        else
                        {
                            unresolved.Add(label + (scored.Count > 0 ? $" — best {scored[0].Dep} '{depName[scored[0].Dep]}' {scored[0].Score:0.##}" + (scored.Count > 1 ? $", next {scored[1].Dep} '{depName[scored[1].Dep]}' {scored[1].Score:0.##}" : string.Empty) : " — no evidence"));
                        }
                    }

                    if (entry != null)
                    {
                        if (known.TryGetValue(c.CmdId, out var k))
                        {
                            checks.Add($"{c.CmdId}: {entry.Rule} → {entry.DeployableTypeId}, known {k} → {(k == entry.DeployableTypeId ? "agree" : "DIFFER")}{(k == entry.DeployableTypeId ? string.Empty : " — " + entry.Evidence)}");
                        }

                        if (!known.ContainsKey(c.CmdId))
                        {
                            result[c.CmdId] = entry;
                        }
                    }
                }
            }
        }

        File.WriteAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "deployable_spawn.json"),
            JsonSerializer.Serialize(result.Values.OrderBy(e => e.Id), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));
        var sb = new StringBuilder($"# DeployableSpawn reconstruction (generated)\n\nResolved {result.Count} of {seen.Count - known.Count(k => seen.Contains(k.Key))} reachable commands without a community id (by rule: {string.Join(", ", result.Values.GroupBy(e => e.Rule).Select(g => $"{g.Key} {g.Count()}"))}).\n\n");
        sb.Append($"## Check against the community ids\n\n{checks.Count(c => c.EndsWith("agree"))} of {checks.Count} agree.\n\n");
        foreach (var c in checks)
        {
            sb.Append($"- {c}\n");
        }

        sb.Append("\n## Resolved\n\n");
        foreach (var e in result.Values.OrderBy(e => e.Id))
        {
            sb.Append($"- {e.Evidence}\n");
        }

        sb.Append("\n## Unresolved\n\n");
        foreach (var u in unresolved)
        {
            sb.Append($"- {u}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "DEPLOYABLE_SPAWN.md"), sb.ToString());
    }
}
