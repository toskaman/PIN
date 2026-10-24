using System;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB;

namespace GameServer.Systems.Aptitude;

/// <summary>
/// AUDIT pass 9: item-instance module actions. dbitems::ItemModule.ActionAbilityId was never used: crafted items carry
/// modules (InventoryUpdate Item.Modules) whose action ability runs when the item's ability is activated — the Medical
/// System prefixes ("Adrenal" 12206 +10 % damage, "Restoring" 12208 energy, "Renewing" 12204, "Shielding" 12205) and the
/// ability-module bonuses (41950 +5 % HKM charge, 41951 cooldown reduction). Evidence: in the retail capture
/// (2016-11-15) the player's Medical System 129056 carried module 130415 "Medical System Prefix: Adrenal/Restoring"
/// (action 40070 → 12206 + 12208), and its activation at 451.9 s added 11773, 12206 and 12208 together.
/// </summary>
public partial class AbilitySystem
{
    /// <summary>
    /// Called once a player's ability activation committed (CombatController.ActivateAbility): runs the activated item's
    /// module actions and, for battleframe ability slots 0-3 (Ability1-3, HKM), raises FrameAbilityActivated.
    /// </summary>
    public void OnAbilityActivationCommitted(CharacterEntity character, uint itemSdbId, byte abilitySlotIndex, uint activationTime)
    {
        RunItemModuleActions(character, itemSdbId, activationTime);
        if (abilitySlotIndex <= 3)
        {
            RaiseTrigger(character, AbilityTriggerEvent.FrameAbilityActivated);
        }
    }

    /// <summary>Runs the action abilities of the modules on the slotted instance of <paramref name="itemSdbId"/>.</summary>
    public int RunItemModuleActions(CharacterEntity character, uint itemSdbId, uint activationTime)
    {
        var loadout = character?.CurrentLoadout;
        var inventory = character?.Player?.Inventory;
        if (loadout == null || inventory == null || itemSdbId == 0)
        {
            return 0;
        }

        var slots = loadout.SlottedItems.Where(kv => kv.Value == itemSdbId).Select(kv => kv.Key).ToList();
        int ran = 0;
        foreach (var slot in slots)
        {
            foreach (var moduleId in inventory.GetSlottedItemModules(loadout.LoadoutID, slot))
            {
                var action = moduleId == 0 ? 0 : SDBInterface.GetItemModule(moduleId)?.ActionAbilityId ?? 0;
                var data = action == 0 ? null : SDBInterface.GetAbilityData(action);
                if (data == null || data.Chain == 0)
                {
                    continue;
                }

                try
                {
                    var chain = Factory.LoadChain(data.Chain);
                    var result = new CommandResult { Success = true };
                    var context = new Context(_shard, character)
                    {
                        ExecutionId = Guid.NewGuid(),
                        ChainId = data.Chain,
                        AbilityId = action,
                        Targets = new AptitudeTargets(),
                        InitTime = activationTime,
                        ExecutionHint = ExecutionHint.Trigger,
                        ItemSdbId = itemSdbId,
                    };
                    chain.Execute(context, ref result);
                    ran++;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Item module {Module} action {Ability} failed for {Character}", moduleId, action, character);
                }
            }
        }

        return ran;
    }
}
