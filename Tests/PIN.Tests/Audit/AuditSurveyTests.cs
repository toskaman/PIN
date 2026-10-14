using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.Data;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.StaticDB.Records.dbitems;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// Exploratory survey of the real SDB: player battleframes, how abilities/items attach to them, and item categories.
/// Output: research/audit/_survey_*.txt (raw, for the auditor to read).
/// </summary>
[Collection("StaticDB")]
public class AuditSurveyTests
{
    [Fact]
    public void Survey_Frames_And_Ability_Attachment()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var sb = new StringBuilder();
        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var modules = AuditSdb.SdbDict<AbilityModule>("_abilityModule");
        var frames = AuditSdb.SdbDict<Battleframe>("_battleframe");
        var agm = AuditSdb.Load<AbilityGroupModule>("dbcharacter::AbilityGroupModule");
        var agp = AuditSdb.Load<AbilityGroupPassive>("dbcharacter::AbilityGroupPassive");
        var bfs = AuditSdb.Load<BattleframeSlot>("dbitems::BattleframeSlot");
        var icr = AuditSdb.Load<ItemCertificateRequirements>("dbitems::ItemCertificateRequirements");
        var certs = AuditSdb.Load<Certificate>("dbitems::Certificate").ToDictionary(c => c.Id);

        sb.AppendLine($"RootItems={roots.Count} AbilityModules={modules.Count} Battleframes={frames.Count} AGM={agm.Length} AGP={agp.Length} BattleframeSlot={bfs.Length} ICR={icr.Length} Certs={certs.Count}");
        sb.AppendLine("Item type histogram: " + string.Join(", ", roots.Values.GroupBy(r => r.Type).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}")));

        sb.AppendLine();
        sb.AppendLine("== Player chassis (HardcodedCharacterData.TempCharCreateLoadouts) ==");
        foreach (var (createId, chassisId) in HardcodedCharacterData.TempCharCreateLoadouts)
        {
            var ri = SDBInterface.GetRootItem(chassisId);
            var bf = SDBInterface.GetBattleframe(chassisId);
            var reqs = icr.Where(x => x.ItemId == chassisId).Select(x => $"{x.RequiredCertificate}:{AuditSdb.Text(certs.GetValueOrDefault(x.RequiredCertificate)?.LocalizedNameId ?? 0)}");
            sb.AppendLine($"create={createId} chassis={chassisId} '{AuditSdb.ItemName(chassisId)}' type={ri?.Type} subtype={ri?.ItemSubtype} classCert={ri?.ClassCertId}('{AuditSdb.Text(certs.GetValueOrDefault(ri?.ClassCertId ?? 0)?.LocalizedNameId ?? 0)}') archtype={bf?.Archtype} abilityGroup={bf?.AbilityGroupId} coreGroup={bf?.CoreAbilityGroupId} pvpItem={bf?.PvpFrameItemId} reqCerts=[{string.Join(",", reqs)}]");
            if (bf != null)
            {
                foreach (var g in new[] { bf.AbilityGroupId, bf.CoreAbilityGroupId }.Where(g => g != 0).Distinct())
                {
                    var mods = agm.Where(x => x.Groupid == g).Select(x => $"{x.Abilityid}('{AuditSdb.AbilityName(x.Abilityid)}'/item:'{(roots.ContainsKey(x.Abilityid) ? AuditSdb.ItemName(x.Abilityid) : "-")}')");
                    var pas = agp.Where(x => x.Groupid == g).Select(x => $"{x.Abilityid}('{AuditSdb.AbilityName(x.Abilityid)}'/item:'{(roots.ContainsKey(x.Abilityid) ? AuditSdb.ItemName(x.Abilityid) : "-")}')");
                    sb.AppendLine($"    group {g}: modules=[{string.Join(", ", mods)}]");
                    sb.AppendLine($"    group {g}: passives=[{string.Join(", ", pas)}]");
                }
            }

            foreach (var s in bfs.Where(x => x.BattleframeId == chassisId))
            {
                var am = modules.GetValueOrDefault(s.DefaultAbility);
                sb.AppendLine($"    slot default ability item {s.DefaultAbility} '{AuditSdb.ItemName(s.DefaultAbility)}' -> ability {am?.AbilityChainId} '{AuditSdb.AbilityName(am?.AbilityChainId ?? 0)}' moduleType={am?.ModuleType}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("== Ability module items by ClassCertId ==");
        foreach (var g in modules.Values.GroupBy(m => roots.GetValueOrDefault(m.Id)?.ClassCertId ?? 0).OrderBy(g => g.Key))
        {
            sb.AppendLine($"classCert {g.Key} '{AuditSdb.Text(certs.GetValueOrDefault(g.Key)?.LocalizedNameId ?? 0)}': {g.Count()} modules; moduleTypes={string.Join(",", g.GroupBy(m => m.ModuleType).Select(x => $"{x.Key}x{x.Count()}"))}");
        }

        sb.AppendLine();
        sb.AppendLine("== Ability module items (all) ==");
        foreach (var m in modules.Values.OrderBy(m => m.Id))
        {
            var ri = roots.GetValueOrDefault(m.Id);
            var reqs = icr.Where(x => x.ItemId == m.Id).Select(x => x.RequiredCertificate);
            sb.AppendLine($"{m.Id}\t'{AuditSdb.ItemName(m.Id)}'\ttype={ri?.Type}\tsub={ri?.ItemSubtype}\tcc={ri?.ClassCertId}\tlvl={ri?.Level}\tq={ri?.Quality}\tappr={ri?.ApprovalState}\tmt={m.ModuleType}\tui={m.UiCategory}\tab={m.AbilityChainId}\t'{AuditSdb.AbilityName(m.AbilityChainId)}'\tpve={m.ActivatableInPve}\treq=[{string.Join(",", reqs)}]");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_survey_frames.txt"), sb.ToString());
    }
}
