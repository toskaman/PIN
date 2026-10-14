using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using WebHost.ClientApi.Zones.Models;

namespace WebHost.ClientApi.Zones;

[ApiController]
public class ZonesController : ControllerBase
{
    private static readonly ConcurrentDictionary<uint, ZoneSettings> _zones = InitZones();

    [Route("api/v1/zones/queue_ids")]
    [HttpGet]
    public object ZoneQueue()
    {
        return new { };
    }

    [Route("api/v2/zone_settings")]
    [HttpGet]
    [Produces("application/json")]
    public object ZoneSettings()
    {
        return _zones.Values;
    }

    [Route("api/v2/zone_settings/context/{context}")]
    [HttpGet]
    [Produces("application/json")]
    public object ZoneSettingsByContext(string context)
    {
        return _zones.Values;
    }

    [Route("api/v2/zone_settings/gametype/{gametype}")]
    [HttpGet]
    [Produces("application/json")]
    public object ZoneSettingsByGametype(string gametype)
    {
        var filtered = _zones.Values.Where(z => string.Equals(z.Gametype, gametype, StringComparison.OrdinalIgnoreCase)).ToList();
        return filtered.Count > 0 ? filtered : _zones.Values;
    }

    [Route("api/v2/zone_settings/zone/{zone}")]
    [HttpGet]
    [Produces("application/json")]
    public object ZoneSettingsByZone(uint zone)
    {
        var match = _zones.Values.FirstOrDefault(z => z.ZoneId == zone);
        return match != null ? (object)match : _zones.Values;
    }

    private static ConcurrentDictionary<uint, ZoneSettings> InitZones()
    {
        var dict = new ConcurrentDictionary<uint, ZoneSettings>();

        // 1. Baneclaw Raid (20 players, Lv 37+)
        var baneclaw = new ZoneSettings
        {
            Id = 2821,
            ZoneId = 1051,
            Description = "Baneclaw",
            QueueingEnabled = true,
            ChallengeEnabled = false,
            SkipMatchmaking = true,
            TeamCount = 1,
            MinPlayersPerTeam = 10,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 20,
            ChallengeMinPlayersPerTeam = 0,
            ChallengeMaxPlayersPerTeam = 0,
            Gametype = Zone.GameType.RAID.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_BOSS_BANECLAW",
            DisplayedGametype = "MATCH_MAP_BOSS_BANECLAW",
            RotationPriority = 1,
            MissionId = "1080",
            SortOrder = null,
            XpBonus = 0.0f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_BOSS_BANECLAW_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/baneclaw/tbn.png",
                Screenshot = ["/assets/zones/baneclaw/01.png", "/assets/zones/baneclaw/02.png", "/assets/zones/baneclaw/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements =
            [
                new CertRequirements
                {
                    Id = 1021,
                    ZoneSettingId = 2821,
                    Presence = "present",
                    CertId = 784,
                    AuthorizePosition = "all",
                    DifficultyKey = null
                }
            ],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 1021,
                    ZoneSettingId = 2821,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 37,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 20,
                    MinPlayersAccept = 20,
                    MaxPlayers = 20,
                    GroupMinPlayers = 10,
                    GroupMaxPlayers = 20,
                    DisplayLevel = 37,
                    MaxSuggestedLevel = 40
                }
            ]
        };
        dict[baneclaw.Id] = baneclaw;

        // 2. Kanaloa Raid (20 players, Lv 39+)
        var kanaloa = new ZoneSettings
        {
            Id = 2721,
            ZoneId = 1022,
            Description = "Kanaloa",
            QueueingEnabled = false, // Round 8: no zone 1022 in prod-1962
            ChallengeEnabled = false,
            SkipMatchmaking = true,
            TeamCount = 1,
            MinPlayersPerTeam = 10,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 20,
            ChallengeMinPlayersPerTeam = 0,
            ChallengeMaxPlayersPerTeam = 0,
            Gametype = Zone.GameType.RAID.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_BOSS_KANALOA",
            DisplayedGametype = "MATCH_MAP_BOSS_KANALOA",
            RotationPriority = 1,
            MissionId = "1081",
            SortOrder = null,
            XpBonus = 0.0f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_BOSS_KANALOA_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/kanaloa/tbn.png",
                Screenshot = ["/assets/zones/kanaloa/01.png", "/assets/zones/kanaloa/02.png", "/assets/zones/kanaloa/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements =
            [
                new CertRequirements
                {
                    Id = 1321,
                    ZoneSettingId = 2721,
                    Presence = "present",
                    CertId = 785,
                    AuthorizePosition = "all",
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString()
                },
                new CertRequirements
                {
                    Id = 1421,
                    ZoneSettingId = 2721,
                    Presence = "present",
                    CertId = 4905,
                    AuthorizePosition = "all",
                    DifficultyKey = Zone.DifficultyKey.HARD_MODE.ToString()
                }
            ],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 3721,
                    ZoneSettingId = 2721,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 39,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 20,
                    MinPlayersAccept = 20,
                    MaxPlayers = 20,
                    GroupMinPlayers = 10,
                    GroupMaxPlayers = 20,
                    DisplayLevel = 39,
                    MaxSuggestedLevel = 40
                },
                new DifficultyLevels
                {
                    Id = 3821,
                    ZoneSettingId = 2721,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_HARD.ToString(),
                    MinLevel = 39,
                    DifficultyKey = Zone.DifficultyKey.HARD_MODE.ToString(),
                    MinPlayers = 20,
                    MinPlayersAccept = 20,
                    MaxPlayers = 20,
                    GroupMinPlayers = 10,
                    GroupMaxPlayers = 20,
                    DisplayLevel = 39,
                    MaxSuggestedLevel = 40
                }
            ]
        };
        dict[kanaloa.Id] = kanaloa;

        // 3. Operation Miru (5 players, Lv 40+)
        var miru = new ZoneSettings
        {
            Id = 3001,
            ZoneId = 1069,
            Description = "Operation Miru",
            QueueingEnabled = true,
            ChallengeEnabled = true,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 1,
            ChallengeMaxPlayersPerTeam = 5,
            Gametype = Zone.GameType.MISSION.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_OPERATION_MIRU",
            DisplayedGametype = "INSTANCE_QUEUE_GAMETYPE_ARES",
            RotationPriority = 1,
            MissionId = "1069",
            SortOrder = "1",
            XpBonus = 0.1f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "OPERATION_MIRU_QUEUE",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/operation_miru/tbn.png",
                Screenshot = ["/assets/zones/operation_miru/01.png", "/assets/zones/operation_miru/02.png", "/assets/zones/operation_miru/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6925,
                    ZoneSettingId = 3001,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 40,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 40,
                    MaxSuggestedLevel = 45
                },
                new DifficultyLevels
                {
                    Id = 7025,
                    ZoneSettingId = 3001,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_CHALLENGE.ToString(),
                    MinLevel = 40,
                    DifficultyKey = Zone.DifficultyKey.CHALLENGE_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 40,
                    MaxSuggestedLevel = 45
                },
                new DifficultyLevels
                {
                    Id = 9125,
                    ZoneSettingId = 3001,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_HARD.ToString(),
                    MinLevel = 45,
                    DifficultyKey = Zone.DifficultyKey.HARD_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 45,
                    MaxSuggestedLevel = 45
                }
            ]
        };
        dict[miru.Id] = miru;

        // 4. Blackwater Anomaly (5 players, Lv 35+)
        var bwa = new ZoneSettings
        {
            Id = 3002,
            ZoneId = 833,
            Description = "Melding Fragment Blackwater Anomaly",
            QueueingEnabled = true,
            ChallengeEnabled = true,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 1,
            ChallengeMaxPlayersPerTeam = 5,
            Gametype = Zone.GameType.CAMPAIGN.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_BLACKWATER_ANOMALY",
            DisplayedGametype = "INSTANCE_QUEUE_GAMETYPE_MELDING",
            RotationPriority = 1,
            MissionId = "507",
            SortOrder = "6",
            XpBonus = 0.1f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_BLACKWATER_ANOMALY_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/blackwater_anomaly/tbn.png",
                Screenshot = ["/assets/zones/blackwater_anomaly/01.png", "/assets/zones/blackwater_anomaly/02.png", "/assets/zones/blackwater_anomaly/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6926,
                    ZoneSettingId = 3002,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 35,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 35,
                    MaxSuggestedLevel = 45
                },
                new DifficultyLevels
                {
                    Id = 7026,
                    ZoneSettingId = 3002,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_CHALLENGE.ToString(),
                    MinLevel = 35,
                    DifficultyKey = Zone.DifficultyKey.CHALLENGE_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 35,
                    MaxSuggestedLevel = 45
                },
                new DifficultyLevels
                {
                    Id = 9126,
                    ZoneSettingId = 3002,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_HARD.ToString(),
                    MinLevel = 45,
                    DifficultyKey = Zone.DifficultyKey.HARD_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 45,
                    MaxSuggestedLevel = 45
                }
            ]
        };
        dict[bwa.Id] = bwa;

        // 5. Defense of Dredge (10 players, Lv 45+)
        var dredge = new ZoneSettings
        {
            Id = 3003,
            ZoneId = 1173,
            Description = "Defense of Dredge",
            QueueingEnabled = true,
            ChallengeEnabled = false,
            SkipMatchmaking = true,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 10,
            ChallengeMinPlayersPerTeam = 0,
            ChallengeMaxPlayersPerTeam = 0,
            Gametype = Zone.GameType.RAID.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_DEFENSE_OF_DREDGE",
            DisplayedGametype = "MATCH_MAP_DEFENSE_OF_DREDGE",
            RotationPriority = 1,
            MissionId = "1163",
            SortOrder = "1",
            XpBonus = 0.2f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_DEFENSE_OF_DREDGE_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/defense_of_dredge/tbn.png",
                Screenshot = ["/assets/zones/defense_of_dredge/01.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6927,
                    ZoneSettingId = 3003,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 45,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 10,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 10,
                    DisplayLevel = 45,
                    MaxSuggestedLevel = 45
                },
                new DifficultyLevels
                {
                    Id = 9127,
                    ZoneSettingId = 3003,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_HARD.ToString(),
                    MinLevel = 45,
                    DifficultyKey = Zone.DifficultyKey.HARD_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 10,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 10,
                    DisplayLevel = 45,
                    MaxSuggestedLevel = 45
                }
            ]
        };
        dict[dredge.Id] = dredge;

        // 6. Operation High Tide (5 players, Lv 40+)
        var highTide = new ZoneSettings
        {
            Id = 3004,
            ZoneId = 1093,
            Description = "Operation High Tide",
            QueueingEnabled = true,
            ChallengeEnabled = true,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 1,
            ChallengeMaxPlayersPerTeam = 5,
            Gametype = Zone.GameType.MISSION.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_HIGH_TIDE",
            DisplayedGametype = "INSTANCE_QUEUE_GAMETYPE_ARES",
            RotationPriority = 1,
            MissionId = "1070",
            SortOrder = "2",
            XpBonus = 0.1f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_HIGH_TIDE_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/high_tide/tbn.png",
                Screenshot = ["/assets/zones/high_tide/01.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6928,
                    ZoneSettingId = 3004,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 40,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 40,
                    MaxSuggestedLevel = 45
                },
                new DifficultyLevels
                {
                    Id = 7028,
                    ZoneSettingId = 3004,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_CHALLENGE.ToString(),
                    MinLevel = 40,
                    DifficultyKey = Zone.DifficultyKey.CHALLENGE_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 40,
                    MaxSuggestedLevel = 45
                }
            ]
        };
        dict[highTide.Id] = highTide;

        // 7. Proving Ground (5 players, Lv 20+)
        var provingGround = new ZoneSettings
        {
            Id = 2121,
            ZoneId = 1155,
            Description = "Chapter 1: Proving Ground",
            QueueingEnabled = true,
            ChallengeEnabled = true,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 1,
            ChallengeMaxPlayersPerTeam = 5,
            Gametype = Zone.GameType.CAMPAIGN.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_PROVING_GROUND",
            DisplayedGametype = "MATCH_MAP_PROVING_GROUND",
            RotationPriority = 1,
            MissionId = "497",
            SortOrder = "3",
            XpBonus = 0.0f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_PROVING_GROUND_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/proving_ground/tbn.png",
                Screenshot = ["/assets/zones/proving_ground/01.png", "/assets/zones/proving_ground/02.png", "/assets/zones/proving_ground/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6922,
                    ZoneSettingId = 2121,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 20,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 20,
                    MaxSuggestedLevel = 40
                },
                new DifficultyLevels
                {
                    Id = 7022,
                    ZoneSettingId = 2121,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_CHALLENGE.ToString(),
                    MinLevel = 20,
                    DifficultyKey = Zone.DifficultyKey.CHALLENGE_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 20,
                    MaxSuggestedLevel = 40
                },
                new DifficultyLevels
                {
                    Id = 9122,
                    ZoneSettingId = 2121,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_HARD.ToString(),
                    MinLevel = 45,
                    DifficultyKey = Zone.DifficultyKey.HARD_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 45,
                    MaxSuggestedLevel = 45
                }
            ]
        };
        dict[provingGround.Id] = provingGround;

        // 8. Crash Down (5 players, Lv 1+)
        var crashDown = new ZoneSettings
        {
            Id = 2101,
            ZoneId = 1003,
            Description = "Chapter 1: Crash Down",
            QueueingEnabled = true,
            ChallengeEnabled = false,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 0,
            ChallengeMaxPlayersPerTeam = 0,
            Gametype = Zone.GameType.CAMPAIGN.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_HARVESTER_ISLAND",
            DisplayedGametype = "MATCH_MAP_HARVESTER_ISLAND",
            RotationPriority = 1,
            MissionId = "495",
            SortOrder = "1",
            XpBonus = 0.0f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_HARVESTER_ISLAND_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/blackwater/tbn.png",
                Screenshot = ["/assets/zones/blackwater/01.png", "/assets/zones/blackwater/02.png", "/assets/zones/blackwater/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6920,
                    ZoneSettingId = 2101,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 1,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 1,
                    MaxSuggestedLevel = 20
                }
            ]
        };
        dict[crashDown.Id] = crashDown;

        // 9. Bandit Cave (5 players, Lv 10+)
        var banditCave = new ZoneSettings
        {
            Id = 2102,
            ZoneId = 864,
            Description = "Chapter 1: Bandit Cave",
            QueueingEnabled = true,
            ChallengeEnabled = false,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 0,
            ChallengeMaxPlayersPerTeam = 0,
            Gametype = Zone.GameType.CAMPAIGN.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_BANDIT_CAVE",
            DisplayedGametype = "INSTANCE_QUEUE_GAMETYPE_ARES",
            RotationPriority = 1,
            MissionId = "491",
            SortOrder = "2",
            XpBonus = 0.0f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_BANDIT_CAVE_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/tanken_caverns/tbn.png",
                Screenshot = ["/assets/zones/tanken_caverns/01.png", "/assets/zones/tanken_caverns/02.png", "/assets/zones/tanken_caverns/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6921,
                    ZoneSettingId = 2102,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 10,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 10,
                    MaxSuggestedLevel = 25
                }
            ]
        };
        dict[banditCave.Id] = banditCave;

        // 10. Power Grab (5 players, Lv 25+)
        var powerGrab = new ZoneSettings
        {
            Id = 2104,
            ZoneId = 1007,
            Description = "Chapter 1: Power Grab",
            QueueingEnabled = true,
            ChallengeEnabled = false,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 0,
            ChallengeMaxPlayersPerTeam = 0,
            Gametype = Zone.GameType.CAMPAIGN.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_POWER_GRAB",
            DisplayedGametype = "MATCH_MAP_POWER_GRAB",
            RotationPriority = 1,
            MissionId = "502",
            SortOrder = "4",
            XpBonus = 0.0f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_POWER_GRAB_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/power_grab/tbn.png",
                Screenshot = ["/assets/zones/power_grab/01.png", "/assets/zones/power_grab/02.png", "/assets/zones/power_grab/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6923,
                    ZoneSettingId = 2104,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 25,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 25,
                    MaxSuggestedLevel = 35
                }
            ]
        };
        dict[powerGrab.Id] = powerGrab;

        // 11. Risky Business (5 players, Lv 30+)
        var riskyBusiness = new ZoneSettings
        {
            Id = 2105,
            ZoneId = 1008,
            Description = "Chapter 1: Risky Business",
            QueueingEnabled = true,
            ChallengeEnabled = false,
            SkipMatchmaking = false,
            TeamCount = 1,
            MinPlayersPerTeam = 1,
            MinPlayersAcceptPerTeam = 0,
            MaxPlayersPerTeam = 5,
            ChallengeMinPlayersPerTeam = 0,
            ChallengeMaxPlayersPerTeam = 0,
            Gametype = Zone.GameType.CAMPAIGN.ToString().ToLowerInvariant(),
            DisplayedName = "MATCH_MAP_RISKY_BUSINESS",
            DisplayedGametype = "MATCH_MAP_RISKY_BUSINESS",
            RotationPriority = 1,
            MissionId = "506",
            SortOrder = "5",
            XpBonus = 0.0f,
            InstanceTypePool = Zone.InstancePoolType.PVE.ToString().ToLowerInvariant(),
            CertRequired = false,
            IsPreviewZone = false,
            DisplayedDesc = "MATCH_MAP_RISKY_BUSINESS_DESC",
            RewardWinner = new RewardWinner { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            RewardLoser = new RewardLoser { Items = Array.Empty<Array>(), Loots = Array.Empty<Array>() },
            Images = new ZoneImages
            {
                Thumbnail = "/assets/zones/risky_business/tbn.png",
                Screenshot = ["/assets/zones/risky_business/01.png", "/assets/zones/risky_business/02.png", "/assets/zones/risky_business/03.png"],
                Lfg = "/assets/zones/zone-ss.png"
            },
            CertRequirements = [],
            DifficultyLevels =
            [
                new DifficultyLevels
                {
                    Id = 6924,
                    ZoneSettingId = 2105,
                    UiString = Zone.UIString.INSTANCE_DIFFICULTY_NORMAL.ToString(),
                    MinLevel = 30,
                    DifficultyKey = Zone.DifficultyKey.NORMAL_MODE.ToString(),
                    MinPlayers = 1,
                    MinPlayersAccept = 1,
                    MaxPlayers = 5,
                    GroupMinPlayers = 1,
                    GroupMaxPlayers = 5,
                    DisplayLevel = 30,
                    MaxSuggestedLevel = 40
                }
            ]
        };
        dict[riskyBusiness.Id] = riskyBusiness;

        return dict;
    }
}
