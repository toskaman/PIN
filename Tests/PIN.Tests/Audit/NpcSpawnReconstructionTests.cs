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
/// AUDIT: reconstructs the server-only NPCSpawn.MonsterId (292 of 297 commands have none, so the Recon Decoy, the
/// Engineer Heavy/Multi Turret gunners, pet leashes and NPC calldowns spawned nothing). Rules, measured against the
/// 5 community-filled ids:
/// 1. name: the creator (ability, the item that activates it, or the deployable whose ability runs the command) is
///    named like one dbcharacter::Monster once "Spawn/Summon/Call Down/Pet/Leash/Gunner/NPC" words are removed;
///    1b. weapon name: the creator is named like the monster's weapon ("Multi Turret" ↔ the gunner with the "Multi Turret Rifle");
///    ties: PvP mode, exact names, then for pets the "Pet X"-named monster and the pet faction 4 (all 17 unambiguous
///    leash / pet-hologram matches are faction 4); 1c. pets: unique pet-faction monster whose words are a subset of the
///    creator's (or one letter apart); 1d. chassis name: the monster's chassis item is named after the creator
///    ("Goldenfish Pet battleframe"); a chassis named "... Pet ..." also counts as a pet-named monster in ties;
/// 2. follow-up effect: right after the spawn the chain applies an effect that only the spawn of one monster applies
///    (at most 4 spawn commands apply it) and a named creator shares a word with the monster.
/// 3. item description: the item's text names the NPCs (Call the Crusaders, Scarlet's Comm-Code, Strike Force One,
///    The Royal Brontodon Court, General Honcho); each entry is re-checked against the SDB (names, weapons, chassis,
///    visual options) and dropped unless exactly one monster fits.
/// Rejected: command-id proximity / identical chains (the turret-gunner template 860808 → 393 and 860845 → 1063 are 37
/// ids apart with the same commands, yet spawn different gunners).
/// Output: UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/npc_spawn.json, research/audit/NPC_SPAWN.md.
/// </summary>
[Collection("StaticDB")]
public class NpcSpawnReconstructionTests
{
    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint MonsterId { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    private static readonly Regex CreatorPrefix = new(@"^(PvP\s+)?((Spawn|Summon|Call\s*Down|Calldown|Call|Deploy|Place|Open|Use|Activate:?|Unpack|Stock|Regulation|Accord|Consumable|1-Use|The|Gadget\s*-|NPC\s*-)\s+)+", RegexOptions.IgnoreCase);
    private static readonly Regex CreatorSuffix = new(@"(\s*(-|,)?\s*(Pet Hologram|Pet|Leash|Calldown|Call\s*Down|Summon|Spawn|Placement|Deploy|Ability|Projectile|NPC|Ally|Rental.*|\d+ Days?|I{1,3}|IV|TEST|Constructed|Effects|Powering Up|Gunner|Rank I{1,3}|Death|Module))+$", RegexOptions.IgnoreCase);

    internal static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", string.Empty);

    /// <summary>Monster name variants: the full name, and the name without "Pet"/"NPC"/"- Gunner" decorations.</summary>
    internal static IEnumerable<string> MonsterKeys(string name)
    {
        yield return Norm(name);
        var bare = Regex.Replace(name, @"^(Pet|NPC)\s+", string.Empty, RegexOptions.IgnoreCase);
        bare = Regex.Replace(bare, @"(\s*(-|,)?\s*(Pet|NPC|Gunner))+$", string.Empty, RegexOptions.IgnoreCase);
        yield return Norm(bare);
    }

    internal static IEnumerable<string> CreatorKeys(string name)
    {
        yield return Norm(name);
        var bare = CreatorPrefix.Replace(Regex.Replace(name, "\"[^\"]*\"\\s*", string.Empty), "$1");
        yield return Norm(bare);
        bare = Regex.Replace(bare, @"^(PvP\s+)?(Pet\s+)", "$1", RegexOptions.IgnoreCase);
        bare = CreatorSuffix.Replace(bare, string.Empty);
        yield return Norm(bare);
    }

    [Fact]
    public void Reconstruct_NpcSpawn()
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
        var monsters = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.Monster>("dbcharacter::Monster").ToDictionary(m => m.Id);
        var itemNamesByAbility = modules.Values.Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id)).GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => AuditSdb.Text(roots[m.Id].NameId).Trim()).Where(n => n.Length > 0).Distinct().ToList());

        var monName = monsters.ToDictionary(kv => kv.Key, kv => AuditSdb.Text(kv.Value.LocalizedNameId).Trim());
        var byKey = new Dictionary<string, HashSet<uint>>();
        foreach (var (id, n) in monName.Where(kv => kv.Value.Length > 0))
        {
            foreach (var k in MonsterKeys(n).Where(k => k.Length > 2).Distinct())
            {
                if (!byKey.TryGetValue(k, out var set))
                {
                    byKey[k] = set = new HashSet<uint>();
                }

                set.Add(id);
            }
        }

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        var known = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "aptgss_agsNPCSpawnCommandDef.json"))).RootElement
            .EnumerateArray().Where(e => e.TryGetProperty("monster_id", out var v) && v.GetUInt32() != 0).ToDictionary(e => e.GetProperty("id").GetUInt32(), e => e.GetProperty("monster_id").GetUInt32());

        // every NPCSpawn: the creators that reach it (ability + items, or the deployable whose ability runs it) and its chain
        var names = new Dictionary<uint, List<(string Name, string Source)>>();
        var chainOf = new Dictionary<uint, uint>();
        var reachers = new Dictionary<uint, SortedSet<uint>>();
        void Note(uint rootAbility, IEnumerable<(string, string)> creatorNames, AptitudeGraphWalker.Report report)
        {
            foreach (var ch in report.Chains)
            {
                foreach (var c in walker.LoadChainCommands(ch))
                {
                    if ((CommandType)c.Subtype != CommandType.NPCSpawn)
                    {
                        continue;
                    }

                    chainOf.TryAdd(c.CmdId, ch);
                    if (!names.TryGetValue(c.CmdId, out var list))
                    {
                        names[c.CmdId] = list = new List<(string, string)>();
                        reachers[c.CmdId] = new SortedSet<uint>();
                    }

                    reachers[c.CmdId].Add(rootAbility);
                    foreach (var n in creatorNames)
                    {
                        if (n.Item1.Length > 0 && !list.Contains(n))
                        {
                            list.Add(n);
                        }
                    }
                }
            }
        }

        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            var creator = new List<(string, string)> { (AuditSdb.Text(ad.LocalizedNameId).Trim(), $"ability {ad.Id}") };
            creator.AddRange((itemNamesByAbility.GetValueOrDefault(ad.Id) ?? []).Select(n => (n, $"item of ability {ad.Id}")));
            Note(ad.Id, creator, walker.WalkAbility(ad.Id, followProjectiles: true, followDeployables: false));
        }

        // pass 8: the default faction of the deployables whose abilities run each NPCSpawn
        var deployFactions = new Dictionary<uint, HashSet<uint>>();
        foreach (var d in deployables)
        {
            var dn = AuditSdb.Text(d.LocalizedNameId).Trim();
            foreach (var a in new[] { d.SpawnAbilityid, d.ConstructedAbilityid, d.PoweredOnAbility, d.PoweredOffAbility, d.DeathAbilityid, d.HitAbilityid, d.InteractCompletedAbilityid }.Where(a => a != 0))
            {
                var rep = walker.WalkAbility(a, followProjectiles: true, followDeployables: false);
                Note(a, [(dn, $"deployable {d.Id}")], rep);
                foreach (var ch in rep.Chains)
                {
                    foreach (var c in walker.LoadChainCommands(ch).Where(c => (CommandType)c.Subtype == CommandType.NPCSpawn))
                    {
                        if (!deployFactions.TryGetValue(c.CmdId, out var fs))
                        {
                            deployFactions[c.CmdId] = fs = new HashSet<uint>();
                        }

                        fs.Add(d.DefaultFaction);
                    }
                }
            }
        }

        string ChainText(uint cmdId)
        {
            if (!chainOf.TryGetValue(cmdId, out var ch))
            {
                return string.Empty;
            }

            return string.Join(" → ", walker.LoadChainCommands(ch).Select(c => c.CmdId == cmdId ? $"**{ChainContextDumpTests.Describe(c.Cmd, c.Subtype)}**" : ChainContextDumpTests.Describe(c.Cmd, c.Subtype)));
        }

        bool PvpName(string n) => n.TrimStart('_').StartsWith("PvP", StringComparison.OrdinalIgnoreCase) || n.Contains("[OWPVP]", StringComparison.OrdinalIgnoreCase);

        // community comments name the ability ("33980. Call Down Tiki ; ...")
        foreach (var e in JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "aptgss_agsNPCSpawnCommandDef.json"))).RootElement.EnumerateArray())
        {
            if (e.TryGetProperty("comment", out var cm) && names.TryGetValue(e.GetProperty("id").GetUInt32(), out var list))
            {
                var m = Regex.Match(cm.GetString() ?? string.Empty, @"^[\d ,Abilities]*\.\s*([^;]+)");
                if (m.Success && m.Groups[1].Value.Trim().Length > 0)
                {
                    list.Add((m.Groups[1].Value.Trim(), "community comment"));
                }
            }
        }

        bool PvpMonster(uint m) => PvpName(monName[m]);
        bool PetContext(List<(string Name, string Source)> list) => list.Any(x => Regex.IsMatch(x.Name, @"\b(Pet|Leash|Hologram)\b", RegexOptions.IgnoreCase));
        // the monster's chassis item is named too ("Headless Horseman Pet Battleframe", "Goldenfish Pet battleframe")
        var chassisName = monsters.Values.ToDictionary(m => m.Id, m => m.ChassisId == 0 ? string.Empty : (AuditSdb.ItemName(m.ChassisId) ?? string.Empty).Trim());
        bool PetNamed(uint m) => Regex.IsMatch(monName[m], @"(^Pet\s)|(\sPet$)|Pet Hologram", RegexOptions.IgnoreCase) || Regex.IsMatch(chassisName[m], @"\bPet\b", RegexOptions.IgnoreCase);
        var byChassis = new Dictionary<string, HashSet<uint>>();
        foreach (var (id, cn) in chassisName.Where(kv => kv.Value.Length > 0 && !kv.Value.StartsWith("<")))
        {
            var k = Norm(Regex.Replace(Regex.Replace(cn, @"\[[^\]]*\]", string.Empty), @"\b(PET|Pet|NPC|MONSTER|Battleframe|BattleFrame|battleframe)\b|\s\d+$", string.Empty));
            if (k.Length > 3)
            {
                if (!byChassis.TryGetValue(k, out var set))
                {
                    byChassis[k] = set = new HashSet<uint>();
                }

                set.Add(id);
            }
        }

        const uint PetFaction = 4; // every unambiguous leash / pet-hologram name match is faction 4 (see NPC_SPAWN.md)

        // narrows a candidate set: PvP mode, exact full-name matches, then (pets) "Pet X"-named monsters, then the pet faction
        List<uint> Narrow(IEnumerable<uint> candidates, List<(string Name, string Source)> list, out string how)
        {
            how = string.Empty;
            bool pvp = list.Any(x => PvpName(x.Name));
            var fit = candidates.Distinct().Where(m => pvp || !PvpMonster(m)).ToList();
            // "Spawn Ankylot Pet" spawns the "Pet Ankylot", not the wild "Ankylot" (both community ids agree)
            if (fit.Count > 1 && PetContext(list))
            {
                var petNamed = fit.Where(PetNamed).ToList();
                if (petNamed.Count >= 1 && petNamed.Count < fit.Count)
                {
                    fit = petNamed;
                    how += "+pet-named";
                }
            }

            var exact = fit.Where(m => list.Any(x => CreatorKeys(x.Name).Skip(1).Contains(Norm(monName[m])))).ToList();
            if (exact.Count >= 1 && exact.Count < fit.Count)
            {
                fit = exact;
                how += "+exact";
            }

            if (fit.Count > 1 && PetContext(list))
            {

                var petFaction = fit.Where(m => monsters[m].FactionId == PetFaction).ToList();
                if (fit.Count > 1 && petFaction.Count >= 1 && petFaction.Count < fit.Count)
                {
                    fit = petFaction;
                    how += "+pet-faction";
                }
            }

            return fit;
        }

        var result = new Dictionary<uint, Entry>();
        var checks = new List<string>();
        var ambiguous = new List<string>();
        var weaponCore = monsters.Values.ToDictionary(m => m.Id, m => new[] { m.Weapon1Id, m.Weapon2Id }.Where(w => w != 0)
            .Select(w => Norm(Regex.Replace(Regex.Replace(AuditSdb.ItemName(w) ?? string.Empty, @"\[[^\]]*\]", string.Empty), @"(\s*(-|,)?\s*(Rifle|Gun|Cannon|Weapon|Gunner|Launcher))+$", string.Empty, RegexOptions.IgnoreCase)))
            .Where(k => k.Length > 3).ToHashSet());
        var petTokens = monsters.Values.Where(m => m.FactionId == PetFaction && monName[m.Id].Length > 0)
            .ToDictionary(m => m.Id, m => Tokens(monName[m.Id]));

        static HashSet<string> Tokens(string n) => Regex.Split(Regex.Replace(n.ToLowerInvariant(), @"pet hologram|\b(pet|leash|spawn|summon|the|call|consumable|1-use|a|of)\b", " "), "[^a-z0-9]+").Where(t => t.Length > 0).ToHashSet();

        static int Lev(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }

        void Accept(uint cmdId, uint m, string rule, string evidence)
        {
            if (known.TryGetValue(cmdId, out var k))
            {
                checks.Add($"{cmdId}: {rule} → {m} '{monName[m]}', known {k} '{monName.GetValueOrDefault(k)}' → {(k == m ? "agree" : "DIFFER")}");
            }
            else
            {
                result[cmdId] = new Entry { Id = cmdId, MonsterId = m, Rule = rule, Evidence = $"cmd {cmdId}: {evidence}" };
            }
        }

        foreach (var (cmdId, list) in names.OrderBy(kv => kv.Key))
        {
            // rule 1: name (candidates supported by the most creator names)
            var support = new Dictionary<uint, List<string>>();
            foreach (var (n, src) in list)
            {
                foreach (var m in CreatorKeys(n).Where(k => k.Length > 2).Distinct().SelectMany(k => byKey.GetValueOrDefault(k) ?? []).Distinct())
                {
                    if (!support.TryGetValue(m, out var why))
                    {
                        support[m] = why = new List<string>();
                    }

                    why.Add($"{src} '{n}'");
                }
            }

            if (support.Count > 0)
            {
                int best = support.Values.Max(v => v.Count);
                var pick = Narrow(support.Where(kv => kv.Value.Count == best).Select(kv => kv.Key), list, out var how);
                if (pick.Count == 1)
                {
                    var m = pick[0];
                    Accept(cmdId, m, "name" + how, $"{string.Join(" / ", support[m].Take(3))} ↔ monster {m} '{monName[m]}' (faction {monsters[m].FactionId})");
                    continue;
                }

                if (pick.Count > 1 && deployFactions.TryGetValue(cmdId, out var dfs) && dfs.Count == 1
                    && pick.Where(m => monsters[m].FactionId == dfs.First()).ToList() is { Count: 1 } sameFaction)
                {
                    // pass 8: "Call Down Turret" (spawn ability of the invisible deployables 2303 / 2439, DefaultFaction 1)
                    // ↔ 'Turret' 2169 (faction 1, visible outpost-gunner chassis, "[OWPVP] Anti Personnel Turret" weapon),
                    // not 3138 (faction 2, "[ZONE EVENT] Invis Battleframe": no visuals, no collision)
                    var m = sameFaction[0];
                    Accept(cmdId, m, "name" + how + "+deployable-faction", $"{string.Join(" / ", support[m].Take(3))} ↔ monster {m} '{monName[m]}' (faction {monsters[m].FactionId}, the default faction of the deployable that runs the spawn; other candidates: {string.Join(", ", pick.Where(x => x != m).Select(x => $"{x} f{monsters[x].FactionId}"))})");
                    continue;
                }

                if (pick.Count > 1)
                {
                    ambiguous.Add($"cmd {cmdId} ({string.Join(" / ", list.Select(x => $"{x.Source} '{x.Name}'").Take(3))}): {string.Join("; ", pick.Select(m => $"{m} '{monName[m]}' f{monsters[m].FactionId}"))}");
                    continue;
                }
            }

            // rule 1b: the monster's weapon is named after the creator ("Multi Turret" ↔ gunner with the "Multi Turret Rifle")
            var cores = list.SelectMany(x => CreatorKeys(x.Name).Skip(1)).Where(k => k.Length > 3).ToHashSet();
            var byWeapon = Narrow(weaponCore.Where(kv => kv.Value.Overlaps(cores)).Select(kv => kv.Key), list, out var how2);
            if (byWeapon.Count > 1 && byWeapon.Count(m => monName[m].Length > 0) == 1)
            {
                // an unnamed monster carrying the same weapon (539 next to "Engineer Turret Gunner" 393) is an internal copy
                byWeapon = byWeapon.Where(m => monName[m].Length > 0).ToList();
                how2 += "+named";
            }

            if (byWeapon.Count == 1)
            {
                var m = byWeapon[0];
                var w = new[] { monsters[m].Weapon1Id, monsters[m].Weapon2Id }.First(x => x != 0 && cores.Contains(Norm(Regex.Replace(Regex.Replace(AuditSdb.ItemName(x) ?? string.Empty, @"\[[^\]]*\]", string.Empty), @"(\s*(-|,)?\s*(Rifle|Gun|Cannon|Weapon|Gunner|Launcher))+$", string.Empty, RegexOptions.IgnoreCase))));
                Accept(cmdId, m, "weapon-name" + how2, $"{string.Join(" / ", list.Select(x => $"{x.Source} '{x.Name}'").Take(3))} ↔ monster {m} '{monName[m]}' whose weapon {w} is '{AuditSdb.ItemName(w)}'");
                continue;
            }

            // rule 1d: the monster's chassis is named after the creator ("Goldenfish, Pet Hologram" ↔ 3195 'Little Kahuna'
            // on the "Goldenfish Pet battleframe"; the Rookie Grinder item / Drill Sergeant ability ↔ "Drill Sergeant Pet battleframe")
            var byCh = Narrow(cores.SelectMany(k => byChassis.GetValueOrDefault(k) ?? []), list, out var how3);
            if (byCh.Count > 1 && !list.Any(x => Regex.IsMatch(x.Name, @"\bNPC\b|Chosen|Chimera|Bandit|Raider", RegexOptions.IgnoreCase))
                && byCh.Where(m => monsters[m].FactionId == 1).ToList() is { Count: 1 } friendly)
            {
                // AUDIT pass 7: "Triage Drone Projectile Spawn Ability" ↔ chassis 139843 "Triage Drone Battleframe" ("For
                // Triage Drone"), worn by 2954 'Rescue Drone' (faction 1, no weapon) and 3046 'Chimera Rescue Drone'
                // (faction 8, armed): a creator that is not an NPC / enemy ability spawns the friendly one
                byCh = friendly;
                how3 += "+friendly";
            }

            if (byCh.Count == 1)
            {
                var m = byCh[0];
                Accept(cmdId, m, "chassis-name" + how3, $"{string.Join(" / ", list.Select(x => $"{x.Source} '{x.Name}'").Take(3))} ↔ monster {m} '{monName[m]}' whose chassis {monsters[m].ChassisId} is '{chassisName[m]}'");
                continue;
            }

            // rule 1e (AUDIT pass 7): a chassis item whose name contains the creator's core word and whose description names
            // exactly one of the monsters wearing it ("Call Down Tiki" ↔ chassis 76977 "Tiki Guy Pet Battleframe 1",
            // description "Boon Boon tiki guy pet with tiki mask.", worn by 569 Boon Boon, 578 Oi, 579 Nanu, 3104 Ho'ou)
            var coreWords = list.SelectMany(x => CreatorKeys(x.Name).Skip(1)).Where(k => k.Length > 3).ToHashSet();
            var described = monsters.Values.Where(mo => mo.ChassisId != 0 && chassisName[mo.Id].Length > 0
                    && Regex.Split(chassisName[mo.Id], @"\W+").Select(Norm).Any(coreWords.Contains))
                .GroupBy(mo => mo.ChassisId)
                .Select(g => (Chassis: g.Key, Desc: AuditSdb.Text(GameServer.StaticDB.SDBInterface.GetRootItem(g.Key)?.DescriptionId ?? 0).Trim(), Wearers: g.Select(mo => mo.Id).ToList()))
                .Select(x => (x.Chassis, x.Desc, Named: x.Wearers.Where(w => monName[w].Length > 2 && Regex.IsMatch(x.Desc, $@"\b{Regex.Escape(monName[w])}\b", RegexOptions.IgnoreCase)).ToList()))
                .Where(x => x.Named.Count == 1).ToList();
            if (described.Count == 1)
            {
                var m = described[0].Named[0];
                Accept(cmdId, m, "chassis-description", $"{string.Join(" / ", list.Select(x => $"{x.Source} '{x.Name}'").Take(3))} ↔ chassis {described[0].Chassis} '{AuditSdb.ItemName(described[0].Chassis)}' whose description \"{described[0].Desc}\" names monster {m} '{monName[m]}' (faction {monsters[m].FactionId})");
                continue;
            }

            // rule 1c (pets only): pet-faction monster whose name is a word subset/superset of the creator, or a one-letter typo
            if (PetContext(list))
            {
                var ct = list.Select(x => Tokens(x.Name)).Where(t => t.Count > 0).ToList();
                var sub = petTokens.Where(kv => kv.Value.Count > 0 && ct.Any(t => t.IsSupersetOf(kv.Value) || kv.Value.IsSupersetOf(t))).Select(kv => kv.Key).ToList();
                if (sub.Count == 1)
                {
                    Accept(cmdId, sub[0], "pet-words", $"{string.Join(" / ", list.Select(x => $"{x.Source} '{x.Name}'").Take(3))} ↔ pet-faction monster {sub[0]} '{monName[sub[0]]}' (word subset, unique among pet-faction monsters)");
                    continue;
                }

                var typo = petTokens.Keys.Where(m => list.Any(x => Norm(x.Name).Length >= 10 && Lev(Norm(x.Name), Norm(monName[m])) <= 1)).ToList();
                if (typo.Count == 1)
                {
                    Accept(cmdId, typo[0], "pet-typo", $"{string.Join(" / ", list.Select(x => $"{x.Source} '{x.Name}'").Take(3))} ↔ pet-faction monster {typo[0]} '{monName[typo[0]]}' (one letter apart)");
                    continue;
                }
            }
        }

        // rule 3: the item description names the summoned NPCs (hand-reviewed; every entry is re-checked against the SDB
        // here and is dropped if the check no longer yields exactly one monster)
        bool PetFactionOrPetChassis(uint m) => monsters[m].FactionId == PetFaction || PetNamed(m);
        bool Armed(uint m) => monsters[m].Weapon1Id != 0 || monsters[m].Weapon2Id != 0;
        List<uint> Find(Func<uint, bool> f) => monsters.Keys.Where(f).OrderBy(m => m).ToList();
        bool NameOrChassis(uint m, string word) => Regex.IsMatch(monName[m] + " " + chassisName[m], $@"\b{word}\b", RegexOptions.IgnoreCase);
        void Described(uint cmdId, List<uint> cands, int index, string evidence)
        {
            if (!names.ContainsKey(cmdId) || result.ContainsKey(cmdId) || index >= cands.Count)
            {
                return;
            }

            Accept(cmdId, cands[index], "item-description", evidence + $" → monster {cands[index]} '{monName[cands[index]]}'");
        }

        // Call the Crusaders (item 121294): "Lieutenant Bloom, Warrant Officer Liu, or Corporal Belle will arcfold in to
        // assist. Called reinforcements will help you fight for up to two minutes." RegisterRandom(1..4) then an OrChain of
        // three RegisterComparison → NPCSpawn picks one. Each name has an unarmed "AlertAndInteractive" copy (2269–2271,
        // 2874–2876) and one armed combat copy.
        foreach (var (cmd, who) in new[] { (1110383u, "Amanda Bloom"), (1110385u, "Warrant Officer Liu"), (1110387u, "Corporal Belle") })
        {
            var c = Find(m => monName[m].Contains(who, StringComparison.OrdinalIgnoreCase) && Armed(m) && monsters[m].FactionId == 1);
            if (c.Count == 1)
            {
                Described(cmd, c, 0, $"item 121294 'Call the Crusaders' names {who} as a reinforcement that helps you fight; the only armed, friendly '{who}'");
            }
        }

        // Scarlet's Comm-Code (item 122528): "the Crimson Storm's dropship will fly in and drop off reinforcements… help you
        // fight". Same follow-up effects (847, 9986: +100 000 health) as the Crusaders; Scarlet 2302 is the armed Scarlet
        // of that batch, carrying the same weapon (81308) as the Crusader Liu.
        var crusaderWeapons = result.Values.Where(e => e.Id is 1110383 or 1110385 or 1110387).SelectMany(e => new[] { monsters[e.MonsterId].Weapon1Id, monsters[e.MonsterId].Weapon2Id }).Where(w => w != 0).ToHashSet();
        var scarlet = Find(m => monName[m] == "Scarlet" && (crusaderWeapons.Contains(monsters[m].Weapon1Id) || crusaderWeapons.Contains(monsters[m].Weapon2Id)));
        if (scarlet.Count == 1)
        {
            Described(1108523, scarlet, 0, "item 122528 'Scarlet's Comm-Code' drops Crimson Storm reinforcements that help you fight; the armed Scarlet sharing the Crusaders' weapon");
        }

        // Strike Force One (item 139807): "the men and woman of Strike Force One"; ability 40613 "Standard pet ability chain"
        // spawns one of two monsters on RegisterComparison(0.5). The two pets on the "Arsenal Pet Battleframe"
        // (Behavior=Pet_Earthbreaker) are 'Arsenal, Female' and 'Arsenal, Male'. Which side of 0.5 is which is not known
        // (50/50 either way).
        var arsenal = Find(m => chassisName[m].Equals("Arsenal Pet Battleframe", StringComparison.OrdinalIgnoreCase));
        if (arsenal.Count == 2)
        {
            Described(1292020, arsenal, 0, "item 139807 'Strike Force One' (\"the men and woman\"), pet chain choosing between two spawns on a 0.5 roll; the two 'Arsenal Pet Battleframe' pets");
            Described(1292022, arsenal, 1, "item 139807 'Strike Force One' (\"the men and woman\"), pet chain choosing between two spawns on a 0.5 roll; the two 'Arsenal Pet Battleframe' pets");
        }

        // The Royal Brontodon Court (item 118735): "Call a member of The Royal Brontodon Court… A different member… may come
        // every time you call." One spawn: the only pet brontodon with random visual options ('Lil' King' on the
        // "Pet Tiny Brontodon King Battleframe").
        var court = Find(m => PetFactionOrPetChassis(m) && NameOrChassis(m, "Brontodon") && monsters[m].VisualOptionsId != 0);
        if (court.Count == 1)
        {
            Described(1112656, court, 0, "item 118735 'The Royal Brontodon Court' (a different member may come each call); the only pet brontodon with random visual options");
        }

        // General Honcho, Pet Hologram (item 143075): "re-imagining of the great war hero General Honcho". The only pet
        // monster named "General" ('Tiny General', "Tiny General Pet battleframe"), next to the Drill Sergeant hologram (→ 3221).
        var general = Find(m => PetFactionOrPetChassis(m) && NameOrChassis(m, "General"));
        if (general.Count == 1)
        {
            Described(1537124, general, 0, "item 143075 'General Honcho, Pet Hologram' (\"the great war hero General Honcho\"); the only pet monster named General");
        }

        // Gadget - Summon Parrot (ability 39716): the only friendly parrot, 'Parrot Bomber' on the "Combat Pet Parrot
        // Battleframe" (Reaper Parrot and Hunting Kestrel are hostile wildlife).
        var parrot = Find(m => NameOrChassis(m, "Parrot") && (monsters[m].FactionId == 1 || monsters[m].FactionId == PetFaction));
        if (parrot.Count == 1)
        {
            Described(1511021, parrot, 0, "ability 39716 'Gadget - Summon Parrot'; the only friendly parrot");
        }

        // rule 2: follow-up effect (the chain applies, right after the spawn, an effect that only chains of one monster apply)
        var anchors =known.ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var e in result.Values)
        {
            anchors[e.Id] = e.MonsterId;
        }

        HashSet<uint> FollowUps(uint cmdId) => chainOf.TryGetValue(cmdId, out var ch)
            ? walker.LoadChainCommands(ch).SkipWhile(c => c.CmdId != cmdId).Select(c => c.Cmd != null ? AptitudeGraphWalker.GetDef(c.Cmd) : null)
                .OfType<ImpactApplyEffectCommandDef>().Select(d => d.EffectId).Where(x => x != 0).ToHashSet()
            : new HashSet<uint>();
        var effectMonsters = new Dictionary<uint, HashSet<uint>>();
        foreach (var (c, m) in anchors)
        {
            foreach (var fx in FollowUps(c))
            {
                if (!effectMonsters.TryGetValue(fx, out var set))
                {
                    effectMonsters[fx] = set = new HashSet<uint>();
                }

                set.Add(m);
            }
        }

        // how many spawn commands (resolved or not) apply each follow-up effect: a template effect (the turret gunner's
        // 1368) is shared by many different monsters and is no evidence
        var effectUsers = names.Keys.SelectMany(c => FollowUps(c)).GroupBy(fx => fx).ToDictionary(g => g.Key, g => g.Count());
        foreach (var cmdId in names.Keys.Where(c => !anchors.ContainsKey(c)).OrderBy(c => c))
        {
            // an effect that other (unresolved) spawn chains also apply is only evidence when every anchor applying it agrees
            var decisive = FollowUps(cmdId).Where(fx => effectMonsters.TryGetValue(fx, out var ms) && ms.Count == 1 && effectUsers[fx] <= 4).ToList();
            var ms2 = decisive.Select(fx => effectMonsters[fx].First()).Distinct().ToList();
            var conflicting = FollowUps(cmdId).Any(fx => effectMonsters.TryGetValue(fx, out var ms) && ms.Count > 1 && !ms.Overlaps(ms2));
            // a named creator must share a word with the monster ("Summon Parrot" does not spawn the Scorcher)
            var generic = new HashSet<string> { "gadget", "summon", "spawn", "cooldown", "check", "npc", "ally", "pet", "leash", "ability", "impact", "effects", "the", "call", "down", "deploy" };
            var creatorWords = names[cmdId].SelectMany(x => Regex.Split(x.Name.ToLowerInvariant(), "[^a-z0-9]+")).Where(t => t.Length > 2 && !generic.Contains(t)).ToHashSet();
            bool agrees = ms2.Count == 1 && (creatorWords.Count == 0 || Regex.Split(monName[ms2[0]].ToLowerInvariant(), "[^a-z0-9]+").Any(creatorWords.Contains));
            if (ms2.Count == 1 && !conflicting && agrees)
            {
                var m = ms2[0];
                var src = anchors.First(a => a.Value == m && FollowUps(a.Key).Overlaps(decisive));
                result[cmdId] = new Entry { Id = cmdId, MonsterId = m, Rule = "follow-up-effect", Evidence = $"cmd {cmdId}: after the spawn its chain applies effect {string.Join("/", decisive)}, which only the spawn of monster {m} '{monName[m]}' (cmd {src.Key}) applies among the anchored spawns ({string.Join(", ", decisive.Select(fx => $"{fx}: {effectUsers[fx]} spawn commands"))})" };
            }
        }

        File.WriteAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "npc_spawn.json"),
            JsonSerializer.Serialize(result.Values.OrderBy(e => e.Id), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));

        var sb = new StringBuilder($"# NPCSpawn reconstruction (generated)\n\nGenerated by `NpcSpawnReconstructionTests` from the retail client SDB. Output: `UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/npc_spawn.json`.\n\n");
        sb.Append($"Resolved {result.Count} of {names.Keys.Count(c => !known.ContainsKey(c))} reachable NPCSpawn commands without a community id (by rule: {string.Join(", ", result.Values.GroupBy(e => e.Rule).Select(g => $"{g.Key} {g.Count()}"))}).\n\n");
        sb.Append($"## Check against the community ids\n\n{checks.Count(c => c.EndsWith("agree"))} of {checks.Count} agree (the other community ids have no name evidence).\n\n");
        foreach (var c in checks)
        {
            sb.Append($"- {c}\n");
        }

        sb.Append("\n## Resolved\n\n");
        foreach (var e in result.Values.OrderBy(e => e.Id))
        {
            sb.Append($"- {e.Evidence} ({e.Rule})\n  - chain: {ChainText(e.Id)}\n");
        }

        sb.Append("\n## Ambiguous (not used)\n\n");
        foreach (var a in ambiguous)
        {
            sb.Append($"- {a}\n");
        }

        sb.Append("\n## Unresolved\n\n");
        foreach (var cmdId in names.Keys.Where(c => !result.ContainsKey(c) && !known.ContainsKey(c)).OrderBy(c => c))
        {
            sb.Append($"- cmd {cmdId} — reached from {string.Join(", ", reachers[cmdId].Take(4).Select(a => $"{a} '{AuditSdb.AbilityName(a)}'"))}{(reachers[cmdId].Count > 4 ? ", …" : string.Empty)}; creators: {string.Join(" / ", names[cmdId].Select(x => x.Name).Distinct().Take(4))}\n  - chain: {ChainText(cmdId)}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "NPC_SPAWN.md"), sb.ToString());
    }
}
