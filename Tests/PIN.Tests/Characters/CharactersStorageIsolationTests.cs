using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Characters;

[Collection("StaticDB")]
public class CharactersStorageIsolationTests
{
    [Fact]
    public void IndependentStorageFilesDoNotShareCachedCharacters()
    {
        string directory = Path.Combine(Path.GetTempPath(), "pin_storage_isolation_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string firstPath = Path.Combine(directory, "first.json");
            string secondPath = Path.Combine(directory, "second.json");
            var first = new CharactersRepository(firstPath);
            var ownerA = first.CreateCharacter(new CharacterCreate { Name = "StorageOwnerA", StartClassId = 76164 });
            var second = new CharactersRepository(secondPath);
            var ownerB = second.CreateCharacter(new CharacterCreate { Name = "StorageOwnerB", StartClassId = 76164 });
            var storedA = JsonSerializer.Deserialize<Character[]>(File.ReadAllText(firstPath))!;
            var storedB = JsonSerializer.Deserialize<Character[]>(File.ReadAllText(secondPath))!;
            Assert.Contains(storedA, c => c.CharacterGuid == ownerA.CharacterGuid);
            Assert.DoesNotContain(storedB, c => c.CharacterGuid == ownerA.CharacterGuid);
            Assert.DoesNotContain(first.GetPlayerCharacters().Characters, c => c.CharacterGuid == ownerB.CharacterGuid);
            File.SetLastWriteTimeUtc(secondPath, DateTime.UtcNow.AddDays(-1));
            var older = new CharactersRepository(secondPath);
            Assert.Contains(older.GetPlayerCharacters().Characters, c => c.CharacterGuid == ownerB.CharacterGuid);
            Assert.DoesNotContain(older.GetPlayerCharacters().Characters, c => c.CharacterGuid == ownerA.CharacterGuid);

            // Separate instances using the same file still merge persisted rows.
            var peer = new CharactersRepository(firstPath);
            var ownerC = peer.CreateCharacter(new CharacterCreate { Name = "StorageOwnerC", StartClassId = 76164 });
            first.CreateCharacter(new CharacterCreate { Name = "StorageOwnerD", StartClassId = 76164 });
            var merged = JsonSerializer.Deserialize<Character[]>(File.ReadAllText(firstPath))!;
            Assert.Contains(merged, c => c.CharacterGuid == ownerA.CharacterGuid);
            Assert.Contains(merged, c => c.CharacterGuid == ownerC.CharacterGuid);
            Assert.Contains(peer.GetPlayerCharacters().Characters, c => c.Name == "StorageOwnerD");
            var ownerE = first.CreateCharacter(new CharacterCreate { Name = "StorageOwnerE", StartClassId = 76164 });
            Assert.False(peer.IsNameAvailable("StorageOwnerE"));
            Assert.True(peer.SetAccount(ownerA.CharacterGuid, "storage-owner-a"));
            Assert.Contains(peer.GetPlayerCharacters().Characters, c => c.CharacterGuid == ownerE.CharacterGuid);
            var toDelete = first.CreateCharacter(new CharacterCreate { Name = "StoragePeerDeletion", StartClassId = 76164 });
            Assert.True(peer.DeleteCharacter(toDelete.CharacterGuid));
            Assert.DoesNotContain(first.GetPlayerCharacters().Characters, c => c.CharacterGuid == toDelete.CharacterGuid);
        }
        finally
        {
            foreach (string file in Directory.EnumerateFiles(directory))
            {
                File.Delete(file);
            }
            Directory.Delete(directory);
        }
    }

    [Fact]
    public void MissingStoredColorPreservesCharacterAndValidPaletteValues()
    {
        string path = Path.Combine(Path.GetTempPath(), "pin_color_migration_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var repo = new CharactersRepository(path);
            var created = repo.CreateCharacter(new CharacterCreate { Name = "PaletteOwner", Gender = "female", StartClassId = 75775 });
            created.AccountUid = "storage-owner-account";
            created.EliteRank = 2;
            created.Visuals.EyeColor.Value.Color = 4294967295;
            var json = JsonSerializer.Serialize(new[] { created }).Replace("\"Color\":1211031763", "\"Color\":null");
            File.WriteAllText(path, json);
            var reloaded = new CharactersRepository(path);
            Assert.True(reloaded.SetAccount(created.CharacterGuid, created.AccountUid));
            var loaded = reloaded.GetCharacter(created.CharacterGuid);
            Assert.Equal(created.CharacterGuid, loaded.CharacterGuid);
            Assert.Equal("PaletteOwner", loaded.Name);
            Assert.Equal("female", loaded.CurrentGender);
            Assert.Equal(created.AccountUid, loaded.AccountUid);
            Assert.Equal(2, loaded.EliteRank);
            Assert.Equal(4294967295L, loaded.Visuals.EyeColor.Value.Color);
            Assert.Equal(1211031763L, loaded.Visuals.HeadAccessories.First().Value.Color);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}

