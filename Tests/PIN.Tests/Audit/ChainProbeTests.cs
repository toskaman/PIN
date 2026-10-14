using System.IO;
using System.Linq;
using System.Text;
using GameServer.StaticDB.Records.apt;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>Research aid: prints the chain holding each probed command id and the abilities / deployables that reach it.
/// Output: research/audit/_chain_probe.txt</summary>
[Collection("StaticDB")]
public class ChainProbeTests
{
    public static readonly uint[] Commands = [1634356, 1634352, 1101223, 1068947, 963192, 1109446, 833553, 674065, 674069, 674075, 674104, 674110, 360220, 403883, 629428, 1369494, 1563620, 1336389, 1336402, 1564479, 1614480, 1614496, 1614522, 1317811, 171357, 724112, 1629107, 1614217, 1217337, 1218396, 1219381, 1233526, 1235987, 1371273, 1372404, 1379967, 1491869, 1491951, 1536530, 1544260, 1575160];

    /// <summary>Monsters whose full dbcharacter::Monster row is printed.</summary>
    public static readonly uint[] Monsters = [2046, 2135, 2137, 2132, 2133, 2935, 2936, 2955, 2956, 2269, 2275, 2874, 1898, 2301, 2302, 3220, 3219, 3230, 3197, 3187, 2725, 1764];

    /// <summary>Commands whose DeployableType is one of these are probed too (who deploys a deployable).</summary>
    public static readonly uint[] DeployableTypes = [2303, 2439];

    /// <summary>Every command of these types is probed too.</summary>
    public static readonly GameServer.Systems.Aptitude.CommandType[] Types = [GameServer.Systems.Aptitude.CommandType.RegisterEffectTagTrigger];

    [Fact]
    public void Probe_Command_Chains()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var abilities = AuditSdb.SdbDict<AbilityData>("_abilityData");
        var deployables = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.Deployable>("dbcharacter::Deployable");
        var want = Commands.ToHashSet();
        var sb = new StringBuilder();
        var found = new System.Collections.Generic.Dictionary<uint, (uint Chain, System.Collections.Generic.List<string> By)>();
        void Scan(uint ability, string by)
        {
            foreach (var ch in walker.WalkAbility(ability, true, false).Chains)
            {
                var cmds = walker.LoadChainCommands(ch);
                foreach (var c in cmds.Where(c => want.Contains(c.CmdId) || Types.Contains((GameServer.Systems.Aptitude.CommandType)c.Subtype)
                    || (c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is { } dd && DeployableTypes.Contains(AptitudeGraphWalker.GetU(dd, "DeployableType")))))
                {
                    if (!found.TryGetValue(c.CmdId, out var f))
                    {
                        found[c.CmdId] = f = (ch, new System.Collections.Generic.List<string>());
                    }

                    if (f.By.Count < 8 && !f.By.Contains(by))
                    {
                        f.By.Add(by);
                    }
                }
            }
        }

        foreach (var a in abilities.Keys.OrderBy(a => a))
        {
            Scan(a, $"ability {a} '{AuditSdb.AbilityName(a)}'");
        }

        foreach (var d in deployables)
        {
            foreach (var (a, role) in new[] { (d.SpawnAbilityid, "spawn"), (d.ConstructedAbilityid, "constructed"), (d.PoweredOnAbility, "powered-on"), (d.PoweredOffAbility, "powered-off"), (d.DeathAbilityid, "death"), (d.HitAbilityid, "hit"), (d.InteractCompletedAbilityid, "interact") }.Where(x => x.Item1 != 0))
            {
                Scan(a, $"deployable {d.Id} '{AuditSdb.Text(d.LocalizedNameId)}' {role} ability {a}");
            }
        }

        foreach (var id in Commands.Concat(found.Keys.Where(k => !want.Contains(k)).OrderBy(k => k)))
        {
            sb.AppendLine($"## cmd {id}");
            if (!found.TryGetValue(id, out var f))
            {
                sb.AppendLine("not reached");
                continue;
            }

            sb.AppendLine($"chain {f.Chain}; reached from: {string.Join("; ", f.By)}");
            foreach (var c in walker.LoadChainCommands(f.Chain))
            {
                sb.AppendLine($"   {(c.CmdId == id ? ">> " : string.Empty)}{ChainContextDumpTests.Describe(c.Cmd, c.Subtype)}");
            }
        }

        var monsters = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.Monster>("dbcharacter::Monster").ToDictionary(m => m.Id);
        // drone-type monsters (charinfo 124) and every monster with a DamageResponse, for the Shield Drone (AddPhysics DamageResponse=43, Posetype=47)
        foreach (var id in monsters.Values.Where(m => m.CharinfoId == 124 || m.DamageResponseId != 0 || m.PosetypeId == 47).Select(m => m.Id).Where(i => !Monsters.Contains(i)).OrderBy(i => i).ToArray().Concat(Monsters))
        {
            if (!monsters.TryGetValue(id, out var m))
            {
                continue;
            }

            sb.AppendLine($"## monster {id} '{AuditSdb.Text(m.LocalizedNameId)}' chassis '{AuditSdb.ItemName(m.ChassisId)}'");
            sb.AppendLine("   " + string.Join(", ", typeof(GameServer.StaticDB.Records.dbcharacter.Monster).GetProperties().Select(p => $"{p.Name}={p.GetValue(m)}")));
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "_chain_probe.txt"), sb.ToString());
    }
}
