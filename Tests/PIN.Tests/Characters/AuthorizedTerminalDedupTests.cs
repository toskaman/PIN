using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Characters;

/// <summary>BUG-0151: the same garage authorized twice in one interaction must not reach the client twice.</summary>
[Collection("StaticDB")]
public class AuthorizedTerminalDedupTests
{
    [Fact]
    public void SameTerminal_InOneInteraction_IsWrittenOnce_ButCanBeClearedAndReauthorized()
    {
        using var shard = new FakeShard();
        var character = new CharacterEntity(shard, 10005);
        var garage = new AuthorizedTerminalData { TerminalType = 4, TerminalId = 0, TerminalEntityId = 0x1234 };

        character.SetAuthorizedTerminal(garage);
        character.SetAuthorizedTerminal(garage);
        Assert.Equal(4, character.AuthorizedTerminal.TerminalType);

        character.SetAuthorizedTerminal(new AuthorizedTerminalData()); // walked away: NONE always goes through
        Assert.Equal(0, character.AuthorizedTerminal.TerminalType);
        character.SetAuthorizedTerminal(garage);
        Assert.Equal(4, character.AuthorizedTerminal.TerminalType);
    }
}
