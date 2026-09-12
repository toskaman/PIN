using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetOwnedDeployablesCommand : Command, ICommand
{
    private readonly TargetOwnedDeployablesCommandDef Params;

    public TargetOwnedDeployablesCommand(TargetOwnedDeployablesCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var character = (context.Initiator ?? context.Self) as CharacterEntity;
        if (character == null)
        {
            Logger.Warning("{Command} {CommandId} fails because Self/Initiator is not a Character.", nameof(TargetOwnedDeployablesCommand), Params.Id);
            result.SetFail();
            return;
        }

        context.FormerTargets = new AptitudeTargets(context.Targets);

        foreach (var d in character.OwnedDeployables)
        {
            context.Targets.Push(d);
        }

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}
