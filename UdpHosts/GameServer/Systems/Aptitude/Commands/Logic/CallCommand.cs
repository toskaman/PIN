using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Logic;

public class CallCommand : Command, ICommand
{
    private CallCommandDef Params;

    public CallCommand(CallCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var targetsToPass = context.Targets.Count > 0 ? new AptitudeTargets(context.Targets) : new AptitudeTargets();
        context.Shard.Abilities.HandleActivateAbility(
            context.Shard,
            context.Initiator ?? context.Self,
            Params.AbilityId,
            context.Shard.CurrentTime,
            targetsToPass,
            context.ExecutionId);
        result.SetPass();
        return;
    }
}