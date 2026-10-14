#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character.Event;
using GameServer.Entities.Character;
using GameServer.Enums;
using Serilog;

namespace GameServer.Systems.Friends;

/// <summary>
/// Tracks per-character friend lists and online presence.
/// Data is persisted to {ServerData}/friends.json between restarts.
/// </summary>
public class FriendService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly ConcurrentDictionary<ulong, HashSet<ulong>> _friends = new();
    private readonly ConcurrentDictionary<ulong, string> _names = new();
    private readonly ConcurrentDictionary<ulong, bool> _online = new();

    private readonly IShard _shard;
    private readonly ILogger _logger;
    private readonly string _storagePath;

    public FriendService(IShard shard, string? storagePath = null)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<FriendService>();

        if (string.IsNullOrEmpty(storagePath))
        {
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ServerData");
            Directory.CreateDirectory(dir);
            _storagePath = Path.Combine(dir, "friends.json");
        }
        else
        {
            _storagePath = storagePath;
            var dir = Path.GetDirectoryName(storagePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        Load();
    }

    /// <summary>Mark a character as online and notify its friends.</summary>
    public void SetOnline(ulong characterGuid, string displayName)
    {
        _names[characterGuid] = displayName;
        _online[characterGuid] = true;
        NotifyFriendsOfPresenceChange(characterGuid, online: true);
    }

    /// <summary>Mark a character as offline and notify its friends.</summary>
    public void SetOffline(ulong characterGuid)
    {
        _online[characterGuid] = false;
        NotifyFriendsOfPresenceChange(characterGuid, online: false);
    }

    /// <summary>Return paged friend-list data for a character.</summary>
    public FriendsListData[] GetFriends(ulong characterGuid, uint page, uint perPage = 50)
    {
        if (!_friends.TryGetValue(characterGuid, out var set))
        {
            return [];
        }

        return set
            .Skip((int)((page > 0 ? page - 1 : 0) * perPage))
            .Take((int)perPage)
            .Select(guid => BuildEntry(guid))
            .ToArray();
    }

    /// <summary>
    /// Add or remove a friend relationship.
    /// <paramref name="action"/> positive adds, negative removes.
    /// </summary>
    public bool UpdateFriendship(ulong characterGuid, string targetName, sbyte action)
    {
        ulong targetGuid = ResolveGuid(targetName);
        if (targetGuid == 0)
        {
            _logger.Warning("FriendService: unknown player name '{Name}'", targetName);
            return false;
        }

        var myFriends = _friends.GetOrAdd(characterGuid, _ => []);
        var theirFriends = _friends.GetOrAdd(targetGuid, _ => []);

        bool changed = false;
        if (action > 0)
        {
            changed = myFriends.Add(targetGuid);
        }
        else if (action < 0)
        {
            changed = myFriends.Remove(targetGuid);
        }

        if (changed)
        {
            Save();
            NotifyPlayerOfListChange(characterGuid, targetGuid, action > 0);
        }

        return changed;
    }

    private FriendsListData BuildEntry(ulong friendGuid)
    {
        _names.TryGetValue(friendGuid, out var name);
        _online.TryGetValue(friendGuid, out var isOnline);

        return new FriendsListData
        {
            Unk1 = friendGuid,
            Unk2 = name ?? "Unknown",
            Unk3 = string.Empty,
            Unk4 = (byte)(isOnline ? 1 : 0),
            Unk5 = 0,
            Unk6 = 0,
        };
    }

    private ulong ResolveGuid(string name)
    {
        foreach (var player in _shard.GlobalClients)
        {
            if (player.CharacterEntity != null &&
                string.Equals(player.CharacterEntity.StaticInfo.DisplayName, name, StringComparison.OrdinalIgnoreCase))
            {
                return player.CharacterEntity.EntityId;
            }
        }

        foreach (var kv in _names)
        {
            if (string.Equals(kv.Value, name, StringComparison.OrdinalIgnoreCase))
            {
                return kv.Key;
            }
        }

        return 0;
    }

    private void NotifyFriendsOfPresenceChange(ulong characterGuid, bool online)
    {
        foreach (var player in _shard.GlobalClients)
        {
            if (player.CharacterEntity == null)
            {
                continue;
            }

            ulong playerGuid = player.CharacterEntity.EntityId;
            if (!_friends.TryGetValue(playerGuid, out var theirFriends))
            {
                continue;
            }

            if (!theirFriends.Contains(characterGuid))
            {
                continue;
            }

            _names.TryGetValue(characterGuid, out var name);

            var evt = new FriendsListChanged
            {
                Unk1 = name ?? "Unknown",
                Unk2 = characterGuid < uint.MaxValue ? (uint)characterGuid : 0,
                Unk3 = (byte)(online ? 1 : 0),
                Unk4 = 0,
                Unk5 = 0,
            };

            try
            {
                player.NetChannels[ChannelType.ReliableGss].SendMessage(evt, player.AssignedShard?.InstanceId ?? _shard.InstanceId);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "FriendService: failed to notify {Guid} of friend presence change", playerGuid);
            }
        }
    }

    private void NotifyPlayerOfListChange(ulong forCharacter, ulong aboutGuid, bool added)
    {
        var player = _shard.GlobalClients.FirstOrDefault(p =>
            p.CharacterEntity?.EntityId == forCharacter);

        if (player == null)
        {
            return;
        }

        _names.TryGetValue(aboutGuid, out var name);

        var evt = new FriendsListChanged
        {
            Unk1 = name ?? "Unknown",
            Unk2 = aboutGuid < uint.MaxValue ? (uint)aboutGuid : 0,
            Unk3 = (byte)(added ? 1 : 0),
            Unk4 = 0,
            Unk5 = 0,
        };

        try
        {
            player.NetChannels[ChannelType.ReliableGss].SendMessage(evt, player.AssignedShard?.InstanceId ?? _shard.InstanceId);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "FriendService: failed to send list-change to {Guid}", forCharacter);
        }
    }

    private void Load()
    {
        if (!File.Exists(_storagePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_storagePath);
            var data = JsonSerializer.Deserialize<FriendsJson>(json);
            if (data == null)
            {
                return;
            }

            foreach (var kv in data.Relationships)
            {
                _friends[kv.Key] = new HashSet<ulong>(kv.Value);
            }

            foreach (var kv in data.Names)
            {
                _names[kv.Key] = kv.Value;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "FriendService: failed to load {Path}", _storagePath);
        }
    }

    private void Save()
    {
        try
        {
            var data = new FriendsJson(
                _friends.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
                new Dictionary<ulong, string>(_names));

            var json = JsonSerializer.Serialize(data, JsonOptions);
            File.WriteAllText(_storagePath, json);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "FriendService: failed to save {Path}", _storagePath);
        }
    }

    private record FriendsJson(Dictionary<ulong, ulong[]> Relationships, Dictionary<ulong, string> Names);
}
