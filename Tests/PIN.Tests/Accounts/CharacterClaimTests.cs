using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Accounts;

[Collection("CharactersFile")]
public class CharacterClaimTests
{
    [Fact]
    public void GameplaySave_WithEqualFileTimestamp_KeepsOwnerClaimedOnDisk()
    {
        var path = Path.Combine(Path.GetTempPath(), "pin-claim-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var repo = new CharactersRepository(path);
            var character = repo.CreateCharacter(new CharacterCreate { Name = "Save" + Guid.NewGuid().ToString("N"), Gender = "male", StartClassId = 76331 });
            var timestamp = File.GetLastWriteTimeUtc(path);
            var disk = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
            disk.First(n => (ulong)n!["CharacterGuid"]! == character.CharacterGuid)!["AccountUid"] = "owner-on-disk";
            File.WriteAllText(path, disk.ToJsonString());
            File.SetLastWriteTimeUtc(path, timestamp);
            Assert.True(repo.UpdateCurrencies(character.CharacterGuid, 1234, 5));
            var saved = JsonNode.Parse(File.ReadAllText(path))!.AsArray().First(n => (ulong)n!["CharacterGuid"]! == character.CharacterGuid)!;
            Assert.Equal("owner-on-disk", (string?)saved["AccountUid"]);
            Assert.Equal(1234, (int)saved["Crystite"]!);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task Claim_IsExclusive_RejectsReassignment_AndPreservesDiskFields()
    {
        var path = Path.Combine(Path.GetTempPath(), "pin-claim-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var repo = new CharactersRepository(path);
            var character = repo.CreateCharacter(new CharacterCreate { Name = "Claim" + Guid.NewGuid().ToString("N"), Gender = "male", StartClassId = 76331 });
            var disk = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
            disk.First(n => (ulong)n!["CharacterGuid"]! == character.CharacterGuid)!["UnknownFutureField"] = 123;
            File.WriteAllText(path, disk.ToJsonString());
            var winners = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() => (Uid: "owner-" + i, Won: repo.SetAccount(character.CharacterGuid, "owner-" + i)))));
            var winner = Assert.Single(winners.Where(w => w.Won));
            Assert.True(repo.SetAccount(character.CharacterGuid | 42ul, winner.Uid));
            Assert.False(repo.SetAccount(character.CharacterGuid, "thief"));
            Assert.False(repo.SetAccount(character.CharacterGuid, ""));
            var saved = JsonNode.Parse(File.ReadAllText(path))!.AsArray().First(n => (ulong)n!["CharacterGuid"]! == character.CharacterGuid)!;
            Assert.Equal(winner.Uid, (string?)saved["AccountUid"]);
            Assert.Equal(123, (int)saved["UnknownFutureField"]!);
        }
        finally { File.Delete(path); }
    }
}
