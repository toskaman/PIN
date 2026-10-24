using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Self;

/// <summary>
/// AUDIT: implemented as a documented no-op (network visibility layer; no server parameters).
/// </summary>
public class SetScopeBubbleCommand : Command, ICommand
{
    private SetScopeBubbleCommandDef Params;

    public SetScopeBubbleCommand(SetScopeBubbleCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        result.SetPass();
    }
}
