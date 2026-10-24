using System;
using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Self;

/// <summary>
/// AUDIT: temporary weapon ("For the duration of Chemical Sprayer, your equipped weapon is replaced by a Chemical
/// Sprayer"). The weapon is server-only data; <see cref="TemporaryEquipmentParams"/> holds the ones reconstructed from the
/// item-stat names of the owning effect (research/audit/TEMPORARY_EQUIPMENT.md). The weapon goes into the slot the
/// SwitchWeapon next to it selects and is taken back when the effect ends. Commands without data pass unchanged.
/// Pass 9: a weapon module (Slot "WeaponModule", e.g. the Storm Chamber consumable's "Basic Storm Chamber") is equipped by
/// running the module's AbilityModule ability on the user; the effects it applied are removed when the effect ends.
/// </summary>
public class TemporaryEquipmentCommand : Command, ICommand
{
    private TemporaryEquipmentCommandDef Params;

    public TemporaryEquipmentCommand(TemporaryEquipmentCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var entry = TemporaryEquipmentParams.Get(Params.Id);
        if (entry != null && entry.Slot == "WeaponModule" && context.Self is CharacterEntity moduleUser)
        {
            var moduleAbility = SDBInterface.GetAbilityModule(entry.ItemId)?.AbilityChainId ?? 0;
            if (moduleAbility != 0 && context.Shard?.Abilities != null)
            {
                var execution = Guid.NewGuid();
                context.Shard.Abilities.ExecuteAbility(context.Shard, moduleUser, moduleAbility, context.Shard.CurrentTime, new AptitudeTargets(), entry.ItemId, execution);
                if (context.ExecutionHint == ExecutionHint.ApplyEffect)
                {
                    context.Actives[this] = new TemporaryEquipmentActiveContext { ModuleExecution = execution };
                }
            }
        }
        else if (entry != null && context.Self is CharacterEntity character)
        {
            var slot = entry.Slot == "Secondary" ? LoadoutSlotType.Secondary : LoadoutSlotType.Primary;
            character.BeginTemporaryWeapon(slot, entry.ItemId);
            if (context.ExecutionHint == ExecutionHint.ApplyEffect)
            {
                context.Actives[this] = new TemporaryEquipmentActiveContext { Slot = slot };
            }
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (context.Self is CharacterEntity moduleUser && activeCommandContext is TemporaryEquipmentActiveContext { ModuleExecution: { } execution })
        {
            foreach (var state in moduleUser.GetActiveEffects().Where(e => e?.Context != null && e.Context.ExecutionId == execution).ToList())
            {
                context.Shard.Abilities.DoRemoveEffect(state);
            }

            return;
        }

        if (context.Self is CharacterEntity character && activeCommandContext is TemporaryEquipmentActiveContext active)
        {
            character.EndTemporaryWeapon(active.Slot);
        }
    }
}

public class TemporaryEquipmentActiveContext : ICommandActiveContext
{
    public LoadoutSlotType Slot { get; set; }

    public Guid? ModuleExecution { get; set; }
}
