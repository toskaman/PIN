using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Damage;

/// <summary>
/// AUDIT: implemented. Chooses the "weapon damage" used by following InflictDamage/HealDamage(Weapondamage=1):
/// either set from the register / Dmgmin..Dmgmax, or lerped by the caster's fall height or energy between
/// Lerpmin..Lerpmax (clamped with Clamplerp), optionally multiplying the current value.
/// </summary>
public class SetWeaponDamageCommand : Command, ICommand
{
    private SetWeaponDamageCommandDef Params;

    public SetWeaponDamageCommand(SetWeaponDamageCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float value;
        if (Params.Lerpfallheight != 0 || Params.Lerpenergy != 0)
        {
            float x = 0f;
            if (context.Self is global::GameServer.Entities.Character.CharacterEntity c)
            {
                x = Params.Lerpenergy != 0 ? c.CurrentEnergy : System.Math.Max(0f, context.InitPosition.Z - c.Position.Z);
            }

            float span = Params.Lerpmaxvalue - Params.Lerpminvalue;
            float t = span != 0f ? (x - Params.Lerpminvalue) / span : 1f;
            if (Params.Clamplerp != 0)
            {
                t = System.Math.Clamp(t, 0f, 1f);
            }

            value = Params.Dmgminvalue + ((Params.Dmgmaxvalue - Params.Dmgminvalue) * t);
        }
        else
        {
            value = AbilitySystem.RegistryOp(context.Register, Params.Dmgmaxvalue, (global::GameServer.Enums.Operand)Params.DamageRegop);
        }

        if (Params.Multiply != 0 && context.WeaponDamage.HasValue)
        {
            value *= context.WeaponDamage.Value;
        }

        if (!float.IsNaN(value))
        {
            context.WeaponDamage = value;
        }

        result.SetPass();
    }
}
