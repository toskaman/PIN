using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented (no server parameters). Drops every carried object before the ability proceeds. Carrying is
/// not simulated server-side yet, so this clears the carry slots and always passes.
/// </summary>
public class DropAllCarryableCommand : Command, ICommand
{
    private DropAllCarryableCommandDef Params;

    public DropAllCarryableCommand(DropAllCarryableCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity character && character.Character_BaseController != null)
        {
            character.Character_BaseController.CarryableObjects_0Prop = null;
            character.Character_BaseController.CarryableObjects_1Prop = null;
            character.Character_BaseController.CarryableObjects_2Prop = null;
        }

        result.SetPass();
    }
}
