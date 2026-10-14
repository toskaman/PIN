#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbzonemetadata;
using Serilog;

namespace GameServer.Systems.Resources;

public class ResourceVein
{
    public uint Id { get; init; }
    public uint ZoneId { get; init; }
    public string Name { get; init; } = string.Empty;
    public Vector3 Center { get; init; }
    public float Radius { get; init; }
    public uint NodeTypeId { get; init; }
    public uint PrimaryItemId { get; init; }
    public ushort BaseQuality { get; init; }
    public float Purity { get; init; }
}

public class SurveySampleResult
{
    public bool Valid { get; init; }
    public uint ScanId { get; init; }
    public Vector3 Position { get; init; }
    public uint NodeTypeId { get; init; }
    public ResourceCompositionData[] Composition { get; init; } = Array.Empty<ResourceCompositionData>();
}

public static class ResourceVeinService
{
    private static readonly ILogger Logger = Log.ForContext(typeof(ResourceVeinService));
    private static uint _scanCounter = 1;

    private static readonly List<ResourceVein> PredefinedVeins = new()
    {
        // ==========================================
        // ZONE 448: NEW EDEN (Coral Forest)
        // ==========================================
        // Copacabana coastal shores: Silicate / Biotite (30404), Iron Ore (86668)
        new ResourceVein
        {
            Id = 1,
            ZoneId = 448,
            Name = "Copacabana Shore Silicates",
            Center = new Vector3(-250f, -500f, 410f),
            Radius = 350f,
            NodeTypeId = 207, // Tier 1 Iron Ore
            PrimaryItemId = 86668, // Iron Ore
            BaseQuality = 280,
            Purity = 0.78f
        },
        // FIXED 22/09: was "Verides Hills Biotite Vein" with PrimaryItemId 30404 (Biotite), but
        // NodeTypeId 233 has real SDB resources (Item 86668 Iron Ore only) which
        // SampleVeinAtPosition always prefers over PrimaryItemId — Biotite was never actually
        // reachable here. Renamed/relabeled to match what this vein truly distributes. See claude
        // project doc thumper-resource-verification.md for the full writeup.
        new ResourceVein
        {
            Id = 2,
            ZoneId = 448,
            Name = "Verides Hills Iron Vein",
            Center = new Vector3(-650f, -300f, 450f),
            Radius = 300f,
            NodeTypeId = 233, // Tier 1 Raw Iron Normal
            PrimaryItemId = 86668, // Iron Ore (real SDB resource of NodeTypeId 233)
            BaseQuality = 320,
            Purity = 0.82f
        },
        // Thump Dump outskirts: Iron & Tungsten
        new ResourceVein
        {
            Id = 3,
            ZoneId = 448,
            Name = "Thump Dump Iron Quarry",
            Center = new Vector3(-950f, -1150f, 310f),
            Radius = 400f,
            NodeTypeId = 209, // Tier 2 Iron
            PrimaryItemId = 86668, // Iron Ore
            BaseQuality = 420,
            Purity = 0.85f
        },
        // FIXED 22/09: was "Trans-Hub Basin Carbonite" with PrimaryItemId 30406 (Carbonite), but
        // NodeTypeId 210 has real SDB resources (Item 86668 Iron Ore + Item 86670 Tungsten Ore)
        // which SampleVeinAtPosition always prefers over PrimaryItemId — Carbonite was never
        // actually reachable here. Renamed/relabeled to match what this vein truly distributes
        // (both ores); PrimaryItemId set to the dominant one (Iron Ore, listed first in the SDB
        // composition). See claude project doc thumper-resource-verification.md.
        new ResourceVein
        {
            Id = 4,
            ZoneId = 448,
            Name = "Trans-Hub Basin Iron & Tungsten",
            Center = new Vector3(-800f, 350f, 340f),
            Radius = 350f,
            NodeTypeId = 210, // Tier 2 Tungsten & Iron
            PrimaryItemId = 86668, // Iron Ore (real SDB resource of NodeTypeId 210; also yields Tungsten Ore 86670)
            BaseQuality = 450,
            Purity = 0.75f
        },
        // Sunken Harbor marshlands: Petrograph & Crystite
        // FIXED 22/09: was "Sunken Harbor Reef Crystalline" with PrimaryItemId 30405 (Petrograph),
        // but NodeTypeId 239 has real SDB resources (Item 10 Crystite + Item 86668 Iron Ore) which
        // SampleVeinAtPosition always prefers over PrimaryItemId — Petrograph was never actually
        // reachable here. Renamed/relabeled to match what this vein truly distributes (Crystite is
        // listed first in the SDB composition); PrimaryItemId set to Crystite. See claude project
        // doc thumper-resource-verification.md.
        new ResourceVein
        {
            Id = 5,
            ZoneId = 448,
            Name = "Sunken Harbor Reef Crystite & Iron",
            Center = new Vector3(500f, -1050f, 220f),
            Radius = 380f,
            NodeTypeId = 239, // Tier 1 Crystite and Raw Iron
            PrimaryItemId = 10, // Crystite (real SDB resource of NodeTypeId 239; also yields Iron Ore 86668)
            BaseQuality = 390,
            Purity = 0.80f
        },
        // Dredge canyon: Ferrite & Tungsten
        new ResourceVein
        {
            Id = 6,
            ZoneId = 448,
            Name = "Dredge Mineral Ridge",
            Center = new Vector3(-1450f, -750f, 380f),
            Radius = 450f,
            NodeTypeId = 211, // Tier 2 Tungsten only
            PrimaryItemId = 86670, // Tungsten Ore
            BaseQuality = 550,
            Purity = 0.88f
        },

        // ==========================================
        // ZONE 644: SERTAO
        // ==========================================
        new ResourceVein
        {
            Id = 10,
            ZoneId = 644,
            Name = "Sertao Desert Regolith Vein",
            Center = new Vector3(200f, 500f, 150f),
            Radius = 400f,
            NodeTypeId = 213, // Tier 3 Iron & Titanium
            PrimaryItemId = 86671, // Titanium Ore
            BaseQuality = 620,
            Purity = 0.84f
        },
        // FIXED 22/09: was "Dredge Basin Titanite Shelf" with PrimaryItemId 30409 (Titanite), but
        // NodeTypeId 215 has a real SDB resource of Item 86670 Tungsten Ore (yes, Tungsten, not
        // Titanium -- that's a quirk of the real SDB data itself: node type 215's own name says
        // "Titanium" but its single ResourceNodeTypeResource row is 86670. Verified directly against
        // research/SDB_RESOURCE_NODE_TYPES.md, not assumed) which SampleVeinAtPosition always
        // prefers over PrimaryItemId — Titanite was never actually reachable here. Renamed/
        // relabeled to match what this vein truly distributes. See claude project doc
        // thumper-resource-verification.md.
        new ResourceVein
        {
            Id = 11,
            ZoneId = 644,
            Name = "Dredge Basin Tungsten Shelf",
            Center = new Vector3(-500f, 1200f, 180f),
            Radius = 450f,
            NodeTypeId = 215, // Tier 3 "Titanium" by SDB node-type name, but its real resource is Tungsten Ore
            PrimaryItemId = 86670, // Tungsten Ore (real SDB resource of NodeTypeId 215)
            BaseQuality = 680,
            Purity = 0.86f
        },

        // ==========================================
        // ZONE 832: DEVIL'S FANG (Warfront)
        // ==========================================
        new ResourceVein
        {
            Id = 20,
            ZoneId = 832,
            Name = "Devil's Fang Uranium Crater",
            Center = new Vector3(100f, -200f, 250f),
            Radius = 500f,
            NodeTypeId = 222, // Tier 4 Uranium
            PrimaryItemId = 86674, // Uranium Ore
            BaseQuality = 850,
            Purity = 0.90f
        },
        new ResourceVein
        {
            Id = 21,
            ZoneId = 832,
            Name = "Melding Perimeter Dark Crystite",
            Center = new Vector3(800f, 600f, 300f),
            Radius = 450f,
            NodeTypeId = 223, // Devil's Tusk Dark Crystite
            PrimaryItemId = 86621, // Dark Crystite
            BaseQuality = 920,
            Purity = 0.92f
        },
        new ResourceVein
        {
            Id = 22,
            ZoneId = 832,
            Name = "Melded Pocket Deep Core",
            Center = new Vector3(-600f, -800f, 220f),
            Radius = 400f,
            NodeTypeId = 71, // Melding Pocket Melded Crystite
            PrimaryItemId = 82628, // Melded Crystite
            BaseQuality = 995,
            Purity = 0.95f
        },

        // ==========================================
        // SYNTHETIC VEINS (added 22/09, PIN reconstruction) for the 4 classic-crafting resource
        // ids that had ZERO thumping source at all: no real dbzonemetadata::ResourceNodeType
        // entry references items 86669/86672/86676/86678 anywhere in the extracted SDB
        // (research/SDB_RESOURCE_NODE_TYPES.md, 46/46 node types checked). There is therefore no
        // ground-truth 0.7/0.8 location for these 4 materials to verify against -- their zone
        // placement below is a REASONED DESIGN CHOICE (mirrors the tier/zone pattern of the real
        // veins above: 448=low tier, 644=mid tier, 832=high tier; grouped by ClassicCraftingEngine
        // ResourceFamily), not a verified fact. NodeTypeId values 900101-900104 are deliberately
        // outside the real SDB's node-type id range (max real id found = 244) so
        // SDBInterface.GetResourceNodeTypeResources returns nothing for them and
        // SampleVeinAtPosition falls back to PrimaryItemId (see the "else" branch there) instead of
        // silently pulling wrong SDB data. See claude project doc thumper-resource-verification.md
        // for the full writeup of why these 4 ids had no source and what was checked.
        // ==========================================
        new ResourceVein
        {
            Id = 7,
            ZoneId = 448,
            Name = "Thump Dump Conductive Ore Seam",
            Center = new Vector3(200f, 700f, 300f),
            Radius = 350f,
            NodeTypeId = 900101, // SYNTHETIC - no real SDB node type for this material
            PrimaryItemId = 86669, // Tungsten Bars (classic variant name "Conductive Metals"; real name confirmed 22/09 via ClassicVariantIdentityCheckTests, Metals family)
            BaseQuality = 400,
            Purity = 0.80f
        },
        new ResourceVein
        {
            Id = 12,
            ZoneId = 644,
            Name = "Sertao Ridge Tensile Vein",
            Center = new Vector3(900f, 300f, 200f),
            Radius = 400f,
            NodeTypeId = 900102, // SYNTHETIC - no real SDB node type for this material
            PrimaryItemId = 86672, // Titanium Bars (classic variant name "Hi-Tensile Metals"; real name confirmed 22/09 via ClassicVariantIdentityCheckTests, Metals family)
            BaseQuality = 650,
            Purity = 0.85f
        },
        new ResourceVein
        {
            Id = 13,
            ZoneId = 644,
            Name = "Dredge Basin Carbon Seam",
            Center = new Vector3(-1200f, -400f, 220f),
            Radius = 380f,
            NodeTypeId = 900103, // SYNTHETIC - no real SDB node type for this material
            PrimaryItemId = 86676, // Tungsten Plating (classic variant name "Carbon Composites"; real name confirmed 22/09 via ClassicVariantIdentityCheckTests, Carbons family)
            BaseQuality = 660,
            Purity = 0.85f
        },
        new ResourceVein
        {
            Id = 23,
            ZoneId = 832,
            Name = "Devil's Tusk Bioactive Seep",
            Center = new Vector3(-200f, 900f, 280f),
            Radius = 420f,
            NodeTypeId = 900104, // SYNTHETIC - no real SDB node type for this material
            PrimaryItemId = 86678, // Titanium Plating (classic variant name "Bioactive Compounds"; real name confirmed 22/09 via ClassicVariantIdentityCheckTests, Biomaterials family)
            BaseQuality = 900,
            Purity = 0.90f
        }
    };

    /// <summary>
    /// Returns nearby resource areas for FindNearbyResourceAreas packet (FoundResourceAreas event).
    /// </summary>
    public static List<ResourceArea> GetNearbyResourceAreas(uint zoneId, Vector3 playerPos, float searchRadius = 1500f)
    {
        var result = new List<ResourceArea>();
        foreach (var vein in PredefinedVeins.Where(v => v.ZoneId == zoneId))
        {
            float dist = Vector2.Distance(new Vector2(playerPos.X, playerPos.Y), new Vector2(vein.Center.X, vein.Center.Y));
            if (dist <= searchRadius)
            {
                result.Add(new ResourceArea
                {
                    Center = vein.Center,
                    Unk4 = (uint)vein.Radius,
                    NodeTypeId = vein.NodeTypeId
                });
            }
        }

        // If no predefined vein nearby, provide a local ambient area
        if (result.Count == 0)
        {
            result.Add(new ResourceArea
            {
                Center = playerPos,
                Unk4 = 200,
                NodeTypeId = 20 // Default Sifted Earth
            });
        }

        return result;
    }

    /// <summary>
    /// Performs seismic sampling at character position on Scan Hammer ground strike.
    /// Returns authentic mineral composition, purity percentage, and quality level.
    /// </summary>
    public static SurveySampleResult SampleVeinAtPosition(uint zoneId, Vector3 playerPos)
    {
        uint scanId = _scanCounter++;

        ResourceVein? bestVein = null;
        float bestDist = float.MaxValue;

        foreach (var vein in PredefinedVeins.Where(v => v.ZoneId == zoneId))
        {
            float dist = Vector2.Distance(new Vector2(playerPos.X, playerPos.Y), new Vector2(vein.Center.X, vein.Center.Y));
            if (dist < bestDist)
            {
                bestDist = dist;
                bestVein = vein;
            }
        }

        if (bestVein != null && bestDist <= bestVein.Radius)
        {
            // Within active vein
            float falloff = 1.0f - (bestDist / bestVein.Radius);
            float noise = (MathF.Sin(playerPos.X * 0.05f) + MathF.Cos(playerPos.Y * 0.05f)) * 0.05f;
            float purity = Math.Clamp(bestVein.Purity * falloff + noise, 0.20f, 0.95f);
            ushort quality = (ushort)Math.Clamp((int)(bestVein.BaseQuality + (noise * 100f)), 1, 1000);

            // Fetch secondary items from SDB if available
            var sdbResources = SDBInterface.GetResourceNodeTypeResources(bestVein.NodeTypeId);
            var compositions = new List<ResourceCompositionData>();

            if (sdbResources != null && sdbResources.Count > 0)
            {
                float remainingPurity = purity;
                for (int i = 0; i < sdbResources.Count; i++)
                {
                    var r = sdbResources[i];
                    float ratio = (i == sdbResources.Count - 1) ? remainingPurity : (remainingPurity * (r.CenterHigh / 100f));
                    ratio = Math.Max(0.05f, ratio);
                    ushort ql = (ushort)Math.Clamp((int)r.ItemQualityHigh, 1, 1000);
                    if (ql == 0) ql = quality;

                    compositions.Add(new ResourceCompositionData
                    {
                        ItemTypeId = r.ItemId,
                        ResourceQuality = ql,
                        Percent = ratio
                    });
                    remainingPurity -= ratio;
                }
            }
            else
            {
                compositions.Add(new ResourceCompositionData
                {
                    ItemTypeId = bestVein.PrimaryItemId,
                    ResourceQuality = quality,
                    Percent = purity
                });

                if (purity < 0.90f)
                {
                    compositions.Add(new ResourceCompositionData
                    {
                        ItemTypeId = 10, // Crystite
                        ResourceQuality = (ushort)(quality / 2),
                        Percent = 1.0f - purity
                    });
                }
            }

            return new SurveySampleResult
            {
                Valid = true,
                ScanId = scanId,
                Position = playerPos,
                NodeTypeId = bestVein.NodeTypeId,
                Composition = compositions.ToArray()
            };
        }

        // Ambient / Barren ground outside major veins: awards Sifted Earth / Useless Dirt (30404)
        ushort ambientQl = (ushort)(zoneId == 832 ? 600 : (zoneId == 644 ? 350 : 150));
        return new SurveySampleResult
        {
            Valid = true,
            ScanId = scanId,
            Position = playerPos,
            NodeTypeId = 20, // Default Sifted Earth
            Composition = new[]
            {
                new ResourceCompositionData
                {
                    ItemTypeId = 30404, // Sifted Earth
                    ResourceQuality = ambientQl,
                    Percent = 0.25f
                },
                new ResourceCompositionData
                {
                    ItemTypeId = 10, // Crystite
                    ResourceQuality = 100,
                    Percent = 0.15f
                }
            }
        };
    }

    /// <summary>
    /// Resolves the authentic SDB NodeTypeId for a Thumper calldown at the given coordinates.
    /// </summary>
    public static uint ResolveNodeTypeAtPosition(uint zoneId, Vector3 position)
    {
        var sample = SampleVeinAtPosition(zoneId, position);
        return sample.NodeTypeId;
    }

    /// <summary>
    /// FIXED 22/09: resolves the item a NodeTypeId should show on the resource-area radar
    /// (ResourceLocationInfosRequest in BaseController.cs) when that NodeTypeId has no real SDB
    /// resources of its own -- which is exactly the case for the SYNTHETIC node types
    /// (900101-900104) added above for the 4 classic-crafting resources with no real 0.7/0.8 vein.
    /// Before this fix, BaseController.cs hardcoded item 30404 (Sifted Earth) for any NodeTypeId
    /// the SDB didn't recognize, which meant those 4 new veins would show the WRONG item on the
    /// map radar even though a Scan Hammer ground strike there (SampleVeinAtPosition, above)
    /// already correctly returned the right item via this same PrimaryItemId fallback. This keeps
    /// both paths consistent. See claude project doc thumper-resource-verification.md.
    /// </summary>
    public static uint GetFallbackItemIdForNodeType(uint nodeTypeId)
    {
        var vein = PredefinedVeins.FirstOrDefault(v => v.NodeTypeId == nodeTypeId);
        return vein?.PrimaryItemId ?? 30404;
    }
}
