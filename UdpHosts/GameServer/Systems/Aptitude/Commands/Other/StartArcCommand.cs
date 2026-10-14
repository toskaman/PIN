using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;

namespace GameServer.Systems.Aptitude.Commands.Other;

public class StartArcCommand : Command, ICommand
{
    private StartArcCommandDef Params;

    public StartArcCommand(StartArcCommandDef par)
: base(par)
    {
        Params = par;
    }

    public override void Execute(Context context, ref CommandResult result)
    {
        // PIN RECONSTRUCTION AUDIT FIX (M-4): Route arc activation to MissionService.ActivateMission.
        // In Firefall, a "quest arc" is the campaign story framework that chains missions.
        // The arc ID in the SDB maps to a starting mission ID in the mission table.
        // We activate that mission directly since we don't have a separate arc dispatcher.
        var missions = context.Shard?.Missions;
        if (missions == null)
        {
            Logger.Debug("{Command} {CommandId} skipped: MissionService not available on shard", nameof(StartArcCommand), Params?.Id ?? 0);
            result.SetPass();
            return;
        }

        // Resolve the player from context — arcs are always player-targeted
        INetworkPlayer player = null;
        if (context.Self is CharacterEntity selfChar)
        {
            player = selfChar.Player;
        }

        if (player == null)
        {
            // Try first target
            foreach (IAptitudeTarget t in context.Targets)
            {
                if (t is CharacterEntity tc && tc.Player != null)
                {
                    player = tc.Player;
                    break;
                }
            }
        }

        if (player == null)
        {
            Logger.Debug("{Command} {CommandId} skipped: no player found in self or targets to activate arc for", nameof(StartArcCommand), Params?.Id ?? 0);
            result.SetPass();
            return;
        }

        // Arc ID == mission ID for our single-shard reconstruction.
        // If the arc ID resolves to a mission, activate it.
        uint arcId = Params?.Id ?? 0;
        if (arcId != 0 && missions.ActivateMission(player, arcId))
        {
            Logger.Information("{Command} {CommandId} activated mission/arc {ArcId} for player {Player}", nameof(StartArcCommand), Params?.Id ?? 0, arcId, player.ToString());
        }
        else
        {
            Logger.Debug("{Command} {CommandId} arc {ArcId} did not map to a registered mission (may be an arc-level ID, not a mission ID)", nameof(StartArcCommand), Params?.Id ?? 0, arcId);
        }

        result.SetPass();
    }
}