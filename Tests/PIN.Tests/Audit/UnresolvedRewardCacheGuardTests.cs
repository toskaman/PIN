using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using AeroMessages.GSS.Generic;
using GameServer.Enums;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Packets;
using GameServer.Protocol;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Audit;

[Collection("StaticDB")]
public sealed class UnresolvedRewardCacheGuardTests
{
    public UnresolvedRewardCacheGuardTests() => Assert.True(AuditSdb.Available);

    private static TestPlayer Player()
    {
        _ = AuditSdb.Raw;
        var shard = new FakeShard();
        var player = new ChatTestPlayer(shard) { CharacterId = 0x8200, PlayerId = 0x8200 };
        var character = new CharacterEntity(shard, player.CharacterId) { Player = player };
        player.CharacterEntity = character;
        character.Load(new BasicCharacterData());
        player.Ready();
        character.MovementStateContainer.Movestate = Movestate.Standing;
        player.Inventory = new CharacterInventory(shard, player, character);
        player.Inventory.LoadHardcodedInventory();
        Assert.True(player.Inventory.EnsureBattleframeLoadout(76331));
        player.Inventory.SetResource(10, 1234);
        player.Inventory.SetResource(75101, 77);
        player.Inventory.SetResourceQuality(75101, 640);
        Assert.True(player.Inventory.HasItemOrResource(143125));
        player.SequencedMessages.Clear();
        shard.Clients[player.SocketId] = player;
        return player;
    }

    private static string Inventory(TestPlayer player) => JsonSerializer.Serialize(new
    {
        Items = player.Inventory.Items.OrderBy(x => x.Key).Select(x => new { x.Key, x.Value }).ToArray(),
        Resources = player.Inventory.Resources.OrderBy(x => x.Key).Select(x => new { x.Key, x.Value.Quantity, Quality = player.Inventory.GetResourceQuality(x.Key) }).ToArray(),
    }, new JsonSerializerOptions { IncludeFields = true });

    private static string ProgressionAndCooldowns(TestPlayer player) => JsonSerializer.Serialize(new
    {
        player.CharacterEntity!.ProgressionXp, player.CharacterEntity.EliteXp,
        Unlocks = player.CharacterEntity.Unlocks.OrderBy(x => x.Key).Select(x => new { x.Key, Values = x.Value.OrderBy(v => v).ToArray() }),
        player.CharacterEntity.AbilityCooldowns, player.CharacterEntity.CategoryCooldowns,
        player.CharacterEntity.CategoryCooldownStarts, player.CharacterEntity.GlobalCooldownStart, player.CharacterEntity.GlobalCooldownEnd,
    });

    private static string DurableSnapshot(CharacterInventory inventory)
    {
        var snapshot = inventory.CreateSnapshot();
        return JsonSerializer.Serialize(new
        {
            Bag = snapshot.BagItems.OrderBy(x => x.ItemId), Resources = snapshot.Resources.OrderBy(x => x.ItemSdbId),
            snapshot.Crystite, snapshot.RedBeans,
            Gear = snapshot.LoadoutGear.OrderBy(x => x.Key).Select(x => new { x.Key, Items = x.Value.OrderBy(v => v.ConfigIndex).ThenBy(v => v.SlotTypeId).ThenBy(v => v.ItemGuid) }),
        });
    }

    private static void Activate(TestPlayer player, uint item, uint time)
    {
        var controller = new CombatController();
        controller.Init(player, player, player.AssignedShard, new LoggerConfiguration().CreateLogger());
        var command = new ActivateConsumable { ItemSdbId = item, Time = time };
        var bytes = new byte[command.GetPackedSize()];
        command.Pack(bytes);
        controller.ActivateConsumable(player, player, player.CharacterId, new GamePacket(default, bytes));
    }

    private static byte[][] Messages<T>(TestPlayer player)
    {
        Assert.True(WireIds.TryGetGssWireIds(typeof(T), player.AssignedShard.Settings.GssProtocolVersion, out var code, out var id));
        return player.SequencedMessages.Select(x => x.ToArray()).Where(x => x.Length >= 13 && x[4] == code && x[12] == id).ToArray();
    }

    [Fact]
    public void ExactPackageController_RejectsWithoutLosingAnyInventoryOrResources()
    {
        var player = Player();
        var before = Inventory(player);
        var cooldowns = ProgressionAndCooldowns(player);
        Activate(player, 143125, 1000);
        Assert.Equal(before, Inventory(player));
        Assert.Equal(cooldowns, ProgressionAndCooldowns(player));
        Assert.Empty(Messages<DisplayRewards>(player));
        Assert.Empty(Messages<AbilityActivated>(player));
        var packet = Assert.Single(Messages<AbilityFailed>(player));
        var failed = new AbilityFailed();
        failed.Unpack(packet.AsSpan(13));
        Assert.Equal(41856u, failed.FailedAbilityId);
        Assert.Equal(0u, failed.Unk2);
    }

    [Theory]
    [InlineData(0u, false)]
    [InlineData(143125u, false)]
    [InlineData(56811u, true)]
    public void DirectExecution_RejectsBeforeCommitRegardlessOfItemOrTargets(uint item, bool target)
    {
        var player = Player();
        var before = Inventory(player);
        var execution = player.AssignedShard.Abilities.ExecuteAbility(player.AssignedShard, player.CharacterEntity!, 41856, 1000,
            target ? new AptitudeTargets(player.CharacterEntity!) : new AptitudeTargets(), item);
        Assert.True(execution.HasValue);
        Assert.False(execution.Value.Result.Success);
        Assert.Equal(StatusCode.PINUnresolvedReward, execution.Value.Result.StatusCode);
        Assert.False(execution.Value.Context.ActivationCommitted);
        Assert.False(execution.Value.Context.ItemConsumed);
        Assert.False(execution.Value.Context.ActivationMessageSent);
        Assert.Equal(before, Inventory(player));
        Assert.Empty(Messages<DisplayRewards>(player));
    }

    [Fact]
    public void RepeatedControllerActivation_PreservesExactPackageGuidAndNeverConfirmsSuccess()
    {
        var player = Player();
        var before = Inventory(player);
        foreach (uint time in new uint[] { 1000, 1000, 2000 }) Activate(player, 143125, time);
        Assert.Equal(before, Inventory(player));
        Assert.Equal(3, Messages<AbilityFailed>(player).Length);
        Assert.Equal(3, ChatMessages(player).Length);
        Assert.Empty(Messages<AbilityActivated>(player));
        Assert.Empty(Messages<DisplayRewards>(player));
    }

    [Fact]
    public void OrdinaryReusableScanHammer_StillActivatesAndAppliesCooldownWithoutConsumption()
    {
        var player = Player();
        int before = player.Inventory.GetItemCount(56811);
        Activate(player, 56811, 1000);
        Assert.Equal(before, player.Inventory.GetItemCount(56811));
        Assert.Equal(7500u, player.CharacterEntity!.AbilityCooldowns[34503]);
        Assert.Single(Messages<AbilityActivated>(player));
        Assert.Empty(Messages<AbilityFailed>(player));
    }

    [Fact]
    public void ExactAuthoredChain_IsScreenBeforeCooldownBeforeConsumptionBeforeCommit()
    {
        _ = AuditSdb.Raw;
        Assert.Equal(41856u, SDBInterface.GetAbilityModule(143125).AbilityChainId);
        Assert.Equal(1564363u, SDBInterface.GetAbilityData(41856).Chain);
        uint next = 1564363;
        uint[] expected = [1564363, 1564362, 1564361, 1564360, 1564359];
        uint[] types = [1, 372, 9, 244, 3];
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], next);
            var row = SDBInterface.GetBaseCommandDef(next);
            Assert.Equal(types[i], row.Subtype);
            next = row.Next;
        }
        Assert.Equal(0u, next);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangedChainCannotBypassAbilityRefusal(bool empty)
    {
        var player = Player();
        var row = SDBInterface.GetAbilityData(41856);
        uint original = row.Chain;
        try
        {
            row.Chain = empty ? 0 : SDBInterface.GetAbilityData(34503).Chain;
            var execution = player.AssignedShard.Abilities.ExecuteAbility(player.AssignedShard, player.CharacterEntity!, 41856, 1000, new AptitudeTargets(), 143125);
            Assert.True(execution.HasValue);
            Assert.Equal(StatusCode.PINUnresolvedReward, execution.Value.Result.StatusCode);
            Assert.False(execution.Value.Result.Success);
            Assert.False(execution.Value.Context.ActivationCommitted);
        }
        finally { row.Chain = original; }
    }

    [Fact]
    public void SupportedCrystiteBoost_GrantsAuthoredEffectAndConsumesExactlyOnce()
    {
        var player = Player();
        if (!player.Inventory.HasItemOrResource(124612)) player.Inventory.CreateItem(124612);
        int before = player.Inventory.GetItemCount(124612);
        Activate(player, 124612, 1000);
        Assert.True(player.CharacterEntity!.HasUnlock("statusfx", 6917));
        Assert.Equal(before - 1, player.Inventory.GetItemCount(124612));
        Assert.Single(Messages<AbilityActivated>(player));
        Assert.Empty(Messages<AbilityFailed>(player));
    }

    [Fact]
    public void DeniedPackagePersistsAcrossDurableSnapshotReloadAndRetry()
    {
        var previous = LocalCharacterPersistence.CustomStoragePath;
        string path = Path.Combine(Path.GetTempPath(), "reward-cache-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var player = Player();
            LocalCharacterPersistence.CustomStoragePath = path;
            File.WriteAllText(path, "[{\"CharacterGuid\":33280,\"FrameSdbId\":76331,\"InventorySchema\":1}]");
            var before = DurableSnapshot(player.Inventory);
            Activate(player, 143125, 1000);
            Assert.True(LocalCharacterPersistence.SaveInventorySnapshot(player.CharacterId, player.Inventory.CreateSnapshot()));
            var loaded = LocalCharacterPersistence.LoadCharacter(player.CharacterId);
            Assert.NotNull(loaded);
            var replacement = Player();
            replacement.Inventory = new CharacterInventory(replacement.AssignedShard, replacement, replacement.CharacterEntity!);
            replacement.Inventory.LoadCharacterInventory(loaded);
            Assert.Equal(before, DurableSnapshot(replacement.Inventory));
            var hydrated = Inventory(replacement);
            Activate(replacement, 143125, 2000);
            Assert.Equal(hydrated, Inventory(replacement));
        }
        finally
        {
            LocalCharacterPersistence.CustomStoragePath = previous;
            File.Delete(path);
        }
    }

    [Fact]
    public void UnownedPackage_IsRejectedWithoutChangingOtherItems()
    {
        var player = Player();
        while (player.Inventory.HasItemOrResource(143125)) Assert.True(player.Inventory.ConsumeItemOrResource(143125, 1));
        var before = Inventory(player);
        player.SequencedMessages.Clear();
        Activate(player, 143125, 1000);
        Assert.Equal(before, Inventory(player));
        Assert.Single(Messages<AbilityFailed>(player));
        Assert.Empty(Messages<AbilityActivated>(player));
        Assert.Empty(Messages<DisplayRewards>(player));
    }
    private sealed class ChatTestPlayer : TestPlayer, INetworkClient
    {
        public ChatTestPlayer(IShard shard) : base(shard) { }

        void INetworkClient.SendChat(string message, ChatChannel channel) => AssignedShard.Chat.SendToPlayer(message, channel, this);
    }

    private static ChatMessageData[] ChatMessages(TestPlayer player)
    {
        Assert.True(WireIds.TryGetGssWireIds(typeof(ChatMessageList), player.AssignedShard.Settings.GssProtocolVersion, out var code, out var id));
        return player.SequencedMessages.Select(x => x.ToArray())
            .Where(x => x.Length >= 13 && x[4] == code && x[12] == id)
            .SelectMany(x => { var message = new ChatMessageList(); message.Unpack(x.AsSpan(13)); return message.Messages; }).ToArray();
    }

    [Fact]
    public void OwnedRefusal_ExplainsPreservedItemUsingPrivateExistingChatWire()
    {
        var player = Player();
        var observer = new TestPlayer(player.AssignedShard) { SocketId = 2, PlayerId = 0x8300, CharacterId = 0x8300 };
        player.AssignedShard.Clients[observer.SocketId] = observer;
        var inventory = Inventory(player);
        var progress = ProgressionAndCooldowns(player);
        Activate(player, 143125, 1000);
        var message = Assert.Single(ChatMessages(player));
        Assert.Equal("This package cannot be opened right now. Your item has been kept.", message.Message);
        Assert.Equal((byte)ChatChannel.Encounter, message.Channel);
        Assert.Equal("Server", message.SenderName);
        Assert.Equal(0, message.AltData.HaveAltData);
        Assert.Equal(0, message.HaveAltEntity);
        Assert.Equal(0, message.HaveAltString);
        Assert.Empty(observer.SequencedMessages);
        Assert.Single(Messages<AbilityFailed>(player));
        Assert.Equal(inventory, Inventory(player));
        Assert.Equal(progress, ProgressionAndCooldowns(player));
    }

    [Theory]
    [InlineData("unowned")]
    [InlineData("cooldown")]
    [InlineData("missing-member")]
    [InlineData("replaced-member")]
    [InlineData("replaced-body")]
    [InlineData("other-owner")]
    public void RefusalFeedback_DoesNotNotifyUnownedOrStaleRequests(string invalid)
    {
        var player = Player();
        if (invalid == "unowned") while (player.Inventory.HasItemOrResource(143125)) Assert.True(player.Inventory.ConsumeItemOrResource(143125, 1));
        if (invalid == "cooldown") player.CharacterEntity!.AbilityCooldowns[41856] = 2000;
        if (invalid == "missing-member") player.AssignedShard.Clients.Remove(player.SocketId);
        if (invalid == "replaced-member") player.AssignedShard.Clients[player.SocketId] = new TestPlayer(player.AssignedShard);
        if (invalid == "replaced-body") player.CharacterEntity!.Player = new TestPlayer(player.AssignedShard);
        if (invalid == "other-owner") player.CharacterEntity!.Player = new TestPlayer(player.AssignedShard) { Inventory = player.Inventory };
        var before = Inventory(player);
        Activate(player, 143125, 1000);
        Assert.Empty(ChatMessages(player));
        Assert.Equal(before, Inventory(player));
    }

    [Fact]
    public void SupportedConsumableAndDirectExecutor_DoNotSendRefusalExplanation()
    {
        var player = Player();
        Activate(player, 56811, 1000);
        Assert.Empty(ChatMessages(player));
        player.AssignedShard.Abilities.ExecuteAbility(player.AssignedShard, player.CharacterEntity!, 41856, 2000, new AptitudeTargets(), 143125);
        Assert.Empty(ChatMessages(player));
    }

    [Theory]
    [InlineData("status")]
    [InlineData("ability")]
    [InlineData("item")]
    [InlineData("shard")]
    [InlineData("self")]
    [InlineData("initiator")]
    [InlineData("client")]
    [InlineData("requester")]
    [InlineData("body")]
    [InlineData("assigned-shard")]
    [InlineData("member")]
    public void OutcomeFeedback_RejectsEachMismatchedContextOrOwner(string mismatch)
    {
        var player = Player();
        var other = new ChatTestPlayer(player.AssignedShard) { SocketId = 2, CharacterId = 0x8300, PlayerId = 0x8300, Inventory = player.Inventory };
        player.AssignedShard.Clients[other.SocketId] = other;
        var character = player.CharacterEntity!;
        var execution = player.AssignedShard.Abilities.ExecuteAbility(player.AssignedShard, character, 41856, 1000, new AptitudeTargets(), 143125)!.Value;
        INetworkClient client = player;
        IPlayer requester = player;
        if (mismatch == "status") execution.Result.SetFail(StatusCode.Status2_CooldownFail);
        if (mismatch == "ability") execution.Context.AbilityId = 34503;
        if (mismatch == "item") execution.Context.ItemSdbId = 56811;
        if (mismatch == "shard") execution.Context.Shard = new FakeShard();
        if (mismatch == "self") execution.Context.Self = new CharacterEntity(player.AssignedShard, 0x8300);
        if (mismatch == "initiator") execution.Context.Initiator = new CharacterEntity(player.AssignedShard, 0x8300);
        if (mismatch == "client") client = other;
        if (mismatch == "requester") requester = other;
        if (mismatch == "body") player.CharacterEntity = new CharacterEntity(player.AssignedShard, player.CharacterId) { Player = player };
        if (mismatch == "assigned-shard") player.AssignedShard = new FakeShard();
        if (mismatch == "member") character.Shard.Clients[player.SocketId] = other;
        var before = Inventory(player);
        var controller = new CombatController();
        controller.Init(player, player, character.Shard, new LoggerConfiguration().CreateLogger());
        var report = typeof(CombatController).GetMethod("ReportActivationOutcome", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(report);
        report.Invoke(controller, [client, requester, character, 41856u, 1000u, execution]);
        Assert.Empty(ChatMessages(player));
        Assert.Empty(ChatMessages(other));
        Assert.Equal(before, Inventory(player));
    }

}
