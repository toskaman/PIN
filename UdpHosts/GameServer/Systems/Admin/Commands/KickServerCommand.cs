using System;
using System.Linq;

namespace GameServer.Systems.Admin.Commands;

/// <summary>
/// Release 2026-10-03: moderation. Disconnects a connected character by name. Combine with
/// <c>"Banned": true</c> on the account in ServerData/accounts.json to keep the player out.
/// </summary>
[ServerCommand("Disconnect a connected player by character name", "kick <character name>", "kick")]
public class KickServerCommand : ServerCommand
{
    public override void Execute(string[] parameters, ServerCommandContext context)
    {
        if (parameters.Length == 0)
        {
            SourceFeedback("Usage: kick <character name>", context);
            return;
        }

        var name = string.Join(" ", parameters).Trim();
        var target = context.Shard.GlobalClients.FirstOrDefault(c =>
            string.Equals(c.CharacterEntity?.StaticInfo.DisplayName, name, StringComparison.OrdinalIgnoreCase));
        if (target == null)
        {
            SourceFeedback($"No connected player named '{name}'", context);
            return;
        }

        Logger.Warning("Admin kick: {Target} (socket {SocketId:X8}) by {Source}", name, target.SocketId, context.SourcePlayer?.CharacterEntity?.StaticInfo.DisplayName ?? "console");
        var shard = target.AssignedShard ?? context.Shard;
        _ = shard.MigrateOut(target);
        SourceFeedback($"Kicked '{name}'", context);
    }
}
