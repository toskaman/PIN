using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using AeroMessages.GSS.Character.Event;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Unlock;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using WebHost.ClientApi.Accounts;
using Xunit;

namespace PIN.Tests.Aptitude;

// One collection for every test that sets the static LocalCharacterPersistence.CustomStoragePath: in different
// collections xUnit ran them in parallel and they overwrote each other's storage path (flaky lifecycle tests).
[Collection("StaticDB")]
public class BattleframeUnlockRegressionTests
{
    [Fact]
    public void InvalidLoadoutId_CannotMutateOwnedLoadoutEquipmentOrVisuals()
    {
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10005) { Player = player };
        var inventory = new CharacterInventory(shard, player, character);
        var config = new LoadoutConfig
        {
            Items = [new LoadoutConfig_Item { SlotIndex = (byte)LoadoutSlotType.Ability1, ItemGUID = 12345 }],
            Visuals = [],
            Perks = []
        };
        var loadout = new Loadout
        {
            FrameLoadoutId = 41,
            ChassisID = 76164,
            LoadoutConfigs = [config]
        };
        inventory.AddLoadout(loadout);

        inventory.EquipItemByGUID(42, LoadoutSlotType.Ability1, 0);
        inventory.EquipVisualBySdbId(42,
            AeroMessages.GSS.Character.LoadoutConfig_Visual.LoadoutVisualType.Palette,
            LoadoutSlotType.Glider, 999);

        Assert.Single(loadout.LoadoutConfigs[0].Items);
        Assert.Empty(loadout.LoadoutConfigs[0].Visuals);
    }

    [Fact]
    public void StarterInventory_DoesNotOwnUnpurchasedAdvancedFrames()
    {
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10002) { Player = player };
        var inventory = new CharacterInventory(shard, player, character);

        inventory.LoadHardcodedInventory();

        Assert.Contains(76164u, inventory.GetLoadoutChassisIds());
        Assert.Contains(75775u, inventory.GetLoadoutChassisIds());
        Assert.DoesNotContain(76335u, inventory.GetLoadoutChassisIds());
        Assert.DoesNotContain(82360u, inventory.GetLoadoutChassisIds());
        Assert.Equal(0, inventory.GetLoadoutIdForChassis(76335));
        Assert.Null(inventory.GetLoadoutReferenceData(HardcodedCharacterData.GetCanonicalLoadoutId(76335)));
    }

    [Fact]
    public void PersistedAdvancedUnlock_RestoresOnlyOwnedLoadout()
    {
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10003) { Player = player };
        var inventory = new CharacterInventory(shard, player, character);
        var record = new CharacterFileRecord
        {
            FrameSdbId = 76164,
            Unlocks = new() { ["battleframe"] = new() { 76335 } }
        };

        inventory.LoadCharacterInventory(record);

        Assert.Contains(76335u, inventory.GetLoadoutChassisIds());
        Assert.DoesNotContain(76336u, inventory.GetLoadoutChassisIds());
    }

    [Fact]
    public void UnknownSavedChassis_WithGear_DoesNotCreateArbitraryBattleframe()
    {
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10006) { Player = player };
        var inventory = new CharacterInventory(shard, player, character);
        var record = new CharacterFileRecord
        {
            FrameSdbId = 999999,
            Gear = [new GearFileRecord { SlotTypeId = (byte)LoadoutSlotType.Ability1, SdbId = 12345 }]
        };

        inventory.LoadCharacterInventory(record);

        Assert.DoesNotContain(999999u, inventory.GetLoadoutChassisIds());
        Assert.Equal(0, inventory.GetLoadoutIdForChassis(999999));
    }

    [Fact]
    public void GrantedBattleframe_PersistsAndRestoresAfterReload()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pin_frame_unlock_{Guid.NewGuid():N}.json");
        var originalPath = LocalCharacterPersistence.CustomStoragePath;
        const ulong characterGuid = 0x1234567800;
        File.WriteAllText(path, JsonSerializer.Serialize(new[]
        {
            new CharacterFileRecord { CharacterGuid = characterGuid, FrameSdbId = 76164 }
        }));

        try
        {
            LocalCharacterPersistence.CustomStoragePath = path;
            Assert.True(LocalCharacterPersistence.SaveCharacterUnlocks(characterGuid, "battleframe", [76335]));
            var reloaded = LocalCharacterPersistence.LoadCharacter(characterGuid);
            Assert.NotNull(reloaded);
            Assert.Contains(76335u, reloaded.Unlocks["battleframe"]);

            using var shard = new FakeShard();
            var player = new TestPlayer(shard);
            var character = new CharacterEntity(shard, 10004) { Player = player };
            var inventory = new CharacterInventory(shard, player, character);
            inventory.LoadCharacterInventory(reloaded);
            Assert.Contains(76335u, inventory.GetLoadoutChassisIds());
        }
        finally
        {
            LocalCharacterPersistence.CustomStoragePath = originalPath;
            File.Delete(path);
        }
    }

    [Fact]
    public void SdbUnlockCommand_GrantsOwnedFrameAndCreatesUsableLoadoutOnce()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10001) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);
        var context = new Context(shard, character);
        var command = new UnlockBattleframesCommand(new UnlockBattleframesCommandDef { Id = 766655, SdbId = 76335 });

        var first = default(CommandResult);
        command.Execute(context, ref first);
        Assert.True(first.Success);
        Assert.True(character.HasUnlock("battleframe", 76335));
        Assert.Contains(76335u, player.Inventory.GetLoadoutChassisIds());
        var loadout = player.Inventory.GetLoadoutReferenceData(HardcodedCharacterData.GetCanonicalLoadoutId(76335));
        Assert.True(loadout.SlottedItemsPvE.TryGetValue(LoadoutSlotType.Ability1, out var skillId) && skillId != 0);

        var second = default(CommandResult);
        command.Execute(context, ref second);
        Assert.True(second.Success);
        Assert.Equal(1, player.Inventory.GetLoadoutChassisIds().Count(id => id == 76335));
    }

    [Fact]
    public void UnsupportedGaragePurchaseAndSlotRequest_DoNotReportSuccess()
    {
        var controller = new AccountsController();
        var purchase = JsonSerializer.Serialize(controller.PurchaseBattleframe("invalid", new PurchaseFrameReq { SdbId = 76335 }));
        var slot = JsonSerializer.Serialize(controller.UnlockSlot("invalid", new UnlockSlotReq { FrameId = "1", SlotId = "2" }));

        Assert.DoesNotContain("\"success\":true", purchase);
        Assert.DoesNotContain("\"success\":true", slot);
    }
}
