using System;
using System.IO;
using System.Linq;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Characters;

public class CharactersPersistenceTests : IDisposable
{
    private readonly string _testDbPath;

    public CharactersPersistenceTests()
    {
        _testDbPath = Path.Combine(Path.GetTempPath(), $"pin_test_chars_{Guid.NewGuid():N}.json");
    }

    public void Dispose()
    {
        if (File.Exists(_testDbPath))
        {
            try
            {
                File.Delete(_testDbPath);
            }
            catch
            {
                // Ignored
            }
        }
    }

    [Fact]
    public void CharactersRepository_InitialState_SeedsPrimaryCharacter()
    {
        var repo = new CharactersRepository(_testDbPath);
        var list = repo.GetCharacters();

        Assert.NotNull(list);
        Assert.NotEmpty(list.Characters);
        Assert.Contains(list.Characters, c => c.Name == "Ares Operative");
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_PersistsToDiskAndCanBeReloaded()
    {
        var repo1 = new CharactersRepository(_testDbPath);
        var createData = new CharacterCreate
        {
            Name = "TestSniper",
            Gender = "female",
            StartClassId = 76332, // Biotech
            VoiceSet = 1033,
            Head = 10026,
            SkinColorId = 118969,
            EyeColorId = 118980,
            HairColorId = 77193,
            HeadAccessoryA = 10117,
            IsDev = false
        };

        var created = repo1.CreateCharacter(createData);
        Assert.NotNull(created);
        Assert.Equal("TestSniper", created.Name);
        Assert.Equal("female", created.CurrentGender);
        Assert.Equal(76332, created.FrameSdbId);

        // Name validation: already taken
        Assert.False(repo1.IsNameAvailable("TestSniper"));
        Assert.False(repo1.IsNameAvailable("testsniper")); // case-insensitive check
        Assert.True(repo1.IsNameAvailable("AvailableName"));

        // Second instance reading the same file should find TestSniper
        var repo2 = new CharactersRepository(_testDbPath);
        var fetched = repo2.GetCharacter(created.CharacterGuid);
        Assert.NotNull(fetched);
        Assert.Equal("TestSniper", fetched.Name);
        Assert.Equal(76332, fetched.FrameSdbId);
    }

    [Fact]
    public void CharactersRepository_DeleteCharacter_SetsActiveFalse()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "ToBeDeleted",
            Gender = "male",
            StartClassId = 76331
        });

        bool deleted = repo.DeleteCharacter(created.CharacterGuid);
        Assert.True(deleted);

        // Name is now available again
        Assert.True(repo.IsNameAvailable("ToBeDeleted"));
    }

    [Fact]
    public void CharactersRepository_GetBag_ReturnsDefaultStartingBagAndResources()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "BagTestChar",
            Gender = "female",
            StartClassId = 76332
        });

        var bag = repo.GetBag(created.CharacterGuid);
        Assert.NotNull(bag);
        Assert.NotEmpty(bag.Items);
        Assert.NotEmpty(bag.Resources);
        var resources = bag.Resources.Cast<Resources>().ToList();
        Assert.Contains(resources, r => r.ItemSdbId == 78007 && r.Quantity == 10000); // Crystite
    }

    [Fact]
    public void CharactersRepository_GetGearItems_ReturnsItemsForGearSlots()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "GearTestChar",
            Gender = "male",
            StartClassId = 76331
        });

        var gearItems = repo.GetGearItems(created.CharacterGuid);
        Assert.NotNull(gearItems);
        Assert.NotEmpty(gearItems);
        Assert.All(gearItems, item =>
        {
            Assert.Equal(created.CharacterGuid, item.OwnerGuid);
            Assert.True(item.ItemSdbId > 0);
        });
    }

    [Fact]
    public void CharactersRepository_UpdateCurrencies_PersistsAndSyncsResource()
    {
        var repo1 = new CharactersRepository(_testDbPath);
        var created = repo1.CreateCharacter(new CharacterCreate
        {
            Name = "CurrencyTestChar",
            Gender = "male",
            StartClassId = 76331
        });

        // Initialize bag/resources
        repo1.GetBag(created.CharacterGuid);

        bool updated = repo1.UpdateCurrencies(created.CharacterGuid, 42500, 150);
        Assert.True(updated);

        // Reload from disk
        var repo2 = new CharactersRepository(_testDbPath);
        var reloaded = repo2.GetCharacter(created.CharacterGuid);
        Assert.NotNull(reloaded);
        Assert.Equal(42500u, reloaded.Crystite);
        Assert.Equal(150u, reloaded.RedBeans);

        var bag2 = repo2.GetBag(created.CharacterGuid);
        var resources2 = bag2.Resources.Cast<Resources>().ToList();
        var crystiteRes = Assert.Single(resources2, r => r.ItemSdbId == 78007);
        Assert.Equal(42500u, crystiteRes.Quantity);
    }

    [Fact]
    public void CharactersRepository_AddBagItem_PersistsToDisk()
    {
        var repo1 = new CharactersRepository(_testDbPath);
        var created = repo1.CreateCharacter(new CharacterCreate
        {
            Name = "ItemTestChar",
            Gender = "male",
            StartClassId = 76331
        });

        var newItem = new Items
        {
            ItemId = 999888777,
            ItemSdbId = 12345,
            OwnerGuid = created.CharacterGuid,
            CharacterGuid = created.CharacterGuid,
            Quality = 600
        };

        bool added = repo1.AddBagItem(created.CharacterGuid, newItem);
        Assert.True(added);

        var repo2 = new CharactersRepository(_testDbPath);
        var bag = repo2.GetBag(created.CharacterGuid);
        var items = bag.Items.Cast<Items>().ToList();
        Assert.Contains(items, i => i.ItemId == 999888777 && i.ItemSdbId == 12345);
    }

    [Fact]
    public void CharactersRepository_SaveCharacterSession_PersistsPositionHealthAndZone()
    {
        var repo1 = new CharactersRepository(_testDbPath);
        var created = repo1.CreateCharacter(new CharacterCreate
        {
            Name = "SessionChar",
            Gender = "female",
            StartClassId = 76332
        });

        bool saved = repo1.SaveCharacterSession(
            created.CharacterGuid,
            additionalTimePlayedSecs: 300,
            x: 1234.5f,
            y: 678.9f,
            z: 42.0f,
            zoneId: 448,
            health: 8500,
            experience: 15000);

        Assert.True(saved);

        // Verify in repo1 memory
        var char1 = repo1.GetCharacter(created.CharacterGuid);
        Assert.NotNull(char1);
        Assert.Equal(300, char1.TimePlayedSecs);
        Assert.Equal(1234.5f, char1.LastPosX);
        Assert.Equal(678.9f, char1.LastPosY);
        Assert.Equal(42.0f, char1.LastPosZ);
        Assert.Equal(448u, char1.LastZoneId);
        Assert.Equal(8500u, char1.CurrentHealth);
        Assert.Equal(15000u, char1.Experience);

        // Verify persisted and reloaded from repo2
        var repo2 = new CharactersRepository(_testDbPath);
        var char2 = repo2.GetCharacter(created.CharacterGuid);
        Assert.NotNull(char2);
        Assert.Equal(300, char2.TimePlayedSecs);
        Assert.Equal(1234.5f, char2.LastPosX);
        Assert.Equal(678.9f, char2.LastPosY);
        Assert.Equal(42.0f, char2.LastPosZ);
        Assert.Equal(448u, char2.LastZoneId);
        Assert.Equal(8500u, char2.CurrentHealth);
        Assert.Equal(15000u, char2.Experience);
    }

    [Fact]
    public void CharactersController_UpdateCharacterSession_UpdatesRepoAndReturnsSuccess()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "ApiSessionChar",
            Gender = "male",
            StartClassId = 76331
        });

        var controller = new CharactersController(repo);
        var badResult = controller.UpdateCharacterSession(created.CharacterGuid, null);
        Assert.IsType<Microsoft.AspNetCore.Mvc.BadRequestResult>(badResult);

        var update = new CharacterSessionUpdate
        {
            AdditionalTimePlayedSecs = 150,
            PosX = 500f,
            PosY = 600f,
            PosZ = 700f,
            ZoneId = 448,
            Health = 9999,
            Experience = 25000
        };

        var result = controller.UpdateCharacterSession(created.CharacterGuid, update);
        Assert.NotNull(result);

        var character = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(character);
        Assert.Equal(150, character.TimePlayedSecs);
        Assert.Equal(500f, character.LastPosX);
        Assert.Equal(600f, character.LastPosY);
        Assert.Equal(700f, character.LastPosZ);
        Assert.Equal(448u, character.LastZoneId);
        Assert.Equal(9999u, character.CurrentHealth);
        Assert.Equal(25000u, character.Experience);
    }
}
