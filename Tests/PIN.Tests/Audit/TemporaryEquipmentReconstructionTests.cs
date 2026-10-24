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
/// AUDIT: reconstructs the server-only TemporaryEquipment weapon ("For the duration of Chemical Sprayer, your equipped
/// weapon is replaced by a Chemical Sprayer"). Evidence: the owning effect's chains read item stats named after the
/// temporary weapon ("Accord Chemical Sprayer Duration", "Accord Mortar Launcher Potency"); the weapon item with that
/// name is the equipment. The slot is the one the SwitchWeapon next to it selects.
/// Output: UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/temporary_equipment.json, research/audit/TEMPORARY_EQUIPMENT.md.
/// </summary>
[Collection("StaticDB")]
public class TemporaryEquipmentReconstructionTests
{
    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint ItemId { get; set; }
        public string Slot { get; set; } = "Primary";
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    /// <summary>
    /// Pass 9: frame-skill TemporaryEquipment commands checked by hand where the evidence says the frame keeps its own
    /// weapon, so the command correctly passes without a replacement.
    /// </summary>
    public static readonly Dictionary<uint, string> Reviewed = new()
    {
        [1581244] = "Mammoth Shield Wall (41874): the item text says the shield is raised \"while allowing the Mammoth to shoot unhindered\"; "
            + "no weapon item or stat names a Shield Wall weapon, the SwitchWeapon selects the primary (2) → own primary kept",
        [1606561] = "PvP Eruption Rifle (41566): the retail Eruption / Eruption Rounds effect 15357 (ability 35453) does the same SwitchWeapon 2 "
            + "without TemporaryEquipment and the item text is \"causes the Nighthawk's shots to deal aoe damage\"; the only stat read is "
            + "the reused 'Accord Chemical Sprayer Duration' → own primary kept",
    };

    private static readonly HashSet<string> LauncherGeneric = new(StringComparer.OrdinalIgnoreCase)
    {
        "activate", "use", "1-use", "pvp", "npc", "accord", "the", "of", "ability", "deployable", "calldown", "gliderpad", "pad", "launch", "method",
        "system", "spawn", "effect", "travel", "shared", "alternate",
    };

    /// <summary>
    /// Pass 9 rule "launcher-name": the abilities that can apply the effect (reverse index); a weapon whose name starts with
    /// the first two words of one of those ability names ("Glider Challenge …"), not both generic, exactly one weapon name.
    /// </summary>
    private static (uint Item, string Why)? LauncherWeapon(AptitudeReverseIndex reverse, uint effectId, List<(uint SdbId, string Name)> weaponNames)
    {
        var found = new Dictionary<string, (uint Item, string Why)>();
        foreach (var (ability, depth) in reverse.RootAbilities(effectId).OrderBy(a => a.Value).ThenBy(a => a.Key))
        {
            var aName = AuditSdb.AbilityName(ability).Trim();
            var words = Regex.Split(aName, @"[^A-Za-z0-9\-]+").Where(w => w.Length > 0).ToArray();
            if (words.Length < 3 || LauncherGeneric.Contains(words[0]) || LauncherGeneric.Contains(words[1]))
            {
                continue;
            }

            var prefix = words[0] + " " + words[1];
            foreach (var w in weaponNames.Where(w => w.Name.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase)))
            {
                found.TryAdd(Norm(w.Name), (w.SdbId, $"applied from ability {ability} '{aName}' ({depth} steps) ↔ weapon '{w.Name}' ({w.SdbId})"));
            }
        }

        return found.Count == 1 ? found.Values.First() : null;
    }

    /// <summary>True when an effect applied from the same chain switches weapons (Glowing Orb: TemporaryEquipment + effect 2705 SwitchWeapon 2).</summary>
    private static bool EffectSwitchesWeapon(AptitudeGraphWalker walker, Dictionary<uint, StatusEffectData> effects, List<(uint CmdId, uint Subtype, GameServer.Systems.Aptitude.ICommand? Cmd, string? Error)> cmds)
    {
        foreach (var c in cmds)
        {
            if (c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is ImpactApplyEffectCommandDef ie && effects.TryGetValue(ie.EffectId, out var se)
                && new[] { se.ApplyChain, se.DurationChain, se.UpdateChain }.Where(ch => ch != 0).SelectMany(ch => walker.LoadChainCommands(ch)).Any(x => (CommandType)x.Subtype == CommandType.SwitchWeapon))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Pass 9 rule "consumable-module": the consumable items of the owning ability; exactly one weapon module whose name contains the consumable's name.</summary>
    private static (uint Item, string Why)? ConsumableModule(uint ability, Dictionary<uint, List<uint>> itemsByAbility, List<(uint SdbId, string Name)> weaponModules)
    {
        if (ability == 0 || !itemsByAbility.TryGetValue(ability, out var items))
        {
            return null;
        }

        var found = new Dictionary<uint, string>();
        foreach (var item in items)
        {
            var name = AuditSdb.ItemName(item).Trim();
            if (name.Length < 4)
            {
                continue;
            }

            foreach (var m in weaponModules.Where(m => Norm(m.Name).Contains(Norm(name))))
            {
                found.TryAdd(m.SdbId, $"consumable {item} '{name}' ↔ weapon module {m.SdbId} '{m.Name}'");
            }
        }

        return found.Count == 1 ? (found.Keys.First(), found.Values.First()) : null;
    }

    private static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", string.Empty);

    [Fact]
    public void Reconstruct_TemporaryEquipment()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        var abilities = AuditSdb.SdbDict<AbilityData>("_abilityData");
        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var attrs = AuditSdb.Load<AttributeDefinition>("dbitems::AttributeDefinition").ToDictionary(a => a.Id, a => (a.Name ?? string.Empty).Trim());

        // weapons by normalized name, also without a trailing tier numeral ("Accord Chemical Sprayer I")
        var weapons = new Dictionary<string, List<uint>>();
        foreach (var r in roots.Values.Where(r => r.Type == 1))
        {
            var name = AuditSdb.Text(r.NameId).Trim();
            if (name.Length == 0 || name.StartsWith("PvP", StringComparison.OrdinalIgnoreCase) || name.StartsWith("NPC", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var key in new[] { Norm(name), Norm(Regex.Replace(name, @"\s+(I|II|III|IV|V)(\^Q)?$", string.Empty)) }.Distinct())
            {
                if (!weapons.TryGetValue(key, out var l))
                {
                    weapons[key] = l = [];
                }

                l.Add(r.SdbId);
            }
        }

        var abilityOfChain = new Dictionary<uint, (uint Ability, string Name)>();
        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            foreach (var ch in walker.WalkAbility(ad.Id, false, false).Chains)
            {
                abilityOfChain.TryAdd(ch, (ad.Id, AuditSdb.Text(ad.LocalizedNameId).Trim()));
            }
        }

        // pass 9: weapons by display name (including PvP / NPC ones) for the launcher-name rule
        var weaponNames = roots.Values.Where(r => r.Type == 1).Select(r => (r.SdbId, Name: AuditSdb.Text(r.NameId).Trim())).Where(w => w.Name.Length > 0).ToList();
        AptitudeReverseIndex? reverse = null;

        // pass 9: consumables by ability, and weapon modules (item type 11) by name, for the consumable-module rule
        var modules = AuditSdb.SdbDict<AbilityModule>("_abilityModule");
        var itemsByAbility = modules.Values.Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id)).GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => m.Id).ToList());
        var weaponModules = roots.Values.Where(r => r.Type == 11).Select(r => (r.SdbId, Name: AuditSdb.Text(r.NameId).Trim())).Where(w => w.Name.Length > 0).ToList();

        var result = new List<Entry>();
        var unresolved = new List<string>();
        var reviewed = new List<string>();
        var seen = new HashSet<uint>();
        foreach (var se in effects.Values.OrderBy(e => e.Id))
        {
            var effChains = new[] { se.ApplyChain, se.DurationChain, se.UpdateChain, se.RemoveChain }.Where(c => c != 0).ToList();
            var statNames = effChains.SelectMany(c => walker.LoadChainCommands(c))
                .Select(c => c.Cmd == null ? null : AptitudeGraphWalker.GetDef(c.Cmd) as LoadRegisterFromItemStatCommandDef)
                .Where(d => d != null && attrs.ContainsKey(d!.Stat))
                .Select(d => attrs[d!.Stat])
                .Distinct()
                .ToList();

            foreach (var ch in effChains)
            {
                var cmds = walker.LoadChainCommands(ch);
                for (int i = 0; i < cmds.Count; i++)
                {
                    if ((CommandType)cmds[i].Subtype != CommandType.TemporaryEquipment || !seen.Add(cmds[i].CmdId))
                    {
                        continue;
                    }

                    var switchDef = cmds.Select(c => c.Cmd == null ? null : AptitudeGraphWalker.GetDef(c.Cmd) as GameServer.StaticDB.Records.aptfs.SwitchWeaponCommandDef).FirstOrDefault(d => d != null);
                    string slot = switchDef?.TargetWeaponSlot == 3 ? "Secondary" : "Primary";
                    var owner = abilityOfChain.TryGetValue(ch, out var o) ? $"ability {o.Ability} '{o.Name}'" : "no ability";
                    int tempCount = cmds.Count(c => (CommandType)c.Subtype == CommandType.TemporaryEquipment);

                    // candidate names: every stat name with its last 1..2 words removed
                    var hits = new Dictionary<uint, string>();
                    foreach (var sn in statNames)
                    {
                        var words = sn.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        for (int drop = 1; drop <= 2 && drop < words.Length; drop++)
                        {
                            var prefix = string.Join(" ", words.Take(words.Length - drop));
                            if (weapons.TryGetValue(Norm(prefix), out var w) && w.Count >= 1)
                            {
                                foreach (var id in w)
                                {
                                    hits.TryAdd(id, $"stat '{sn}' ↔ weapon '{AuditSdb.ItemName(id)}'");
                                }
                            }
                        }
                    }

                    // several items share the name (tiers of the same weapon): take the lowest id
                    var byName = hits.Keys.GroupBy(id => Norm(Regex.Replace(AuditSdb.ItemName(id), @"\s+(I|II|III|IV|V)(\^Q)?$", string.Empty))).ToList();
                    string label = $"cmd {cmds[i].CmdId} (effect {se.Id}, {owner})";
                    // a named ability must agree with the weapon ("PvP Eruption Rifle" reuses the Chemical Sprayer duration stat)
                    bool nameConflict = false;
                    if (byName.Count == 1 && o.Name is { Length: > 0 } abilityName)
                    {
                        var generic = new HashSet<string> { "pvp", "accord", "arcfold", "ability", "the", "of" };
                        var aTokens = Regex.Split(abilityName.ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 2 && !generic.Contains(t)).ToHashSet();
                        var wTokens = Regex.Split(AuditSdb.ItemName(byName[0].Min()).ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 2 && !generic.Contains(t)).ToHashSet();
                        nameConflict = aTokens.Count > 0 && !aTokens.Overlaps(wTokens);
                    }

                    if (byName.Count == 1 && tempCount == 1 && !nameConflict)
                    {
                        uint item = byName[0].Min();
                        result.Add(new Entry { Id = cmds[i].CmdId, ItemId = item, Slot = slot, Rule = "stat-name", Evidence = $"{label}: {hits[item]}; slot {slot} (SwitchWeapon {switchDef?.TargetWeaponSlot})" });
                    }
                    else if (Reviewed.TryGetValue(cmds[i].CmdId, out var note))
                    {
                        reviewed.Add($"{label}: {note}");
                    }
                    else if (byName.Count == 0 && tempCount == 1 && switchDef == null && !EffectSwitchesWeapon(walker, effects, cmds)
                        && ConsumableModule(o.Ability, itemsByAbility, weaponModules) is { } cm)
                    {
                        // pass 9: a consumable whose effect has no weapon switch equips the weapon module named like it
                        // ("Storm Chamber" → "Basic Storm Chamber", whose module ability sets the weapon damage type)
                        result.Add(new Entry { Id = cmds[i].CmdId, ItemId = cm.Item, Slot = "WeaponModule", Rule = "consumable-module", Evidence = $"{label}: {cm.Why}; no SwitchWeapon → weapon module" });
                    }
                    else if (byName.Count == 0 && tempCount == 1 && LauncherWeapon(reverse ??= new AptitudeReverseIndex(), se.Id, weaponNames) is { } lw)
                    {
                        // pass 9: the content that applies the effect is named like exactly one weapon
                        // ("Glider Challenge GliderPAD Launch Method" ↔ "Glider Challenge AR")
                        result.Add(new Entry { Id = cmds[i].CmdId, ItemId = lw.Item, Slot = slot, Rule = "launcher-name", Evidence = $"{label}: {lw.Why}; slot {slot} (SwitchWeapon {switchDef?.TargetWeaponSlot})" });
                    }
                    else
                    {
                        unresolved.Add($"{label}: {byName.Count} weapon names from stats [{string.Join("; ", statNames.Take(6))}], {tempCount} TemporaryEquipment in the chain");
                    }
                }
            }
        }

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        File.WriteAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "temporary_equipment.json"),
            JsonSerializer.Serialize(result.OrderBy(e => e.Id), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));
        var sb = new StringBuilder($"# TemporaryEquipment reconstruction (generated)\n\nResolved {result.Count} of {seen.Count} TemporaryEquipment commands.\n\n## Resolved\n\n");
        foreach (var e in result.OrderBy(e => e.Id))
        {
            sb.Append($"- {e.Evidence} → item {e.ItemId}\n");
        }

        sb.Append("\n## Reviewed: no replacement weapon\n\n");
        foreach (var r in reviewed)
        {
            sb.Append($"- {r}\n");
        }

        sb.Append("\n## Unresolved\n\n");
        foreach (var u in unresolved)
        {
            sb.Append($"- {u}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "TEMPORARY_EQUIPMENT.md"), sb.ToString());
    }
}
