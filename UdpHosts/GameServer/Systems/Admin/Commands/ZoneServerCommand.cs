using GameServer.Data;
using GameServer.Test;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Teleport your character to another zone", "zone <zoneId> [outpostId]", "zone", "tpzone", "warpzone")]
public class ZoneServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (parameters.Length < 1)
        {
            SourceFeedback("Usage: zone <zoneId> [outpostId]", context);
            return;
        }

        if (context.SourcePlayer == null)
        {
            SourceFeedback("Cannot change zone without a valid player", context);
            return;
        }

        if (!uint.TryParse(parameters[0], out uint zoneId))
        {
            SourceFeedback("Invalid zoneId format", context);
            return;
        }

        uint outpostId = 0;
        if (parameters.Length > 1)
        {
            _ = uint.TryParse(parameters[1], out outpostId);
        }

        var zone = DataUtils.GetZone(zoneId);
        if (zone == null)
        {
            SourceFeedback($"Unknown zone ID {zoneId}", context);
            return;
        }

        bool transitioned = context.Shard.ZoneTransitions.TryTransitionPlayer(context.SourcePlayer, zoneId, outpostId);
        if (transitioned)
        {
            SourceFeedback($"Transitioning to zone {zone.Name} ({zoneId})", context);
        }
        else
        {
            SourceFeedback($"Failed to transition to zone {zoneId}", context);
        }
    }
}
