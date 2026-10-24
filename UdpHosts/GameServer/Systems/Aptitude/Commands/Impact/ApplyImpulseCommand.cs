using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Impact;

/// <summary>
/// AUDIT: implemented. Launches the targets (or Self): speed along the caster's facing rotated by Yawangle and
/// lofted by Loftangle (degrees). Player characters are predicted by their own client (AllowPrediction), so the
/// server only displaces NPC characters, approximating the flight as speed x duration (default 0.5 s).
/// </summary>
public class ApplyImpulseCommand : Command, ICommand
{
    private ApplyImpulseCommandDef Params;

    public ApplyImpulseCommand(ApplyImpulseCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        float speed = AbilitySystem.RegistryOp(context.Register, Params.Speed, (global::GameServer.Enums.Operand)Params.SpeedRegop);
        if (float.IsNaN(speed) || speed == 0f)
        {
            speed = Params.Speed;
        }

        var targets = context.Targets.Count > 0 ? context.Targets : new AptitudeTargets(context.Self);
        foreach (var t in targets)
        {
            if (t is not global::GameServer.Entities.Character.CharacterEntity c || c.IsPlayerControlled)
            {
                continue;
            }

            var basis = context.Initiator != null && !ReferenceEquals(context.Initiator, c) ? c.Position - context.Initiator.Position : c.AimDirection;
            basis.Z = 0;
            if (basis.LengthSquared() < 0.0001f)
            {
                basis = System.Numerics.Vector3.UnitY;
            }

            basis = System.Numerics.Vector3.Normalize(basis);
            float yaw = Params.Yawangle * System.MathF.PI / 180f;
            var flat = new System.Numerics.Vector3((basis.X * System.MathF.Cos(yaw)) - (basis.Y * System.MathF.Sin(yaw)), (basis.X * System.MathF.Sin(yaw)) + (basis.Y * System.MathF.Cos(yaw)), 0);
            float loft = Params.Loftangle * System.MathF.PI / 180f;
            var dir = (flat * System.MathF.Cos(loft)) + new System.Numerics.Vector3(0, 0, System.MathF.Sin(loft));
            float seconds = Params.Duration > 0 ? Params.Duration / 1000f : 0.5f;
            var dest = c.Position + (dir * speed * System.Math.Min(seconds, 2f));
            if (context.Shard.Physics != null)
            {
                var ground = context.Shard.Physics.GetGroundHeight(dest, probeUp: 5f, probeDown: 50f);
                if (ground.HasValue)
                {
                    dest.Z = System.Math.Max(dest.Z, ground.Value);
                }
            }

            c.SetPosition(dest);
        }

        result.SetPass();
    }
}
