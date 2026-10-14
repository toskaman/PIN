using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Aptitude;

[Collection("StaticDB")]
public sealed class AccordSkillProgressionTests(ITestOutputHelper output)
{
    [Fact]
    public void RetailSdb_AccordAbilitySlotsHaveLevelAndCertificateRequirements()
    {
        Assert.True(AuditSdb.Available);
        var rows = AuditSdb.Load<LoadoutSlot>("dbitems::LoadoutSlot");
        var expected = new (uint Slot, uint Cert, byte Level)[]
        {
            (7, 756, 3), (8, 757, 6), (9, 758, 9), (6, 759, 10)
        };
        foreach (var requirement in expected)
        {
            var row = Assert.Single(rows, row => row.Id == requirement.Slot);
            Assert.Equal(requirement.Cert, row.CertRequirement);
            Assert.Equal(requirement.Level, row.LevelRequirement);
            output.WriteLine($"slot={requirement.Slot} cert={requirement.Cert} level={requirement.Level}");
        }
    }

    [Theory]
    [InlineData(76164u, 0, 3)]
    [InlineData(75772u, 1, 6)]
    [InlineData(75774u, 2, 9)]
    [InlineData(75775u, 3, 10)]
    [InlineData(75773u, 3, 10)]
    public void AccordAbilityUse_RejectsBelowRetailSlotLevel(uint chassis, byte abilitySlot, uint requiredLevel)
    {
        using var shard = new FakeShard();
        var character = new CharacterEntity(shard, 0x7711)
        {
            CurrentLoadout = new CharacterLoadout { ChassisID = chassis }
        };
        character.SetLevel(requiredLevel - 1);
        Assert.False(AccordSkillSlotGate.CanActivate(character, abilitySlot));
        character.SetLevel(requiredLevel);
        Assert.True(AccordSkillSlotGate.CanActivate(character, abilitySlot));
    }

    [Fact]
    public void AdvancedFrame_UsesSeparateProgressionRules()
    {
        using var shard = new FakeShard();
        var character = new CharacterEntity(shard, 0x7712)
        {
            CurrentLoadout = new CharacterLoadout { ChassisID = 76133 }
        };
        Assert.True(AccordSkillSlotGate.CanActivate(character, 3));
    }

    [Fact]
    public void AccordLockedSlot_CannotEquipItemUntilMinimumLevel()
    {
        _ = AuditSdb.Raw;
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 0x7713) { Player = player };
        player.CharacterEntity = character;
        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        inventory.LoadHardcodedInventory();
        var loadoutId = inventory.GetLoadoutIdForChassis(76164);
        character.CurrentLoadout = new CharacterLoadout(inventory.GetLoadoutReferenceData(loadoutId));
        var guid = inventory.CreateItem(88341); // Accord Assault A2 SDB default.

        inventory.EquipItemByGUID(loadoutId, LoadoutSlotType.Ability2, guid);
        Assert.Equal(0u, inventory.GetLoadoutReferenceData(loadoutId).SlottedItemsPvE.GetValueOrDefault(LoadoutSlotType.Ability2));

        character.SetLevel(6);
        inventory.EquipItemByGUID(loadoutId, LoadoutSlotType.Ability2, guid);
        Assert.Equal(88341u, inventory.GetLoadoutReferenceData(loadoutId).SlottedItemsPvE.GetValueOrDefault(LoadoutSlotType.Ability2));
    }
}
