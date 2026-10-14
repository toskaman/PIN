using System;
using System.IO;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Mail;
using Xunit;

namespace PIN.Tests.Social;

/// <summary>Release gate 2026-09-28: mail state survives a web host restart, so rewards cannot be claimed twice.</summary>
[Collection("MailStore")]
public sealed class MailPersistenceTests
{
    [Fact]
    public void ClaimedReward_StaysClaimedAfterRestart()
    {
        var mailPath = Path.Combine(Path.GetTempPath(), $"PIN_mail_{Guid.NewGuid():N}.json");
        var charPath = Path.Combine(Path.GetTempPath(), $"PIN_mailchar_{Guid.NewGuid():N}.json");
        MailStore.PathOverride = mailPath;
        MailStore.ResetForTests();
        try
        {
            var repo = new CharactersRepository(charPath);
            var character = repo.CreateCharacter(new CharacterCreate { Name = $"Mail_{Guid.NewGuid():N}", Gender = "male", StartClassId = 76164 });
            var id = character.CharacterGuid.ToString();
            var start = repo.GetCharacter(character.CharacterGuid)!.Crystite;

            var controller = new MailController(repo);
            controller.GetMail(id);
            controller.ClaimAttachments(id, 10007); // "You're level 10": 60 Crystite
            Assert.Equal(start + 60, repo.GetCharacter(character.CharacterGuid)!.Crystite);
            controller.MarkRead(id, 10010);
            controller.DeleteMail(id, 10011);

            MailStore.ResetForTests(); // web host restart
            var after = new MailController(repo);
            after.ClaimAttachments(id, 10007);
            Assert.Equal(start + 60, repo.GetCharacter(character.CharacterGuid)!.Crystite);

            var json = System.Text.Json.JsonSerializer.Serialize(after.GetMail(id));
            Assert.DoesNotContain("10011", json);
            Assert.True(File.Exists(mailPath));
        }
        finally
        {
            MailStore.PathOverride = null;
            MailStore.ResetForTests();
            File.Delete(mailPath);
            File.Delete(charPath);
        }
    }
}
