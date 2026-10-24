using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes when the item (a battleframe chassis, weapon, module, ...) is equipped in the current
/// loadout. The SDB uses it for frame-specific branches of shared abilities (e.g. Mammoth / Arsenal variants).
/// </summary>
public class RequireEquippedItemCommand : Command, ICommand
{
    private RequireEquippedItemCommandDef Params;

    public RequireEquippedItemCommand(RequireEquippedItemCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity ?? context.Self?.Owner;
        var loadout = character?.CurrentLoadout;
        bool equipped = loadout != null && Params.ItemId != 0
            && (loadout.ChassisID == Params.ItemId || loadout.BackpackID == Params.ItemId || loadout.SlottedItems.Values.Contains(Params.ItemId));
        if (Params.Negate != 0)
        {
            equipped = !equipped;
        }

        if (equipped)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
