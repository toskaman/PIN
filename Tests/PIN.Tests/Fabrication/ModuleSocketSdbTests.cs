using System;
using System.Linq;
using AeroMessages.GSS.Character.Command;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.Systems.Fabrication;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Fabrication;

[Collection("StaticDB")]
public sealed class ModuleSocketSdbTests(ITestOutputHelper output)
{
    [Fact]
    public void InstalledSdb_DefinedSlotAndCompatibleModuleCanBeSocketedButUndefinedIndexCannot()
    {
        Assert.True(AuditSdb.Available, "Installed prod-1962 SDB is required for this integration check.");
        using var guard = new SdbTableGuard();
        var tables = SDBInterface.GetItemModuleTablesForTesting();
        Assert.NotEmpty(tables.Slots);
        Assert.NotEmpty(tables.Modules);
        var target = tables.Slots.First(p => p.Value.Count > 0 && p.Value.All(s => s.SlotIndex < byte.MaxValue));
        var slot = target.Value[0];
        var shard = new FakeShard();
        var player = new TestPlayer(shard) { PlayerId = 2106 };
        var character = new CharacterEntity(shard, player.PlayerId, null) { Player = player };
        player.CharacterEntity = character;
        var inventory = new CharacterInventory(shard, player, character) { EnablePartialUpdates = false };
        player.Inventory = inventory;
        var guid = inventory.CreateItem(target.Key);
        inventory.UpdateItemModules(guid, new uint[target.Value.Max(s => s.SlotIndex) + 1]);
        var module = tables.Modules.Values.First(m => !inventory.HasItem(m.Id) &&
            ModuleSocketService.CanSocketModule(m.Id, slot.SlotColor));
        inventory.AddItemOrResource(module.Id, 1);
        var accepted = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = slot.SlotIndex, SdbId = module.Id }]
        });
        Assert.Equal(1, accepted.Unk2);
        Assert.True(inventory.TryGetItem(guid, out var item));
        Assert.Equal(module.Id, item.Modules[slot.SlotIndex]);
        Assert.False(inventory.HasItem(module.Id));
        var modulesBefore = item.Modules.ToArray();
        var rejected = ModuleSocketService.ProcessSlotModuleRequest(player, new SlotModuleRequest
        {
            ItemGUID = guid,
            Modules = [new() { SlotIdx = byte.MaxValue, SdbId = 0 }]
        });
        Assert.Equal(0, rejected.Unk2);
        Assert.True(inventory.TryGetItem(guid, out item));
        Assert.Equal(modulesBefore, item.Modules);
        output.WriteLine("prod-1962 slots={0}, moduleTypes={1}, modules={2}; target={3}, slot={4}, color={5}, module={6}",
            tables.Slots.Sum(p => p.Value.Count), tables.Types.Count, tables.Modules.Count,
            target.Key, slot.SlotIndex, slot.SlotColor, module.Id);
    }
}
