using System;
using System.Linq;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Generic;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.Chat;

public class ChatService
{
    public static readonly ChatChannel[] PublicBroadcastChannels =
    [
        ChatChannel.Zone,
        ChatChannel.ZoneLang,
        ChatChannel.Say,
        ChatChannel.Yell,
    ];

    private readonly Shard _shard;
    private readonly EventBus _eventBus;
    private readonly ChatCommandService _commandService;
    private readonly ILogger _logger;

    public ChatService(Shard shard, EventBus eventBus)
    {
        _shard = shard;
        _eventBus = eventBus;
        _commandService = new ChatCommandService(shard);
        _logger = shard.Logger.ForContext<ChatService>();
        _eventBus.Subscribe<DebugChatDirectMessageEvent>(OnDebugChatDirectMessage);
        _eventBus.Subscribe<DebugChatBroadcastMessageEvent>(OnDebugChatBroadcastMessage);
    }

    public void CharacterPerformTextChat(INetworkClient client, IEntity entity, PerformTextChat query)
    {
        if (query.Message.Length == 0 || query.AlternateData.AlternateType != ChatMessageAlternateData.ChatMessageAlternateType.NONE)
        {
            // TODO: AlternateType messages
            return;
        }

        ChatChannel queryChannel = (ChatChannel)query.Channel;

        var trimmed = query.Message.Trim();
        if (trimmed.StartsWith('\\'))
        {
            _commandService.ExecuteCommand(trimmed[1..], ((CharacterEntity)entity).Player);
            _logger.Information("Chat Command Executed: {message}", query.Message);
        }
        else if (PublicBroadcastChannels.Contains(queryChannel))
        {
            SendToAll(query.Message, queryChannel, entity);
        }
        else if (queryChannel == ChatChannel.Admin)
        {
            _shard.Admin.ExecuteCommand(query.Message, ((CharacterEntity)entity).Player);
        }
        else if (queryChannel == ChatChannel.Whisper)
        {
            SendWhisper(query.Message, (CharacterEntity)entity);
        }
        else if (queryChannel == ChatChannel.Army || queryChannel == ChatChannel.Officer)
        {
            SendToArmy(query.Message, queryChannel, (CharacterEntity)entity);
        }
        else if (queryChannel == ChatChannel.Squad || queryChannel == ChatChannel.Platoon)
        {
            SendToSquad(query.Message, queryChannel, (CharacterEntity)entity);
        }
        else
        {
            var player = ((CharacterEntity)entity).Player;
            player?.SendDebugChat($"Channel '{queryChannel}' is not available");
        }
    }

    public void SendToPlayer(string message, ChatChannel channel, INetworkClient player)
    {
        var response = PrepareSingleMessage(message, channel, null);
        player.NetChannels[ChannelType.UnreliableGss].SendMessage(response, _shard.InstanceId);
    }

    public void SendToAll(string message, ChatChannel channel, IEntity sender)
    {
        var response = PrepareSingleMessage(message, channel, sender);
        foreach (var client in _shard.Clients.Values)
        {
            if (client.Status.Equals(IPlayer.PlayerStatus.Playing))
            {
                client.NetChannels[ChannelType.UnreliableGss].SendMessage(response, _shard.InstanceId);
            }
        }
    }

    public string GetCommandList()
    {
        return _commandService.GetCommandList();
    }

    private ChatMessageList PrepareSingleMessage(string message, ChatChannel channel, IEntity sender)
    {
        var senderId = sender != null ? sender.AeroEntityId : new EntityId() { Backing = _shard.InstanceId };
        var senderName = sender != null ? ((CharacterEntity)sender).StaticInfo.DisplayName : "Server";
        byte chatIconFlags = (byte)(sender != null ? 0 : 1);

        var response = new ChatMessageList()
        {
            Messages =
            [
                new()
                {
                    SenderId = senderId,
                    SenderName = senderName,
                    Message = message,
                    Channel = (byte)channel,
                    ChatIconFlags = chatIconFlags,
                    AltData = new()
                    {
                        AlternateType = ChatMessageAlternateData.ChatMessageAlternateType.NONE,
                        HaveAltData = 0,
                    },
                    HaveAltEntity = 0,
                    HaveAltString = 0,
                },
            ],
        };
        return response;
    }

    private void OnDebugChatDirectMessage(DebugChatDirectMessageEvent evt)
    {
        SendToPlayer(evt.Message, ChatChannel.Debug, evt.Target);
    }

    private void OnDebugChatBroadcastMessage(DebugChatBroadcastMessageEvent evt)
    {
        SendToAll(evt.Message, ChatChannel.Debug, evt.Source);
    }

    // ─── Whisper ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Parse "/w TargetName message" from <paramref name="sender"/> and route to target player.
    /// The raw message from the client already contains the target name as the first word.
    /// </summary>
    private void SendWhisper(string rawMessage, CharacterEntity sender)
    {
        // Expected format: "TargetName message body"
        var spaceIdx = rawMessage.IndexOf(' ');
        if (spaceIdx < 1)
        {
            sender.Player?.SendDebugChat("Usage: /whisper TargetName message");
            return;
        }

        var targetName = rawMessage[..spaceIdx].Trim();
        var body = rawMessage[(spaceIdx + 1)..].Trim();

        INetworkPlayer targetPlayer = null;
        foreach (var client in _shard.Clients.Values)
        {
            if (client.CharacterEntity != null &&
                string.Equals(client.CharacterEntity.StaticInfo.DisplayName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                targetPlayer = client;
                break;
            }
        }

        if (targetPlayer == null)
        {
            sender.Player?.SendDebugChat($"Player '{targetName}' is not online.");
            return;
        }

        // Send to target
        var toTarget = PrepareSingleMessage(body, ChatChannel.Whisper, sender);
        targetPlayer.NetChannels[ChannelType.UnreliableGss].SendMessage(toTarget, _shard.InstanceId);

        // Echo to sender
        var echo = PrepareSingleMessage($"[To {targetName}] {body}", ChatChannel.Whisper, null);
        sender.Player?.NetChannels[ChannelType.UnreliableGss].SendMessage(echo, _shard.InstanceId);
    }

    // ─── Army / Officer ───────────────────────────────────────────────────────

    /// <summary>Relay message to all players sharing the same army GUID.</summary>
    private void SendToArmy(string message, ChatChannel channel, CharacterEntity sender)
    {
        var senderArmyGuid = sender.ArmyGUID;
        if (senderArmyGuid == 0)
        {
            sender.Player?.SendDebugChat("You are not in an army.");
            return;
        }

        if (channel == ChatChannel.Officer && sender.ArmyIsOfficer == 0)
        {
            sender.Player?.SendDebugChat("You do not have permission to use the officer channel.");
            return;
        }

        var packet = PrepareSingleMessage(message, channel, sender);
        foreach (var client in _shard.Clients.Values)
        {
            if (client.Status != IPlayer.PlayerStatus.Playing)
            {
                continue;
            }

            if (client.CharacterEntity?.ArmyGUID != senderArmyGuid)
            {
                continue;
            }

            if (channel == ChatChannel.Officer && client.CharacterEntity?.ArmyIsOfficer == 0)
            {
                continue;
            }

            client.NetChannels[ChannelType.UnreliableGss].SendMessage(packet, _shard.InstanceId);
        }
    }

    // ─── Squad / Platoon ──────────────────────────────────────────────────────

    /// <summary>Relay message to all players in the same squad (SquadId on CharacterEntity).</summary>
    private void SendToSquad(string message, ChatChannel channel, CharacterEntity sender)
    {
        var squadId = sender.SquadId;
        if (squadId == 0)
        {
            sender.Player?.SendDebugChat("You are not in a squad.");
            return;
        }

        var packet = PrepareSingleMessage(message, channel, sender);
        foreach (var client in _shard.Clients.Values)
        {
            if (client.Status != IPlayer.PlayerStatus.Playing)
            {
                continue;
            }

            if (client.CharacterEntity?.SquadId != squadId)
            {
                continue;
            }

            client.NetChannels[ChannelType.UnreliableGss].SendMessage(packet, _shard.InstanceId);
        }
    }
}