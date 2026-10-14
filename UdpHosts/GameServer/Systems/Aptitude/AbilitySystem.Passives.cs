using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude.Commands.Initiate;

namespace GameServer.Systems.Aptitude;

/// <summary>
/// AUDIT: passive abilities. Nothing used to run them, so frame passives (Resilient Plating, Fail-safe, Ambush,
/// Personal Shield, ...), the core passive group every frame carries (sprint / jetpack permissions, gear damage and
/// healing bonuses), gear/frame modules and perks had no effect at all.
///
/// On loadout change and on (re)spawn the character's passive sources are executed once:
///   * Battleframe.CoreAbilityGroupId / AbilityGroupId -> dbcharacter::AbilityGroupModule / AbilityGroupPassive
///   * dbitems::BattleframeSlot default abilities of the chassis
///   * chassis gear modules and the backpack (item -> dbitems::AbilityModule)
///   * slotted ability modules whose chain starts with PassiveInitiation
///   * selected perks (item -> dbitems::AbilityModule)
///   * item modules (dbitems::ItemModule.ModuleAbilityId) of everything equipped
/// Effects created by the previous passive pass are removed first. A passive whose chain fails (e.g. a state
/// requirement not met yet at spawn) is retried every PassiveInitiation.InitiationInterval (default 1 s).
/// </summary>
public partial class AbilitySystem
{
    private readonly Dictionary<ulong, List<PassiveRetry>> _passiveRetries = new();

    public static List<(uint AbilityId, uint ItemId)> CollectPassiveAbilities(CharacterEntity character)
    {
        var list = new List<(uint, uint)>();
        var seen = new HashSet<uint>();
        void Add(uint ability, uint item)
        {
            if (ability != 0 && seen.Add(ability))
            {
                list.Add((ability, item));
            }
        }

        var loadout = character.CurrentLoadout;
        if (loadout == null)
        {
            return list;
        }

        var bf = SDBInterface.GetBattleframe(loadout.ChassisID);
        if (bf != null)
        {
            foreach (var group in new[] { bf.CoreAbilityGroupId, bf.AbilityGroupId }.Where(g => g != 0).Distinct())
            {
                foreach (var m in SDBInterface.GetAbilityGroupModules(group))
                {
                    Add(m.Abilityid, 0);
                }

                foreach (var p in SDBInterface.GetAbilityGroupPassives(group))
                {
                    Add(p.Abilityid, 0);
                }
            }
        }

        foreach (var slot in SDBInterface.GetBattleframeSlots(loadout.ChassisID))
        {
            Add(SDBInterface.GetAbilityModule(slot.DefaultAbility)?.AbilityChainId ?? 0, slot.DefaultAbility);
        }

        foreach (var chassisSlot in CharacterLoadout.LoadoutChassisSlots)
        {
            // aux weapon / medical system are activated abilities, not passives
            if (chassisSlot is LoadoutSlotType.GearAuxWeapon or LoadoutSlotType.GearMedicalSystem)
            {
                continue;
            }

            var item = loadout.SlottedItems.GetValueOrDefault(chassisSlot);
            Add(SDBInterface.GetAbilityModule(item)?.AbilityChainId ?? 0, item);
        }

        Add(SDBInterface.GetAbilityModule(loadout.BackpackID)?.AbilityChainId ?? 0, loadout.BackpackID);

        foreach (var abilitySlot in new[] { LoadoutSlotType.Ability1, LoadoutSlotType.Ability2, LoadoutSlotType.Ability3, LoadoutSlotType.AbilityHKM })
        {
            var item = loadout.SlottedItems.GetValueOrDefault(abilitySlot);
            var ability = SDBInterface.GetAbilityModule(item)?.AbilityChainId ?? 0;
            if (ability != 0 && StartsWithPassiveInitiation(ability))
            {
                Add(ability, item);
            }
        }

        var perks = character.Player?.Inventory?.GetLoadoutPerks(loadout.LoadoutID) ?? [];
        foreach (var perk in perks)
        {
            Add(SDBInterface.GetAbilityModule(perk)?.AbilityChainId ?? 0, perk);
        }

        foreach (var item in loadout.SlottedItems.Values.Append(loadout.ChassisID).Where(i => i != 0))
        {
            var im = SDBInterface.GetItemModule(item);
            if (im != null && im.ModuleAbilityId != 0)
            {
                Add(im.ModuleAbilityId, item);
            }
        }

        return list;
    }

    public static bool StartsWithPassiveInitiation(uint abilityId)
    {
        var data = SDBInterface.GetAbilityData(abilityId);
        if (data == null || data.Chain == 0)
        {
            return false;
        }

        var first = SDBInterface.GetBaseCommandDef(data.Chain);
        return first != null && first.Subtype == (uint)CommandType.PassiveInitiation;
    }

    private static uint GetPassiveInterval(uint abilityId)
    {
        var data = SDBInterface.GetAbilityData(abilityId);
        if (data != null && StartsWithPassiveInitiation(abilityId))
        {
            var def = SDBInterface.GetPassiveInitiationCommandDef(data.Chain);
            if (def != null && def.InitiationInterval > 0)
            {
                return Math.Max(50u, def.InitiationInterval);
            }
        }

        return 1000;
    }

    /// <summary>Removes the effects of the previous passive pass and runs every passive source again.</summary>
    public void RefreshPassiveAbilities(CharacterEntity character)
    {
        if (character == null || !character.IsPlayerControlled || character.CurrentLoadout == null)
        {
            return;
        }

        RemovePassiveEffects(character);
        _passiveRetries.Remove(character.EntityId);
        ClearTriggers(character.EntityId);

        foreach (var (abilityId, itemId) in CollectPassiveAbilities(character))
        {
            RunPassive(character, abilityId, itemId);
        }
    }

    public void RemovePassiveEffects(CharacterEntity character)
    {
        if (character.PassiveExecutionIds.Count == 0)
        {
            return;
        }

        foreach (var state in character.GetActiveEffects())
        {
            if (state?.Context != null && character.PassiveExecutionIds.Contains(state.Context.ExecutionId))
            {
                DoRemoveEffect(state);
            }
        }

        character.PassiveExecutionIds.Clear();
    }

    private void RunPassive(CharacterEntity character, uint abilityId, uint itemId)
    {
        var execId = Guid.NewGuid();
        character.PassiveExecutionIds.Add(execId);
        (Context Context, CommandResult Result)? exec = null;
        try
        {
            exec = ExecutePassive(character, abilityId, itemId, execId);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Passive ability {AbilityId} (item {ItemId}) threw for {Character}", abilityId, itemId, character);
        }

        if (exec is { } e && !e.Result.Success)
        {
            if (!_passiveRetries.TryGetValue(character.EntityId, out var list))
            {
                _passiveRetries[character.EntityId] = list = new List<PassiveRetry>();
            }

            uint interval = GetPassiveInterval(abilityId);
            list.Add(new PassiveRetry { AbilityId = abilityId, ItemId = itemId, ExecId = execId, Interval = interval, NextTime = _shard.CurrentTime + interval });
        }
    }

    private (Context Context, CommandResult Result)? ExecutePassive(CharacterEntity character, uint abilityId, uint itemId, Guid execId)
    {
        var data = SDBInterface.GetAbilityData(abilityId);
        if (data == null || data.Chain == 0)
        {
            return null;
        }

        var chain = Factory.LoadChain(data.Chain);
        var result = new CommandResult { Success = true };
        var context = new Context(_shard, character)
        {
            ExecutionId = execId,
            ChainId = data.Chain,
            AbilityId = abilityId,
            Targets = new AptitudeTargets(),
            InitTime = _shard.CurrentTime,
            ExecutionHint = ExecutionHint.Passive,
            ItemSdbId = itemId,
        };
        chain.Execute(context, ref result);
        return (context, result);
    }

    private void ProcessPassiveRetries(uint now)
    {
        if (_passiveRetries.Count == 0)
        {
            return;
        }

        foreach (var entityId in _passiveRetries.Keys.ToList())
        {
            var list = _passiveRetries[entityId];
            if (!_shard.Entities.TryGetValue(entityId, out var ent) || ent is not CharacterEntity character || character.IsDeadOrIncapacitated)
            {
                continue;
            }

            for (int i = list.Count - 1; i >= 0; i--)
            {
                var r = list[i];
                if (now < r.NextTime)
                {
                    continue;
                }

                var exec = ExecutePassive(character, r.AbilityId, r.ItemId, r.ExecId);
                if (exec is not { } e || e.Result.Success)
                {
                    list.RemoveAt(i);
                }
                else
                {
                    r.NextTime = now + r.Interval;
                }
            }

            if (list.Count == 0)
            {
                _passiveRetries.Remove(entityId);
            }
        }
    }

    private sealed class PassiveRetry
    {
        public uint AbilityId;
        public uint ItemId;
        public Guid ExecId;
        public uint Interval;
        public uint NextTime;
    }
}
