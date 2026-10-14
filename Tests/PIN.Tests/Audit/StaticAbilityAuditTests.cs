using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.Data;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbitems;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Audit;

/// <summary>
/// Static audit: every ability reachable from player battleframes and from in-scope items
/// (consumables, calldowns/deployables, weapons, modules/perks; thumpers excluded) is walked through the
/// real server Factory. Produces research/audit/STATIC_AUDIT.md and research/audit/static_audit.tsv.
/// </summary>
[Collection("StaticDB")]
public class StaticAbilityAuditTests
{
    public static readonly uint[] PlayerChassis = HardcodedCharacterData.TempCharCreateLoadouts
        .Where(kv => kv.Key is not (246 or 247))
        .Select(kv => kv.Value)
        .ToArray();

    // Abilities every frame runs (Battleframe.CoreAbilityGroupId 32 + Engineer group 30).
    public static readonly uint[] CoreFrameAbilities = [66, 4, 30181, 24];

    private readonly ITestOutputHelper _out;

    public StaticAbilityAuditTests(ITestOutputHelper output) => _out = output;

    public sealed class Entry
    {
        public uint AbilityId;
        public string Category = string.Empty;
        public string Source = string.Empty;
        public HashSet<uint> Items = new();
        public string ExampleItem = string.Empty;
        public AptitudeGraphWalker.Report? Report;
        public bool Thumper;
    }

    public static Dictionary<(string, uint), Entry> CollectScope()
    {
        _ = AuditSdb.Raw;
        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var modules = AuditSdb.SdbDict<AbilityModule>("_abilityModule");
        var bfs = AuditSdb.Load<BattleframeSlot>("dbitems::BattleframeSlot");
        var itemModules = AuditSdb.SdbDict<ItemModule>("_itemModules");
        var weapons = AuditSdb.SdbDict<Weapons>("_weapons");
        var scope = new Dictionary<(string, uint), Entry>();

        void Add(string cat, uint ability, uint item, string source)
        {
            if (ability == 0)
            {
                return;
            }

            if (!scope.TryGetValue((cat, ability), out var e))
            {
                e = new Entry { AbilityId = ability, Category = cat, Source = source, ExampleItem = item != 0 ? $"{item} {AuditSdb.ItemName(item)}" : source };
                scope[(cat, ability)] = e;
            }

            if (item != 0)
            {
                e.Items.Add(item);
            }
        }

        foreach (var a in CoreFrameAbilities)
        {
            Add("frame-core", a, 0, "Battleframe core ability group");
        }

        foreach (var chassis in PlayerChassis)
        {
            foreach (var s in bfs.Where(x => x.BattleframeId == chassis && x.DefaultAbility != 0))
            {
                Add("frame-default", modules.GetValueOrDefault(s.DefaultAbility)?.AbilityChainId ?? 0, s.DefaultAbility, $"BattleframeSlot of {AuditSdb.ItemName(chassis)}");
            }
        }

        foreach (var m in modules.Values)
        {
            var ri = roots.GetValueOrDefault(m.Id);
            if (ri == null)
            {
                continue;
            }

            string? cat = null;
            if (ri.Type == 4 && ri.ClassCertId is >= 732 and <= 749)
            {
                cat = $"frame:{ri.ClassCertId}";
            }
            else if (ri.Type == 4)
            {
                cat = "ability-module-generic";
            }
            else if (ri.Type == 7)
            {
                cat = "consumable";
            }
            else if (ri.Type == 9)
            {
                cat = "powerup";
            }
            else if (ri.Type == 10)
            {
                cat = "frame-module";
            }
            else if (ri.Type == 19)
            {
                cat = "perk";
            }
            else if (ri.Type == 21)
            {
                cat = "item-module";
            }
            else
            {
                cat = $"abilitymodule-type{ri.Type}";
            }

            Add(cat, m.AbilityChainId, m.Id, "dbitems::AbilityModule");
        }

        foreach (var im in itemModules.Values)
        {
            Add("item-module", im.ModuleAbilityId, im.Id, "dbitems::ItemModule.ModuleAbilityId");
            Add("item-module", im.ActionAbilityId, im.Id, "dbitems::ItemModule.ActionAbilityId");
        }

        foreach (var ri in roots.Values.Where(r => r.Type == 1))
        {
            var w = weapons.GetValueOrDefault(ri.SdbId);
            if (w == null)
            {
                continue;
            }

            WeaponInfoResultSafe(ri.SdbId, out var abilities, out var ammoAbilities);
            foreach (var a in abilities)
            {
                Add("weapon", a, ri.SdbId, "WeaponTemplates ability");
            }

            foreach (var a in ammoAbilities)
            {
                Add("weapon-ammo", a, ri.SdbId, "Ammo impact/touch/airburst/period ability");
            }
        }

        return scope;
    }

    private static void WeaponInfoResultSafe(uint weaponSdbId, out List<uint> abilities, out List<uint> ammoAbilities)
    {
        abilities = new();
        ammoAbilities = new();
        try
        {
            var info = SDBUtils.GetDetailedWeaponInfo(weaponSdbId);
            foreach (var t in new[] { info?.Main, info?.Alt })
            {
                if (t == null)
                {
                    continue;
                }

                abilities.AddRange(new uint[] { t.AttackAbility, t.BurstAbility, t.MeleeAbility, t.ReloadAbility, t.OverchargeAbility, t.EmptyAbility }.Where(x => x != 0));
                var ammo = SDBInterface.GetAmmo(t.AmmoId);
                if (ammo != null)
                {
                    ammoAbilities.AddRange(new[] { ammo.AbilityId, ammo.TouchAbilityId, ammo.AirburstAbilityId, ammo.PeriodAbilityId }.Where(x => x != 0));
                }
            }
        }
        catch
        {
            // reported elsewhere
        }
    }

    [Fact]
    public void Static_Audit_All_InScope_Abilities()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var scope = CollectScope();
        var walker = new AptitudeGraphWalker();
        foreach (var e in scope.Values)
        {
            e.Report = walker.WalkAbility(e.AbilityId);
            e.Thumper = e.Report.Placeholders.ContainsKey("ResourceNodeBeaconCalldown") || e.Report.Implemented.ContainsKey("ResourceNodeBeaconCalldown");
        }

        var live = scope.Values.Where(e => !e.Thumper).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("# Static ability/item audit (generated)");
        sb.AppendLine();
        sb.AppendLine($"Generated by `StaticAbilityAuditTests` against the retail clientdb.sd2. Thumper abilities excluded ({scope.Values.Count(e => e.Thumper)}).");
        sb.AppendLine();
        sb.AppendLine("| Category | Abilities | Items | Clean | With placeholder cmds | With load errors |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var g in live.GroupBy(e => e.Category).OrderBy(g => g.Key))
        {
            sb.AppendLine($"| {g.Key} | {g.Count()} | {g.SelectMany(e => e.Items).Distinct().Count()} | {g.Count(e => e.Report!.IsClean)} | {g.Count(e => e.Report!.Placeholders.Count > 0)} | {g.Count(e => e.Report!.Errors.Count > 0)} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Unimplemented (placeholder) server command types, by number of in-scope abilities affected");
        sb.AppendLine();
        sb.AppendLine("| Command type | Abilities affected | of which frame abilities | Instances |");
        sb.AppendLine("|---|---|---|---|");
        var ph = live.SelectMany(e => e.Report!.Placeholders.Select(p => (e, p.Key, p.Value))).GroupBy(x => x.Key).OrderByDescending(g => g.Select(x => x.e.AbilityId).Distinct().Count());
        foreach (var g in ph)
        {
            sb.AppendLine($"| {g.Key} | {g.Select(x => x.e.AbilityId).Distinct().Count()} | {g.Where(x => x.e.Category.StartsWith("frame")).Select(x => x.e.AbilityId).Distinct().Count()} | {g.Sum(x => x.Value)} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Load errors (grouped)");
        sb.AppendLine();
        var errs = live.SelectMany(e => e.Report!.Errors.Select(er => (e, er))).GroupBy(x => System.Text.RegularExpressions.Regex.Replace(x.er, @"\d+", "#")).OrderByDescending(g => g.Count());
        foreach (var g in errs)
        {
            sb.AppendLine($"- **{g.Count()}x** `{g.Key}` e.g. `{g.First().er}` (ability {g.First().e.AbilityId})");
        }

        sb.AppendLine();
        sb.AppendLine("## Implemented command types used (by abilities)");
        sb.AppendLine();
        foreach (var g in live.SelectMany(e => e.Report!.Implemented.Keys.Select(k => (e, k))).GroupBy(x => x.k).OrderByDescending(g => g.Count()))
        {
            sb.Append($"{g.Key}={g.Select(x => x.e.AbilityId).Distinct().Count()}, ");
        }

        sb.AppendLine();
        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "STATIC_AUDIT.md"), sb.ToString());

        static string Tsv(string? value) => (value ?? string.Empty)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

        var tsv = new StringBuilder();
        tsv.AppendLine("category\tability\tname\titems\texample_item\tclean\tplaceholders\terrors\tchains\teffects\tammo_abilities\tdeployables");
        foreach (var e in scope.Values.OrderBy(e => e.Category).ThenBy(e => e.AbilityId))
        {
            var r = e.Report!;
            tsv.AppendLine($"{Tsv(e.Thumper ? "THUMPER-excluded" : e.Category)}\t{e.AbilityId}\t{Tsv(AuditSdb.AbilityName(e.AbilityId))}\t{e.Items.Count}\t{Tsv(e.ExampleItem)}\t{r.IsClean}\t{Tsv(string.Join(",", r.Placeholders.Select(p => $"{p.Key}x{p.Value}")))}\t{Tsv(string.Join(" | ", r.Errors.Take(5)))}\t{r.Chains.Count}\t{r.Effects.Count}\t{string.Join(",", r.AmmoAbilities)}\t{string.Join(",", r.Deployables)}");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "static_audit.tsv"), tsv.ToString());
        _out.WriteLine(sb.ToString());
    }
}
