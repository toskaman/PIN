using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>
/// AUDIT: reconstructs the missing parameters of the server-only unlock commands (UnlockCerts, UnlockWarpaints,
/// UnlockOrnaments, UnlockDecals, UnlockPatterns, UnlockHeadAccessories, UnlockContent, UnlockVisualOverrides,
/// GrantOwnerItem) from evidence present in the retail client SDB. Every value states its rule:
///   guard  - the same chain first checks RequireHasUnlock/RequireHasCertificate(X, Negate=1) (do not unlock twice);
///   recipe - "Unlock Recipe L{n}[ &amp; L{m}] {Item}" ↔ certificates "Research {Item} Variant ({n}.k)"; accepted only
///            when the number of certificates equals the number of UnlockCerts of the chain and any guard is among them;
///   name   - the unlocked cosmetic / granted item carries exactly the name given by the ability or by the item that
///            activates it (after stripping "New You Unlock:", "Warpaint Unlock:", "... Unlock", ...);
///   json   - the one retail parameter that survived in the published aptgss dump (cert_id).
/// Writes UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/unlock_params.json and research/audit/UNLOCK_RECONSTRUCTION.md.
/// </summary>
[Collection("StaticDB")]
public class UnlockReconstructionTests
{
    public static readonly Dictionary<CommandType, string> GroupOf = new()
    {
        [CommandType.UnlockCerts] = "certificate",
        [CommandType.UnlockWarpaints] = "warpaints",
        [CommandType.UnlockOrnaments] = "ornaments",
        [CommandType.UnlockDecals] = "decals",
        [CommandType.UnlockPatterns] = "czi_patterns",
        [CommandType.UnlockHeadAccessories] = "head_accessory", // client UnlocksManager.lua and the retail web store use "head_accessory"
        [CommandType.UnlockContent] = "content",
        [CommandType.UnlockVisualOverrides] = "visual_overrides",
        [CommandType.GrantOwnerItem] = "item",
        [CommandType.AddAccountGroup] = "cache_item_unlocks",
    };

    private static readonly string[] Prefixes =
    [
        @"^Powerup:\s*", @"^New You Unlock:\s*", @"^Unlock Holmgang Warpaint:\s*", @"^Unlock Warpaint:\s*", @"^Warpaint Unlock\s*[-:]\s*",
        @"^Unlock:\s*", @"^Unlock\s+", @"^Create\s+", @"^\d+\s+", @"^\d+-Use\s+",
        @"^Battleframe Visual Unlock:\s*", @"^Activate\s*", @"\s+Rental\s+\d+\s+Days?$", @"\s+\d+\s+Days?$", @"\s+Rental Membership,.*$", @"\s+Rental$",
        @"^Rental Contract:\s*", @"^Rental\s+", @"\s+CONSUMABLE Rental\s+\d+\s+days?$", @"\s+\d+-Day Rental$", @"^\d+-Day\s+", @"\s+Powerup Unlock$", @"\s+\(Gift\)$", @"^Unlock Holmgang Ornament:\s*", @"^Holmgang Ornament:\s*", @"^Holmgang Warpaint:\s*",
        @"^Warpaint Unlock:\s*", @"^Recipe Unlock:\s*", @"^Visual Unlock:\s*", @"^\[RB Store\]\s*", @"^Emote Unlock:\s*", @"\s+x\d+$",
    ];

    private static readonly string[] Suffixes =
    [
        @"\s+Visual Kit Unlock$", @"\s+Frame Pattern Unlock$", @"\s+Warpaint Pattern Unlock$", @"\s+Pattern Unlock$", @"\s+Hair Unlock$",
        @"\s+Decal Unlock$", @"\s+Warpaint Unlock$", @"\s+Ornament Unlock$", @"\s+On Interact Ability$", @"\s+Unlock$", @"\s+Unlocked$",
        @"\s+Warpaint$", @"\s+Decal$", @"\s+Pattern$", @"\s+Hair$", @"\s+Ornament$", @"\s+Powerup$",
        @"\s+Battleframe Pattern$", @"\s+Warpaint Pattern$", @"\s+Frame Pattern$", @"\s+Facial Hair$", @"\s+Hairstyle$", @"\s+FULL$",
        @"^.+?\s+-\s+",
    ];

    public sealed class Entry
    {
        public uint Id { get; set; }
        public string Group { get; set; } = string.Empty;
        public List<uint> Ids { get; set; } = [];
        public string Rule { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;

        /// <summary>Items only: quantity granted (negative = taken from the owner).</summary>
        public int Quantity { get; set; } = 1;

        /// <summary>Time-limited unlocks (rentals): seconds from activation, 0 = permanent.</summary>
        public int DurationSeconds { get; set; }
    }

    /// <summary>Duration named in an item/ability name ("7-Day", "30 days", "8 hours", "6 months", "1 Year"), in seconds.</summary>
    public static int DurationOf(string name)
    {
        var m = Regex.Match(name, @"(\d+)[\s-]*(hour|day|month|year)s?\b", RegexOptions.IgnoreCase);
        if (!m.Success)
        {
            return 0;
        }

        int n = int.Parse(m.Groups[1].Value);
        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "hour" => n * 3600,
            "day" => n * 86400,
            "month" => n * 30 * 86400,
            _ => n * 365 * 86400,
        };
    }

    private static string Norm(string s)
    {
        s = Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", string.Empty);
        s = Regex.Replace(s, "(.)\\1+", "$1"); // "Cannnons" typo
        return s.EndsWith('s') ? s[..^1] : s;
    }

    private static HashSet<string> Tokens(string s) => Regex.Split(s.ToLowerInvariant(), "[^a-z0-9]+")
        .Where(t => t.Length > 0)
        .Select(t => Regex.Replace(t, "(.)\\1+", "$1"))
        .Select(t => t.Length > 3 && t.EndsWith('s') ? t[..^1] : t)
        .ToHashSet();

    private static string TokenKey(string s) => string.Join(" ", Tokens(s).OrderBy(t => t));

    /// <summary>All "core" names obtainable by stripping known unlock prefixes/suffixes (repeatedly).</summary>
    public static HashSet<string> Cores(string name)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(name.Trim());
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            if (n.Length == 0 || !result.Add(n))
            {
                continue;
            }

            foreach (var p in Prefixes.Concat(Suffixes))
            {
                var stripped = Regex.Replace(n, p, string.Empty, RegexOptions.IgnoreCase).Trim();
                if (stripped != n)
                {
                    queue.Enqueue(stripped);
                }
            }
        }

        return result;
    }

    [Fact]
    public void Reconstruct_Unlock_Params()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        var walker = new AptitudeGraphWalker();
        var abilities = AuditSdb.SdbDict<GameServer.StaticDB.Records.apt.AbilityData>("_abilityData");
        var roots = AuditSdb.SdbDict<RootItem>("_rootItem");
        var modules = AuditSdb.SdbDict<AbilityModule>("_abilityModule");
        var certs = AuditSdb.Load<Certificate>("dbitems::Certificate");
        var certName = certs.ToDictionary(c => c.Id, c => AuditSdb.Text(c.LocalizedNameId).Trim());

        // Items that activate each ability (their names are the evidence for unnamed abilities).
        var itemNamesByAbility = modules.Values
            .Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id))
            .GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => AuditSdb.Text(roots[m.Id].NameId).Trim()).Where(n => n.Length > 0).Distinct().ToList());

        var itemIdsByAbility = modules.Values
            .Where(m => m.AbilityChainId != 0 && roots.ContainsKey(m.Id))
            .GroupBy(m => m.AbilityChainId)
            .ToDictionary(g => g.Key, g => g.Select(m => m.Id).ToHashSet());

        // "Research {Item}[ Variant] ({level}.{k})"
        var research = new Dictionary<(string Item, int Level), List<(int K, uint Cert)>>();
        var researchTokens = new Dictionary<string, HashSet<string>>();
        var researchVariant = new HashSet<string>();
        foreach (var c in certs)
        {
            var m = Regex.Match(certName[c.Id], @"^Research (.+?)(?: Variant)? \((\d+)\.(\d+)\)$");
            if (m.Success)
            {
                var key = (Norm(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
                researchTokens[key.Item1] = Tokens(m.Groups[1].Value);
                if (certName[c.Id].Contains(" Variant ("))
                {
                    researchVariant.Add(key.Item1); // recipe powerups unlock "Variant" research certificates
                }
                if (!research.TryGetValue(key, out var l))
                {
                    research[key] = l = [];
                }

                l.Add((int.Parse(m.Groups[3].Value), c.Id));
            }
        }

        Dictionary<string, List<uint>> ByName(IEnumerable<(uint Id, uint Loc)> rows) => rows
            .Select(r => (r.Id, Name: AuditSdb.Text(r.Loc).Trim().ToLowerInvariant()))
            .Where(r => r.Name.Length > 0)
            .GroupBy(r => r.Name)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Id).Distinct().ToList());

        Dictionary<string, List<uint>> ItemsByName(Func<RootItem, bool> filter) => roots.Values
            .Where(filter)
            .Select(r => (r.SdbId, Name: AuditSdb.Text(r.NameId).Trim().ToLowerInvariant()))
            .Where(r => r.Name.Length > 0)
            .GroupBy(r => r.Name)
            .ToDictionary(g => g.Key, g => g.Select(r => r.SdbId).Distinct().ToList());

        var tables = new Dictionary<CommandType, Dictionary<string, List<uint>>>
        {
            [CommandType.UnlockWarpaints] = ItemsByName(r => r.Type == 15),
            [CommandType.UnlockHeadAccessories] = ByName(AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.HeadAccessory>("dbcharacter::HeadAccessory").Select(h => (h.HaId, h.LocNameId))),
            [CommandType.UnlockPatterns] = ByName(AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.CziPattern>("dbvisualrecords::CziPattern").Select(p => (p.Id, p.NameId))),
            [CommandType.UnlockOrnaments] = ByName(AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.OrnamentsMapGroups>("dbvisualrecords::OrnamentsMapGroups").Select(g => (g.Id, g.LocalizedNameId))),
            [CommandType.UnlockDecals] = ByName(AuditSdb.Load<GameServer.StaticDB.Records.dbvisualrecords.TattooDecal>("dbvisualrecords::TattooDecal").Select(t => (t.Id, t.LocalizedNameId))),
            [CommandType.GrantOwnerItem] = ItemsByName(_ => true),
            [CommandType.AddAccountGroup] = ItemsByName(r => r.Type == 7 && r.ItemSubtype is 81 or 83 or 89 or 3709),

            // UnlockContent "Emote Unlock: X" ↔ dbcharacter::EmoteRecord name; the store emotes carry flag 0x80
            [CommandType.UnlockContent] = AuditSdb.Load<GameServer.StaticDB.Records.dbcharacter.EmoteRecord>("dbcharacter::EmoteRecord")
                .Where(e => !string.IsNullOrWhiteSpace(e.Name))
                .GroupBy(e => e.Name.Trim().ToLowerInvariant())
                .ToDictionary(g => g.Key, g => (g.Any(e => (e.Flags & 0x80) != 0) ? g.Where(e => (e.Flags & 0x80) != 0) : g).Select(e => (uint)e.Id).Distinct().ToList()),
        };

        // Resources (type 0) by localized description: "1 Accord Campaign Token" pickups share the text of the
        // "Campaign Token" currency they are worth.
        var resourcesByDescription = roots.Values
            .Where(r => r.Type == 0)
            .Select(r => (r.SdbId, Desc: AuditSdb.Text(r.DescriptionId).Trim()))
            .Where(r => r.Desc.Length > 20)
            .GroupBy(r => r.Desc)
            .ToDictionary(g => g.Key, g => g.Select(r => r.SdbId).Distinct().ToList());

        // single-use consumables are named "X, 1-Use" ("Wintertide Snowball x4" grants "Wintertide Snowball, 1-Use")
        foreach (var (name, ids) in tables[CommandType.GrantOwnerItem].ToList())
        {
            var bare = Regex.Replace(name, @",\s*\d+-use$", string.Empty);
            if (bare != name && !tables[CommandType.GrantOwnerItem].ContainsKey(bare))
            {
                tables[CommandType.GrantOwnerItem][bare] = ids;
            }
        }

        var reusableItems = roots.Values.Where(r => r.Type == 7 && r.ItemSubtype is 81 or 83 or 89 or 3709)
            .Select(r => (Id: r.SdbId, Tokens: Regex.Split(AuditSdb.Text(r.NameId).ToLowerInvariant(), "[^a-z0-9]+").ToHashSet()))
            .Where(r => !r.Tokens.Contains("rental"))
            .ToList();

        var tableNorm = tables.ToDictionary(t => t.Key, t => t.Value.GroupBy(kv => Norm(kv.Key)).ToDictionary(g => g.Key, g => g.SelectMany(kv => kv.Value).Distinct().ToList()));
        var tableTokens = tables.ToDictionary(t => t.Key, t => t.Value.GroupBy(kv => TokenKey(kv.Key)).ToDictionary(g => g.Key, g => g.SelectMany(kv => kv.Value).Distinct().ToList()));

        // retail web store products (research/captures/2015-05-02-web/web_products.tsv)
        var webByType = new Dictionary<CommandType, Dictionary<string, List<uint>>>();
        var webChecks = new List<string>();
        {
            var webFile = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!, "research", "captures", "2015-05-02-web", "web_products.tsv");
            var typeMap = new Dictionary<string, CommandType>
            {
                ["warpaints"] = CommandType.UnlockWarpaints,
                ["decals"] = CommandType.UnlockDecals,
                ["ornaments"] = CommandType.UnlockOrnaments,
                ["czi_patterns"] = CommandType.UnlockPatterns,
                ["head_accessory"] = CommandType.UnlockHeadAccessories,
            };
            if (File.Exists(webFile))
            {
                foreach (var line in File.ReadAllLines(webFile).Skip(1))
                {
                    var p = line.Split('\t');
                    if (p.Length >= 3 && typeMap.TryGetValue(p[0], out var ct))
                    {
                        if (!webByType.TryGetValue(ct, out var d))
                        {
                            webByType[ct] = d = new Dictionary<string, List<uint>>();
                        }

                        var key = Norm(p[2]);
                        if (!d.TryGetValue(key, out var l))
                        {
                            d[key] = l = [];
                        }

                        if (!l.Contains(uint.Parse(p[1])))
                        {
                            l.Add(uint.Parse(p[1]));
                        }
                    }
                }
            }
        }

        var result = new Dictionary<uint, Entry>();
        var typeOf = new Dictionary<uint, CommandType>();
        var unresolved = new Dictionary<uint, (CommandType Type, string Ability)>();

        foreach (var ad in abilities.Values.OrderBy(a => a.Id))
        {
            string abilityName = AuditSdb.Text(ad.LocalizedNameId).Trim();
            var names = new List<string> { abilityName };
            names.AddRange(itemNamesByAbility.GetValueOrDefault(ad.Id) ?? []);
            names = names.Where(n => n.Length > 0).Distinct().ToList();
            string label = $"{ad.Id} '{abilityName}'" + (itemNamesByAbility.TryGetValue(ad.Id, out var inames) ? $" (items: {string.Join(" / ", inames.Take(3))})" : string.Empty);

            var report = walker.WalkAbility(ad.Id, followProjectiles: false, followDeployables: false);
            foreach (var chain in report.Chains)
            {
                var cmds = walker.LoadChainCommands(chain);
                var guards = new List<(string Group, uint Id)>();
                var unlocksInChain = new List<(uint CmdId, CommandType Type)>();
                var required = new List<(uint Item, uint Quantity)>();
                foreach (var (cmdId, subtype, cmd, _) in cmds)
                {
                    var type = (CommandType)subtype;
                    if (cmd != null && AptitudeGraphWalker.GetDef(cmd) is RequireHasUnlockCommandDef ru && ru.Negate != 0)
                    {
                        guards.Add((ru.UnlockType?.Trim('\0') ?? string.Empty, ru.UnlockId));
                    }
                    else if (cmd != null && AptitudeGraphWalker.GetDef(cmd) is RequireHasCertificateCommandDef rc && rc.Negate != 0)
                    {
                        guards.Add(("certificate", rc.CertificateId));
                    }
                    else if (cmd != null && AptitudeGraphWalker.GetDef(cmd) is RequireHasItemCommandDef ri && ri.Negate == 0 && ri.ItemId != 0 && unlocksInChain.Count == 0)
                    {
                        required.Add((ri.ItemId, Math.Max(1u, ri.Quantity)));
                    }
                    else if (GroupOf.ContainsKey(type))
                    {
                        typeOf[cmdId] = type;
                        unlocksInChain.Add((cmdId, type));
                    }
                }

                if (unlocksInChain.Count == 0)
                {
                    continue;
                }

                // Rule: recipe certificates
                var certCmds = unlocksInChain.Where(u => u.Type == CommandType.UnlockCerts).Select(u => u.CmdId).ToList();
                var certGuards = guards.Where(g => g.Group == "certificate").Select(g => g.Id).ToList();
                foreach (var name in names)
                {
                    var rm = Regex.Match(name, @"Recipe:?\s+L(\d+)(?:\s*&\s*L(\d+))?\s+(.+)$", RegexOptions.IgnoreCase);
                    if (certCmds.Count == 0 || !rm.Success || certCmds.All(result.ContainsKey))
                    {
                        continue;
                    }

                    var levels = new List<int> { int.Parse(rm.Groups[1].Value) };
                    if (rm.Groups[2].Success)
                    {
                        levels.Add(int.Parse(rm.Groups[2].Value));
                    }

                    string item = rm.Groups[3].Value;
                    string? key = research.Keys.Any(k => k.Item == Norm(item)) ? Norm(item) : null;
                    bool fuzzy = false;
                    if (key == null)
                    {
                        // renamed items ("Barrier MG" ↔ "Barrier HMG", "Bio Injector Rifle" ↔ "Bio Injector - Needler",
                        // "Armor Station" ↔ "Armor Supply Station"): best unique token overlap among items researched at
                        // these levels; the certificate count / guard check below must still agree.
                        var want = Tokens(item);
                        var scored = researchTokens
                            .Where(kv => levels.All(l => research.ContainsKey((kv.Key, l))))
                            .Select(kv => (kv.Key, Score: ((double)want.Intersect(kv.Value).Count() / want.Count) + (researchVariant.Contains(kv.Key) ? 0.01 : 0)))
                            .Where(x => x.Score >= 0.5)
                            .OrderByDescending(x => x.Score)
                            .ToList();
                        if (scored.Count > 0 && (scored.Count == 1 || scored[0].Score > scored[1].Score))
                        {
                            key = scored[0].Key;
                            fuzzy = true;
                        }
                    }

                    if (key == null || !levels.All(l => research.ContainsKey((key, l))))
                    {
                        continue;
                    }

                    var ordered = levels.SelectMany(l => research[(key, l)].OrderBy(v => v.K).Select(v => v.Cert)).ToList();
                    bool guardOk = certGuards.All(ordered.Contains);
                    if (ordered.Count == certCmds.Count && guardOk)
                    {
                        for (int i = 0; i < certCmds.Count; i++)
                        {
                            result.TryAdd(certCmds[i], new Entry
                            {
                                Id = certCmds[i], Group = "certificate", Ids = [ordered[i]], Rule = "recipe",
                                Evidence = $"ability {label} ↔ certificate {ordered[i]} '{certName[ordered[i]]}'" + (certGuards.Count > 0 ? $"; guard {string.Join(",", certGuards)} agrees" : string.Empty) + (fuzzy ? "; renamed item matched by tokens + certificate count" : string.Empty),
                            });
                        }

                        break;
                    }
                }

                // Rule: ingredient - a combine chain checks N ingredients (RequireHasItem) and then runs exactly N
                // GrantOwnerItem before its SpawnLoot/result: the i-th GrantOwnerItem takes the i-th ingredient
                // ("Create Undying Sun": Fusion Core + 4 components → 5 GrantOwnerItem → SpawnLoot).
                var grants = unlocksInChain.Where(u => u.Type == CommandType.GrantOwnerItem).Select(u => u.CmdId).ToList();
                if (required.Count > 0 && grants.Count == required.Count && unlocksInChain.Count == grants.Count)
                {
                    for (int i = 0; i < grants.Count; i++)
                    {
                        result.TryAdd(grants[i], new Entry
                        {
                            Id = grants[i], Group = "item", Ids = [required[i].Item], Quantity = -(int)required[i].Quantity, Rule = "ingredient",
                            Evidence = $"ability {label}: chain {chain} requires item {required[i].Item} '{AuditSdb.ItemName(required[i].Item)}' x{required[i].Quantity} (#{i + 1} of {required.Count}) and runs {grants.Count} GrantOwnerItem",
                        });
                    }
                }

                foreach (var (cmdId, type) in unlocksInChain)
                {
                    if (result.ContainsKey(cmdId))
                    {
                        continue;
                    }

                    var group = GroupOf[type];

                    // Rule: guard
                    int gi = guards.FindIndex(g => g.Group == group);
                    if (gi >= 0)
                    {
                        result[cmdId] = new Entry { Id = cmdId, Group = group, Ids = [guards[gi].Id], Rule = "guard", Evidence = $"ability {label}: chain {chain} checks {group} {guards[gi].Id} with Negate=1 before {type}" };
                        guards.RemoveAt(gi);
                        continue;
                    }

                    // Rule: description — a type-9 pickup whose description is word for word the one of a single
                    // currency resource grants that resource ("1 Accord Campaign Token" → 1 Campaign Token). The
                    // UnlockContent command next to it in the same chain is not the grant.
                    if (type == CommandType.GrantOwnerItem && itemIdsByAbility.TryGetValue(ad.Id, out var pickupIds))
                    {
                        var hits = pickupIds
                            .Where(id => roots[id].Type == 9)
                            .Select(id => (Pickup: id, Name: AuditSdb.Text(roots[id].NameId).Trim(), Res: resourcesByDescription.GetValueOrDefault(AuditSdb.Text(roots[id].DescriptionId).Trim())))
                            .Where(h => h.Res is { Count: 1 })
                            .ToList();
                        if (hits.Count > 0)
                        {
                            var h = hits[0];
                            var qm = Regex.Match(h.Name, @"^(\d+)\s+");
                            result[cmdId] = new Entry
                            {
                                Id = cmdId, Group = "item", Ids = [h.Res![0]], Quantity = qm.Success ? int.Parse(qm.Groups[1].Value) : 1, Rule = "description",
                                Evidence = $"ability {label}: pickup {h.Pickup} '{h.Name}' has the description of resource {h.Res[0]} '{AuditSdb.Text(roots[h.Res[0]].NameId).Trim()}'",
                            };
                            continue;
                        }
                    }

                    // Rule: VIP. The retail web store (2015-05-02 capture, dashboard/store_products) sells "VIP Membership" as
                    // sdb_type "statusfx", sdb_id 5262; the login UnlocksUpdate carries statusfx entries with their expiry.
                    if (type == CommandType.AddAccountGroup && names.Any(n => Regex.IsMatch(n, @"\bVIP\b")))
                    {
                        int vipSeconds = names.Select(DurationOf).FirstOrDefault(d => d > 0);
                        if (vipSeconds > 0)
                        {
                            result[cmdId] = new Entry { Id = cmdId, Group = "statusfx", Ids = [5262], DurationSeconds = vipSeconds, Rule = "vip", Evidence = $"ability {label}: VIP Membership = statusfx 5262 (retail web store product), {vipSeconds / 3600} h" };
                            continue;
                        }
                    }

                    // Rule: certificate name ("Baneclaw Boss Unlocked", "Unlock P-39 LGV Recipe" ↔ "P-39 Cobra LGV Recipe Unlocked").
                    if (type == CommandType.UnlockCerts && unlocksInChain.Count(u => u.Type == CommandType.UnlockCerts && !result.ContainsKey(u.CmdId)) == 1)
                    {
                        List<Certificate>? hit = null;
                        foreach (var name in names)
                        {
                            var bare = Regex.Replace(name, @"^Powerup:\s*", string.Empty).Trim();
                            var exact = certs.Where(c => string.Equals(certName[c.Id], bare, StringComparison.OrdinalIgnoreCase)).ToList();
                            var rr = Regex.Match(bare, @"^Unlock (.+?) Recipe$", RegexOptions.IgnoreCase);
                            if (exact.Count == 0 && rr.Success)
                            {
                                var words = Tokens(rr.Groups[1].Value);
                                exact = certs.Where(c => certName[c.Id].EndsWith("Recipe Unlocked", StringComparison.OrdinalIgnoreCase) && words.All(Tokens(certName[c.Id]).Contains)).ToList();
                            }

                            if (exact.Count == 1)
                            {
                                hit = exact;
                                break;
                            }
                        }

                        if (hit != null)
                        {
                            result[cmdId] = new Entry { Id = cmdId, Group = group, Ids = [hit[0].Id], Rule = "name", Evidence = $"ability {label} ↔ certificate {hit[0].Id} '{certName[hit[0].Id]}'" };
                            continue;
                        }
                    }

                    // Rule: name (cosmetic tables and granted items)
                    if (tables.TryGetValue(type, out var table))
                    {
                        List<uint>? ids = null;
                        string matched = string.Empty;
                        var candidates = names.SelectMany(Cores).Select(c => Regex.Replace(c, "Terrian", "Terrain")).ToList();
                        if (type == CommandType.AddAccountGroup)
                        {
                            candidates.AddRange(candidates.Select(c => "Rental " + c).ToList());
                        }

                        // Retail web store (2015-05-02 capture): authoritative name → id for the store cosmetics.
                        if (webByType.TryGetValue(type, out var web))
                        {
                            var hitCore = candidates.Distinct().FirstOrDefault(c => web.ContainsKey(Norm(c)) && web[Norm(c)].Count == 1);
                            if (hitCore != null)
                            {
                                uint webId = web[Norm(hitCore)][0];
                                bool sdbAgrees = (table.TryGetValue(hitCore.ToLowerInvariant(), out var sdbFound) || tableNorm[type].TryGetValue(Norm(hitCore), out sdbFound)) && sdbFound.Contains(webId);
                                webChecks.Add($"{type} '{hitCore}': web {webId}, SDB name match {(sdbFound == null ? "none" : string.Join(",", sdbFound))} → {(sdbAgrees ? "agree" : "DIFFER")}");
                                result[cmdId] = new Entry { Id = cmdId, Group = group, Ids = [webId], Rule = "web", Evidence = $"ability {label} ↔ retail web store product '{hitCore}' = {group} {webId} (2015-05-02 capture)" };
                                continue;
                            }
                        }

                        foreach (var core in candidates.Distinct())
                        {
                            // exact name, then spacing/case-insensitive ("Sideswipe" ↔ "Side Swipe"), then same words in
                            // another order ("Helmet Model 5.2" ↔ "Model 5.2 Helmet")
                            if (table.TryGetValue(core.ToLowerInvariant(), out var found)
                                || (tableNorm[type].TryGetValue(Norm(core), out found) && found.Count > 0)
                                || (tableTokens[type].TryGetValue(TokenKey(core), out found) && found.Count > 0))
                            {
                                // A granted item must be unambiguous; resources (type 0) win over same-named powerups.
                                if (type == CommandType.AddAccountGroup && found.Count > 1)
                                {
                                    found = [found.Min()];
                                }

                                // never grant the activating item itself back
                                var ownIds = itemIdsByAbility.GetValueOrDefault(ad.Id) ?? [];
                                bool sameNameAsOwn = itemNamesByAbility.TryGetValue(ad.Id, out var own) && own.Any(o => string.Equals(o, core, StringComparison.OrdinalIgnoreCase));
                                // ... unless the activating item is itself the reusable item ("Rental A-10 Mamba LGV" 139134,
                                // type 7/83): the rental then unlocks itself for the duration.
                                bool selfReusable = found.Count > 0 && found.All(id => ownIds.Contains(id) && roots[id].Type == 7 && roots[id].ItemSubtype is 81 or 83 or 89 or 3709);
                                if (type == CommandType.AddAccountGroup && !selfReusable && (sameNameAsOwn || found.Any(ownIds.Contains)))
                                {
                                    continue;
                                }

                                if (type == CommandType.GrantOwnerItem)
                                {
                                    found = found.Where(id => !ownIds.Contains(id)).ToList();
                                    if (sameNameAsOwn)
                                    {
                                        // pickup pattern: a type-9 powerup grants the real item of the same name
                                        // (Firefall Cash 143110 → resource 143099); only for a single grant in the chain
                                        found = found.Where(id => roots[id].Type != 9).ToList();
                                        if (ownIds.Any(id => roots[id].Type != 9) || unlocksInChain.Count(u => u.Type == CommandType.GrantOwnerItem) != 1)
                                        {
                                            continue;
                                        }
                                    }

                                    if (found.Count > 1)
                                    {
                                        var resources = found.Where(id => roots[id].Type == 0).ToList();
                                        found = resources.Count == 1 ? resources : [];
                                    }

                                    if (found.Count == 0)
                                    {
                                        continue;
                                    }
                                }

                                ids = found;
                                matched = core;
                                break;
                            }
                        }

                        if (ids != null)
                        {
                            int duration = 0;
                            if (type == CommandType.AddAccountGroup)
                            {
                                duration = names.Select(DurationOf).FirstOrDefault(d => d > 0);
                            }

                            int quantity = 1;
                            if (type == CommandType.GrantOwnerItem)
                            {
                                var qm = names.Select(n => Regex.Match(n, @"\s+x(\d+)$", RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success);
                                quantity = qm != null ? int.Parse(qm.Groups[1].Value) : 1;
                            }

                            result[cmdId] = new Entry { Id = cmdId, Group = type == CommandType.UnlockContent ? "emotes" : group, Ids = ids, Rule = "name", Quantity = quantity, DurationSeconds = duration, Evidence = $"ability {label} ↔ {group} {string.Join(",", ids)} named '{matched}'" + (duration > 0 ? $", {duration / 3600} h" : string.Empty) };
                            continue;
                        }
                    }

                    // Rule: distinctive word (rentals only): "Cheetah LGV Rental Membership, 1 day" ↔ the only reusable
                    // vehicle/pad/pet whose name contains "Cheetah" ("Cheetah Model S" 118778).
                    if (type == CommandType.AddAccountGroup)
                    {
                        var generic = new HashSet<string> { "lgv", "mgv", "rental", "membership", "day", "days", "hour", "hours", "glider", "gliderpad", "pad", "powerup", "unlock", "consumable", "contract", "activate", "reusable", "pet", "leash", "calldown" };
                        var distinct = names.SelectMany(Cores)
                            .Select(c => Regex.Split(c.ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 2 && !generic.Contains(t) && !Regex.IsMatch(t, "^[0-9]+$")).ToHashSet())
                            .Where(s => s.Count > 0)
                            .Select(s => (Tokens: s, Hits: reusableItems.Where(r => !(itemIdsByAbility.GetValueOrDefault(ad.Id)?.Contains(r.Id) ?? false) && s.All(t => r.Tokens.Contains(t))).Select(r => r.Id).Distinct().ToList()))
                            .FirstOrDefault(x => x.Hits.Count == 1);
                        int seconds = names.Select(DurationOf).FirstOrDefault(d => d > 0);
                        if (distinct.Hits != null && seconds > 0)
                        {
                            result[cmdId] = new Entry { Id = cmdId, Group = group, Ids = distinct.Hits, Rule = "name", DurationSeconds = seconds, Evidence = $"ability {label} ↔ the only reusable item with '{string.Join(" ", distinct.Tokens)}' in its name: {distinct.Hits[0]} '{AuditSdb.ItemName(distinct.Hits[0])}', {seconds / 3600} h" };
                            continue;
                        }
                    }

                    unresolved.TryAdd(cmdId, (type, label));
                }
            }
        }

        // Rental activation items whose AbilityModule points at an ability that is missing from the retail SDB
        // (e.g. 142257 "Activate Reusable Jump Pad 7 Day" → 41663): same effect as their siblings (AddAccountGroup →
        // time-limited cache_item_unlocks of the reusable item), resolved from the item name.
        var rentals = new List<object>();
        var missingAbilityItems = new List<string>();
        foreach (var m in modules.Values.Where(m => m.AbilityChainId != 0 && !abilities.ContainsKey(m.AbilityChainId) && roots.ContainsKey(m.Id)).OrderBy(m => m.Id))
        {
            var itemName = AuditSdb.Text(roots[m.Id].NameId).Trim();
            missingAbilityItems.Add($"item {m.Id} '{itemName}' (type {roots[m.Id].Type}/{roots[m.Id].ItemSubtype}) → missing ability {m.AbilityChainId}");
            var dm = Regex.Match(itemName, @"(\d+)[\s-]*(day|hour)s?\b", RegexOptions.IgnoreCase);
            if (!dm.Success || !Regex.IsMatch(itemName, "Activate|Rental", RegexOptions.IgnoreCase))
            {
                continue;
            }

            var table = tables[CommandType.AddAccountGroup];
            var cands = Cores(itemName).Select(c => Regex.Replace(c, "Terrian", "Terrain")).ToList();
            cands.AddRange(cands.Select(c => "Rental " + c).ToList());
            var hit = cands.Select(c => table.GetValueOrDefault(c.ToLowerInvariant())).FirstOrDefault(f => f != null && !f.Contains(m.Id));
            if (hit != null)
            {
                int seconds = int.Parse(dm.Groups[1].Value) * (dm.Groups[2].Value.ToLowerInvariant() == "day" ? 86400 : 3600);
                rentals.Add(new { item = m.Id, missing_ability = m.AbilityChainId, unlock = hit.Min(), duration_seconds = seconds, evidence = $"item '{itemName}' ↔ reusable item {hit.Min()} '{AuditSdb.ItemName(hit.Min())}'" });
            }
        }

        var repoRoot = Path.GetDirectoryName(Path.GetDirectoryName(AuditSdb.OutDir))!;
        File.WriteAllText(Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed", "rental_items.json"), JsonSerializer.Serialize(rentals, new JsonSerializerOptions { WriteIndented = true }));
        var todoJson = Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Todo", "aptgss_UnlockCertsCommandDef.json");
        if (File.Exists(todoJson))
        {
            foreach (var el in JsonDocument.Parse(File.ReadAllText(todoJson)).RootElement.EnumerateArray())
            {
                if (el.TryGetProperty("cert_id", out var certId) && el.TryGetProperty("id", out var idEl))
                {
                    uint cid = idEl.GetUInt32();
                    result[cid] = new Entry { Id = cid, Group = "certificate", Ids = [certId.GetUInt32()], Rule = "json", Evidence = "aptgss_UnlockCertsCommandDef.json cert_id" };
                }
            }
        }

        foreach (var k in result.Keys)
        {
            unresolved.Remove(k);
        }

        var jsonDir = Path.Combine(repoRoot, "UdpHosts", "GameServer", "StaticDB", "CustomData", "Reconstructed");
        Directory.CreateDirectory(jsonDir);
        File.WriteAllText(Path.Combine(jsonDir, "unlock_params.json"), JsonSerializer.Serialize(result.Values.OrderBy(e => e.Id), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower }));

        var sb = new StringBuilder("# Unlock command reconstruction (generated)\n\nGenerated by `UnlockReconstructionTests` from the retail client SDB. Output: `UdpHosts/GameServer/StaticDB/CustomData/Reconstructed/unlock_params.json`.\n\n");
        sb.Append("| Command | Resolved | Unresolved | by guard | by recipe | by name | by ingredient | by description | by json | by web store | by vip |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var t in GroupOf.Keys)
        {
            var r = result.Values.Where(e => typeOf.TryGetValue(e.Id, out var et) ? et == t : e.Group == GroupOf[t]).ToList();
            sb.Append($"| {t} | {r.Count} | {unresolved.Values.Count(u => u.Type == t)} | {r.Count(e => e.Rule == "guard")} | {r.Count(e => e.Rule == "recipe")} | {r.Count(e => e.Rule == "name")} | {r.Count(e => e.Rule == "ingredient")} | {r.Count(e => e.Rule == "description")} | {r.Count(e => e.Rule == "json")} | {r.Count(e => e.Rule == "web")} | {r.Count(e => e.Rule == "vip")} |\n");
        }

        sb.Append($"\n## Retail web store cross-check\n\n{webChecks.Count(c => c.EndsWith("agree"))} of {webChecks.Count} web-store names agree with the SDB name match.\n\n");
        foreach (var c in webChecks)
        {
            sb.Append($"- {c}\n");
        }

        sb.Append("\n## Resolved\n\n");
        foreach (var e in result.Values.OrderBy(e => e.Group).ThenBy(e => e.Id))
        {
            sb.Append($"- {e.Group} cmd {e.Id} → {string.Join(",", e.Ids)} ({e.Rule}: {e.Evidence})\n");
        }

        sb.Append("\n## Items whose activation ability is missing from the retail SDB\n\n");
        foreach (var line in missingAbilityItems)
        {
            sb.Append($"- {line}\n");
        }

        sb.Append("\n## Unresolved (no evidence in the client data)\n\n");
        foreach (var (id, u) in unresolved.OrderBy(u => u.Value.Type).ThenBy(u => u.Key))
        {
            sb.Append($"- {u.Type} cmd {id} — ability {u.Ability}\n");
        }

        File.WriteAllText(Path.Combine(AuditSdb.OutDir, "UNLOCK_RECONSTRUCTION.md"), sb.ToString());
        Assert.NotEmpty(result);
    }
}
