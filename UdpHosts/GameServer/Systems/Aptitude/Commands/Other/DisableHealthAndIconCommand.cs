using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class DisableHealthAndIconCommand : Command, ICommand
{
    private DisableHealthAndIconCommandDef Params;

    public DisableHealthAndIconCommand(DisableHealthAndIconCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // DisableHealthAndIcon is a client-side entity HUD toggle. Server acknowledges and passes.
        result.SetPass();
    }
}