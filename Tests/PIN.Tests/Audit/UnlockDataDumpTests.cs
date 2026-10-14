using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>AUDIT: dumps the SDB tables needed to resolve what the Unlock* / GrantOwnerItem commands grant.</summary>
[Collection("StaticDB")]
public class UnlockDataDumpTests
{
    private static string Clean(string s) => (s ?? string.Empty).Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    [Fact]
    public void Dump_Items_And_Certificates()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var sb = new StringBuilder("sdbId\ttype\tsubtype\tclassCert\tlevel\tname\tdescription\n");
        foreach (var r in roots.Values.OrderBy(r => r.SdbId))
        {
            sb.Append(r.SdbId).Append('\t').Append(r.Type).Append('\t').Append(r.ItemSubtype).Append('\t').Append(r.ClassCertId).Append('\t')
              .Append(r.Level).Append('\t').Append(Clean(AuditSdb.Text(r.NameId))).Append('\t').Append(Clean(AuditSdb.Text(r.DescriptionId))).Append('\n');
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_items.tsv"), sb.ToString());

        var types = AuditSdb.Load<CertificateType>("dbitems::CertificateType").ToDictionary(t => t.Id, t => t.Name);
        var certs = AuditSdb.Load<Certificate>("dbitems::Certificate");
        var outCerts = AuditSdb.Load<Blueprint_OutputCert>("dbitems::Blueprint_OutputCert").ToLookup(b => (uint)b.CertificateId, b => b.BlueprintId);
        var reqs = AuditSdb.Load<ItemCertificateRequirements>("dbitems::ItemCertificateRequirements").ToLookup(r => (uint)r.RequiredCertificate, r => r.ItemId);
        sb = new StringBuilder("certId\ttype\tname\tdescription\tblueprintsOutput\titemsRequiring\n");
        foreach (var c in certs.OrderBy(c => c.Id))
        {
            sb.Append(c.Id).Append('\t').Append(types.GetValueOrDefault(c.CertType)?.Trim('\0') ?? c.CertType.ToString()).Append('\t')
              .Append(Clean(AuditSdb.Text(c.LocalizedNameId))).Append('\t').Append(Clean(AuditSdb.Text(c.LocalizedDescription))).Append('\t')
              .Append(string.Join(",", outCerts[c.Id].Take(8))).Append('\t').Append(string.Join(",", reqs[c.Id].Take(8))).Append('\n');
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_certificates.tsv"), sb.ToString());

        sb = new StringBuilder("table\tid\tname\textra\n");
        foreach (var h in AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.HeadAccessory>("dbcharacter::HeadAccessory"))
        {
            sb.Append($"head_accessory\t{h.HaId}\t{Clean(AuditSdb.Text(h.LocNameId))}\tsex={h.Sex?.Trim('\0')} slot={h.SlotId} default={h.UnlockedByDefault}\n");
        }

        foreach (var p in AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.CziPattern>("dbvisualrecords::CziPattern"))
        {
            sb.Append($"czi_pattern\t{p.Id}\t{Clean(AuditSdb.Text(p.NameId))}\tstyle={p.Style} type={p.TypeFlags}\n");
        }

        foreach (var g in AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.OrnamentsMapGroups>("dbvisualrecords::OrnamentsMapGroups"))
        {
            sb.Append($"ornament_group\t{g.Id}\t{Clean(AuditSdb.Text(g.LocalizedNameId))}\tusage={g.Usage} loc={g.LocalizedNameId} flags={g.DisplayFlags}\n");
        }

        foreach (var m in AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.OrnamentsMap>("dbvisualrecords::OrnamentsMap"))
        {
            sb.Append($"ornament_map\t{m.OrnamentRecordId}\tgroup={m.GroupId}\tvisrec={m.VisualRecordId} sex={m.SexFlags} race={m.RaceFlags} type={m.VisualsGroupType}\n");
        }

        foreach (var t in AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.TattooDecal>("dbvisualrecords::TattooDecal"))
        {
            sb.Append($"tattoo_decal\t{t.Id}\t{Clean(AuditSdb.Text(t.LocalizedNameId))}\ttype={t.TypeFlags}\n");
        }

        foreach (var o in AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.OverlayRecord>("dbvisualrecords::OverlayRecord"))
        {
            sb.Append($"overlay\t{o.Id}\t{Clean(AuditSdb.Text(o.LocalizedNameId))}\t\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_visual_names.tsv"), sb.ToString());

        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_item_cert_requirements.tsv"),
            AuditSdb.Load<ItemCertificateRequirements>("dbitems::ItemCertificateRequirements").Select(r => $"{r.ItemId}\t{r.RequiredCertificate}"));

        // emotes (UnlockContent "Emote Unlock: X" evidence) and the unlock types the retail chains check
        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_emotes.tsv"),
            AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.EmoteRecord>("dbcharacter::EmoteRecord").OrderBy(e => e.Id).Select(e => $"{e.Id}\t{e.Name}\t{e.AnimationName}\tflags={e.Flags}\tstatusfx={e.Statuseffect}"));
        // account "statusfx" unlocks seen in retail data: VIP 5262 (2015 web store), daily-reward boosts 6917/7479/6878 (2016 capture)
        var walker = new AptitudeGraphWalker();
        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_statusfx_probe.txt"), new uint[] { 5262, 6917, 7479, 6878 }.Select(id =>
        {
            var se = GameServer.StaticDB.SDBInterface.GetStatusEffectData(id);
            if (se == null)
            {
                return $"{id}: missing";
            }

            var chains = new[] { ("APPLY", se.ApplyChain), ("DURATION", se.DurationChain), ("UPDATE", se.UpdateChain), ("REMOVE", se.RemoveChain) }.Where(c => c.Item2 != 0)
                .Select(c => $"{c.Item1}: " + string.Join(" ; ", walker.LoadChainCommands(c.Item2).Select(x => ChainContextDumpTests.Describe(x.Cmd, x.Subtype))));
            return $"{id} '{AuditSdb.Text(se.NameId).Trim()}' tooltip='{AuditSdb.Text(se.TooltipId).Trim()}' hidden={se.Hidden} ui={se.ExposeToUi}\n  " + string.Join("\n  ", chains);
        }));
        // which aptitude stat each boost consumable modifies (names the stats of the statusfx effects above)
        File.AppendAllLines(Path.Combine(AuditSdb.OutDir, "_statusfx_probe.txt"), new uint[] { 34900, 35746, 35749, 36548, 36549, 36550, 35132, 39174, 35782 }.Select(ab =>
        {
            var r = walker.WalkAbility(ab);
            var mods = r.Chains.SelectMany(c => walker.LoadChainCommands(c)).Where(c => (GameServer.Systems.Aptitude.CommandType)c.Subtype == GameServer.Systems.Aptitude.CommandType.StatModifier).Select(c => ChainContextDumpTests.Describe(c.Cmd, c.Subtype));
            return $"ability {ab} '{AuditSdb.AbilityName(ab)}': effects [{string.Join(",", r.Effects)}] {string.Join(" ; ", mods)}";
        }));
        // every status effect whose APPLY chain is only StatModifiers on the gain stats (candidate account boosts)
        var gainStats = Enumerable.Range(28, 30).Select(i => (ushort)i).Where(i => i != 50).ToHashSet(); // pass 7: every stat 28–57 (Gravity 50 excluded)
        var gainLines = new List<string>();
        foreach (var se in AuditSdb.SdbDict<GameServer.StaticDB.Records.apt.StatusEffectData>("_statusEffectData").Values.OrderBy(s => s.Id))
        {
            if (se.ApplyChain == 0)
            {
                continue;
            }

            var cmds = walker.LoadChainCommands(se.ApplyChain);
            var mods = cmds.Where(c => c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is GameServer.StaticDB.Records.aptfs.StatModifierCommandDef).Select(c => (GameServer.StaticDB.Records.aptfs.StatModifierCommandDef)AptitudeGraphWalker.GetDef(c.Cmd!)!).ToList();
            if (mods.Count > 0 && mods.All(m => gainStats.Contains(m.Stat)))
            {
                gainLines.Add($"{se.Id}\t{AuditSdb.Text(se.NameId).Trim()}\t{string.Join(" ", mods.Select(m => $"stat{m.Stat}x{m.Value}op{m.Op}"))}\tdur={(se.DurationChain != 0)}\tcmds={cmds.Count}\ttooltip={AuditSdb.Text(se.TooltipId).Trim().Replace('\n', ' ')}");
            }
        }

        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_gain_stat_effects.tsv"), gainLines);

        // damage responses (TookHit.Unk2 candidate: retail values 0/2/5/7/25)
        var dr = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.DamageResponse>("dbcharacter::DamageResponse").OrderBy(d => d.Id).Select(d => $"response\t{d.Id}\t{d.Name?.Trim()}\t{d.DefaultMultiplier}");
        var drt = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.DamageResponseDamageType>("dbcharacter::DamageResponseDamageType").OrderBy(d => d.Damageresponse).ThenBy(d => d.Damagetype).Select(d => $"response_type\t{d.Damageresponse}\t{d.Damagetype}\t{d.Multiplier}");
        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_damage_responses.tsv"), dr.Concat(drt));
        File.WriteAllLines(Path.Combine(AuditSdb.OutDir, "_require_unlock_types.tsv"),
            AuditSdb.Load<GameServer.StaticDB.Records.aptfs.RequireHasUnlockCommandDef>("aptfs::RequireHasUnlockCommandDef").Select(r => $"{r.Id}\t{r.UnlockType?.Trim()}\t{r.UnlockId}\tnegate={r.Negate}"));
    }
}
