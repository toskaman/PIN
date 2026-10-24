using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented (no server parameters). Passes while Self has an ability physics object from AddPhysics.
/// </summary>
public class RequireAbilityPhysicsCommand : Command, ICommand
{
    private RequireAbilityPhysicsCommandDef Params;

    public RequireAbilityPhysicsCommand(RequireAbilityPhysicsCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool ok = context.Self is global::GameServer.Entities.Character.CharacterEntity c && c.AbilityPhysics.Count > 0;
        if (ok)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
