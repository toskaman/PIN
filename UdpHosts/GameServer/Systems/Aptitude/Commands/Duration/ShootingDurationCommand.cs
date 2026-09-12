using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Duration;

public class ShootingDurationCommand : Command, ICommand
{
    private readonly ShootingDurationCommandDef Params;

    public ShootingDurationCommand(ShootingDurationCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Initiator ?? context.Self;
        var isShooting = false;

        if (target is CharacterEntity character)
        {
            isShooting = character.IsShooting;
        }

        var passed = Params.Ended == 1 ? !isShooting : isShooting;

        if (Params.Negate == 1)
        {
            passed = !passed;
        }

        if (passed)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }

        return;
    }
}
