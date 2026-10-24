using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using Serilog;

namespace GameServer.Data;

public enum LoadoutSlotType : byte
{
    Primary = 1,
    Secondary = 2,
    AbilityHKM = 6,
    Ability1 = 7,
    Ability2 = 8,
    Ability3 = 9,
    Backpack = 11,

    GearTorso = 116,
    GearAuxWeapon = 122,
    GearMedicalSystem = 123,
    GearHead = 124,
    GearArms = 126,
    GearLegs = 127,
    GearReactor = 128,
    GearOS = 129,
    GearGadget1 = 130,
    GearGadget2 = 137,
    Vehicle = 157,
    Glider = 158,
}

public enum AbilitySlotType
{
    Ability1 = 0,
    Ability2 = 1,
    Ability3 = 2,
    AbilityHKM = 3,
    AbilityInteract = 4,
    AbilityAux = 5,
    AbilityMedical = 6,
    AbilitySIN = 13,
    AbilityCalldownVehicle = 16,
    AbilityCalldownGlider = 17
}

public class CharacterLoadout
{
    public static readonly LoadoutSlotType[] LoadoutAbilitySlots =
    [
        LoadoutSlotType.Ability1,
        LoadoutSlotType.Ability2,
        LoadoutSlotType.Ability3,
        LoadoutSlotType.AbilityHKM,
        LoadoutSlotType.GearAuxWeapon,
        LoadoutSlotType.GearMedicalSystem
    ];

    public static readonly LoadoutSlotType[] LoadoutChassisSlots =
    [
        LoadoutSlotType.GearTorso,
        LoadoutSlotType.GearAuxWeapon,
        LoadoutSlotType.GearMedicalSystem,
        LoadoutSlotType.GearHead,
        LoadoutSlotType.GearArms,
        LoadoutSlotType.GearLegs,
        LoadoutSlotType.GearReactor,
        LoadoutSlotType.GearOS,
        LoadoutSlotType.GearGadget1,
        LoadoutSlotType.GearGadget2
    ];

    public static readonly LoadoutSlotType[] LoadoutWeaponSlots =
    [
        LoadoutSlotType.Primary,
        LoadoutSlotType.Secondary,
    ];

    public static readonly Dictionary<LoadoutSlotType, AbilitySlotType> LoadoutToAbilitySlotMap = new()
    {
        { LoadoutSlotType.Ability1, AbilitySlotType.Ability1 },
        { LoadoutSlotType.Ability2, AbilitySlotType.Ability2 },
        { LoadoutSlotType.Ability3, AbilitySlotType.Ability3 },
        { LoadoutSlotType.AbilityHKM, AbilitySlotType.AbilityHKM },
        { LoadoutSlotType.GearAuxWeapon, AbilitySlotType.AbilityAux },
        { LoadoutSlotType.GearMedicalSystem, AbilitySlotType.AbilityMedical },
    };
    public static readonly Dictionary<AbilitySlotType, LoadoutSlotType> AbilityToLoadoutSlotMap = new()
    {
        { AbilitySlotType.Ability1, LoadoutSlotType.Ability1 },
        { AbilitySlotType.Ability2, LoadoutSlotType.Ability2 },
        { AbilitySlotType.Ability3, LoadoutSlotType.Ability3 },
        { AbilitySlotType.AbilityHKM, LoadoutSlotType.AbilityHKM },
        { AbilitySlotType.AbilityAux, LoadoutSlotType.GearAuxWeapon },
        { AbilitySlotType.AbilityMedical, LoadoutSlotType.GearMedicalSystem },
        { AbilitySlotType.AbilityCalldownVehicle, LoadoutSlotType.Vehicle },
        { AbilitySlotType.AbilityCalldownGlider, LoadoutSlotType.Glider }
    };

    public Dictionary<LoadoutSlotType, uint> SlottedItems = [];

    /// <summary>AUDIT pass 9: modules of the slotted item instances (dbitems::ItemModule ids), by slot.</summary>
    public Dictionary<LoadoutSlotType, uint[]> SlottedModules = [];

    /// <summary>AUDIT pass 9: the loadout's perks (their AttributeRange rows count like an item's).</summary>
    public uint[] Perks = [];

    /// <summary>
    /// AUDIT pass 9: level whose dbitems::LevelCategoryScalars "Power Rating" (10003) is sent as attribute category 1
    /// (retail: EffectiveLevel 30 → 10003 = 1.5). 0 = not known.
    /// </summary>
    public int EffectiveLevel { get; set; }

    /// <summary>
    /// AUDIT pass 10: the character (frame) level. When it is above <see cref="EffectiveLevel"/> the character is level
    /// synced and the Power-Rating attributes follow <see cref="PowerRatingLevelSync"/>. 0 = not known (no sync).
    /// </summary>
    public int Level { get; set; }

    // AttributeCategories1 (ItemModuleScalars) = level category scalars; AttributeCategories2 (ItemCharacterScalars) = the
    // items' and modules' ItemCharacterScalars (pass 9, from the retail capture's CharacterStats).
    public Dictionary<ushort, float> ItemAttributes = [];
    public Dictionary<ushort, float> ItemModuleScalars = [];
    public Dictionary<ushort, float> ItemCharacterScalars = [];

    private static readonly Dictionary<string, LoadoutSlotType> _slotNames = new(StringComparer.OrdinalIgnoreCase)
    {
        { "primary", LoadoutSlotType.Primary },
        { "primary_weapon", LoadoutSlotType.Primary },
        { "secondary", LoadoutSlotType.Secondary },
        { "secondary_weapon", LoadoutSlotType.Secondary },
        { "aux_weapon", LoadoutSlotType.GearAuxWeapon },
        { "auxweapon", LoadoutSlotType.GearAuxWeapon },
        { "medical", LoadoutSlotType.GearMedicalSystem },
        { "medical_system", LoadoutSlotType.GearMedicalSystem },
        { "torso", LoadoutSlotType.GearTorso },
        { "head", LoadoutSlotType.GearHead },
        { "arms", LoadoutSlotType.GearArms },
        { "legs", LoadoutSlotType.GearLegs },
        { "reactor", LoadoutSlotType.GearReactor },
        { "os", LoadoutSlotType.GearOS },
        { "gadget1", LoadoutSlotType.GearGadget1 },
        { "gadget2", LoadoutSlotType.GearGadget2 },
        { "backpack", LoadoutSlotType.Backpack },
        { "ability1", LoadoutSlotType.Ability1 },
        { "ability2", LoadoutSlotType.Ability2 },
        { "ability3", LoadoutSlotType.Ability3 },
        { "abilityhkm", LoadoutSlotType.AbilityHKM },
        { "ability_hkm", LoadoutSlotType.AbilityHKM },
        { "vehicle", LoadoutSlotType.Vehicle },
        { "glider", LoadoutSlotType.Glider },
    };

    private static readonly Dictionary<ushort, float> _fallbackAttributes = new()
    {
        // We fill these in if we somehow don't have them to ensure a playable experience (0 run speed = zzz)
        { 5, 75 }, // Jet Energy Recharge
        { 6, 100 }, // Health
        { 7, 3.75f }, // Health Regen
        { 12, 10 }, // Run Speed
        { 35, 500 }, // Jet Energy
        { 36, 250 }, // Jet Energy Recharge Delay (AUDIT pass 9: retail CharacterStats, every loadout; no item carries it)
        { 37, 1.75f }, // Jump Height
        { 1121, 150 }, // Jet Spring Cost
        { 1451, 100 }, // Power Rating
        { 1377, 130 }, // Sprint Speed
    };

    private static readonly Dictionary<ushort, float> _fallbackModuleScalars = [];

    private static readonly Dictionary<ushort, float> _fallbackCharacterScalars = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="CharacterLoadout"/> class.
    /// </summary>
    public CharacterLoadout()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CharacterLoadout"/> class.
    /// </summary>
    /// <param name="refData">Data to setup the loadout with</param>
    public CharacterLoadout(LoadoutReferenceData refData)
    {
        InitFromLoadoutReferenceData(refData);
    }

    /// <summary>
    /// AUDIT: copy used for temporary overrides (polymorph battleframe, TemporaryEquipment weapon): same attributes and
    /// visuals, own slot/attribute dictionaries so the original loadout is left untouched and can be restored.
    /// </summary>
    public CharacterLoadout CloneForOverride()
    {
        var copy = (CharacterLoadout)MemberwiseClone();
        copy.SlottedItems = new Dictionary<LoadoutSlotType, uint>(SlottedItems);
        copy.SlottedModules = new Dictionary<LoadoutSlotType, uint[]>(SlottedModules);
        copy.ItemAttributes = new Dictionary<ushort, float>(ItemAttributes);
        copy.ItemModuleScalars = new Dictionary<ushort, float>(ItemModuleScalars);
        copy.ItemCharacterScalars = new Dictionary<ushort, float>(ItemCharacterScalars);
        return copy;
    }

    public int LoadoutID { get; set; }
    public uint VehicleID { get; set; }
    public uint GliderID { get; set; }
    public uint ChassisID { get; set; }
    public uint BackpackID { get; set; }
    public uint ChassisChangeTime { get; set; }
    public ChassisWarpaintResult ChassisWarpaint { get; set; }

    /// <summary>
    /// Parses a friendly slot name (e.g. "primary_weapon") into a <see cref="LoadoutSlotType"/>.
    /// </summary>
    public static bool TryParseSlot(string name, out LoadoutSlotType slot)
    {
        return _slotNames.TryGetValue(name, out slot);
    }

    /// <summary>
    /// Gets the item type accepted by a loadout slot, or null if the slot does not accept items.
    /// </summary>
    public static ItemType? GetAcceptedItemType(LoadoutSlotType slot)
    {
        if (LoadoutWeaponSlots.Contains(slot))
        {
            return ItemType.Weapon;
        }

        if (LoadoutAbilitySlots.Contains(slot) || slot is LoadoutSlotType.Vehicle or LoadoutSlotType.Glider)
        {
            return ItemType.AbilityModule;
        }

        if (slot == LoadoutSlotType.Backpack)
        {
            return ItemType.Backpack;
        }

        if (LoadoutChassisSlots.Contains(slot))
        {
            return ItemType.FrameModule;
        }

        return null;
    }

    public VisualsBlock GetChassisVisuals()
    {
        return new VisualsBlock
        {
            Decals = [],
            Gradients = ChassisWarpaint?.Gradients ?? [],
            Colors = ChassisWarpaint?.Colors ?? [],
            Palettes = ChassisWarpaint?.Palettes ?? [],
            Patterns = [],
            OrnamentGroupIds = [],
            CziMapAssetIds = [],
            MorphWeights = [],
            Overlays = []
        };
    }

    public uint GetAbilityModuleIdBySlotIndex(byte slotIndex)
    {
        var slotType = (AbilitySlotType)slotIndex;
        var loadoutSlot = AbilityToLoadoutSlotMap.GetValueOrDefault(slotType);
        if (loadoutSlot == 0)
        {
            return 0;
        }

        return SlottedItems.GetValueOrDefault(loadoutSlot);
    }

    public SlottedModule[] GetBackpackModules()
    {
        return [.. SlottedItems
        .Where(slotted => LoadoutAbilitySlots.Contains(slotted.Key))
        .Select((slotted) =>
        {
            return new SlottedModule
            {
                SdbId = slotted.Value,
                SlotIndex = (byte)LoadoutToAbilitySlotMap[slotted.Key],
                Flags = 0,
                Unk2 = 0,
            };
        })];
    }

    public SlottedModule[] GetChassisModules()
    {
        return [.. SlottedItems
        .Where(slotted => LoadoutChassisSlots.Contains(slotted.Key))
        .Select((slotted) =>
        {
            return new SlottedModule
            {
                SdbId = slotted.Value,
                SlotIndex = 0xff,
                Flags = 0,
                Unk2 = 0,
            };
        })];
    }

    public StatsData[] GetItemAttributes()
    {
        return [.. ItemAttributes
        .Select((pair) =>
        {
            return new StatsData()
            {
                Id = pair.Key,
                Value = pair.Value
            };
        })];
    }

    public StatsData[] GetPrimaryWeaponAttributes()
    {
        var result = new Dictionary<ushort, float>();
        var itemId = SlottedItems.GetValueOrDefault(LoadoutSlotType.Primary);
        if (itemId != 0)
        {
            MergeItemAttributeRange(result, itemId, SlottedModules.GetValueOrDefault(LoadoutSlotType.Primary), Level, EffectiveLevel);
        }

        return [.. result
        .Select((pair) =>
        {
            return new StatsData()
            {
                Id = pair.Key,
                Value = pair.Value
            };
        })];
    }

    public StatsData[] GetSecondaryWeaponAttributes()
    {
        var result = new Dictionary<ushort, float>();
        var itemId = SlottedItems.GetValueOrDefault(LoadoutSlotType.Secondary);
        if (itemId != 0)
        {
            MergeItemAttributeRange(result, itemId, SlottedModules.GetValueOrDefault(LoadoutSlotType.Secondary), Level, EffectiveLevel);
        }

        return [.. result
        .Select((pair) =>
        {
            return new StatsData()
            {
                Id = pair.Key,
                Value = pair.Value
            };
        })];
    }

    public StatsData[] GetItemModuleScalars()
    {
        return [.. ItemModuleScalars
        .Select((pair) =>
        {
            return new StatsData()
            {
                Id = pair.Key,
                Value = pair.Value
            };
        })];
    }

    public StatsData[] GetItemCharacterScalars()
    {
        return [.. ItemCharacterScalars
        .Select((pair) =>
        {
            return new StatsData()
            {
                Id = pair.Key,
                Value = pair.Value
            };
        })];
    }

    private static void MergeItemAttributeRange(Dictionary<ushort, float> result, uint itemId, uint[] modules = null, int characterLevel = 0, int effectiveLevel = 0)
    {
        // AUDIT pass 9: per-level values and instance modules (see ComputeItemInstanceAttributes); pass 10: level sync
        foreach (var (attributeId, value) in ComputeItemInstanceAttributes(itemId, modules, null, characterLevel, effectiveLevel))
        {
            result[attributeId] = result.GetValueOrDefault(attributeId) + value;
        }

        // a module's optional gear module (e.g. a weapon prefix's elemental chamber) brings its own attributes
        foreach (var module in modules ?? [])
        {
            var gearModule = module == 0 ? 0 : SDBInterface.GetItemModule(module)?.OptionalGearModuleId ?? 0;
            if (gearModule == 0)
            {
                continue;
            }

            foreach (var (attributeId, range) in SDBInterface.GetItemAttributeRange(gearModule))
            {
                result[attributeId] = result.GetValueOrDefault(attributeId) + range.Base;
            }
        }

        var weaponSlots = SDBInterface.GetWeaponSlots(itemId);
        if (weaponSlots != null && weaponSlots.Count > 0)
        {
            if (weaponSlots.Count > 1)
            {
                Log.Warning("Weapon {WeaponId} has {Count} WeaponSlot entries, merging attributes sequentially", itemId, weaponSlots.Count);
            }

            foreach (var weaponSlot in weaponSlots)
            {
                if (weaponSlot.DefaultAbility != 0)
                {
                    var abilityModule = SDBInterface.GetAbilityModule(weaponSlot.DefaultAbility);
                    if (abilityModule != null)
                    {
                        var moduleAttributes = SDBInterface.GetItemAttributeRange(weaponSlot.DefaultAbility);
                        foreach (var range in moduleAttributes.Values)
                        {
                            if (result.ContainsKey(range.AttributeId))
                            {
                                result[range.AttributeId] += range.Base;
                            }
                            else
                            {
                                result.Add(range.AttributeId, range.Base);
                            }
                        }
                    }
                }
            }
        }
    }

    private void InitFromLoadoutReferenceData(LoadoutReferenceData refData)
    {
        VehicleID = 77087;
        GliderID = 81423;

        if (refData == null)
        {
            LoadoutID = 26164;
            ChassisID = 76164;
            BackpackID = SDBUtils.GetChassisDefaultBackpack(ChassisID);
            ChassisWarpaint = SDBUtils.GetChassisWarpaint(ChassisID, 0, 0, 0, 0);
            CalculateItemAttributes();
            return;
        }

        LoadoutID = refData.LoadoutId;
        ChassisID = refData.ChassisId;
        BackpackID = SDBUtils.GetChassisDefaultBackpack(ChassisID);
        ChassisWarpaint = SDBUtils.GetChassisWarpaint(ChassisID, 0, 0, 0, 0);

        // Assume PvE
        if (refData.SlottedItemsPvE != null)
        {
            foreach (var (slot, type) in refData.SlottedItemsPvE)
            {
                SlottedItems.Add(slot, type);
            }
        }

        if (refData.SlotModulesPvE != null)
        {
            foreach (var (slot, modules) in refData.SlotModulesPvE)
            {
                SlottedModules[slot] = modules ?? [];
            }
        }

        Perks = refData.PerksPvE ?? [];

        CalculateItemAttributes();
    }

    /// <summary>
    /// AUDIT pass 9: an item instance's attributes as the retail server computed them (verified against the 2016 capture's
    /// CharacterStats, `research/captures/2016-11-15/CHARACTER_STATS_REPLAY.md`):
    /// <list type="bullet">
    /// <item>each AttributeRange row is base + per_level × (item level − 1) (Dragonfly Jet Energy 586.756 = 500 + 17.35 + 34.7 + 34.7);</item>
    /// <item>a module's AttributeRange rows add (base + per_level × (host level − 1)) × the host row's module_effect (1 when
    /// the host has no row): "Gear Prefix: Grenade Damage" 18.64 × 0.5 → Grenade Damage Bonus 9.3209;</item>
    /// <item>a module's ItemModuleScalars (value + per_level × (host level − 1)) sum per attribute category and scale the host's
    /// attributes of that category by value × category effectiveness × row module_effect / 100, dividing for inverse
    /// attributes (Rate Enhancer −24 + prefix −18.26 → rate of fire 150 / 1.1986 = 125.145; Force Enhancer +17 → ×1.17);</item>
    /// <item>ItemCharacterScalars of the item and of its modules add (value + per_level × (level − 1)) × effectiveness / 100
    /// to attribute category 2 (retail 10035 = 0.91, 10010 = 0.153).</item>
    /// </list>
    /// AUDIT pass 10: for a level-synced character (<paramref name="characterLevel"/> above <paramref name="effectiveLevel"/>)
    /// the item's own Power-Rating rows are scaled by <see cref="PowerRatingLevelSync.Factor"/>.
    /// </summary>
    public static Dictionary<ushort, float> ComputeItemInstanceAttributes(uint itemTypeId, uint[] modules, Dictionary<ushort, float> characterScalars, int characterLevel = 0, int effectiveLevel = 0)
    {
        var own = SDBInterface.GetItemAttributeRange(itemTypeId);
        int level = Math.Max(1, (int)(SDBInterface.GetRootItem(itemTypeId)?.Level ?? 1));
        var values = own.ToDictionary(k => k.Key, k => (k.Value.Base + (k.Value.PerLevel * (level - 1))) * PowerRatingLevelSync.Factor(k.Value, level, characterLevel, effectiveLevel));
        var categorySums = new Dictionary<ushort, float>();

        static float Effectiveness(ushort category) => SDBInterface.GetAttributeCategory(category)?.ModuleEffectiveness ?? 1f;
        void AddCharacterScalars(uint source)
        {
            if (characterScalars == null)
            {
                return;
            }

            foreach (var (category, (value, perLevel)) in SDBInterface.GetItemCharacterScalars(source))
            {
                characterScalars[category] = characterScalars.GetValueOrDefault(category) + ((value + (perLevel * (level - 1))) * Effectiveness(category) / 100f);
            }
        }

        foreach (var module in modules ?? [])
        {
            if (module == 0)
            {
                continue;
            }

            foreach (var (attributeId, range) in SDBInterface.GetItemAttributeRange(module))
            {
                float effect = own.TryGetValue(attributeId, out var hostRow) ? hostRow.ModuleEffect : 1f;
                values[attributeId] = values.GetValueOrDefault(attributeId) + ((range.Base + (range.PerLevel * (level - 1))) * effect);
            }

            foreach (var (category, (value, perLevel)) in SDBInterface.GetItemModuleScalars(module))
            {
                categorySums[category] = categorySums.GetValueOrDefault(category) + value + (perLevel * (level - 1));
            }

            AddCharacterScalars(module);
        }

        if (categorySums.Count > 0)
        {
            foreach (var attributeId in values.Keys.ToList())
            {
                var definition = SDBInterface.GetAttributeDefinition(attributeId);
                if (definition == null || !categorySums.TryGetValue((ushort)definition.AttributeCategory, out var sum) || sum == 0)
                {
                    continue;
                }

                float rowEffect = own.TryGetValue(attributeId, out var row) ? row.ModuleEffect : 1f;
                float m = sum * Effectiveness((ushort)definition.AttributeCategory) * rowEffect / 100f;
                if (definition.Inverse == 1)
                {
                    values[attributeId] = 1f - m > 0.01f ? values[attributeId] / (1f - m) : values[attributeId];
                }
                else
                {
                    values[attributeId] *= 1f + m;
                }
            }
        }

        AddCharacterScalars(itemTypeId);
        return values;
    }

    private void ApplyItemStats(uint itemTypeId, uint[] modules, Dictionary<ushort, float> totalAttributes, Dictionary<ushort, float> totalCharacterScalars)
    {
        foreach (var (attributeId, value) in ComputeItemInstanceAttributes(itemTypeId, modules, totalCharacterScalars, Level, EffectiveLevel))
        {
            totalAttributes[attributeId] = totalAttributes.GetValueOrDefault(attributeId) + value;
        }
    }

    private void CalculateItemAttributes()
    {
        // AUDIT pass 9: the "+2.5 run speed" placeholder is gone — retail sends attribute 12 = 6.25 for the Mammoth (6 +
        // Quick-Pivot Servos 0.25) and the Dragonfly (6.25) with RunSpeedMult 1 (capture 2016-11-15).
        var attributes = new Dictionary<ushort, float>();
        var moduleScalars = new Dictionary<ushort, float>();
        var characterScalars = new Dictionary<ushort, float>();

        ApplyItemStats(ChassisID, [], attributes, characterScalars);
        foreach (var pair in SlottedItems)
        {
            if (LoadoutAbilitySlots.Contains(pair.Key) || LoadoutChassisSlots.Contains(pair.Key))
            {
                ApplyItemStats(pair.Value, SlottedModules.GetValueOrDefault(pair.Key), attributes, characterScalars);
            }
        }

        // AUDIT pass 9: perks (Fully Loaded clip size +20, Thick Hide bonus health +25, Fast Hands reload −20 …)
        foreach (var perk in Perks ?? [])
        {
            if (perk != 0)
            {
                ApplyItemStats(perk, [], attributes, null);
            }
        }

        // AUDIT pass 10: dbitems::LevelItemAttributes of the effective level (Health: level 30 → 1930). Retail health at
        // EffectiveLevel 30 = chassis 100 + synced gear + 1930 for the Mammoth (10967.07) and the Dragonfly (8070.49).
        if (EffectiveLevel > 0)
        {
            foreach (var (attributeId, value) in SDBInterface.GetLevelItemAttributes((uint)EffectiveLevel))
            {
                attributes[attributeId] = attributes.GetValueOrDefault(attributeId) + value;
            }
        }

        // retail sends only non-zero attributes (e.g. no Bonus Health Percent for a Dragonfly whose gear rows are all 0)
        foreach (var key in attributes.Where(kv => kv.Value == 0f).Select(kv => kv.Key).ToList())
        {
            attributes.Remove(key);
        }

        foreach (var pair in _fallbackAttributes)
        {
            if (!attributes.ContainsKey(pair.Key))
            {
                attributes.Add(pair.Key, pair.Value);
            }
        }

        if (EffectiveLevel > 0 && SDBInterface.GetLevelCategoryScalar(10003u, (uint)EffectiveLevel) is { Scalar: > 0 } powerRating)
        {
            moduleScalars[10003] = powerRating.Scalar / 100f;
        }

        foreach (var pair in _fallbackModuleScalars)
        {
            if (!moduleScalars.ContainsKey(pair.Key))
            {
                moduleScalars.Add(pair.Key, pair.Value);
            }
        }

        foreach (var pair in _fallbackCharacterScalars)
        {
            if (!characterScalars.ContainsKey(pair.Key))
            {
                characterScalars.Add(pair.Key, pair.Value);
            }
        }

        ItemAttributes = attributes;
        ItemModuleScalars = moduleScalars;
        ItemCharacterScalars = characterScalars;
    }

    /// <summary>AUDIT pass 9: recomputes the stats for a character level (attribute category 1 = its Power Rating scalar).</summary>
    public void SetEffectiveLevel(int level) => SetLevels(level, level);

    /// <summary>AUDIT pass 10: character level and effective (zone) level; an effective level below the level syncs the stats.</summary>
    public void SetLevels(int level, int effectiveLevel)
    {
        if (level != Level || effectiveLevel != EffectiveLevel)
        {
            Level = level;
            EffectiveLevel = effectiveLevel;
            CalculateItemAttributes();
        }
    }
}
