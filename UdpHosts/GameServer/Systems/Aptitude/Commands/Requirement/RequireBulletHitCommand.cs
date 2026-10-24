using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Hit = Self dealt damage after (Inittime ? initiation : now) + Timeoffset; Miss = it did not.
/// </summary>
public class RequireBulletHitCommand : Command, ICommand
{
    private RequireBulletHitCommandDef Params;

    public RequireBulletHitCommand(RequireBulletHitCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool hit = false;
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && c.LastDamageDealtTime != 0)
        {
            long reference = (long)(Params.Inittime != 0 && context.InitTime != 0 ? context.InitTime : context.Shard.CurrentTime) + Params.Timeoffset;
            hit = c.LastDamageDealtTime >= reference;
        }

        bool ok = (Params.Hit != 0 && hit) || (Params.Miss != 0 && !hit) || (Params.Hit == 0 && Params.Miss == 0 && hit);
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
