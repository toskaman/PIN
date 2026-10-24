using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented as pass (exposes a named variable to the HUD; client-side).
/// </summary>
public class UiNamedVariableCommand : Command, ICommand
{
    private UiNamedVariableCommandDef Params;

    public UiNamedVariableCommand(UiNamedVariableCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
