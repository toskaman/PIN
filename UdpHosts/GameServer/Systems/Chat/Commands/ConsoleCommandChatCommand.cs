using System;

namespace GameServer.Systems.Chat.Commands;

[ChatCommand("Executes native console command on client", "cmd <command>", "cmd", "exec")]
public class ConsoleCommandChatCommand : ChatCommand
{
    public override void Execute(string[] parameters, ChatCommandContext context)
    {
        if (context.SourcePlayer != null && parameters.Length > 0)
        {
            var cmd = string.Join(" ", parameters);
            context.SourcePlayer.SendConsoleCommand(cmd);
            context.SourcePlayer.SendDebugChat($"Executed client command: {cmd}");
        }
    }
}
