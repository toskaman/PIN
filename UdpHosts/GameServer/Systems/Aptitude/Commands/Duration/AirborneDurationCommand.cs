using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Duration;

public class AirborneDurationCommand : Command, ICommand
{
    private AirborneDurationCommandDef Params;

    public AirborneDurationCommand(AirborneDurationCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var target = context.Self; // NOTE: Investigate

        bool cmdResult = false;
        if (target is CharacterEntity character)
        {
            var movestate = character.MovementStateContainer.Movestate;
            bool isGliding = movestate is Movestate.Glider or Movestate.GliderThrusters or Movestate.GliderStalling;
            bool isAirborne = character.IsAirborne || isGliding;

            // Grace period right after a glider pad launch: ForcePushCommand stamps character.GliderActivationTime
            // using the server ulong clock (CurrentTimeLong). We compare against the same clock here to avoid
            // client-clock / server-clock drift that made the old InitTime-based guard unreliable.
            if (!isAirborne && context.Shard != null
                && character.GliderActivationTime > 0
                && context.Shard.CurrentTimeLong < character.GliderActivationTime + 4000)
            {
                isAirborne = true;
            }

            cmdResult = isAirborne;
        }

        if (Params.Negate == 1)
        {
            cmdResult = !cmdResult;
        }

        if (cmdResult)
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