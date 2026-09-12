using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Duration;

public class ForcedMovementDurationCommand : Command, ICommand
{
    private readonly ForcedMovementDurationCommandDef Params;

    public ForcedMovementDurationCommand(ForcedMovementDurationCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Initiator ?? context.Self;
        var isForced = false;

        if (target is CharacterEntity character)
        {
            var movestate = character.MovementStateContainer.Movestate;
            isForced = character.IsInForcedMovement
                       || movestate == Movestate.Knockdown
                       || movestate == Movestate.KnockdownFalling;
        }

        var passed = isForced;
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
