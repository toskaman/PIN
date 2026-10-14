using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AeroMessages.Matrix;
using Shared.Common.Accounts;
using Xunit;

namespace PIN.Tests.Accounts;

public sealed class AccountTicketTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "pin-tickets-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime _now = DateTime.UtcNow;
    private const ulong CharacterA = 0x123456789abcde00ul;
    private const ulong CharacterB = 0x223456789abcde00ul;

    public AccountTicketTests()
    {
        Directory.CreateDirectory(_directory);
        WriteOwners("a", "b");
    }

    [Fact]
    public void SameIp_DifferentAccountCannotImpersonateCharacter()
    {
        var a = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now);
        var b = LoginGrants.IssueTicket(_directory, "b", IPAddress.Loopback, _now);
        LoginGrants.Grant(_directory, [CharacterA], "a", IPAddress.Loopback, _now);
        Assert.True(LoginGrants.IsTicketGranted(_directory, CharacterA | 0x42, a, IPAddress.Loopback, _now));
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, b, IPAddress.Loopback, _now));
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, null, IPAddress.Loopback, _now));
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, RandomNumberGenerator.GetBytes(LoginGrants.TicketSize), IPAddress.Loopback, _now));
    }

    [Fact]
    public void IssuedTicket_PassesNativeProd1962OracleEnvelopeCheck()
    {
        var first = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now);
        var second = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now);
        // Native 0x8965c5/ce/d7 checks decoded length > 2 and the literal R5 prefix before opening Matrix.
        var nativeDecoded = Convert.FromBase64String(Convert.ToBase64String(first));
        Assert.Equal(370, nativeDecoded.Length);
        Assert.Equal((byte)'R', nativeDecoded[0]);
        Assert.Equal((byte)'5', nativeDecoded[1]);
        Assert.NotEqual(Convert.ToBase64String(first.AsSpan(2)), Convert.ToBase64String(second.AsSpan(2)));
        Assert.True(LoginGrants.IsTicketGranted(_directory, CharacterA, nativeDecoded, IPAddress.Loopback, _now));
        nativeDecoded[1] ^= 1;
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, nativeDecoded, IPAddress.Loopback, _now));
    }

    [Fact]
    public void RetryReconnectAndConcurrentTicketsSurviveUntilExpiry()
    {
        var first = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now);
        var second = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now.AddSeconds(1));
        Assert.NotEqual(Convert.ToBase64String(first), Convert.ToBase64String(second));
        for (int i = 0; i < 3; i++)
        {
            Assert.True(LoginGrants.IsTicketGranted(_directory, CharacterA, first, IPAddress.Loopback, _now.AddMinutes(i)));
        }

        Assert.True(LoginGrants.IsTicketGranted(_directory, CharacterA, second, IPAddress.Parse("::ffff:127.0.0.1"), _now.AddMinutes(5)));
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, first, IPAddress.Loopback, _now.AddHours(1)));
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, first, IPAddress.Loopback, _now.AddSeconds(-1)));
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, first, IPAddress.Parse("127.0.0.2"), _now));
    }

    [Fact]
    public void CurrentOwnershipIsRequiredAfterTransferOrDeletion()
    {
        var ticket = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now);
        WriteOwners("b", "a");
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterA, ticket, IPAddress.Loopback, _now));
        Assert.True(LoginGrants.IsTicketGranted(_directory, CharacterB, ticket, IPAddress.Loopback, _now));
        File.WriteAllText(Path.Combine(_directory, "characters.json"), "[]");
        Assert.False(LoginGrants.IsTicketGranted(_directory, CharacterB, ticket, IPAddress.Loopback, _now));
    }

    [Fact]
    public void StorageContainsHashOnlyAndCorruptionFailsClosed()
    {
        var ticket = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now);
        var path = Path.Combine(_directory, LoginGrants.TicketsFileName);
        var json = File.ReadAllText(path);
        Assert.DoesNotContain(Convert.ToBase64String(ticket), json);
        Assert.Contains(Convert.ToHexString(SHA256.HashData(ticket)), json);
        File.WriteAllText(path, "{broken");
        Assert.Throws<JsonException>(() => LoginGrants.IsTicketGranted(_directory, CharacterA, ticket, IPAddress.Loopback, _now));
    }

    [Fact]
    public void OracleBase64TicketSurvivesActualMatrixLoginSerialization()
    {
        var ticket = LoginGrants.IssueTicket(_directory, "a", IPAddress.Loopback, _now);
        var login = new Login { CharacterGuid = CharacterA, Unk2 = string.Empty, Red5Sig2 = string.Empty, Ticket = Convert.FromBase64String(Convert.ToBase64String(ticket)) };
        var buffer = new byte[2048];
        var count = login.Pack(buffer);
        var decoded = new Login();
        decoded.Unpack(buffer.AsSpan(0, count));
        Assert.Equal(ticket, decoded.Ticket);
        Assert.True(LoginGrants.IsTicketGranted(_directory, decoded.CharacterGuid, decoded.Ticket, IPAddress.Loopback, _now));
    }

    private void WriteOwners(string? a, string? b)
        => File.WriteAllText(Path.Combine(_directory, "characters.json"), JsonSerializer.Serialize(new[]
        {
            new { CharacterGuid = CharacterA, AccountUid = a },
            new { CharacterGuid = CharacterB, AccountUid = b }
        }));

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
