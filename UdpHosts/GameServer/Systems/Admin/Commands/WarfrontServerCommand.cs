using System.Globalization;
using System.Text;
using GameServer.Systems.Warfront;

namespace GameServer.Systems.Admin.Commands;

[ServerCommand("Manage Chosen Warfront incursions and outposts", "warfront status | warfront trigger [outpostId] | warfront recapture <outpostId> | warfront list", "warfront", "wf")]
public class WarfrontServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        var shard = context.Shard;
        if (shard.Warfront == null)
        {
            SourceFeedback("Warfront director is not available on this shard.", context);
            return;
        }

        var sub = parameters.Length > 0 ? parameters[0].ToLowerInvariant() : "status";

        switch (sub)
        {
            case "status":
            {
                var active = shard.Warfront.GetActiveIncursions();
                if (active.Count == 0)
                {
                    SourceFeedback("No active Warfront incursions in this zone.", context);
                    return;
                }

                var sb = new StringBuilder();
                sb.AppendLine($"Active Incursions ({active.Count}):");
                foreach (var kvp in active)
                {
                    var inc = kvp.Value;
                    var outpostName = inc.Outpost.Outpost_ObserverView.OutpostNameProp;
                    var timeLeft = inc.DefenseExpiresAt > shard.CurrentTimeLong
                        ? (inc.DefenseExpiresAt - shard.CurrentTimeLong) / 1000
                        : 0;
                    sb.AppendLine($" - Outpost {inc.OutpostId} (Name: {outpostName}): Phase={inc.Phase}, Invaders={inc.InvaderEntityIds.Count}, Garrison={inc.GarrisonEntityIds.Count}, TimeLeft={timeLeft}s");
                }
                SourceFeedback(sb.ToString().TrimEnd(), context);
                break;
            }

            case "list":
            {
                if (!shard.Outposts.TryGetValue(shard.ZoneId, out var zoneOutposts) || zoneOutposts.Count == 0)
                {
                    SourceFeedback($"No outposts configured for zone {shard.ZoneId}.", context);
                    return;
                }

                var sb = new StringBuilder();
                sb.AppendLine($"Outposts in Zone {shard.ZoneId} ({zoneOutposts.Count}):");
                foreach (var kvp in zoneOutposts)
                {
                    var outpost = kvp.Value;
                    var faction = outpost.Outpost_ObserverView.FactionIdProp switch
                    {
                        1 => "Accord",
                        2 => "Chosen",
                        _ => $"Faction {outpost.Outpost_ObserverView.FactionIdProp}"
                    };
                    var underAttack = outpost.Outpost_ObserverView.UnderAttackProp == 1 ? " [UNDER ATTACK]" : "";
                    sb.AppendLine($" - ID {kvp.Key} (Name: {outpost.Outpost_ObserverView.OutpostNameProp}): {faction}{underAttack}");
                }
                SourceFeedback(sb.ToString().TrimEnd(), context);
                break;
            }

            case "trigger":
            {
                if (parameters.Length > 1 && uint.TryParse(parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var outpostId))
                {
                    if (shard.Warfront.TriggerIncursion(outpostId))
                    {
                        SourceFeedback($"Chosen incursion initiated at outpost {outpostId}!", context);
                    }
                    else
                    {
                        SourceFeedback($"Failed to trigger incursion at outpost {outpostId} (not found or already under attack).", context);
                    }
                }
                else
                {
                    if (shard.Warfront.TriggerRandomIncursion())
                    {
                        SourceFeedback("Random Chosen incursion initiated across zone outposts!", context);
                    }
                    else
                    {
                        SourceFeedback("Failed to trigger random incursion (no eligible outposts).", context);
                    }
                }
                break;
            }

            case "recapture":
            {
                if (parameters.Length < 2 || !uint.TryParse(parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var outpostId))
                {
                    SourceFeedback("Usage: warfront recapture <outpostId>", context);
                    return;
                }

                if (shard.Warfront.RecaptureOutpost(outpostId))
                {
                    SourceFeedback($"Outpost {outpostId} recaptured for the Accord!", context);
                }
                else
                {
                    SourceFeedback($"Failed to recapture outpost {outpostId} (not found).", context);
                }
                break;
            }

            default:
                SourceFeedback("Usage: warfront status | warfront trigger [outpostId] | warfront recapture <outpostId> | warfront list", context);
                break;
        }
    }
}
