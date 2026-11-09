using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.apt;
using GameServer.Systems.Aptitude;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>Full aptitude graph dump of selected abilities (research aid). Output: research/audit/graphs/&lt;ability&gt;.txt</summary>
[Collection("StaticDB")]
public class AbilityGraphDumpTests
{
    public static readonly uint[] Abilities =
    [
        // frame skills that reach RegisterAbilityTrigger
        35448, 39597, 35527, 41867, 40722, 34967, 41874, 34957, 38129, 38386, 34671, 35453, 35618,
        // frame passives / specialties
        35348, 35446, 35465, 35501, 35509, 35566, 35582, 35585, 35613, 35621, 35630, 35684, 35861, 35864, 35879, 37169, 36268, 35556, 37857,
        // core
        4, 66, 30181, 24,
        // legendary combine
        39935,
        // rental activation consumables (items whose AbilityModule points at a missing ability)
        41647, 41648, 41649, 41650, 41651, 41655, 41656, 41657, 41658, 41659, 41660, 41661, 41662,
        // frame skills reaching RegisterTimedTrigger
        35521, 39462, 35343, 39405, 40487, 41758, 40451, 41725, 40358, 39553, 41893, 40813, 41504,
        // candidate triggered abilities (names say "Called on ...", "Activate", "Trigger")
        35475, 35482, 35579, 35611, 35614, 40920, 35623, 35862, 35865, 35878, 36999, 37000, 37104, 37105, 37170, 37171, 35685, 39825, 41208, 36964, 36239, 36931,
        // boost consumables and VIP (statusfx account unlocks)
        34900, 35746, 35749, 36919, 39174, 35782,
        // TemporaryEquipment frame skills
        127, 35565, 41747, 41874, 41566, 39595,
        // runtime-audit probes: NPC leap, Multi Turret (deployable 4359 spawn / constructed abilities), clones
        33967, 34629, 38926, 40979, 41890, 41891,
        // summon items (pass 6): Crusaders, Scarlet, Royal Brontodon Court, Strike Force One, General Honcho, Shield Drone, Supports, Parrot gadget
        38911, 38922, 39136, 38306, 40613, 41792, 42015, 41966, 41967, 41968, 39716, 39735,
        // ApplyPermanentEffect without a boost name (pass 6); candies (pass 7)
        41228, 41229, 41230, 40137, 40412, 40418, 40414, 35132,
        34887, 34888, 34890, 37301, 37302, 37303, 37304, 37623, 35480, 35722, 41227, 41226, 40411, 40137, 40421, 38065, 38917, 35085, 40929, 41851, 41969,
        // pass 7: Wintertide Log / Present deployables, Triage Drone, Call Down Tiki / Turret, Chosen polymorph consumables
        38919, 38920, 38914, 40659, 40658, 33980, 37600, 37983, 41965, 42005, 42006, 42007, 41986, 41962, 41984,
        // pass 8: DeployableSpawn frame skills (Deployable Shield, Crater, Quick Deploy Forcefield, Fungal Bloom, Tether Field)
        39406, 212, 34651, 40663, 40662, 35638, 40913, 38408, 42017, 41639, 40482, 39422, 35533, 36334, 31258, 31310, 40363, 39435,
        // round 6: Crashed LGV event (deployables 738/743/744 abilities; Damaged Courier Cycle calldown)
        34990, 34991, 35020, 35202,
        35027, 35207, 34503, 39913, 38143, 38002, 41641, 38386, 40518, 35215, 35212, 35213, 35214, 38134, 41947, 41949, 39847, 34920, 36580, 36581, 40053, 40056, 40066, 40067, 40068, 40069, 40070, 41481,
    ];

    [Fact]
    public void Dump_Selected_Ability_Graphs()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        var dir = Path.Combine(AuditSdb.OutDir, "graphs");
        Directory.CreateDirectory(dir);
        foreach (var id in Abilities)
        {
            var rep = walker.WalkAbility(id, followProjectiles: true, followDeployables: false);
            File.WriteAllText(Path.Combine(dir, $"{id}.txt"), Render(walker, effects, rep, id, null));
        }

        // research aid: effect-rooted dumps of the ids listed in _scratch/audit/probe_effects.txt
        var root = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir)!)!;
        var input = Path.Combine(root, "_scratch", "audit", "probe_effects.txt");
        if (File.Exists(input))
        {
            var all = new StringBuilder();
            foreach (var line in File.ReadAllLines(input))
            {
                if (uint.TryParse(line.Split(' ', 2)[0].Trim(), out var eid))
                {
                    all.Append(Render(walker, effects, walker.WalkEffect(eid), 0, eid)).AppendLine();
                }
            }

            Directory.CreateDirectory(Path.Combine(root, "_scratch", "audit"));
            File.WriteAllText(Path.Combine(root, "_scratch", "audit", "_effect_graphs.txt"), all.ToString());
        }
    }

    private static string Render(AptitudeGraphWalker walker, Dictionary<uint, StatusEffectData> effects, AptitudeGraphWalker.Report rep, uint id, uint? rootEffect)
    {
        {
            var role = new Dictionary<uint, string>();
            var ad = SDBInterface.GetAbilityData(id);
            if (ad != null)
            {
                role[ad.Chain] = $"ABILITY {id} ROOT";
            }

            foreach (var a in rep.Abilities)
            {
                var d = SDBInterface.GetAbilityData(a);
                if (d != null)
                {
                    role.TryAdd(d.Chain, $"ability {a} '{AuditSdb.AbilityName(a)}' ROOT");
                }
            }

            foreach (var e in rep.Effects)
            {
                if (!effects.TryGetValue(e, out var se))
                {
                    continue;
                }

                string n = AuditSdb.Text(se.NameId);
                if (se.ApplyChain != 0) role.TryAdd(se.ApplyChain, $"effect {e} '{n}' APPLY (maxStack {se.MaxStackCount})");
                if (se.DurationChain != 0) role.TryAdd(se.DurationChain, $"effect {e} '{n}' DURATION every {se.UpdateFrequency} ms");
                if (se.UpdateChain != 0) role.TryAdd(se.UpdateChain, $"effect {e} '{n}' UPDATE every {se.UpdateFrequency} ms");
                if (se.RemoveChain != 0) role.TryAdd(se.RemoveChain, $"effect {e} '{n}' REMOVE");
            }

            var sb = new StringBuilder();
            if (rootEffect is { } re)
            {
                sb.AppendLine($"# Effect {re} '{(effects.TryGetValue(re, out var rse) ? AuditSdb.Text(rse.NameId) : string.Empty)}'");
            }
            else
            {
                sb.AppendLine($"# Ability {id} '{AuditSdb.AbilityName(id)}'");
                sb.AppendLine(AuditSdb.Text(ad?.LocalizedDescriptionId ?? 0));
            }
            sb.AppendLine();
            foreach (var chain in rep.Chains.OrderBy(c => role.ContainsKey(c) ? 0 : 1).ThenBy(c => c))
            {
                sb.AppendLine($"## chain {chain} [{role.GetValueOrDefault(chain, "sub-chain")}]");
                foreach (var (cmdId, sub, cmd, err) in walker.LoadChainCommands(chain))
                {
                    var text = ChainContextDumpTests.Describe(cmd, sub);
                    if (cmd != null)
                    {
                        var def = AptitudeGraphWalker.GetDef(cmd);
                        if (def != null)
                        {
                            var stat = AptitudeGraphWalker.GetU(def, "Stat");
                            if (text.StartsWith("LoadRegisterFromItemStat") && stat != 0)
                            {
                                text += $"  // {SDBInterface.GetAttributeDefinition(stat)?.Name?.Trim()}";
                            }

                            var ab = AptitudeGraphWalker.GetU(def, "AbilityId");
                            if (ab != 0)
                            {
                                text += $"  // ability '{AuditSdb.AbilityName(ab)}'";
                            }
                        }
                    }

                    sb.AppendLine($"   {text}{(err != null ? "  !! " + err : string.Empty)}");
                }
            }

            return sb.ToString();
        }
    }
}
