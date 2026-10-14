#nullable enable

using System;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;

namespace WebHost.ClientApi.Controllers;

[ApiController]
public class LeaderboardController : ControllerBase
{
    private readonly ICharactersRepository _chars;

    public LeaderboardController(ICharactersRepository? chars = null)
    {
        _chars = chars ?? new CharactersRepository();
    }

    [Route("api/v3/leaderboards/{leaderboardId}")]
    [HttpGet]
    [Produces("application/json")]
    public object GetLeaderboard(string leaderboardId, [FromQuery] int page = 1, [FromQuery] int per_page = 20)
    {
        page = Math.Max(1, page);
        per_page = Math.Clamp(per_page, 1, 100);

        var characters = _chars.GetCharacters()?.Characters ?? [];
        var ranked = characters
            .Select(c => new
            {
                Character = c,
                Score = ComputeLeaderboardScore(c, leaderboardId)
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Character.Name)
            .Select((x, idx) => new
            {
                rank = idx + 1,
                character_guid = x.Character.CharacterGuid,
                name = x.Character.Name ?? "Unknown",
                current_value = x.Score
            })
            .ToList();

        var pageResults = ranked
            .Skip((page - 1) * per_page)
            .Take(per_page)
            .ToArray();

        return new
        {
            page = page,
            total_count = ranked.Count,
            results = pageResults
        };
    }

    [Route("api/v3/characters/{characterId}/leaderboards/{leaderboardId}")]
    [HttpGet]
    [Produces("application/json")]
    public object GetCharacterLeaderboard(string characterId, string leaderboardId)
    {
        if (!ulong.TryParse(characterId, out var charGuid))
        {
            return new
            {
                rank = (int?)null,
                name = string.Empty,
                current_value = 0L
            };
        }

        var characters = _chars.GetCharacters()?.Characters ?? [];
        var ranked = characters
            .Select(c => new
            {
                Character = c,
                Score = ComputeLeaderboardScore(c, leaderboardId)
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Character.Name)
            .ToList();

        int index = ranked.FindIndex(x => x.Character.CharacterGuid == charGuid);
        if (index < 0)
        {
            return new
            {
                rank = (int?)null,
                name = string.Empty,
                current_value = 0L
            };
        }

        var match = ranked[index];
        return new
        {
            rank = (int?)(index + 1),
            name = match.Character.Name ?? string.Empty,
            current_value = match.Score
        };
    }

    private static long ComputeLeaderboardScore(Character c, string leaderboardId)
    {
        if (string.IsNullOrEmpty(leaderboardId))
        {
            return (c.CurrentLevel * 100_000L) + c.Experience;
        }

        var key = leaderboardId.ToLowerInvariant();
        if (key.Contains("time"))
        {
            return c.TimePlayedSecs;
        }

        if (key.Contains("crystite") || key.Contains("wealth"))
        {
            return c.Crystite;
        }

        if (key.Contains("mission"))
        {
            return c.CompletedMissions?.Count ?? 0;
        }

        return (c.CurrentLevel * 100_000L) + c.Experience;
    }
}
