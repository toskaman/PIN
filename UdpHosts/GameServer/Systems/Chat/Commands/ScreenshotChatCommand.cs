namespace GameServer.Systems.Chat.Commands;

[ChatCommand("Takes a high-res client engine screenshot", "screenshot", "screenshot", "ss", "cap")]
public class ScreenshotChatCommand : ChatCommand
{
    public override void Execute(string[] parameters, ChatCommandContext context)
    {
        if (context.SourcePlayer != null)
        {
            context.SourcePlayer.SendConsoleCommand("screenshot");
            context.SourcePlayer.SendDebugChat("Engine screenshot requested");
        }
    }
}
