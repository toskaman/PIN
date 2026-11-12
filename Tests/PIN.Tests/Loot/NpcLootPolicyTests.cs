using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.StaticDB.Records.dbitems;
using GameServer.Systems.Loot;
using PIN.Tests.TestHelpers;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace PIN.Tests.Loot;

[Collection("StaticDB")]
public sealed class NpcLootPolicyTests : IDisposable
{
    private readonly SdbTableGuard _guard = new();
    private readonly FakeShard _shard = new();
    private readonly EventSink _sink = new();

    public NpcLootPolicyTests()
    {
        _shard.Logger = new LoggerConfiguration().WriteTo.Sink(_sink).CreateLogger();
    }

    public void Dispose()
    {
        _guard.Dispose();
        _shard.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExplicitExtraTableReturningNoItems_DoesNotBecomeCrystite(bool tableExists)
    {
        SDBInterface.SetLootTablesForTesting(tableExists
            ? new Dictionary<uint, LootTable> { [500] = new() { Id = 500, RollMode = 2 } }
            : new Dictionary<uint, LootTable>());
        var npc = new CharacterEntity(_shard, 2002, null);
        npc.ExtraLootTables.Add(500);

        Assert.Empty(new LootService(_shard).RollNpcLoot(npc));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitMonsterTableReturningNoItems_DoesNotBecomeCrystite(bool secondary)
    {
        SDBInterface.SetMonstersForTesting(new Dictionary<uint, Monster>
        {
            [1999] = new() { Id = 1999, LootTableId = secondary ? 0u : 500u, LootTable2Id = secondary ? 500u : 0u },
        });
        SDBInterface.SetLootTablesForTesting(new Dictionary<uint, LootTable>
        {
            [500] = new() { Id = 500, RollMode = 2 },
        });
        var npc = new CharacterEntity(_shard, 2002, null) { TypeId = 1999 };

        Assert.Empty(new LootService(_shard).RollNpcLoot(npc));
    }

    [Fact]
    public void DiagnosticMemoryAndLogVolume_AreBoundedForManyMissingTables()
    {
        SDBInterface.SetLootTablesForTesting(new Dictionary<uint, LootTable>());
        var service = new LootService(_shard);

        for (uint table = 1; table <= 1000; table++)
        {
            Assert.Empty(service.RollLootTable(table));
        }

        Assert.Equal(129, _sink.Events.Count(e => e.Level == LogEventLevel.Warning));
        Assert.Contains("limit", _sink.Events.Last().RenderMessage());
    }

    [Fact]
    public void MissingTable_IsDiagnosedOnceInsteadOfSilentlyReturningEmpty()
    {
        SDBInterface.SetLootTablesForTesting(new Dictionary<uint, LootTable>());
        var service = new LootService(_shard);

        Assert.Empty(service.RollLootTable(500));
        Assert.Empty(service.RollLootTable(500));

        var warning = Assert.Single(_sink.Events.Where(e => e.Level == LogEventLevel.Warning));
        Assert.Contains("500", warning.RenderMessage());
    }

    [Fact]
    public void UnreconstructedRollMode_IsDiagnosedOnceWithoutChangingLegacyPayout()
    {
        SDBInterface.SetLootTablesForTesting(
            new Dictionary<uint, LootTable> { [500] = new() { Id = 500, RollMode = 3 } },
            new Dictionary<ushort, List<LootTableItemDist>>
            {
                [500] = [new() { LootTableId = 500, ItemdropId = 10, Probability = 10000, MinQuantity = 2, MaxQuantity = 2 }],
            });
        var service = new LootService(_shard);

        Assert.Equal((10u, 2u), Assert.Single(service.RollLootTable(500)));
        Assert.Single(service.RollLootTable(500));

        var warning = Assert.Single(_sink.Events.Where(e => e.Level == LogEventLevel.Warning));
        Assert.Contains("RollMode", warning.RenderMessage());
    }

    [Fact]
    public void OversizedTableId_CannotAliasARealTableByTruncatingToUshort()
    {
        SDBInterface.SetLootTablesForTesting(
            new Dictionary<uint, LootTable> { [500] = new() { Id = 500 } },
            new Dictionary<ushort, List<LootTableItemDist>>
            {
                [500] = [new() { LootTableId = 500, ItemdropId = 10, Probability = 10000, MinQuantity = 2, MaxQuantity = 2 }],
            });

        Assert.Empty(new LootService(_shard).RollLootTable(65536 + 500));
    }

    private sealed class EventSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }
}
