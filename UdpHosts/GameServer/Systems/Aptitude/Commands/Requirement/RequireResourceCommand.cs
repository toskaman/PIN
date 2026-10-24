using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Checks that the player owns at least Amount of ResourceSdbId.
/// </summary>
public class RequireResourceCommand : Command, ICommand
{
    private RequireResourceCommandDef Params;

    public RequireResourceCommand(RequireResourceCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var inv = (context.Self as global::GameServer.Entities.Character.CharacterEntity ?? context.Initiator as global::GameServer.Entities.Character.CharacterEntity)?.Player?.Inventory;
        long have = inv == null ? 0 : inv.GetResourceQuantity(Params.ResourceSdbId) + inv.GetItemCount(Params.ResourceSdbId);
        bool ok = have >= System.Math.Max(1, Params.Amount);
        if (ok)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
