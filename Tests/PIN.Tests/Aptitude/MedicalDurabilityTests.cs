using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Requirement;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

/// <summary>Prod-1962 medical system activation requires durability above zero in slot 123.</summary>
[Collection("StaticDB")]
public sealed class MedicalDurabilityTests
{
    [Fact]
    public void MedicalSystemActivation_RequiresEquippedUnbrokenItem()
    {
        Assert.True(AuditSdb.Available);
        _ = AuditSdb.Raw;
        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 0x7701) { Player = player };
        player.CharacterEntity = character;
        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        Assert.True(inventory.EnsureBattleframeLoadout(76331)); // Mammoth carries retail medical system 129056.

        int loadoutId = inventory.GetLoadoutIdForChassis(76331);
        character.CurrentLoadout = new CharacterLoadout(inventory.GetLoadoutReferenceData(loadoutId));
        ulong medicalGuid = inventory.CreateSnapshot().LoadoutGear["76331"]
            .Single(item => item.ConfigIndex == 0 && item.SlotTypeId == (byte)LoadoutSlotType.GearMedicalSystem).ItemGuid;
        var command = new RequireItemDurabilityCommand(new RequireItemDurabilityCommandDef
        {
            Id = 1255467,
            SlotType = (byte)LoadoutSlotType.GearMedicalSystem,
            DurabilityAmount = 0,
            GreaterThan = 1,
        });
        var context = new Context(shard, character);

        inventory.SetItemDurability(medicalGuid, 0);
        var broken = new CommandResult();
        command.Execute(context, ref broken);
        Assert.False(broken.Success);

        inventory.SetItemDurability(medicalGuid, 1);
        var usable = new CommandResult();
        command.Execute(context, ref usable);
        Assert.True(usable.Success);

        inventory.EquipItemByGUID(loadoutId, LoadoutSlotType.GearMedicalSystem, 0);
        var absent = new CommandResult();
        command.Execute(context, ref absent);
        Assert.False(absent.Success);
    }
}
