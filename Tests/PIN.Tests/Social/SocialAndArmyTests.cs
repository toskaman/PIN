using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.Packets;
using GameServer.Systems.Friends;
using PIN.Tests.TestHelpers;
using Serilog;
using WebHost.Chat;
using WebHost.ClientApi.Armies;
using WebHost.ClientApi.Armies.Models;
using Xunit;

namespace PIN.Tests.Social;

public class SocialAndArmyTests : IDisposable
{
    private readonly string _testDir;
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly TestNetworkClient _client;
    private readonly BaseController _controller;

    public SocialAndArmyTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "PIN_SocialTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDir);

        _shard = new FakeShard();
        var friendsPath = Path.Combine(_testDir, "friends.json");
        _shard.Friends = new FriendService(_shard, friendsPath);
        _player = new TestPlayer();
        _client = new TestNetworkClient(_shard);
        _controller = new BaseController();
        _controller.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        var character = new CharacterEntity(_shard, 1001, null)
        {
            Player = _player,
            ArmyGUID = 59331,
            ArmyIsOfficer = 1,
            SquadId = 42,
        };
        character.SetPosition(new Vector3(0, 0, 0));
        _player.CharacterEntity = character;
        _shard.Entities[character.EntityId] = character;
        _shard.Clients[1] = _player;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testDir))
            {
                Directory.Delete(_testDir, true);
            }
        }
        catch
        {
            // Ignore cleanup errors in tests
        }
    }

    [Fact]
    public void FriendService_UpdateFriendship_AddAndRemove_Works()
    {
        ulong char1 = 1001;
        ulong char2 = 2002;
        _shard.Friends.SetOnline(char2, "Buddy");

        // Add friendship
        bool added = _shard.Friends.UpdateFriendship(char1, "Buddy", 1);
        Assert.True(added);

        var list = _shard.Friends.GetFriends(char1, 1);
        Assert.Single(list);
        Assert.Equal(char2, list[0].Unk1);
        Assert.Equal("Buddy", list[0].Unk2);
        Assert.Equal(1, list[0].Unk4);

        // Remove friendship
        bool removed = _shard.Friends.UpdateFriendship(char1, "Buddy", -1);
        Assert.True(removed);

        var emptyList = _shard.Friends.GetFriends(char1, 1);
        Assert.Empty(emptyList);
    }

    [Fact]
    public void FriendService_OnlineOfflinePresence_TogglesState()
    {
        ulong char2 = 3003;
        _shard.Friends.SetOnline(char2, "Explorer");

        _shard.Friends.UpdateFriendship(1001, "Explorer", 1);
        var friends = _shard.Friends.GetFriends(1001, 1);
        Assert.Equal(1, friends[0].Unk4);

        _shard.Friends.SetOffline(char2);
        friends = _shard.Friends.GetFriends(1001, 1);
        Assert.Equal(0, friends[0].Unk4);
    }

    [Fact]
    public void BaseController_FriendsListRequest_SendsResponsePacket()
    {
        _shard.Friends.SetOnline(2002, "FriendUser");
        _shard.Friends.UpdateFriendship(1001, "FriendUser", 1);

        byte[] buffer = new byte[32];
        var req = new AeroMessages.GSS.Character.Command.FriendsListRequest { Page = 1 };
        int size = req.Pack(buffer.AsSpan());
        var packet = new GamePacket(default, buffer.AsMemory(0, size));

        _controller.FriendsListRequest(_client, _player, 1001, packet);

        Assert.NotEmpty(_client.SequencedMessages);
    }

    [Fact]
    public void ArmyRepository_GetArmies_ReturnsDefaultSeededArmy()
    {
        var repoPath = Path.Combine(_testDir, "armies.json");
        var repo = new ArmyRepository(repoPath);

        var page = repo.GetArmies(1, 10, string.Empty);
        Assert.True(page.TotalCount >= 1);
        var army = repo.GetArmy(59331);
        Assert.NotNull(army);
        Assert.Equal("ARMY Corp", army!.Name);
        Assert.Equal("ARMY", army.Tag);
    }

    [Fact]
    public void ArmyRepository_CreateArmy_SetsCommanderAndRanks()
    {
        var repoPath = Path.Combine(_testDir, "armies.json");
        var repo = new ArmyRepository(repoPath);

        var createReq = new CreateArmyReq
        {
            Name = "Iron Vanguard",
            Description = "Defenders of Earth",
            Playstyle = "pve",
            Personality = "Hardcore",
            Region = "NA",
            IsRecruiting = true,
        };

        var created = repo.CreateArmy(8888, "IronLead", createReq);
        Assert.NotNull(created);
        Assert.True(created.ArmyGuid >= 60000);
        Assert.Equal("Iron Vanguard", created.Name);

        var ranks = repo.GetRanks(created.ArmyGuid);
        Assert.Equal(2, ranks.Count);
        Assert.Contains(ranks, r => r.Name == "Commander" && r.IsCommander.GetValueOrDefault());
        Assert.Contains(ranks, r => r.Name == "Soldier" && r.IsDefault.GetValueOrDefault());

        var members = repo.GetMembers(created.ArmyGuid, 1, 10);
        Assert.Equal(1u, members.TotalCount);
    }

    [Fact]
    public void ArmyRepository_UpdateArmyAndEstablishTag_Persists()
    {
        var repoPath = Path.Combine(_testDir, "armies.json");
        var repo = new ArmyRepository(repoPath);

        var updateReq = new UpdateArmyReq
        {
            Motd = "For the glory of humanity!",
            Playstyle = "pvx",
        };

        bool updated = repo.UpdateArmy(59331, updateReq);
        Assert.True(updated);

        bool tagged = repo.EstablishArmyTag(59331, "CORP");
        Assert.True(tagged);

        var army = repo.GetArmy(59331);
        Assert.Equal("For the glory of humanity!", army!.Motd);
        Assert.Equal("CORP", army.Tag);
        Assert.Equal("pvx", army.Playstyle);
    }

    [Fact]
    public void ArmyRepository_Applications_ApplyAndApproveFlow_AddsMember()
    {
        var repoPath = Path.Combine(_testDir, "armies.json");
        var repo = new ArmyRepository(repoPath);

        bool applied = repo.ApplyToArmy(59331, 7777, "NewRecruit", "I want to join!");
        Assert.True(applied);

        var apps = repo.GetApplications(59331);
        var targetApp = apps.FirstOrDefault(a => a.CharacterGuid == 7777);
        Assert.NotNull(targetApp);

        bool approved = repo.ApproveApplication(59331, targetApp!.Id);
        Assert.True(approved);

        var members = repo.GetMembers(59331, 1, 50);
        var memberArray = Assert.IsAssignableFrom<ArmyMember[]>(members.Results);
        Assert.Contains(memberArray, m => m.CharacterGuid == 7777 && m.Name == "NewRecruit");
    }

    [Fact]
    public void ArmiesController_CharacterApplicationsAndInvites_HandlesNilAndValidCharacter()
    {
        var repoPath = Path.Combine(_testDir, "armies.json");
        var repo = new ArmyRepository(repoPath);
        var controller = new ArmiesController(repo);

        // Nil or empty character ID should return empty array, not error or 404
        var nilApps = controller.GetCharacterArmyApplications("nil");
        var nilAppsArray = Assert.IsAssignableFrom<ArmyApplication[]>(nilApps);
        Assert.Empty(nilAppsArray);

        var nilInvites = controller.GetCharacterArmyInvites("nil");
        var nilInvitesArray = Assert.IsAssignableFrom<ArmyApplication[]>(nilInvites);
        Assert.Empty(nilInvitesArray);

        var emptyApps = controller.GetCharacterArmyApplications(string.Empty);
        Assert.Empty(Assert.IsAssignableFrom<ArmyApplication[]>(emptyApps));

        // When character has an application
        repo.ApplyToArmy(59331, 8888, "ApplicantChar", "Hello");
        var charApps = controller.GetCharacterArmyApplications("8888");
        var charAppsList = Assert.IsAssignableFrom<List<ArmyApplication>>(charApps);
        Assert.Single(charAppsList);
        Assert.Equal("ApplicantChar", charAppsList[0].Name);

        // When character has an invite
        repo.InviteToArmy(59331, 9999, "InvitedChar", "Join us!");
        var charInvites = controller.GetCharacterArmyInvites("9999");
        var charInvitesList = Assert.IsAssignableFrom<List<ArmyApplication>>(charInvites);
        Assert.Single(charInvitesList);
        Assert.Equal("InvitedChar", charInvitesList[0].Name);
    }

    [Fact]
    public void ArmyRepository_StepDown_TransfersCommander()
    {
        var repoPath = Path.Combine(_testDir, "armies.json");
        var repo = new ArmyRepository(repoPath);

        bool steppedDown = repo.StepDown(59331, 9168405683928077054, "TestUser1");
        Assert.True(steppedDown);

        var army = repo.GetArmy(59331);
        Assert.Equal(9162788533740412926ul, army!.CommanderGuid);
    }

    [Fact]
    public void ChatRelayService_PushAndRetrieve_WorksAcrossChannels()
    {
        var relay = new ChatRelayService();
        var channels = relay.GetChannels();
        Assert.Contains("zone", channels);
        Assert.Contains("army", channels);
        Assert.Contains("squad", channels);

        relay.PushMessage(new RelayMessage
        {
            Channel = "zone",
            SenderId = 1001,
            SenderName = "Hero",
            Message = "Looking for Thumper group!",
        });

        relay.PushMessage(new RelayMessage
        {
            Channel = "army",
            SenderId = 1001,
            SenderName = "Hero",
            Message = "Raid starting in 10 minutes",
            ArmyGuid = 59331,
        });

        var zoneMsgs = relay.GetMessages("zone").ToList();
        Assert.Single(zoneMsgs);
        Assert.Equal("Looking for Thumper group!", zoneMsgs[0].Message);

        var armyMsgs = relay.GetMessages("army").ToList();
        Assert.Single(armyMsgs);
        Assert.Equal("Raid starting in 10 minutes", armyMsgs[0].Message);
    }
}
