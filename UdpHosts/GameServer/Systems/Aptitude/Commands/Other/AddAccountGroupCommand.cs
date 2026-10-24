using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class AddAccountGroupCommand : Command, ICommand
{
    private AddAccountGroupCommandDef Params;

    public AddAccountGroupCommand(AddAccountGroupCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // AUDIT: account groups are account entitlements. The retail login UnlocksUpdate (2016-11-15 capture) lists
        // reusable items (LGVs, glider pads, pets, holograms: 77087 Locust LGV, 85555 Sunset Glider Pad, ...) under
        // "cache_item_unlocks", which is what the "... Rental N days" consumables grant. Rentals are reconstructed from
        // the item/ability names (ReconstructedUnlocks, group cache_item_unlocks, with duration). VIP memberships and
        // promo packs have no evidence of their effect and pass.
        if (global::GameServer.StaticDB.ReconstructedUnlocks.Get(Id) != null)
        {
            global::GameServer.Systems.Aptitude.Commands.Unlock.UnlockCommandHelper.Execute(this, context, "cache_item_unlocks", ref result);
            return;
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}