using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes when Self is currently acquired by SIN (see SinAcquireCommand); Negate inverts.
/// </summary>
public class RequireSinAcquiredCommand : Command, ICommand
{
    private RequireSinAcquiredCommandDef Params;

    public RequireSinAcquiredCommand(RequireSinAcquiredCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool acquired = context.Self is global::GameServer.Entities.Character.CharacterEntity { IsSinAcquired: true };
        if (Params.Negate != 0 ? !acquired : acquired)
        {
            result.SetPass();
        }
        else
        {
            result.SetFail();
        }
    }
}
