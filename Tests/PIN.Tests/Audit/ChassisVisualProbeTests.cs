using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.StaticDB.Records.dbitems;
using GameServer.StaticDB.Records.dbvisualrecords;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 8 research aid: for the chassis of candidate NPCs (Shield Drone, Supports, Call Down Turret), prints the
/// battleframe row, ability groups, visual records and mesh assets, and every other chassis / deployable / monster that
/// shares the same visual record or mesh. Output: research/audit/_chassis_visual_probe.txt
/// </summary>
[Collection("StaticDB")]
public class ChassisVisualProbeTests
{
    public static readonly uint[] Chassis = [141899, 142150, 139843, 86537, 118832, 75661, 121443, 85732, 33976, 141871, 143851, 143873, 143896, 143901, 143862, 124831, 122611];

    private static T[] TryLoad<T>(string table)
        where T : class, new()
    {
        try
        {
            return AuditSdb.Load<T>(table);
        }
        catch (Exception)
        {
            return [];
        }
    }

    [Fact]
    public void Probe_Chassis_Visuals()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var frames = TryLoad<Battleframe>("dbitems::Battleframe").GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First());
        var bfv = TryLoad<BattleframeVisuals>("dbitems::BattleframeVisuals");
        var lods = TryLoad<VisualRecordLod>("dbvisualrecords::VisualRecordLod");
        var groupModules = TryLoad<AbilityGroupModule>("dbcharacter::AbilityGroupModule");
        var groupPassives = TryLoad<AbilityGroupPassive>("dbcharacter::AbilityGroupPassive");
        var deployables = TryLoad<Deployable>("dbcharacter::Deployable");
        var monsters = TryLoad<Monster>("dbcharacter::Monster");
        var sb = new StringBuilder($"# Chassis visual probe (generated)\n\nframes {frames.Count}, visuals {bfv.Length}, lods {lods.Length}, group modules {groupModules.Length}, deployables {deployables.Length}\n\n");

        var visByGroup = bfv.GroupBy(v => v.VisualGroup).ToDictionary(g => g.Key, g => g.Select(v => v.VisualrecId).Distinct().ToList());
        var meshByVis = lods.GroupBy(l => l.VisualRecordId).ToDictionary(g => g.Key, g => g.Select(l => l.MeshAssetId).Distinct().ToList());
        List<uint> VisOfFrame(uint chassis) => frames.TryGetValue(chassis, out var f) ? visByGroup.GetValueOrDefault(f.VisualGroup) ?? [] : [];
        var frameByVis = new Dictionary<uint, List<uint>>();
        foreach (var f in frames.Values)
        {
            foreach (var v in visByGroup.GetValueOrDefault(f.VisualGroup) ?? [])
            {
                if (!frameByVis.TryGetValue(v, out var l))
                {
                    frameByVis[v] = l = [];
                }

                l.Add(f.Id);
            }
        }

        var byMesh = new Dictionary<uint, List<string>>();
        void AddMesh(uint vis, string who)
        {
            foreach (var m in meshByVis.GetValueOrDefault(vis) ?? [])
            {
                if (!byMesh.TryGetValue(m, out var l))
                {
                    byMesh[m] = l = [];
                }

                l.Add(who);
            }
        }

        foreach (var (v, fl) in frameByVis)
        {
            foreach (var f in fl)
            {
                AddMesh(v, $"chassis {f} '{AuditSdb.ItemName(f)}'");
            }
        }

        foreach (var d in deployables)
        {
            AddMesh(d.Visualrec, $"deployable {d.Id} '{AuditSdb.Text(d.LocalizedNameId)}'");
            foreach (var v in visByGroup.GetValueOrDefault(d.Visualgroup) ?? [])
            {
                AddMesh(v, $"deployable {d.Id} '{AuditSdb.Text(d.LocalizedNameId)}' (group)");
            }
        }

        foreach (var c in Chassis)
        {
            sb.Append($"## chassis {c} '{AuditSdb.ItemName(c)}' — {AuditSdb.Text(GameServer.StaticDB.SDBInterface.GetRootItem(c)?.DescriptionId ?? 0)}\n");
            if (frames.TryGetValue(c, out var f))
            {
                sb.Append($"   frame: health {f.BaseHealth}, shields {f.BaseShields}, radius {f.BodyRadius}, height {f.BodyHeight}, pose {f.PosetypeId}, damageResponse {f.DamageResponse}, archtype {f.Archtype}, abilityGroup {f.AbilityGroupId}, coreGroup {f.CoreAbilityGroupId}, visualGroup {f.VisualGroup}, speed {f.NormalSpeed}/{f.FastSpeed}\n");
                foreach (var g in new[] { f.AbilityGroupId, f.CoreAbilityGroupId }.Where(g => g != 0).Distinct())
                {
                    var ab = groupModules.Where(x => x.Groupid == g).Select(x => $"{x.Abilityid} '{AuditSdb.AbilityName(x.Abilityid)}'")
                        .Concat(groupPassives.Where(x => x.Groupid == g).Select(x => $"passive {x.Abilityid} '{AuditSdb.AbilityName(x.Abilityid)}'"));
                    sb.Append($"   group {g}: {string.Join("; ", ab)}\n");
                }
            }

            sb.Append($"   worn by: {string.Join("; ", monsters.Where(m => m.ChassisId == c).Select(m => $"{m.Id} '{AuditSdb.Text(m.LocalizedNameId)}' f{m.FactionId}"))}\n");
            foreach (var v in VisOfFrame(c))
            {
                var meshes = meshByVis.GetValueOrDefault(v) ?? [];
                sb.Append($"   visualrec {v}: meshes [{string.Join(", ", meshes)}]; same visualrec: {string.Join("; ", (frameByVis.GetValueOrDefault(v) ?? []).Where(x => x != c).Select(x => $"chassis {x} '{AuditSdb.ItemName(x)}'"))}\n");
                foreach (var m in meshes)
                {
                    sb.Append($"      mesh {m} shared by: {string.Join("; ", (byMesh.GetValueOrDefault(m) ?? []).Distinct().Where(w => !w.StartsWith($"chassis {c} ")).Take(25))}\n");
                }
            }

            sb.Append('\n');
        }

        sb.Append("## Deployables 2303 / 2439 (Call Down Turret spawn abilities) and their neighbours\n\n");
        foreach (var d in deployables.Where(d => d.Id is >= 2298 and <= 2310 || d.Id is >= 2435 and <= 2445).OrderBy(d => d.Id))
        {
            sb.Append($"- {d.Id} '{AuditSdb.Text(d.LocalizedNameId)}': " + string.Join(", ", typeof(Deployable).GetProperties().Select(p => (p.Name, V: p.GetValue(d))).Where(x => x.V is not null && x.V.ToString() is not ("0" or "" or "False")).Select(x => $"{x.Name}={x.V}")) + "\n");
        }

        sb.Append("## Localized text around the drone monsters (917007 = 3141, 947000 = 3197) and the Shield Drone item (1085290)\n\n");
        foreach (var (lo, hi) in new[] { (916990u, 917020u), (946985u, 947015u), (1085280u, 1085300u), (1055960u, 1055980u) })
        {
            for (uint id = lo; id <= hi; id++)
            {
                var txt = AuditSdb.Text(id);
                if (txt.Length > 0)
                {
                    sb.Append($"- {id}: {txt.Replace("\n", " ").Substring(0, Math.Min(160, txt.Length))}\n");
                }
            }
        }

        sb.Append('\n');
        sb.Append("## DamageType\n\n");
        foreach (var dt in TryLoad<DamageType>("dbcharacter::DamageType").OrderBy(d => d.Id))
        {
            sb.Append($"- {dt.Id}: {string.Join(", ", typeof(DamageType).GetProperties().Select(p => $"{p.Name}={p.GetValue(dt)}"))}\n");
        }

        sb.Append('\n');
        sb.Append("## DamageResponse\n\n");
        var drTypes = TryLoad<DamageResponseDamageType>("dbcharacter::DamageResponseDamageType");
        foreach (var dr in TryLoad<DamageResponse>("dbcharacter::DamageResponse").OrderBy(d => d.Id))
        {
            sb.Append($"- {dr.Id} '{dr.Name}' default ×{dr.DefaultMultiplier}: {string.Join(", ", drTypes.Where(t => t.Damageresponse == dr.Id).Select(t => $"type {t.Damagetype} ×{t.Multiplier}"))}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_chassis_visual_probe.txt"), sb.ToString());

        // pass 8 research aid: every deployable with its abilities (name) — research/audit/_deployables.tsv
        var tsv = new StringBuilder("id\tname\tfaction\tfunction\tcategory\tturret\thp\tvisualrec\tspawn\tconstructed\tpoweredOn\tpoweredOff\tdeath\thit\tinteract\tinteractCompleted\n");
        string A(uint a) => a == 0 ? string.Empty : $"{a} {AuditSdb.AbilityName(a)}";
        foreach (var d in deployables.OrderBy(d => d.Id))
        {
            tsv.Append($"{d.Id}\t{AuditSdb.Text(d.LocalizedNameId)}\t{d.DefaultFaction}\t{d.Function}\t{d.DeployableCategory}\t{d.TurretType}\t{d.StartHitpoints}\t{d.Visualrec}\t{A(d.SpawnAbilityid)}\t{A(d.ConstructedAbilityid)}\t{A(d.PoweredOnAbility)}\t{A(d.PoweredOffAbility)}\t{A(d.DeathAbilityid)}\t{A(d.HitAbilityid)}\t{A(d.InteractAbilityid)}\t{A(d.InteractCompletedAbilityid)}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_deployables.tsv"), tsv.ToString());
    }
}
