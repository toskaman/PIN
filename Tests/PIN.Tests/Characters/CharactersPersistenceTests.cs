using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Characters;

// One collection for every test that sets the static LocalCharacterPersistence.CustomStoragePath: in different
// collections xUnit ran them in parallel and they overwrote each other's storage path (flaky lifecycle tests).
[Collection("StaticDB")]
public class CharactersPersistenceTests : IDisposable
{
    private readonly string _testDbPath;
    private readonly Xunit.Abstractions.ITestOutputHelper? _output;

    public CharactersPersistenceTests(Xunit.Abstractions.ITestOutputHelper? output = null)
    {
        _output = output;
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
    public void CharactersController_UpdateCharacterSession_RejectsClientGameplayWrites()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "ApiSessionChar",
            Gender = "male",
            StartClassId = 76331
        });

        var controller = new CharactersController(repo);
        var badResult = controller.UpdateCharacterSession(created.CharacterGuid, null!);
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
        Assert.Equal(403, Assert.IsType<Microsoft.AspNetCore.Mvc.ObjectResult>(result).StatusCode);

        var character = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(character);
        Assert.Equal(0, character.TimePlayedSecs);
        Assert.Equal(-380f, character.LastPosX);
        Assert.Equal(-428f, character.LastPosY);
        Assert.Equal(428.5f, character.LastPosZ);
        Assert.Equal(448u, character.LastZoneId);
        Assert.Equal(0u, character.CurrentHealth);
        Assert.Equal(0u, character.Experience);
    }

    [Fact]
    public void CharactersRepository_UpdateCharacterFrame_PersistsAndCanBeReloaded()
    {
        var repo1 = new CharactersRepository(_testDbPath);
        var created = repo1.CreateCharacter(new CharacterCreate
        {
            Name = "FrameSwitchChar",
            Gender = "male",
            StartClassId = 76331 // Assault
        });

        // Switch to Accord Engineer (75775)
        var updated = repo1.UpdateCharacterFrame(created.CharacterGuid, 75775);
        Assert.True(updated);

        // Reload from disk via new repo instance
        var repo2 = new CharactersRepository(_testDbPath);
        var reloaded = repo2.GetCharacter(created.CharacterGuid);
        Assert.NotNull(reloaded);
        Assert.Equal(75775, reloaded.FrameSdbId);
    }

    [Fact]
    public void CharactersRepository_SaveAndGetFramePerks_PersistsAndCanBeReloaded()
    {
        var repo1 = new CharactersRepository(_testDbPath);
        var created = repo1.CreateCharacter(new CharacterCreate
        {
            Name = "PerkChar",
            Gender = "female",
            StartClassId = 75775
        });

        var testPerks = new List<uint> { 101, 102, 105 };
        var saved = repo1.SaveFramePerks(created.CharacterGuid, "1", testPerks);
        Assert.True(saved);

        var perks1 = repo1.GetFramePerks(created.CharacterGuid, "1");
        Assert.Equal(3, perks1.Count);
        Assert.Contains(101u, perks1);
        Assert.Contains(102u, perks1);
        Assert.Contains(105u, perks1);

        // Reload from disk via new repo instance
        var repo2 = new CharactersRepository(_testDbPath);
        var perks2 = repo2.GetFramePerks(created.CharacterGuid, "1");
        Assert.Equal(3, perks2.Count);
        Assert.Contains(101u, perks2);
        Assert.Contains(102u, perks2);
        Assert.Contains(105u, perks2);
    }

    [Fact]
    public void ManufacturingController_SalvageItem_ConsumesItemAndAwardsResources()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "SalvageTestChar",
            Gender = "male",
            StartClassId = 76331
        });

        // Add salvageable items to bag
        repo.AddBagItem(created.CharacterGuid, new WebHost.ClientApi.Characters.Models.Items
        {
            ItemSdbId = 86700
        });
        repo.AddBagItem(created.CharacterGuid, new WebHost.ClientApi.Characters.Models.Items
        {
            ItemSdbId = 86700
        });

        var controller = new WebHost.ClientApi.Manufacturing.ManufacturingController(repo);
        var result = controller.SalvageItem(created.CharacterGuid.ToString(), new WebHost.ClientApi.Manufacturing.SalvageRequest
        {
            ItemSdbId = 86700,
            Quantity = 2
        });

        Assert.NotNull(result);
        var charAfter = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(charAfter);
        Assert.True(charAfter.Crystite > 10000); // Gained crystite from salvage
        var junk = charAfter.Resources.FirstOrDefault(r => r.ItemSdbId == 86704);
        Assert.NotNull(junk);
        Assert.True(junk.Quantity >= 6);
    }

    [Fact]
    public void CharactersRepository_ExternalDiskModification_ReloadsOnQuery()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "SyncFrameChar",
            Gender = "male",
            StartClassId = 76331
        });

        Assert.Equal(76331, created.FrameSdbId);

        // Simulate GameServer modifying characters.json on disk (e.g. switching battleframe)
        System.Threading.Thread.Sleep(50); // Ensure last write time differs
        var json = File.ReadAllText(_testDbPath);
        var list = System.Text.Json.JsonSerializer.Deserialize<List<Character>>(json);
        Assert.NotNull(list);
        var target = list.First(c => c.CharacterGuid == created.CharacterGuid);
        target.FrameSdbId = 76335; // Tigerclaw
        File.WriteAllText(_testDbPath, System.Text.Json.JsonSerializer.Serialize(list, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        File.SetLastWriteTimeUtc(_testDbPath, DateTime.UtcNow.AddSeconds(2));

        // When WebHost queries player characters (e.g. returning to main menu), it reloads from disk
        var playerChars = repo.GetPlayerCharacters();
        var reloaded = playerChars.Characters.FirstOrDefault(c => c.CharacterGuid == created.CharacterGuid);
        Assert.NotNull(reloaded);
        Assert.Equal(76335, reloaded.FrameSdbId);

        var fetched = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(fetched);
        Assert.Equal(76335, fetched.FrameSdbId);
    }

    [Fact]
    public void CharactersController_PurchaseAndUpdateVisualLoadout_SavesHairAndOrnaments()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "NewYouTestChar",
            Gender = "female",
            StartClassId = 76332
        });

        var controller = new CharactersController(repo);
        var updateRequest = new VisualLoadoutUpdateRequest
        {
            Gender = 1,
            HeadId = 10026,
            EyeId = 10001,
            VoiceSetId = 1033,
            SkinColorId = 118969,
            HairColorId = 77193,
            FacialHairColorId = 77193,
            EyeColorId = 118980,
            HeadAccessories = [new VisualLoadoutItemRef { RemoteId = 10113 }, new VisualLoadoutItemRef { RemoteId = 10231 }],
            Ornaments = [new VisualLoadoutItemRef { RemoteId = 20005 }]
        };

        var resp = controller.PurchaseAndUpdateVisualLoadout(created.CharacterGuid.ToString(), updateRequest);
        Assert.NotNull(resp);

        var updatedChar = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(updatedChar);
        Assert.NotNull(updatedChar.Visuals);
        Assert.Equal(10026, updatedChar.Visuals.Head.Id);
        Assert.Equal(2, updatedChar.Visuals.HeadAccessories.Count());
        Assert.Contains(updatedChar.Visuals.HeadAccessories, a => a.Id == 10113);
        Assert.Contains(updatedChar.Visuals.HeadAccessories, a => a.Id == 10231);
        Assert.Single(updatedChar.Visuals.Ornaments);
        Assert.Equal(20005, updatedChar.Visuals.Ornaments.First().Id);
        Assert.NotNull(updatedChar.Visuals.Hair);
        Assert.Equal(10113, updatedChar.Visuals.Hair.Id);
        Assert.NotNull(updatedChar.Visuals.FacialHair);
        Assert.NotNull(updatedChar.Visuals.Glider);
        Assert.NotNull(updatedChar.Visuals.Vehicle);
        Assert.NotNull(updatedChar.Visuals.Decals);
        Assert.NotNull(updatedChar.Visuals.Decalgradients);
        Assert.NotNull(updatedChar.Visuals.WarpaintPatterns);
        Assert.NotNull(updatedChar.Visuals.VisualOverrides);
    }

    [Fact]
    public void CharactersController_PurchaseAndUpdateVisualLoadout_SavesDecalsAndWarpaintAndBald()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "NewYouDecalChar",
            Gender = "male",
            StartClassId = 76331
        });

        var controller = new CharactersController(repo);
        var updateRequest = new VisualLoadoutUpdateRequest
        {
            Gender = 0,
            HeadId = 10002,
            EyeId = 10001,
            VoiceSetId = 1001,
            SkinColorId = 77178,
            HairColorId = 77187,
            FacialHairColorId = 77187,
            EyeColorId = 77182,
            HeadAccessories = [], // Bald
            Ornaments = [],
            Decals =
            [
                new VisualLoadoutDecalRef
                {
                    SdbId = 84001,
                    Color = 4294967295,
                    Transform = [1.0, 0.0, 0.0, 0.0]
                }
            ],
            WarpaintColors = [3176267776L, 2079260672L, 0L, 1523253248L, 3323461632L, 4242540641L, 4242540641L],
            WarpaintId = 82666
        };

        var resp = controller.PurchaseAndUpdateVisualLoadout(created.CharacterGuid.ToString(), updateRequest);
        Assert.NotNull(resp);

        var updatedChar = repo.GetCharacter(created.CharacterGuid);
        Assert.NotNull(updatedChar);
        Assert.NotNull(updatedChar.Visuals);
        Assert.Equal(0, updatedChar.Visuals.Hair.Id); // Bald
        Assert.Empty(updatedChar.Visuals.HeadAccessories);
        Assert.Single(updatedChar.Visuals.Decals);
        Assert.Equal(84001, updatedChar.Visuals.Decals.First().SdbId);
        Assert.Equal(4294967295, (uint)updatedChar.Visuals.Decals.First().Color);
        Assert.Equal(7, updatedChar.Visuals.Warpaint.Count());
        Assert.Equal(82666, updatedChar.Visuals.WarpaintId);
        Assert.Equal(3176267776L, updatedChar.Visuals.Warpaint.First());
    }

    [Fact]
    public void CharactersList_WhenSerializedToJson_HasNoNullGliderOrVehicleOrHair()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "UnpackTestChar",
            Gender = "male",
            StartClassId = 76331
        });

        var charactersList = repo.GetPlayerCharacters();
        var jsonOptions = new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = new Shared.Common.SnakeCasePropertyNamingPolicy()
        };
        var json = System.Text.Json.JsonSerializer.Serialize(charactersList, jsonOptions);

        Assert.DoesNotContain("\"glider\":null", json);
        Assert.DoesNotContain("\"vehicle\":null", json);
        Assert.DoesNotContain("\"hair\":null", json);
        Assert.DoesNotContain("\"facial_hair\":null", json);
        Assert.Contains("\"glider\":{\"id\":0}", json);
        Assert.Contains("\"vehicle\":{\"id\":0}", json);
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_AssignsCanonicalWarpaintAndSkinColor_NotDummyPink()
    {
        var repo = new CharactersRepository(_testDbPath);
        var dread = repo.CreateCharacter(new CharacterCreate
        {
            Name = "DreadChar",
            Gender = "male",
            StartClassId = 76331 // Dreadnaught
        });

        Assert.NotNull(dread.Visuals);
        Assert.Equal(82666, dread.Visuals.WarpaintId);
        Assert.NotNull(dread.Visuals.Warpaint);
        Assert.Equal(7, dread.Visuals.Warpaint.Count());
        Assert.Equal(3176267776L, dread.Visuals.Warpaint.First());
        Assert.NotNull(dread.Visuals.SkinColor?.Value);
        Assert.NotEqual(4294930822u, (uint)dread.Visuals.SkinColor.Value.Color);
        Assert.False(Shared.Common.Visuals.VisualPaletteResolver.IsDummyPinkWarpaint(dread.Visuals.Warpaint, dread.Visuals.WarpaintId));

        var engi = repo.CreateCharacter(new CharacterCreate
        {
            Name = "EngiChar",
            Gender = "female",
            StartClassId = 75775 // Engineer
        });

        Assert.NotNull(engi.Visuals);
        Assert.Equal(77221, engi.Visuals.WarpaintId);
        Assert.NotNull(engi.Visuals.Warpaint);
        Assert.Equal(7, engi.Visuals.Warpaint.Count());
        Assert.Equal(4294909700L, engi.Visuals.Warpaint.First());
        Assert.NotNull(engi.Visuals.SkinColor?.Value);
        Assert.NotEqual(4294930822u, (uint)engi.Visuals.SkinColor.Value.Color);
        Assert.False(Shared.Common.Visuals.VisualPaletteResolver.IsDummyPinkWarpaint(engi.Visuals.Warpaint, engi.Visuals.WarpaintId));
    }

    [Fact]
    public void CharactersRepository_SanitizesPinkWarpaintAndSkin_OnLoad()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "PinkSanitizeChar",
            Gender = "female",
            StartClassId = 75775 // Engineer
        });

        // Artificially corrupt character file with hot pink warpaint and pink skin
        var rawJson = File.ReadAllText(_testDbPath);
        rawJson = rawJson.Replace("77221", "143225");
        rawJson = rawJson.Replace("4273365544", "4294930822");
        File.WriteAllText(_testDbPath, rawJson);

        // Reload repository from disk
        var reloadedRepo = new CharactersRepository(_testDbPath);
        var sanitizedChar = reloadedRepo.GetCharacter(created.CharacterGuid);

        Assert.NotNull(sanitizedChar?.Visuals);
        Assert.Equal(77221, sanitizedChar.Visuals.WarpaintId);
        Assert.NotNull(sanitizedChar.Visuals.SkinColor?.Value);
        Assert.Equal(4273365544u, (uint)sanitizedChar.Visuals.SkinColor.Value.Color);
        Assert.False(Shared.Common.Visuals.VisualPaletteResolver.IsDummyPinkWarpaint(sanitizedChar.Visuals.Warpaint, sanitizedChar.Visuals.WarpaintId));
    }

    [Fact]
    public void CharactersRepository_SanitizesMissingFields_OnLoad()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "SanitizeTestChar",
            Gender = "female",
            StartClassId = 75775
        });

        // Corrupt file by removing CurrentGender, CreatedAt, Race, and setting HeadAccessories Value to null
        var rawJson = File.ReadAllText(_testDbPath);
        rawJson = rawJson.Replace("\"female\"", "null");
        rawJson = rawJson.Replace("\"human\"", "null");
        rawJson = rawJson.Replace("\"Color\": 1211031763", "\"Color\": null");
        File.WriteAllText(_testDbPath, rawJson);

        var reloadedRepo = new CharactersRepository(_testDbPath);
        var sanitizedChar = reloadedRepo.GetCharacter(created.CharacterGuid);

        Assert.NotNull(sanitizedChar);
        Assert.Equal("female", sanitizedChar.CurrentGender);
        Assert.Equal("human", sanitizedChar.Race);
        Assert.NotEqual(default, sanitizedChar.CreatedAt);
        Assert.NotNull(sanitizedChar.Visuals?.HeadAccessories);
        Assert.NotEmpty(sanitizedChar.Visuals.HeadAccessories);
        Assert.NotNull(sanitizedChar.Visuals.HeadAccessories.First().Value);
        Assert.Equal(1211031763u, (uint)sanitizedChar.Visuals.HeadAccessories.First().Value.Color);
    }

    [Fact]
    public void LocalCharacterPersistence_SanitizeRecord_FillsMissingFields()
    {
        var rec = new GameServer.Data.CharacterFileRecord
        {
            CharacterGuid = 12345,
            Name = "TestChar",
            Gender = 1,
            CurrentGender = null,
            CreatedAt = default,
            Visuals = new GameServer.Data.CharacterVisualsFileRecord
            {
                HeadAccessories = [new() { Id = 10113, Value = null }]
            }
        };

        GameServer.Data.LocalCharacterPersistence.SanitizeRecord(rec);

        Assert.Equal("female", rec.CurrentGender);
        Assert.NotEqual(default, rec.CreatedAt);
        Assert.NotNull(rec.Visuals.HeadAccessories[0].Value);
        Assert.Equal(1211031763u, (uint)rec.Visuals.HeadAccessories[0].Value.Color);
    }

    [Fact]
    public void LocalCharacterPersistence_PreservesAllFieldsOnRoundtrip()
    {
        var original = new GameServer.Data.CharacterFileRecord
        {
            CharacterGuid = 9876543210123456ul,
            Name = "FullRecordChar",
            UniqueName = "FULLRECORDCHAR",
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            Gender = 0,
            CurrentGender = "male",
            Race = "human",
            FrameSdbId = 76331,
            CurrentLevel = 15,
            Experience = 50000,
            EliteRank = 2,
            EliteXp = 1200,
            ElitePoints = 3,
            Crystite = 25000,
            RedBeans = 500,
            LastPosX = 123.45f,
            LastPosY = 678.90f,
            LastPosZ = 42.0f,
            LastZoneId = 448,
            CurrentHealth = 4500,
            BagItems = [new() { ItemId = 111, ItemSdbId = 222, Quality = 500 }],
            Resources = [new() { ItemSdbId = 78007, Quantity = 25000 }],
            Gear = [new() { SlotTypeId = 1, SdbId = 86969, ItemGuid = 333 }],
            Visuals = new GameServer.Data.CharacterVisualsFileRecord
            {
                SkinColor = new() { Id = 77178, Value = new() { Color = 4273365544 } },
                HeadAccessories = [new() { Id = 10089, Value = new() { Color = 1211031763 } }],
                Warpaint = [1, 2, 3, 4, 5, 6, 7]
            }
        };

        var json = System.Text.Json.JsonSerializer.Serialize(new List<GameServer.Data.CharacterFileRecord> { original });
        var deserialized = System.Text.Json.JsonSerializer.Deserialize<List<GameServer.Data.CharacterFileRecord>>(json, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(deserialized);
        Assert.Single(deserialized);
        var restored = deserialized[0];

        Assert.Equal(original.CharacterGuid, restored.CharacterGuid);
        Assert.Equal(original.CurrentGender, restored.CurrentGender);
        Assert.Equal(original.Race, restored.Race);
        Assert.Equal(original.Crystite, restored.Crystite);
        Assert.Equal(original.RedBeans, restored.RedBeans);
        Assert.Equal(original.LastPosX, restored.LastPosX);
        Assert.Equal(original.LastZoneId, restored.LastZoneId);
        Assert.Equal(original.CurrentHealth, restored.CurrentHealth);
        Assert.Single(restored.BagItems);
        Assert.Equal(original.BagItems[0].ItemId, restored.BagItems[0].ItemId);
        Assert.Single(restored.Resources);
        Assert.Equal(original.Resources[0].Quantity, restored.Resources[0].Quantity);
        Assert.Single(restored.Gear);
        Assert.Equal(original.Gear[0].SdbId, restored.Gear[0].SdbId);
        Assert.NotNull(restored.Visuals?.HeadAccessories?[0].Value);
        Assert.Equal(1211031763u, (uint)restored.Visuals.HeadAccessories[0].Value.Color);
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_Assault_HasAuthenticStartingGear()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "AssaultHero",
            Gender = "male",
            StartClassId = 76164 // Assault
        });

        Assert.NotNull(created.Gear);
        Assert.Contains(created.Gear, g => g.SlotTypeId == 1 && g.SdbId == 86742); // Plasma Cannon
        Assert.Contains(created.Gear, g => g.SlotTypeId == 2 && g.SdbId == 87741); // Assault Rifle
        Assert.Contains(created.Gear, g => g.SlotTypeId == 6 && g.SdbId == 88491); // Overcharge
        Assert.Contains(created.Gear, g => g.SlotTypeId == 7 && g.SdbId == 88039); // Crater
        Assert.Contains(created.Gear, g => g.SlotTypeId == 11 && g.SdbId == 75877); // Assault Jumpjets
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_Dreadnaught_HasAuthenticStartingGear()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "DreadTank",
            Gender = "male",
            StartClassId = 75772 // Dreadnaught
        });

        Assert.NotNull(created.Gear);
        Assert.Contains(created.Gear, g => g.SlotTypeId == 1 && g.SdbId == 86851); // Heavy Machine Gun
        Assert.Contains(created.Gear, g => g.SlotTypeId == 2 && g.SdbId == 87800); // Shotgun
        Assert.Contains(created.Gear, g => g.SlotTypeId == 6 && g.SdbId == 125199); // Accord Mortar
        Assert.Contains(created.Gear, g => g.SlotTypeId == 7 && g.SdbId == 90493); // Heavy Armor
        Assert.Contains(created.Gear, g => g.SlotTypeId == 11 && g.SdbId == 75873); // Dreadnaught Jumpjets
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_Biotech_HasAuthenticStartingGear()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "BiotechDoc",
            Gender = "female",
            StartClassId = 75774 // Biotech
        });

        Assert.NotNull(created.Gear);
        Assert.Contains(created.Gear, g => g.SlotTypeId == 1 && g.SdbId == 87028); // Bio Spitter
        Assert.Contains(created.Gear, g => g.SlotTypeId == 2 && g.SdbId == 87918); // SMG
        Assert.Contains(created.Gear, g => g.SlotTypeId == 6 && g.SdbId == 89124); // Accord Chemical Sprayer
        Assert.Contains(created.Gear, g => g.SlotTypeId == 7 && g.SdbId == 123271); // Healing Wave
        Assert.Contains(created.Gear, g => g.SlotTypeId == 11 && g.SdbId == 75874); // Biotech Jumpjets
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_Engineer_HasAuthenticStartingGear()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "EngiBuilder",
            Gender = "male",
            StartClassId = 75775 // Engineer
        });

        Assert.NotNull(created.Gear);
        Assert.Contains(created.Gear, g => g.SlotTypeId == 1 && g.SdbId == 87386); // Sticky Grenade Launcher
        Assert.Contains(created.Gear, g => g.SlotTypeId == 2 && g.SdbId == 87978); // Burst Rifle
        Assert.Contains(created.Gear, g => g.SlotTypeId == 6 && g.SdbId == 91559); // Anti-Personnel Turret
        Assert.Contains(created.Gear, g => g.SlotTypeId == 7 && g.SdbId == 91394); // Deployable Shield
        Assert.Contains(created.Gear, g => g.SlotTypeId == 11 && g.SdbId == 31344); // Engineer Jumpjets
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_Recon_HasAuthenticStartingGear()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "ReconSniper",
            Gender = "female",
            StartClassId = 75773 // Recon
        });

        Assert.NotNull(created.Gear);
        Assert.Contains(created.Gear, g => g.SlotTypeId == 1 && g.SdbId == 86969); // Sniper Rifle
        Assert.Contains(created.Gear, g => g.SlotTypeId == 2 && g.SdbId == 87918); // SMG
        Assert.Contains(created.Gear, g => g.SlotTypeId == 6 && g.SdbId == 91770); // Accord Artillery Strike
        Assert.Contains(created.Gear, g => g.SlotTypeId == 7 && g.SdbId == 91662); // Decoy
        Assert.Contains(created.Gear, g => g.SlotTypeId == 11 && g.SdbId == 75876); // Recon Jumpjets
    }

    [Fact]
    public void CharactersRepository_CreateCharacter_SpawnPointAnchoredOnSolidGround()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "SpawnTestChar",
            Gender = "male",
            StartClassId = 76164
        });

        Assert.Equal(448u, created.LastZoneId);
        Assert.Equal(-380.0f, created.LastPosX);
        Assert.Equal(-428.0f, created.LastPosY);
        Assert.True(created.LastPosZ >= 428.0f && created.LastPosZ <= 430.0f, "Spawn Z should be on solid ground at Copacabana");
    }

    [Fact]
    public void HardcodedCharacterData_GetCanonicalLoadoutId_IsDeterministicAndPredictable()
    {
        Assert.Equal(25772, GameServer.Data.HardcodedCharacterData.GetCanonicalLoadoutId(75772));
        Assert.Equal(26164, GameServer.Data.HardcodedCharacterData.GetCanonicalLoadoutId(76164));
        Assert.Equal(25774, GameServer.Data.HardcodedCharacterData.GetCanonicalLoadoutId(75774));
        Assert.Equal(25775, GameServer.Data.HardcodedCharacterData.GetCanonicalLoadoutId(75775));
        Assert.Equal(25773, GameServer.Data.HardcodedCharacterData.GetCanonicalLoadoutId(75773));
        Assert.Equal(26331, GameServer.Data.HardcodedCharacterData.GetCanonicalLoadoutId(76331));
    }

    [Fact]
    public void LocalCharacterPersistence_SaveCharacterSession_PersistsPositionZoneAndHealth()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "SessionSaveChar",
            Gender = "male",
            StartClassId = 76164
        });

        Assert.NotNull(created);
        var originalTimePlayed = created.TimePlayedSecs;

        GameServer.Data.LocalCharacterPersistence.CustomStoragePath = _testDbPath;
        try
        {
            bool saved = GameServer.Data.LocalCharacterPersistence.SaveCharacterSession(
                created.CharacterGuid,
                zoneId: 448,
                outpostId: 17,
                additionalTimePlayedSecs: 300,
                posX: -123.4f,
                posY: 567.8f,
                posZ: 432.1f,
                currentHealth: 16500);

            Assert.True(saved);

            var reloaded = GameServer.Data.LocalCharacterPersistence.LoadCharacter(created.CharacterGuid);
            Assert.NotNull(reloaded);
            Assert.Equal(448u, reloaded.LastZoneId);
            Assert.Equal(-123.4f, reloaded.LastPosX, 0.01f);
            Assert.Equal(567.8f, reloaded.LastPosY, 0.01f);
            Assert.Equal(432.1f, reloaded.LastPosZ, 0.01f);
            Assert.Equal(16500u, reloaded.CurrentHealth);
            Assert.Equal(originalTimePlayed + 300, reloaded.TimePlayedSecs);
        }
        finally
        {
            GameServer.Data.LocalCharacterPersistence.CustomStoragePath = null;
        }
    }
}




