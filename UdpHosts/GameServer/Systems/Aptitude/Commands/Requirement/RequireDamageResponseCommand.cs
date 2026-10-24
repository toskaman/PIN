using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes when Self's damage response (armour class) is DamageresponseId (Negate inverts).
/// </summary>
public class RequireDamageResponseCommand : Command, ICommand
{
    private RequireDamageResponseCommandDef Params;

    public RequireDamageResponseCommand(RequireDamageResponseCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool Match(IAptitudeTarget t)
        {
            byte resp = t switch
            {
                global::GameServer.Entities.Character.CharacterEntity c => c.GetDamageResponseId(),
                _ => (byte)0,
            };
            return Params.DamageresponseId == 0 || resp == Params.DamageresponseId;
        }

        bool ok = context.Self != null && Match(context.Self);
        if (Params.Negate != 0)
        {
            ok = !ok;
        }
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
