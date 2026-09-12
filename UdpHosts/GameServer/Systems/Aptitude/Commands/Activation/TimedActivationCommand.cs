using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Activation;

public class TimedActivationCommand : Command, ICommand
{
    private readonly TimedActivationCommandDef Params;

    public TimedActivationCommand(TimedActivationCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (Params.CancelOnMove == 1 && context.Self is CharacterEntity character && character.IsMoving)
        {
            result.SetFail();
            return;
        }

        result.SetPass();
        return;
    }
}
