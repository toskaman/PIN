using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes if Self took damage after the reference time: (Inittime ? initiation time : now) +
/// Timeoffset (negative offsets look back, e.g. -20000 = "in the last 20 s").
/// </summary>
public class RequireTookDamageCommand : Command, ICommand
{
    private RequireTookDamageCommandDef Params;

    public RequireTookDamageCommand(RequireTookDamageCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool ok = false;
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && c.LastDamageTakenTime != 0)
        {
            long reference = (long)(Params.Inittime != 0 && context.InitTime != 0 ? context.InitTime : context.Shard.CurrentTime) + Params.Timeoffset;
            ok = c.LastDamageTakenTime >= reference;
        }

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
