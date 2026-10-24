using System.Collections.Generic;
using System.Linq;
using Aero.Protocol;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using Serilog;

namespace GameServer.Systems.Squads;

public class Squad
{
    public ulong SquadId { get; set; }
    public ulong LeaderId { get; set; }

    /// <summary>QA 2026-10-09: the leader chat id the clients currently hold (FirefallClient 0xae7610 keeps it at
    /// +0x120 and drops a roster update whose End_Entity differs). A roster member with state 17 becomes the leader
    /// (0xae7e5d), so a promotion is announced to the old id and only then does this move to the new leader.</summary>
    public ulong PartyId { get; set; }
    public List<CharacterEntity> Members { get; set; } = new();
}

public class SquadService
{
    private readonly IShard _shard;
    private readonly ILogger _logger;
    private ulong _nextSquadId = 1;

    public Dictionary<ulong, Squad> Squads { get; } = new();

    public SquadService(IShard shard)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<SquadService>();
        _shard.PlayerDisconnected += OnPlayerDisconnected;
    }

    /// <summary>Also clean up squads when a player disconnects from another shard (shared instance, release gate 2026-09-28).</summary>
    public void Track(IShard shard)
    {
        if (!ReferenceEquals(shard, _shard))
        {
            shard.PlayerDisconnected += OnPlayerDisconnected;
        }
    }

    private void OnPlayerDisconnected(INetworkPlayer player)
    {
        if (player.CharacterEntity != null && player.CharacterEntity.SquadId != 0)
        {
            if (Squads.TryGetValue(player.CharacterEntity.SquadId, out var squad))
            {
                RemoveMember(squad, player.CharacterEntity);
            }
        }
    }

    public Squad CreateSquad(CharacterEntity leader)
    {
        var squad = new Squad
        {
            SquadId = _nextSquadId++,
            LeaderId = leader.EntityId,
            PartyId = ChatId(leader.EntityId),
        };
        Squads.Add(squad.SquadId, squad);
        AddMember(squad, leader);
        return squad;
    }

    public bool AddMember(Squad squad, CharacterEntity member)
    {
        if (squad.Members.Count >= 5)
            return false;

        if (!squad.Members.Contains(member))
        {
            squad.Members.Add(member);
            member.SquadId = squad.SquadId;
            member.IsSquadLeader = squad.LeaderId == member.EntityId;
            if (member.Character_BaseController != null)
            {
                member.Character_BaseController.ChatPartyLeaderIdProp = new EntityId { Backing = squad.LeaderId };
            }
            
            if (member.Player is INetworkPlayer netPlayer && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel) && member.Character_BaseController != null)
            {
                channel.SendChanges(member.Character_BaseController, member.EntityId);
            }

            SendChatPartyUpdate(squad);

            // Round 8: "It's Dangerous to go Alone" - Join a Squad (every member once the squad has two).
            if (squad.Members.Count >= 2)
            {
                foreach (var squadMember in squad.Members)
                {
                    Achievements.AchievementTracker.OnSquadJoined(squadMember);
                }
            }

            return true;
        }
        return false;
    }

    public void RemoveMember(Squad squad, CharacterEntity member)
    {
        if (squad.Members.Remove(member))
        {
            member.SquadId = 0;
            member.IsSquadLeader = false;
            if (member.Character_BaseController != null)
            {
                member.Character_BaseController.ChatPartyLeaderIdProp = new EntityId { Backing = 0 };
            }

            if (member.Player is INetworkPlayer netPlayerMember && netPlayerMember.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channelMember) && member.Character_BaseController != null)
            {
                channelMember.SendChanges(member.Character_BaseController, member.EntityId);
            }

            SendEmptyChatPartyUpdate(member, squad.PartyId);

            if (squad.Members.Count == 0)
            {
                Squads.Remove(squad.SquadId);
            }
            else
            {
                if (squad.LeaderId == member.EntityId)
                {
                    squad.LeaderId = squad.Members[0].EntityId;
                    squad.Members[0].IsSquadLeader = true;
                    foreach (var m in squad.Members)
                    {
                        if (m.Character_BaseController != null)
                        {
                            m.Character_BaseController.ChatPartyLeaderIdProp = new EntityId { Backing = squad.LeaderId };
                        }
                        if (m.Player is INetworkPlayer netPlayer && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel) && m.Character_BaseController != null)
                        {
                            channel.SendChanges(m.Character_BaseController, m.EntityId);
                        }
                    }
                }

                SendChatPartyUpdate(squad);
                squad.PartyId = ChatId(squad.LeaderId);
            }
        }
    }

    public void PromoteLeader(Squad squad, CharacterEntity newLeader)
    {
        if (squad.Members.Contains(newLeader))
        {
            var oldLeader = squad.Members.FirstOrDefault(m => m.EntityId == squad.LeaderId);
            if (oldLeader != null) oldLeader.IsSquadLeader = false;
            
            squad.LeaderId = newLeader.EntityId;
            newLeader.IsSquadLeader = true;
            foreach (var m in squad.Members)
            {
                if (m.Character_BaseController != null)
                {
                    m.Character_BaseController.ChatPartyLeaderIdProp = new EntityId { Backing = squad.LeaderId };
                }
                if (m.Player is INetworkPlayer netPlayer && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel) && m.Character_BaseController != null)
                {
                    channel.SendChanges(m.Character_BaseController, m.EntityId);
                }
            }
            SendChatPartyUpdate(squad);
            squad.PartyId = ChatId(squad.LeaderId);
        }
    }

    /// <summary>
    /// QA 2026-10-06 (19.5): the prod-1962 client raises ON_SQUAD_INVITE_RECEIVED from a ChatPartyUpdate whose
    /// "subject" member (Begin_Long / Begin_String2 / Begin_Byte = id, name, state) is the receiving player with state
    /// 11, Begin_Entity == End_Entity naming the party (leader) and Begin_Name the leader shown in the prompt
    /// (FirefallClient.exe 0xae7610, reached from tfLocalCharacter::BaseNetController vtable slot 48). Verified live.
    /// Client-side states seen: 11 = invite (Squad.Invite), 14 = accept (Squad.AcceptInvite).
    /// </summary>
    /// <summary>Chat/party id the prod-1962 client uses for a character: its entity id with low byte 0x01 (client sends
    /// it as InvitingEntity / its own member id). The party id is the leader's chat id; with raw entity ids the leader's client
    /// never considered itself in the squad (Squad.IsInSquad false, verified live 2026-10-06).</summary>
    public static ulong ChatId(ulong entityId) => (entityId & 0xffffffffffffff00ul) | 1ul;

    public const byte StateInvite = 11;
    public const byte StateAccept = 14;
    public const byte StateKick = 4;
    public const byte StatePromote = 17;

    public void SendInvite(Squad squad, CharacterEntity invitee)
    {
        var leader = squad.Members.FirstOrDefault(m => m.EntityId == squad.LeaderId);
        if (leader == null || !(invitee.Player is INetworkPlayer netPlayer) || !netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            return;
        }

        var invite = new ChatPartyUpdate
        {
            Begin_Entity = new EntityId { Backing = squad.PartyId },
            Begin_Name = leader.StaticInfo.DisplayName,
            Begin_Long = ChatId(invitee.EntityId),
            Begin_String2 = invitee.StaticInfo.DisplayName,
            Begin_Byte = StateInvite,
            Members = squad.Members.Select(m => new ChatPartyMember
            {
                Id = new EntityId { Backing = ChatId(m.EntityId) },
                Name = m.StaticInfo.DisplayName,
                State = m.EntityId == squad.LeaderId ? StatePromote : (byte)0
            }).ToArray(),
            End_Entity = new EntityId { Backing = squad.PartyId }
        };
        channel.SendMessage(invite, invitee.EntityId);
    }

    private void SendChatPartyUpdate(Squad squad)
    {
        var membersArray = squad.Members.Select(m => new ChatPartyMember
        {
            Id = new EntityId { Backing = ChatId(m.EntityId) },
            Name = m.StaticInfo.DisplayName,
            State = m.EntityId == squad.LeaderId ? StatePromote : (byte)0
        }).ToArray();

        var leaderName = squad.Members.FirstOrDefault(m => m.EntityId == squad.LeaderId)?.StaticInfo.DisplayName ?? "";

        var updateEvent = new ChatPartyUpdate
        {
            Begin_Entity = new EntityId { Backing = squad.PartyId },
            Begin_Name = leaderName,
            Begin_Long = 0,
            Begin_String2 = "",
            Begin_Byte = 0,
            Members = membersArray,
            End_Entity = new EntityId { Backing = squad.PartyId }
        };

        foreach (var member in squad.Members)
        {
            if (member.Player is INetworkPlayer netPlayer && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
            {
                channel.SendMessage(updateEvent, member.EntityId);
            }
        }
    }

    private void SendEmptyChatPartyUpdate(CharacterEntity member, ulong formerLeaderId)
    {
        // QA 2026-10-06: the client ignores a roster update whose party id differs from the one it holds, so a zero
        // party id never took the leaver out of its squad. Address the former party, name the leaver, empty roster.
        var updateEvent = new ChatPartyUpdate
        {
            Begin_Entity = new EntityId { Backing = ChatId(formerLeaderId) },
            Begin_Name = "",
            Begin_Long = ChatId(member.EntityId),
            Begin_String2 = member.StaticInfo.DisplayName,
            Begin_Byte = 0,
            Members = [],
            End_Entity = new EntityId { Backing = ChatId(formerLeaderId) }
        };

        if (member.Player is INetworkPlayer netPlayer && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(updateEvent, member.EntityId);
        }
    }
}
