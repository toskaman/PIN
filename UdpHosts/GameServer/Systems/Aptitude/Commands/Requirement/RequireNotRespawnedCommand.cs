using GameServer.StaticDB.Records.aptfs;

namespace GameServer.Systems.Aptitude.Commands.Requirement;

/// <summary>
/// AUDIT: implemented. Passes while Self has not respawned since the chain/effect was initiated (so lingering
/// effects end on respawn).
/// </summary>
public class RequireNotRespawnedCommand : Command, ICommand
{
    private RequireNotRespawnedCommandDef Params;

    public RequireNotRespawnedCommand(RequireNotRespawnedCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        bool ok = true;
        if (context.Self is global::GameServer.Entities.Character.CharacterEntity c && c.LastSpawnTime != 0 && context.InitTime != 0)
        {
            ok = (int)(c.LastSpawnTime - context.InitTime) <= 0;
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
