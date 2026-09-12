using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Combat;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetByHostilityCommand : Command, ICommand
{
    private TargetByHostilityCommandDef Params;

    public TargetByHostilityCommand(TargetByHostilityCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var previousTargets = context.Targets;
        var newTargets = new AptitudeTargets();
        var source = (Params.CompareFromInitiator != 0 ? context.Initiator : context.Self) ?? context.Initiator ?? context.Self;

        foreach (var target in previousTargets)
        {
            if (target == context.Self && Params.IncludeSelf == 0)
            {
                continue;
            }

            if (target == context.Initiator && Params.IncludeInitiator == 0)
            {
                continue;
            }

            if (((context.Self?.Owner != null && target == context.Self.Owner)
                || (context.Initiator?.Owner != null && target == context.Initiator.Owner))
                && Params.IncludeOwner == 0)
            {
                continue;
            }

            // FilterType 0, 3, 5 = Friendly; FilterType 1, 2, 4 = Hostile
            bool isFriendly = HostilityResolver.IsFriendly(source, target);
            bool isHostile = HostilityResolver.IsHostile(source, target);
            bool matches = (Params.FilterType == 0 || Params.FilterType == 3 || Params.FilterType == 5) ? isFriendly : isHostile;

            if (Params.ExcludeMode == 1)
            {
                matches = !matches;
            }

            if (!matches)
            {
                continue;
            }

            newTargets.Push(target);
        }

        context.FormerTargets = previousTargets;
        context.Targets = newTargets;

        if (Params.FailNoTargets == 1 && context.Targets.Count == 0)
        {
            result.SetFail();
            return;
        }

        result.SetPass();
        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}
