using System;
using System.IO;
using System.Linq;
using WebHost.ClientApi.Characters;
using Xunit;

namespace PIN.Tests.Characters;

/// <summary>
/// QA 2026-10-06: a CharactersRepository built while characters.json could not be read used to treat the roster as
/// empty and overwrite the file with the single default "Ares Operative" (every other character lost: seen live
/// twice with two clients). An unreadable file must never be replaced.
/// </summary>
public class CharactersRepositoryNoClobberTests
{
    [Fact]
    public void UnreadableRoster_IsNeverOverwrittenWithDefault()
    {
        var dir = Directory.CreateTempSubdirectory("pin-noclobber-").FullName;
        var path = Path.Combine(dir, "characters.json");
        const string content = "[{\"CharacterGuid\": 1234567890123456000, \"Name\": \"Keep\", \"IsActive\": true}, {not json";
        File.WriteAllText(path, content);
        try
        {
            _ = new CharactersRepository(path);
            Assert.Equal(content, File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LockedRoster_IsNeverOverwrittenWithDefault()
    {
        var dir = Directory.CreateTempSubdirectory("pin-noclobber-").FullName;
        var path = Path.Combine(dir, "characters.json");
        const string content = "[]";
        File.WriteAllText(path, content);
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                _ = new CharactersRepository(path);
            }

            Assert.Equal(content, File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
    [Fact]
    public void GameServerDurabilityNumber_IsReadAndKeptAsNumber()
    {
        var dir = Directory.CreateTempSubdirectory("pin-durability-").FullName;
        var path = Path.Combine(dir, "characters.json");
        File.WriteAllText(path, "[{\"CharacterGuid\": 1234567890123456000, \"Name\": \"Keep\", \"IsActive\": true, " +
            "\"BagItems\": [{\"ItemId\": 5, \"ItemSdbId\": 127874, \"Durability\": 750}]}, " +
            "{\"CharacterGuid\": 2234567890123456000, \"Name\": \"Second\", \"IsActive\": true}]");
        try
        {
            var repo = new CharactersRepository(path);
            var names = repo.GetPlayerCharacters().Characters.Select(c => c.Name).ToList();
            Assert.Contains("Keep", names);
            Assert.Contains("Second", names);
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("Ares Operative", text);
            Assert.Contains("750", text);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
