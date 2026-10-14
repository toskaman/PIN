using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Login.Models;

namespace WebHost.ClientApi.Login;

[ApiController]
public class LoginController : ControllerBase
{
    [Route("api/v1/login_alerts")]
    [HttpGet]
    public object GetLoginAlerts()
    {
        // Contract (AccountLogin.lua OnAlertsResponse): a JSON array iterated with ipairs,
        // each entry read as alert.message. An empty array hides the alerts box.
        // The previous HttpResponseMessage return was serialized by ASP.NET Core as a JSON
        // object describing the message (not its HTML body), which the client cannot use.
        return Array.Empty<object>();
    }

    private static readonly Dictionary<uint, uint> StreakRewardItemTypes = new()
    {
        [1] = 93675,
        [2] = 96772,
        [3] = 96771,
        [4] = 96770,
        [5] = 96769,
        [6] = 96768,
        [7] = 96767
    };

    [Route("api/v3/characters/{characterId}/login_streak")]
    [HttpGet]
    public object GetLoginStreak(string characterId)
    {
        if (string.IsNullOrEmpty(characterId) || !ulong.TryParse(characterId, out var charGuid))
        {
            return new { };
        }

        var repo = new Characters.CharactersRepository();
        var character = repo.GetCharacter(charGuid);
        int streak = character != null && character.ConsecutiveDays > 0 ? character.ConsecutiveDays : 1;
        string lastUpdated = character?.LastLoginDate ?? DateTime.UtcNow.ToString("yyyy-MM-dd");
        string firstLogin = character?.CreatedAt.ToString("yyyy-MM-dd") ?? lastUpdated;

        uint streakKey = (uint)Math.Clamp(streak, 1, 7);
        uint itemType = StreakRewardItemTypes.GetValueOrDefault(streakKey, 93675u);

        // If today's reward has already been claimed, loot_result is empty so BOOST_BUTTON is disabled
        string lootResult = character != null && character.DailyItemClaimed
            ? "[]"
            : $"[{{\"item_type\":{itemType},\"quantity\":1}}]";

        var loginStreak = new LoginStreak
        {
            Id = 290248022,
            CharacterGuid = charGuid,
            Streak = (uint)streak,
            FirstLogin = firstLogin,
            LastUpdated = lastUpdated,
            LootResult = lootResult
        };

        return loginStreak;
    }

    [Route("api/v3/daily_rewards")]
    [HttpGet]
    public object GetDailyRewards()
    {
        var dailyRewards = new Dictionary<string, List<DailyRewards>>
        {
            ["1"] = [new DailyRewards { Day = 1, ItemType = 93675, Quantity = 1 }],
            ["2"] = [new DailyRewards { Day = 2, ItemType = 96772, Quantity = 1 }],
            ["3"] = [new DailyRewards { Day = 3, ItemType = 96771, Quantity = 1 }],
            ["4"] = [new DailyRewards { Day = 4, ItemType = 96770, Quantity = 1 }],
            ["5"] = [new DailyRewards { Day = 5, ItemType = 96769, Quantity = 1 }],
            ["6"] = [new DailyRewards { Day = 6, ItemType = 96768, Quantity = 1 }],
            ["7"] = [new DailyRewards { Day = 7, ItemType = 96767, Quantity = 1 }]
        };

        return dailyRewards;
    }
}