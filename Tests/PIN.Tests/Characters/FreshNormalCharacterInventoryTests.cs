using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameServer.Data;
using GameServer.Entities.Character;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Characters;

/// <summary>Fresh normal accounts must not enter the legacy QA-bag migration pathway.</summary>
[Collection("StaticDB")]
public sealed class FreshNormalCharacterInventoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "pin-fresh-normal-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly SdbTableGuard _guard = new();

    public FreshNormalCharacterInventoryTests()
    {
        Assert.True(AuditSdb.Available, "Real prod-1962 data is required for this fresh-player inventory check.");
        _ = AuditSdb.Raw;
        File.WriteAllText(_path, "[]");
    }

    public void Dispose()
    {
        _guard.Dispose();
        File.Delete(_path);
    }

    [Fact]
    public void FreshWebCharacterStoresAnAuthoritativeStarterInventoryMarker()
    {
        var repository = new CharactersRepository(_path);
        var character = repository.CreateCharacter(new CharacterCreate { Name = "FreshNormal", Gender = "male", StartClassId = 76331 });
        Assert.False(character.IsDev);
        Assert.Equal(1, character.CurrentLevel);
        using var document = JsonDocument.Parse(File.ReadAllText(_path));
        var row = Assert.Single(document.RootElement.EnumerateArray().Where(row => row.GetProperty("CharacterGuid").GetUInt64() == character.CharacterGuid));
        Assert.True(row.TryGetProperty("InventorySchema", out var schema), "New normal characters need an authoritative inventory marker before their first game login.");
        Assert.Equal(1, schema.GetInt32());
    }

    [Fact]
    public void FreshWebCharacterFirstGameLoadDoesNotInjectLegacyFallbackBag()
    {
        var repository = new CharactersRepository(_path);
        var created = repository.CreateCharacter(new CharacterCreate { Name = "FreshGameLoad", Gender = "male", StartClassId = 76331 });
        var record = Assert.Single(JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(_path))!.Where(row => row.CharacterGuid == created.CharacterGuid));
        using var actualShard = new FakeShard();
        var actual = Load(actualShard, record);
        record.InventorySchema = 1;
        using var expectedShard = new FakeShard();
        var expected = Load(expectedShard, record);
        Assert.Equal(expected.CreateSnapshot().BagItems.Select(i => i.ItemSdbId).OrderBy(i => i),
            actual.CreateSnapshot().BagItems.Select(i => i.ItemSdbId).OrderBy(i => i));
    }

    [Fact]
    public void ExistingLegacyRecordsRemainLegacyWhenWebStoreRewritesThem()
    {
        File.WriteAllText(_path, "[{\"CharacterGuid\":61024,\"Name\":\"LegacyPilot\",\"IsActive\":true,\"FrameSdbId\":76331}]");
        var repository = new CharactersRepository(_path);
        Assert.True(repository.SaveCharacterSession(61024, 1, 0, 0, 0, 448, 0, 0));
        var record = Assert.Single(JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(_path))!);
        Assert.Equal(0, record.InventorySchema);
    }

    [Fact]
    public void ExistingFullSnapshotMarkerSurvivesWebStoreRewrite()
    {
        File.WriteAllText(_path, "[{\"CharacterGuid\":61024,\"Name\":\"SavedPilot\",\"IsActive\":true,\"FrameSdbId\":76331,\"InventorySchema\":1,\"LoadoutGear\":{}}]");
        var repository = new CharactersRepository(_path);
        Assert.True(repository.SaveCharacterSession(61024, 1, 0, 0, 0, 448, 0, 0));
        var record = Assert.Single(JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(_path))!);
        Assert.Equal(1, record.InventorySchema);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void EmptyAuthoritativeInventoryStaysEmptyOnWebReadAndRewrite(int schema, bool shouldStayEmpty)
    {
        File.WriteAllText(_path, "[{\"CharacterGuid\":61024,\"Name\":\"EmptyPilot\",\"IsActive\":true,\"FrameSdbId\":76331,\"Crystite\":0,\"InventorySchema\":" + schema + ",\"BagItems\":[],\"Resources\":[],\"Gear\":[]}]");
        var repository = new CharactersRepository(_path);
        var bag = repository.GetBag(61024);
        Assert.Equal(shouldStayEmpty, !bag.Items.Cast<object>().Any());
        Assert.Equal(shouldStayEmpty, !bag.Resources.Cast<object>().Any());
        Assert.Equal(shouldStayEmpty, !repository.GetGearItems(61024).Any());
        Assert.True(repository.SaveCharacterSession(61024, 1, 0, 0, 0, 448, 0, 0));
        var record = Assert.Single(JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(_path))!);
        Assert.Equal(shouldStayEmpty, record.BagItems.Count == 0);
        Assert.Equal(shouldStayEmpty, record.Resources.Count == 0);
        Assert.Equal(shouldStayEmpty, record.Gear.Count == 0);
    }

    private static CharacterInventory Load(FakeShard shard, CharacterFileRecord record)
    {
        var player = new TestPlayer(shard) { CharacterId = record.CharacterGuid };
        var character = new CharacterEntity(shard, record.CharacterGuid) { Player = player };
        player.CharacterEntity = character;
        var inventory = new CharacterInventory(shard, player, character);
        player.Inventory = inventory;
        inventory.LoadCharacterInventory(record);
        return inventory;
    }
}
