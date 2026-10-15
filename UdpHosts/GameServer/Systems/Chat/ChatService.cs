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

    private readonly IShard _shard;
    private readonly EventBus _eventBus;
    private readonly ChatCommandService _commandService;
    private readonly ILogger _logger;

    public ChatService(IShard shard, EventBus eventBus)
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
        if (query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.RequestPlayerStateDetails)
        {
            var queryCh = (ChatChannel)query.Channel;
            if (queryCh == ChatChannel.Squad || queryCh == ChatChannel.Platoon)
            {
                SendSquadPlayerStateDetails(queryCh, (CharacterEntity)entity);
            }

            return;
        }

        bool allowedAltType = query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.NONE ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.SquadInviteForward ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.SquadRequestInvite ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.QuickChatMessage ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.GroupWaypoint ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.LootCollected ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.ChatDuelResult ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.ChatUnlockedAchievement ||
                              query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.FriendRequestOrRemove;

        if (!allowedAltType || (string.IsNullOrEmpty(query.Message) && query.AlternateData.AlternateType == ChatMessageAlternateData.ChatMessageAlternateType.NONE))
        {
            // Dropped unhandled AlternateType or empty message
            return;
        }

        ChatChannel queryChannel = (ChatChannel)query.Channel;

        var trimmed = query.Message.Trim();
        if (trimmed.StartsWith('\\'))
        {
            _commandService.ExecuteCommand(trimmed[1..], ((CharacterEntity)entity).Player);
            _logger.Information("Chat Command Executed: {message}", query.Message);
        }
        else if (queryChannel == ChatChannel.Say)
        {
            // QA 2026-10-06 (19.2 / 42.5): local chat reaches only the players who can see the speaker, i.e. those
            // inside the speaker's observer scope range. Retail radius unknown: see research/APPROXIMATION_REGISTER.md.
            SendToRange(query.Message, queryChannel, entity, entity.GetScopeRange(), query.AlternateData);
        }
        else if (PublicBroadcastChannels.Contains(queryChannel))
        {
            SendToAll(query.Message, queryChannel, entity, query.AlternateData);
        }
        else if (queryChannel == ChatChannel.Admin)
        {
            _shard.Admin.ExecuteChatCommand(query.Message, ((CharacterEntity)entity).Player);
        }
        else if (queryChannel == ChatChannel.Whisper)
        {
            SendWhisper(query.Message, (CharacterEntity)entity);
        }
        else if (queryChannel == ChatChannel.Army || queryChannel == ChatChannel.Officer)
        {
            SendToArmy(query.Message, queryChannel, (CharacterEntity)entity, query.AlternateData);
        }
        else if (queryChannel == ChatChannel.Squad || queryChannel == ChatChannel.Platoon)
        {
            SendToSquad(query.Message, queryChannel, (CharacterEntity)entity, query.AlternateData);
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
        player.NetChannels[ChannelType.UnreliableGss].SendMessage(response, player.AssignedShard?.InstanceId ?? _shard.InstanceId);
    }

    public void SendSquadInvite(string inviterName, INetworkClient targetClient)
    {
        var response = new ChatMessageList()
        {
            Messages =
            [
                new()
                {
                    SenderId = new EntityId() { Backing = _shard.InstanceId },
                    SenderName = "Server",
                    Message = "",
                    Channel = (byte)ChatChannel.Whisper,
                    ChatIconFlags = 1,
                    AltData = new()
                    {
                        AlternateType = ChatMessageAlternateData.ChatMessageAlternateType.SquadInviteForward,
                        HaveAltData = 1,
                        AltData_SquadInviteForward = new ChatAltData_SquadInviteForward { SIF_Name = inviterName }
                    },
                    HaveAltEntity = 0,
                    HaveAltString = 0,
                },
            ],
        };
        targetClient.NetChannels[ChannelType.ReliableGss].SendMessage(response, targetClient.AssignedShard?.InstanceId ?? _shard.InstanceId);
    }

    public void SendToAll(string message, ChatChannel channel, IEntity sender, ChatMessageAlternateData? altData = null)
    {
        var response = PrepareSingleMessage(message, channel, sender, altData);
        foreach (var client in _shard.Clients.Values)
        {
            if (client.Status.Equals(IPlayer.PlayerStatus.Playing))
            {
                client.NetChannels[ChannelType.UnreliableGss].SendMessage(response, _shard.InstanceId);
            }
        }
    }

    public void SendToRange(string message, ChatChannel channel, IEntity sender, float radius, ChatMessageAlternateData? altData = null)
    {
        var response = PrepareSingleMessage(message, channel, sender, altData);
        var origin = sender.Position;
        var radiusSq = radius * radius;
        foreach (var client in _shard.Clients.Values)
        {
            if (!client.Status.Equals(IPlayer.PlayerStatus.Playing) || client.CharacterEntity == null)
            {
                continue;
            }

            if (client.CharacterEntity != sender && System.Numerics.Vector3.DistanceSquared(client.CharacterEntity.Position, origin) > radiusSq)
            {
                continue;
            }

            client.NetChannels[ChannelType.UnreliableGss].SendMessage(response, _shard.InstanceId);
        }
    }

    public string GetCommandList()
    {
        return _commandService.GetCommandList();
    }

    private ChatMessageList PrepareSingleMessage(string message, ChatChannel channel, IEntity sender, ChatMessageAlternateData? altData = null)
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
                    AltData = altData ?? new()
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
        foreach (var client in _shard.GlobalClients)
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
        targetPlayer.NetChannels[ChannelType.UnreliableGss].SendMessage(toTarget, targetPlayer.AssignedShard?.InstanceId ?? _shard.InstanceId);

        // Echo to sender
        var echo = PrepareSingleMessage($"[To {targetName}] {body}", ChatChannel.Whisper, null);
        sender.Player?.NetChannels[ChannelType.UnreliableGss].SendMessage(echo, _shard.InstanceId);
    }

    // ─── Army / Officer ───────────────────────────────────────────────────────

    /// <summary>Relay message to all players sharing the same army GUID.</summary>
    private void SendToArmy(string message, ChatChannel channel, CharacterEntity sender, ChatMessageAlternateData? altData = null)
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

        var packet = PrepareSingleMessage(message, channel, sender, altData);
        foreach (var client in _shard.GlobalClients)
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

            client.NetChannels[ChannelType.UnreliableGss].SendMessage(packet, client.AssignedShard?.InstanceId ?? _shard.InstanceId);
        }
    }

    // ─── Squad / Platoon ──────────────────────────────────────────────────────

    /// <summary>Relay message to all players in the same squad (SquadId on CharacterEntity).</summary>
    private void SendToSquad(string message, ChatChannel channel, CharacterEntity sender, ChatMessageAlternateData? altData = null)
    {
        var squadId = sender.SquadId;
        if (squadId == 0)
        {
            sender.Player?.SendDebugChat("You are not in a squad.");
            return;
        }

        var packet = PrepareSingleMessage(message, channel, sender, altData);
        foreach (var client in _shard.GlobalClients)
        {
            if (client.Status != IPlayer.PlayerStatus.Playing)
            {
                continue;
            }

            if (client.CharacterEntity?.SquadId != squadId)
            {
                continue;
            }

            client.NetChannels[ChannelType.UnreliableGss].SendMessage(packet, client.AssignedShard?.InstanceId ?? _shard.InstanceId);
        }
    }

    // ─── Squad roster details (RE 2026-10-15: client sends AltType 6 on squad/platoon, fills roster level/frame from AltType 5) ───

    private void SendSquadPlayerStateDetails(ChatChannel channel, CharacterEntity requester)
    {
        var squadId = requester.SquadId;
        var requesterClient = requester.Player;
        if (squadId == 0 || requesterClient == null)
        {
            return;
        }

        // Full mesh: a member's own roster entry is only filled from its own details, and only one client of the
        // squad may send the request (QA 2026-10-15), so every member receives every member's details.
        var members = _shard.GlobalClients
            .Where(c => c.Status == IPlayer.PlayerStatus.Playing && c.CharacterEntity != null && c.CharacterEntity.SquadId == squadId)
            .ToList();
        foreach (var member in members)
        {
            var details = BuildPlayerStateDetails(channel, member.CharacterEntity);
            foreach (var to in members)
            {
                to.NetChannels[ChannelType.ReliableGss].SendMessage(details, to.AssignedShard?.InstanceId ?? _shard.InstanceId);
            }
        }
    }

    internal static ChatMessageList BuildPlayerStateDetails(ChatChannel channel, CharacterEntity member)
    {
        var shard = member.Shard;
        var level = (byte)Math.Clamp(member.CurrentLevel, 1u, 255u);
        var chassis = member.ProgressionChassisId != 0 ? member.ProgressionChassisId : member.CurrentBattleframeSDBId;
        return new ChatMessageList()
        {
            Messages =
            [
                new()
                {
                    SenderId = member.AeroEntityId,
                    SenderName = member.StaticInfo.DisplayName,
                    Message = string.Empty,
                    Channel = (byte)channel,
                    ChatIconFlags = 0,
                    AltData = new()
                    {
                        AlternateType = ChatMessageAlternateData.ChatMessageAlternateType.PlayerStateDetails,
                        HaveAltData = 1,
                        AltData_PlayerStateDetails = new ChatAltData_PlayerStateDetails
                        {
                            DataLength = 37, // payload bytes after this field (empty ServerHost, no PSDData)
                            Unk1 = 0,
                            ChassisId = chassis,
                            Level = level,
                            EffectiveLevel = level,
                            EliteRank = member.EliteRank,
                            InstanceId = shard?.InstanceId ?? 0,
                            ZoneId = shard?.ZoneId ?? 0,
                            ServerHost = string.Empty,
                            PvPRank = 0,
                            HaveUnk10 = 0,
                            ChatIconFlags = 0,
                            CharacterState = 0,
                            MaxHealth = (uint)Math.Max(0, member.MaxHealth.Value),
                            Unk14 = 0,
                        },
                    },
                    HaveAltEntity = 0,
                    HaveAltString = 0,
                },
            ],
        };
    }
}
