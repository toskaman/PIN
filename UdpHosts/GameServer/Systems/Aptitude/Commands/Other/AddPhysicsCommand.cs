using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: implemented (bookkeeping). Registers an ability physics object (shield walls, barriers) with its hit points
/// on Self; RequireAbilityPhysics passes while it exists. The collision body itself is client-simulated.
/// </summary>
public class AddPhysicsCommand : Command, ICommand
{
    private AddPhysicsCommandDef Params;

    public AddPhysicsCommand(AddPhysicsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            float hp = AbilitySystem.RegistryOp(context.Register, Params.Hitpoints, (global::GameServer.Enums.Operand)Params.HitpointsRegop);
            c.AbilityPhysics[Params.Id] = float.IsNaN(hp) ? 1 : (int)System.Math.Clamp(hp, 1f, int.MaxValue);
            context.Actives[this] = null;
        }

        result.SetPass();
    }

    public void OnRemove(Context context, ICommandActiveContext activeCommandContext)
    {
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            c.AbilityPhysics.Remove(Params.Id);
        }
    }
}
