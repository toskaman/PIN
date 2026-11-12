using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using Serilog;
using LoadoutVisualType = AeroMessages.GSS.Character.LoadoutConfig_Visual.LoadoutVisualType;

namespace GameServer.Data;

public class CharacterInventory
{
    private static readonly uint[] StarterBattleframes = [75772, 76164, 75774, 75775, 75773];
    private static readonly ILogger _logger = Log.ForContext<CharacterEntity>();

    private readonly ConcurrentDictionary<ulong, Item> _items; // By guid
    private readonly ConcurrentDictionary<uint, Resource> _resources; // By typeid

    // PIN RECONSTRUCTION (BUG-0078): 0.7/0.8 crafting is driven by the quality of the resources a
    // player actually gathered, so each resource stack carries a quality level on the classic
    // 1-1000 scale. Stacking keeps a quantity-weighted average, which is how mixing a rich haul
    // into a poor stack behaved in open beta. The 1.7 client has no field for this, so it is
    // server-side only and simply does not appear in the client's resource list.
    private readonly ConcurrentDictionary<uint, uint> _resourceQuality = new(); // By typeid
    private readonly ConcurrentDictionary<int, Loadout> _loadouts; // By loadoutid
    private HashSet<ulong> _restoringItemGuids = [];

    private IShard _shard;
    private readonly INetworkClient _player;
    private readonly CharacterEntity _character;

    /// <summary>Server-side inventory snapshot for persistence (bag, resources, all loadout gear).</summary>
    public InventorySnapshot CreateSnapshot()
    {
        var snapshot = new InventorySnapshot();
        var equipped = new HashSet<ulong>();
        foreach (var loadout in _loadouts.Values)
        {
            if (loadout.ChassisID == 0 || loadout.LoadoutConfigs == null)
            {
                continue;
            }

            var gear = new List<LoadoutGearFileRecord>();
            for (int ci = 0; ci < loadout.LoadoutConfigs.Length; ci++)
            {
                foreach (var slotted in loadout.LoadoutConfigs[ci].Items ?? [])
                {
                    if (_items.TryGetValue(slotted.ItemGUID, out var item))
                    {
                        equipped.Add(slotted.ItemGUID);
                        gear.Add(new LoadoutGearFileRecord
                        {
                            ConfigIndex = (byte)ci,
                            SlotTypeId = slotted.SlotIndex,
                            ItemGuid = slotted.ItemGUID,
                            SdbId = item.SdbId,
                            Durability = item.Durability,
                            Modules = item.Modules?.ToList(),
                        });
                    }
                }
            }

            snapshot.LoadoutGear[loadout.ChassisID.ToString(System.Globalization.CultureInfo.InvariantCulture)] = gear;
        }

        foreach (var item in _items.Values)
        {
            if (!equipped.Contains(item.GUID))
            {
                snapshot.BagItems.Add(new ItemsFileRecord { ItemId = item.GUID, ItemSdbId = item.SdbId, Durability = item.Durability, Modules = item.Modules?.ToList() });
            }
        }

        foreach (var resource in _resources.Values)
        {
            if (resource.SdbId != 10 && resource.Quantity > 0)
            {
                snapshot.Resources.Add(new ResourcesFileRecord { ItemSdbId = resource.SdbId, Quantity = resource.Quantity, Quality = GetResourceQuality(resource.SdbId) });
            }
        }

        snapshot.Crystite = GetResourceQuantity(10);
        return snapshot;
    }

    private void ApplySavedLoadoutGear(CharacterFileRecord localChar)
    {
        if (localChar.LoadoutGear == null)
        {
            return;
        }

        // GUIDs the save owns: a freshly generated default item that happens to reuse one must not delete it.
        var keep = new HashSet<ulong>(localChar.BagItems?.Select(b => b.ItemId) ?? []);
        foreach (var records in localChar.LoadoutGear.Values)
        {
            foreach (var record in records ?? [])
            {
                keep.Add(record.ItemGuid);
            }
        }

        foreach (var (chassisKey, gear) in localChar.LoadoutGear)
        {
            if (!uint.TryParse(chassisKey, out var chassis) || gear == null)
            {
                continue;
            }

            int loadoutId = GetLoadoutIdForChassis(chassis);
            if (loadoutId == 0 || !_loadouts.TryGetValue(loadoutId, out var loadout) || loadout.LoadoutConfigs == null)
            {
                continue; // no longer owned: its items were not restored
            }

            // Drop the default items generated for this loadout; the saved ones replace them.
            foreach (var config in loadout.LoadoutConfigs)
            {
                foreach (var slotted in config.Items ?? [])
                {
                    if (!keep.Contains(slotted.ItemGUID))
                    {
                        _items.TryRemove(slotted.ItemGUID, out _);
                    }
                }
            }

            for (int ci = 0; ci < loadout.LoadoutConfigs.Length; ci++)
            {
                var items = new List<LoadoutConfig_Item>();
                foreach (var record in gear.Where(g => g.ConfigIndex == ci && g.SdbId != 0))
                {
                    // QA 2026-10-06: the web host's default starting gear uses per-frame placeholder GUIDs (0x4646<frame><slot>),
                    // identical for every character: two players then shared item GUIDs. Give such items a real unique GUID.
                    var savedGuid = (record.ItemGuid >> 48) == 0x4646 ? 0 : record.ItemGuid;
                    var guid = RegisterItem(savedGuid, record.SdbId, record.Durability, record.Modules?.ToArray());
                    items.Add(new LoadoutConfig_Item { ItemGUID = guid, SlotIndex = record.SlotTypeId });
                }

                loadout.LoadoutConfigs[ci].Items = [.. items];
            }
        }
    }

    /// <summary>Follows the character to another shard on a zone transfer.</summary>
    public void Rehome(IShard shard) => _shard = shard;

    public CharacterInventory(IShard shard, INetworkClient player, CharacterEntity character)
    {
        _shard = shard;
        _player = player;
        _character = character;
        _items = new();
        _resources = new();
        _loadouts = new();
    }

    public bool EnablePartialUpdates { get; set; }
    public IReadOnlyDictionary<ulong, Item> Items => _items;
    public IReadOnlyDictionary<uint, Resource> Resources => _resources;

    /// <summary>Incremented by every inventory change; the persistence tick saves when it moved.</summary>
    public int Version => System.Threading.Volatile.Read(ref _version);

    private int _version;

    private void MarkDirty() => System.Threading.Interlocked.Increment(ref _version);

    public void LoadHardcodedInventory() => LoadHardcodedInventory(includeFallbackBag: true);

    /// <param name="includeFallbackBag">false for a save that already holds a full inventory snapshot.</param>
    public void LoadHardcodedInventory(bool includeFallbackBag)
    {
        if (includeFallbackBag)
        {
            foreach (uint item in HardcodedCharacterData.FallbackInventoryItems)
            {
                if (HardcodedCharacterData.TempCharCreateLoadouts.Any(x => x.Value == item) && _items.Values.Any(x => x.SdbId == item))
                {
                    continue; // a persisted owned chassis was restored before fallback defaults
                }

                CreateItem(item);
            }

            foreach ((uint resource, uint quantity) in HardcodedCharacterData.FallbackInventoryResources)
            {
                AddResource(resource, quantity);
            }
        }

        foreach (var chassisId in StarterBattleframes)
        {
            EnsureBattleframeLoadout(chassisId);
        }
    }

    /// <summary>Builds a loadout only for a configured combat chassis once ownership is established.</summary>
    public bool EnsureBattleframeLoadout(uint chassisId)
    {
        if (_loadouts.Values.Any(l => l.ChassisID == chassisId))
        {
            return true;
        }

        var create = HardcodedCharacterData.TempCharCreateLoadouts.FirstOrDefault(kv => kv.Value == chassisId);
        if (create.Key == 0 || create.Key is 246 or 247)
        {
            return false;
        }

        var fallback = HardcodedCharacterData.TempHardcodedLoadouts.FirstOrDefault(l => l.ChassisId == chassisId);
        if (fallback != null && StarterBattleframes.Contains(chassisId))
        {
            HardcodedCharacterData.GenerateLoadoutAndItems(this, fallback);
        }
        else
        {
            HardcodedCharacterData.GenerateCharCreateLoadoutAndItems(this, create.Key, chassisId);
        }

        return true;
    }

    /// <summary>AUDIT: chassis of every loadout (the character's battleframes).</summary>
    public List<uint> GetLoadoutChassisIds() => _loadouts.Values.Select(l => l.ChassisID).Where(c => c != 0).Distinct().ToList();

    public int GetLoadoutIdForChassis(uint chassisId)
    {
        foreach (var (loadoutId, loadout) in _loadouts)
        {
            if (loadout.ChassisID == chassisId)
            {
                return loadoutId;
            }
        }

        return 0;
    }

    public void LoadCharacterInventory(CharacterFileRecord localChar)
    {
        try
        {
            // Reserve persisted IDs before allocating defaults: generated equipment must not overwrite
            // a saved chassis or consume an ID that will later be restored as another gear item.
            _restoringItemGuids = new HashSet<ulong>(localChar?.BagItems?.Select(x => x.ItemId) ?? []);
            foreach (var records in localChar?.LoadoutGear?.Values.AsEnumerable() ?? [])
            {
                foreach (var record in records ?? [])
                {
                    _restoringItemGuids.Add(record.ItemGuid);
                }
            }

            foreach (var record in localChar?.Gear ?? [])
            {
                _restoringItemGuids.Add(record.ItemGuid);
            }

            RestoreOwnedChassisDescriptors(localChar);
            LoadCharacterInventoryCore(localChar);
        }
        finally
        {
            _restoringItemGuids.Clear();
        }
    }

    private void RestoreOwnedChassisDescriptors(CharacterFileRecord localChar)
    {
        if (localChar?.BagItems == null)
        {
            return;
        }

        var eligible = new HashSet<uint>(StarterBattleframes);
        if (localChar.Unlocks != null && localChar.Unlocks.TryGetValue("battleframe", out var owned))
        {
            eligible.UnionWith(owned);
        }

        eligible.Add((uint)localChar.FrameSdbId);
        eligible.RemoveWhere(frame => !HardcodedCharacterData.TempCharCreateLoadouts.Any(x => x.Value == frame && x.Key != 0 && x.Key is not 246 and not 247));

        var identities = localChar.BagItems.Select(x => (Guid: x.ItemId, SdbId: x.ItemSdbId))
            .Concat((localChar.LoadoutGear?.Values.AsEnumerable() ?? []).SelectMany(records => records ?? []).Select(x => (Guid: x.ItemGuid, SdbId: x.SdbId)))
            .Concat((localChar.Gear ?? []).Select(x => (Guid: x.ItemGuid, SdbId: x.SdbId)))
            .GroupBy(x => x.Guid).ToDictionary(x => x.Key, x => x.Select(y => y.SdbId).Distinct().ToArray());

        foreach (var frame in eligible.OrderBy(x => x))
        {
            var descriptors = localChar.BagItems.Where(x => x.ItemSdbId == frame).ToArray();
            var usable = descriptors.Where(x => x.ItemId == 0 || (x.ItemId >> 48) == 0x4646 || identities[x.ItemId].All(sdb => sdb == frame)).ToArray();
            var chosen = usable.FirstOrDefault(x => x.ItemId != 0 && (x.ItemId >> 48) != 0x4646 && x.ItemId is not 1536337344062485245ul and not 2256965954967900669ul and not 8885818829252295677ul) ?? usable.FirstOrDefault();
            if (descriptors.Length > 1 || usable.Length != descriptors.Length)
            {
                _logger.Warning("Character {CharacterId}: reconciling duplicate or conflicting saved chassis {ChassisId} descriptors", localChar.CharacterGuid, frame);
            }

            if (chosen == null)
            {
                continue;
            }

            var savedGuid = chosen.ItemId;
            if (savedGuid == 0 || (savedGuid >> 48) == 0x4646 || savedGuid is 1536337344062485245ul or 2256965954967900669ul or 8885818829252295677ul)
            {
                _logger.Warning("Character {CharacterId}: migrating shared or missing saved chassis {ChassisId} identity", localChar.CharacterGuid, frame);
                savedGuid = 0;
            }

            RegisterItem(savedGuid, frame, chosen.Durability ?? 1000, chosen.Modules?.ToArray());
        }
    }

    private void LoadCharacterInventoryCore(CharacterFileRecord localChar)
    {
        LoadHardcodedInventory(includeFallbackBag: localChar == null || localChar.InventorySchema < 1);

        if (localChar == null)
        {
            return;
        }

        if (localChar.Unlocks != null && localChar.Unlocks.TryGetValue("battleframe", out var ownedFrames))
        {
            foreach (var ownedChassisId in ownedFrames)
            {
                EnsureBattleframeLoadout(ownedChassisId);
            }
        }

        // Existing saves may have selected an advanced frame before explicit entitlements were persisted.
        EnsureBattleframeLoadout((uint)localChar.FrameSdbId);

        if (localChar.Resources != null)
        {
            foreach (var res in localChar.Resources)
            {
                if (res.ItemSdbId != 0 && res.Quantity > 0)
                {
                    SetResource(res.ItemSdbId, res.Quantity);
                    SetResourceQuality(res.ItemSdbId, res.Quality);
                }
            }
        }

        // Release 2026-10-03: the persisted balance is authoritative, including 0 (a stale resource entry must not
        // survive a spent balance).
        SetResource(10, localChar.Crystite);

        if (localChar.BagItems != null)
        {
            foreach (var b in localChar.BagItems)
            {
                if (b.ItemSdbId != 0)
                {
                    // QA 2026-10-06: the web host's starter bag used the same three item GUIDs for every character.
                    var bagGuid = b.ItemId is 1536337344062485245ul or 2256965954967900669ul or 8885818829252295677ul ? 0 : b.ItemId;
                    // QA 2026-10-08: the loadouts above already hold one chassis item per owned frame; a saved copy is a duplicate
                    // (one extra chassis item was saved at every login).
                    if (_loadouts.Values.Any(l => l.ChassisID == b.ItemSdbId) && _items.Values.Any(i => i.SdbId == b.ItemSdbId))
                    {
                        continue;
                    }

                    // BUG-0156: saves written before the fix hold resource-flagged items as instances; fold them back
                    // into their resource stack (one unit each).
                    if (IsResourceFlagged(b.ItemSdbId))
                    {
                        SetResource(b.ItemSdbId, GetResourceQuantity(b.ItemSdbId) + 1);
                        continue;
                    }

                    RegisterItem(bagGuid, b.ItemSdbId, b.Durability ?? 1000, b.Modules?.ToArray());
                }
            }
        }

        // Release gate 2026-09-28: a full snapshot restores every frame's equipped gear with its original GUIDs.
        if (localChar.InventorySchema >= 1)
        {
            ApplySavedLoadoutGear(localChar);
            return;
        }

        uint chassisId = (uint)localChar.FrameSdbId;
        int loadoutId = GetLoadoutIdForChassis(chassisId);
        if (loadoutId == 0)
        {
            // A saved, unsupported chassis must not create an owned loadout from gear data.
            return;
        }

        if (localChar.Gear != null && localChar.Gear.Count > 0)
        {
            var pveItems = new List<LoadoutConfig_Item>();
            foreach (var gear in localChar.Gear)
            {
                if (gear.SdbId != 0)
                {
                    var savedGuid = gear.ItemGuid != 0 && (gear.ItemGuid >> 48) != 0x4646 ? gear.ItemGuid : 0; // QA 2026-10-06: 0x4646 = shared placeholder GUID
                    var guid = RegisterItem(savedGuid, gear.SdbId);
                    pveItems.Add(new LoadoutConfig_Item { ItemGUID = guid, SlotIndex = gear.SlotTypeId });
                }
            }

            if (_loadouts.TryGetValue(loadoutId, out var loadout))
            {
                if (loadout.LoadoutConfigs != null && loadout.LoadoutConfigs.Length > 0)
                {
                    loadout.LoadoutConfigs[0].Items = [.. pveItems];
                }
            }
            else
            {
                var newLoadout = new Loadout
                {
                    FrameLoadoutId = loadoutId,
                    ChassisID = chassisId,
                    LoadoutName = $"Loadout {loadoutId}",
                    LoadoutType = "battleframe",
                    LoadoutConfigs = [
                        new LoadoutConfig
                        {
                            ConfigID = 0,
                            ConfigName = "pve",
                            Items = [.. pveItems],
                            Visuals = [],
                            Perks = [],
                            PerkBandwidth = 21
                        },
                        new LoadoutConfig
                        {
                            ConfigID = 1,
                            ConfigName = "pvp",
                            Items = [.. pveItems],
                            Visuals = [],
                            Perks = [],
                            PerkBandwidth = 21
                        }
                    ]
                };
                AddLoadout(newLoadout);
            }
        }
        else
        {
            // Fallback: generate authentic default loadout for this chassis so the character is never unarmed or loadout-less
            var hardcoded = HardcodedCharacterData.TempHardcodedLoadouts.FirstOrDefault(l => l.ChassisId == chassisId);
            if (hardcoded != null)
            {
                HardcodedCharacterData.GenerateLoadoutAndItems(this, hardcoded);
            }
            else
            {
                uint charCreateId = HardcodedCharacterData.TempCharCreateLoadouts.FirstOrDefault(kvp => kvp.Value == chassisId).Key;
                if (charCreateId != 0)
                {
                    HardcodedCharacterData.GenerateCharCreateLoadoutAndItems(this, charCreateId, chassisId);
                }
            }
        }
    }

    /// <summary>
    /// Get a loadout from the inventory by loadoutId
    /// </summary>
    /// <param name="loadoutId">The id of the loadout to get</param>
    /// <returns>The loadout data as LoadoutReferenceData or null if the loadoutId was invalid</returns>
    public LoadoutReferenceData GetLoadoutReferenceData(int loadoutId)
    {
        if (!_loadouts.TryGetValue(loadoutId, out var loadout))
        {
            return null;
        }

        var refData = new LoadoutReferenceData()
                      {
                          LoadoutId = loadoutId,
                          ChassisId = loadout.ChassisID
                      };

        if (loadout.LoadoutConfigs != null && loadout.LoadoutConfigs.Length > 0)
        {
            var pveConfig = loadout.LoadoutConfigs[0];
            if (pveConfig.Items != null)
            {
                foreach (var itemRef in pveConfig.Items)
                {
                    if (_items.TryGetValue(itemRef.ItemGUID, out var item))
                    {
                        refData.SlottedItemsPvE[(LoadoutSlotType)itemRef.SlotIndex] = item.SdbId;
                        if (item.Modules is { Length: > 0 })
                        {
                            refData.SlotModulesPvE[(LoadoutSlotType)itemRef.SlotIndex] = item.Modules;
                        }
                    }
                }
            }

            refData.PerksPvE = pveConfig.Perks ?? [];
        }

        if (loadout.LoadoutConfigs != null && loadout.LoadoutConfigs.Length > 1)
        {
            var pvpConfig = loadout.LoadoutConfigs[1];
            if (pvpConfig.Items != null)
            {
                foreach (var itemRef in pvpConfig.Items)
                {
                    if (_items.TryGetValue(itemRef.ItemGUID, out var item))
                    {
                        refData.SlottedItemsPvP[(LoadoutSlotType)itemRef.SlotIndex] = item.SdbId;
                    }
                }
            }
        }

        return refData;
    }

    /// <summary>AUDIT: perks selected for a loadout (PvE config), used to run perk passives.</summary>
    public uint[] GetLoadoutPerks(int loadoutId)
    {
        if (_loadouts.TryGetValue(loadoutId, out var loadout) && loadout.LoadoutConfigs != null && loadout.LoadoutConfigs.Length > 0)
        {
            return loadout.LoadoutConfigs[0].Perks ?? [];
        }

        return [];
    }

    /// <summary>
    /// AUDIT pass 9: the modules of the item instance slotted in a loadout slot (PvE config), e.g. a crafted Medical
    /// System's "Medical System Prefix: Adrenal/Restoring" (dbitems::ItemModule 130415, action ability 40070).
    /// </summary>
    public uint[] GetSlottedItemModules(int loadoutId, LoadoutSlotType slot)
    {
        if (_loadouts.TryGetValue(loadoutId, out var loadout) && loadout.LoadoutConfigs is { Length: > 0 } && loadout.LoadoutConfigs[0].Items != null)
        {
            foreach (var itemRef in loadout.LoadoutConfigs[0].Items)
            {
                if (itemRef.SlotIndex == (byte)slot && _items.TryGetValue(itemRef.ItemGUID, out var item))
                {
                    return item.Modules ?? [];
                }
            }
        }

        return [];
    }

    internal bool IsEquippedItem(int loadoutId, LoadoutSlotType slot, ulong guid)
    {
        return guid != 0 && _loadouts.TryGetValue(loadoutId, out var loadout) &&
            loadout.LoadoutConfigs is { Length: > 0 } &&
            loadout.LoadoutConfigs[0].Items?.Any(item => item.SlotIndex == (byte)slot && item.ItemGUID == guid) == true;
    }

    public void SetLoadoutPerks(int loadoutId, IEnumerable<uint> perks, uint? bandwidth = null)
    {
        if (_loadouts.TryGetValue(loadoutId, out var loadout) && loadout.LoadoutConfigs != null && loadout.LoadoutConfigs.Length > 0)
        {
            loadout.LoadoutConfigs[0].Perks = [.. perks];
            loadout.LoadoutConfigs[0].PerkBandwidth = bandwidth ?? 21;
        }
    }

    /// <summary>Perk pool of a loadout from its frame level (release gate 2026-09-28, see PerkLoadoutRules).</summary>
    public void SetPerkBandwidth(int loadoutId, uint bandwidth)
    {
        if (_loadouts.TryGetValue(loadoutId, out var loadout) && loadout.LoadoutConfigs != null)
        {
            for (int i = 0; i < loadout.LoadoutConfigs.Length; i++)
            {
                loadout.LoadoutConfigs[i].PerkBandwidth = bandwidth;
            }
        }
    }

    /// <summary>Round 8: the loadout's perk lock-in timer (LoadoutConfig.perk_respec_remaining_sec in PerkSelection.lua).</summary>
    public void SetPerkRespecLock(int loadoutId, uint remainingSeconds)
    {
        if (_loadouts.TryGetValue(loadoutId, out var loadout) && loadout.LoadoutConfigs != null)
        {
            for (int i = 0; i < loadout.LoadoutConfigs.Length; i++)
            {
                loadout.LoadoutConfigs[i].PerkRespecLockRemainingSeconds = remainingSeconds;
            }
        }
    }

    /// <summary>Loadout ids owned by the character.</summary>
    public List<int> GetLoadoutIds() => _loadouts.Keys.ToList();

    /// <summary>
    /// Round 8: inventory weight as the Inventory panel's gear tab shows it (Player.GetInventoryWeight): one per gear
    /// item (weapons, ability/frame modules, backpacks) that is not slotted in any loadout. Battleframes (chassis),
    /// bag items, consumables and resources are weightless (the Items tab reads "unlimited").
    /// PIN deviation: the reconstruction's starter bag (<see cref="HardcodedCharacterData.FallbackInventoryItems"/>, about
    /// 160 unslotted gear pieces, far more than a retail starter) is weightless too - otherwise every new character would
    /// start over the 155 capacity. Each starter piece exempts one owned copy of that item.
    /// </summary>
    public int GetGearWeight()
    {
        var starterAllowance = HardcodedCharacterData.FallbackInventoryItems.GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        var slotted = new HashSet<ulong>();
        foreach (var loadout in _loadouts.Values)
        {
            if (loadout.LoadoutConfigs == null)
            {
                continue;
            }

            foreach (var config in loadout.LoadoutConfigs)
            {
                if (config.Items == null)
                {
                    continue;
                }

                foreach (var slot in config.Items)
                {
                    slotted.Add(slot.ItemGUID);
                }
            }
        }

        int weight = 0;
        foreach (var (guid, item) in _items)
        {
            if (item.SubInventory != (byte)InventoryType.Gear || slotted.Contains(guid))
            {
                continue;
            }

            var root = SDBInterface.GetRootItem(item.SdbId);
            if (root != null && root.Type == (byte)ItemType.Chassis)
            {
                continue;
            }

            if (starterAllowance.TryGetValue(item.SdbId, out var allowance) && allowance > 0)
            {
                starterAllowance[item.SdbId] = allowance - 1;
                continue;
            }

            weight++;
        }

        return weight;
    }

    /// <summary>True when <paramref name="sdbId"/> would be stored as a weighted gear item.</summary>
    public bool IsWeightedGear(uint sdbId)
    {
        var root = SDBInterface.GetRootItem(sdbId);
        return root != null && root.Type != (byte)ItemType.Chassis && GetInventoryTypeByItemType(root.Type) == (byte)InventoryType.Gear;
    }

    /// <summary>Chassis of a loadout, or 0 when the character does not own that loadout.</summary>
    public uint GetChassisForLoadout(int loadoutId) => _loadouts.TryGetValue(loadoutId, out var loadout) ? loadout.ChassisID : 0;

    public void SetItemDurability(ulong guid, ushort durability)
    {
        if (_items.TryGetValue(guid, out var item))
        {
            item.Durability = durability;
            _items[guid] = item;
            SendItemUpdate(guid);
        }
    }


    /// <summary>The first item of this type already held, else a new one.</summary>
    public ulong GetOrCreateItem(uint sdbId)
    {
        foreach (var (guid, item) in _items)
        {
            if (item.SdbId == sdbId)
            {
                return guid;
            }
        }

        return CreateItem(sdbId);
    }

    public ulong CreateItem(uint sdbId)
    {
        return RegisterItem(0, sdbId);
    }

    /// <summary>
    /// PIN RECONSTRUCTION (BUG-0078): creates an item with an explicit maximum durability, as
    /// classic 0.7/0.8 crafted gear had - its service life came from the quality of the resources it
    /// was made from rather than being fixed by the item template.
    /// </summary>
    public ulong CreateItemWithDurability(uint sdbId, uint durability)
    {
        return RegisterItem(0, sdbId, durability);
    }

    public ulong RegisterItem(ulong guid, uint sdbId, uint durability = 1000, uint[] modules = null)
    {
        if (guid == 0)
        {
            do
            {
                guid = _shard.GetNextGuid((byte)GuidService.AdditionalTypes.Item);
            }
            while (guid == 0 || _items.ContainsKey(guid) || _restoringItemGuids.Contains(guid));
        }

        Item item = new Item()
        {
            SdbId = sdbId,
            GUID = guid,
            SubInventory = GetInventoryTypeByItemTypeId(sdbId),
            Durability = (ushort)Math.Min(durability, (uint)ushort.MaxValue),
            DynamicFlags = 0,
            TimestampEpoch = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Modules = modules ?? [],
            Unk1 = 0,
            Unk3 = 0,
            Unk4 = 0,
            Unk5 = 0,
            Unk6 = [],
            Unk7 = 0,
        };

        _items[guid] = item;
        SendItemUpdate(guid);
        return guid;
    }

    /// <summary>
    /// Adds resources carrying a classic quality level (1-1000). The stack's quality becomes the
    /// quantity-weighted average of what was already there and what is being added.
    /// </summary>
    public void AddResource(uint sdbId, uint quantity, uint qualityLevel)
    {
        if (quantity > 0 && qualityLevel > 0)
        {
            var existingQuantity = GetResourceQuantity(sdbId);
            var existingQuality = GetResourceQuality(sdbId);

            if (existingQuantity == 0 || existingQuality == 0)
            {
                _resourceQuality[sdbId] = Math.Clamp(qualityLevel, 1u, 1000u);
            }
            else
            {
                ulong weighted = ((ulong)existingQuality * existingQuantity) + ((ulong)Math.Clamp(qualityLevel, 1u, 1000u) * quantity);
                ulong total = (ulong)existingQuantity + quantity;
                _resourceQuality[sdbId] = (uint)Math.Clamp(weighted / total, 1UL, 1000UL);
            }
        }

        AddResource(sdbId, quantity);
    }

    /// <summary>
    /// Classic quality level (1-1000) of a resource stack, or 0 when the stack has no recorded
    /// quality (seeded starter resources, or resources granted before quality was tracked).
    /// </summary>
    public uint GetResourceQuality(uint sdbId) => _resourceQuality.TryGetValue(sdbId, out var quality) ? quality : 0u;

    /// <summary>Sets a resource stack's classic quality level directly (used when loading a save).</summary>
    public void SetResourceQuality(uint sdbId, uint qualityLevel)
    {
        MarkDirty();
        if (qualityLevel > 0)
        {
            _resourceQuality[sdbId] = Math.Clamp(qualityLevel, 1u, 1000u);
        }
    }

    public void AddResource(uint sdbId, uint quantity)
    {
        if (!_resources.ContainsKey(sdbId))
        {
            Resource resource = new Resource()
            {
                Quantity = 0,
                SdbId = sdbId,
                SubInventory = GetInventoryTypeByItemTypeId(sdbId),
                TextKey = string.Empty,
                Unk2 = 0,
            };

            _resources[sdbId] = resource;
        }

        var res = _resources[sdbId];
        res.Quantity += quantity;
        _resources[sdbId] = res;
        SendResourceUpdate(sdbId);

        // Round 26: crystite income feeds "Earn X Crystite" mission/bounty rows.
        if (sdbId == 10 && quantity > 0 && _player is INetworkPlayer earner)
        {
            _shard?.Missions?.OnPlayerStat(earner, Systems.Missions.MissionStat.CrystiteEarned, quantity);
        }
    }

    public void SetResource(uint sdbId, uint quantity)
    {
        if (quantity == 0)
        {
            // Like a consumption that reaches zero: drop the entry. Keeping zero-quantity entries grew the resource
            // list without bound (7546 entries after the TestDrive item sweep, 2026-10-04), which overflowed the
            // 254-entry full inventory packet and froze the client. SendResourceUpdate still reports quantity 0.
            _resources.TryRemove(sdbId, out _);
            SendResourceUpdate(sdbId);
            return;
        }

        if (!_resources.ContainsKey(sdbId))
        {
            Resource resource = new Resource()
            {
                Quantity = quantity,
                SdbId = sdbId,
                SubInventory = GetInventoryTypeByItemTypeId(sdbId),
                TextKey = string.Empty,
                Unk2 = 0,
            };

            _resources[sdbId] = resource;
        }
        else
        {
            var res = _resources[sdbId];
            res.Quantity = quantity;
            _resources[sdbId] = res;
        }

        SendResourceUpdate(sdbId);
    }

    public void AddItemOrResource(uint sdbId, uint quantity = 1)
    {
        if (sdbId == 0 || quantity == 0)
        {
            return;
        }

        var itemInfo = SDBInterface.GetRootItem(sdbId);
        bool isResource = _resources.ContainsKey(sdbId) ||
                          sdbId == 10 || // Crystite
                          sdbId == 56 || // Beta Crystite / Credits
                          sdbId == 82628 || // Melded Crystite
                          sdbId == 86621 || // Dark Crystite
                          sdbId == 75101 || sdbId == 75102 || sdbId == 75104 || // Salvaged Metal/Electronics/Alloys
                          sdbId == 30404 || sdbId == 30405 || sdbId == 30406 || sdbId == 30409 || // Minerals
                          sdbId == 86668 || sdbId == 86670 || sdbId == 86671 || sdbId == 86674 || // Ores
                          (itemInfo != null && (itemInfo.Type == (byte)ItemType.ResourceItem || itemInfo.StackSize > 1)) ||
                          IsResourceFlagged(sdbId);

        if (isResource)
        {
            AddResource(sdbId, quantity);
        }
        else
        {
            for (uint i = 0; i < quantity; i++)
            {
                CreateItem(sdbId);
            }
        }
    }

    /// <summary>
    /// BUG-0156: a basic item the SDB flags as a resource (flag 0x10, e.g. Accord Merit Points 80404: type 0,
    /// stack 1) is a currency/token, not an object. Stored as item instances, every point became its own inventory
    /// entry: the client logged "Found resource item in the items pile", and the hundreds of entries sent at login
    /// flooded the UI components that listen to inventory changes (the loadout screen then no longer received its
    /// open message: blank 3D preview). Limited to basic items: flagged consumables and modules keep their
    /// existing item handling.
    /// </summary>
    internal static bool IsResourceFlagged(uint sdbId)
    {
        var itemInfo = SDBInterface.GetRootItem(sdbId);
        return itemInfo != null && itemInfo.Type == (byte)ItemType.Basic && ((ItemFlags)itemInfo.Flags).HasFlag(ItemFlags.Resource);
    }

    public uint GetResourceQuantity(uint sdbId)
    {
        return _resources.TryGetValue(sdbId, out var res) ? res.Quantity : 0u;
    }

    public bool HasItem(uint sdbId)
    {
        return _items.Values.Any(i => i.SdbId == sdbId);
    }

    /// <summary>AUDIT: true when the character owns at least one of the item, either as an item or a stacked resource.</summary>
    public bool HasItemOrResource(uint sdbId)
    {
        return (_resources.TryGetValue(sdbId, out var res) && res.Quantity > 0) || HasItem(sdbId);
    }

    public int GetItemCount(uint sdbId)
    {
        return _items.Values.Count(i => i.SdbId == sdbId);
    }

    public bool ConsumeResource(uint sdbId, uint cost)
    {
        lock (_resources)
        {
            if (!_resources.TryGetValue(sdbId, out var res))
            {
                return false;
            }

            if (res.Quantity < cost)
            {
                return false;
            }

            res.Quantity -= cost;

            if (res.Quantity > 0)
            {
                _resources[sdbId] = res;
            }
            else
            {
                _resources.TryRemove(sdbId, out _);
            }
        }

        SendResourceUpdate(sdbId);
        return true;
    }

    public bool ConsumeItem(uint sdbId, uint quantity = 1)
    {
        lock (_items)
        {
            var matching = _items.Where(kvp => kvp.Value.SdbId == sdbId).Take((int)quantity).ToList();
            if (matching.Count < quantity)
            {
                return false;
            }

            foreach (var kvp in matching)
            {
                _items.TryRemove(kvp.Key, out _);
            }
        }

        SendFullInventory();
        return true;
    }

    public bool ConsumeItemOrResource(uint sdbId, uint quantity = 1)
    {
        if (_resources.ContainsKey(sdbId) || sdbId == 10 || sdbId == 56 || sdbId == 82628 || sdbId == 86621 ||
            sdbId == 75101 || sdbId == 75102 || sdbId == 75104 ||
            sdbId == 30404 || sdbId == 30405 || sdbId == 30406 || sdbId == 30409 ||
            sdbId == 86668 || sdbId == 86670 || sdbId == 86671 || sdbId == 86674)
        {
            return ConsumeResource(sdbId, quantity);
        }

        if (_items.Values.Any(i => i.SdbId == sdbId))
        {
            return ConsumeItem(sdbId, quantity);
        }

        return false;
    }

    public bool RemoveItem(ulong guid)
    {
        if (_items.TryRemove(guid, out _))
        {
            SendFullInventory();
            return true;
        }

        return false;
    }

    /// <summary>Removes an item without sending the full inventory packet (callers batch the update and then call
    /// <see cref="SendFullInventory"/> once). RemoveItem sends the whole inventory per item, which made the TestDrive
    /// item sweep push ~40 KB per removed item and stall the client for minutes (2026-10-04).</summary>
    public bool RemoveItemQuietly(ulong guid)
    {
        if (_items.TryRemove(guid, out _))
        {
            MarkDirty();
            return true;
        }

        return false;
    }

    /// <summary>Puts resource quantities back to a snapshot without one update per resource; returns true when anything changed.</summary>
    public bool RestoreResourcesQuietly(IReadOnlyDictionary<uint, uint> snapshot)
    {
        var changed = false;
        foreach (var (sdbId, resource) in _resources.ToArray())
        {
            if (!snapshot.TryGetValue(sdbId, out var quantity) || quantity == 0)
            {
                changed |= _resources.TryRemove(sdbId, out _);
            }
            else if (resource.Quantity != quantity)
            {
                var r = resource;
                r.Quantity = quantity;
                _resources[sdbId] = r;
                changed = true;
            }
        }

        if (changed)
        {
            MarkDirty();
        }

        return changed;
    }

    public bool TryGetItem(ulong guid, out Item item)
    {
        return _items.TryGetValue(guid, out item);
    }

    /// <summary>Reads the current durability of an owned item equipped in the active PvE config.</summary>
    public bool TryGetEquippedItemDurability(int loadoutId, LoadoutSlotType slot, out ushort durability)
    {
        durability = 0;
        if (!_loadouts.TryGetValue(loadoutId, out var loadout) || loadout.LoadoutConfigs is not { Length: > 0 })
        {
            return false;
        }

        foreach (var equipped in loadout.LoadoutConfigs[0].Items ?? [])
        {
            if (equipped.SlotIndex == (byte)slot && _items.TryGetValue(equipped.ItemGUID, out var item))
            {
                durability = item.Durability;
                return true;
            }
        }

        return false;
    }

    public bool UpdateItemModules(ulong guid, uint[] modules)
    {
        if (_items.TryGetValue(guid, out var item))
        {
            item.Modules = modules;
            _items[guid] = item;
            SendItemUpdate(guid);
            return true;
        }

        return false;
    }

    public void AddLoadout(Loadout loadout)
    {
        MarkDirty();
        _loadouts[loadout.FrameLoadoutId] = loadout;
    }

    /// <summary>QA 2026-10-09: the character's CurrentWeight/EncumberedWeight (Player.GetInventoryWeight, the "x/y"
    /// counter of the inventory and market sell panels) were hard-coded 0/255; they now follow the gear weight and the
    /// capacity the server enforces (155 + 10 per inventory expansion).</summary>
    public void RefreshWeight()
    {
        _character?.SetInventoryWeight(GetGearWeight(), Systems.Transactions.InventoryCapacity.Capacity(_character));
    }

    public void SendFullInventory()
    {
        MarkDirty();
        if (_items.Count > (255 * 3) - 1)
        {
            _logger.Warning("Too many items in inventory ({Count}), clamping to maximum supported items for full inventory packet", _items.Count);
        }

        if (_resources.Count > 254)
        {
            _logger.Warning("Too many resources in inventory ({Count}), clamping to maximum supported resources for full inventory packet", _resources.Count);
        }

        if (_loadouts.Count > 254)
        {
            _logger.Warning("Too many loadouts in inventory ({Count}), clamping to maximum supported loadouts for full inventory packet", _loadouts.Count);
        }

        // PIN (BUG-0150): the full packet holds at most 764 items. A plain Take() could drop the equipped chassis and
        // gear of a big inventory, and the client then had no frame item (blank paperdoll, "Requires <frame>" in red).
        // Equipped items and chassis go first; the rest follows in partial updates so the client still gets everything.
        var ordered = OrderItemsForFullInventory();
        var allItems = ordered.Take((255 * 3) - 1).ToArray();
        var overflow = ordered.Skip((255 * 3) - 1).ToArray();
        var resourcesList = _resources.Values.Take(254).ToArray();
        var loadoutsList = _loadouts.Values.Take(254).ToArray();

        var update = new InventoryUpdate()
        {
            ClearExistingData = 1,
            ItemsPart1Length = 0,
            ItemsPart1 = [],
            ItemsPart2Length = 0,
            ItemsPart2 = [],
            ItemsPart3Length = 0,
            ItemsPart3 = [],
            Resources = resourcesList,
            Loadouts = loadoutsList,
            Unk = 1,
            SecondItems = [],
            SecondResources = []
        };

        if (allItems.Length >= 255)
        {
            update.ItemsPart1Length = 255;
            update.ItemsPart1Full = allItems[..255];
            if (allItems.Length >= 510)
            {
                update.ItemsPart2Length = 255;
                update.ItemsPart2Full = allItems[255..510];

                update.ItemsPart3Length = (byte)allItems[510..^0].Length;
                update.ItemsPart3 = allItems[510..^0];
            }
            else
            {
                update.ItemsPart2Length = (byte)allItems[255..^0].Length;
                update.ItemsPart2 = allItems[255..^0];
            }
        }
        else
        {
            update.ItemsPart1Length = (byte)allItems.Length;
            update.ItemsPart1 = allItems;
        }

        if (_player?.NetChannels != null && _player.NetChannels.ContainsKey(ChannelType.ReliableGss))
        {
            _player.NetChannels[ChannelType.ReliableGss].SendMessage(update, _character.EntityId);
            for (int i = 0; i < overflow.Length; i += FullInventoryOverflowChunk)
            {
                var chunk = overflow[i..Math.Min(overflow.Length, i + FullInventoryOverflowChunk)];
                _player.NetChannels[ChannelType.ReliableGss].SendMessage(new InventoryUpdate
                {
                    ClearExistingData = 0,
                    ItemsPart1Length = (byte)chunk.Length,
                    ItemsPart1 = chunk,
                    ItemsPart2Length = 0,
                    ItemsPart2 = [],
                    ItemsPart3Length = 0,
                    ItemsPart3 = [],
                    Resources = [],
                    Loadouts = [],
                    Unk = 1,
                    SecondItems = [],
                    SecondResources = []
                }, _character.EntityId);
            }
        }

        RefreshWeight();
    }

    /// <summary>Items in full-inventory order: equipped gear and every chassis first, then the bag.</summary>
    internal Item[] OrderItemsForFullInventory()
    {
        var equipped = new HashSet<ulong>();
        var chassis = new HashSet<uint>();
        foreach (var loadout in _loadouts.Values)
        {
            chassis.Add(loadout.ChassisID);
            foreach (var config in loadout.LoadoutConfigs ?? [])
            {
                foreach (var slotted in config.Items ?? [])
                {
                    equipped.Add(slotted.ItemGUID);
                }
            }
        }

        // BUG-0152: gear restored from the save is slotted in its loadout but was never flagged IsEquipped, so the
        // client listed it as unequipped (dynamic_flags.is_equipped=false) after every login.
        foreach (var guid in equipped)
        {
            if (_items.TryGetValue(guid, out var item) && (item.DynamicFlags & (byte)ItemDynamicFlags.IsEquipped) == 0)
            {
                item.DynamicFlags = (byte)(item.DynamicFlags | (byte)ItemDynamicFlags.IsEquipped);
                _items[guid] = item;
            }
        }

        return _items.Values
            .OrderBy(i => equipped.Contains(i.GUID) || chassis.Contains(i.SdbId) ? 0 : 1)
            .ToArray();
    }

    /// <summary>Items per partial packet after a full inventory (ItemsPart1Length 255 switches to the fixed-size layout).</summary>
    internal const int FullInventoryOverflowChunk = 254;

    public void SendItemUpdate(ulong guid)
    {
        MarkDirty();
        if (!EnablePartialUpdates)
        {
            return;
        }

        var item = _items[guid];
        var update = new InventoryUpdate()
        {
            ClearExistingData = 0,
            ItemsPart1Length = 1,
            ItemsPart1 =
            [
                item
            ],
            ItemsPart2Length = 0,
            ItemsPart2 = [],
            ItemsPart3Length = 0,
            ItemsPart3 = [],
            Resources = [],
            Loadouts = [],
            Unk = 1,
            SecondItems = [],
            SecondResources = []
        };

        if (_player?.NetChannels != null && _player.NetChannels.ContainsKey(ChannelType.ReliableGss))
        {
            _player.NetChannels[ChannelType.ReliableGss].SendMessage(update, _character.EntityId);
        }

        RefreshWeight();
    }

    public void SendResourceUpdate(uint sdbId)
    {
        MarkDirty();
        if (!EnablePartialUpdates)
        {
            return;
        }

        if (!_resources.TryGetValue(sdbId, out var resource))
        {
            resource = new Resource
            {
                SdbId = sdbId,
                Quantity = 0,
                TextKey = string.Empty,
                SubInventory = 0,
                Unk2 = 0
            };
        }

        var update = new InventoryUpdate()
        {
            ClearExistingData = 0,
            ItemsPart1Length = 0,
            ItemsPart1 = [],
            ItemsPart2Length = 0,
            ItemsPart2 = [],
            ItemsPart3Length = 0,
            ItemsPart3 = [],
            Resources =
            [
                resource
            ],
            Loadouts = [],
            Unk = 1,
            SecondItems = [],
            SecondResources = []
        };

        if (_player?.NetChannels != null && _player.NetChannels.ContainsKey(ChannelType.ReliableGss))
        {
            _player.NetChannels[ChannelType.ReliableGss].SendMessage(update, _character.EntityId);
        }

        RefreshWeight();
    }

    public void SendEquipmentChanges(ulong oldItemGuid, ulong newItemGuid)
    {
        MarkDirty();
        if (!EnablePartialUpdates)
        {
            return;
        }

        var itemChanges = new Item[]
        {
        };

        if (oldItemGuid != 0)
        {
            var oldItem = _items[oldItemGuid];
            itemChanges = [.. itemChanges, oldItem];
        }

        if (newItemGuid != 0)
        {
            var newItem = _items[newItemGuid];
            itemChanges = [.. itemChanges, newItem];
        }

        var update = new InventoryUpdate()
        {
            ClearExistingData = 0,
            ItemsPart1Length = (byte)itemChanges.Length,
            ItemsPart1 = itemChanges,
            ItemsPart2Length = 0,
            ItemsPart2 = [],
            ItemsPart3Length = 0,
            ItemsPart3 = [],
            Resources = [],
            Loadouts = [.. _loadouts.Values],
            Unk = 1,
            SecondItems = [],
            SecondResources = []
        };

        if (_player?.NetChannels != null && _player.NetChannels.ContainsKey(ChannelType.ReliableGss))
        {
            _player.NetChannels[ChannelType.ReliableGss].SendMessage(update, _character.EntityId);
        }

        RefreshWeight();
    }

    /// <summary>QA 2026-10-09 (14.1/14.8): validates before touching the loadout. It used to accept any GUID (an item
    /// not owned emptied the slot, a weapon could go in an ability slot, one item could sit in two slots), always
    /// answered success, edited the active loadout's slots when another loadout was edited, and "unequipped" with an
    /// XOR that set the equipped flag on items that did not have it.</summary>
    public static bool SlotAccepts(LoadoutSlotType slot, uint sdbId)
    {
        var root = SDBInterface.GetRootItem(sdbId);
        if (root == null)
        {
            return true; // unknown item data: do not block (test fixtures, legacy items)
        }

        var type = (ItemType)root.Type;
        return slot switch
        {
            LoadoutSlotType.Primary or LoadoutSlotType.Secondary => type == ItemType.Weapon,
            LoadoutSlotType.Ability1 or LoadoutSlotType.Ability2 or LoadoutSlotType.Ability3 or LoadoutSlotType.AbilityHKM => type == ItemType.AbilityModule,
            LoadoutSlotType.Backpack => type == ItemType.Backpack,
            LoadoutSlotType.Vehicle or LoadoutSlotType.Glider => true,
            _ => type is not (ItemType.Weapon or ItemType.Chassis or ItemType.AbilityModule or ItemType.Consumable or ItemType.ResourceItem),
        };
    }

    public void EquipItemByGUID(int loadoutId, LoadoutSlotType slot, ulong guid) => TryEquipItemByGUID(loadoutId, slot, guid);

    public bool TryEquipItemByGUID(int loadoutId, LoadoutSlotType slot, ulong guid)
    {
        if (!_loadouts.TryGetValue(loadoutId, out var targetLoadout))
        {
            return false;
        }

        if (guid != 0 && !AccordSkillSlotGate.CanEquip(_character, targetLoadout.ChassisID, slot))
        {
            return false;
        }

        if (targetLoadout.LoadoutConfigs == null || targetLoadout.LoadoutConfigs.Length == 0)
        {
            return false;
        }

        if (guid != 0)
        {
            if (!_items.TryGetValue(guid, out var wanted) || !SlotAccepts(slot, wanted.SdbId))
            {
                return false;
            }

            if (targetLoadout.LoadoutConfigs[0].Items?.Any(e => e.ItemGUID == guid && e.SlotIndex != (byte)slot) == true)
            {
                return false; // already in another slot of this loadout
            }
        }

        bool isActive = _character.CurrentLoadout != null && _character.CurrentLoadout.LoadoutID == loadoutId;

        ulong changedOldItemGUID = 0;
        ulong changedNewItemGUID = guid;

        // Unequip old Item (if any)
        if (targetLoadout.LoadoutConfigs[0].Items != null && targetLoadout.LoadoutConfigs[0].Items.Any((e) => e.SlotIndex == (byte)slot))
        {
            // Set Item to unequipped
            var oldItemGUID = targetLoadout.LoadoutConfigs[0].Items.First((e) => e.SlotIndex == (byte)slot).ItemGUID;
            changedOldItemGUID = oldItemGUID;
            if (_items.TryGetValue(oldItemGUID, out var oldItem))
            {
                oldItem.DynamicFlags = (byte)(oldItem.DynamicFlags & ~(byte)ItemDynamicFlags.IsEquipped);
                _items[oldItemGUID] = oldItem;
            }

            // Update CurrentLoadout
            if (isActive)
            {
                _character.CurrentLoadout.SlottedItems[slot] = 0;
            }

            // Update LoadoutConfigs
            targetLoadout.LoadoutConfigs[0].Items = [.. targetLoadout.LoadoutConfigs[0].Items.Where(e => e.SlotIndex != (byte)slot)];
        }

        // Equip new item (if any)
        if (guid != 0 && _items.TryGetValue(guid, out var item))
        {
            // Update Item to Equipped
            item.DynamicFlags = (byte)(item.DynamicFlags | (byte)ItemDynamicFlags.IsEquipped);
            _items[guid] = item;

            // Update CurrentLoadout
            if (isActive)
            {
                _character.CurrentLoadout.SlottedItems[slot] = item.SdbId;
            }

            // Update LoadoutConfig
            var existingItems = targetLoadout.LoadoutConfigs[0].Items ?? [];
            targetLoadout.LoadoutConfigs[0].Items = [.. existingItems, new LoadoutConfig_Item() { ItemGUID = guid, SlotIndex = (byte)slot }];
        }

        // Update StaticInfo when visuals are changed
        var equippedSdbId = (guid != 0 && _items.TryGetValue(guid, out var eqItem)) ? eqItem.SdbId : 0;
        switch (slot)
        {
            case LoadoutSlotType.Glider:
                _character.SetStaticInfo(_character.StaticInfo with { LoadoutGlider = equippedSdbId });
                break;
            case LoadoutSlotType.Vehicle:
                _character.SetStaticInfo(_character.StaticInfo with { LoadoutVehicle = equippedSdbId });
                break;
        }

        SendEquipmentChanges(changedOldItemGUID, changedNewItemGUID);
        return true;
    }

    public void EquipVisualBySdbId(int loadoutId, LoadoutVisualType visual, LoadoutSlotType slot, uint sdb_id)
    {
        if (!_loadouts.TryGetValue(loadoutId, out var targetLoadout))
        {
            return;
        }

        if (targetLoadout.LoadoutConfigs == null || targetLoadout.LoadoutConfigs.Length == 0)
        {
            return;
        }

        // Unequip old item (if any)
        if (targetLoadout.LoadoutConfigs[0].Visuals != null && targetLoadout.LoadoutConfigs[0].Visuals.Any(i => i.VisualType == visual))
        {
            // Update Visuals
            targetLoadout.LoadoutConfigs[0].Visuals = [.. targetLoadout.LoadoutConfigs[0].Visuals.Where(e => e.VisualType != visual)];
        }

        // Equip new item (if any)
        if (sdb_id != 0)
        {
            var existingVisuals = targetLoadout.LoadoutConfigs[0].Visuals ?? [];
            // Update Visuals
            targetLoadout.LoadoutConfigs[0].Visuals =
            [
                .. existingVisuals,
                new LoadoutConfig_Visual() { ItemSdbId = sdb_id, VisualType = visual, Data1 = 0, Data2 = 0, Transform = [] },
            ];
        }

        ulong equippedGUID = 0;
        if (sdb_id != 0)
        {
            foreach (var item in _items.Values)
            {
                if (item.SdbId == sdb_id)
                {
                    equippedGUID = item.GUID;
                    break;
                }
            }
        }

        if (equippedGUID != 0)
        {
            EquipItemByGUID(loadoutId, slot, equippedGUID);
        }
    }

    private byte GetInventoryTypeByItemTypeId(uint sdbId)
    {
        var itemInfo = SDBInterface.GetRootItem(sdbId);
        if (itemInfo != null)
        {
            return GetInventoryTypeByItemType(itemInfo.Type);
        }
        else
        {
            return (byte)InventoryType.Bag;
        }
    }

    private byte GetInventoryTypeByItemType(byte itemType)
    {
        var result = InventoryType.Bag;
        switch ((ItemType)itemType)
        {
            case ItemType.TinkerTools:
                result = InventoryType.Bag;
                break;
            case ItemType.ItemModule:
                result = InventoryType.Bag;
                break;
            case ItemType.PaletteModule:
                result = InventoryType.Bag;
                break;
            case ItemType.CraftingStation:
                result = InventoryType.Bag;
                break;
            case ItemType.ResourceItem:
                result = InventoryType.Bag;
                break;
            case ItemType.LockBoxKey:
                result = InventoryType.Bag;
                break;
            case ItemType.Backpack:
                // PIN RECONSTRUCTION FIX (2026-09-19): Backpack items are an
                // equippable gear slot (LoadoutSlotType.Backpack, see
                // CharacterLoadout.cs), not bag contents - this was hitting the
                // "Unknown InventoryType" default and silently miscategorizing
                // every backpack/jumpjet item as a Bag item (189 occurrences in
                // one session's logs).
                result = InventoryType.Gear;
                break;
            case ItemType.Basic: // NOTE: There are some basic type items and resources that go into cache
                result = InventoryType.Bag;
                break;
            case ItemType.Consumable:
                result = InventoryType.Cache;
                break;
            case ItemType.AbilityModule:
                result = InventoryType.Gear;
                break;
            case ItemType.FrameModule:
                result = InventoryType.Gear;
                break;
            case ItemType.Weapon:
                result = InventoryType.Gear;
                break;
            case ItemType.Chassis:
                result = InventoryType.Gear;
                break;
            default:
                _logger.Warning("Unknown InventoryType for ItemType {ItemType}, defaulting to {Result}", (ItemType)itemType, result);
                break;
        }

        return (byte)result;
    }
}
