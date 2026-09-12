#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Models.Base;

namespace WebHost.ClientApi.Characters;

public class CharactersRepository : ICharactersRepository
{
    private static readonly object FileLock = new();
    private static readonly ConcurrentDictionary<ulong, Character> CustomCharacters = new();
    private static bool _initialized;

    private readonly string _storagePath;

    public CharactersRepository()
    {
        var appData = AppDomain.CurrentDomain.BaseDirectory;
        var dir = Path.Combine(appData, "ServerData");
        Directory.CreateDirectory(dir);
        _storagePath = Path.Combine(dir, "characters.json");

        Initialize();
    }

    public CharactersRepository(string storagePath)
    {
        _storagePath = storagePath;
        var dir = Path.GetDirectoryName(storagePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        Initialize();
    }

    public CharactersList GetCharacters()
    {
        var list = new List<Character>();

        // Custom player characters first
        foreach (var c in CustomCharacters.Values.Where(c => c.IsActive))
        {
            list.Add(c);
        }

        // Add zone warp dev characters
        list.AddRange(GetDevZoneCharacters());

        return new CharactersList
        {
            Characters = list,
            IsDev = false,
            RbBalance = 1000,
            NameChangeCost = 100
        };
    }

    public CharactersList GetPlayerCharacters()
    {
        // Only custom (player-created) characters — no dev zone warp entries.
        // The client crashes when processing more than ~10 character plates.
        var list = CustomCharacters.Values
            .Where(c => c.IsActive)
            .ToList();

        return new CharactersList
        {
            Characters = list,
            IsDev = false,
            RbBalance = 1000,
            NameChangeCost = 100
        };
    }


    public Character? GetCharacter(ulong characterGuid)
    {
        if (CustomCharacters.TryGetValue(characterGuid, out var c))
        {
            return c;
        }

        return GetDevZoneCharacters().FirstOrDefault(z => z.CharacterGuid == characterGuid);
    }

    public Character CreateCharacter(CharacterCreate createData)
    {
        ulong newGuid = GenerateCharacterGuid();
        int genderId = string.Equals(createData.Gender, "female", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        int frameSdbId = createData.StartClassId > 0 ? createData.StartClassId : 76331;

        var character = new Character
        {
            CharacterGuid = newGuid,
            Name = createData.Name,
            UniqueName = createData.Name.ToUpperInvariant(),
            IsDev = createData.IsDev,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            TitleId = 0,
            TimePlayedSecs = 0,
            NeedsNameChange = false,
            MaxFrameLevel = 1,
            FrameSdbId = frameSdbId,
            CurrentLevel = 1,
            Gender = genderId,
            CurrentGender = genderId == 1 ? "female" : "male",
            EliteRank = 0,
            LastSeenAt = DateTime.UtcNow,
            Race = "human",
            ExpiresIn = 0,
            Migrations = [],
            Visuals = new Visuals
            {
                Id = 0,
                Race = 0,
                Gender = genderId,
                SkinColor = new ColoredItem { Id = createData.SkinColorId, Value = new ColorValue { Color = 4294930822 } },
                VoiceSet = new Item { Id = createData.VoiceSet },
                Head = new Item { Id = createData.Head },
                EyeColor = new ColoredItem { Id = createData.EyeColorId, Value = new ColorValue { Color = 1633685600 } },
                LipColor = new ColoredItem { Id = 1, Value = new ColorValue { Color = 4294903873 } },
                HairColor = new ColoredItem { Id = createData.HairColorId, Value = new ColorValue { Color = 1917780001 } },
                FacialHairColor = new ColoredItem { Id = createData.HairColorId, Value = new ColorValue { Color = 1917780001 } },
                HeadAccessories = [new() { Id = createData.HeadAccessoryA, Value = new ColorValue { Color = 1211031763 } }],
                Ornaments = [],
                Eyes = new Item { Id = 10001 },
                Hair = new HairItem { Id = 10113, Color = new ColorItem { Id = createData.HairColorId, Value = 1917780001 } },
                FacialHair = new HairItem { Id = 0, Color = new ColorItem { Id = 77187, Value = 1518862368 } },
                Glider = new Item { Id = 0 },
                Vehicle = new Item { Id = 0 },
                Decals = [],
                WarpaintId = 143225,
                Warpaint = [4216738474, 0, 4216717312, 418250752, 1525350400, 4162844703, 4162844703],
                Decalgradients = [],
                WarpaintPatterns = [],
                VisualOverrides = []
            },
            Gear = GetDefaultStartingGear(),
            BagItems = GetDefaultStartingBag(newGuid),
            Resources = GetDefaultStartingResources(newGuid, 10000),
            Crystite = 10000,
            RedBeans = 100
        };

        CustomCharacters[newGuid] = character;
        SaveToFile();

        return character;
    }

    public bool DeleteCharacter(ulong characterGuid)
    {
        if (CustomCharacters.TryGetValue(characterGuid, out var c))
        {
            c.IsActive = false;
            SaveToFile();
            return true;
        }

        return false;
    }

    public bool IsNameAvailable(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length < 3 || name.Length > 20)
        {
            return false;
        }

        return !CustomCharacters.Values.Any(c => c.IsActive && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public InventoriesBag GetBag(ulong characterGuid)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return new InventoriesBag { Items = Array.Empty<Items>(), Resources = Array.Empty<Resources>() };
        }

        if (character.BagItems == null || character.BagItems.Count == 0)
        {
            character.BagItems = GetDefaultStartingBag(characterGuid);
        }

        if (character.Resources == null || character.Resources.Count == 0)
        {
            character.Resources = GetDefaultStartingResources(characterGuid, character.Crystite > 0 ? character.Crystite : 10000);
        }

        return new InventoriesBag
        {
            Items = character.BagItems.ToArray(),
            Resources = character.Resources.ToArray()
        };
    }

    public IEnumerable<Items> GetGearItems(ulong characterGuid)
    {
        var character = GetCharacter(characterGuid);
        if (character == null || character.Gear == null)
        {
            return [];
        }

        var items = new List<Items>();
        foreach (var gear in character.Gear)
        {
            items.Add(new Items
            {
                ItemId = (ulong)gear.ItemGuid,
                ItemSdbId = (uint)gear.SdbId,
                OwnerGuid = characterGuid,
                CharacterGuid = characterGuid,
                TypeCode = 244,
                Quality = 500,
                BoundToOwner = true,
                CreatedAt = character.CreatedAt.ToString("o"),
                UpdatedAt = DateTime.UtcNow.ToString("o"),
                Durability = new Durability { Current = 1000, Pool = 0 }
            });
        }

        return items;
    }

    public bool UpdateGear(ulong characterGuid, IEnumerable<Gear> gear)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        character.Gear = gear;
        if (CustomCharacters.ContainsKey(characterGuid))
        {
            SaveToFile();
        }

        return true;
    }

    public bool AddBagItem(ulong characterGuid, Items item)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        character.BagItems ??= [];
        character.BagItems.Add(item);
        if (CustomCharacters.ContainsKey(characterGuid))
        {
            SaveToFile();
        }

        return true;
    }

    public bool ConsumeBagItem(ulong characterGuid, uint sdbId, uint quantity = 1)
    {
        var character = GetCharacter(characterGuid);
        if (character == null || character.BagItems == null)
        {
            return false;
        }

        var toRemove = character.BagItems.Where(i => i.ItemSdbId == sdbId).Take((int)quantity).ToList();
        if (toRemove.Count < quantity)
        {
            return false;
        }

        foreach (var item in toRemove)
        {
            character.BagItems.Remove(item);
        }

        if (CustomCharacters.ContainsKey(characterGuid))
        {
            SaveToFile();
        }

        return true;
    }

    public bool UpdateCurrencies(ulong characterGuid, uint crystite, uint redBeans)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        character.Crystite = crystite;
        character.RedBeans = redBeans;
        var crystiteResource = character.Resources?.FirstOrDefault(r => r.ItemSdbId == 78007);
        if (crystiteResource != null)
        {
            crystiteResource.Quantity = crystite;
        }

        if (CustomCharacters.ContainsKey(characterGuid))
        {
            SaveToFile();
        }

        return true;
    }

    public bool SaveCharacterSession(ulong characterGuid, int additionalTimePlayedSecs, float x, float y, float z, uint zoneId, uint health, uint experience)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        if (additionalTimePlayedSecs > 0)
        {
            character.TimePlayedSecs += additionalTimePlayedSecs;
        }

        character.LastSeenAt = DateTime.UtcNow;
        character.LastPosX = x;
        character.LastPosY = y;
        character.LastPosZ = z;
        if (zoneId > 0)
        {
            character.LastZoneId = zoneId;
        }

        if (health > 0)
        {
            character.CurrentHealth = health;
        }

        if (experience > 0)
        {
            character.Experience = experience;
        }

        if (CustomCharacters.ContainsKey(characterGuid))
        {
            SaveToFile();
        }

        return true;
    }

    private static ulong GenerateCharacterGuid()
    {
        var rand = new Random();
        var bytes = new byte[8];
        rand.NextBytes(bytes);

        // Ensure non-zero and distinct from dev zone mask
        ulong guid = BitConverter.ToUInt64(bytes) & 0x7FFFFFFFFFFFFFFF;
        return guid == 0 ? 0x4658281c142e9f01ul : guid;
    }

    private static Character CreateDefaultCharacter(string name, ulong guid)
    {
        return new Character
        {
            CharacterGuid = guid,
            Name = name,
            UniqueName = name.ToUpperInvariant(),
            IsDev = false,
            IsActive = true,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            TitleId = 117,
            TimePlayedSecs = 3600,
            NeedsNameChange = false,
            MaxFrameLevel = 10,
            FrameSdbId = 76331,
            CurrentLevel = 10,
            Gender = 0,
            CurrentGender = "male",
            EliteRank = 0,
            LastSeenAt = DateTime.UtcNow,
            Race = "human",
            ExpiresIn = 0,
            Migrations = [],
            Visuals = new Visuals
            {
                Id = 0,
                Race = 0,
                Gender = 0,
                SkinColor = new ColoredItem { Id = 118969, Value = new ColorValue { Color = 4294930822 } },
                VoiceSet = new Item { Id = 1033 },
                Head = new Item { Id = 10026 },
                EyeColor = new ColoredItem { Id = 118980, Value = new ColorValue { Color = 1633685600 } },
                LipColor = new ColoredItem { Id = 1, Value = new ColorValue { Color = 4294903873 } },
                HairColor = new ColoredItem { Id = 77193, Value = new ColorValue { Color = 1917780001 } },
                FacialHairColor = new ColoredItem { Id = 77193, Value = new ColorValue { Color = 1917780001 } },
                HeadAccessories = [new() { Id = 10117, Value = new ColorValue { Color = 1211031763 } }],
                Ornaments = [],
                Eyes = new Item { Id = 10001 },
                Hair = new HairItem { Id = 10113, Color = new ColorItem { Id = 77193, Value = 1917780001 } },
                FacialHair = new HairItem { Id = 0, Color = new ColorItem { Id = 77187, Value = 1518862368 } },
                Glider = new Item { Id = 0 },
                Vehicle = new Item { Id = 0 },
                Decals = [],
                WarpaintId = 143225,
                Warpaint = [4216738474, 0, 4216717312, 418250752, 1525350400, 4162844703, 4162844703],
                Decalgradients = [],
                WarpaintPatterns = [],
                VisualOverrides = []
            },
            Gear = GetDefaultStartingGear(),
            BagItems = GetDefaultStartingBag(guid),
            Resources = GetDefaultStartingResources(guid, 10000),
            Crystite = 10000,
            RedBeans = 100
        };
    }

    private static List<Gear> GetDefaultStartingGear()
    {
        return
        [
            new() { SlotTypeId = 1, SdbId = 86969, ItemGuid = 5068916056568384765 },
            new() { SlotTypeId = 2, SdbId = 87918, ItemGuid = 5068916056568385021 },
            new() { SlotTypeId = 6, SdbId = 91770, ItemGuid = 5068923373180718589 },
            new() { SlotTypeId = 116, SdbId = 126000, ItemGuid = 5068916056568385277 },
            new() { SlotTypeId = 122, SdbId = 129359, ItemGuid = 5068916056568385533 },
            new() { SlotTypeId = 126, SdbId = 127501, ItemGuid = 5068916056568385789 },
            new() { SlotTypeId = 127, SdbId = 128271, ItemGuid = 5068916056568386045 },
            new() { SlotTypeId = 128, SdbId = 126731, ItemGuid = 5068916056568386301 },
            new() { SlotTypeId = 129, SdbId = 129067, ItemGuid = 5068916056568386557 }
        ];
    }

    private static List<Items> GetDefaultStartingBag(ulong characterGuid)
    {
        var now = DateTime.UtcNow.ToString("o");
        return
        [
            new Items
            {
                ItemId = 1536337344062485245,
                ItemSdbId = 84238,
                OwnerGuid = characterGuid,
                TypeCode = 248,
                Quality = 0,
                CharacterGuid = characterGuid,
                BoundToOwner = false,
                CreatedAt = now,
                UpdatedAt = now
            },
            new Items
            {
                ItemId = 2256965954967900669,
                ItemSdbId = 79789,
                OwnerGuid = characterGuid,
                TypeCode = 248,
                Quality = 0,
                CharacterGuid = characterGuid,
                BoundToOwner = false,
                CreatedAt = now,
                UpdatedAt = now,
                CreatorGuid = characterGuid
            },
            new Items
            {
                ItemId = 8885818829252295677,
                ItemSdbId = 30346,
                OwnerGuid = characterGuid,
                TypeCode = 248,
                Quality = 685,
                CharacterGuid = characterGuid,
                BoundToOwner = false,
                CreatedAt = now,
                UpdatedAt = now,
                CreatorGuid = characterGuid
            }
        ];
    }

    private static List<Resources> GetDefaultStartingResources(ulong characterGuid, uint crystiteAmount)
    {
        return
        [
            new Resources { ItemSdbId = 78007, OwnerGuid = characterGuid, ResourceType = "0", Quantity = crystiteAmount },
            new Resources { ItemSdbId = 75269, OwnerGuid = characterGuid, ResourceType = "0", Quantity = 50 },
            new Resources { ItemSdbId = 77343, OwnerGuid = characterGuid, ResourceType = "0", Quantity = 25 },
            new Resources { ItemSdbId = 77344, OwnerGuid = characterGuid, ResourceType = "0", Quantity = 10 }
        ];
    }

    private static List<Character> GetDevZoneCharacters()
    {
        return
        [
            CreateDefaultCharacter("M22 Homecoming", 0x99aabbccddee0000 + 1181),
            CreateDefaultCharacter("M20 Razor Edge", 0x99aabbccddee0000 + 833),
            CreateDefaultCharacter("M19 Gatecrasher", 0x99aabbccddee0000 + 1171),
            CreateDefaultCharacter("M18 Vagrant Dawn", 0x99aabbccddee0000 + 1007),
            CreateDefaultCharacter("M17 SOS", 0x99aabbccddee0000 + 1151),
            CreateDefaultCharacter("M16 Unearthed", 0x99aabbccddee0000 + 864),
            CreateDefaultCharacter("M15 Agrievan", 0x99aabbccddee0000 + 803),
            CreateDefaultCharacter("M14 Icebreaker", 0x99aabbccddee0000 + 1008),
            CreateDefaultCharacter("M13 Accelerate", 0x99aabbccddee0000 + 1154),
            CreateDefaultCharacter("M12 Prison Break", 0x99aabbccddee0000 + 1155),
            CreateDefaultCharacter("M11 Consequence", 0x99aabbccddee0000 + 1114),
            CreateDefaultCharacter("M10 Off the Grid", 0x99aabbccddee0000 + 1106),
            CreateDefaultCharacter("M09 Taken", 0x99aabbccddee0000 + 1099),
            CreateDefaultCharacter("M08 Catch", 0x99aabbccddee0000 + 1134),
            CreateDefaultCharacter("M07 Trespass", 0x99aabbccddee0000 + 1101),
            CreateDefaultCharacter("M06 Safehouse", 0x99aabbccddee0000 + 1113),
            CreateDefaultCharacter("M05 No Exit", 0x99aabbccddee0000 + 1117),
            CreateDefaultCharacter("M04 Razorwind", 0x99aabbccddee0000 + 1102),
            CreateDefaultCharacter("M03 Crash Down", 0x99aabbccddee0000 + 1003),
            CreateDefaultCharacter("M02 Bathsheba", 0x99aabbccddee0000 + 1104),
            CreateDefaultCharacter("M01 Shadow", 0x99aabbccddee0000 + 1100),
            CreateDefaultCharacter("OP3 ARES Team", 0x99aabbccddee0000 + 1089),
            CreateDefaultCharacter("OP2 High Tide", 0x99aabbccddee0000 + 1093),
            CreateDefaultCharacter("OP1 Miru", 0x99aabbccddee0000 + 1069),
            CreateDefaultCharacter("TDM Refinery", 0x99aabbccddee0000 + 1147),
            CreateDefaultCharacter("Omnidyne-M Stadium", 0x99aabbccddee0000 + 844),
            CreateDefaultCharacter("Holdout Jericho", 0x99aabbccddee0000 + 1163),
            CreateDefaultCharacter("R1 Defense of Dredge", 0x99aabbccddee0000 + 1173),
            CreateDefaultCharacter("Epicenter Melding Tornado", 0x99aabbccddee0000 + 805),
            CreateDefaultCharacter("Abyss Melding Tornado", 0x99aabbccddee0000 + 865),
            CreateDefaultCharacter("Cinerarium", 0x99aabbccddee0000 + 868),
            CreateDefaultCharacter("Danger Room", 0x99aabbccddee0000 + 1162),
            CreateDefaultCharacter("Baneclaw Lair", 0x99aabbccddee0000 + 1051),
            CreateDefaultCharacter("Battlelab", 0x99aabbccddee0000 + 1125),
            CreateDefaultCharacter("Nothing", 0x99aabbccddee0000 + 12),
            CreateDefaultCharacter("Diamond Head", 0x99aabbccddee0000 + 162),
            CreateDefaultCharacter("Sertao", 0x99aabbccddee0000 + 1030),
            CreateDefaultCharacter("New Eden", 0x99aabbccddee0000 + 448)
        ];
    }

    private void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        lock (FileLock)
        {
            if (_initialized)
            {
                return;
            }

            if (File.Exists(_storagePath))
            {
                try
                {
                    var json = File.ReadAllText(_storagePath);
                    var list = JsonSerializer.Deserialize<List<Character>>(json);
                    if (list != null)
                    {
                        foreach (var c in list)
                        {
                            CustomCharacters[c.CharacterGuid] = c;
                        }
                    }
                }
                catch
                {
                    // Fallback to default if file corrupt
                }
            }

            // If empty, create initial primary character matching default GameServer player GUID
            if (CustomCharacters.IsEmpty)
            {
                var primary = CreateDefaultCharacter("Ares Operative", 0x4658281c142e9f00ul);
                CustomCharacters[primary.CharacterGuid] = primary;
                SaveToFile();
            }

            _initialized = true;
        }
    }

    private void SaveToFile()
    {
        lock (FileLock)
        {
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true };
                var json = JsonSerializer.Serialize(CustomCharacters.Values.ToList(), options);
                File.WriteAllText(_storagePath, json);
            }
            catch
            {
                // Ignore transient write errors
            }
        }
    }
}