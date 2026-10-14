using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.dbitems;
using Xunit;
using CommandType = GameServer.Systems.Aptitude.CommandType;

#nullable enable

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT pass 6: reconstructs the server-only effect of ApplyPermanentEffect (boost consumables: "XP Boost 20%, 1 hour",
/// "Reputation Boost - 10% Permanent"...). The ability / item name gives the gain, the percentage and the duration; the
/// retail capture gives the stat of each gain slot (research/captures/2016-11-15/GAIN_MODIFIERS.md): XP permanent 32
/// (founder statusfx 2754/2755/2756), reputation boost 51 (statusfx 4275), reputation permanent 52 (the permanent
/// reputation boost item requires stat-52 effect 4276 to be absent), XP boost 28 (ExperienceMult). The effect is the one
/// whose APPLY chain multiplies that stat by 1 + percentage (retail-observed ones first, then effects no chain applies,
/// then the lowest id). Crystite boosts are resolved via stat 30 (CrysiteIncome, see research/audit/BOOSTS.md).
/// Output: UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/boost_params.json, research/audit/BOOSTS.md.
/// </summary>
[Collection("StaticDB")]
public class BoostReconstructionTests
{
    public sealed class Entry
    {
        public uint Id { get; set; }
        public uint EffectId { get; set; }
        public uint DurationSeconds { get; set; }
        public bool Permanent { get; set; }

        /// <summary>The effect has its own duration: apply it as a status effect instead of an account unlock.</summary>
        public bool ApplyEffect { get; set; }
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }

    /// <summary>Gain stats (CharacterEntity.Gains.cs): XP 28/32/34/45/47, money 30/42/43, reputation 51–54.</summary>
    private static readonly HashSet<int> GainStatIds = [28, 30, 32, 34, 42, 43, 45, 47, 51, 52, 53, 54];

    /// <summary>Lockout durations with a source (ability → seconds).</summary>
    private static readonly Dictionary<uint, (uint Seconds, string Source)> LockoutSeconds = new()
    {
        [38065] = (86400, "forums.firefall.com experimental-stimulants-cred-questions / bug-expérimental-stimulant: once per 24 hours"),
    };

    /// <summary>Consumables whose boost is the effect next to the carrier effect, with the duration used.</summary>
    private static readonly Dictionary<uint, (uint Seconds, string Source)> NeighbourSeconds = new()
    {
        [38917] = (3600, "firefall.com news 2014-12-16: \"a small temporary XP boost\"; duration not published, 1 h assumed like the SDB's other single-use +5 % XP boosts (Horn of Plenty, candies)"),
        [38914] = (3600, "firefall.com news 2014-12-16: \"a small temporary XP boost\"; duration not published, 1 h assumed like the SDB's other single-use +5 % XP boosts (Horn of Plenty, candies)"),
    };

    private static readonly Regex BoostName = new(@"(?<kind>XP|Experience|Crystite|CY|Reputation|Resource)\s+(?<what>Boost|Powerup)\s*[-:]?\s*(\+?(?<pct>\d+)\s*%|(?<times>\d+)x)\s*(,|for)?\s*(?<dur>Permanent|(?<n>\d+)\s*(?<unit>minute|min|hour|day|week|month|year)s?)?(?<zone>.*Zone Factor)?", RegexOptions.IgnoreCase);

    /// <summary>"Daily Login Day 4 Powerup / +10% XP, +5% CY and Reputation for the next 60 minutes": one command per gain.</summary>
    private static readonly Regex DailyLogin = new(@"^\+(?<a>\d+)% (?<g>.+?) for the next (?<n>\d+) minutes", RegexOptions.IgnoreCase);

    /// <summary>Stat modifiers an item description states ("+20% Movement Speed", "dmg taken -10%").</summary>
    private static List<(int Stat, float Value)> DescribedStats(string text)
    {
        var map = new (string Pattern, int Stat)[]
        {
            (@"([+-]\d+)%\s*Movement Speed", 1),
            (@"([+-]\d+)%\s*Jet Energy", 12),
            (@"([+-]\d+)%\s*Air Thrust Speed", 15),
            (@"dmg taken\s*([+-]\d+)%", 4),
            (@"dmg\s*([+-]\d+)%", 5),
            // item descriptions (pass 8): "Damage Dealt +15%, Damage Taken -15%", "-10% Damage taken in combat"
            (@"Damage Taken\s*([+-]\d+)%", 4),
            (@"([+-]\d+)%\s*Damage taken", 4),
            (@"Damage Dealt\s*([+-]\d+)%", 5),
            // "HKM Enhancer: +25% HKM Ability Charge Up Speed" ↔ 12757, the only unapplied effect with one modifier ×1.25 in
            // the enhancer family 12756–12760: stat 56 is the HKM charge rate
            (@"([+-]\d+)%\s*HKM Ability Charge Up Speed", 56),
        };
        var list = new List<(int, float)>();
        foreach (var (pat, stat) in map)
        {
            var m = Regex.Match(text, pat, RegexOptions.IgnoreCase);
            if (m.Success && !list.Any(x => x.Item1 == stat))
            {
                list.Add((stat, 1f + int.Parse(m.Groups[1].Value) / 100f));
            }
        }

        return list;
    }

    [Fact]
    public void Reconstruct_Boosts()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var abilities = AuditSdb.SdbDict<AbilityData>("_abilityData");
        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var modules = AuditSdb.SdbDict<AbilityModule>("_abilityModule");
        var effects = AuditSdb.SdbDict<StatusEffectData>("_statusEffectData");
        // pass 8: item descriptions state the enhancers' numbers and durations ("The Militant: Damage Dealt +15%, Damage
        // Taken -15%, last for 1 hour"); used only by the described-stats rule
        var itemDescsByAbility = modules.Values.Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id)).GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => AuditSdb.Text(roots[m.Id].DescriptionId).Trim()).Where(n => n.Length > 0).Distinct().ToList());
        var itemNamesByAbility = modules.Values.Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id)).GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => AuditSdb.Text(roots[m.Id].NameId).Trim()).Where(n => n.Length > 0).Distinct().ToList());

        // effects multiplying one gain stat, and the effects some chain applies (account effects are applied by nobody)
        var byStatValue = new Dictionary<(int Stat, int Milli), List<uint>>();
        foreach (var e in effects.Values)
        {
            if (e.ApplyChain == 0)
            {
                continue;
            }

            var mods = walker.LoadChainCommands(e.ApplyChain).Select(c => c.Cmd != null ? AptitudeGraphWalker.GetDef(c.Cmd) : null).OfType<StatModifierCommandDef>().ToList();
            if (mods.Count != 1 || mods[0].Op is not (3 or 5))
            {
                continue;
            }

            var k = ((int)mods[0].Stat, (int)Math.Round(mods[0].Value * 1000));
            if (!byStatValue.TryGetValue(k, out var l))
            {
                byStatValue[k] = l = new List<uint>();
            }

            l.Add(e.Id);
        }

        var applied = new HashSet<uint>();
        var negated = new Dictionary<uint, HashSet<uint>>();
        var requireNegated = new Dictionary<uint, HashSet<uint>>();
        var cmds = new Dictionary<uint, (uint Ability, List<string> Names)>();
        var cmdChain = new Dictionary<uint, uint>();
        var elseGate = new Dictionary<uint, uint>(); // ConditionalBranch ElseChain → effect its IfChain requires (lockouts)
        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            var rep = walker.WalkAbility(ad.Id, true, true);
            foreach (var ch in rep.Chains)
            {
                foreach (var c in walker.LoadChainCommands(ch))
                {
                    if (c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is ImpactApplyEffectCommandDef ie)
                    {
                        applied.Add(ie.EffectId);
                    }

                    if (c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is { } nd && AptitudeGraphWalker.GetU(nd, "Negate") == 1
                        && (CommandType)c.Subtype is CommandType.RequireHasEffect or CommandType.TargetByEffect && AptitudeGraphWalker.GetU(nd, "EffectId") is var ne and not 0)
                    {
                        if (!negated.TryGetValue(ad.Id, out var ns))
                        {
                            negated[ad.Id] = ns = new HashSet<uint>();
                        }

                        ns.Add(ne);
                        if ((CommandType)c.Subtype == CommandType.RequireHasEffect)
                        {
                            if (!requireNegated.TryGetValue(ad.Id, out var rns))
                            {
                                requireNegated[ad.Id] = rns = new HashSet<uint>();
                            }

                            rns.Add(ne);
                        }
                    }

                    if (c.Cmd != null && (CommandType)c.Subtype == CommandType.ConditionalBranch && AptitudeGraphWalker.GetDef(c.Cmd) is { } cb
                        && AptitudeGraphWalker.GetU(cb, "IfChain") is var ifc and not 0 && AptitudeGraphWalker.GetU(cb, "ElseChain") is var elc and not 0
                        && walker.LoadChainCommands(ifc).FirstOrDefault() is { Cmd: not null } first && (CommandType)first.Subtype == CommandType.RequireHasEffect
                        && AptitudeGraphWalker.GetDef(first.Cmd) is { } rh && AptitudeGraphWalker.GetU(rh, "Negate") == 0 && AptitudeGraphWalker.GetU(rh, "EffectId") is var gateEffect and not 0)
                    {
                        elseGate[elc] = gateEffect;
                    }

                    if ((CommandType)c.Subtype == CommandType.ApplyPermanentEffect)
                    {
                        cmdChain.TryAdd(c.CmdId, ch);
                    }

                    if ((CommandType)c.Subtype == CommandType.ApplyPermanentEffect && !cmds.ContainsKey(c.CmdId))
                    {
                        var names = new List<string> { AuditSdb.Text(ad.LocalizedNameId).Trim(), AuditSdb.Text(ad.LocalizedDescriptionId).Trim() };
                        names.AddRange(itemNamesByAbility.GetValueOrDefault(ad.Id) ?? []);
                        cmds[c.CmdId] = (ad.Id, names.Where(n => n.Length > 0).Distinct().ToList());
                    }
                }
            }
        }

        var retailSeen = new HashSet<uint> { 2754, 2755, 2756, 4275, 6878, 6917, 7479, 5262 };
        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        var community = JsonDocument.Parse(File.ReadAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "aptgss_ApplyPermanentEffectCommandDef.json"))).RootElement
            .EnumerateArray().ToDictionary(e => e.GetProperty("id").GetUInt32(), e => e.ToString());

        var result = new List<Entry>();
        var unresolved = new List<string>();
        var checks = new List<string>();
        foreach (var (cmd, (ab, names)) in cmds.OrderBy(kv => kv.Key))
        {
            string label = $"cmd {cmd} (ability {ab}: {string.Join(" / ", names.Take(3))})";
            if (community.TryGetValue(cmd, out var cj) && Regex.Match(cj, @"""comment"":\s*""\d+\.\s*([^;""]+)") is { Success: true } cm)
            {
                names.Add(cm.Groups[1].Value.Trim());
            }

            string kind;
            int pct;
            bool permanent;
            bool zone;
            uint seconds = 0;
            var m = names.Select(n => BoostName.Match(n)).FirstOrDefault(x => x.Success);
            var daily = names.Select(n => DailyLogin.Match(n)).FirstOrDefault(x => x.Success);
            if (m != null)
            {
                kind = m.Groups["kind"].Value.ToLowerInvariant();
                pct = m.Groups["pct"].Success ? int.Parse(m.Groups["pct"].Value) : (int.Parse(m.Groups["times"].Value) - 1) * 100;
                permanent = m.Groups["dur"].Value.Equals("Permanent", StringComparison.OrdinalIgnoreCase) || names.Any(n => n.Contains("Permanent", StringComparison.OrdinalIgnoreCase));
                zone = m.Groups["zone"].Success && m.Groups["zone"].Value.Length > 0;
                if (!permanent && m.Groups["n"].Success)
                {
                    uint n = uint.Parse(m.Groups["n"].Value);
                    seconds = m.Groups["unit"].Value.ToLowerInvariant() switch
                    {
                        "minute" or "min" => n * 60,
                        "hour" => n * 3600,
                        "day" => n * 86400,
                        "week" => n * 7 * 86400,
                        "month" => n * 30 * 86400,
                        _ => n * 365 * 86400,
                    };
                }
            }
            else if (ab == 37623)
            {
                // unnamed ability right after "Daily Login Day 2..5 Powerup" (37622..37619, one per day, descending);
                // the official 2014 "Path to Launch #4" blog lists "Day 1: 5% XP boost for the next hour"
                kind = "xp";
                pct = 5;
                permanent = false;
                zone = true;
                seconds = 3600;
            }
            else if (daily != null)
            {
                // the chain applies one gain per command; the retail daily roll granted reputation, XP, then crystite
                // (UnlocksUpdate order 7479, 6878, 6917 in the 2016 capture) and chains run from the highest command id
                var gains = new List<(string Kind, int Pct)>();
                int cur = int.Parse(daily.Groups["a"].Value);
                foreach (Match g in Regex.Matches(daily.Value, @"(\+(?<p>\d+)%\s*)?(?<k>XP|CY|Reputation)"))
                {
                    cur = g.Groups["p"].Success ? int.Parse(g.Groups["p"].Value) : cur;
                    gains.Add((g.Groups["k"].Value.ToLowerInvariant(), cur));
                }

                var order = gains.OrderBy(g => g.Kind switch { "reputation" => 0, "xp" => 1, _ => 2 }).ToList();
                var siblings = cmds.Where(kv => kv.Value.Ability == ab).Select(kv => kv.Key).OrderByDescending(k => k).ToList();
                int idx = siblings.IndexOf(cmd);
                if (siblings.Count != order.Count || idx < 0)
                {
                    unresolved.Add($"{label} — daily login powerup: {order.Count} gains for {siblings.Count} commands");
                    continue;
                }

                (kind, pct) = order[idx];
                permanent = false;
                zone = true;
                seconds = uint.Parse(daily.Groups["n"].Value) * 60;
            }
            else if (requireNegated.TryGetValue(ab, out var gate)
                     && gate.Where(e => !applied.Contains(e) && effects.TryGetValue(e, out var ge) && ge.ApplyChain != 0
                                        && walker.LoadChainCommands(ge.ApplyChain).Any(c => c.Cmd != null && AptitudeGraphWalker.GetDef(c.Cmd) is StatModifierCommandDef)).ToList() is { Count: 1 } granted)
            {
                // "Reputation Boost - 10% Permanent" refuses characters that have 4276 and grants 4276; the Valentine's
                // 2016 candies and Friendship Boost do the same (retail tooltips: Tart Candy "20% Crystite Gain" = 14035
                // stat 30 ×1.2, Sweet Candy "10% XP Gain" = 14036, Friendship Boost "Squad +25% XP gain" = 14032).
                // The gated effect carries its own duration chain, so it is applied as a status effect.
                var ge2 = effects[granted[0]];
                result.Add(new Entry
                {
                    Id = cmd,
                    EffectId = granted[0],
                    ApplyEffect = ge2.DurationChain != 0,
                    Permanent = ge2.DurationChain == 0,
                    Rule = "gated-effect",
                    Evidence = $"{label}: the ability refuses characters that already have {granted[0]} (RequireHasEffect Negate) and no chain applies {granted[0]}: it is the granted effect{(ge2.DurationChain != 0 ? " (own duration chain)" : " (permanent)")}",
                });
                continue;
            }
            else if ((itemDescsByAbility.GetValueOrDefault(ab) ?? []).Concat(names).Select(text => (Text: text, Want: DescribedStats(text))).Where(x => x.Want.Count > 0)
                     .Select(x => (x.Text, x.Want, Hits: effects.Values.Where(e => e.ApplyChain != 0 && !applied.Contains(e.Id)).Where(e =>
                     {
                         var mods = walker.LoadChainCommands(e.ApplyChain).Select(c => c.Cmd != null ? AptitudeGraphWalker.GetDef(c.Cmd) : null).OfType<StatModifierCommandDef>().ToList();
                         return mods.Count == x.Want.Count && x.Want.All(w => mods.Any(m => m.Stat == w.Stat && m.Op is 3 or 5 && Math.Abs(m.Value - w.Value) < 1e-4));
                     }).Select(e => e.Id).ToList())).FirstOrDefault(x => x.Hits.Count == 1) is { Hits: not null } described)
            {
                // "The Wind Runner: +20% Movement Speed, last for 1 hour": the only effect no chain applies whose modifiers
                // are exactly the described ones (item description first, then the ability's texts). Pass 8: the item
                // descriptions also give the duration ("last for 1 hour"); before, the effect was granted permanently.
                var ed2 = effects[described.Hits[0]];
                uint dsecs = 0;
                if ((itemDescsByAbility.GetValueOrDefault(ab) ?? []).Concat(names).Select(t => Regex.Match(t, @"(for|last for)\s+(?<n>\d+|an?)\s*(?<unit>minute|hour)s?", RegexOptions.IgnoreCase)).FirstOrDefault(x => x.Success) is { } du)
                {
                    uint n = uint.TryParse(du.Groups["n"].Value, out var nn) ? nn : 1u;
                    dsecs = n * (du.Groups["unit"].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase) ? 3600u : 60u);
                }

                result.Add(new Entry
                {
                    Id = cmd,
                    EffectId = described.Hits[0],
                    ApplyEffect = ed2.DurationChain != 0,
                    Permanent = ed2.DurationChain == 0 && dsecs == 0,
                    DurationSeconds = ed2.DurationChain == 0 ? dsecs : 0,
                    Rule = "described-stats",
                    Evidence = $"{label}: \"{described.Text}\" — the only unapplied effect whose modifiers are exactly {string.Join(", ", described.Want.Select(w => $"stat {w.Stat} ×{w.Value}"))}: {described.Hits[0]}{(dsecs > 0 ? $", {dsecs} s" : string.Empty)}",
                });
                continue;
            }
            else if (negated.TryGetValue(ab, out var neg) && names.Select(n => Regex.Match(n, @"(?<n>\d+)\s*(?<unit>minute|hour)s?\b.*?(?<p>\d+)%|(?<p>\d+)%.*?(?<n>\d+)\s*(?<unit>minute|hour)s?\b", RegexOptions.IgnoreCase)).FirstOrDefault(x => x.Success) is { } dm)
            {
                // "Horn of Plenty: Applies a 1 hour 5% XP boost to target player if they aren't already getting an hourly
                // XP boost": the ability refuses targets that already have 2791 or 3095 (TargetByEffect Negate); the
                // boost it grants is the refused effect whose modifier is the described percentage
                int p2 = int.Parse(dm.Groups["p"].Value);
                var hit = neg.Where(e => effects.TryGetValue(e, out var ed) && ed.ApplyChain != 0 && walker.LoadChainCommands(ed.ApplyChain)
                    .Select(c => c.Cmd != null ? AptitudeGraphWalker.GetDef(c.Cmd) : null).OfType<StatModifierCommandDef>().Any(sm => Math.Abs(sm.Value - (1 + p2 / 100.0)) < 1e-4)).ToList();
                if (hit.Count == 1)
                {
                    uint secs = uint.Parse(dm.Groups["n"].Value) * (dm.Groups["unit"].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase) ? 3600u : 60u);
                    result.Add(new Entry { Id = cmd, EffectId = hit[0], DurationSeconds = secs, Rule = "negated-effect", Evidence = $"{label}: the ability refuses targets that already have {string.Join("/", neg)}; the one multiplying by {1 + p2 / 100.0} is {hit[0]}, {secs} s from the description" });
                }
                else
                {
                    unresolved.Add($"{label} — negated effects {string.Join("/", neg)}, {hit.Count} match {p2}%");
                }

                continue;
            }
            else if (cmdChain.TryGetValue(cmd, out var lockChain) && elseGate.TryGetValue(lockChain, out var lockEffect) && !applied.Contains(lockEffect)
                     && effects.ContainsKey(lockEffect) && LockoutSeconds.TryGetValue(ab, out var lockSecs))
            {
                // AUDIT pass 7, "Inject Experimental Stimulants": ConditionalBranch(If RequireHasEffect 8347 → "once per
                // 24 hours" notification, Else ConsumeItem + ModifyOwnerResources + ApplyPermanentEffect + buff). No
                // chain applies 8347, so the ApplyPermanentEffect of the else branch grants the lockout the if branch
                // checks. Duration: forums.firefall.com "experimental-stimulants-cred-questions" (Red 5 staff: one per
                // inventory, "can only use the item once each 24 hour period") and "bug-expérimental-stimulant".
                result.Add(new Entry
                {
                    Id = cmd,
                    EffectId = lockEffect,
                    DurationSeconds = lockSecs.Seconds,
                    Rule = "lockout-effect",
                    Evidence = $"{label}: the ability's ConditionalBranch refuses characters that have {lockEffect} and its else branch holds this command; no chain applies {lockEffect}: it is the lockout this command grants, {lockSecs.Seconds} s ({lockSecs.Source})",
                });
                continue;
            }
            else if (cmdChain.TryGetValue(cmd, out var carrierChain) && effects.Values.FirstOrDefault(e => e.ApplyChain == carrierChain) is { } carrier
                     && NeighbourSeconds.TryGetValue(ab, out var nb)
                     && byStatValue.Where(kv => GainStatIds.Contains(kv.Key.Stat)).SelectMany(kv => kv.Value)
                         .Where(e => !applied.Contains(e) && Math.Abs((long)e - carrier.Id) == 1).Distinct().ToList() is { Count: 1 } neighbour)
            {
                // AUDIT pass 7, Wintertide 2014 "Wintertide Log" (the ApplyPermanentEffect sits in the APPLY chain of
                // the warmth effect 10004, once it has 5 stacks) and "Present: Surprize!" (APPLY chain of 10017, applied
                // when the present is hit): the official "Wintertide is now Live" news (2014-12-16) says both give "a
                // small temporary XP boost"; the only effect no chain applies next to the carrier effect that
                // multiplies a gain stat is 10005 / 10016 (stat 47 ×1.05, the XP event slot).
                result.Add(new Entry
                {
                    Id = cmd,
                    EffectId = neighbour[0],
                    DurationSeconds = nb.Seconds,
                    Rule = "carrier-neighbour",
                    Evidence = $"{label}: the command runs in the APPLY chain of effect {carrier.Id}; the only unapplied gain-stat effect next to it is {neighbour[0]}; {nb.Source}",
                });
                continue;
            }
            else
            {
                unresolved.Add($"{label} — the name does not describe a boost");
                continue;
            }

            // retail slots (GAIN_MODIFIERS.md): zone factors XP 34 / money 42 / reputation 53, XP boost 28, XP permanent
            // 32, reputation boost 51 (the permanent 5% reputation statusfx 4275 is a stat-51 effect), permanent 52
            int[] statsFor = (kind, permanent, zone) switch
            {
                ("xp" or "experience", _, true) => [34],
                ("cy" or "crystite", _, true) => [42],
                ("reputation", _, true) => [53],
                ("xp" or "experience", false, _) => [28],
                ("xp" or "experience", true, _) => [32],
                ("reputation", false, _) => [51],
                ("cy" or "crystite", false, _) => [30],
                ("reputation", true, _) => [52, 51],
                _ => [],
            };
            int? stat = statsFor.Length > 0 ? statsFor[0] : null;

            if (stat == null || (!permanent && seconds == 0))
            {
                unresolved.Add($"{label} — {kind} {pct}% {(permanent ? "permanent" : seconds + " s")}: {(stat == null ? "no known stat for this gain" : "no duration in the name")}");
                continue;
            }

            var cands = statsFor.SelectMany(st => byStatValue.GetValueOrDefault((st, 1000 + pct * 10)) ?? []).ToList();
            // identical effects: retail-observed first, then the one closest to a retail-observed effect (the same
            // family: 6876–6879 around the retail 6878), then effects no chain applies, then the lowest id
            var pick = cands.Distinct().OrderBy(e => retailSeen.Contains(e) ? 0 : 1).ThenBy(e => retailSeen.Min(r => Math.Abs((long)r - e))).ThenBy(e => applied.Contains(e) ? 1 : 0).ThenBy(e => e).ToList();
            if (pick.Count == 0)
            {
                unresolved.Add($"{label} — no effect multiplies stat {stat} by {1 + pct / 100.0}");
                continue;
            }

            var entry = new Entry
            {
                Id = cmd,
                EffectId = pick[0],
                DurationSeconds = seconds,
                Permanent = permanent,
                Rule = retailSeen.Contains(pick[0]) ? "name+retail-effect" : "name+stat",
                Evidence = $"{label}: {kind} +{pct}%{(zone ? " zone factor" : string.Empty)} {(permanent ? "permanent" : $"{seconds} s")} → stat {string.Join("/", statsFor)} ×{1 + pct / 100.0} → effect {pick[0]} (of {string.Join(", ", pick)})",
            };
            result.Add(entry);
            if (community.TryGetValue(cmd, out var comm) && (comm.Contains("effect_id") || comm.Contains("experience_boost")))
            {
                checks.Add($"{cmd}: community {comm} ↔ reconstructed effect {entry.EffectId}, {(permanent ? "permanent" : seconds + " s")}");
            }
        }

        File.WriteAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "boost_params.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));
        var sb = new StringBuilder($"# Boost consumables (ApplyPermanentEffect) reconstruction (generated)\n\nResolved {result.Count} of {cmds.Count} reachable ApplyPermanentEffect commands.\n\n## Community entries\n\n");
        checks.ForEach(c => sb.Append($"- {c}\n"));
        sb.Append("\n## Resolved\n\n");
        result.ForEach(e => sb.Append($"- {e.Evidence} ({e.Rule})\n"));
        sb.Append("\n## Unresolved\n\n");
        unresolved.ForEach(u => sb.Append($"- {u}\n"));
        // daily reward pool: the retail timed daily reward rolled powerup items (2016 capture: TimedDailyRewardResult
        // {124612 "+10% CY for the next 15 minutes"} then {96769 "+10% XP, CY, and Reputation for the next 60 minutes"},
        // each followed by the statusfx of its ability). AUDIT pass 7: the rolls follow the stage — stage 0 rolled
        // 124612 and stage 1 rolled 96769 in the capture, and a forum post (forums.firefall.com "missing-founder-bonus",
        // 2016) describes the same "first playtime reward +10% crystite for 15 mins" and "second playtime reward +10% XP,
        // crystite and reputation for 60 mins" (retail_stage). Later stages are not documented. The pool is every type-9 reward item whose ability grants
        // only zone-factor boosts reconstructed here.
        var zoneCmds = result.Where(e => e.Evidence.Contains("zone factor")).Select(e => e.Id).ToHashSet();
        var zoneAbilities = cmds.Where(kv => zoneCmds.Contains(kv.Key)).Select(kv => kv.Value.Ability).ToHashSet();
        var pool = modules.Values.Where(m => zoneAbilities.Contains(m.AbilityChainId) && roots.TryGetValue(m.Id, out var ri) && ri.Type == 9)
            .Where(m => cmds.Where(kv => kv.Value.Ability == m.AbilityChainId).All(kv => zoneCmds.Contains(kv.Key)))
            .Select(m => new { item_id = m.Id, ability_id = m.AbilityChainId, name = AuditSdb.Text(roots[m.Id].NameId).Trim(), retail_stage = m.Id switch { 124612 => 0, 96769 => 1, _ => -1 } })
            .OrderBy(x => x.item_id).ToList();
        Assert.Contains(pool, x => x.item_id == 124612);
        Assert.Contains(pool, x => x.item_id == 96769);
        File.WriteAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "daily_reward_pool.json"),
            JsonSerializer.Serialize(pool, new JsonSerializerOptions { WriteIndented = true }));
        sb.Append($"\n## Daily reward pool ({pool.Count} items, contains both retail rolls 124612 and 96769)\n\n");
        pool.ForEach(x => sb.Append($"- item {x.item_id} '{x.name}' → ability {x.ability_id}\n"));

        // research aid: effects no chain applies whose APPLY chain only multiplies combat/movement stats (enhancers)
        sb.Append("\n## Unapplied combat/movement stat effects (enhancer candidates)\n\n");
        foreach (var e in effects.Values.Where(e => e.ApplyChain != 0 && !applied.Contains(e.Id)).OrderBy(e => e.Id))
        {
            var mods = walker.LoadChainCommands(e.ApplyChain).Select(c => c.Cmd != null ? AptitudeGraphWalker.GetDef(c.Cmd) : null).OfType<StatModifierCommandDef>().ToList();
            if (mods.Count > 0 && mods.All(m => m.Stat is >= 1 and <= 27) && mods.Any(m => Math.Abs(m.Value - 1f) is > 0.049f and < 0.51f))
            {
                sb.Append($"- {e.Id} '{AuditSdb.Text(e.NameId).Trim()}' dur={e.DurationChain != 0}: {string.Join(", ", mods.Select(m => $"{(GameServer.Enums.AptitudeStat)m.Stat}({m.Stat}) op{m.Op} {m.Value}"))}\n");
            }
        }

        sb.Append("\n## Effects 12740–12790 (enhancer family, every modifier)\n\n");
        foreach (var e in effects.Values.Where(e => e.Id is >= 12740 and <= 12790 && e.ApplyChain != 0).OrderBy(e => e.Id))
        {
            var cmdsAll = walker.LoadChainCommands(e.ApplyChain).Select(c => ChainContextDumpTests.Describe(c.Cmd, c.Subtype)).ToList();
            sb.Append($"- {e.Id} applied={applied.Contains(e.Id)} dur={e.DurationChain != 0}: {string.Join(" ; ", cmdsAll)}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "BOOSTS.md"), sb.ToString());
    }
}
