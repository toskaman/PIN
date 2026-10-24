using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Interaction;

public class ImpactMarkInteractivesCommand : Command, ICommand
{
    private ImpactMarkInteractivesCommandDef Params;

    public ImpactMarkInteractivesCommand(ImpactMarkInteractivesCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // NOTE (Impl): Mark/unmark targeted entities as interactive (Unmark={Params?.Unmark}).
        // Interaction marking system not yet wired; passes to avoid chain abort.
        result.SetPass();
    }
}
