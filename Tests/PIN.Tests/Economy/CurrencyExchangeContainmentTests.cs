using System;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Controllers;
using WebHost.ClientApi.Data;
using Xunit;

namespace PIN.Tests.Economy;

public class CurrencyExchangeContainmentTests
{
    [Fact]
    public void InvalidListings_AreRejectedWithoutChangingBalanceOrOrderBook()
    {
        var characterPath = Path.Combine(Path.GetTempPath(), $"PIN_exchange_{Guid.NewGuid():N}.json");
        try
        {
            var characters = new CharactersRepository(characterPath);
            var character = characters.CreateCharacter(new CharacterCreate
            {
                Name = $"Exchange_{Guid.NewGuid():N}",
                Gender = "male",
                StartClassId = 76164
            });
            var id = character.CharacterGuid.ToString();
            var before = characters.GetCharacter(character.CharacterGuid)!;
            var startingCrystite = before.Crystite;
            var startingRedBeans = before.RedBeans;

            using var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            var options = new DbContextOptionsBuilder<ExchangeDbContext>().UseSqlite(connection).Options;
            using var db = new ExchangeDbContext(options);
            db.Database.EnsureCreated();
            var bookPath = Path.Combine(Path.GetTempPath(), $"PIN_rb_{Guid.NewGuid():N}.json");
            var controller = new CurrencyExchangeController(db, characters, new WebHost.ClientApi.Services.RbExchangeBook(new WebHost.ClientApi.Services.CurrencyLedger(characters), bookPath));

            var attempts = new[]
            {
                new RbExchangePostReq { Operation = "sell", Rb = -100, PricePerUnit = 1 },
                new RbExchangePostReq { Operation = "buy", Rb = -100, PricePerUnit = 1 },
                new RbExchangePostReq { Operation = "buy", Rb = 100, PricePerUnit = -1 },
                new RbExchangePostReq { Operation = "gift", Rb = 100, PricePerUnit = 1 },
                new RbExchangePostReq { Operation = "buy", Rb = int.MaxValue, PricePerUnit = int.MaxValue },
                new RbExchangePostReq { Operation = "sell", Rb = 1, PricePerUnit = 1 },
                new RbExchangePostReq { Operation = "sell", Rb = 1_000_000, PricePerUnit = 200 },
            };

            foreach (var attempt in attempts)
            {
                var response = Assert.IsAssignableFrom<ObjectResult>(controller.PostListing(id, attempt));
                Assert.Equal(400, response.StatusCode);
                Assert.Empty(db.Listings);
                var after = characters.GetCharacter(character.CharacterGuid)!;
                Assert.Equal(startingCrystite, after.Crystite);
                Assert.Equal(startingRedBeans, after.RedBeans);
            }

            // Round 6: the conversion is live (game server bridge); a malformed request is still refused without side effects.
            Assert.Equal(400, Assert.IsAssignableFrom<ObjectResult>(controller.PostCurrencyExchange(id, null)).StatusCode);
            Assert.Empty(db.Listings);
            Assert.Equal(startingCrystite, characters.GetCharacter(character.CharacterGuid)!.Crystite);
            Assert.Equal(startingRedBeans, characters.GetCharacter(character.CharacterGuid)!.RedBeans);

            // A pre-containment row could have been created without escrow. Its
            // cancellation must not mint a refund from an unverified balance.
            var forged = new ExchangeListing
            {
                CharacterId = id,
                Operation = "sell",
                Rb = 200,
                PricePerUnit = 1,
                Status = "active"
            };
            db.Listings.Add(forged);
            db.SaveChanges();

            var cancel = Assert.IsAssignableFrom<ObjectResult>(controller.CancelListing(id, forged.Id.ToString()));
            Assert.Equal(404, cancel.StatusCode);
            Assert.Equal("active", Assert.Single(db.Listings).Status);
            Assert.Equal(startingCrystite, characters.GetCharacter(character.CharacterGuid)!.Crystite);
            Assert.Equal(startingRedBeans, characters.GetCharacter(character.CharacterGuid)!.RedBeans);
        }
        finally
        {
            if (File.Exists(characterPath))
            {
                File.Delete(characterPath);
            }
        }
    }

    [Fact]
    public void CurrencyExchangeGet_ReturnsActiveCrystiteToCreditsRow_WithClientRate()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<ExchangeDbContext>().UseSqlite(connection).Options;
        using var db = new ExchangeDbContext(options);
        db.Database.EnsureCreated();
        var controller = new CurrencyExchangeController(db, new CharactersRepository(Path.Combine(Path.GetTempPath(), $"PIN_exchange_{Guid.NewGuid():N}.json")));

        var json = System.Text.Json.JsonSerializer.Serialize(controller.CurrencyExchange("1"));

        Assert.StartsWith("[", json);
        Assert.Contains("\"from_sdb_id\":10", json);
        Assert.Contains("\"to_sdb_id\":30101", json);
        // Round 6: CurrencyExchange.lua example (1000 Crystite -> 10 Credits, remaining 990 of 1000).
        Assert.Contains("\"from_quantity\":100", json);
        Assert.Contains("\"to_quantity\":1", json);
        Assert.Contains("\"daily_limit\":1000", json);
        Assert.Contains("\"remaining\":1000", json);
        Assert.Contains("\"active\":true", json);
    }
}
