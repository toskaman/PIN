using AeroMessages.GSS.Character.Controller;

namespace GameServer.Systems.Chat.Commands;

[ChatCommand("Opens tinkering / modular upgrade interface", "tinker", "tinker", "tinkering", "upgrade")]
public class TinkerChatCommand : ChatCommand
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
                TerminalType = 19, // ITEM_UPGRADES
                TerminalId = 0,
                TerminalEntityId = context.SourcePlayer.CharacterEntity.AeroEntityId.Backing,
            });

        SourceFeedback("Opened tinkering interface", context);
    }
}
