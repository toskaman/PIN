using GameServer.Entities.Deployable;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Deployable;

public class DeployableUpgradeCommand : Command, ICommand
{
    private readonly DeployableUpgradeCommandDef Params;

    public DeployableUpgradeCommand(DeployableUpgradeCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var upgraded = false;
        foreach (var target in context.Targets)
        {
            if (target is DeployableEntity deployable)
            {
                deployable.Upgrade();
                upgraded = true;
                Logger.Information("{Command} {CommandId} upgraded deployable {EntityId} to level {Level}", nameof(DeployableUpgradeCommand), Params.Id, deployable.EntityId, deployable.Level);
            }
        }

        if (!upgraded && context.Self is DeployableEntity selfDeployable)
        {
            selfDeployable.Upgrade();
            Logger.Information("{Command} {CommandId} upgraded self deployable {EntityId} to level {Level}", nameof(DeployableUpgradeCommand), Params.Id, selfDeployable.EntityId, selfDeployable.Level);
        }

        result.SetPass();
    }
}
