using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using Shared.Common;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Characters;

/// <summary>Release gate 2026-09-28: characters.json writers in different processes no longer overwrite each other.</summary>
[Collection("CharactersFile")]
public sealed class CrossProcessCharacterFileTests
{
    [Fact]
    public void NamedLock_IsExclusiveAcrossThreads_AndReleased()
    {
        var name = "PIN_test_" + Guid.NewGuid().ToString("N");
        var previous = CrossProcessFileLock.Timeout;
        CrossProcessFileLock.Timeout = TimeSpan.FromMilliseconds(200);
        try
        {
            using var first = CrossProcessFileLock.Acquire(name);
            Assert.True(first.Acquired);

            bool secondAcquired = true;
            var t = new Thread(() =>
            {
                using var second = CrossProcessFileLock.Acquire(name);
                secondAcquired = second.Acquired;
            });
            t.Start();
            t.Join();
            Assert.False(secondAcquired);
        }
        finally
        {
            CrossProcessFileLock.Timeout = previous;
        }

        using var again = CrossProcessFileLock.Acquire(name);
        Assert.True(again.Acquired);
    }

    [Fact]
    public void WebWrite_KeepsChangesAnotherProcessMadeToOtherCharacters()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PIN_chars_{Guid.NewGuid():N}.json");
        try
        {
            var repo = new CharactersRepository(path);
            var a = repo.CreateCharacter(new CharacterCreate { Name = $"A_{Guid.NewGuid():N}", Gender = "male", StartClassId = 76164 });
            var b = repo.CreateCharacter(new CharacterCreate { Name = $"B_{Guid.NewGuid():N}", Gender = "male", StartClassId = 76164 });

            // "Game server" rewrites B's Crystite directly in the file (another process, including unknown fields).
            Thread.Sleep(20);
            var root = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
            var nodeB = root.First(n => (ulong)n!["CharacterGuid"]! == b.CharacterGuid)!;
            nodeB["Crystite"] = 777;
            nodeB["InventorySchema"] = 1;
            File.WriteAllText(path, root.ToJsonString());
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));

            // Web host changes A.
            Assert.True(repo.UpdateCurrencies(a.CharacterGuid, 1234, 5));

            var after = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
            var savedB = after.First(n => (ulong)n!["CharacterGuid"]! == b.CharacterGuid)!;
            var savedA = after.First(n => (ulong)n!["CharacterGuid"]! == a.CharacterGuid)!;
            Assert.Equal(777, (int)savedB["Crystite"]!);
            Assert.Equal(1, (int)savedB["InventorySchema"]!);
            Assert.Equal(1234, (int)savedA["Crystite"]!);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
