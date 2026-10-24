using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Self;

public class SetLookAtTargetCommand : Command, ICommand
{
    private SetLookAtTargetCommandDef Params;

    public SetLookAtTargetCommand(SetLookAtTargetCommandDef par)
: base(par)
    {
        Params = par;
    }

    // based on ff1189 should act on context.Self
    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is Entities.BaseEntity selfEnt && context.Targets.TryPeek(out var target) && target != null)
        {
            var dir = target.Position - selfEnt.Position;
            if (dir.LengthSquared() > 0.0001f)
            {
                dir = System.Numerics.Vector3.Normalize(dir);
                if (selfEnt is Entities.Character.CharacterEntity ch)
                {
                    ch.SetAimDirection(dir);
                }
                else if (selfEnt is Entities.Deployable.DeployableEntity dep)
                {
                    dep.SetAimDirection(dir);
                }
            }
        }

        result.SetPass();
    }

    public override void Reset(Context context)
    {
        return;
    }
}