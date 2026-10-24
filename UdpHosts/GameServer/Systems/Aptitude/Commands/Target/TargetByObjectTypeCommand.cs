using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.TinyObject;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetByObjectTypeCommand : Command, ICommand
{
    private TargetByObjectTypeCommandDef Params;

    public TargetByObjectTypeCommand(TargetByObjectTypeCommandDef par)
: base(par)
    {
        Params = par;
    }

    // Handles: Params.Character, Params.Deployable, Params.Vehicle, Params.Tinyobject (via TinyObjectEntity),
    // and Params.Projectile (via BaseAptitudeEntity as fallback for non-typed projectile entities).
    public override void Execute(Context context, ref CommandResult result)
    {
        var previousTargets = context.Targets;
        var newTargets = new AptitudeTargets();
        foreach (IAptitudeTarget target in previousTargets)
        {
            if (Params.Character == 1 && target is CharacterEntity)
            {
                newTargets.Push(target);
            }
            else if (Params.Deployable == 1 && target is DeployableEntity)
            {
                newTargets.Push(target);
            }
            else if (Params.Vehicle == 1 && target is VehicleEntity)
            {
                newTargets.Push(target);
            }
            else if (Params.Tinyobject == 1 && target is TinyObjectEntity)
            {
                newTargets.Push(target);
            }
            else if (Params.Projectile == 1 && target is BaseAptitudeEntity)
            {
                newTargets.Push(target);
            }
        }

        context.FormerTargets = previousTargets;
        context.Targets = newTargets;

        if (Params.FailNoTargets == 1 && context.Targets.Count == 0)
        {
            result.SetFail();
        }
        else
        {
            result.SetPass();
        }

        return;
    }

    public override void Reset(Context context)
    {
        return;
    }
}