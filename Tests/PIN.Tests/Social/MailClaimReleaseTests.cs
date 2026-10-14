using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Mail;
using WebHost.ClientApi.Mail.Models;
using Xunit;

namespace PIN.Tests.Social;

[Collection("MailStore")]
public sealed class MailClaimReleaseTests : IDisposable
{
    private readonly string mailPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"PIN_mailclaim_{Guid.NewGuid():N}.json");
    private readonly string characterPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"PIN_mailchar_{Guid.NewGuid():N}.json");

    public MailClaimReleaseTests()
    {
        MailStore.PathOverride = mailPath;
        MailStore.ResetForTests();
    }

    [Fact]
    public void MissingCharacter_KeepsAttachmentsPending()
    {
        var repo = new CharactersRepository(characterPath);
        var controller = new MailController(repo);
        const string missingId = "1";
        var mail = MailStore.GetOrCreate(missingId, () => [Reward(7)]);
        var result = controller.ClaimAttachments(missingId, 7);
        Assert.IsType<NotFoundResult>(result);
        Assert.Equal(1u, mail[0].AttachmentCount);
        Assert.False(((MailAttachments[])mail[0].Attachments)[0].Claimed);
    }

    [Fact]
    public void ClaimRoute_OnlyAcceptsNativePost()
    {
        var method = typeof(MailController).GetMethod(nameof(MailController.ClaimAttachments))!;
        Assert.Single(method.GetCustomAttributes<HttpPostAttribute>());
        Assert.Empty(method.GetCustomAttributes<HttpGetAttribute>());
    }

    [Fact]
    public void FailedItemGrant_PreservesPendingAttachmentAndAlreadyGrantedCurrency()
    {
        var real = new CharactersRepository(characterPath);
        var character = real.CreateCharacter(new CharacterCreate { Name = "PartialClaim", Gender = "male", StartClassId = 76164 });
        var id = character.CharacterGuid.ToString();
        var start = character.Crystite;
        var reward = Reward(7);
        reward.AttachmentCount = 2;
        reward.Attachments = new[]
        {
            new MailAttachments { ItemSdbId = 10, Quantity = 60 },
            new MailAttachments { ItemSdbId = 81361, ItemId = 123456789, Quantity = 1 },
        };
        MailStore.GetOrCreate(id, () => [reward]);
        var proxy = DispatchProxy.Create<ICharactersRepository, BlockingRepository>();
        var control = (BlockingRepository)(object)proxy;
        control.Inner = real;
        control.FailItems = true;
        control.Release.Set();
        var controller = new MailController(proxy);
        Assert.IsType<ObjectResult>(controller.ClaimAttachments(id, 7));
        Assert.Equal(start + 60, real.GetCharacter(character.CharacterGuid)!.Crystite);
        Assert.Equal(1u, reward.AttachmentCount);
        Assert.True(((MailAttachments[])reward.Attachments)[0].Claimed);
        Assert.False(((MailAttachments[])reward.Attachments)[1].Claimed);
        control.FailItems = false;
        controller.ClaimAttachments(id, 7);
        Assert.Equal(start + 60, real.GetCharacter(character.CharacterGuid)!.Crystite);
        Assert.Single(real.GetBag(character.CharacterGuid).Items.Cast<Items>().Where(item => item.ItemId == 123456789));
        Assert.Equal(0u, reward.AttachmentCount);
    }

    [Fact]
    public async Task ConcurrentClaims_GrantInstancedItemOnce()
    {
        var real = new CharactersRepository(characterPath);
        var character = real.CreateCharacter(new CharacterCreate { Name = "ClaimTest", Gender = "male", StartClassId = 76164 });
        var id = character.CharacterGuid.ToString();
        MailStore.GetOrCreate(id, () => [Reward(7)]);
        var proxy = DispatchProxy.Create<ICharactersRepository, BlockingRepository>();
        var control = (BlockingRepository)(object)proxy;
        control.Inner = real;
        var controller = new MailController(proxy);
        var first = Task.Run(() => controller.ClaimAttachments(id, 7));
        Assert.True(control.Entered.Wait(TimeSpan.FromSeconds(5)));
        var second = Task.Run(() => controller.ClaimAttachments(id, 7));

        // With the original source the second claim reaches AddBagItem while the
        // first is held there, so both have observed Claimed=false.
        control.SecondGrant.Wait(TimeSpan.FromSeconds(1));
        control.Release.Set();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, control.Grants);
        Assert.Single(real.GetBag(character.CharacterGuid).Items.Cast<Items>().Where(item => item.ItemId == 123456789));
        MailStore.ResetForTests();
        var reloaded = MailStore.GetOrCreate(id, () => throw new Exception("Mailbox should exist"));
        Assert.True(((MailAttachments[])reloaded[0].Attachments)[0].Claimed);
        Assert.Equal(0u, reloaded[0].AttachmentCount);
    }

    private static MailMessage Reward(uint id) => new()
    {
        Id = id, Subject = "Regression reward", SenderName = "Test", Body = "Test", MailType = "mail",
        AttachmentCount = 1,
        Attachments = new[] { new MailAttachments { ItemSdbId = 81361, ItemId = 123456789, Quantity = 1 } },
    };

    public void Dispose()
    {
        MailStore.PathOverride = null;
        MailStore.ResetForTests();
        System.IO.File.Delete(mailPath);
        System.IO.File.Delete(characterPath);
    }

    public class BlockingRepository : DispatchProxy
    {
        public ICharactersRepository Inner { get; set; } = null!;
        public ManualResetEventSlim Entered { get; } = new(false);
        public ManualResetEventSlim SecondGrant { get; } = new(false);
        public ManualResetEventSlim Release { get; } = new(false);
        public int Grants;
        public bool FailItems;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(ICharactersRepository.AddBagItem))
            {
                if (FailItems) return false;
                var count = Interlocked.Increment(ref Grants);
                if (count == 1)
                {
                    Entered.Set();
                    if (!Release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("First claim was not released");
                }
                else
                {
                    SecondGrant.Set();
                }
            }

            return targetMethod.Invoke(Inner, args);
        }
    }
}
