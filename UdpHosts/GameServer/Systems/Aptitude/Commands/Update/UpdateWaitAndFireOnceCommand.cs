using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Update;

public class UpdateWaitAndFireOnceCommand : Command, ICommand
{
    private UpdateWaitAndFireOnceCommandDef Params;

    public UpdateWaitAndFireOnceCommand(UpdateWaitAndFireOnceCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var chain = context.Abilities.Factory.LoadChain(Params.Chain);
        if (chain != null)
        {
            chain.Execute(context, ref result);
        }
        else
        {
            result.SetPass();
        }
    }

    public override void Reset(Context context)
    {
    }
}