#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shared.Common.Visuals;
using WebHost.ClientApi.Characters.Models;
using WebHost.ClientApi.Models.Base;

namespace WebHost.ClientApi.Characters;

public class CharactersRepository : ICharactersRepository
{
    private static readonly object FileLock = new();
    private static readonly JsonSerializerOptions StorageReadOptions = new()
    {
        Converters = { new CharacterColorValueConverter(), new Models.DurabilityStorageConverter() }
    };
    // Cache state belongs to this storage file. Different repositories can use
    // distinct files (isolated servers/tests); a process-wide cache leaks rows.
    private readonly ConcurrentDictionary<ulong, Character> CustomCharacters = new();
    private bool _initialized;
    private DateTime _lastLoadedUtc = DateTime.MinValue;
    private long _lastLoadedLength = -1;

    private readonly string _storagePath;

    public CharactersRepository()
    {
        _storagePath = FindCanonicalStoragePath();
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

    public static string FindCanonicalStoragePath()
    {
        var envRoot = Environment.GetEnvironmentVariable("PIN_ROOT");
        if (!string.IsNullOrEmpty(envRoot) && Directory.Exists(envRoot))
        {
            var p = Path.Combine(envRoot, "ServerData", "characters.json");
            var d = Path.GetDirectoryName(p);
            if (!string.IsNullOrEmpty(d))
            {
                Directory.CreateDirectory(d);
            }

            return Path.GetFullPath(p);
        }

        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
            {
                var p = Path.Combine(dir.FullName, "ServerData", "characters.json");
                var d = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(d))
                {
                    Directory.CreateDirectory(d);
                }

                return Path.GetFullPath(p);
            }

            dir = dir.Parent;
        }

        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
            {
                var p = Path.Combine(dir.FullName, "ServerData", "characters.json");
                var d = Path.GetDirectoryName(p);
                if (!string.IsNullOrEmpty(d))
                {
                    Directory.CreateDirectory(d);
                }

                return Path.GetFullPath(p);
            }

            dir = dir.Parent;
        }

        var fallbackDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ServerData");
        Directory.CreateDirectory(fallbackDir);
        return Path.GetFullPath(Path.Combine(fallbackDir, "characters.json"));
    }

    public void ReloadFromDiskIfNeeded()
    {
        if (!File.Exists(_storagePath))
        {
            return;
        }

        var writeTime = File.GetLastWriteTimeUtc(_storagePath);
        if (writeTime == _lastLoadedUtc && new FileInfo(_storagePath).Length == _lastLoadedLength)
        {
            return;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            writeTime = File.GetLastWriteTimeUtc(_storagePath);
            if (writeTime == _lastLoadedUtc && new FileInfo(_storagePath).Length == _lastLoadedLength)
            {
                return;
            }

            try
            {
                var json = File.ReadAllText(_storagePath);
                var list = JsonSerializer.Deserialize<List<Character>>(json, StorageReadOptions);
                if (list != null)
                {
                    CustomCharacters.Clear();
                    foreach (var c in list)
                    {
                        EnsureCharacterVisualsSanitized(c);
                        CustomCharacters[c.CharacterGuid] = c;
                    }
                }

                _lastLoadedUtc = writeTime;
                _lastLoadedLength = new FileInfo(_storagePath).Length;
            }
            catch (Exception ex)
            {
                // File might be briefly locked during write, ignore transient error
                Console.Error.WriteLine($"[CharactersRepository] reload of {_storagePath} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    public CharactersList GetCharacters()
    {
        ReloadFromDiskIfNeeded();
        var list = new List<Character>();

        // Custom player characters first
        foreach (var c in CustomCharacters.Values.Where(c => c.IsActive))
        {
            EnsureCharacterVisualsSanitized(c);
            list.Add(c);
        }

        // Add zone warp dev characters
        foreach (var dev in GetDevZoneCharacters())
        {
            EnsureCharacterVisualsSanitized(dev);
            list.Add(dev);
        }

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
        ReloadFromDiskIfNeeded();

        // Only custom (player-created) characters — no dev zone warp entries.
        // The client crashes when processing more than ~10 character plates.
        var list = CustomCharacters.Values
            .Where(c => c.IsActive)
            .ToList();

        foreach (var c in list)
        {
            EnsureCharacterVisualsSanitized(c);
        }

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
        ReloadFromDiskIfNeeded();
        if (CustomCharacters.TryGetValue(characterGuid, out var c))
        {
            EnsureCharacterVisualsSanitized(c);
            return c;
        }

        var maskedGuid = characterGuid & 0xffffffffffffff00ul;
        if (CustomCharacters.TryGetValue(maskedGuid, out var cMasked))
        {
            EnsureCharacterVisualsSanitized(cMasked);
            return cMasked;
        }

        var activeCustom = CustomCharacters.Values.FirstOrDefault(ch => ch.IsActive);
        if (activeCustom != null && characterGuid > 1000000000000000ul)
        {
            EnsureCharacterVisualsSanitized(activeCustom);
            return activeCustom;
        }

        var devChar = GetDevZoneCharacters().FirstOrDefault(z => z.CharacterGuid == characterGuid);
        if (devChar != null)
        {
            EnsureCharacterVisualsSanitized(devChar);
        }

        return devChar;
    }

    public bool SetAccount(ulong characterGuid, string accountUid)
    {
        if (string.IsNullOrWhiteSpace(accountUid))
        {
            return false;
        }

        lock (FileLock)
        using (var fileLock = Shared.Common.CrossProcessFileLock.Acquire())
        {
            if (!fileLock.Acquired || !File.Exists(_storagePath))
            {
                return false;
            }

            // Read under the same mutex as every character writer; never trust cached ownership.
            // JsonNode preserves fields written by newer game-server versions.
            var disk = JsonNode.Parse(File.ReadAllText(_storagePath))?.AsArray()
                       ?? throw new InvalidDataException("Invalid character storage.");
            const ulong mask = 0xffffffffffffff00ul;
            var node = disk.FirstOrDefault(n => n != null &&
                (((ulong)n["CharacterGuid"]!) & mask) == (characterGuid & mask));
            if (node == null)
            {
                return false;
            }

            var owner = (string?)node["AccountUid"];
            if (!string.IsNullOrEmpty(owner) && owner != accountUid)
            {
                return false;
            }

            node["AccountUid"] = accountUid;
            // Materialize before committing, including legacy visual migration.
            var refreshed = disk.Deserialize<List<Character>>(StorageReadOptions)
                            ?? throw new InvalidDataException("Invalid character storage.");
            foreach (var character in refreshed)
            {
                EnsureCharacterVisualsSanitized(character);
            }
            var temporary = _storagePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, disk.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temporary, _storagePath, true);
            }
            finally
            {
                File.Delete(temporary);
            }

            CustomCharacters.Clear();
            foreach (var character in refreshed)
            {
                CustomCharacters[character.CharacterGuid] = character;
            }
            _lastLoadedUtc = File.GetLastWriteTimeUtc(_storagePath);
            _lastLoadedLength = new FileInfo(_storagePath).Length;
            return true;
        }
    }

    public Character CreateCharacter(CharacterCreate createData)
    {
        ulong newGuid = GenerateCharacterGuid();
        int genderId = string.Equals(createData.Gender, "female", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        int frameSdbId = createData.StartClassId > 0 ? createData.StartClassId : 76331;

        var (defWarpaintId, defWarpaintColors) = VisualPaletteResolver.GetDefaultWarpaint(frameSdbId);
        var skinColorVal = VisualPaletteResolver.ResolveSkinColor(createData.SkinColorId, genderId);
        var eyeColorVal = VisualPaletteResolver.ResolveEyeColor(createData.EyeColorId);
        var hairColorVal = VisualPaletteResolver.ResolveHairColor(createData.HairColorId);
        var lipColorVal = VisualPaletteResolver.ResolveLipColor(1);

        var character = new Character
        {
            CharacterGuid = newGuid,
            Name = createData.Name,
            UniqueName = createData.Name.ToUpperInvariant(),
            IsDev = false, // Release 2026-10-03: never from the client request.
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
                SkinColor = new ColoredItem { Id = createData.SkinColorId, Value = new ColorValue { Color = skinColorVal } },
                VoiceSet = new Item { Id = createData.VoiceSet },
                Head = new Item { Id = createData.Head > 0 ? createData.Head : (genderId == 1 ? 10026 : 10002) }, // QA 2026-10-06: head 0 = faceless character
                EyeColor = new ColoredItem { Id = createData.EyeColorId, Value = new ColorValue { Color = eyeColorVal } },
                LipColor = new ColoredItem { Id = 1, Value = new ColorValue { Color = lipColorVal } },
                HairColor = new ColoredItem { Id = createData.HairColorId, Value = new ColorValue { Color = hairColorVal } },
                FacialHairColor = new ColoredItem { Id = createData.HairColorId, Value = new ColorValue { Color = hairColorVal } },
                HeadAccessories = [new() { Id = createData.HeadAccessoryA > 0 ? createData.HeadAccessoryA : (genderId == 1 ? 10117 : 10089), Value = new ColorValue { Color = 1211031763 } }],
                Ornaments = [],
                Eyes = new Item { Id = 10001 },
                Hair = new HairItem { Id = createData.HeadAccessoryA > 0 ? createData.HeadAccessoryA : (genderId == 1 ? 10113 : 10089), Color = new ColorItem { Id = createData.HairColorId, Value = hairColorVal } },
                FacialHair = new HairItem { Id = 0, Color = new ColorItem { Id = 77187, Value = VisualPaletteResolver.ResolveHairColor(77187) } },
                Glider = new Item { Id = 0 },
                Vehicle = new Item { Id = 0 },
                Decals = [],
                WarpaintId = defWarpaintId,
                Warpaint = defWarpaintColors,
                Decalgradients = [],
                WarpaintPatterns = [],
                VisualOverrides = []
            },
            Gear = GetDefaultStartingGear(frameSdbId),
            BagItems = GetDefaultStartingBag(newGuid),
            InventorySchema = 1,
            Resources = GetDefaultStartingResources(newGuid, 10000),
            Crystite = 10000,
            RedBeans = 100,
            LastPosX = -380.0f,
            LastPosY = -428.0f,
            LastPosZ = 428.5f,
            LastZoneId = 448
        };

        foreach (var existing in CustomCharacters.Values.Where(c => string.Equals(c.Name, createData.Name, StringComparison.OrdinalIgnoreCase)))
        {
            existing.IsActive = false;
        }

        CustomCharacters[newGuid] = character;
        SaveToFile(newGuid);

        return character;
    }

    public bool DeleteCharacter(ulong characterGuid)
    {
        ReloadFromDiskIfNeeded();
        if (CustomCharacters.TryGetValue(characterGuid, out var c))
        {
            c.IsActive = false;
            SaveToFile(characterGuid);
            return true;
        }

        return false;
    }

    public bool IsNameAvailable(string name)
    {
        ReloadFromDiskIfNeeded();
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

        if (character.InventorySchema < 1 && (character.BagItems == null || character.BagItems.Count == 0))
        {
            character.BagItems = GetDefaultStartingBag(characterGuid);
        }

        if (character.InventorySchema < 1 && (character.Resources == null || character.Resources.Count == 0))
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
        if (character == null)
        {
            return [];
        }

        if (character.InventorySchema < 1 && (character.Gear == null || !character.Gear.Any() || (character.FrameSdbId != 75773 && character.Gear.Any(g => g.SlotTypeId == 1 && g.SdbId == 86969))))
        {
            character.Gear = GetDefaultStartingGear(character.FrameSdbId);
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
        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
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
        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
        }

        return true;
    }

    public bool AddBagItems(ulong characterGuid, IEnumerable<Items> items)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        character.BagItems ??= [];
        foreach (var item in items)
        {
            character.BagItems.Add(item);
        }
        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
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

        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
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

        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
        }

        return true;
    }

    public bool UpdateVisuals(ulong characterGuid, Visuals visuals, int? gender = null)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        character.Visuals = visuals;
        if (gender.HasValue)
        {
            character.Gender = gender.Value;
            character.CurrentGender = gender.Value == 1 ? "female" : "male";
        }

        EnsureCharacterVisualsSanitized(character);

        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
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

        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
        }

        return true;
    }

    public bool UpdateCharacterFrame(ulong characterGuid, int frameSdbId)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        character.FrameSdbId = frameSdbId;
        character.LastSeenAt = DateTime.UtcNow;

        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
        }

        return true;
    }

    public bool SaveFramePerks(ulong characterGuid, string frameId, List<uint> perks)
    {
        var character = GetCharacter(characterGuid);
        if (character == null)
        {
            return false;
        }

        character.FramePerks ??= new();
        character.FramePerks[frameId] = perks ?? [];

        if (CustomCharacters.ContainsKey(character.CharacterGuid))
        {
            SaveToFile(characterGuid);
        }

        return true;
    }

    public List<uint> GetFramePerks(ulong characterGuid, string frameId)
    {
        var character = GetCharacter(characterGuid);
        if (character != null && character.FramePerks != null && character.FramePerks.TryGetValue(frameId, out var perks))
        {
            return perks;
        }

        return [];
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
                SkinColor = new ColoredItem { Id = 77178, Value = new ColorValue { Color = VisualPaletteResolver.ResolveSkinColor(77178, 0) } },
                VoiceSet = new Item { Id = 1033 },
                Head = new Item { Id = 10002 },
                EyeColor = new ColoredItem { Id = 77182, Value = new ColorValue { Color = VisualPaletteResolver.ResolveEyeColor(77182) } },
                LipColor = new ColoredItem { Id = 1, Value = new ColorValue { Color = VisualPaletteResolver.ResolveLipColor(1) } },
                HairColor = new ColoredItem { Id = 77187, Value = new ColorValue { Color = VisualPaletteResolver.ResolveHairColor(77187) } },
                FacialHairColor = new ColoredItem { Id = 77187, Value = new ColorValue { Color = VisualPaletteResolver.ResolveHairColor(77187) } },
                HeadAccessories = [new() { Id = 10089, Value = new ColorValue { Color = 1211031763 } }],
                Ornaments = [],
                Eyes = new Item { Id = 10001 },
                Hair = new HairItem { Id = 10089, Color = new ColorItem { Id = 77187, Value = VisualPaletteResolver.ResolveHairColor(77187) } },
                FacialHair = new HairItem { Id = 0, Color = new ColorItem { Id = 77187, Value = VisualPaletteResolver.ResolveHairColor(77187) } },
                Glider = new Item { Id = 0 },
                Vehicle = new Item { Id = 0 },
                Decals = [],
                WarpaintId = 82666,
                Warpaint = VisualPaletteResolver.GetDefaultWarpaint(76331).Colors,
                Decalgradients = [],
                WarpaintPatterns = [],
                VisualOverrides = []
            },
            Gear = GetDefaultStartingGear(76331),
            BagItems = GetDefaultStartingBag(guid),
            Resources = GetDefaultStartingResources(guid, 10000),
            Crystite = 10000,
            RedBeans = 100
        };
    }

    private static void EnsureCharacterVisualsSanitized(Character? c)
    {
        if (c == null)
        {
            return;
        }

        if (string.IsNullOrEmpty(c.CurrentGender))
        {
            c.CurrentGender = c.Gender == 1 ? "female" : "male";
        }

        if (c.CreatedAt == default)
        {
            c.CreatedAt = DateTime.UtcNow;
        }

        if (string.IsNullOrEmpty(c.Race))
        {
            c.Race = "human";
        }

        if (c.LastZoneId == 0 && c.LastPosX == 0 && c.LastPosY == 0 && c.LastPosZ == 0)
        {
            c.LastZoneId = 448;
            c.LastPosX = -380.0f;
            c.LastPosY = -428.0f;
            c.LastPosZ = 428.5f;
        }

        c.Migrations ??= [];
        if (c.InventorySchema < 1 && (c.Gear == null || !c.Gear.Any() || (c.FrameSdbId != 75773 && c.Gear.Any(g => g.SlotTypeId == 1 && g.SdbId == 86969))))
        {
            c.Gear = GetDefaultStartingGear(c.FrameSdbId);
        }
        if (c.InventorySchema < 1 && (c.BagItems == null || c.BagItems.Count == 0))
        {
            c.BagItems = GetDefaultStartingBag(c.CharacterGuid);
        }
        if (c.InventorySchema < 1 && (c.Resources == null || c.Resources.Count == 0))
        {
            c.Resources = GetDefaultStartingResources(c.CharacterGuid, c.Crystite > 0 ? c.Crystite : 10000);
        }
        // An empty authoritative snapshot is valid (sold/consumed/unequipped), not a request for starter grants.
        c.Gear ??= [];
        c.BagItems ??= [];
        c.Resources ??= [];
        c.FramePerks ??= new();

        c.Visuals ??= new Visuals();

        var defSkinId = c.Gender == 1 ? 118970 : 77178;
        var skinPalId = c.Visuals.SkinColor?.Id > 0 ? c.Visuals.SkinColor.Id : defSkinId;
        var skinCol = VisualPaletteResolver.ResolveSkinColor(skinPalId, c.Gender);

        c.Visuals.SkinColor ??= new ColoredItem { Id = defSkinId, Value = new ColorValue { Color = skinCol } };
        c.Visuals.SkinColor.Value ??= new ColorValue { Color = skinCol };
        if (c.Visuals.SkinColor.Value.Color == VisualPaletteResolver.DummyPinkSkinColor)
        {
            c.Visuals.SkinColor.Value.Color = skinCol;
        }

        var lipCol = VisualPaletteResolver.ResolveLipColor(1);
        c.Visuals.LipColor ??= new ColoredItem { Id = 1, Value = new ColorValue { Color = lipCol } };
        c.Visuals.LipColor.Value ??= new ColorValue { Color = lipCol };

        var defEyeId = c.Gender == 1 ? 118980 : 77182;
        var eyePalId = c.Visuals.EyeColor?.Id > 0 ? c.Visuals.EyeColor.Id : defEyeId;
        var eyeCol = VisualPaletteResolver.ResolveEyeColor(eyePalId);
        c.Visuals.EyeColor ??= new ColoredItem { Id = defEyeId, Value = new ColorValue { Color = eyeCol } };
        c.Visuals.EyeColor.Value ??= new ColorValue { Color = eyeCol };

        var defHairId = c.Gender == 1 ? 77193 : 77187;
        var hairPalId = c.Visuals.HairColor?.Id > 0 ? c.Visuals.HairColor.Id : defHairId;
        var hairCol = VisualPaletteResolver.ResolveHairColor(hairPalId);
        c.Visuals.HairColor ??= new ColoredItem { Id = defHairId, Value = new ColorValue { Color = hairCol } };
        c.Visuals.HairColor.Value ??= new ColorValue { Color = hairCol };

        var facialHairPalId = c.Visuals.FacialHairColor?.Id > 0 ? c.Visuals.FacialHairColor.Id : defHairId;
        var facialHairCol = VisualPaletteResolver.ResolveHairColor(facialHairPalId);
        c.Visuals.FacialHairColor ??= new ColoredItem { Id = defHairId, Value = new ColorValue { Color = facialHairCol } };
        c.Visuals.FacialHairColor.Value ??= new ColorValue { Color = facialHairCol };

        c.Visuals.Head ??= new Item { Id = c.Gender == 1 ? 10026 : 10002 };
        if (c.Visuals.Head.Id <= 0)
        {
            // QA 2026-10-06: characters created without a head id (0) had no face in game.
            c.Visuals.Head.Id = c.Gender == 1 ? 10026 : 10002;
        }

        c.Visuals.Eyes ??= new Item { Id = 10001 };
        c.Visuals.VoiceSet ??= new Item { Id = c.Gender == 1 ? 1033 : 1001 };

        int hairId = c.Gender == 1 ? 10113 : 10089;
        if (c.Visuals.HeadAccessories != null)
        {
            var firstAcc = c.Visuals.HeadAccessories.FirstOrDefault();
            if (firstAcc != null && firstAcc.Id > 0)
            {
                hairId = firstAcc.Id;
            }
        }

        c.Visuals.Hair ??= new HairItem
        {
            Id = hairId,
            Color = new ColorItem
            {
                Id = c.Visuals.HairColor?.Id ?? defHairId,
                Value = c.Visuals.HairColor?.Value?.Color ?? hairCol
            }
        };
        c.Visuals.Hair.Color ??= new ColorItem
        {
            Id = c.Visuals.HairColor?.Id ?? defHairId,
            Value = c.Visuals.HairColor?.Value?.Color ?? hairCol
        };

        c.Visuals.FacialHair ??= new HairItem
        {
            Id = 0,
            Color = new ColorItem
            {
                Id = 77187,
                Value = VisualPaletteResolver.ResolveHairColor(77187)
            }
        };
        c.Visuals.FacialHair.Color ??= new ColorItem
        {
            Id = 77187,
            Value = VisualPaletteResolver.ResolveHairColor(77187)
        };

        c.Visuals.Glider ??= new Item { Id = 0 };
        c.Visuals.Vehicle ??= new Item { Id = 0 };
        var headAccessoriesList = c.Visuals.HeadAccessories?.ToList() ?? [];
        if (headAccessoriesList.Count == 0 && (c.Visuals.Hair == null || c.Visuals.Hair.Id > 0))
        {
            headAccessoriesList.Add(new ColoredItem { Id = c.Gender == 1 ? 10113 : 10089, Value = new ColorValue { Color = 1211031763 } });
        }
        else
        {
            foreach (var acc in headAccessoriesList)
            {
                acc.Value ??= new ColorValue { Color = 1211031763 };
            }
        }

        c.Visuals.HeadAccessories = headAccessoriesList;
        c.Visuals.Ornaments ??= [];
        c.Visuals.Decals ??= [];
        c.Visuals.Decalgradients ??= [];
        c.Visuals.WarpaintPatterns ??= [];
        c.Visuals.VisualOverrides ??= [];

        var (defWarpaintId, defWarpaintColors) = VisualPaletteResolver.GetDefaultWarpaint(c.FrameSdbId > 0 ? c.FrameSdbId : 76331);
        if (c.Visuals.WarpaintId == 0 || VisualPaletteResolver.IsDummyPinkWarpaint(c.Visuals.Warpaint, c.Visuals.WarpaintId))
        {
            c.Visuals.WarpaintId = defWarpaintId;
            c.Visuals.Warpaint = defWarpaintColors;
        }
        else
        {
            c.Visuals.Warpaint ??= defWarpaintColors;
        }
    }

    public static List<Gear> GetDefaultStartingGear(int frameSdbId = 75773)
    {
        static long MakeItemGuid(int frameId, byte slot) => (long)(0x4646000000000000ul | ((ulong)(uint)frameId << 16) | slot);

        int primary;
        int secondary;
        int hkm;
        int ability1;
        int backpack;
        int auxWeapon;

        switch (frameSdbId)
        {
            case 75772: // Dreadnaught
                primary = 86851;
                secondary = 87800;
                hkm = 125199;
                ability1 = 90493;
                backpack = 75873;
                auxWeapon = 129505;
                break;
            case 76164: // Assault
                primary = 86742;
                secondary = 87741;
                hkm = 88491;
                ability1 = 88039;
                backpack = 75877;
                auxWeapon = 129213;
                break;
            case 75774: // Biotech
                primary = 87028;
                secondary = 87918;
                hkm = 89124;
                ability1 = 123271;
                backpack = 75874;
                auxWeapon = 129213;
                break;
            case 75775: // Engineer
                primary = 87386;
                secondary = 87978;
                hkm = 91559;
                ability1 = 91394;
                backpack = 31344;
                auxWeapon = 129359;
                break;
            case 76331: // Mammoth
                primary = 86851;
                secondary = 87800;
                hkm = 125199;
                ability1 = 90493;
                backpack = 75873;
                auxWeapon = 129505;
                break;
            case 75773: // Recon
            default:
                primary = 86969;
                secondary = 87918;
                hkm = 91770;
                ability1 = 91662;
                backpack = 75876;
                auxWeapon = 129359;
                break;
        }

        return
        [
            new() { SlotTypeId = 1, SdbId = primary, ItemGuid = MakeItemGuid(frameSdbId, 1) },
            new() { SlotTypeId = 2, SdbId = secondary, ItemGuid = MakeItemGuid(frameSdbId, 2) },
            new() { SlotTypeId = 6, SdbId = hkm, ItemGuid = MakeItemGuid(frameSdbId, 6) },
            new() { SlotTypeId = 7, SdbId = ability1, ItemGuid = MakeItemGuid(frameSdbId, 7) },
            new() { SlotTypeId = 11, SdbId = backpack, ItemGuid = MakeItemGuid(frameSdbId, 11) },
            new() { SlotTypeId = 116, SdbId = 126000, ItemGuid = MakeItemGuid(frameSdbId, 116) },
            new() { SlotTypeId = 122, SdbId = auxWeapon, ItemGuid = MakeItemGuid(frameSdbId, 122) },
            new() { SlotTypeId = 126, SdbId = 127501, ItemGuid = MakeItemGuid(frameSdbId, 126) },
            new() { SlotTypeId = 127, SdbId = 128271, ItemGuid = MakeItemGuid(frameSdbId, 127) },
            new() { SlotTypeId = 128, SdbId = 126731, ItemGuid = MakeItemGuid(frameSdbId, 128) },
            new() { SlotTypeId = 129, SdbId = 129067, ItemGuid = MakeItemGuid(frameSdbId, 129) }
        ];
    }

    /// <summary>Unique per character (item GUIDs end with type byte 0xFD); constants made two characters share items.</summary>
    private static ulong StarterItemGuid(ulong characterGuid, int index)
        => ((characterGuid ^ (0x9E3779B97F4A7C15ul * (ulong)(index + 1))) & 0x7FFFFFFFFFFFFF00ul) | 0xFDul;

    private static List<Items> GetDefaultStartingBag(ulong characterGuid)
    {
        var now = DateTime.UtcNow.ToString("o");
        return
        [
            new Items
            {
                ItemId = StarterItemGuid(characterGuid, 0), // QA 2026-10-06: was the constant 1536337344062485245 for every character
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
                ItemId = StarterItemGuid(characterGuid, 1), // QA 2026-10-06: was the constant 2256965954967900669 for every character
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
                ItemId = StarterItemGuid(characterGuid, 2), // QA 2026-10-06: was the constant 8885818829252295677 for every character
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
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            if (_initialized)
            {
                return;
            }

            bool readFailed = false;
            if (File.Exists(_storagePath))
            {
                // QA 2026-10-06: a transient read failure (file being swapped by the game server, another writer)
                // used to fall through to "empty" and overwrite characters.json with the single default character:
                // every other character was lost. Retry, and never write the default over a file we could not read.
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        var json = File.ReadAllText(_storagePath);
                        var list = JsonSerializer.Deserialize<List<Character>>(json, StorageReadOptions);
                        if (list != null)
                        {
                            foreach (var c in list)
                            {
                                EnsureCharacterVisualsSanitized(c);
                                CustomCharacters[c.CharacterGuid] = c;
                            }
                        }

                        _lastLoadedUtc = File.GetLastWriteTimeUtc(_storagePath);
                        _lastLoadedLength = new FileInfo(_storagePath).Length;
                        readFailed = false;
                        break;
                    }
                    catch (Exception ex) when (attempt < 5)
                    {
                        Console.Error.WriteLine($"[CharactersRepository] read of {_storagePath} failed (attempt {attempt + 1}): {ex.GetType().Name}: {ex.Message}");
                        readFailed = true;
                        System.Threading.Thread.Sleep(50 * (attempt + 1));
                    }
                    catch (Exception)
                    {
                        readFailed = true;
                        break;
                    }
                }
            }

            if (readFailed)
            {
                // Leave _initialized false: the next call retries instead of serving or saving an empty roster.
                return;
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

    /// <param name="changedGuid">
    /// The character this call modified. Release gate 2026-09-28: when another process (the game server autosave,
    /// another web host) rewrote the file after our last read, only this character is replaced in the current file
    /// content, so their changes to other characters are kept instead of being overwritten by our stale cache.
    /// </param>
    private void SaveToFile(ulong? changedGuid = null)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                foreach (var c in CustomCharacters.Values)
                {
                    EnsureCharacterVisualsSanitized(c);
                }

                List<Character> toWrite = CustomCharacters.Values.ToList();
                if (changedGuid.HasValue && File.Exists(_storagePath))
                {
                    var disk = JsonSerializer.Deserialize<List<Character>>(File.ReadAllText(_storagePath), StorageReadOptions) ?? new List<Character>();
                    const ulong mask = 0xffffffffffffff00ul;
                    var mine = CustomCharacters.Values.FirstOrDefault(c => c.CharacterGuid == changedGuid.Value)
                               ?? CustomCharacters.Values.FirstOrDefault(c => (c.CharacterGuid & mask) == (changedGuid.Value & mask));
                    int index = mine == null ? -1 : disk.FindIndex(c => c.CharacterGuid == mine.CharacterGuid);
                    if (mine != null)
                    {
                        if (index >= 0)
                        {
                            // Ownership is claimed independently from gameplay persistence. A stale
                            // inventory/currency writer must not restore its old account assignment.
                            mine.AccountUid = disk[index].AccountUid;
                            disk[index] = mine;
                        }
                        else
                        {
                            disk.Add(mine);
                        }
                    }

                    foreach (var d in disk)
                    {
                        if (mine == null || d.CharacterGuid != mine.CharacterGuid)
                        {
                            EnsureCharacterVisualsSanitized(d);
                            CustomCharacters[d.CharacterGuid] = d;
                        }
                    }

                    toWrite = disk;
                }

                var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new CharacterColorValueConverter(), new Models.DurabilityStorageConverter() } };
                var json = JsonSerializer.Serialize(toWrite, options);
                using (var stream = new FileStream(_storagePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(json);
                    writer.Flush();
                }

                _lastLoadedUtc = File.GetLastWriteTimeUtc(_storagePath);
                _lastLoadedLength = new FileInfo(_storagePath).Length;
            }
            catch
            {
                // Ignore transient write errors
            }
        }
    }
}
