using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WebHost.ClientApi.Services;
using Xunit;

namespace PIN.Tests.Accounts;

public class AccountStoreConcurrencyTests
{
    [Fact]
    public void CorruptExistingAccounts_RefusesCreationWithoutOverwritingEvidence()
    {
        var root = Path.Combine(Path.GetTempPath(), "pin-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, AccountStore.FileName);
            File.WriteAllText(path, "{broken");
            var store = new AccountStore(root);
            Assert.True(store.Strict);
            Assert.Equal("ERR_ACCOUNT_STORAGE", store.Create("pilot@test.gg", null, "password1", null).Error);
            Assert.Equal("{broken", File.ReadAllText(path));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task SeparateStores_RetainConcurrentAccounts_RefreshUsersAndMode()
    {
        var root = Path.Combine(Path.GetTempPath(), "pin-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var first = new AccountStore(root);
            var second = new AccountStore(root);
            var created = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => Task.Run(() =>
                (i % 2 == 0 ? first : second).Create("pilot" + i + "@test.gg", null, "password1", null))));
            Assert.All(created, result => Assert.Null(result.Error));
            Assert.All(created, result => Assert.NotNull(first.FindByUid(result.Account!.Uid)));
            Assert.All(created, result => Assert.NotNull(second.FindByUid(result.Account!.Uid)));
            first.Mode = "open";
            Assert.False(second.Strict);
            second.Create("last@test.gg", null, "password1", null);
            Assert.False(first.Strict);
            second.Mode = "strict";
            Assert.True(first.Strict);
            Assert.All(created, result => Assert.NotNull(new AccountStore(root).FindByUid(result.Account!.Uid)));
        }
        finally { Directory.Delete(root, true); }
    }
}
