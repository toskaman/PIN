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
        var caller = context.Self as CharacterEntity ?? context.Initiator as CharacterEntity;
        if (caller?.Player?.Inventory != null && Params.Id != 0)
        {
            caller.Player.Inventory.ConsumeItemOrResource(Params.Id, 1);
        }

        result.SetPass();
    }
}