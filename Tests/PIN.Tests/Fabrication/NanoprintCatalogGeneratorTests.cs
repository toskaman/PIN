using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FauFau.Formats;
using GameServer.StaticDB.Records.dbfabrication;
using GameServer.StaticDB.Records.dbitems;
using GameServer.StaticDB.Records.dblocalization;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Fabrication;

/// <summary>
/// Turns the retail client's own blueprint tables into the nanoprinter catalogue the classic
/// panel is driven from, so every name, build time, queue size, crystite price and ingredient
/// list the player sees is Red 5's, not a hand-written guess.
///
/// The panel's look and rules are the 0.7/0.8 open beta ones; the catalogue behind it is the
/// real data that shipped in clientdb.sd2. Output: Lib/Shared.Common/ClassicCrafting/Data/nanoprints.json.
/// </summary>
[Collection("StaticDB")]
public class NanoprintCatalogGeneratorTests
{
    private const string SdbPath = @"E:\SteamLibrary\steamapps\common\Firefall\system\db\clientdb.sd2";
    private static readonly string SolutionRoot = global::PIN.Tests.RepoPaths.Root;

    /// <summary>Blueprint_Types rows that the nanoprinter's build tab is allowed to show.</summary>
    private static readonly byte[] BuildableTypes = { 1, 3, 4 };

    private readonly ITestOutputHelper _output;

    public NanoprintCatalogGeneratorTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void GenerateNanoprintCatalogFromClientDb()
    {
        if (!File.Exists(SdbPath))
        {
            _output.WriteLine("SDB not found at: " + SdbPath);
            return;
        }

        var sdb = new StaticDB();
        sdb.Read(SdbPath);

        // A localised string can appear several times; only some rows carry the English column,
        // so take the first row that actually has text rather than simply the first row.
        //
        // PIN RECONSTRUCTION (bug fix, 21/09): about a third of dbitems::RootItem's names come
        // back from dblocalization::LocalizedText.English with 2-4 raw control bytes glued onto
        // the front - e.g. "	Cryo Bolt", "Rage of the Earth". Verified this is a
        // length-prefixed encoding, not noise: the LAST header byte's ordinal always equals the
        // exact UTF-8 byte length of the real name that follows it (checked against all 511 such
        // rows this generator produced before this fix, zero exceptions). Whatever wrote English
        // for these particular rows evidently stored a short Pascal-style string (one or two flag
        // bytes, then a length byte, then the bytes) and something upstream of here - StaticDB's
        // own column reader, or the SDB itself - is handing back the length-prefix header as part
        // of the string instead of stopping before it. Fixing it at the SDB-reader layer would
        // touch every other caller of LocalizedText.English across the repo (missions, thumper
        // research, gear surveys, ...) with no way to verify all of them from here; stripping it
        // at the one place that turns this table into nanoprints.json is the narrow, verifiable
        // fix for what the player actually sees in the crafting panel.
        var loc = SdbTableLoader.Load<LocalizedText>(sdb, "dblocalization::LocalizedText")
            .GroupBy(l => l.Id)
            .ToDictionary(
                g => g.Key,
                g => CleanLocalizedText(
                    g.Select(l => l.English?.Trim() ?? string.Empty)
                     .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? string.Empty));

        var rootItems = SdbTableLoader.Load<RootItem>(sdb, "dbitems::RootItem")
            .GroupBy(r => r.SdbId)
            .ToDictionary(g => g.Key, g => g.First());

        var resourceTypes = SdbTableLoader.Load<Resource_Types>(sdb, "dbitems::Resource_Types")
            .GroupBy(r => r.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var recipes = SdbTableLoader.Load<Recipe>(sdb, "dbfabrication::Recipe");
        var blueprints = SdbTableLoader.Load<Blueprints>(sdb, "dbitems::Blueprints");
        var blueprintItems = SdbTableLoader.Load<Blueprint_Items>(sdb, "dbitems::Blueprint_Items");
        var blueprintResources = SdbTableLoader.Load<Blueprint_Resources>(sdb, "dbitems::Blueprint_Resources");

        var itemInputs = blueprintItems.Where(b => b.IsOutput == 0)
            .GroupBy(b => b.BlueprintId)
            .ToDictionary(g => g.Key, g => g.ToList());
        // Most rows leave MainOutputItemId at the placeholder and declare the real output as a
        // Blueprint_Items row flagged IsOutput; without this the catalogue loses 2,500 prints.
        var itemOutputs = blueprintItems.Where(b => b.IsOutput != 0)
            .GroupBy(b => b.BlueprintId)
            .ToDictionary(g => g.Key, g => g.First().ItemType);
        var resourceInputs = blueprintResources.Where(b => b.IsOutput == 0)
            .GroupBy(b => b.BlueprintId)
            .ToDictionary(g => g.Key, g => g.ToList());

        string Localized(uint id) => loc.TryGetValue(id, out var v) && !string.IsNullOrWhiteSpace(v) ? v : string.Empty;

        string ItemName(uint sdbId) => rootItems.TryGetValue(sdbId, out var item) ? Localized(item.NameId) : string.Empty;

        string ResourceName(uint typeId) => resourceTypes.TryGetValue(typeId, out var rt) ? Localized(rt.LocalizedNameId) : string.Empty;

        // Crystite is an ordinary item input on every blueprint; the panel shows it as the price
        // rather than as an ingredient plate, exactly as the open beta printer did.
        var crystiteId = rootItems.Values
            .Where(r => string.Equals(Localized(r.NameId), "Crystite", StringComparison.OrdinalIgnoreCase))
            .Select(r => r.SdbId)
            .DefaultIfEmpty(10u)
            .First();

        // dbfabrication::Recipe's ItemType column is 10 on 224 of the 285 rows, including every
        // ability and most weapons, so it cannot be trusted to sort the printing catalogue. The
        // client's own item table can: look the recipe's name up among the named RootItems and
        // take that item's real Type. "Plasma Cannon" is then a weapon because the game says so,
        // not because of a keyword list written here.
        // The recipe item itself is also a RootItem with the same name (Type 24, FabricationRecipe),
        // as is its blueprint (Type 12). Those describe the paperwork, not the product, so they are
        // left out and the name resolves to the thing that actually comes off the printer.
        byte[] paperwork = [0, 12, 24];
        var itemsByName = rootItems.Values
            .Where(r => !paperwork.Contains(r.Type))
            .Select(r => new { Name = Localized(r.NameId), Item = r })
            .Where(r => !string.IsNullOrWhiteSpace(r.Name))
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Item).ToList(), StringComparer.OrdinalIgnoreCase);

        // An item's Type does not separate weapons from abilities cleanly - most ability modules
        // are typed FrameModule - so ask the tables that define them instead.
        var weaponIds = SdbTableLoader.Load<Weapons>(sdb, "dbitems::Weapons").Select(w => w.Id).ToHashSet();
        var abilityIds = SdbTableLoader.Load<AbilityModule>(sdb, "dbitems::AbilityModule").Select(a => a.Id).ToHashSet();
        _output.WriteLine("dbitems::Weapons ids: " + weaponIds.Count + ", dbitems::AbilityModule ids: " + abilityIds.Count);

        var entries = new List<CatalogEntry>();
        var skippedUnnamed = 0;
        var keptForClientNaming = 0;

        foreach (var bp in blueprints.OrderBy(b => b.Id))
        {
            var isResearch = bp.BlueprintType == 2;
            if (!isResearch && !BuildableTypes.Contains(bp.BlueprintType))
            {
                continue;
            }

            var outputItemId = bp.MainOutputItemId;
            var name = ItemName(outputItemId);
            if (string.IsNullOrWhiteSpace(name) && itemOutputs.TryGetValue(bp.Id, out var declaredOutput))
            {
                outputItemId = declaredOutput;
                name = ItemName(outputItemId);
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                // Most of these rows produce nothing at all: their output is item 0, the null
                // item, with ApprovalState 0. There is no name to find because there is no
                // product. A row that does name a real item but has no string for it is kept
                // with an empty name - the client is asked to name it at runtime, and drops it
                // if it cannot (see MPU.lua, lf.ResolveName).
                if (outputItemId == 0 || !rootItems.ContainsKey(outputItemId) || rootItems[outputItemId].Type == 255)
                {
                    skippedUnnamed++;
                    continue;
                }

                keptForClientNaming++;
            }

            if (ShouldExcludeFromPrinter(name))
            {
                continue;
            }

            itemInputs.TryGetValue(bp.Id, out var items);
            resourceInputs.TryGetValue(bp.Id, out var resources);

            var crystite = items?.Where(i => i.ItemType == crystiteId).Sum(i => (long)i.RsrcQuantity) ?? 0;

            var entry = new CatalogEntry
            {
                BlueprintId = bp.Id,
                Name = name,
                Category = CategoryFor(rootItems, outputItemId),
                BlueprintType = bp.BlueprintType,
                OutputItemSdbId = outputItemId,
                BuildTimeSeconds = bp.BuildTimeSecs,
                MaxParallel = bp.MaxParallel,
                ResearchBlueprintId = bp.ResearchBlueprintId,
                CrystiteCost = (uint)Math.Min(crystite, uint.MaxValue),
            };

            if (items != null)
            {
                foreach (var i in items.Where(i => i.ItemType != crystiteId))
                {
                    var ingredientName = ItemName(i.ItemType);
                    if (string.IsNullOrWhiteSpace(ingredientName))
                    {
                        continue;
                    }

                    entry.ItemInputs.Add(new CatalogItemInput
                    {
                        ItemSdbId = i.ItemType,
                        Name = ingredientName,
                        Quantity = i.RsrcQuantity,
                    });
                }
            }

            if (resources != null)
            {
                foreach (var r in resources)
                {
                    var resourceName = ResourceName(r.ItemType);
                    if (string.IsNullOrWhiteSpace(resourceName))
                    {
                        continue;
                    }

                    entry.ResourceInputs.Add(new CatalogResourceInput
                    {
                        ResourceTypeId = r.ItemType,
                        Name = resourceName,
                        Quantity = r.RsrcQuantity,
                        Required = r.IsRequired != 0,
                        Stat = r.ResourceStat,
                    });
                }
            }

            entries.Add(entry);
        }

        _output.WriteLine("LocalizedText ids: " + loc.Count + ", with English text: " + loc.Count(kv => !string.IsNullOrWhiteSpace(kv.Value)));
        _output.WriteLine("RootItem ids: " + rootItems.Count + ", with a resolvable name: " + rootItems.Count(kv => !string.IsNullOrWhiteSpace(Localized(kv.Value.NameId))));
        // Diagnostics for the rows that dropped out, so it stays visible whether the catalogue is
        // missing real content or only the placeholder rows Red 5 left in the shipped DB.
        var unnamedSamples = 0;
        foreach (var bp in blueprints.Where(b => b.BlueprintType == 2 || BuildableTypes.Contains(b.BlueprintType)).OrderBy(b => b.Id))
        {
            var outId = bp.MainOutputItemId;
            if (!string.IsNullOrWhiteSpace(ItemName(outId)))
            {
                continue;
            }

            if (itemOutputs.TryGetValue(bp.Id, out var declared) && !string.IsNullOrWhiteSpace(ItemName(declared)))
            {
                continue;
            }

            if (unnamedSamples++ >= 15)
            {
                break;
            }

            var known = rootItems.TryGetValue(outId, out var root);
            _output.WriteLine("  unnamed BP#" + bp.Id + " type=" + bp.BlueprintType + " out=" + outId
                + " inRootItem=" + known + (known ? " nameId=" + root!.NameId + " itemType=" + root.Type : string.Empty)
                + " declaredOut=" + (itemOutputs.TryGetValue(bp.Id, out var d) ? d.ToString() : "none"));
        }

        // dbfabrication::Recipe is the retail printing catalogue: the same idea as a nanoprint, and
        // the only place where most of the client's craftable gear still carries a name and a
        // price. A recipe names no fixed ingredient list because the player chooses which
        // resources to feed it - which is how both the retail printer and the 0.8 nanoprinter
        // worked - so these entries carry their crystite cost and nothing invented beyond it.
        var recipeIdBase = 2000000u;
        var recipesKept = 0;
        foreach (var recipe in recipes.OrderBy(r => r.Id))
        {
            var name = Localized(recipe.LocalizedNameId);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = ItemName(recipe.ItemType);
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var id = recipeIdBase + recipe.Id;
            if (entries.Any(e => e.BlueprintId == id))
            {
                continue;
            }

            if (ShouldExcludeFromPrinter(name))
            {
                continue;
            }

            entries.Add(new CatalogEntry
            {
                BlueprintId = id,
                Name = name,
                // A recipe's ItemType is the ItemType enum itself, not an item id: 1 Weapon,
                // 2 Chassis, 10 FrameModule and so on. That is what sorts the printing
                // catalogue into the nanoprinter's headings.
                Category = CategoryForRecipe(name, recipe.ItemType, itemsByName, weaponIds, abilityIds),
                BlueprintType = 3,
                OutputItemSdbId = ResolveRecipeOutputItemId(name, recipe.ItemType, itemsByName, weaponIds, abilityIds),
                BuildTimeSeconds = (uint)Math.Max(0, Math.Round(recipe.BaseBuildTime)),
                MaxParallel = (byte)Math.Clamp(recipe.BuildMax == 0 ? 1 : recipe.BuildMax, 1u, 255u),
                ResearchBlueprintId = 0,
                CrystiteCost = recipe.BuildCost,
                MinQuality = recipe.ResultMinQuality,
                MaxQuality = recipe.ResultMaxQuality,
                RequiredLevel = recipe.BaseLevel,
            });
            recipesKept++;
        }

        // ------------------------------------------------------------------
        // The 1.7 gear, brought into the 0.8 printer.
        //
        // Retail kept the items but not the economy: only 24 objects in the whole DB still carry
        // the Mass / Power / CPU attributes the classic fitting budgets were built on, and they
        // are PvP leftovers. So these entries take their identity from the client - name, type,
        // output item, progression tier - and their COST from the open beta's own curve. Those
        // costs are derived, not extracted, and every entry says so (`derived: true`).
        //
        // One print per distinct piece of gear, the way the classic printer worked: you printed
        // "Plasma Cannon" and the quality came out of the resources you fed it, rather than
        // picking one of fifteen level variants off a list.
        // ------------------------------------------------------------------
        var tierStage = SdbTableLoader.Load<TierRecord>(sdb, "dbitems::Tier")
            .GroupBy(t => t.Id)
            .ToDictionary(g => g.Key, g => g.First().Stage);

        byte[] gearTypes = [1, 2, 3, 4, 5, 6, 10, 11];
        var alreadyListed = entries
            .Select(e => e.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var gear = rootItems.Values
            .Where(r => gearTypes.Contains(r.Type) && r.ApprovalState == 1 && r.IsReferenced != 0)
            .Select(r => new { Item = r, Name = Localized(r.NameId) })
            .Where(r => !string.IsNullOrWhiteSpace(r.Name) && !ShouldExcludeFromPrinter(r.Name))
            .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var derivedIdBase = 3000000u;
        var derivedKept = 0;
        foreach (var group in gear)
        {
            if (alreadyListed.Contains(group.Key))
            {
                // The real printing catalogue already offers it; the authentic row wins.
                continue;
            }

            // The base version of the piece: the lowest level it exists at, so the print is what
            // a player would start from and the 3D model is the plain one.
            var representative = group
                .OrderBy(r => r.Item.RequiredLevel)
                .ThenBy(r => r.Item.SdbId)
                .First().Item;

            var stage = ClassicStageFor(representative, tierStage);
            var category = CategoryForItemType(representative.Type);

            var entry = new CatalogEntry
            {
                BlueprintId = derivedIdBase + representative.SdbId,
                Name = group.Key,
                Category = category,
                BlueprintType = 3,
                OutputItemSdbId = representative.SdbId,
                BuildTimeSeconds = ClassicDurationForStage(stage, representative.RequiredLevel),
                MaxParallel = ClassicParallelForStage(stage, representative.RequiredLevel),
                ResearchBlueprintId = 0,
                CrystiteCost = ClassicCrystiteForStage(stage, representative.RequiredLevel),
                RequiredLevel = representative.RequiredLevel,
                Stage = stage,
                IsDerived = true,
            };

            foreach (var (variant, quantity) in ClassicResourceMix(category, stage, representative.RequiredLevel))
            {
                entry.ResourceInputs.Add(new CatalogResourceInput
                {
                    ResourceTypeId = variant.ResourceId,
                    Name = variant.Name,
                    Quantity = quantity,
                    Required = true,
                    Stat = 0,
                });
            }

            entries.Add(entry);
            derivedKept++;
        }

        _output.WriteLine("1.7 gear bridged in: " + derivedKept + " of " + gear.Count + " distinct pieces");
        _output.WriteLine("  by stage: " + string.Join(", ", entries.Where(e => e.IsDerived)
            .GroupBy(e => e.Stage).OrderBy(g => g.Key).Select(g => "I".PadRight((int)g.Key, 'I') + "=" + g.Count())));
        _output.WriteLine("  by category: " + string.Join(", ", entries.Where(e => e.IsDerived)
            .GroupBy(e => e.Category).OrderByDescending(g => g.Count()).Select(g => g.Key + "=" + g.Count())));

        _output.WriteLine("Printing recipes read: " + recipes.Count + ", kept " + recipesKept);
        _output.WriteLine("Blueprints read: " + blueprints.Count);
        _output.WriteLine("Kept with no server-side name, for the client to resolve: " + keptForClientNaming);
        _output.WriteLine("Catalogue entries: " + entries.Count + " (skipped " + skippedUnnamed + " with no output name)");
        _output.WriteLine("  research rows: " + entries.Count(e => e.BlueprintType == 2));
        foreach (var group in entries.GroupBy(e => e.Category).OrderByDescending(g => g.Count()))
        {
            _output.WriteLine("  " + group.Key + ": " + group.Count());
        }

        var outDir = Path.Combine(SolutionRoot, "Lib", "Shared.Common", "ClassicCrafting", "Data");
        Directory.CreateDirectory(outDir);
        var outPath = Path.Combine(outDir, "nanoprints.json");
        File.WriteAllText(outPath, Serialize(entries), new UTF8Encoding(false));
        _output.WriteLine("Wrote " + outPath);

        Assert.NotEmpty(entries);
        Assert.Contains(entries, e => e.CrystiteCost > 0);
        Assert.Contains(entries, e => e.ItemInputs.Count > 0);
        Assert.All(entries, e => Assert.True(e.OutputItemSdbId > 0 || !string.IsNullOrWhiteSpace(e.Name)));
    }

    /// <summary>
    /// The shipped tables still carry Red 5's own scratch rows - "Tutorial Recipe 3",
    /// "TEST WPN L50", "Generic Recipe Example". They were never reachable in game and have no
    /// place in the printer's tree.
    /// </summary>
    private static bool IsDeveloperRow(string name)
    {
        string[] markers = ["test", "example", "tutorial", "placeholder", "dummy", "deprecated", "do not use"];
        return markers.Any(m => name.Contains(m, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Vending-machine currency, e.g. "Cracked Silver Vending Token" (item 92785 - a vendor
    /// token loot-table reward per research/firefall_1962/vendor_token_*, never a player-crafted
    /// good). The authentic dbitems::Blueprints rows carry no developer/creature/currency
    /// filtering of their own, which is how this one reached the live catalogue.
    /// </summary>
    private static bool IsCurrencyRow(string name)
    {
        return HasWord(name, "Vending Token");
    }

    /// <summary>The one filter every catalogue-building path should apply before keeping a row.</summary>
    private static bool ShouldExcludeFromPrinter(string name)
    {
        return !string.IsNullOrWhiteSpace(name)
               && (IsDeveloperRow(name) || IsCreatureRow(name) || IsCurrencyRow(name));
    }

    private static string CategoryFor(IReadOnlyDictionary<uint, RootItem> rootItems, uint sdbId)
    {
        return rootItems.TryGetValue(sdbId, out var item) ? CategoryForItemType(item.Type) : "Equipment";
    }

    /// <summary>
    /// Sorts a printing recipe by the real item it prints. "Assault Rifle Tier 3" is looked up as
    /// "Assault Rifle" among the client's named items, and that item's Type decides the heading.
    /// </summary>
    private static string CategoryForRecipe(
        string recipeName,
        uint declaredType,
        IReadOnlyDictionary<string, List<RootItem>> itemsByName,
        IReadOnlySet<uint> weaponIds,
        IReadOnlySet<uint> abilityIds)
    {
        foreach (var candidate in NameCandidates(recipeName))
        {
            if (!itemsByName.TryGetValue(candidate, out var matches))
            {
                continue;
            }

            if (matches.Any(m => weaponIds.Contains(m.SdbId)))
            {
                return "Weapons";
            }

            if (matches.Any(m => abilityIds.Contains(m.SdbId)))
            {
                return "Abilities";
            }

            var type = matches.GroupBy(m => m.Type).OrderByDescending(g => g.Count()).First().Key;
            return CategoryForItemType(type);
        }

        // A loose prefix match was tried here and had to go: it put "Chassis" under Abilities and
        // "Crystite" under Weapons by latching onto unrelated items that merely start the same way.
        // An unmatched recipe keeps its declared type rather than being guessed at.
        return declaredType == 0 ? "Equipment" : CategoryForItemType(declaredType);
    }

    /// <summary>
    /// A recipe's own ItemType column is the ItemType ENUM (1 Weapon, 2 Chassis, 10
    /// FrameModule...), not an item id - CategoryForRecipe above already knows this and resolves
    /// the real item by name instead. The output id used to skip that step and store the enum
    /// value directly, which happened to collide with Crystite's own item id (10) on 223 recipes
    /// - "Chassis Tier 1", every ability tier, and so on - so claiming any of them handed the
    /// player raw Crystite instead of the item the recipe was named for. This reuses the exact
    /// lookup CategoryForRecipe already trusts, so a recipe that already sorts into the right
    /// heading also now produces the right item.
    /// </summary>
    private static uint ResolveRecipeOutputItemId(
        string recipeName,
        uint declaredType,
        IReadOnlyDictionary<string, List<RootItem>> itemsByName,
        IReadOnlySet<uint> weaponIds,
        IReadOnlySet<uint> abilityIds)
    {
        foreach (var candidate in NameCandidates(recipeName))
        {
            if (!itemsByName.TryGetValue(candidate, out var matches))
            {
                continue;
            }

            var weapon = matches.FirstOrDefault(m => weaponIds.Contains(m.SdbId));
            if (weapon != null)
            {
                return weapon.SdbId;
            }

            var ability = matches.FirstOrDefault(m => abilityIds.Contains(m.SdbId));
            if (ability != null)
            {
                return ability.SdbId;
            }

            // Several items can share a name (per-level variants); take the lowest-level one,
            // the same "what a player would start from" rule the 1.7 gear bridge uses below.
            return matches.OrderBy(m => m.RequiredLevel).ThenBy(m => m.SdbId).First().SdbId;
        }

        // No real item carries this name. Output 0 rather than the misleading enum value:
        // FabricationService already treats a zero output as "nothing to grant" (see
        // ClaimNanoprintJob) instead of granting the wrong thing.
        return 0;
    }

    /// <summary>
    /// Strips the raw length-prefix header dbitems/dblocalization sometimes leaves on the front
    /// of an English string (see the comment where this is called). A header is 1-4 leading bytes
    /// below 0x20; its last byte's ordinal must equal the exact UTF-8 byte length of what follows,
    /// or this is not that pattern and the string is returned untouched - real text starting with
    /// a genuine control character has never been observed here, so this never fires on anything
    /// but the corrupted rows it was written for.
    /// </summary>
    private static string CleanLocalizedText(string s)
    {
        if (string.IsNullOrEmpty(s) || s[0] >= (char)0x20)
        {
            return s;
        }

        for (var headerLength = 1; headerLength < s.Length && headerLength <= 4; headerLength++)
        {
            var lengthByte = s[headerLength - 1];
            var rest = s.Substring(headerLength);
            if (lengthByte == (char)System.Text.Encoding.UTF8.GetByteCount(rest))
            {
                return rest;
            }
        }

        return s;
    }

    /// <summary>The recipe name, then the same name with its trailing tier or mark stripped.</summary>
    private static IEnumerable<string> NameCandidates(string name)
    {
        yield return name;

        var trimmed = System.Text.RegularExpressions.Regex.Replace(
            name,
            @"\s*(Tier|Mk\.?|Mark|Level)\s*[IVXLC0-9]+\s*$",
            string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();

        if (!string.Equals(trimmed, name, StringComparison.Ordinal) && trimmed.Length > 0)
        {
            yield return trimmed;
        }
    }

    /// <summary>
    /// Creature and NPC gear: real rows, but never printable by a player. "NPC"/"MONSTER" show
    /// up both as a prefix ("NPC Turret") and embedded mid-name ("Accord - BattleLab Guard NPC",
    /// "CORAL - NPC Thin Civilian 01") - 52 of these reached the live catalogue under a
    /// StartsWith-only check before this was widened to match the whole name.
    /// </summary>
    private static bool IsCreatureRow(string name)
    {
        return HasWord(name, "MONSTER")
               || HasWord(name, "NPC")
               || name.StartsWith("DEV ", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whole-word match: a plain Contains would also hit real gear that merely contains the
    /// marker as part of a longer word ("Eventide" containing "event", "Crater" containing
    /// "crate" - both already burned a first pass at this audit).
    /// </summary>
    private static bool HasWord(string haystack, string word)
    {
        var index = 0;
        while ((index = haystack.IndexOf(word, index, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var beforeOk = index == 0 || !char.IsLetterOrDigit(haystack[index - 1]);
            var afterIndex = index + word.Length;
            var afterOk = afterIndex >= haystack.Length || !char.IsLetterOrDigit(haystack[afterIndex]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            index++;
        }

        return false;
    }

    /// <summary>
    /// Stage I to IV for a retail item. dbitems::Tier carries a Stage column that lines up with
    /// the classic stages exactly, but 14,833 of the 15,478 playable pieces sit on tier 8,
    /// "Unstaged", so it only answers for a minority. The rest fall back to retail's own tier
    /// structure, which is level bands of ten.
    /// </summary>
    private static uint ClassicStageFor(RootItem item, IReadOnlyDictionary<uint, int> tierStage)
    {
        if (tierStage.TryGetValue(item.TierId, out var stage) && stage >= 1 && stage <= 4)
        {
            return (uint)stage;
        }

        return item.RequiredLevel switch
        {
            <= 10 => 1,
            <= 20 => 2,
            <= 30 => 3,
            _ => 4,
        };
    }

    // The open beta's own figures, taken from the classic Stage I to IV reference prints. Every
    // piece above level 30 used to land in Stage IV and pay the exact same 10000/28800s/x1 no
    // matter whether it was level 31 or level 90 - see nanoprinter-perf.md, "balance round": of
    // the 297 Stage IV items in the live catalogue, 205 sit at level 40 (which is what the
    // reference value was really calibrated for) but the rest range from 31 to 50, all paying
    // the level-40 price. Rather than invent a new economy for them, ClassicStageIVScale below
    // extends the exact per-10-level growth rate the table already shows between Stage III
    // (level 30) and Stage IV (level 40) - a factor of 4 for crystite and duration, 0.5 for
    // parallel slots - past level 40 instead of flattening it. Stages I-III are untouched.
    private static uint ClassicCrystiteForStage(uint stage, uint level) => stage switch
    {
        1 => 100,
        2 => 500,
        3 => 2500,
        4 when level > 30 => (uint)Math.Round(2500.0 * ClassicStageIVScale(level)),
        _ => 10000,
    };

    private static uint ClassicDurationForStage(uint stage, uint level) => stage switch
    {
        1 => 600,
        2 => 1800,
        3 => 7200,
        4 when level > 30 => (uint)Math.Round(7200.0 * ClassicStageIVScale(level)),
        _ => 28800,
    };

    private static byte ClassicParallelForStage(uint stage, uint level) => stage switch
    {
        1 => 5,
        2 => 3,
        3 => 2,
        4 when level > 30 => (byte)Math.Max(1, Math.Round(2.0 * Math.Pow(0.5, (level - 30) / 10.0))),
        _ => 1,
    };

    /// <summary>
    /// 1.0 at level 30 (Stage III's own value), 4.0 at level 40 (Stage IV's reference value) -
    /// exactly reproducing both existing anchors - and continuing geometrically past level 40
    /// rather than capping there, so a level 50 piece costs more than a level 40 one instead of
    /// the same.
    /// </summary>
    private static double ClassicStageIVScale(uint level) => Math.Pow(4.0, (level - 30) / 10.0);

    /// <summary>
    /// The classic resource requirement: 25 units per stage, split across three variants. Which
    /// three follows the 0.8 semantics - each family has a Cores, a Power and a Mass variant, and
    /// a piece of gear draws on the families that carry what it is made of. A weapon is structure
    /// and power, an ability module is chemistry and computation, a frame is armour and frame.
    /// </summary>
    private static IEnumerable<(ClassicVariant Variant, uint Quantity)> ClassicResourceMix(string category, uint stage, uint level)
    {
        // 25 units per stage, same as the crystite/duration curve above: flat through Stage III,
        // then continuing Stage III's 75 -> Stage IV's 100 growth rate (a factor of 4/3 per 10
        // levels) past level 40 instead of holding every Stage IV piece at exactly 100.
        var total = stage == 4 && level > 30
            ? (uint)Math.Round(75.0 * Math.Pow(4.0 / 3.0, (level - 30) / 10.0))
            : 25u * stage;
        var major = (uint)Math.Round(total * 0.5);
        var minor = (uint)Math.Round(total * 0.3);
        var trace = total - major - minor;

        var mix = category switch
        {
            "Weapons" => new[] { ClassicVariants.HiTensileMetals, ClassicVariants.CarbonComposites, ClassicVariants.ConductiveMetals },
            "Abilities" => [ClassicVariants.ConductivePolymers, ClassicVariants.BioactiveCompounds, ClassicVariants.ElectroactivePolymers],
            "Frames" => [ClassicVariants.CeramicComposites, ClassicVariants.HiStrengthPolymers, ClassicVariants.ComputationalMetals],
            "Consumables" => [ClassicVariants.BioOrganicSmartgels, ClassicVariants.CeramicInsulators, ClassicVariants.EnergizedCarbon],
            "Components" => [ClassicVariants.ElectroactiveCarbon, ClassicVariants.CeramicDielectrics, ClassicVariants.ConductiveMetals],
            "Upgrades" => [ClassicVariants.ComputationalMetals, ClassicVariants.ElectroactiveCarbon, ClassicVariants.BioOrganicStintergels],
            _ => [ClassicVariants.HiTensileMetals, ClassicVariants.CeramicComposites, ClassicVariants.ConductivePolymers],
        };

        yield return (mix[0], major);
        yield return (mix[1], minor);
        yield return (mix[2], trace);
    }

    private sealed record ClassicVariant(uint ResourceId, string Name);

    /// <summary>
    /// The fifteen open beta variants and the SDB resource ids they are carried by, mirroring
    /// ClassicCraftingEngine's own registry so the panel can show and spin the real resource.
    /// </summary>
    private static class ClassicVariants
    {
        public static readonly ClassicVariant CeramicInsulators = new(30404, "Useless Dirt");
        public static readonly ClassicVariant CeramicDielectrics = new(86668, "Iron Ore");
        public static readonly ClassicVariant CeramicComposites = new(86670, "Tungsten Ore");
        public static readonly ClassicVariant ElectroactivePolymers = new(86671, "Titanium Ore");
        public static readonly ClassicVariant ConductivePolymers = new(86674, "Uranium Ore");
        public static readonly ClassicVariant HiStrengthPolymers = new(86621, "Dark Crystite");
        public static readonly ClassicVariant ComputationalMetals = new(82628, "Melded Crystite");
        public static readonly ClassicVariant ConductiveMetals = new(86669, "Tungsten Bars");
        public static readonly ClassicVariant HiTensileMetals = new(86672, "Titanium Bars");
        public static readonly ClassicVariant ElectroactiveCarbon = new(86673, "Uranium Rods");
        public static readonly ClassicVariant EnergizedCarbon = new(86675, "Steel Plating");
        public static readonly ClassicVariant CarbonComposites = new(86676, "Tungsten Plating");
        public static readonly ClassicVariant BioOrganicSmartgels = new(86677, "Uranium Cells");
        public static readonly ClassicVariant BioactiveCompounds = new(86678, "Titanium Plating");
        public static readonly ClassicVariant BioOrganicStintergels = new(86679, "Chitin Fibers");
    }

    private static string CategoryForItemType(uint itemType)
    {
        return itemType switch
        {
            1 or 5 or 6 or 11 => "Weapons",
            4 => "Abilities",
            2 or 3 or 10 => "Frames",
            7 or 9 => "Consumables",
            13 => "Resources",
            17 or 18 => "Components",
            19 or 20 or 21 => "Upgrades",
            _ => "Equipment",
        };
    }

    /// <summary>
    /// Written by hand rather than through System.Text.Json so the file is diffable: one
    /// blueprint per line, fields always in the same order.
    /// </summary>
    private static string Serialize(List<CatalogEntry> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("{");
        sb.AppendLine("  \"source\": \"Firefall retail client clientdb.sd2 (generation prod/1962), dbitems::Blueprints\",");
        sb.AppendLine("  \"generator\": \"PIN.Tests.Fabrication.NanoprintCatalogGeneratorTests\",");
        sb.AppendLine("  \"nanoprints\": [");

        for (var index = 0; index < entries.Count; index++)
        {
            var e = entries[index];
            sb.Append("    {");
            sb.Append("\"blueprintId\":").Append(e.BlueprintId);
            sb.Append(",\"name\":").Append(Quote(e.Name));
            sb.Append(",\"category\":").Append(Quote(e.Category));
            sb.Append(",\"blueprintType\":").Append(e.BlueprintType);
            sb.Append(",\"outputItemSdbId\":").Append(e.OutputItemSdbId);
            sb.Append(",\"buildTimeSeconds\":").Append(e.BuildTimeSeconds);
            sb.Append(",\"maxParallel\":").Append(e.MaxParallel);
            sb.Append(",\"researchBlueprintId\":").Append(e.ResearchBlueprintId);
            sb.Append(",\"crystiteCost\":").Append(e.CrystiteCost);
            sb.Append(",\"minQuality\":").Append(e.MinQuality);
            sb.Append(",\"maxQuality\":").Append(e.MaxQuality);
            sb.Append(",\"requiredLevel\":").Append(e.RequiredLevel);
            sb.Append(",\"stage\":").Append(e.Stage);
            sb.Append(",\"derived\":").Append(e.IsDerived ? "true" : "false");

            sb.Append(",\"itemInputs\":[");
            for (var i = 0; i < e.ItemInputs.Count; i++)
            {
                var input = e.ItemInputs[i];
                if (i > 0)
                {
                    sb.Append(',');
                }

                sb.Append("{\"itemSdbId\":").Append(input.ItemSdbId)
                  .Append(",\"name\":").Append(Quote(input.Name))
                  .Append(",\"quantity\":").Append(input.Quantity).Append('}');
            }

            sb.Append(']');

            sb.Append(",\"resourceInputs\":[");
            for (var i = 0; i < e.ResourceInputs.Count; i++)
            {
                var input = e.ResourceInputs[i];
                if (i > 0)
                {
                    sb.Append(',');
                }

                sb.Append("{\"resourceTypeId\":").Append(input.ResourceTypeId)
                  .Append(",\"name\":").Append(Quote(input.Name))
                  .Append(",\"quantity\":").Append(input.Quantity)
                  .Append(",\"required\":").Append(input.Required ? "true" : "false")
                  .Append(",\"stat\":").Append(input.Stat).Append('}');
            }

            sb.Append(']');
            sb.Append('}');
            sb.AppendLine(index == entries.Count - 1 ? string.Empty : ",");
        }

        sb.AppendLine("  ]");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string Quote(string value)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.Append('"').ToString();
    }

    private sealed class CatalogEntry
    {
        public uint BlueprintId { get; set; }

        public string Name { get; set; } = string.Empty;

        public string Category { get; set; } = string.Empty;

        public byte BlueprintType { get; set; }

        public uint OutputItemSdbId { get; set; }

        public uint BuildTimeSeconds { get; set; }

        public byte MaxParallel { get; set; }

        public uint ResearchBlueprintId { get; set; }

        public uint CrystiteCost { get; set; }

        public uint MinQuality { get; set; }

        public uint MaxQuality { get; set; }

        public uint RequiredLevel { get; set; }

        public uint Stage { get; set; }

        public bool IsDerived { get; set; }

        public List<CatalogItemInput> ItemInputs { get; } = new();

        public List<CatalogResourceInput> ResourceInputs { get; } = new();
    }

    private sealed class CatalogItemInput
    {
        public uint ItemSdbId { get; set; }

        public string Name { get; set; } = string.Empty;

        public uint Quantity { get; set; }
    }

    private sealed class CatalogResourceInput
    {
        public uint ResourceTypeId { get; set; }

        public string Name { get; set; } = string.Empty;

        public uint Quantity { get; set; }

        public bool Required { get; set; }

        public byte Stat { get; set; }
    }
}
