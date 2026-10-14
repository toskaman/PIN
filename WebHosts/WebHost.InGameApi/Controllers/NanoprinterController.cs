#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Shared.Common.ClassicCrafting;
using WebHost.InGameApi.Services;

namespace WebHost.InGameApi.Controllers;

/// <summary>
/// PIN RECONSTRUCTION (BUG-0078): serves the classic nanoprinter interface to the game client.
///
/// The 1.7 client cannot show quality level, purity or fitting budgets in its own panels - those
/// screens were stripped when crafting was removed from retail, and it shows a "coming soon" teaser
/// at a crafting terminal instead. It can however render a page from the in-game web host inside its
/// own web frame, which is how the store, the armies screen and the dashboard are drawn. So the
/// open beta nanoprinter is rebuilt as that page, laid out from the 17 July 2013 v0.7.1287 reference
/// screenshot (see research/CLASSIC_NANOPRINTER_UI_REFERENCE.md), and the client opens it when the
/// player uses a Molecular Printer.
/// </summary>
[ApiController]
public class NanoprinterController : ControllerBase
{
    private const uint CrystiteResourceId = 10;

    // Battleframe fitting capacities, matching what the character sheet endpoint reports.
    private const int MassTotal = 1160;
    private const int PowerTotal = 1024;
    private const int CoresTotal = 512;

    [Route("nanoprinter")]
    [HttpGet]
    public IActionResult Page()
    {
        var html = LoadPage();
        if (html == null)
        {
            return Content("<html><body style=\"background:#05080a;color:#e6edf2;font-family:sans-serif\">"
                           + "<h3>Nanoprinter UI not installed</h3><p>nanoprinter.html was not found next to the web host.</p>"
                           + "</body></html>", "text/html");
        }

        return Content(html, "text/html");
    }

    /// <summary>
    /// Serves the interface's assets: the client's own Eurostile UI fonts and the Manufactor /
    /// Refine / Research icons lifted out of the client's own crafting teaser texture. Everything
    /// here comes from the player's existing installation rather than being redrawn.
    /// </summary>
    [Route("nanoprinter/assets/{file}")]
    [HttpGet]
    public IActionResult Asset(string file)
    {
        if (string.IsNullOrWhiteSpace(file) || file.Contains("..") || file.Contains('/') || file.Contains('\\'))
        {
            return NotFound();
        }

        var root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Nanoprinter", "assets");
        var path = Path.Combine(root, file);
        if (!System.IO.File.Exists(path))
        {
            return NotFound();
        }

        var contentType = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".otf" => "font/otf",
            ".ttf" => "font/ttf",
            ".png" => "image/png",
            _ => "application/octet-stream"
        };

        return PhysicalFile(path, contentType);
    }

    [Route("nanoprinter/state")]
    [HttpGet]
    [Produces("application/json")]
    public object State([FromQuery] string? cid = null)
    {
        var characterId = ParseCharacter(cid);
        var resources = ReadCharacterResources(characterId, out var crystite);

        return new
        {
            now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            crystite,
            redbeans = 0,
            budgets = new
            {
                massUsed = 0,
                massTotal = MassTotal,
                powerUsed = 0,
                powerTotal = PowerTotal,
                coresUsed = 0,
                coresTotal = CoresTotal,
                erpUsed = 0,
                erpTotal = (int)Math.Round((MassTotal + PowerTotal) * 0.75)
            },
            jobs = BuildJobEntries(characterId),
            refine = BuildRefineEntries(resources),

            // What the player is holding, so the panel can fill in every ingredient plate itself
            // instead of the catalogue being re-sent on every poll.
            holdings = resources.ToDictionary(
                r => r.Key.ToString(),
                r => (object)new { quantity = r.Value.Quantity, quality = r.Value.Quality })
        };
    }

    /// <summary>
    /// The catalogue: everything that does not change while the player stands at the printer.
    /// It runs to well over a thousand prints, so the panel fetches it once when it opens and
    /// polls only the small state above.
    /// </summary>
    [Route("nanoprinter/catalog")]
    [HttpGet]
    [Produces("application/json")]
    public object Catalog()
    {
        // Over a thousand prints, identical for every request and for the life of the process:
        // built once rather than reassembled and reserialised each time a client reconnects.
        return _catalog ??= new
        {
            build = BuildBuildEntries(),
            research = BuildResearchEntries()
        };
    }

    private static object? _catalog;

    [Route("nanoprinter/action")]
    [HttpPost]
    [Produces("application/json")]
    public object Action([FromBody] NanoprinterActionRequest request, [FromQuery] string? cid = null)
    {
        var characterId = ParseCharacter(request?.Cid ?? cid);
        if (request == null || string.IsNullOrWhiteSpace(request.Tab))
        {
            return new { success = false, message = "Nothing selected." };
        }

        switch (request.Tab)
        {
            case "Refine":
            {
                if (!Enum.TryParse<ResourceVariant>(request.Id, out var variant))
                {
                    return new { success = false, message = "Unknown resource." };
                }

                var resources = ReadCharacterResources(characterId, out _);
                var metadata = ClassicCraftingEngine.GetVariantMetadata(variant);
                var held = resources.TryGetValue(metadata.ResourceItemId, out var stack) ? stack : new ResourceStack();

                var result = ClassicCraftingEngine.Refine(new ClassicRawResource
                {
                    Variant = variant,
                    Quantity = held.Quantity,
                    QualityLevel = held.Quality,
                    Purity = held.Purity
                });

                return new { success = result.Success, message = result.Message };
            }

            case "Research":
            {
                if (!uint.TryParse(request.Id, out var nanoprintId))
                {
                    return new { success = false, message = "Unknown nanoprint." };
                }

                var result = ClassicCraftingEngine.ResearchNanoprint(0, nanoprintId);
                return new { success = result.Success, message = result.Message };
            }

            case "Claim":
            {
                // PIN RECONSTRUCTION (nanoprinter bridge): the row itself sends this when its job
                // is ready - see MPU.lua's queue row click handler. The instance id is the game
                // server's, not the nanoprint's.
                if (!uint.TryParse(request.Id, out var instanceId))
                {
                    return new { success = false, message = "Unknown job." };
                }

                var claim = FabricationBridgeClient.Claim(instanceId, characterId);
                if (!claim.Success || claim.Item == null)
                {
                    return new { success = false, message = claim.Message };
                }

                return new
                {
                    success = true,
                    message = $"{claim.Item.ItemName} crafted at quality {claim.Item.QualityLevel}.",
                    item = new
                    {
                        itemGuid = claim.Item.ItemGuid.ToString(),
                        templateSdbId = claim.Item.TemplateSdbId,
                        itemName = claim.Item.ItemName,
                        qualityLevel = claim.Item.QualityLevel,
                        maxDurability = claim.Item.MaxDurability,
                        repairPoolRemaining = claim.Item.RepairPoolRemaining
                    }
                };
            }

            default:
            {
                // PIN RECONSTRUCTION (nanoprinter bridge): this used to be a no-op that returned a
                // canned success message without starting anything - see FabricationBridge for why
                // reaching the real, connected character's inventory needs the game server itself.
                if (!uint.TryParse(request.Id, out var nanoprintId))
                {
                    return new { success = false, message = "Unknown nanoprint." };
                }

                var catalog = ClassicCraftingEngine.GetAllNanoprints();
                if (!catalog.TryGetValue(nanoprintId, out var print))
                {
                    return new { success = false, message = "Unknown nanoprint." };
                }

                var build = FabricationBridgeClient.Build(nanoprintId, characterId);
                return new { success = build.Success, message = build.Message };
            }
        }
    }

    /// <summary>
    /// The manufacturing queue: real jobs from the game server's fabrication bridge, named from
    /// the same catalogue the build tab uses.
    /// </summary>
    private static List<object> BuildJobEntries(ulong characterId)
    {
        var state = FabricationBridgeClient.GetState(characterId);
        var entries = new List<object>();

        if (!state.Success || state.Jobs == null)
        {
            return entries;
        }

        var catalog = ClassicCraftingEngine.GetAllNanoprints();

        foreach (var job in state.Jobs)
        {
            catalog.TryGetValue(job.NanoprintId, out var print);

            entries.Add(new
            {
                instanceId = job.InstanceId,
                nanoprintId = job.NanoprintId,
                name = print?.Name ?? "Job",
                startedAt = job.StartedAt,
                finishesAt = job.FinishesAt,
                durationSeconds = (uint)Math.Max(0, job.FinishesAt - job.StartedAt),
                ready = job.Ready
            });
        }

        return entries;
    }

    private static List<object> BuildRefineEntries(IDictionary<uint, ResourceStack> resources)
    {
        var entries = new List<object>();

        foreach (var metadata in ClassicCraftingEngine.GetAllVariants().Values)
        {
            resources.TryGetValue(metadata.ResourceItemId, out var stack);
            stack ??= new ResourceStack();

            var quality = stack.Quality;
            var attributes = ClassicCraftingEngine.AttributesFromQuality(metadata.Variant, quality, stack.Purity);

            entries.Add(new
            {
                id = metadata.Variant.ToString(),
                itemTypeId = metadata.ResourceItemId,
                name = metadata.Name,
                category = metadata.Family.ToString(),
                craftable = stack.Quantity > 0,
                units = stack.Quantity,
                quality,
                purity = attributes.Purity,
                mass = attributes.Mass,
                power = attributes.Power,
                cores = attributes.Cores,
                refinedYield = ClassicCraftingEngine.CalculateRefiningYield(stack.Quantity, stack.Purity),
                durationSeconds = 0,
                qualityCap = (uint)ClassicCraftingEngine.MaxQualityLevel,
                ingredients = new[]
                {
                    new { name = metadata.Name + " (raw)", itemTypeId = metadata.ResourceItemId, have = stack.Quantity, need = stack.Quantity == 0 ? 1u : stack.Quantity }
                }
            });
        }

        return entries;
    }

    private static List<object> BuildBuildEntries()
    {
        var entries = new List<object>();

        // The catalogue is the same for everyone, so it is costed at the middle of the classic
        // 1-1000 scale; the panel recomputes what the player's own resources would yield.
        const uint averageQuality = 500;

        foreach (var print in BuildablePrints())
        {
            var cap = ClassicCraftingEngine.StageQualityCap(print.Stage);
            var quality = ClassicCraftingEngine.ApplyStageCap(averageQuality, print.Stage);
            var stats = ClassicCraftingEngine.GenerateStats(quality);

            entries.Add(new
            {
                id = print.NanoprintId.ToString(),
                itemTypeId = print.OutputItemSdbId,
                name = print.Name,
                category = print.Category,
                craftable = ClassicCraftingEngine.IsNanoprintUnlocked(0, print.NanoprintId),
                quality,
                qualityCap = cap,
                stage = print.Stage,
                maxParallel = (uint)print.MaxParallel,
                crystiteCost = print.BaseCrystiteCost,
                durationSeconds = print.BaseCraftDurationSeconds > 0
                    ? print.BaseCraftDurationSeconds
                    : ClassicCraftingEngine.CraftDurationSeconds(print.BaseCraftDurationSeconds, quality),
                durability = ClassicCraftingEngine.DurabilityForQuality(quality),
                repairPool = ClassicCraftingEngine.RepairPoolForQuality(quality),
                mass = (int)Math.Round(stats.Mass),
                power = (int)Math.Round(stats.PowerDrain),
                cores = (int)Math.Round(stats.CpuCost),
                requiredLevel = print.RequiredLevel,
                derived = print.IsDerived,
                ingredients = BuildIngredientView(print)
            });
        }

        return entries;
    }

    private static List<object> BuildResearchEntries()
    {
        var entries = new List<object>();

        foreach (var print in ClassicCraftingEngine.GetAllNanoprints().Values
                     .Where(p => IsResearchPrint(p) && IsReal(p))
                     .OrderBy(p => p.Stage)
                     .ThenBy(p => p.Name))
        {
            // A print that came from the client's own tables carries its real price; the built-in
            // fallback prints fall back to the open beta's per-stage research cost.
            var cost = ClassicCraftingEngine.GetResearchCostForStage(print.Stage);
            var crystite = print.FromClientData && print.BaseCrystiteCost > 0 ? print.BaseCrystiteCost : cost.CrystiteCost;

            entries.Add(new
            {
                id = print.NanoprintId.ToString(),
                itemTypeId = print.OutputItemSdbId,
                name = print.Name,
                category = print.Category,
                craftable = !ClassicCraftingEngine.IsNanoprintUnlocked(0, print.NanoprintId),
                units = 1,
                stage = print.Stage,
                qualityCap = ClassicCraftingEngine.StageQualityCap(print.Stage),
                crystiteCost = crystite,
                researchPoints = cost.ResearchPointsCost,
                durationSeconds = print.BaseCraftDurationSeconds,
                derived = print.IsDerived,
                ingredients = new[]
                {
                    new { name = "Crystite", itemTypeId = CrystiteResourceId, isResource = false, need = crystite }
                }
            });
        }

        return entries;
    }

    /// <summary>
    /// Everything the build tab may show: the research rows are their own tab, and a print with
    /// no name would only pad the tree.
    /// </summary>
    private static IEnumerable<NanoprintDefinition> BuildablePrints()
    {
        return ClassicCraftingEngine.GetAllNanoprints().Values
            .Where(p => p.BlueprintType != 2 && IsShowable(p) && IsReal(p))
            .OrderBy(p => p.Category)
            .ThenBy(p => p.Stage)
            .ThenBy(p => p.Name);
    }

    /// <summary>
    /// PIN RECONSTRUCTION (bug fix, 21/09): ClassicCraftingEngine.GetAllNanoprints() always
    /// contains five hand-written placeholder prints (TNK-90010..90040) merged on top of the real
    /// catalogue - they stay in that shared dictionary because other, unrelated tests
    /// (ClassicCraftingRuntimeTests) still craft against those exact ids through the older
    /// component/quality-level procedural path. But those five entries have made-up
    /// OutputItemSdbId/RequiredSubComponentIds values that do not name real items, so the
    /// nanoprinter panel's 3D preview (Sinvironment) either shows nothing or the wrong model for
    /// them, and BuildIngredientView's "spread the sub-components over the classic variants"
    /// fallback invents an unrelated ingredient list for the same reason. This is exactly the
    /// class of "certains modeles 3D n'etaient pas les bons" the user hit in game: real prints
    /// (1348 of them, from the client's own data) render correctly, only these five synthetic
    /// stand-ins did not. Hide them from the panel specifically - never from the shared engine
    /// catalogue - once the real client catalogue has actually loaded.
    /// </summary>
    private static bool IsReal(NanoprintDefinition print)
        => !ClassicCraftingEngine.CatalogIsFromClientData || print.FromClientData;

    /// <summary>
    /// A print is showable when it has a name, or when it names an item the client can name for
    /// us: 31 blueprints point at a real item whose string is missing from clientdb.sd2, and the
    /// panel resolves those through Game.GetItemInfoByType and drops whatever stays nameless.
    /// </summary>
    private static bool IsShowable(NanoprintDefinition print)
    {
        return !string.IsNullOrWhiteSpace(print.Name) || print.OutputItemSdbId > 0;
    }

    private static bool IsResearchPrint(NanoprintDefinition print)
    {
        if (!IsShowable(print))
        {
            return false;
        }

        // Real research rows are Blueprint_Types 2; anything gated behind one is also something
        // the player researches. The fallback catalogue has neither, so it offers every print.
        return print.BlueprintType == 2
               || print.ResearchBlueprintId != 0
               || !print.FromClientData;
    }

    /// <summary>
    /// The ingredient plates: the blueprint's real inputs, with the player's own holdings against
    /// each one, and the crystite price last - the order the open beta printer used.
    /// </summary>
    private static object[] BuildIngredientView(NanoprintDefinition print)
    {
        var view = new List<object>();

        if (print.Ingredients.Count > 0)
        {
            foreach (var ingredient in print.Ingredients)
            {
                view.Add(new
                {
                    name = ingredient.Name,
                    itemTypeId = ingredient.SdbId,
                    isResource = ingredient.IsResource,
                    need = ingredient.Quantity,
                    optional = !ingredient.IsRequired
                });
            }
        }
        else if (!print.FromClientData)
        {
            // Fallback catalogue only: spread the sub-components over the classic variants.
            var variants = ClassicCraftingEngine.GetAllVariants().Values.ToList();
            for (var i = 0; i < print.RequiredSubComponentIds.Count && i < variants.Count; i++)
            {
                var metadata = variants[(int)(print.RequiredSubComponentIds[i] % (uint)variants.Count)];

                view.Add(new
                {
                    name = metadata.Name,
                    itemTypeId = metadata.ResourceItemId,
                    isResource = false,
                    need = 25u * print.Stage,
                    optional = false
                });
            }
        }

        if (print.BaseCrystiteCost > 0)
        {
            view.Add(new
            {
                name = "Crystite",
                itemTypeId = CrystiteResourceId,
                isResource = false,
                need = print.BaseCrystiteCost,
                optional = false
            });
        }

        return view.ToArray();
    }

    private static string? LoadPage()
    {
        var candidates = new[]
        {
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Nanoprinter", "nanoprinter.html"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "nanoprinter.html"),
            Path.Combine(Directory.GetCurrentDirectory(), "Nanoprinter", "nanoprinter.html")
        };

        foreach (var candidate in candidates)
        {
            if (System.IO.File.Exists(candidate))
            {
                return System.IO.File.ReadAllText(candidate);
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the live character save for the resource stacks and their classic quality levels. The
    /// web host is a separate process from the game server, so this is the shared view of a
    /// character's holdings.
    /// </summary>
    /// <summary>
    /// QA 2026-10-06 (12.10): the panel names its character (MPU sends cid=Player.GetCharacterId()). Without it, with
    /// two players online the game server refused every build/claim and the panel showed the first saved character's
    /// resources. The low byte of client ids differs from the stored guid, so only the masked value is used.
    /// </summary>
    private static ulong ParseCharacter(string? cid)
        => ulong.TryParse(cid, out var id) ? id & 0xffffffffffffff00ul : 0;

    private static Dictionary<uint, ResourceStack> ReadCharacterResources(ulong characterId, out uint crystite)
    {
        crystite = 0;
        var result = new Dictionary<uint, ResourceStack>();

        var path = FindCharactersFile();
        if (path == null)
        {
            return result;
        }

        try
        {
            // The game server owns this file and rewrites it as the player plays.
            // Share writes and deletes so polling the panel can never make a save fail.
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);

            var characters = doc.RootElement.ValueKind == JsonValueKind.Array
                ? doc.RootElement.EnumerateArray().ToList()
                : doc.RootElement.EnumerateObject().Select(p => p.Value).ToList();

            JsonElement? active = null;
            foreach (var character in characters)
            {
                if (character.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (characterId != 0)
                {
                    if (character.TryGetProperty("CharacterGuid", out var guidElement) && guidElement.TryGetUInt64(out var guid) &&
                        (guid & 0xffffffffffffff00ul) == characterId)
                    {
                        active = character;
                        break;
                    }

                    continue;
                }

                if (character.TryGetProperty("IsActive", out var isActive) && isActive.ValueKind == JsonValueKind.True)
                {
                    active = character;
                    break;
                }

                active ??= character;
            }

            if (active == null)
            {
                return result;
            }

            var chosen = active.Value;

            if (chosen.TryGetProperty("Crystite", out var crystiteElement) && crystiteElement.TryGetUInt32(out var crystiteValue))
            {
                crystite = crystiteValue;
            }

            if (chosen.TryGetProperty("Resources", out var resources) && resources.ValueKind == JsonValueKind.Array)
            {
                foreach (var resource in resources.EnumerateArray())
                {
                    if (!resource.TryGetProperty("ItemSdbId", out var idElement) || !idElement.TryGetUInt32(out var id))
                    {
                        continue;
                    }

                    var stack = new ResourceStack();
                    if (resource.TryGetProperty("Quantity", out var qty) && qty.TryGetUInt32(out var quantity))
                    {
                        stack.Quantity = quantity;
                    }

                    if (resource.TryGetProperty("Quality", out var quality) && quality.TryGetUInt32(out var qualityValue))
                    {
                        stack.Quality = qualityValue;
                        stack.Purity = qualityValue;
                    }

                    if (id == CrystiteResourceId)
                    {
                        crystite = Math.Max(crystite, stack.Quantity);
                        continue;
                    }

                    result[id] = stack;
                }
            }
        }
        catch (Exception)
        {
            // A missing or half-written save must not take the panel down.
        }

        return result;
    }

    // PIN RECONSTRUCTION (bug fix, 21/09): this used to accept the FIRST ancestor directory named
    // "ServerData" while climbing up from AppDomain.CurrentDomain.BaseDirectory
    // (WebHosts/WebHostManager/bin/Debug/net9.0), with no check that it was the REAL, top-level
    // one. A stray WebHosts/WebHostManager/bin/Debug/net9.0/ServerData/characters.json (a stale
    // leftover copy, last modified 15/09 - long before the fabrication bridge existed) sat exactly
    // one level up from the exe and matched first every time, so every resource/crystite read the
    // nanoprinter panel ever did came from that dead, disconnected save file instead of the real,
    // live one - not from anything a player did in game. GameServer.Data.LocalCharacterPersistence
    // already solved this correctly (see FindStoragePath there): anchor on PIN.sln, the one file
    // that can only live at the real repository root, before ever looking for ServerData under it.
    // Mirrored here.
    private static string? FindCharactersFile()
    {
        foreach (var start in new[] { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);

            for (var i = 0; i < 8 && dir != null; i++)
            {
                if (System.IO.File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
                {
                    var candidate = Path.Combine(dir.FullName, "ServerData", "characters.json");
                    if (System.IO.File.Exists(candidate))
                    {
                        return candidate;
                    }
                }

                dir = dir.Parent;
            }
        }

        return null;
    }

    private sealed class ResourceStack
    {
        public uint Quantity { get; set; }

        public uint Quality { get; set; }

        public uint Purity { get; set; }
    }
}

public class NanoprinterActionRequest
{
    public string Tab { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    public string? Cid { get; set; }
}
