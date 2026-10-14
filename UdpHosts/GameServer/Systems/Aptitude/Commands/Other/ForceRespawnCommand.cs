using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

/// <summary>
/// AUDIT: respawns the chain's player self through the normal respawn flow (PlayerRespawnService.ForceRespawn, as the
/// /respawn request does). Retail use: the REMOVE chain of the Chosen polymorph effects (items "Chosen Fiend /
/// ShockTrooper / Devastator [N min]") runs RequireCState(Living=1) then ForceRespawn, so a player whose polymorph ends
/// while alive comes back in their own battleframe. NPCs are not affected.
/// </summary>
public class ForceRespawnCommand : Command, ICommand
{
    private ForceRespawnCommandDef Params;

    public ForceRespawnCommand(ForceRespawnCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        if (context.Self is CharacterEntity { IsPlayerControlled: true } player)
        {
            player.EndPolymorph();
            context.Shard?.PlayerRespawn?.ForceRespawn(player);
        }

        result.SetPass();
    }
}
