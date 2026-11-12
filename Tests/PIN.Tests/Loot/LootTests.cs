using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.AreaVisualData.Event;
using AeroMessages.GSS.AreaVisualData.View;
using AeroMessages.GSS.Character.Command;
using GameServer;
using GameServer.Controllers.Character;
using GameServer.Entities;
using GameServer.Entities.AreaVisualData;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Other;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.EntityManager;
using GameServer.Systems.Loot;
using GameServer.Systems.NpcDeath;
using GameServer.Systems.SystemEvents;
using PIN.Tests.TestHelpers;
using Serilog;
using Xunit;

namespace PIN.Tests.Loot;

[Collection("StaticDB")]
public class LootTests : IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly TestNetworkClient _client;
    private readonly BaseController _controller;

    public LootTests()
    {
        _shard = new FakeShard();
        _shard.EntityMan = new EntityManager(_shard);
        _shard.Loot = new LootService(_shard);
        _player = new TestPlayer();
        _client = new TestNetworkClient(_shard);
        _controller = new BaseController();
        _controller.Init(_client, _player, _shard, new LoggerConfiguration().CreateLogger());

        // Attach player character entity
        var character = new CharacterEntity(_shard, 1001, null)
        {
            Player = _player
        };
        character.SetPosition(new Vector3(100, 100, 10));
        _player.CharacterEntity = character;
        _player.Inventory = new GameServer.Data.CharacterInventory(_shard, _client, character)
        {
            EnablePartialUpdates = true
        };
        _shard.Entities[character.EntityId] = character;
    }

    public void Dispose()
    {
        SDBInterface.SetLootTablesForTesting(new Dictionary<uint, LootTable>());
        _sdbGuard.Dispose(); // restore the real tables (pass 9)
    }

    [Fact]
    public void RollNpcLoot_AppliesLevelRangeToKilledMonsterLevel()
    {
        Assert.True(PIN.Tests.Audit.AuditSdb.Available);
        _ = PIN.Tests.Audit.AuditSdb.Raw;
        SDBInterface.SetMonstersForTesting(new Dictionary<uint, Monster>
        {
            [700] = new Monster { Id = 700, LootTableId = 500 }
        });
        SDBInterface.SetLootTablesForTesting(
            new Dictionary<uint, LootTable> { [500] = new LootTable { Id = 500, RollMode = 2 } },
            new Dictionary<ushort, List<LootTableItemDist>>
            {
                [500] =
                [
                    new LootTableItemDist { LootTableId = 500, ItemdropId = 101, Probability = 10000, MinQuantity = 1, MaxQuantity = 1, LevelRange = 10003 },
                    new LootTableItemDist { LootTableId = 500, ItemdropId = 102, Probability = 10000, MinQuantity = 1, MaxQuantity = 1, LevelRange = 10004 }
                ]
            });

        var npc = new CharacterEntity(_shard, 2003, null) { TypeId = 700 };
        npc.SetLevel(15);

        var drops = _shard.Loot.RollNpcLoot(npc);

        var drop = Assert.Single(drops);
        Assert.Equal(102u, drop.SdbId);
        Assert.Equal(1u, drop.Quantity);
    }

    [Fact]
    public void RollNpcLoot_AppliesLevelRangeToNestedSubTables()
    {
        Assert.True(PIN.Tests.Audit.AuditSdb.Available);
        _ = PIN.Tests.Audit.AuditSdb.Raw;
        SDBInterface.SetMonstersForTesting(new Dictionary<uint, Monster>
        {
            [700] = new Monster { Id = 700, LootTableId = 500 }
        });
        SDBInterface.SetLootTablesForTesting(
            new Dictionary<uint, LootTable>
            {
                [500] = new LootTable { Id = 500, RollMode = 2 },
                [501] = new LootTable { Id = 501, RollMode = 2 },
                [601] = new LootTable { Id = 601, RollMode = 2 },
                [602] = new LootTable { Id = 602, RollMode = 2 }
            },
            new Dictionary<ushort, List<LootTableItemDist>>
            {
                [601] = [new LootTableItemDist { LootTableId = 601, ItemdropId = 103, Probability = 10000, MinQuantity = 1, MaxQuantity = 1 }],
                [602] = [new LootTableItemDist { LootTableId = 602, ItemdropId = 104, Probability = 10000, MinQuantity = 1, MaxQuantity = 1 }]
            },
            new Dictionary<ushort, List<LootTableSubTableDist>>
            {
                [500] =
                [
                    new LootTableSubTableDist { LootTableId = 500, SubtableId = 601, Probability = 10000, LevelRange = 10003 },
                    new LootTableSubTableDist { LootTableId = 500, SubtableId = 602, Probability = 10000, LevelRange = 10004 }
                ]
            });

        var npc = new CharacterEntity(_shard, 2004, null) { TypeId = 700 };
        npc.SetLevel(15);

        var drops = _shard.Loot.RollNpcLoot(npc);

        var drop = Assert.Single(drops);
        Assert.Equal(104u, drop.SdbId);
        Assert.Equal(1u, drop.Quantity);
    }

    [Fact]
    public void RollLootTable_WithItemDist_ReturnsConfiguredItems()
    {
        var lootTables = new Dictionary<uint, LootTable>
        {
            { 500, new LootTable { Id = 500, Name = "TestLoot" } }
        };

        var itemDists = new Dictionary<ushort, List<LootTableItemDist>>
        {
            {
                500,
                [
                    new LootTableItemDist
                    {
                        LootTableId = 500,
                        ItemdropId = 12345,
                        Probability = 10000,
                        MinQuantity = 2,
                        MaxQuantity = 2
                    }
                ]
            }
        };

        SDBInterface.SetLootTablesForTesting(lootTables, itemDists);

        var drops = _shard.Loot.RollLootTable(500);

        Assert.Single(drops);
        Assert.Equal(12345u, drops[0].SdbId);
        Assert.Equal(2u, drops[0].Quantity);
    }

    [Fact]
    public void RollLootTable_WithNestedSubTables_ResolvesRecursively()
    {
        var lootTables = new Dictionary<uint, LootTable>
        {
            { 600, new LootTable { Id = 600, Name = "ParentTable" } },
            { 601, new LootTable { Id = 601, Name = "ChildTable" } }
        };

        var subDists = new Dictionary<ushort, List<LootTableSubTableDist>>
        {
            {
                600,
                [
                    new LootTableSubTableDist
                    {
                        LootTableId = 600,
                        SubtableId = 601,
                        Probability = 10000
                    }
                ]
            }
        };

        var itemDists = new Dictionary<ushort, List<LootTableItemDist>>
        {
            {
                601,
                [
                    new LootTableItemDist
                    {
                        LootTableId = 601,
                        ItemdropId = 9999,
                        Probability = 10000,
                        MinQuantity = 5,
                        MaxQuantity = 5
                    }
                ]
            }
        };

        SDBInterface.SetLootTablesForTesting(lootTables, itemDists, subDists);

        var drops = _shard.Loot.RollLootTable(600);

        Assert.Single(drops);
        Assert.Equal(9999u, drops[0].SdbId);
        Assert.Equal(5u, drops[0].Quantity);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(8, true)]
    [InlineData(9, false)]
    public void RollLootTable_RespectsMaximumDepth(int depth, bool shouldResolve)
    {
        const int firstTableId = 600;
        int lastTableId = firstTableId + depth;
        var lootTables = Enumerable.Range(firstTableId, depth + 1)
            .Select(id => (uint)id)
            .ToDictionary(id => id, id => new LootTable { Id = id, Name = $"Depth{id}" });
        var subDists = Enumerable.Range(firstTableId, depth)
            .ToDictionary(
                id => (ushort)id,
                id => new List<LootTableSubTableDist>
                {
                    new()
                    {
                        LootTableId = (ushort)id,
                        SubtableId = (ushort)(id + 1),
                        Probability = 10000
                    }
                });
        var itemDists = new Dictionary<ushort, List<LootTableItemDist>>
        {
            [(ushort)lastTableId] =
            [
                new LootTableItemDist
                {
                    LootTableId = (ushort)lastTableId,
                    ItemdropId = 42000,
                    Probability = 10000,
                    MinQuantity = 1,
                    MaxQuantity = 1
                }
            ]
        };

        SDBInterface.SetLootTablesForTesting(lootTables, itemDists, subDists);

        var drops = _shard.Loot.RollLootTable(firstTableId);

        if (shouldResolve)
        {
            var drop = Assert.Single(drops);
            Assert.Equal(42000u, drop.SdbId);
            Assert.Equal(1u, drop.Quantity);
        }
        else
        {
            Assert.Empty(drops);
        }
    }

    [Fact]
    public void RollNpcLoot_WhenNoTablesDefined_YieldsGuaranteedCrystite()
    {
        var npc = new CharacterEntity(_shard, 2002, null);
        npc.SetPosition(new Vector3(50, 50, 0));

        var drops = _shard.Loot.RollNpcLoot(npc);

        Assert.NotEmpty(drops);
        Assert.Contains(drops, d => d.SdbId == LootService.CrystiteSdbId && d.Quantity >= 15 && d.Quantity <= 50);
    }

    [Fact]
    public void CharacterInventory_AddItemOrResource_AwardsCorrectInventoryType()
    {
        // Add Crystite currency (ID 10)
        _player.Inventory.AddItemOrResource(10, 50);
        Assert.Equal(50u, _player.Inventory.GetResourceQuantity(10));

        // Add equipment item (e.g. ID 77777)
        _player.Inventory.AddItemOrResource(77777, 1);
        Assert.True(_player.Inventory.HasItem(77777));
    }

    [Fact]
    public void AreaVisualDataEntity_LootSlots_AddRetrieveAndClearCorrectly()
    {
        var avd = _shard.EntityMan.SpawnAreaVisualData(new Vector3(10, 20, 30), new ScopingComponent { Range = 50 });

        var slotIdx = avd.AddLootObject(new LootObjectData
        {
            Time = 1234,
            Position = new Vector3(10, 20, 30),
            LootSdbId = 10,
            Quantity = 25,
            Unk7 = new uint[2]
        });

        Assert.NotEqual(AreaVisualDataEntity.InvalidIndex, slotIdx);

        var lootOpt = avd.GetLootObject(slotIdx);
        Assert.NotNull(lootOpt);
        Assert.Equal(10u, lootOpt.Value.LootSdbId);
        Assert.Equal((byte)25, lootOpt.Value.Quantity);

        var allLoot = avd.GetAllLootObjects();
        Assert.Single(allLoot);

        avd.ClearLootObject(slotIdx);
        Assert.Null(avd.GetLootObject(slotIdx));
        Assert.False(avd.HasActiveViews());
    }

    [Fact]
    public void CollectLoot_ValidCommand_AwardsLootAndDespawnsPickup()
    {
        var dropPos = new Vector3(100, 100, 10);
        var avd = _shard.EntityMan.SpawnLoot(dropPos, 10, 30);
        var avdId = avd.EntityId;
        _shard.Entities[avdId] = avd;

        var collectCmd = new CollectLoot
        {
            LootObjectView = new EntityId { Backing = avdId, ControllerId = Controller.AreaVisualData },
            LootObjectIndex = 0,
            ItemSdbId = 10
        };

        var buffer = new byte[100];
        var size = collectCmd.Pack(buffer.AsSpan());
        var packet = new GamePacket(default, buffer.AsMemory(0, size));

        _controller.CollectLoot(_client, _player, _player.EntityId, packet);

        // Player received 30 Crystite
        Assert.Equal(30u, _player.Inventory.GetResourceQuantity(10));

        // AreaVisualData entity was despawned because slot was cleared and empty
        Assert.False(_shard.Entities.ContainsKey(avdId));

        // LootObjectCollected packet was sent to client
        Assert.Contains(_client.SequencedMessages, msg => msg.Length > 0);
    }

    [Fact]
    public void CollectLoot_WhenOutOfRange_RejectsAndKeepsPickup()
    {
        // Place loot far away (200m)
        var dropPos = new Vector3(300, 300, 10);
        var avd = _shard.EntityMan.SpawnLoot(dropPos, 10, 30);
        var avdId = avd.EntityId;
        _shard.Entities[avdId] = avd;

        var collectCmd = new CollectLoot
        {
            LootObjectView = new EntityId { Backing = avdId, ControllerId = Controller.AreaVisualData },
            LootObjectIndex = 0,
            ItemSdbId = 10
        };

        var buffer = new byte[100];
        var size = collectCmd.Pack(buffer.AsSpan());
        var packet = new GamePacket(default, buffer.AsMemory(0, size));

        _controller.CollectLoot(_client, _player, _player.EntityId, packet);

        // Player should NOT have received the Crystite
        Assert.Equal(0u, _player.Inventory.GetResourceQuantity(10));

        // AreaVisualData entity still exists
        Assert.True(_shard.Entities.ContainsKey(avdId));
    }

    [Fact]
    public void NpcDeathService_OnCharacterDied_DropsLootForNpc()
    {
        var deathService = new NpcDeathService(_shard, _shard.EventBus, new StandardNpcDeathRules());

        var npc = new CharacterEntity(_shard, 3003, null);
        npc.SetPosition(new Vector3(40, 40, 5));
        _shard.Entities[npc.EntityId] = npc;

        // Trigger NPC death event
        _shard.EventBus.Publish(new CharacterDiedEvent { Target = npc });

        // Verify a new AreaVisualDataEntity with loot was spawned into shard entities
        var spawnedAvd = _shard.Entities.Values.OfType<AreaVisualDataEntity>().FirstOrDefault(e => e.IsLootObjectActive);
        Assert.NotNull(spawnedAvd);
        Assert.NotEmpty(spawnedAvd.GetAllLootObjects());
    }

    [Fact]
    public void AddLootTableCommand_AddsExtraLootTableToTarget()
    {
        var npc = new CharacterEntity(_shard, 4004, null);
        var context = new Context(_shard, npc);
        context.Targets.Push(npc);

        var cmd = new AddLootTableCommand(new AddLootTableCommandDef { Id = 8888 });
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.Contains(8888u, npc.ExtraLootTables);
    }
}
