#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace WebHost.ClientApi.Services;

/// <summary>
/// Round 6 (2026-09-28): the Squad Builder board (Dashboard → SquadBuilder.lua / SquadBuilderAPI.lua). Two lists:
/// "lfp" (squads looking for players: title, description, min/max level, current/max players) and "lfs" (players
/// looking for a squad: title = player name, description, level). Before this, GET always returned an empty list and
/// POST answered <c>{data:{id}}</c>, while the client reads <c>resp.id</c> - posts were never shown to anyone.
/// Posts are kept in memory (the web host process is shared by all players) and expire after <see cref="PostLifetime"/>
/// (reconstruction value). A new post from the same character name replaces its previous one, as the client expects.
/// </summary>
public sealed class SquadBuilderBoard
{
    public static readonly SquadBuilderBoard Shared = new();

    private readonly object _gate = new();
    private readonly Dictionary<string, List<SquadBuilderPost>> _lists = new(StringComparer.OrdinalIgnoreCase)
    {
        ["lfp"] = [],
        ["lfs"] = [],
    };

    private long _nextId = 1;

    public TimeSpan PostLifetime { get; set; } = TimeSpan.FromMinutes(60);

    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    public SquadBuilderPost Post(string list, SquadBuilderPost post)
    {
        lock (_gate)
        {
            var posts = Get(list);
            Prune(posts);
            if (!string.IsNullOrWhiteSpace(post.Name))
            {
                posts.RemoveAll(p => string.Equals(p.Name, post.Name, StringComparison.OrdinalIgnoreCase));
            }

            post.Id = _nextId++;
            post.CreatedAt = Clock();
            post.Title = Clip(post.Title, 64);
            post.Description = Clip(post.Description, 512);
            post.Name = Clip(post.Name, 64);
            posts.Add(post);
            return post;
        }
    }

    public bool Remove(string list, long id)
    {
        lock (_gate)
        {
            return Get(list).RemoveAll(p => p.Id == id) > 0;
        }
    }

    public (IReadOnlyList<SquadBuilderPost> Results, int TotalCount) Query(string list, int? level, string? query, int page, int perPage)
    {
        lock (_gate)
        {
            var posts = Get(list);
            Prune(posts);
            IEnumerable<SquadBuilderPost> q = posts.OrderByDescending(p => p.CreatedAt);
            if (level is > 0)
            {
                q = list.Equals("lfp", StringComparison.OrdinalIgnoreCase)
                    ? q.Where(p => (p.MinLevel ?? 0) <= level && (p.MaxLevel ?? int.MaxValue) >= level)
                    : q.Where(p => Math.Abs((p.Level ?? level.Value) - level.Value) <= 5);
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                q = q.Where(p => Contains(p.Title, query) || Contains(p.Description, query) || Contains(p.Name, query));
            }

            var all = q.ToList();
            perPage = Math.Clamp(perPage <= 0 ? 10 : perPage, 1, 100);
            page = Math.Max(1, page);
            return (all.Skip((page - 1) * perPage).Take(perPage).ToList(), all.Count);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            foreach (var l in _lists.Values)
            {
                l.Clear();
            }
        }
    }

    private List<SquadBuilderPost> Get(string list)
        => _lists.TryGetValue(list, out var posts) ? posts : throw new ArgumentException($"Unknown squad builder list '{list}'.", nameof(list));

    private void Prune(List<SquadBuilderPost> posts)
    {
        var cutoff = Clock() - PostLifetime;
        posts.RemoveAll(p => p.CreatedAt < cutoff);
    }

    private static bool Contains(string? text, string query) => text != null && text.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string Clip(string? text, int max) => text == null ? string.Empty : (text.Length <= max ? text : text[..max]);
}

public sealed class SquadBuilderPost
{
    [System.Text.Json.Serialization.JsonPropertyName("id")]
    public long Id { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("level")]
    public int? Level { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("min_level")]
    public int? MinLevel { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("max_level")]
    public int? MaxLevel { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("current_players")]
    public int? CurrentPlayers { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("max_players")]
    public int? MaxPlayers { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("squad_size")]
    public int? SquadSize { get; set; }

    /// <summary>Client colouring hint ("army", "friend", "requestor"); the board has no social graph, so it stays empty.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string? Type { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; set; }
}
