using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

public class RequireSquadLeaderCommand : Command, ICommand
{
    private readonly RequireSquadLeaderCommandDef Params;

    public RequireSquadLeaderCommand(RequireSquadLeaderCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = (context.Initiator ?? context.Self) as CharacterEntity;
        var isSquadLeader = character != null && character.SquadId != 0 && character.IsSquadLeader;

        var passed = isSquadLeader;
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

    public override void Reset(Context context)
    {
        return;
    }
}
