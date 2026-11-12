#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using GameServer.Data;
using GameServer.StaticDB;
using Serilog;

namespace GameServer.Systems.Fabrication;

public static class ModuleSocketService
{
    private static readonly ILogger Logger = Log.ForContext(typeof(ModuleSocketService));

    /// <summary>
    /// Validates whether a module can be socketed into a slot of the specified color.
    /// In Firefall 1.6/1.7 RGB architecture:
    /// - Slot Color: 1 = Red (Attack), 2 = Yellow (Utility), 4 = Blue (Defense).
    /// - Module Color: 1 = Red, 2 = Yellow, 3 = Orange (Red+Yellow), 4 = Blue, 5 = Purple (Red+Blue), 6 = Green (Yellow+Blue), 7 = White (Omni), 0 = Colorless.
    /// Bitmask check: (moduleColor & slotColor) != 0.
    /// </summary>
    public static bool CanSocketModule(uint moduleSdbId, byte slotColor)
    {
        if (moduleSdbId == 0)
        {
            return true; // Emptying a slot is always valid
        }

        var module = SDBInterface.GetItemModule(moduleSdbId);
        if (module == null)
        {
            return false;
        }

        var moduleType = SDBInterface.GetItemModuleType(module.ItemModuleType);
        if (moduleType == null)
        {
            return false;
        }

        byte moduleColor = moduleType.Color;
        if (slotColor == 0 || moduleColor == 0 || moduleColor == 7)
        {
            return true; // A real module fits an omnislot; Colorless or White/Omni modules fit any slot.
        }

        return (moduleColor & slotColor) != 0;
    }

    /// <summary>
    /// Handles a SlotModuleRequest from the client.
    /// Validates slot indices, RGB bitmasks, updates inventory, and dispatches SlotModuleResponse.
    /// </summary>
    public static SlotModuleResponse ProcessSlotModuleRequest(INetworkPlayer player, SlotModuleRequest request)
    {
        var inv = player.Inventory;
        if (inv == null || !inv.TryGetItem(request.ItemGUID, out var targetItem))
        {
            Logger.Warning("SlotModuleRequest failed: player {PlayerId} does not own item {ItemGuid}", player.PlayerId, request.ItemGUID);
            return new SlotModuleResponse
            {
                ItemGUID = request.ItemGUID,
                Unk1 = [],
                Unk2 = -1
            };
        }

        var availableSlots = SDBInterface.GetItemModuleSlots(targetItem.SdbId);
        var responseData = new List<SlotModuleResponseData>();

        // Current slotted modules on the target item
        var currentModules = targetItem.Modules != null ? targetItem.Modules.ToArray() : [];
        int maxSlot = availableSlots.Count > 0 ? availableSlots.Max(s => (int)s.SlotIndex) : -1;
        if (maxSlot < 0)
        {
            Logger.Warning("SlotModuleRequest: item {SdbId} has no module slots", targetItem.SdbId);
            return new SlotModuleResponse
            {
                ItemGUID = request.ItemGUID,
                Unk1 = [],
                Unk2 = -1
            };
        }

        // Preserve stored modules, but never allocate new slots from client-supplied indices.
        var updatedModules = new uint[Math.Max(maxSlot + 1, currentModules.Length)];
        for (int i = 0; i < updatedModules.Length; i++)
        {
            updatedModules[i] = i < currentModules.Length ? currentModules[i] : 0;
        }

        bool allSuccess = true;
        bool anyAccepted = false;
        var requestedSlots = new HashSet<byte>();
        if (request.Modules != null)
        {
            foreach (var reqMod in request.Modules)
            {
                var slotDef = availableSlots.FirstOrDefault(s => s.SlotIndex == reqMod.SlotIdx);
                if (slotDef == null || !requestedSlots.Add(reqMod.SlotIdx))
                {
                    Logger.Warning("SlotModuleRequest: undefined or repeated slot {SlotIdx} on item {ItemSdbId}", reqMod.SlotIdx, targetItem.SdbId);
                    allSuccess = false;
                    responseData.Add(new SlotModuleResponseData { Unk1 = reqMod.SdbId, Unk2 = 0 });
                    continue;
                }

                byte slotColor = slotDef.SlotColor;

                if (!CanSocketModule(reqMod.SdbId, slotColor))
                {
                    Logger.Warning(
                        "SlotModuleRequest: module {ModuleId} is incompatible with slot {SlotIdx} (color {Color}) on item {ItemSdbId}",
                        reqMod.SdbId,
                        reqMod.SlotIdx,
                        slotColor,
                        targetItem.SdbId);
                    allSuccess = false;
                    responseData.Add(new SlotModuleResponseData
                    {
                        Unk1 = reqMod.SdbId,
                        Unk2 = 0
                    });
                    continue;
                }

                // Check if module is available in inventory if not already slotted
                if (reqMod.SdbId != 0 && reqMod.SdbId != updatedModules[reqMod.SlotIdx])
                {
                    if (!inv.ConsumeItemOrResource(reqMod.SdbId, 1))
                    {
                        Logger.Warning("SlotModuleRequest: player does not have module {ModuleId} in inventory", reqMod.SdbId);
                        allSuccess = false;
                        responseData.Add(new SlotModuleResponseData
                        {
                            Unk1 = reqMod.SdbId,
                            Unk2 = 0
                        });
                        continue;
                    }

                    // Return previous module to inventory if replacing an existing one
                    uint previousModule = updatedModules[reqMod.SlotIdx];
                    if (previousModule != 0)
                    {
                        inv.AddItemOrResource(previousModule, 1);
                    }
                }
                else if (reqMod.SdbId == 0 && updatedModules[reqMod.SlotIdx] != 0)
                {
                    // Unslotting: return previous module to inventory
                    inv.AddItemOrResource(updatedModules[reqMod.SlotIdx], 1);
                }

                updatedModules[reqMod.SlotIdx] = reqMod.SdbId;
                anyAccepted = true;
                responseData.Add(new SlotModuleResponseData
                {
                    Unk1 = reqMod.SdbId,
                    Unk2 = 1
                });
            }
        }

        if (anyAccepted)
        {
            inv.UpdateItemModules(request.ItemGUID, updatedModules);
            inv.SendFullInventory();

            // Credit only an actual nonempty module change on the active primary weapon.
            var activeLoadout = player.CharacterEntity?.CurrentLoadout;
            var changedModule = updatedModules.Where((module, index) => module != 0 &&
                module != (index < currentModules.Length ? currentModules[index] : 0)).Any();
            if (changedModule && activeLoadout != null &&
                inv.IsEquippedItem(activeLoadout.LoadoutID, LoadoutSlotType.Primary, request.ItemGUID))
            {
                var missions = player.AssignedShard?.Missions;
                var mission = missions?.GetPlayerMission(player.PlayerId, 635);
                if (mission?.Status == 2)
                {
                    var objective = mission.GetCurrentStageObjectives().FirstOrDefault(o => o.Status == 1 &&
                        o.Title == "Slot Weapon Upgrade" && o.Description == "Upgrade Primary Weapon");
                    if (objective != null)
                    {
                        missions.CompleteObjective(player, 635, objective.ObjectiveIdx);
                    }
                }
            }
        }

        Logger.Information(
            "SlotModuleRequest: player {PlayerId} updated item {ItemGuid} with {Count} module updates (success={Success})",
            player.PlayerId,
            request.ItemGUID,
            responseData.Count,
            allSuccess);

        return new SlotModuleResponse
        {
            ItemGUID = request.ItemGUID,
            Unk1 = responseData.ToArray(),
            Unk2 = (sbyte)(allSuccess ? 1 : 0)
        };
    }

    /// <summary>
    /// Handles an UnslotAllModulesRequest from the client.
    /// Unslots all modules on the item, returns them to player inventory, and sends UnslotAllModulesResponse.
    /// </summary>
    public static UnslotAllModulesResponse ProcessUnslotAllModulesRequest(INetworkPlayer player, UnslotAllModulesRequest request)
    {
        var inv = player.Inventory;
        if (inv == null)
        {
            return new UnslotAllModulesResponse { Unk1 = request.ItemGUID, Unk2 = -1 };
        }

        if (inv.TryGetItem(request.ItemGUID, out var item) && item.Modules != null)
        {
            foreach (var modId in item.Modules)
            {
                if (modId != 0)
                {
                    inv.AddItemOrResource(modId, 1);
                }
            }

            var cleared = new uint[item.Modules.Length];
            inv.UpdateItemModules(request.ItemGUID, cleared);
            inv.SendFullInventory();
        }

        Logger.Information("UnslotAllModulesRequest: player {PlayerId} cleared modules on item {ItemGuid}", player.PlayerId, request.ItemGUID);

        return new UnslotAllModulesResponse
        {
            Unk1 = request.ItemGUID,
            Unk2 = 0
        };
    }
}
