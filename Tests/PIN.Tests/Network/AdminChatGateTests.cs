using GameServer;
using GameServer.Systems.Admin;
using Xunit;

namespace PIN.Tests.Network;

/// <summary>Round 6 (release security): admin chat commands are refused unless the character is an admin.</summary>
public class AdminChatGateTests
{
    [Fact]
    public void SecureDefault_RefusesEveryone()
        => Assert.False(AdminService.IsAuthorized(new GameServerSettings(), "Anyone"));

    [Fact]
    public void ListedNames_AreAdmins_CaseInsensitive()
    {
        var settings = new GameServerSettings { AdminCharacterNames = ["Toska"] };
        Assert.True(AdminService.IsAuthorized(settings, "toska"));
        Assert.False(AdminService.IsAuthorized(settings, "Other"));
        Assert.False(AdminService.IsAuthorized(settings, null));
    }

    [Fact]
    public void DevSwitch_AllowsEveryone()
        => Assert.True(AdminService.IsAuthorized(new GameServerSettings { AdminCommandsForEveryone = true }, "Anyone"));
}
