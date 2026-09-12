using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using Serilog;
using LoadoutVisualType = AeroMessages.GSS.Character.LoadoutConfig_Visual.LoadoutVisualType;

namespace GameServer.Data;

public class CharacterInventory
{
    private static readonly ILogger _logger = Log.ForContext<CharacterEntity>();

    private readonly Dictionary<ulong, Item> _items; // By guid
    private readonly Dictionary<uint, Resource> _resources; // By typeid
    private readonly Dictionary<int, Loadout> _loadouts; // By loadoutid

    private readonly IShard _shard;
    private readonly INetworkClient _player;
    private readonly CharacterEntity _character;

    public CharacterInventory(IShard shard, INetworkClient player, CharacterEntity character)
    {
        _shard = shard;
        _player = player;
        _character = character;
        _items = [];
        _resources = [];
        _loadouts = [];
    }

    public bool EnablePartialUpdates { get; set; }

    public void LoadHardcodedInventory()
    {
        foreach (uint item in HardcodedCharacterData.FallbackInventoryItems)
        {
            CreateItem(item);
        }

        foreach ((uint resource, uint quantity) in HardcodedCharacterData.FallbackInventoryResources)
        {
            AddResource(resource, quantity);
        }

        foreach (var data in HardcodedCharacterData.TempHardcodedLoadouts)
        {
            HardcodedCharacterData.GenerateLoadoutAndItems(this, data);
        }

        foreach ((uint createId, uint chassisId) in HardcodedCharacterData.TempCharCreateLoadouts)
        {
            HardcodedCharacterData.GenerateCharCreateLoadoutAndItems(this, createId, chassisId);
        }
    }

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

        var pveConfig = loadout.LoadoutConfigs[0];
        var pvpConfig = loadout.LoadoutConfigs[1];
        foreach (var itemRef in pveConfig.Items)
        {
            var item = _items[itemRef.ItemGUID];
            refData.SlottedItemsPvE.Add((LoadoutSlotType)itemRef.SlotIndex, item.SdbId);
        }

        foreach (var itemRef in pvpConfig.Items)
        {
            var item = _items[itemRef.ItemGUID];
            refData.SlottedItemsPvP.Add((LoadoutSlotType)itemRef.SlotIndex, item.SdbId);
        }

        return refData;
    }

    public ulong CreateItem(uint sdbId)
    {
        ulong guid = _shard.GetNextGuid((byte)GuidService.AdditionalTypes.Item);
        Item item = new Item()
        {
            SdbId = sdbId,
            GUID = guid,
            SubInventory = GetInventoryTypeByItemTypeId(sdbId),
            Durability = 1000,
            DynamicFlags = 0,
            TimestampEpoch = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Modules = [],
            Unk1 = 0,
            Unk3 = 0,
            Unk4 = 0,
            Unk5 = 0,
            Unk6 = [],
            Unk7 = 0,
        };

        _items.Add(guid, item);
        SendItemUpdate(guid);
        return guid;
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

            _resources.Add(sdbId, resource);
        }

        var res = _resources[sdbId];
        res.Quantity += quantity;
        _resources[sdbId] = res;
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
                          (itemInfo != null && (itemInfo.Type == (byte)ItemType.ResourceItem || itemInfo.StackSize > 1));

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

    public uint GetResourceQuantity(uint sdbId)
    {
        return _resources.TryGetValue(sdbId, out var res) ? res.Quantity : 0u;
    }

    public bool HasItem(uint sdbId)
    {
        return _items.Values.Any(i => i.SdbId == sdbId);
    }

    public bool ConsumeResource(uint sdbId, uint cost)
    {
        if (!_resources.TryGetValue(sdbId, out var res))
        {
            return false;
        }

        if (res.Quantity < cost)
        {
            return false;
        }
        else
        {
            res.Quantity -= cost;

            if (res.Quantity > 0)
            {
                _resources[sdbId] = res;
            }
            else
            {
                _resources.Remove(sdbId);
            }

            SendResourceUpdate(sdbId);
            return true;
        }
    }

    public bool ConsumeItem(uint sdbId, uint quantity = 1)
    {
        var matching = _items.Where(kvp => kvp.Value.SdbId == sdbId).Take((int)quantity).ToList();
        if (matching.Count < quantity)
        {
            return false;
        }

        foreach (var kvp in matching)
        {
            _items.Remove(kvp.Key);
        }

        SendFullInventory();
        return true;
    }

    public bool ConsumeItemOrResource(uint sdbId, uint quantity = 1)
    {
        if (_resources.ContainsKey(sdbId) || sdbId == 10 || sdbId == 56 || sdbId == 82628)
        {
            return ConsumeResource(sdbId, quantity);
        }

        if (_items.Values.Any(i => i.SdbId == sdbId))
        {
            return ConsumeItem(sdbId, quantity);
        }

        return false;
    }

    public void AddLoadout(Loadout loadout)
    {
        _loadouts.Add(loadout.FrameLoadoutId, loadout);
    }

    public void SendFullInventory()
    {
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

        var allItems = _items.Values.Take((255 * 3) - 1).ToArray();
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
        }
    }

    public void SendItemUpdate(ulong guid)
    {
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
    }

    public void SendResourceUpdate(uint sdbId)
    {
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
    }

    public void SendEquipmentChanges(ulong oldItemGuid, ulong newItemGuid)
    {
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
    }

    public void EquipItemByGUID(int loadoutId, LoadoutSlotType slot, ulong guid)
    {
        ulong changedOldItemGUID = 0;
        ulong changedNewItemGUID = guid;

        // Unequip old Item (if any)
        if (_loadouts[loadoutId].LoadoutConfigs[0].Items.Any((e) => e.SlotIndex == (byte)slot))
        {
            // Set Item to unequipped
            var oldItemGUID = _loadouts[loadoutId].LoadoutConfigs[0].Items.First((e) => e.SlotIndex == (byte)slot).ItemGUID;
            changedOldItemGUID = oldItemGUID;
            var oldItem = _items[oldItemGUID];
            oldItem.DynamicFlags = (byte)(oldItem.DynamicFlags ^ (byte)ItemDynamicFlags.IsEquipped);
            _items[oldItemGUID] = oldItem;

            // Update CurrentLoadout
            _character.CurrentLoadout.SlottedItems[slot] = 0;

            // Update LoadoutConfigs
            _loadouts[loadoutId].LoadoutConfigs[0].Items = [.. _loadouts[loadoutId].LoadoutConfigs[0].Items.Where(e => e.SlotIndex != (byte)slot)];
        }

        // Equip new item (if any)
        if (guid != 0)
        {
            // Update Item to Equipped
            var item = _items[guid];
            item.DynamicFlags = (byte)(item.DynamicFlags | (byte)ItemDynamicFlags.IsEquipped);
            _items[guid] = item;

            // Update CurrentLoadout
            _character.CurrentLoadout.SlottedItems[slot] = item.SdbId;

            // Update LoadoutConfig
            _loadouts[loadoutId].LoadoutConfigs[0].Items = [.. _loadouts[loadoutId].LoadoutConfigs[0].Items, new LoadoutConfig_Item() { ItemGUID = guid, SlotIndex = (byte)slot }];
        }

        // Update StaticInfo when visuals are changed
        var equippedSdbId = (guid != 0) ? _items[guid].SdbId : 0;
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
    }

    public void EquipVisualBySdbId(int loadoutId, LoadoutVisualType visual, LoadoutSlotType slot, uint sdb_id)
    {
        // Unequip old item (if any)
        if (_loadouts[loadoutId].LoadoutConfigs[0].Visuals.Any(i => i.VisualType == visual))
        {
            // Update Visuals
            _loadouts[loadoutId].LoadoutConfigs[0].Visuals = [.. _loadouts[loadoutId].LoadoutConfigs[0].Visuals.Where(e => e.VisualType != visual)];
        }

        // Equip new item (if any)
        if (sdb_id != 0)
        {
            // Update Visuals
            _loadouts[loadoutId].LoadoutConfigs[0].Visuals =
            [
                .. _loadouts[loadoutId].LoadoutConfigs[0].Visuals,
                new LoadoutConfig_Visual() { ItemSdbId = sdb_id, VisualType = visual, Data1 = 0, Data2 = 0, Transform = [] },
            ];
            _ = _items.First(e => e.Value.SdbId == sdb_id).Value;
        }

        var equippedGUID = (sdb_id != 0) ? _items.First(e => e.Value.SdbId == sdb_id).Value.GUID : 0;
        EquipItemByGUID(loadoutId, slot, equippedGUID);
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