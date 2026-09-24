using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class ConsumeItemCommand : Command, ICommand
{
    private readonly ConsumeItemCommandDef Params;

    public ConsumeItemCommand(ConsumeItemCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // AUDIT FIX: the server-side def carries no parameters (only its id), and the previous implementation consumed
        // the item whose SDB id equals the *command id*, i.e. an unrelated item (or nothing). The command consumes the
        // item that triggered this execution (the consumable / charge-based module the player activated), once.
        var caller = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity;
        if (context.ItemConsumed || context.ItemSdbId == 0 || caller?.Player?.Inventory == null)
        {
            result.SetPass();
            return;
        }

        if (!caller.Player.Inventory.ConsumeItemOrResource(context.ItemSdbId, 1))
        {
            Logger.Information("{Command} {CommandId}: {Character} does not own item {Item}", nameof(ConsumeItemCommand), Params.Id, caller, context.ItemSdbId);
            result.SetFail();
            return;
        }

        context.ItemConsumed = true;
        result.SetPass();
    }
}
