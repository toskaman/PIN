using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Target;

public class TargetByHealthCommand : Command, ICommand
{
    private TargetByHealthCommandDef Params;

    public TargetByHealthCommand(TargetByHealthCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var previousTargets = context.Targets;
        var newTargets = new AptitudeTargets();

        var healthPct = AbilitySystem.RegistryOp(context.Register, Params.HealthPct, (Operand)Params.HealthRegop);

        // QA 2026-10-14: NullReferenceException in the shard tick (targets without a base controller, e.g. NPCs being
        // removed) and integer division (health % was always 0 or 100).
        foreach (IAptitudeTarget target in previousTargets ?? new AptitudeTargets())
        {
            if (target is CharacterEntity character)
            {
                var controller = character.Character_BaseController;
                float current = controller?.CurrentHealthProp ?? character.CurrentHealth;
                float max = controller?.MaxHealthProp.Value ?? character.MaxHealth.Value;
                if (max <= 0)
                {
                    continue;
                }

                var currentHealthPct = current / max * 100f;

                if (currentHealthPct >= healthPct)
                {
                    newTargets.Push(target);
                }
            }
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