using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>AUDIT: implemented. Inventory quantity check (items and stacked resources).</summary>
public class RequireHasItemCommand : Command, ICommand
{
    private RequireHasItemCommandDef Params;

    public RequireHasItemCommand(RequireHasItemCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity;
        var inv = character?.Player?.Inventory;
        uint need = Params.Quantity == 0 ? 1u : Params.Quantity;
        bool has = inv != null && (inv.GetResourceQuantity(Params.ItemId) + (uint)inv.GetItemCount(Params.ItemId)) >= need;
        if (Params.Negate != 0)
        {
            has = !has;
        }

        if (has)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
