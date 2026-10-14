using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class RequireJumpedCommand : Command, ICommand
{
    private RequireJumpedCommandDef Params;

    public RequireJumpedCommand(RequireJumpedCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool hasJumped = true; 

        if (context.Initiator is Entities.Character.CharacterEntity character)
        {
            var ms = character.MovementStateContainer.Movestate;
            bool inAir = ms == global::GameServer.Entities.Character.Movestate.Falling || ms == global::GameServer.Entities.Character.Movestate.Jetpack || ms == global::GameServer.Entities.Character.Movestate.Glider || character.IsAirborne;
            hasJumped = Params.Timeoffset > 0 ? (inAir || character.TimeSinceLastJump <= Params.Timeoffset) : inAir;
        }

        if (Params.Negate == 1)
        {
            hasJumped = !hasJumped;
        }

        if (hasJumped)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }

    public override void Reset(Context context)
    {
    }
}