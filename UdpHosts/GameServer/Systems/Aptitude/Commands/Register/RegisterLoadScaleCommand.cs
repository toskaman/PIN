using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;

namespace GameServer.Systems.Aptitude.Commands.Register;

public class RegisterLoadScaleCommand : Command, ICommand
{
    private RegisterLoadScaleCommandDef Params;

    public RegisterLoadScaleCommand(RegisterLoadScaleCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        var scale = context.Self switch
        {
            DeployableEntity d => d.Scale > 0f ? d.Scale : 1.0f,
            ThumperEntity t    => t.Scale > 0f ? t.Scale : 1.0f,
            CharacterEntity c  => c.Collision?.Scale is > 0f ? c.Collision.Scale : 1.0f,
            _                  => 1.0f,
        };

        context.Register = AbilitySystem.RegistryOp(context.Register, scale, (Operand)Params.Regop);

        result.SetPass();
    }

    public override void Reset(Context context)
    {
    }
}