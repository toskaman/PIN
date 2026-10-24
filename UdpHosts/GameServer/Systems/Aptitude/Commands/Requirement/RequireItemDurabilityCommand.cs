using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// Checks durability of the acting character's equipped item before an ability can activate.
/// </summary>
public class RequireItemDurabilityCommand : Command, ICommand
{
    private RequireItemDurabilityCommandDef Params;

    public RequireItemDurabilityCommand(RequireItemDurabilityCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity ?? context.Self?.Owner;
        var inventory = character?.Player?.Inventory;
        ushort durability = 0;
        bool hasItem = inventory != null && character.CurrentLoadout != null
            && inventory.TryGetEquippedItemDurability(character.CurrentLoadout.LoadoutID, (LoadoutSlotType)Params.SlotType, out durability);
        bool passes = hasItem
            && ((Params.EqualTo != 0 && durability == Params.DurabilityAmount)
                || (Params.LessThan != 0 && durability < Params.DurabilityAmount)
                || (Params.GreaterThan != 0 && durability > Params.DurabilityAmount));

        if (passes)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
