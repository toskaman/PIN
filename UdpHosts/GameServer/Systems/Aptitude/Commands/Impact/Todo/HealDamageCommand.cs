using System;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Vehicle;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Impact;

public class HealDamageCommand : Command, ICommand
{
    private readonly HealDamageCommandDef Params;

    public HealDamageCommand(HealDamageCommandDef par)
        : base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float heal = AbilitySystem.RegistryOp(context.Register, Params.Healpoints, (Operand)Params.HealpointsRegop);
        int healAmount = Math.Max(0, (int)MathF.Round(heal));
        if (healAmount <= 0 && Params.Healpoints > 0)
        {
            healAmount = Params.Healpoints;
        }

        if (healAmount <= 0)
        {
            result.SetPass();
            return;
        }

        var targets = context.Targets.Count > 0 ? context.Targets : (context.Self != null ? new AptitudeTargets(context.Self) : new AptitudeTargets());

        foreach (var target in targets)
        {
            if (target is CharacterEntity character)
            {
                character.SetCurrentHealth(character.CurrentHealth + healAmount);
            }
            else if (target is DeployableEntity deployable)
            {
                deployable.SetCurrentHealth(deployable.CurrentHealth + healAmount);
            }
            else if (target is VehicleEntity vehicle)
            {
                vehicle.SetCurrentHealth(vehicle.CurrentHealth + (uint)healAmount);
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}