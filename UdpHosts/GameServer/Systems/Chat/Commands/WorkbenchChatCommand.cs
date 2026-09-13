using AeroMessages.GSS.Character.Controller;

namespace GameServer.Systems.Chat.Commands;

[ChatCommand("Opens crafting workbench / manufacturing interface", "craft", "craft", "workbench", "manufacturing")]
public class WorkbenchChatCommand : ChatCommand
{
    public override void Execute(string[] parameters, ChatCommandContext context)
    {
        if (context.SourcePlayer?.CharacterEntity == null)
        {
            SourceFeedback("Player character not found", context);
            return;
        }

        context.SourcePlayer.CharacterEntity.SetAuthorizedTerminal(
            new AuthorizedTerminalData
            {
                TerminalType = 3, // WORKBENCH
                TerminalId = 0,
                TerminalEntityId = context.SourcePlayer.CharacterEntity.AeroEntityId.Backing,
            });

        SourceFeedback("Opened crafting workbench", context);
    }
}
