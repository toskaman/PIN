#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Serilog;

namespace GameServer.Data;

public static partial class LocalCharacterPersistence
{
    private static readonly ILogger Logger = Log.ForContext(typeof(LocalCharacterPersistence));
    private static readonly object FileLock = new();
    private static FileSystemWatcher? _watcher;
    private static System.Threading.Timer? _debounceTimer;
    private static Action<ulong>? _characterUpdatedCallback;

    public static string? CustomStoragePath { get; set; }

    public static string? FindStoragePath()
    {
        if (!string.IsNullOrEmpty(CustomStoragePath))
        {
            return Path.GetFullPath(CustomStoragePath);
        }

        var envRoot = Environment.GetEnvironmentVariable("PIN_ROOT");
        if (!string.IsNullOrEmpty(envRoot) && Directory.Exists(envRoot))
        {
            var p = Path.Combine(envRoot, "ServerData", "characters.json");
            if (File.Exists(p))
            {
                return Path.GetFullPath(p);
            }
        }

        // Climb up looking for PIN.sln
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
            {
                var p = Path.Combine(dir.FullName, "ServerData", "characters.json");
                if (File.Exists(p))
                {
                    return Path.GetFullPath(p);
                }
            }

            dir = dir.Parent;
        }

        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PIN.sln")))
            {
                var p = Path.Combine(dir.FullName, "ServerData", "characters.json");
                if (File.Exists(p))
                {
                    return Path.GetFullPath(p);
                }
            }

            dir = dir.Parent;
        }

        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "ServerData", "characters.json"),
            Path.Combine(Directory.GetCurrentDirectory(), "ServerData", "characters.json"),
        };

        var currentDir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && currentDir != null; i++)
        {
            var p1 = Path.Combine(currentDir.FullName, "WebHosts", "WebHostManager", "bin", "Debug", "net10.0", "ServerData", "characters.json");
            var p2 = Path.Combine(currentDir.FullName, "ServerData", "characters.json");
            candidates.Add(p1);
            candidates.Add(p2);
            currentDir = currentDir.Parent;
        }

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return Path.GetFullPath(path);
            }
        }

        return null;
    }

    public static void StartWatching(Action<ulong> onCharacterUpdated)
    {
        _characterUpdatedCallback = onCharacterUpdated;

        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            Logger.Warning("LocalCharacterPersistence: cannot watch characters.json because path does not exist.");
            return;
        }

        var directory = Path.GetDirectoryName(path);
        var fileName = Path.GetFileName(path);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
        {
            return;
        }

        try
        {
            _watcher?.Dispose();
            _watcher = new FileSystemWatcher(directory, fileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
            };

            _watcher.Changed += OnFileChanged;
            _watcher.Created += OnFileChanged;
            _watcher.EnableRaisingEvents = true;

            Logger.Information("LocalCharacterPersistence: Started watching {Path} for live updates", path);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "LocalCharacterPersistence: Failed to start watching {Path}", path);
        }
    }

    public static void StopWatching()
    {
        try
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }

            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
        catch
        {
            // ignore cleanup errors
        }
    }

    /// <summary>All saved characters keyed by masked GUID (one read for the autosave merge pass).</summary>
    public static Dictionary<ulong, CharacterFileRecord> LoadAllCharacters()
    {
        var result = new Dictionary<ulong, CharacterFileRecord>();
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return result;
        }

        try
        {
            lock (FileLock)
            using (Shared.Common.CrossProcessFileLock.Acquire())
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                foreach (var c in characters ?? [])
                {
                    result[c.CharacterGuid & 0xffffffffffffff00ul] = c;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "LocalCharacterPersistence: could not read characters for autosave merge");
        }

        return result;
    }

    public static CharacterFileRecord? LoadCharacter(ulong characterGuid)
    {
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            Logger.Warning("LocalCharacterPersistence: could not find characters.json");
            return null;
        }

        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                lock (FileLock)
                using (Shared.Common.CrossProcessFileLock.Acquire())
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(stream);
                    var json = reader.ReadToEnd();
                    var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (characters == null || characters.Count == 0)
                    {
                        return null;
                    }

                    // Match exact guid, masked guid, or active character
                    var masked = characterGuid & 0xffffffffffffff00ul;
                    var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                             ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                             ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                    if (found != null)
                    {
                        SanitizeRecord(found);
                    }

                    return found;
                }
            }
            catch (IOException) when (attempt < 4)
            {
                System.Threading.Thread.Sleep(30);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: error reading characters from {Path}", path);
                return null;
            }
        }

        return null;
    }

    public static bool SaveCharacterFrame(ulong characterGuid, int frameSdbId)
    {
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.FrameSdbId = frameSdbId;
                found.LastSeenAt = DateTime.UtcNow;

                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: updated character {Name} frame to {FrameSdbId}", found.Name, frameSdbId);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save frame for {Guid}", characterGuid);
                return false;
            }
        }
    }

    public static bool SaveCharacterRedBeans(ulong characterGuid, uint redBeans)
    {
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.RedBeans = redBeans;
                found.LastSeenAt = DateTime.UtcNow;

                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: updated character {Name} RedBeans to {RedBeans}", found.Name, redBeans);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save RedBeans for {Guid}", characterGuid);
                return false;
            }
        }
    }

    public static bool SaveCharacterSession(ulong characterGuid, uint zoneId, uint outpostId, uint additionalTimePlayedSecs, float posX, float posY, float posZ, uint currentHealth)
    {
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.LastZoneId = zoneId;
                found.LastPosX = posX;
                found.LastPosY = posY;
                found.LastPosZ = posZ;
                found.CurrentHealth = currentHealth;
                found.TimePlayedSecs += (int)additionalTimePlayedSecs;
                found.LastSeenAt = DateTime.UtcNow;

                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: saved session for character {Name} at Zone {ZoneId} Pos=({X:F1},{Y:F1},{Z:F1}) Health={Health}",
                    found.Name, zoneId, posX, posY, posZ, currentHealth);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save session for {Guid}", characterGuid);
                return false;
            }
        }
    }

    public static bool SaveCharacterProgression(ulong characterGuid, int level, uint experience, uint eliteRank = 0, uint eliteXp = 0, uint elitePoints = 0, List<uint>? eliteUpgrades = null, IReadOnlyDictionary<uint, (uint Level, uint Xp)>? frames = null, uint legacyFrameLevel = 0)
    {
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.CurrentLevel = level;
                found.Experience = experience;
                if (frames != null && frames.Count > 0)
                {
                    found.FrameProgression = frames.ToDictionary(
                        f => f.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        f => new FrameProgressionFileRecord { Level = (int)f.Value.Level, Experience = f.Value.Xp });
                    found.MaxFrameLevel = Math.Max(found.MaxFrameLevel, (int)frames.Values.Max(f => f.Level));
                    if (legacyFrameLevel > 1)
                    {
                        found.LegacyFrameLevel = (int)legacyFrameLevel;
                    }
                }

                found.EliteRank = eliteRank;
                found.EliteXp = eliteXp;
                found.ElitePoints = elitePoints;
                if (eliteUpgrades != null)
                {
                    found.EliteUpgrades = [.. eliteUpgrades];
                }
                found.LastSeenAt = DateTime.UtcNow;

                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: updated character {Name} progression to Level {Level}, XP {Experience}, EliteRank {Rank}, EliteXP {EliteXp}, ElitePoints {Points}",
                    found.Name, level, experience, eliteRank, eliteXp, elitePoints);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save progression for {Guid}", characterGuid);
                return false;
            }
        }
    }


    /// <summary>Persists a validated perk selection (key = loadout id, as <see cref="GetFramePerks"/> reads it).</summary>
    public static bool SaveFramePerks(ulong characterGuid, string loadoutKey, IEnumerable<uint> perks)
    {
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters?.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters?.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null);
                if (found == null)
                {
                    return false;
                }

                found.FramePerks ??= new();
                found.FramePerks[loadoutKey] = [.. perks];
                SaveCharactersList(path, characters!);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save perks for {Guid}", characterGuid);
                return false;
            }
        }
    }

    /// <summary>
    /// Writes a full inventory snapshot taken on the game thread (release gate 2026-09-28). Before this, loot,
    /// Crystite and crafted items lived only in memory and were lost on any disconnect or crash.
    /// </summary>
    public static bool SaveInventorySnapshot(ulong characterGuid, InventorySnapshot snapshot)
    {
        var path = FindStoragePath();
        if (snapshot == null || string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters?.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters?.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null);
                if (found == null)
                {
                    return false;
                }

                found.BagItems = snapshot.BagItems;
                found.Resources = snapshot.Resources;
                found.Crystite = snapshot.Crystite;
                if (snapshot.RedBeans.HasValue)
                {
                    found.RedBeans = snapshot.RedBeans.Value;
                }

                found.LoadoutGear = snapshot.LoadoutGear;
                found.InventorySchema = 1;
                SaveCharactersList(path, characters!);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save inventory for {Guid}", characterGuid);
                return false;
            }
        }
    }

    public static List<uint> GetFramePerks(ulong characterGuid, string frameId)
    {
        var character = LoadCharacter(characterGuid);
        if (character?.FramePerks != null && character.FramePerks.TryGetValue(frameId, out var perks))
        {
            return perks;
        }

        return [];
    }

    public static bool SaveAchievement(ulong characterGuid, uint achievementId)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var path = FindStoragePath();
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.CompletedAchievements ??= [];
                if (!found.CompletedAchievements.Contains(achievementId))
                {
                    found.CompletedAchievements.Add(achievementId);
                    SaveCharactersList(path, characters);
                    Logger.Information("LocalCharacterPersistence: saved achievement {AchievementId} for character {Name}", achievementId, found.Name);
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save achievement {AchievementId} for {Guid}", achievementId, characterGuid);
                return false;
            }
        }
    }

    public static bool SaveCharacterActiveMission(ulong characterGuid, uint activeMissionId)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var path = FindStoragePath();
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.ActiveMissionId = activeMissionId;
                found.ActiveMissionStates ??= [];
                found.ActiveMissionStates.RemoveAll(s => s == null || s.MissionId != activeMissionId);
                found.LastSeenAt = DateTime.UtcNow;
                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: saved active mission {MissionId} for character {Name}", activeMissionId, found.Name);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save active mission {MissionId} for {Guid}", activeMissionId, characterGuid);
                return false;
            }
        }
    }

    public static bool SaveCharacterMissionCompleted(ulong characterGuid, uint completedMissionId)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var path = FindStoragePath();
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.CompletedMissions ??= [];
                if (!found.CompletedMissions.Contains(completedMissionId))
                {
                    found.CompletedMissions.Add(completedMissionId);
                }

                if (found.ActiveMissionId == completedMissionId)
                {
                    found.ActiveMissionId = 0;
                }

                found.ActiveMissionStates ??= [];
                found.ActiveMissionStates.RemoveAll(s => s == null || s.MissionId == completedMissionId);

                found.LastSeenAt = DateTime.UtcNow;
                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: saved completed mission {MissionId} for character {Name}", completedMissionId, found.Name);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save completed mission {MissionId} for {Guid}", completedMissionId, characterGuid);
                return false;
            }
        }
    }

    public static bool SaveCharacterTutorialCompleted(ulong characterGuid, bool completed)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var path = FindStoragePath();
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.TutorialCompleted = completed;
                found.LastSeenAt = DateTime.UtcNow;
                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: saved tutorial completed ({Status}) for character {Name}", completed, found.Name);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save tutorial completed for {Guid}", characterGuid);
                return false;
            }
        }
    }

    /// <summary>AUDIT: persists unlocks granted by aptitude (certificates, warpaints, ornaments, ...) per UnlocksUpdate group.</summary>
    public static bool SaveCharacterUnlocks(ulong characterGuid, string group, IEnumerable<uint> ids, IDictionary<string, uint>? expiries = null)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var path = FindStoragePath();
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.Unlocks ??= new();
                if (!found.Unlocks.TryGetValue(group, out var list))
                {
                    found.Unlocks[group] = list = [];
                }

                bool changed = false;
                foreach (var id in ids)
                {
                    if (!list.Contains(id))
                    {
                        list.Add(id);
                        changed = true;
                    }
                }

                if (expiries != null && expiries.Count > 0)
                {
                    found.UnlockExpiry ??= new();
                    foreach (var (k, v) in expiries)
                    {
                        found.UnlockExpiry[k] = v;
                    }

                    changed = true;
                }

                if (changed)
                {
                    SaveCharactersList(path, characters);
                    Logger.Information("LocalCharacterPersistence: saved {Group} unlocks for character {Name}", group, found.Name);
                }

                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save {Group} unlocks for {Guid}", group, characterGuid);
                return false;
            }
        }
    }

    /// <summary>AUDIT: persists the faction reputation total changed by AddFactionReputation.</summary>
    public static bool SaveCharacterReputation(ulong characterGuid, uint factionId, int points)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var path = FindStoragePath();
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(File.ReadAllText(path), new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters?.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters?.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null);
                if (characters == null || found == null)
                {
                    return false;
                }

                found.FactionReputation ??= new();
                found.FactionReputation[factionId] = points;
                SaveCharactersList(path, characters);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save reputation for {Guid}", characterGuid);
                return false;
            }
        }
    }

    public static bool SaveCharacterZoneUnlocks(ulong characterGuid, ulong zoneUnlocks, ulong regionUnlocks)
    {
        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var path = FindStoragePath();
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.ZoneUnlocks = zoneUnlocks;
                found.RegionUnlocks = regionUnlocks;
                found.LastSeenAt = DateTime.UtcNow;

                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: saved zone unlocks ({ZoneUnlocks:X16}, {RegionUnlocks:X16}) for character {Name}",
                    zoneUnlocks, regionUnlocks, found.Name);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save zone unlocks for {Guid}", characterGuid);
                return false;
            }
        }
    }


    public static (int newStreak, int newClaimedDay, bool newDailyItemClaimed) CalculateLoginStreak(
        string? lastLoginDateStr,
        int currentConsecutiveDays,
        int currentClaimedDay,
        bool currentDailyClaimed,
        DateTime currentUtcTime)
    {
        if (string.IsNullOrEmpty(lastLoginDateStr) ||
            !DateTime.TryParse(lastLoginDateStr, System.Globalization.CultureInfo.InvariantCulture, out var lastDate))
        {
            return (1, 0, false);
        }

        var diffDays = (int)(currentUtcTime.Date - lastDate.Date).TotalDays;
        if (diffDays == 0)
        {
            return (Math.Max(1, currentConsecutiveDays), currentClaimedDay, currentDailyClaimed);
        }
        else if (diffDays == 1)
        {
            int nextStreak = currentConsecutiveDays >= 7 ? 1 : currentConsecutiveDays + 1;
            int nextClaimed = currentClaimedDay >= 7 ? 0 : currentClaimedDay;
            return (nextStreak, nextClaimed, false);
        }
        else
        {
            return (1, 0, false);
        }
    }

    public static bool SaveCharacterDailyStreak(ulong characterGuid, string lastLoginDate, int consecutiveDays, int claimedStreakDay, bool dailyItemClaimed)
    {
        var path = FindStoragePath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        lock (FileLock)
        using (Shared.Common.CrossProcessFileLock.Acquire())
        {
            try
            {
                var json = File.ReadAllText(path);
                var characters = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (characters == null)
                {
                    return false;
                }

                var masked = characterGuid & 0xffffffffffffff00ul;
                var found = characters.FirstOrDefault(c => c.CharacterGuid == characterGuid)
                         ?? (masked != 0 ? characters.FirstOrDefault(c => (c.CharacterGuid & 0xffffffffffffff00ul) == masked) : null)
                         ?? (characterGuid == 0 ? characters.FirstOrDefault(c => c.IsActive) : null);

                if (found == null)
                {
                    return false;
                }

                found.LastLoginDate = lastLoginDate;
                found.ConsecutiveDays = consecutiveDays;
                found.ClaimedStreakDay = claimedStreakDay;
                found.DailyItemClaimed = dailyItemClaimed;
                found.LastSeenAt = DateTime.UtcNow;

                SaveCharactersList(path, characters);
                Logger.Information("LocalCharacterPersistence: updated character {Name} daily streak to Day {Streak}, Claimed {Claimed}, Date {Date}",
                    found.Name, consecutiveDays, claimedStreakDay, lastLoginDate);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "LocalCharacterPersistence: failed to save daily streak for {Guid}", characterGuid);
                return false;
            }
        }
    }

    private static void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        if (_debounceTimer == null)
        {
            _debounceTimer = new System.Threading.Timer(
                _ => NotifySubscribers(),
                null,
                50,
                System.Threading.Timeout.Infinite);
        }
        else
        {
            _debounceTimer.Change(50, System.Threading.Timeout.Infinite);
        }
    }

    private static void NotifySubscribers()
    {
        try
        {
            var path = FindStoragePath();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return;
            }

            List<CharacterFileRecord>? records = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    lock (FileLock)
                    using (Shared.Common.CrossProcessFileLock.Acquire())
                    {
                        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var reader = new StreamReader(stream);
                        var json = reader.ReadToEnd();
                        records = JsonSerializer.Deserialize<List<CharacterFileRecord>>(json, new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true
                        });
                    }
                    break;
                }
                catch (IOException) when (attempt < 4)
                {
                    System.Threading.Thread.Sleep(30);
                }
            }

            if (records != null)
            {
                foreach (var rec in records)
                {
                    _characterUpdatedCallback?.Invoke(rec.CharacterGuid);
                }
            }
            else
            {
                _characterUpdatedCallback?.Invoke(0);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "LocalCharacterPersistence: Error during debounced reload notification");
        }
    }

    public static void SanitizeRecord(CharacterFileRecord? rec)
    {
        if (rec == null) return;
        rec.ActiveMissionStates ??= [];
        rec.ActiveMissionStates.RemoveAll(s => s == null);
        rec.CompletedMissions ??= [];
        if (string.IsNullOrEmpty(rec.CurrentGender))
        {
            rec.CurrentGender = rec.Gender == 1 ? "female" : "male";
        }
        if (rec.CreatedAt == default)
        {
            rec.CreatedAt = DateTime.UtcNow;
        }
        if (rec.Visuals?.HeadAccessories != null)
        {
            foreach (var acc in rec.Visuals.HeadAccessories)
            {
                acc.Value ??= new ColorValueHolder { Color = 1211031763 };
            }
        }
        if ((rec.LastZoneId == 0 && rec.LastPosX == 0 && rec.LastPosY == 0 && rec.LastPosZ == 0) ||
            (rec.LastZoneId == 448 && rec.LastPosZ < 350.0f))
        {
            rec.LastZoneId = 448;
            rec.LastPosX = -380.0f;
            rec.LastPosY = -428.0f;
            rec.LastPosZ = 428.5f;
        }
        // Release 2026-10-03: a zero balance is legitimate (everything spent). Resetting it to 10000 on every save
        // was an infinite-Crystite exploit. Legacy records without the field still get the property default (10000).
    }

    private static void SaveCharactersList(string path, List<CharacterFileRecord> characters)
    {
        foreach (var c in characters)
        {
            SanitizeRecord(c);
        }

        var options = new JsonSerializerOptions { WriteIndented = true };
        var json = JsonSerializer.Serialize(characters, options);

        // Write beside the target and swap it in. Truncating the live file in
        // place fails outright whenever another process (the web host serving
        // the nanoprinter panel) happens to have it open.
        var temp = path + ".tmp";
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.WriteAllText(temp, json);
                File.Move(temp, path, true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(40 * (attempt + 1));
            }
            catch (UnauthorizedAccessException) when (attempt < 4)
            {
                Thread.Sleep(40 * (attempt + 1));
            }
        }
    }
}

public class CharacterFileRecord
{
    // Web-host ownership must survive every game-server read/modify/write cycle.
    public string? AccountUid { get; set; }

    public ulong CharacterGuid { get; set; }
    public string Name { get; set; } = string.Empty;
    public string UniqueName { get; set; } = string.Empty;
    public bool IsDev { get; set; } = false;
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int TitleId { get; set; }
    public int TimePlayedSecs { get; set; }
    public bool NeedsNameChange { get; set; } = false;
    public int MaxFrameLevel { get; set; } = 1;
    public int FrameSdbId { get; set; } = 76331;
    public int CurrentLevel { get; set; } = 10;
    public uint Experience { get; set; } = 0;
    public uint EliteRank { get; set; } = 0;
    public uint EliteXp { get; set; } = 0;
    public uint ElitePoints { get; set; } = 0;
    public List<uint> EliteUpgrades { get; set; } = [];
    public int Gender { get; set; }
    public string? CurrentGender { get; set; }
    public DateTime LastSeenAt { get; set; }
    public CharacterVisualsFileRecord? Visuals { get; set; }
    public Dictionary<string, List<uint>> FramePerks { get; set; } = new();

    /// <summary>Per-chassis level/XP keyed by battleframe SDB id (see FrameProgressionBook).</summary>
    public Dictionary<string, FrameProgressionFileRecord> FrameProgression { get; set; } = new();

    /// <summary>Level used for chassis without a row; set once when a legacy global-level save is migrated.</summary>
    public int LegacyFrameLevel { get; set; }
    public List<uint> CompletedAchievements { get; set; } = [];
    public uint ActiveMissionId { get; set; } = 0;
    public List<MissionCheckpointRecord> ActiveMissionStates { get; set; } = [];
    public List<uint> CompletedMissions { get; set; } = [];
    public bool TutorialCompleted { get; set; } = false;
    public ulong ZoneUnlocks { get; set; } = 0;
    public ulong RegionUnlocks { get; set; } = 0;
    public Dictionary<string, List<uint>> Unlocks { get; set; } = new();
    public Dictionary<string, uint> UnlockExpiry { get; set; } = new();
    public Dictionary<uint, int> FactionReputation { get; set; } = new();
    public string? LastLoginDate { get; set; }
    public int ConsecutiveDays { get; set; } = 1;
    public int ClaimedStreakDay { get; set; } = 0;
    public bool DailyItemClaimed { get; set; } = false;
    public string Race { get; set; } = "human";
    public int ExpiresIn { get; set; } = 0;
    public List<int> Migrations { get; set; } = [];
    public List<ItemsFileRecord> BagItems { get; set; } = [];
    public List<ResourcesFileRecord> Resources { get; set; } = [];
    public List<GearFileRecord> Gear { get; set; } = [];

    /// <summary>
    /// Release gate 2026-09-28: 1 once the game server wrote a full inventory snapshot (bag, resources, every
    /// loadout's gear). Such saves no longer receive the fallback starter bag at login.
    /// </summary>
    public int InventorySchema { get; set; }

    /// <summary>Equipped gear per battleframe chassis (key = chassis SDB id), all loadout configs.</summary>
    public Dictionary<string, List<LoadoutGearFileRecord>> LoadoutGear { get; set; } = new();
    public uint Crystite { get; set; } = 10000;
    public uint RedBeans { get; set; } = 100;
    public float LastPosX { get; set; }
    public float LastPosY { get; set; }
    public float LastPosZ { get; set; }
    public uint LastZoneId { get; set; }
    public uint CurrentHealth { get; set; }

    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; set; }
}

public class CharacterVisualsFileRecord
{
    public ColorHolder? SkinColor { get; set; }
    public IdHolder? VoiceSet { get; set; }
    public IdHolder? Head { get; set; }
    public IdHolder? Eyes { get; set; }
    public ColorHolder? EyeColor { get; set; }
    public ColorHolder? LipColor { get; set; }
    public ColorHolder? HairColor { get; set; }
    public ColorHolder? FacialHairColor { get; set; }
    public IdHolder? Hair { get; set; }
    public IdHolder? FacialHair { get; set; }
    public List<ColoredIdHolder>? HeadAccessories { get; set; } = [];
    public List<IdHolder>? Ornaments { get; set; } = [];
    public List<DecalFileRecord>? Decals { get; set; } = [];
    public List<long>? Warpaint { get; set; } = [];
    public int? WarpaintId { get; set; }

    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; set; }
}

public class DecalFileRecord
{
    public uint SdbId { get; set; }
    public uint Color { get; set; }
    public List<decimal>? Transform { get; set; }
}

public class IdHolder
{
    public int Id { get; set; }
}

public class ColoredIdHolder
{
    public int Id { get; set; }
    public ColorValueHolder? Value { get; set; }
}

public class ColorHolder
{
    public ColorValueHolder? Value { get; set; }
    public int Id { get; set; }
}

public class ColorValueHolder
{
    public uint Color { get; set; }
}

public class ItemsFileRecord
{
    public ulong ItemId { get; set; }
    public uint ItemSdbId { get; set; }
    public ulong OwnerGuid { get; set; }
    public byte TypeCode { get; set; }
    public uint Quality { get; set; }
    public ulong CharacterGuid { get; set; }
    public bool BoundToOwner { get; set; }
    public string? CreatedAt { get; set; }
    public string? UpdatedAt { get; set; }
    public uint? Durability { get; set; }
    public string? AttributeModifiers { get; set; }
    public List<uint>? Modules { get; set; }
    public ulong CreatorGuid { get; set; }
}

public class ResourcesFileRecord
{
    public uint ItemSdbId { get; set; }
    public ulong OwnerGuid { get; set; }
    public string ResourceType { get; set; } = "0";
    public uint Quantity { get; set; }

    /// <summary>
    /// PIN RECONSTRUCTION (BUG-0078): classic 0.7/0.8 quality level (1-1000) of this resource stack,
    /// which is what the crafting engine derives a crafted item's quality from. 0 means unknown.
    /// </summary>
    public uint Quality { get; set; }
}

public class LoadoutGearFileRecord
{
    public byte ConfigIndex { get; set; }
    public byte SlotTypeId { get; set; }
    public ulong ItemGuid { get; set; }
    public uint SdbId { get; set; }
    public uint Durability { get; set; } = 1000;
    public List<uint>? Modules { get; set; }
}

public class GearFileRecord
{
    public byte SlotTypeId { get; set; }
    public uint SdbId { get; set; }
    public ulong ItemGuid { get; set; }
}

public sealed class InventorySnapshot
{
    public List<ItemsFileRecord> BagItems { get; set; } = [];
    public List<ResourcesFileRecord> Resources { get; set; } = [];
    public uint Crystite { get; set; }
    public uint? RedBeans { get; set; }
    public Dictionary<string, List<LoadoutGearFileRecord>> LoadoutGear { get; set; } = new();
}
