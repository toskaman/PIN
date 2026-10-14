using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aero.Gen;
using Aero.Protocol;
using GameServer.StaticDB.Records.apt;
using Xunit;
using CommandType = GameServer.Systems.Aptitude.CommandType;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 8: ModifyPermission has no server parameter for most commands. The recording player's CombatController
/// carries PermissionFlags (movement, sprint, jump, weapon, abilities, glider, jetpack…) and the Character ObserverView
/// its status effects; this lines both up in time, so a status effect whose APPLY chain runs ModifyPermission can be
/// matched with the permission bits that change when it is applied / removed.
/// Output: research/captures/2016-11-15/PERMISSIONS.md
/// </summary>
[Collection("StaticDB")]
public class CapturePermissionTests
{
    [Fact]
    public void Extract_Permission_Timeline()
    {
        var path = Path.Combine(CaptureDecodeTests.CaptureDir, "2016-11-15 - Gameplay.pcapng.gz");
        if (!File.Exists(path) || !AuditSdb.Available)
        {
            return;
        }

        var views = new Dictionary<(ulong, byte), IAero>();
        var timeline = new List<(double Time, string Kind, ulong Value, uint Effect)>();
        ulong player = 0;
        ulong lastFlags = ulong.MaxValue;
        var lastEffects = new Dictionary<ulong, HashSet<uint>>();
        double t0 = 0;
        var names = new Dictionary<string, int>();
        static ulong E(ulong id) => id & ~0xFFUL;
        foreach (var d in CaptureDecoder.Decode(path, GssVersion.V74, MatrixVersion.V32))
        {
            t0 = t0 == 0 ? d.Time : t0;
            if (d.FromServer && d.Name.Contains("Controller"))
            {
                names[d.Name + "/" + d.MessageId] = names.GetValueOrDefault(d.Name + "/" + d.MessageId) + 1;
            }

            bool combat = d.Name.EndsWith("Character.Controller.CombatController");
            bool observer = d.Name.EndsWith("Character.View.ObserverView");
            if (!d.FromServer || !(combat || observer))
            {
                continue;
            }

            if (d.Message is not IAeroViewInterface)
            {
                names["not-view " + d.Name] = names.GetValueOrDefault("not-view " + d.Name) + 1;
                continue;
            }

            var key = (d.EntityId, d.Typecode);
            if (d.MessageId is 3 or 4)
            {
                var v = CaptureDecoder.NewView(d.Typecode);
                if (v == null || !CaptureDecoder.TryUnpack(v, d.Raw.AsSpan(9)))
                {
                    names[$"keyframe-fail {d.Name} {(v == null ? "null" : "unpack")}"] = names.GetValueOrDefault($"keyframe-fail {d.Name} {(v == null ? "null" : "unpack")}") + 1;
                    if (v == null)
                    {
                        continue;
                    }
                }

                views[key] = v;
            }
            else if (d.MessageId == 1 && views.TryGetValue(key, out var existing))
            {
                try
                {
                    ((IAeroViewInterface)existing).UnpackChanges(d.Raw.AsSpan(9));
                }
                catch
                {
                    continue;
                }
            }
            else
            {
                continue;
            }

            var view = views[key];
            object? F(string n) => view.GetType().GetProperty(n + "Prop")?.GetValue(view);
            double t = d.Time - t0;
            if (combat)
            {
                player = E(d.EntityId);
                if (F("PermissionFlags") is AeroMessages.GSS.Character.Controller.PermissionFlagsData pf && (ulong)pf.Value != lastFlags)
                {
                    timeline.Add((t, "flags", (ulong)pf.Value, 0));
                    lastFlags = (ulong)pf.Value;
                }
            }

            var ent = E(d.EntityId);
            if (!combat && player != 0 && ent != player)
            {
                continue;
            }

            var now = new HashSet<uint>();
            for (int slot = 0; slot < 32; slot++)
            {
                var se = F($"StatusEffects_{slot}");
                if (se != null && uint.TryParse(AuditSdb.MemberString(se, "Id"), out var sid) && sid != 0)
                {
                    now.Add(sid);
                }
            }

            ent = combat ? ent | 0x1UL : ent; // own effects (CombatController) kept apart from the ObserverView copy

            var before = lastEffects.GetValueOrDefault(ent) ?? [];
            foreach (var a in now.Except(before))
            {
                timeline.Add((t, "+effect", ent, a));
            }

            foreach (var r in before.Except(now))
            {
                timeline.Add((t, "-effect", ent, r));
            }

            lastEffects[ent] = now;
        }

        // effects whose APPLY / REMOVE / DURATION chains run ModifyPermission
        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        var walker = new AptitudeGraphWalker();
        var withPerm = new Dictionary<uint, List<string>>();
        foreach (var e in effects.Values)
        {
            foreach (var (chain, role) in new[] { (e.ApplyChain, "APPLY"), (e.RemoveChain, "REMOVE"), (e.DurationChain, "DURATION"), (e.UpdateChain, "UPDATE") }.Where(x => x.Item1 != 0))
            {
                foreach (var c in walker.LoadChainCommands(chain).Where(c => (CommandType)c.Subtype == CommandType.ModifyPermission))
                {
                    if (!withPerm.TryGetValue(e.Id, out var l))
                    {
                        withPerm[e.Id] = l = [];
                    }

                    l.Add($"{role} cmd {c.CmdId}");
                }
            }
        }

        string Flags(ulong v) => string.Join(",", Enum.GetValues<AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags>()
            .Where(f => ((ulong)f & v) != 0).Select(f => f.ToString()));
        var sb = new StringBuilder($"# Permission flags and status effects of the recording player (retail capture 2016-11-15)\n\nGenerated by `CapturePermissionTests`. Player entity {player:X16}. Controller messages: {string.Join(", ", names.Select(kv => $"{kv.Key}={kv.Value}"))}\n\n## Flag changes with the effects added / removed within 1 s\n\n");
        ulong prev = 0;
        foreach (var f in timeline.Where(x => x.Kind == "flags"))
        {
            var diffOn = f.Value & ~prev;
            var diffOff = prev & ~f.Value;
            var near = timeline.Where(x => x.Kind != "flags" && Math.Abs(x.Time - f.Time) <= 1.0)
                .Select(x => $"{x.Kind[0]}{x.Effect}{(withPerm.ContainsKey(x.Effect) ? "[ModifyPermission: " + string.Join("; ", withPerm[x.Effect]) + "]" : string.Empty)}@{x.Time - f.Time:+0.00;-0.00}s");
            sb.Append($"- {f.Time:F2}s flags=0x{f.Value:X} on[{Flags(diffOn)}] off[{Flags(diffOff)}] — {string.Join(" ", near)}\n");
            prev = f.Value;
        }

        sb.Append("\n## Effects seen on the player that run ModifyPermission\n\n");
        foreach (var e in timeline.Where(x => x.Kind == "+effect" && withPerm.ContainsKey(x.Effect)).Select(x => x.Effect).Distinct())
        {
            sb.Append($"- {e}: {string.Join("; ", withPerm[e])}; applied at {string.Join(", ", timeline.Where(x => x.Kind == "+effect" && x.Effect == e).Select(x => $"{x.Time:F1}s"))}\n");
        }

        // reconstruct the bits of each ModifyPermission effect: the flags that change at the same moment as the effect is
        // applied AND change back when it is removed, in every occurrence (a simultaneous second effect only shares one
        // of the two moments: 3418 glider vs 3758 weapon)
        const double Tol = 0.03;
        var flagEvents = timeline.Where(x => x.Kind == "flags").ToList();
        (ulong On, ulong Off) DiffAt(double t)
        {
            ulong on = 0, off = 0;
            for (int i = 1; i < flagEvents.Count; i++)
            {
                if (Math.Abs(flagEvents[i].Time - t) <= Tol)
                {
                    on |= flagEvents[i].Value & ~flagEvents[i - 1].Value;
                    off |= flagEvents[i - 1].Value & ~flagEvents[i].Value;
                }
            }

            return (on, off);
        }

        var community = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!, "UdpHosts", "GameServer", "StaticDB", "CustomData", "aptgss_agsModifyPermissionCommandDef.json")))
            .RootElement.EnumerateArray().ToDictionary(e => e.GetProperty("id").GetUInt32(), e => e.EnumerateObject().Any(pp => pp.Name is not ("id" or "comment")));
        var recon = new List<Dictionary<string, object>>();
        sb.Append("\n## Reconstructed permission bits (apply ∩ remove, every occurrence)\n\n");
        foreach (var e in timeline.Where(x => x.Kind == "+effect" && withPerm.ContainsKey(x.Effect)).Select(x => x.Effect).Distinct())
        {
            ulong setOn = ulong.MaxValue, setOff = ulong.MaxValue;
            int n = 0;
            foreach (var a in timeline.Where(x => x.Kind == "+effect" && x.Effect == e))
            {
                var r = timeline.FirstOrDefault(x => x.Kind == "-effect" && x.Effect == e && x.Value == a.Value && x.Time > a.Time);
                if (r.Kind == null)
                {
                    continue;
                }

                var (aOn, aOff) = DiffAt(a.Time);
                var (rOn, rOff) = DiffAt(r.Time);
                setOn &= aOn & rOff;
                setOff &= aOff & rOn;
                n++;
            }

            if (n == 0 || (setOn == 0 && setOff == 0))
            {
                sb.Append($"- effect {e}: no bit both changes on apply and reverts on remove ({n} occurrences)\n");
                continue;
            }

            var bits = Enum.GetValues<AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags>()
                .Where(f => (((ulong)f) & (setOn | setOff)) != 0).Select(f => (Name: f.ToString(), Value: (((ulong)f) & setOn) != 0)).ToList();
            var cmds = withPerm[e].Where(x => x.StartsWith("APPLY")).Select(x => uint.Parse(x.Split(' ')[2])).OrderBy(x => x).ToList();
            var free = cmds.Where(cid => !community.GetValueOrDefault(cid)).ToList();
            sb.Append($"- effect {e} ({n} occurrences): {string.Join(", ", bits.Select(b => $"{b.Name}={b.Value}"))}; APPLY commands {string.Join(", ", cmds)}{(free.Count < cmds.Count ? $" (community params on {string.Join(", ", cmds.Except(free))})" : string.Empty)}\n");
            if (free.Count == 0)
            {
                continue;
            }

            // one bit per command in id order when the counts match (the effect-level result is what the capture shows;
            // the split between its commands is not observable), else every bit on the first free command
            for (int i = 0; i < free.Count; i++)
            {
                List<(string Name, bool Value)> mine = free.Count == bits.Count ? [bits[i]] : i == 0 ? bits : [];
                if (mine.Count == 0)
                {
                    continue;
                }

                var row = new Dictionary<string, object> { ["id"] = free[i] };
                foreach (var b in mine)
                {
                    row[b.Name] = b.Value;
                }

                row["evidence"] = $"retail capture 2016-11-15: effect {e} applied {n}x; {string.Join(", ", bits.Select(b => $"{b.Name}={b.Value}"))} change at its apply and revert at its removal";
                recon.Add(row);
            }
        }

        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "modify_permission.json"),
            System.Text.Json.JsonSerializer.Serialize(recon, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

        // research aid for ImpactRemoveEffect (no server effect id): an effect whose APPLY / REMOVE chain runs
        // ImpactRemoveEffect, and the effects that disappear from the player at that very moment, in every occurrence
        var removeCmds = new Dictionary<(uint Effect, string Role), List<uint>>();
        foreach (var e in effects.Values)
        {
            foreach (var (chain, role) in new[] { (e.ApplyChain, "APPLY"), (e.RemoveChain, "REMOVE") }.Where(x => x.Item1 != 0))
            {
                var ids = walker.LoadChainCommands(chain).Where(c => (CommandType)c.Subtype == CommandType.ImpactRemoveEffect).Select(c => c.CmdId).ToList();
                if (ids.Count > 0)
                {
                    removeCmds[(e.Id, role)] = ids;
                }
            }
        }

        var knownRemove = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!, "UdpHosts", "GameServer", "StaticDB", "CustomData", "aptgss_agsImpactRemoveEffectCommandDef.json")))
            .RootElement.EnumerateArray().Where(e => e.TryGetProperty("effect_id", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number)
            .ToDictionary(e => e.GetProperty("id").GetUInt32(), e => e.GetProperty("effect_id").GetUInt32());
        sb.Append("\n## ImpactRemoveEffect: effects removed from the player at the moment the owning chain runs\n\n");
        foreach (var ((eff, role), cmdIds) in removeCmds.OrderBy(k => k.Key.Effect))
        {
            var moments = timeline.Where(x => x.Kind == (role == "APPLY" ? "+effect" : "-effect") && x.Effect == eff).ToList();
            if (moments.Count == 0)
            {
                continue;
            }

            HashSet<uint>? common = null;
            foreach (var m in moments)
            {
                var gone = timeline.Where(x => x.Kind == "-effect" && x.Value == m.Value && x.Effect != eff && Math.Abs(x.Time - m.Time) <= Tol).Select(x => x.Effect).ToHashSet();
                common = common == null ? gone : common.Intersect(gone).ToHashSet();
            }

            sb.Append($"- effect {eff} {role} ({moments.Count}x): commands {string.Join(", ", cmdIds.Select(c => knownRemove.TryGetValue(c, out var k) ? $"{c} [community {k}]" : c.ToString()))} → removed every time: {(common == null || common.Count == 0 ? "none" : string.Join(", ", common))}\n");
        }

        File.WriteAllText(Path.Combine(CaptureDecodeTests.OutDir("2016-11-15"), "PERMISSIONS.md"), sb.ToString());
    }
}
