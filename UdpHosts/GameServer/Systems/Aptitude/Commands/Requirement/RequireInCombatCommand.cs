using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. "In combat" = dealt or took damage in the last 10 seconds.
/// </summary>
public class RequireInCombatCommand : Command, ICommand
{
    private RequireInCombatCommandDef Params;

    public RequireInCombatCommand(RequireInCombatCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool ok = false;
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c)
        {
            uint now = context.Shard.CurrentTime;
            uint last = System.Math.Max(c.LastDamageTakenTime, c.LastDamageDealtTime);
            ok = last != 0 && now - last <= 10000;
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
