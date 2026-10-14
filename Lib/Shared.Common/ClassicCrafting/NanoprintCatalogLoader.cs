#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Shared.Common.ClassicCrafting;

/// <summary>
/// Loads the nanoprinter catalogue that was generated from the retail client's own
/// dbitems::Blueprints tables (see PIN.Tests.Fabrication.NanoprintCatalogGeneratorTests).
///
/// The 0.7/0.8 open beta interface is a reconstruction, but the catalogue behind it must not be:
/// names, build times, queue depths, crystite prices and ingredient lists all come from Red 5's
/// shipped data. When the file is absent the engine keeps its small built-in catalogue so the
/// panel still works on a machine with no client installed.
/// </summary>
public static class NanoprintCatalogLoader
{
    private const string ResourceSuffix = "ClassicCrafting.Data.nanoprints.json";
    private const string FileName = "nanoprints.json";

    /// <summary>
    /// Reads the catalogue, preferring a file on disk (so it can be refreshed without a rebuild)
    /// and falling back to the copy embedded in this assembly. Returns an empty list when neither
    /// is present; never throws.
    /// </summary>
    public static List<NanoprintDefinition> Load()
    {
        var json = ReadFromDisk() ?? ReadFromAssembly();
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return Parse(json);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static List<NanoprintDefinition> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("nanoprints", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var byId = new Dictionary<uint, NanoprintDefinition>();
        var researchPrerequisite = new Dictionary<uint, uint>();

        foreach (var element in array.EnumerateArray())
        {
            var id = ReadUInt(element, "blueprintId");
            if (id == 0 || byId.ContainsKey(id))
            {
                continue;
            }

            var definition = new NanoprintDefinition
            {
                NanoprintId = id,
                Name = ReadString(element, "name"),
                Category = ReadString(element, "category"),
                BlueprintType = (byte)ReadUInt(element, "blueprintType"),
                OutputItemSdbId = ReadUInt(element, "outputItemSdbId"),
                BaseCraftDurationSeconds = ReadUInt(element, "buildTimeSeconds"),
                MaxParallel = (byte)Math.Max(1u, ReadUInt(element, "maxParallel")),
                ResearchBlueprintId = ReadUInt(element, "researchBlueprintId"),
                BaseCrystiteCost = ReadUInt(element, "crystiteCost"),
                RequiredLevel = ReadUInt(element, "requiredLevel"),
                Stage = ReadUInt(element, "stage"),
                IsDerived = element.TryGetProperty("derived", out var derived) && derived.ValueKind == JsonValueKind.True,
                FromClientData = true,
            };

            AppendIngredients(element, "itemInputs", "itemSdbId", isResource: false, definition.Ingredients);
            AppendIngredients(element, "resourceInputs", "resourceTypeId", isResource: true, definition.Ingredients);

            byId[id] = definition;
            researchPrerequisite[id] = definition.ResearchBlueprintId;
        }

        foreach (var definition in byId.Values)
        {
            // A derived entry already states its stage; a real blueprint's comes from how deep it
            // sits in the research chain.
            if (definition.Stage == 0)
            {
                definition.Stage = StageFromResearchChain(definition.NanoprintId, researchPrerequisite);
            }
        }

        return byId.Values.ToList();
    }

    /// <summary>
    /// The open beta numbered a nanoprint's stage by how deep it sat in the research chain: a
    /// print you can make from the start is Stage I, one gated behind a research step is Stage II,
    /// and so on up to IV.
    /// </summary>
    private static uint StageFromResearchChain(uint id, IReadOnlyDictionary<uint, uint> prerequisites)
    {
        uint stage = 1;
        var current = id;

        // Bounded so a cycle in the data cannot hang the loader.
        for (var depth = 0; depth < 8; depth++)
        {
            if (!prerequisites.TryGetValue(current, out var previous) || previous == 0 || previous == current)
            {
                break;
            }

            stage++;
            current = previous;
        }

        return Math.Min(stage, 4u);
    }

    private static void AppendIngredients(JsonElement element, string property, string idField, bool isResource, List<NanoprintIngredient> into)
    {
        if (!element.TryGetProperty(property, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var entry in array.EnumerateArray())
        {
            var quantity = ReadUInt(entry, "quantity");
            if (quantity == 0)
            {
                continue;
            }

            into.Add(new NanoprintIngredient
            {
                SdbId = ReadUInt(entry, idField),
                Name = ReadString(entry, "name"),
                Quantity = quantity,
                IsResource = isResource,
                IsRequired = !entry.TryGetProperty("required", out var required) || required.ValueKind != JsonValueKind.False,
            });
        }
    }

    private static uint ReadUInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetUInt32(out var parsed)
            ? parsed
            : 0u;
    }

    private static string ReadString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static string? ReadFromDisk()
    {
        foreach (var candidate in CandidatePaths())
        {
            try
            {
                if (File.Exists(candidate))
                {
                    return File.ReadAllText(candidate);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidatePaths()
    {
        yield return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClassicCrafting", FileName);
        yield return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++)
        {
            yield return Path.Combine(dir.FullName, "Lib", "Shared.Common", "ClassicCrafting", "Data", FileName);
            dir = dir.Parent;
        }
    }

    private static string? ReadFromAssembly()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(ResourceSuffix, StringComparison.Ordinal));
        if (name == null)
        {
            return null;
        }

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream == null)
        {
            return null;
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
