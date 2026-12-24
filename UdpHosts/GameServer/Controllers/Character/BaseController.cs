using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Protocol;
using AeroMessages.GSS;
using AeroMessages.GSS.AreaVisualData.Event;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using AeroMessages.Matrix;
using GameServer.Data;
using GameServer.Entities;
using GameServer.Entities.AreaVisualData;
using GameServer.Entities.Carryable;
using GameServer.Entities.Character;
using GameServer.Entities.Turret;
using GameServer.Entities.Vehicle;
using GameServer.Extensions;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Combat;
using GameServer.Systems.Encounters;
using GameServer.Systems.Fabrication;
using GameServer.Systems.Missions;
using GameServer.Systems.Resources;
using GameServer.Test;
using Serilog;
using static AeroMessages.GSS.Character.Command.NonDevDebugCommand;
using LoadoutVisualType = AeroMessages.GSS.Character.LoadoutConfig_Visual.LoadoutVisualType;
using TimedDailyRewardData = AeroMessages.GSS.Character.Controller.TimedDailyRewardData;
using TimedDailyRewardResultData = AeroMessages.GSS.Character.Controller.TimedDailyRewardResultData;

namespace GameServer.Controllers.Character;

[Typecode(GssCharacterView.BaseController)]
public class BaseController : Base
{
    private ILogger _logger = Log.ForContext<CharacterEntity>();

    public override void Init(INetworkClient client, IPlayer player, IShard shard, ILogger logger)
    {
        _logger = logger.ForContext<CharacterEntity>();
    }

    [MessageID(GssCharacterCommand.FetchQueueInfo)]
    public void FetchQueueInfo(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var fetchQueueInfoResponse = new FetchQueueInfoResponse
        {
            Succes = 1,
            Queues = GetAvailableQueues()
        };

        if (client.NetChannels.TryGetValue(ChannelType.ReliableGss, out var reliableChannel) && player.CharacterEntity != null)
        {
            reliableChannel.SendMessage(fetchQueueInfoResponse, player.CharacterEntity.EntityId);
        }
    }

    [MessageID(GssCharacterCommand.MatchQueue)]
    public void MatchQueue(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<MatchQueue>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer == null)
        {
            return;
        }

        var requestedQueue = req.Queues is { Length: > 0 } ? req.Queues[0] : default;
        var availableQueue = GetAvailableQueues().FirstOrDefault(q => q.QueueId == requestedQueue.QueueId && q.Qualifies != 0);
        var hasQueue = requestedQueue.QueueId != 0 && availableQueue.QueueId == requestedQueue.QueueId;
        var validDifficulty = requestedQueue.DifficultyId == 0
            || (availableQueue.Difficulties?.Any(d => d.DifficultyId == requestedQueue.DifficultyId) == true);
        var targetZoneId = hasQueue && validDifficulty
            ? GetZoneIdForQueue(requestedQueue.QueueId)
            : 0;
        var zone = targetZoneId != 0 ? DataUtils.GetZone(targetZoneId) : null;
        var accepted = player.CharacterEntity != null && zone?.ID == targetZoneId;

        var matchQueueResponse = new AeroMessages.GSS.Character.Event.MatchQueueResponse
        {
            Unk1 = accepted ? (sbyte)1 : (sbyte)0,
            Unk2 = accepted ? (byte)1 : (byte)0,
            Unk3 = accepted && req.Queues != null ? req.Queues.Select(q => (ulong)q.QueueId).ToArray() : [],
            Unk4 = 0,
            Unk5 = 0,
            Unk6 = 0,
            Unk7 = 0
        };

        if (client.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel) && player.CharacterEntity != null)
        {
            channel.SendMessage(matchQueueResponse, player.CharacterEntity.EntityId);
        }

        if (accepted)
        {
            NetworkPlayer.BeginExitZone(netPlayer);
            netPlayer.EnterZone(zone);
        }
    }

    [MessageID(GssCharacterCommand.ClearSavedMatchQueue)]
    public void ClearSavedMatchQueue(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger.Information("Player 0x{PlayerId:X16} cleared match queue", player.PlayerId);

        var clearResponse = new AeroMessages.GSS.Character.Event.MatchQueueResponse
        {
            Unk1 = 0,
            Unk2 = 0,
            Unk3 = [],
            Unk4 = 0,
            Unk5 = 0,
            Unk6 = 0,
            Unk7 = 0
        };

        if (client.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel) && player.CharacterEntity != null)
        {
            channel.SendMessage(clearResponse, player.CharacterEntity.EntityId);
        }
    }

    [MessageID(GssCharacterCommand.JoinSquadLeadersArc)]
    public void JoinSquadLeadersArc(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var netPlayer = player as INetworkPlayer;
        if (netPlayer == null || client.AssignedShard == null)
        {
            return;
        }

        var squadId = player.CharacterEntity?.SquadId ?? 0;
        if (squadId == 0)
        {
            return;
        }

        var squadmates = client.AssignedShard.Clients.Values
            .OfType<INetworkPlayer>()
            .Where(np => np.CharacterEntity?.SquadId == squadId && np.PlayerId != netPlayer.PlayerId)
            .ToList();

        var leader = squadmates.FirstOrDefault(sm => sm.CharacterEntity != null && sm.CharacterEntity.IsSquadLeader) ?? squadmates.FirstOrDefault();
        if (leader != null && leader.CurrentZone != null && leader.CurrentZone.ID != netPlayer.CurrentZone?.ID)
        {
            NetworkPlayer.BeginExitZone(netPlayer);
            netPlayer.EnterZone(leader.CurrentZone);
        }
    }

    public static uint GetZoneIdForQueue(uint queueId)
    {
        var direct = queueId switch
        {
            3001 => 1069u, // Operation Miru
            3002 => 833u,  // Blackwater Anomaly
            3003 => 1173u, // Defense of Dredge (prod-1962 ZoneRecord 1173; 1032 has no client zone file)
            3004 => 1093u, // Operation High Tide
            2821 => 1051u, // Baneclaw
            2721 => 1022u, // Kanaloa
            2101 => 1003u, // Crash Down
            2102 => 864u,  // Bandit Cave
            2121 => 1155u, // Prison Break / Hamerkop ADX (861 has no client zone file)
            2104 => 1007u, // Power Grab
            2105 => 1008u, // Risky Business
            2001 => 1100u, // M01 Everything Is Shadow
            2002 => 1104u, // M02 Bathsheba
            2004 => 1102u, // M04 Razorwind
            2005 => 1117u, // M05 No Exit
            2006 => 1113u, // M06 Safe House
            2007 => 1101u, // M07 Trespass
            2008 => 1134u, // M08 Catch Of The Day
            2009 => 1099u, // M09 Taken
            2010 => 1106u, // M10 Off The Grid
            2011 => 1114u, // M11 Consequence
            2013 => 1154u, // M13 Accelerate
            2015 => 803u,  // M15 Agrievan
            2017 => 1151u, // M17 SOS
            2019 => 1171u, // M19 Gatecrasher
            2020 => 833u,  // M20 Razor's Edge
            2022 => 1181u, // M22 Homecoming
            2023 => 1089u, // OP03 ARES Team
            2024 => 1163u, // Holdout Jericho
            _ => 0u
        };

        if (direct != 0)
        {
            return direct;
        }

        if (MissionService.ZoneToMissionMap.ContainsKey(queueId))
        {
            return queueId;
        }

        return 0;
    }

    public static FetchQueueData[] GetAvailableQueues()
    {
        return
        [
            // Operation Miru (5 players, Lv 40+)
            new FetchQueueData
            {
                QueueId = 3001,
                Qualifies = 1,
                ChallengeEnabled = 1,
                Gametype = "mission",
                DisplayKeyName = "MATCH_MAP_OPERATION_MIRU",
                DisplayKeyDesc = "OPERATION_MIRU_QUEUE",
                ZoneId = 1069,
                MissionId = 1069,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6925, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 40, DisplayLevel = 40, MaxSuggestedLevel = 45, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 },
                    new QueueDifficultiesData { DifficultyId = 7025, UiString = "INSTANCE_DIFFICULTY_CHALLENGE", MinLevel = 40, DisplayLevel = 40, MaxSuggestedLevel = 45, DifficultyKey = "CHALLENGE_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 },
                    new QueueDifficultiesData { DifficultyId = 9125, UiString = "INSTANCE_DIFFICULTY_HARD", MinLevel = 45, DisplayLevel = 45, MaxSuggestedLevel = 45, DifficultyKey = "HARD_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [new QueueRewardsLootData { LootTableId = 10135, DifficultyKey = "NORMAL_MODE" }],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Blackwater Anomaly (5 players, Lv 35+)
            new FetchQueueData
            {
                QueueId = 3002,
                Qualifies = 1,
                ChallengeEnabled = 1,
                Gametype = "campaign",
                DisplayKeyName = "MATCH_MAP_BLACKWATER_ANOMALY",
                DisplayKeyDesc = "MATCH_MAP_BLACKWATER_ANOMALY_DESC",
                ZoneId = 833,
                MissionId = 507,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6926, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 35, DisplayLevel = 35, MaxSuggestedLevel = 45, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 },
                    new QueueDifficultiesData { DifficultyId = 7026, UiString = "INSTANCE_DIFFICULTY_CHALLENGE", MinLevel = 35, DisplayLevel = 35, MaxSuggestedLevel = 45, DifficultyKey = "CHALLENGE_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 },
                    new QueueDifficultiesData { DifficultyId = 9126, UiString = "INSTANCE_DIFFICULTY_HARD", MinLevel = 45, DisplayLevel = 45, MaxSuggestedLevel = 45, DifficultyKey = "HARD_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [new QueueRewardsLootData { LootTableId = 10136, DifficultyKey = "NORMAL_MODE" }],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Defense of Dredge (10 players, Lv 45+)
            new FetchQueueData
            {
                QueueId = 3003,
                Qualifies = 1,
                ChallengeEnabled = 1,
                Gametype = "raid",
                DisplayKeyName = "MATCH_MAP_DEFENSE_OF_DREDGE",
                DisplayKeyDesc = "MATCH_MAP_DEFENSE_OF_DREDGE_DESC",
                ZoneId = 1173,
                MissionId = 1163,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6927, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 45, DisplayLevel = 45, MaxSuggestedLevel = 45, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 10, PlayerCount2 = 10, PlayerCount3 = 10, MinPlayers = 1, MaxPlayers = 10 },
                    new QueueDifficultiesData { DifficultyId = 9127, UiString = "INSTANCE_DIFFICULTY_HARD", MinLevel = 45, DisplayLevel = 45, MaxSuggestedLevel = 45, DifficultyKey = "HARD_MODE", PlayerCount1 = 10, PlayerCount2 = 10, PlayerCount3 = 10, MinPlayers = 1, MaxPlayers = 10 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [new QueueRewardsLootData { LootTableId = 10137, DifficultyKey = "NORMAL_MODE" }],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Operation High Tide (5 players, Lv 40+)
            new FetchQueueData
            {
                QueueId = 3004,
                Qualifies = 1,
                ChallengeEnabled = 1,
                Gametype = "mission",
                DisplayKeyName = "MATCH_MAP_HIGH_TIDE",
                DisplayKeyDesc = "MATCH_MAP_HIGH_TIDE_DESC",
                ZoneId = 1093,
                MissionId = 1070,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6928, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 40, DisplayLevel = 40, MaxSuggestedLevel = 45, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 },
                    new QueueDifficultiesData { DifficultyId = 7028, UiString = "INSTANCE_DIFFICULTY_CHALLENGE", MinLevel = 40, DisplayLevel = 40, MaxSuggestedLevel = 45, DifficultyKey = "CHALLENGE_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [new QueueRewardsLootData { LootTableId = 10138, DifficultyKey = "NORMAL_MODE" }],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Baneclaw Raid (20 players, Lv 37+)
            new FetchQueueData
            {
                QueueId = 2821,
                Qualifies = 1,
                ChallengeEnabled = 0,
                Gametype = "raid",
                DisplayKeyName = "MATCH_MAP_BOSS_BANECLAW",
                DisplayKeyDesc = "MATCH_MAP_BOSS_BANECLAW_DESC",
                ZoneId = 1051,
                MissionId = 1080,
                Certs = [new QueueCertsData { CertId = 784, Passed = 1 }],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6929, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 37, DisplayLevel = 37, MaxSuggestedLevel = 40, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 20, PlayerCount2 = 20, PlayerCount3 = 20, MinPlayers = 10, MaxPlayers = 20 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [new QueueRewardsLootData { LootTableId = 5314, DifficultyKey = "NORMAL_MODE" }],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Kanaloa Raid (20 players, Lv 39+). Round 8: prod-1962 ships no zone 1022 (no ZoneRecord, no client
            // .zone file), so the queue is listed but not joinable (Qualifies = 0; MatchQueue rejects it).
            new FetchQueueData
            {
                QueueId = 2721,
                Qualifies = 0,
                ChallengeEnabled = 0,
                Gametype = "raid",
                DisplayKeyName = "MATCH_MAP_BOSS_KANALOA",
                DisplayKeyDesc = "MATCH_MAP_BOSS_KANALOA_DESC",
                ZoneId = 1022,
                MissionId = 1081,
                Certs = [new QueueCertsData { CertId = 785, Passed = 1 }],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6930, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 39, DisplayLevel = 39, MaxSuggestedLevel = 40, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 20, PlayerCount2 = 20, PlayerCount3 = 20, MinPlayers = 10, MaxPlayers = 20 },
                    new QueueDifficultiesData { DifficultyId = 9130, UiString = "INSTANCE_DIFFICULTY_HARD", MinLevel = 39, DisplayLevel = 39, MaxSuggestedLevel = 40, DifficultyKey = "HARD_MODE", PlayerCount1 = 20, PlayerCount2 = 20, PlayerCount3 = 20, MinPlayers = 10, MaxPlayers = 20 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [new QueueRewardsLootData { LootTableId = 6128, DifficultyKey = "NORMAL_MODE" }],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Crash Down (5 players, Lv 1+)
            new FetchQueueData
            {
                QueueId = 2101,
                Qualifies = 1,
                ChallengeEnabled = 0,
                Gametype = "campaign",
                DisplayKeyName = "MATCH_MAP_HARVESTER_ISLAND",
                DisplayKeyDesc = "MATCH_MAP_HARVESTER_ISLAND_DESC",
                ZoneId = 1003,
                MissionId = 495,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6920, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 1, DisplayLevel = 1, MaxSuggestedLevel = 20, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Bandit Cave (5 players, Lv 10+)
            new FetchQueueData
            {
                QueueId = 2102,
                Qualifies = 1,
                ChallengeEnabled = 0,
                Gametype = "campaign",
                DisplayKeyName = "MATCH_MAP_BANDIT_CAVE",
                DisplayKeyDesc = "MATCH_MAP_BANDIT_CAVE_DESC",
                ZoneId = 864,
                MissionId = 491,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6921, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 10, DisplayLevel = 10, MaxSuggestedLevel = 25, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Proving Ground (5 players, Lv 20+)
            new FetchQueueData
            {
                QueueId = 2121,
                Qualifies = 1,
                ChallengeEnabled = 0,
                Gametype = "campaign",
                DisplayKeyName = "MATCH_MAP_PROVING_GROUND",
                DisplayKeyDesc = "MATCH_MAP_PROVING_GROUND_DESC",
                ZoneId = 1155,
                MissionId = 497,
                Certs = [new QueueCertsData { CertId = 3589, Passed = 1 }],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6922, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 20, DisplayLevel = 20, MaxSuggestedLevel = 40, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 },
                    new QueueDifficultiesData { DifficultyId = 7022, UiString = "INSTANCE_DIFFICULTY_CHALLENGE", MinLevel = 20, DisplayLevel = 20, MaxSuggestedLevel = 40, DifficultyKey = "CHALLENGE_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 },
                    new QueueDifficultiesData { DifficultyId = 9122, UiString = "INSTANCE_DIFFICULTY_HARD", MinLevel = 45, DisplayLevel = 45, MaxSuggestedLevel = 45, DifficultyKey = "HARD_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots =
                [
                    new QueueRewardsLootData { LootTableId = 10133, DifficultyKey = "CHALLENGE_MODE" },
                    new QueueRewardsLootData { LootTableId = 10134, DifficultyKey = "HARD_MODE" },
                    new QueueRewardsLootData { LootTableId = 10132, DifficultyKey = "NORMAL_MODE" }
                ],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Power Grab (5 players, Lv 25+)
            new FetchQueueData
            {
                QueueId = 2104,
                Qualifies = 1,
                ChallengeEnabled = 0,
                Gametype = "campaign",
                DisplayKeyName = "MATCH_MAP_POWER_GRAB",
                DisplayKeyDesc = "MATCH_MAP_POWER_GRAB_DESC",
                ZoneId = 1007,
                MissionId = 502,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6923, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 25, DisplayLevel = 25, MaxSuggestedLevel = 35, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            },
            // Risky Business (5 players, Lv 30+)
            new FetchQueueData
            {
                QueueId = 2105,
                Qualifies = 1,
                ChallengeEnabled = 0,
                Gametype = "campaign",
                DisplayKeyName = "MATCH_MAP_RISKY_BUSINESS",
                DisplayKeyDesc = "MATCH_MAP_RISKY_BUSINESS_DESC",
                ZoneId = 1008,
                MissionId = 506,
                Certs = [],
                Difficulties =
                [
                    new QueueDifficultiesData { DifficultyId = 6924, UiString = "INSTANCE_DIFFICULTY_NORMAL", MinLevel = 30, DisplayLevel = 30, MaxSuggestedLevel = 40, DifficultyKey = "NORMAL_MODE", PlayerCount1 = 5, PlayerCount2 = 5, PlayerCount3 = 5, MinPlayers = 1, MaxPlayers = 5 }
                ],
                RewardsWinnerItems = [],
                RewardsWinnerLoots = [],
                RewardsLooserItems = [],
                RewardsLooserLoots = []
            }
        ];
    }

    [MessageID(GssCharacterCommand.PlayerReady)]
    public void PlayerReady(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        player.Ready();
    }

    [MessageID(GssCharacterCommand.MovementInput)]
    public void MovementInput(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var movementInput = packet.Unpack<MovementInput>();

        if (!player.CharacterEntity.Alive || player.Status == IPlayer.PlayerStatus.Loading)
        {
            return; // can't move if you're dead or still loading the zone assets
        }

        client.AssignedShard.Movement.CharacterMovementInput(client, player.CharacterEntity, movementInput);
    }

    [MessageID(GssCharacterCommand.SetMovementSimulation)]
    public void SetMovementSimulation(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var setMovementSimulation = packet.Unpack<SetMovementSimulation>();
        var clampedPeriod = Math.Max((ushort)50, setMovementSimulation.UpdatePeriodMax);
        _logger.Information("SetMovementSimulation UpdatePeriodMax: {UpdatePeriodMax} (Clamped: {Clamped})", setMovementSimulation.UpdatePeriodMax, clampedPeriod);
    }

    [MessageID(GssCharacterCommand.BagInventorySettings)]
    public void BagInventorySettings(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var slots = new System.Collections.Generic.List<object>();
        foreach (var item in player.Inventory.Items.Values)
        {
            slots.Add(new { item_guid = item.GUID, item_sdb_id = item.SdbId, quantity = 1 });
        }
        foreach (var res in player.Inventory.Resources.Values)
        {
            slots.Add(new { item_guid = 0, item_sdb_id = res.SdbId, quantity = res.Quantity });
        }

        var jsonObj = new {
            version = 2,
            bag_types = new object[] {
                new {
                    definitions = new object[] {
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} },
                        new { name = "", length = 25, accept_types = new object[] {} }
                    },
                    slots = slots
                }
            }
        };

        var bagInventoryUpdate = new BagInventoryUpdate
        {
            Data = System.Text.Json.JsonSerializer.Serialize(jsonObj)
        };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(bagInventoryUpdate, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.SetSteamUserId)]
    public void SetSteamUserId(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var setSteamIdPacket = packet.Unpack<SetSteamUserId>();
        player.SteamUserId = setSteamIdPacket.SteamUserId;
        _logger.Debug("Entity {EntityId:x8} Steam user id (Aero): {SteamUserId}", entityId, player.SteamUserId);

        // var conventional = packet.Read<SetSteamIdRequest>();
        // _logger.Verbose("Packet Data: {0}", BitConverter.ToString(packet.PacketData.ToArray()).Replace("-", " "));
        // _logger.Verbose("Entity {0:x8} Steam user id (conventional): {1}", entityId, conventional.SteamId);
    }

    [MessageID(GssCharacterCommand.VehicleCalldownRequest)]
    public void VehicleCalldownRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var vehicleCalldownRequest = packet.Unpack<VehicleCalldownRequest>();
        if (vehicleCalldownRequest == null)
        {
            return;
        }

        var character = player.CharacterEntity;
        var abilities = client.AssignedShard.Abilities;
        abilities.HandleVehicleCalldownRequest(character.EntityId, vehicleCalldownRequest);

        if (player is INetworkPlayer netPlayer)
        {
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "calldown");
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "vehicle");
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "lgv");
        }
    }

    [MessageID(GssCharacterCommand.DeployableCalldownRequest)]
    public void DeployableCalldownRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var deployableCalldownRequest = packet.Unpack<DeployableCalldownRequest>();
        if (deployableCalldownRequest == null)
        {
            return;
        }

        var character = player.CharacterEntity;
        var abilities = client.AssignedShard.Abilities;
        abilities.HandleDeployableCalldownRequest(character.EntityId, deployableCalldownRequest);

        if (player is INetworkPlayer netPlayer)
        {
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "calldown");
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "deployable_calldown");
        }
    }

    [MessageID(GssCharacterCommand.ResourceNodeBeaconCalldownRequest)]
    public void ResourceNodeBeaconCalldownRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var thumperCalldownRequest = packet.Unpack<ResourceNodeBeaconCalldownRequest>();
        if (thumperCalldownRequest == null)
        {
            return;
        }

        var character = player.CharacterEntity;
        var abilities = client.AssignedShard.Abilities;
        abilities.HandleResourceNodeBeaconCalldownRequest(character.EntityId, thumperCalldownRequest);

        if (player is INetworkPlayer netPlayer)
        {
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "calldown");
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "thumper");
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "thumper_calldown");
        }
    }

    [MessageID(GssCharacterCommand.SetEffectsFlag)]
    public void SetEffectsFlag(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<SetEffectsFlag>();
        player.CharacterEntity.SetEffectsFlags(query.Flashlight);
    }

    [MessageID(GssCharacterCommand.PerformEmote)]
    public void PerformEmote(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<PerformEmote>();
        player.CharacterEntity.SetEmote(new EmoteData { Id = query.EmoteId, Time = query.Time });

        // Round 26: "Party Animal" bounties count the players watching the emote (within 20 m, at once).
        if (player is INetworkPlayer performer && player.CharacterEntity.Shard is { } emoteShard)
        {
            var at = player.CharacterEntity.Position;
            uint audience = (uint)emoteShard.Clients.Values.Count(c => !ReferenceEquals(c, performer) && c.CharacterEntity is { } other &&
                System.Numerics.Vector3.Distance(other.Position, at) <= 20f);
            emoteShard.Missions?.OnPlayerStat(performer, Systems.Missions.MissionStat.EmoteAudience, audience);
        }
    }

    [MessageID(GssCharacterCommand.ClientQueryInteractionStatus)]
    public void ClientQueryInteractionStatus(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var inquiringEntity = player.CharacterEntity;
        var query = packet.Unpack<ClientQueryInteractionStatus>();
        var found = client.AssignedShard.Entities.TryGetValue(query.Entity.Backing, out var entity) ||
                    client.AssignedShard.Entities.TryGetValue(query.Entity.Backing & 0xffffffffffffff00, out entity) ||
                    (query.Entity.Id != 0 && client.AssignedShard.Entities.TryGetValue(query.Entity.Id, out entity));
        if (found && entity != null)
        {
            // Console.WriteLine($"ClientQueryInteractionStatus IsInteractable: {entity.IsInteractable()} CanBeInteractedBy {entity.CanBeInteractedBy(inquiringEntity)}");
            if (entity.IsInteractable() && entity.CanBeInteractedBy(inquiringEntity))
            {
                var response = new AddOrUpdateInteractives()
                {
                    Entities = [query.Entity.Backing],
                    InteractionTypes = [entity.GetInteractionType()],
                    InteractionDurationsMs = [entity.GetInteractionDuration()],
                };
                client.NetChannels[ChannelType.ReliableGss].SendMessage(response, player.CharacterEntity.EntityId);
            }
            else
            {
                var response = new RemoveInteractives
                {
                    Entities = [query.Entity]
                };
                client.NetChannels[ChannelType.ReliableGss].SendMessage(response, player.CharacterEntity.EntityId);
            }
        }
        else
        {
            _logger.Debug("ClientQueryInteractionStatus entity {EntityId:x16} not found!", query.Entity.Backing);
        }
    }

    [MessageID(GssCharacterCommand.ResourceLocationInfosRequest)]
    public void ResourceLocationInfosRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player.CharacterEntity;
        var locInfos = new System.Collections.Generic.List<ResourceLocationInfo>();

        if (character != null)
        {
            uint zoneId = player.CurrentZone?.ID ?? 448;
            var areas = ResourceVeinService.GetNearbyResourceAreas(zoneId, character.Position);
            foreach (var a in areas)
            {
                var sdbRes = SDBInterface.GetResourceNodeTypeResources(a.NodeTypeId);
                var innerList = new System.Collections.Generic.List<ResourceLocationInfoInner>();
                if (sdbRes != null && sdbRes.Count > 0)
                {
                    foreach (var r in sdbRes)
                    {
                        innerList.Add(new ResourceLocationInfoInner
                        {
                            Unk1 = r.ItemId,
                            Unk2 = (byte)Math.Clamp(r.CenterHigh, 1, 100)
                        });
                    }
                }
                else
                {
                    // FIXED 22/09: was hardcoded to 30404 (Sifted Earth) for any NodeTypeId absent
                    // from the SDB, which mislabeled the 4 synthetic veins added in
                    // ResourceVeinService (900101-900104) on the resource-area radar. Now resolves
                    // to the same PrimaryItemId a Scan Hammer strike would actually give there. See
                    // claude project doc thumper-resource-verification.md.
                    innerList.Add(new ResourceLocationInfoInner
                    {
                        Unk1 = ResourceVeinService.GetFallbackItemIdForNodeType(a.NodeTypeId),
                        Unk2 = 50
                    });
                }

                locInfos.Add(new ResourceLocationInfo
                {
                    Unk1 = a.Center.X,
                    Unk2 = a.Center.Y,
                    Unk3 = a.Center.Z,
                    Unk4 = a.Unk4,
                    Unk5 = innerList.ToArray()
                });
            }
        }

        var resourceLocationInfosResponse = new ResourceLocationInfosResponse
        {
            Data = locInfos.ToArray(),
            Unk = 0x01
        };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(resourceLocationInfosResponse, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.GeographicalReportRequest)]
    public void GeographicalReportRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<AeroMessages.GSS.Character.Command.GeographicalReportRequest>();
        var character = player?.CharacterEntity;
        if (character == null)
        {
            return;
        }

        uint zoneId = player.CurrentZone?.ID ?? 448;
        var sample = ResourceVeinService.SampleVeinAtPosition(zoneId, character.Position);

        var report = new GeographicalReportResponse
        {
            ScanId = sample.ScanId,
            Position = character.Position,
            Valid = (byte)(sample.Valid ? 1 : 0),
            Composition = sample.Composition
        };

        _logger.Information("Player {PlayerId} seismic scan at {Position}: nodeType={NodeType}, items={Count}",
            player.PlayerId, character.Position, sample.NodeTypeId, sample.Composition.Length);

        client.NetChannels[ChannelType.ReliableGss].SendMessage(report, character.EntityId);
    }

    [MessageID(GssCharacterCommand.FindNearbyResourceAreas)]
    public void FindNearbyResourceAreas(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player?.CharacterEntity;
        if (character == null)
        {
            return;
        }

        uint zoneId = player.CurrentZone?.ID ?? 448;
        var areas = ResourceVeinService.GetNearbyResourceAreas(zoneId, character.Position);

        var response = new FoundResourceAreas
        {
            Data = areas.ToArray()
        };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, character.EntityId);
    }

    [MessageID(GssCharacterCommand.MapOpened)]
    public void MapOpened(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var mapOpened = new GeographicalReportResponse
        {
            ScanId = 0,
            Position = new Vector3 { X = 0, Y = 0, Z = 0 },
            Valid = 0x00,
            Composition = []
        };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(mapOpened, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.RequestTransfer)]
    public void RequestTransfer(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<RequestTransfer>();
        _logger.Information("Player {PlayerId} requested zone transfer to {ZoneId}", player.PlayerId, request.ZoneId);
        client.AssignedShard.ZoneTransitions?.TryTransitionPlayer(player, request.ZoneId);
    }

    [MessageID(GssCharacterCommand.RequestTeleport)]
    public void RequestTeleport(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player.CharacterEntity;
        var query = packet.Unpack<RequestTeleport>();

        var zoneId = player.CurrentZone.ID;
        var outposts = CustomDBInterface.GetZoneOutposts(zoneId);

        SpawnPoint spawnPoint = null;
        float bestDistSq = float.MaxValue;

        foreach (var outpost in outposts.Values)
        {
            float dx = outpost.Position.X - query.PosX;
            float dy = outpost.Position.Y - query.PosY;
            float distSq = (dx * dx) + (dy * dy);

            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                if (client.AssignedShard.Outposts.TryGetValue(zoneId, out var zoneOutposts) &&
                    zoneOutposts.TryGetValue(outpost.Id, out var outpostEntity))
                {
                    spawnPoint = outpostEntity.RandomSpawnPoint;
                }
            }
        }

        // If no outpost within 100m or no outpost found, use query position with safety height
        if (spawnPoint == null || bestDistSq > 100f * 100f)
        {
            spawnPoint = new SpawnPoint { Position = new Vector3(query.PosX, query.PosY, 500f) };
        }
        else
        {
            // Add safety margin (+1.5f Z) to ensure character does not spawn inside floor or fall through mesh
            spawnPoint = new SpawnPoint
            {
                Position = spawnPoint.Position + new Vector3(0, 0, 1.5f),
                Orientation = spawnPoint.Orientation,
                AimDirection = spawnPoint.AimDirection
            };
        }

        // Set teleporting flag so anti-cheat movement validation doesn't rubberband or clamp to old position
        character.BeginServerTeleport(spawnPoint.Position);

        // Instantly transport character to target location
        character.PositionAtSpawnPoint(spawnPoint);
        var forcedMove = new ForcedMovement
        {
            Data = new ForcedMovementData
            {
                Type = 1,
                Unk1 = 0,
                HaveUnk2 = 0,
                Params1 = new ForcedMovementType1Params { Position = spawnPoint.Position, Direction = character.AimDirection, Velocity = Vector3.Zero, Time = character.Shard.CurrentTime + 1 }
            },
            ShortTime = character.Shard.CurrentShortTime
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(forcedMove, character.EntityId);
    }

    [MessageID(GssCharacterCommand.ExitAttachmentRequest)]
    public void ExitAttachmentRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        if (player.CharacterEntity.AttachedToEntity == null)
        {
            return;
        }

        var character = player.CharacterEntity;
        var entity = character.AttachedToEntity;

        character.DismountVehicle(notifyClient: true);

        if (entity is BaseEntity { Encounter.Instance: IExitAttachmentHandler handler } baseEntity
            && baseEntity.Encounter.Handles(EncounterComponent.Event.ExitAttachment))
        {
            handler.OnExitAttachment(baseEntity, (INetworkPlayer)player);
        }
    }

    [MessageID(GssCharacterCommand.SeatChangeRequest)]
    public void SeatChangeRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player.CharacterEntity;
        if (character == null || !character.CanDriveVehicle || character.AttachedToEntity == null)
        {
            return;
        }

        var query = packet.Unpack<SeatChangeRequest>();

        if (character.AttachedToEntity is VehicleEntity vehicle)
        {
            vehicle.ChangeOccupantSeat(character, query.RequestedSeatIndex);
        }
        else if (character.AttachedToEntity is TurretEntity { Parent: VehicleEntity parentVehicle })
        {
            parentVehicle.ChangeOccupantSeat(character, query.RequestedSeatIndex);
        }
    }

    [MessageID(GssCharacterCommand.SelectLoadout)]
    public void SelectLoadout(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<SelectLoadout>();
        var loadoutRefData = player.Inventory.GetLoadoutReferenceData(query.LoadoutId);
        if (loadoutRefData != null)
        {
            var loadout = new CharacterLoadout(loadoutRefData);
            bool frameChanged = player.CharacterEntity.SwitchFrameProgression(loadoutRefData.ChassisId);
            player.CharacterEntity.ApplyLoadout(loadout);

            // Several UI components (like PaperdollSlotting) only refresh when ON_LEVEL_CHANGED fires.
            // Since we dont yet implement progression we just force an update here.
            if (player.CharacterEntity.Character_BaseController != null)
            {
                player.CharacterEntity.Character_BaseController.LevelProp = (byte)player.CharacterEntity.CurrentLevel;
                player.CharacterEntity.Character_BaseController.EffectiveLevelProp = (byte)(player.CharacterEntity.CurrentLoadout?.EffectiveLevel ?? (int)player.CharacterEntity.CurrentLevel);
            }

            LocalCharacterPersistence.SaveCharacterFrame(player.CharacterId, (int)loadoutRefData.ChassisId);
            if (frameChanged)
            {
                SaveProgression(player);
            }
        }
    }

    /// <summary>Persists level/XP (per frame) and elite state of the player's character.</summary>
    private static void SaveProgression(IPlayer player)
    {
        var c = player.CharacterEntity;
        LocalCharacterPersistence.SaveCharacterProgression(player.CharacterId, (int)c.CurrentLevel, c.ProgressionXp,
            c.EliteRank, c.EliteXp, c.ElitePoints, c.EliteUpgrades, c.SnapshotFrameProgression(), c.FrameProgression.DefaultLevel);
    }

    [MessageID(GssCharacterCommand.ClaimDailyRewardItem)]
    public void ClaimDailyRewardItem(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var cmd = packet.Unpack<ClaimDailyRewardItem>();
        _logger.Information("ClaimDailyRewardItem received: {Unk1} for player {PlayerId}", cmd.Unk1, player.PlayerId);

        if (player.DailyItemClaimed)
        {
            _logger.Warning("Player {PlayerId} attempted duplicate daily reward item claim for date {Date}", player.PlayerId, DateTime.UtcNow.ToString("yyyy-MM-dd"));
            player.SendDailyLoginRewards(player.ClaimedStreakDay);
            return;
        }

        // BUG-0155: pay today's item of the calendar the client displays (was a fixed 500 Crystite + 93675).
        var todaysLoot = Systems.Economy.DailyLoginCalendar.LootFor(DateTime.UtcNow);
        if (todaysLoot.Count == 0)
        {
            player.Inventory?.AddItemOrResource(10, 500);
        }

        foreach (var (item, quantity) in todaysLoot)
        {
            player.Inventory?.AddItemOrResource(item, (uint)quantity);
            _logger.Information("Daily login item for player {PlayerId}: {Item} x{Quantity}", player.PlayerId, item, quantity);
        }
        if (player is INetworkPlayer dailyPlayer)
        {
            // Round 7 (owner decision): the daily login reward also pays Red Beans.
            Systems.Economy.EconomyRewards.GrantRedBeans(dailyPlayer, Systems.Economy.EconomyRewards.DailyLoginRedBeans, "daily reward");
        }

        player.DailyItemClaimed = true;
        var todayStr = DateTime.UtcNow.ToString("yyyy-MM-dd");
        LocalCharacterPersistence.SaveCharacterDailyStreak(
            player.CharacterId,
            todayStr,
            player.ConsecutiveLoginDays,
            player.ClaimedStreakDay,
            player.DailyItemClaimed);

        player.SendDailyLoginRewards(player.ClaimedStreakDay);
    }

    [MessageID(GssCharacterCommand.ClaimDailyRewardStreak)]
    public void ClaimDailyRewardStreak(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var cmd = packet.Unpack<ClaimDailyRewardStreak>();
        _logger.Information("ClaimDailyRewardStreak received: {StreakLength} for player {PlayerId}", cmd.StreakLength, player.PlayerId);

        uint streakDay = cmd.StreakLength;
        if (streakDay <= player.ClaimedStreakDay || streakDay > player.ConsecutiveLoginDays)
        {
            _logger.Warning("Player {PlayerId} attempted invalid/duplicate streak claim for Day {StreakDay} (already claimed {ClaimedStreakDay}, current streak {ConsecutiveDays})",
                player.PlayerId, streakDay, player.ClaimedStreakDay, player.ConsecutiveLoginDays);
            player.SendDailyLoginRewards(player.ClaimedStreakDay);
            return;
        }

        switch (streakDay)
        {
            case 1:
                player.Inventory?.AddItemOrResource(86704, 250);
                break;
            case 2:
                player.Inventory?.AddItemOrResource(86704, 500);
                break;
            case 3:
                player.Inventory?.AddItemOrResource(86708, 5);
                break;
            case 4:
                player.Inventory?.AddItemOrResource(86704, 1000);
                break;
            case 5:
                player.Inventory?.AddItemOrResource(86708, 10);
                break;
            case 6:
                player.Inventory?.AddItemOrResource(86704, 2000);
                break;
            case 7:
                player.Inventory?.AddItemOrResource(86373, 1);
                break;
            default:
                player.Inventory?.AddItemOrResource(10, 500);
                break;
        }

        player.ClaimedStreakDay = (int)streakDay;
        var todayStr = DateTime.UtcNow.ToString("yyyy-MM-dd");
        LocalCharacterPersistence.SaveCharacterDailyStreak(
            player.CharacterId,
            todayStr,
            player.ConsecutiveLoginDays,
            player.ClaimedStreakDay,
            player.DailyItemClaimed);

        player.SendDailyLoginRewards(player.ClaimedStreakDay);
    }

    [MessageID(GssCharacterCommand.PerformTextChat)]
    public void PerformTextChat(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var query = packet.Unpack<PerformTextChat>();
        var character = player.CharacterEntity;
        var shard = player.CharacterEntity.Shard;
        shard.Chat?.CharacterPerformTextChat(client, character, query);
    }

    [MessageID(GssCharacterCommand.SlotGearRequest)]
    public void SlotGearRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<SlotGearRequest>();

        bool ok = player.Inventory?.TryEquipItemByGUID(request.LoadoutId, (LoadoutSlotType)request.SlotIdx, request.ItemGUID) == true;
        if (ok && player.CharacterEntity.CurrentLoadout != null)
        {
            player.CharacterEntity.ApplyLoadout(player.CharacterEntity.CurrentLoadout);
        }

        var response = new SlotGearResponse()
                       {
                           ItemGUID = request.ItemGUID,
                           SlotIdx = request.SlotIdx,
                           LoadoutId = request.LoadoutId,
                           Unk1 = request.Unk,
                           Result = (sbyte)(ok ? 1 : 0),
                       };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);

        if (ok && player is INetworkPlayer netPlayer)
        {
            client.AssignedShard.Missions?.HandleGearEquipped(netPlayer, request.LoadoutId, (LoadoutSlotType)request.SlotIdx, request.ItemGUID);
        }
    }

    [MessageID(GssCharacterCommand.SlotVisualRequest)]
    public void SlotVisualRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<SlotVisualRequest>();

        player.CharacterEntity.EquipVisualBySdbId(request.LoadoutId, (LoadoutVisualType)request.SlotIdx1, (LoadoutSlotType)request.SlotIdx2, request.ItemSdbId);

        var response = new SlotVisualResponse()
                       {
                           ConfigId = 1,
                           SlotIdx = request.SlotIdx2,
                           LoadoutId = request.LoadoutId,
                           Result = 1,
                       };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);

        if (player is INetworkPlayer netPlayer)
        {
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "slot_visual");
        }
    }

    [MessageID(GssCharacterCommand.NonDevDebugCommand)]
    public void NonDevDebugCommand(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<NonDevDebugCommand>();
        switch (request.Type)
        {
            case NonDevDebugCommandType.DEBUGWEAPON:
                player.Preferences.DebugWeapon = request.Value;
                break;
            case NonDevDebugCommandType.DEBUGEVENT:
                player.Preferences.DebugEvent = request.Value;
                break;
            case NonDevDebugCommandType.DEBUGLAG:
                player.Preferences.DebugLag = request.Value;
                break;
            default:
                break;
        }
    }

    [MessageID(GssCharacterCommand.UiQueryResponse)]
    public void UiQueryResponse(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var response = packet.Unpack<UiQueryResponse>();

        if (response.SelectedOptionId == 0)
        {
            return;
        }

        client.AssignedShard.EncounterMan.HandleUiQueryResponse(response, (INetworkPlayer)player);
    }

    [MessageID(GssCharacterCommand.RequestAllAchievements)]
    public void RequestAllAchievements(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        Factory.Get<MissionAndMarkerController>().RequestAllAchievements(client, player, entityId, packet);
    }

    [MessageID(GssCharacterCommand.TryResumeTutorialChain)]
    public void TryResumeTutorialChain(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        Factory.Get<MissionAndMarkerController>().TryResumeTutorialChain(client, player, entityId, packet);
    }

    [MessageID(GssCharacterCommand.RequestMissionAvailability)]
    public void RequestMissionAvailability(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<RequestMissionAvailability>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Missions != null)
        {
            client.AssignedShard.Missions.HandleRequestMissionAvailability(netPlayer, req.Unk1, req.Unk2);
        }
    }

    [MessageID(GssCharacterCommand.RequestPushMission)]
    public void RequestPushMission(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<RequestPushMission>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Missions != null)
        {
            client.AssignedShard.Missions.HandleRequestPushMission(netPlayer, req.Unk1);
        }
    }

    [MessageID(GssCharacterCommand.AbortCampaignMission)]
    public void AbortCampaignMission(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AbortCampaignMission>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Missions != null)
        {
            client.AssignedShard.Missions.HandleAbortCampaignMission(netPlayer, req.MissionId);
        }
    }

    [MessageID(GssCharacterCommand.DebugMission)]
    public void DebugMission(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<DebugMission>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Missions != null)
        {
            client.AssignedShard.Missions.HandleDebugMission(netPlayer, req.Unk1, req.Unk2);
        }
    }

    [MessageID(GssCharacterCommand.CollectLoot)]
    public void CollectLoot(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<CollectLoot>();
        var shard = player.CharacterEntity?.Shard;
        if (shard == null)
        {
            return;
        }

        // Locate the target AreaVisualData entity
        IEntity targetEntity = null;
        if (shard.Entities.TryGetValue(request.LootObjectView.Backing, out var e1))
        {
            targetEntity = e1;
        }
        else if (request.LootObjectView.Id != 0 && shard.Entities.TryGetValue(request.LootObjectView.Id, out var e2))
        {
            targetEntity = e2;
        }
        else
        {
            targetEntity = shard.Entities.Values.FirstOrDefault(e =>
                e.EntityId == request.LootObjectView.Backing ||
                e.AeroEntityId.Backing == request.LootObjectView.Backing ||
                e.EntityId == request.LootObjectView.Id);
        }

        if (targetEntity is not AreaVisualDataEntity avd)
        {
            _logger.Warning("Player {PlayerId} attempted to collect loot from unknown entity {EntityId}", player.PlayerId, request.LootObjectView.Backing);
            return;
        }

        var lootOpt = avd.GetLootObject(request.LootObjectIndex);
        if (lootOpt == null)
        {
            _logger.Warning("Player {PlayerId} attempted to collect empty loot slot {Index} on entity {EntityId}", player.PlayerId, request.LootObjectIndex, avd.EntityId);
            return;
        }

        var loot = lootOpt.Value;
        uint itemSdbId = request.ItemSdbId != 0 ? request.ItemSdbId : loot.LootSdbId;
        uint quantity = loot.Quantity != 0 ? loot.Quantity : 1u;

        // Verify distance (allow up to 25 meters tolerance)
        var playerPos = player.CharacterEntity.Position;
        var lootPos = loot.Position != Vector3.Zero ? loot.Position : avd.Position;
        if (Vector3.DistanceSquared(playerPos, lootPos) > 25f * 25f)
        {
            _logger.Warning("Player {PlayerId} too far to collect loot (Distance: {Distance:F1}m)", player.PlayerId, Vector3.Distance(playerPos, lootPos));
            return;
        }

        // Round 8: over gear capacity (inventory.encumbered_base + expansions) item pickups are refused, as the
        // retail Inventory tooltip says (SDB 929344); rewards granted by missions/encounters are not affected.
        if (Systems.Transactions.InventoryCapacity.BlocksPickup(player, itemSdbId))
        {
            if (client is INetworkPlayer fullPlayer)
            {
                try
                {
                    fullPlayer.SendChat(Systems.Transactions.InventoryCapacity.InventoryFullMessage, global::GameServer.Enums.ChatChannel.Encounter);
                }
                catch (Exception)
                {
                    // chat channel not ready
                }
            }

            return;
        }

        // AUDIT pass 6: crystite pickups get the money gain modifiers (daily reward, VIP: CharacterEntity.Gains.cs)
        if (itemSdbId == 10 && player.CharacterEntity != null)
        {
            quantity += player.CharacterEntity.GainBonus(GainKind.Money, quantity);
        }

        // Add to player inventory
        player.Inventory.AddItemOrResource(itemSdbId, quantity);

        // Send LootObjectCollected event to all players scoped to this AVD
        var collectedEvt = new LootObjectCollected
        {
            LootIndex = request.LootObjectIndex,
            LootedByEntity = player.CharacterEntity.AeroEntityId,
            LootedToEntity = player.CharacterEntity.AeroEntityId,
        };
        shard.EntityMan.SendToScopedReliable(avd, collectedEvt);

        if (player is INetworkPlayer netPlayer && !shard.EntityMan.HasScopedInEntity(avd.EntityId, netPlayer) && netPlayer.CanReceiveGSS)
        {
            client.NetChannels[ChannelType.ReliableGss].SendMessage(collectedEvt, avd.EntityId);
        }

        // Clear the loot slot
        avd.ClearLootObject(request.LootObjectIndex);

        // If no active views remaining, despawn the entity
        if (!avd.HasActiveViews())
        {
            shard.EntityMan.Remove(avd.EntityId);
        }
    }

    [MessageID(GssCharacterCommand.FriendsListRequest)]
    public void FriendsListRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.FriendsListRequest>();
        var shard = player.CharacterEntity?.Shard;
        if (shard == null)
        {
            return;
        }

        var guid = player.CharacterEntity.EntityId;
        var entries = shard.Friends.GetFriends(guid, req.Page);

        var response = new FriendsListResponse
        {
            Unk1 = entries,
            Unk2 = req.Page,
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);
    }

    [MessageID(GssCharacterCommand.UpdateFriendStatus)]
    public void UpdateFriendStatus(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.UpdateFriendStatus>();
        var shard = player.CharacterEntity?.Shard;
        if (shard == null)
        {
            return;
        }

        var guid = player.CharacterEntity.EntityId;
        shard.Friends.UpdateFriendship(guid, req.TargetName, req.Unk1);

        // Refresh the list for the requesting player (page 1)
        var entries = shard.Friends.GetFriends(guid, 1);
        var refresh = new FriendsListResponse { Unk1 = entries, Unk2 = 1 };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(refresh, entityId);
    }

    [MessageID(GssCharacterCommand.VendorPurchaseRequest)]
    public void VendorPurchaseRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.VendorPurchaseRequest>();
        var shard = player.CharacterEntity?.Shard;
        if (shard == null)
        {
            return;
        }

        var response = shard.Vendors.ProcessPurchase(player, req);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);
        if (response.Success == 1 && player is INetworkPlayer buyer)
        {
            shard.Missions?.OnPlayerStat(buyer, Systems.Missions.MissionStat.Purchase);
        }
    }

    [MessageID(GssCharacterCommand.VendorTokenMachineRequest)]
    public void VendorTokenMachineRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.VendorTokenMachineRequest>();
        var shard = player.CharacterEntity?.Shard;
        if (shard == null)
        {
            return;
        }

        var response = shard.Vendors.ProcessTokenMachineRoll(player, req);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);
    }

    [MessageID(GssCharacterCommand.ClientUIEvent)]
    public void ClientUIEvent(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        HandleClientUIReceipt(client, player, packet);
    }

    internal static void HandleClientUIReceipt(INetworkClient client, IPlayer player, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.ClientUIEvent>();
        var logger = client?.AssignedShard?.Logger ?? player?.CharacterEntity?.Shard?.Logger;
        if (player == null || req == null || string.IsNullOrWhiteSpace(req.Unk) || req.Unk.Length > 64)
        {
            logger?.Warning("ClientUIEvent rejected from player {PlayerId}: null, empty or excessive length ({Length})", player?.PlayerId ?? 0, req?.Unk?.Length ?? 0);
            return;
        }

        foreach (char c in req.Unk)
        {
            if (!char.IsLetterOrDigit(c) && c != '_' && c != '-' && c != ' ' && c != '.' && c != ':')
            {
                logger?.Warning("ClientUIEvent rejected from player {PlayerId}: invalid characters in '{Event}'", player.PlayerId, req.Unk);
                return;
            }
        }

        logger?.Debug("ClientUIEvent received from player {PlayerId}: {Event}", player.PlayerId, req.Unk);
        if (player is INetworkPlayer netPlayer)
        {
            client?.AssignedShard?.Missions?.HandleClientUIReceipt(netPlayer, req.Unk);
        }
    }

    [MessageID(GssCharacterCommand.DismissTutorialId)]
    public void DismissTutorialId(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.DismissTutorialId>();
        player.CharacterEntity?.Shard?.Logger.Debug("DismissTutorialId received from player {PlayerId}: {TutorialId}", player.PlayerId, req.Unk1);
    }

    [MessageID(GssCharacterCommand.ExecuteTinkeringPlan)]
    public void ExecuteTinkeringPlan(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.ExecuteTinkeringPlan>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleExecuteTinkeringPlan(netPlayer, req);

            // 869: augmentation at Crank is a tinkering plan; the weapon selection sends nothing of its own.
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "augment_select");
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "augment");
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_Start)]
    public void FabricationStart(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<FabricationStart>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationStart(netPlayer, req);
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_FetchAllRecipes)]
    public void FabricationFetchAllRecipes(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationFetchAllRecipes(netPlayer);
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_FetchAllInstances)]
    public void FabricationFetchAllInstances(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationFetchAllInstances(netPlayer);
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_Claim)]
    public void FabricationClaim(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<FabricationClaim>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationClaim(netPlayer, req);
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_FetchInstance)]
    public void FabricationFetchInstance(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<FabricationFetchInstance>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationFetchInstance(netPlayer, req.Unk1);
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_ApplyAction)]
    public void FabricationApplyAction(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<FabricationApplyAction>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationApplyAction(netPlayer, req);
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_Finalize)]
    public void FabricationFinalize(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<FabricationFinalize>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationFinalize(netPlayer, req);
        }
    }

    [MessageID(GssCharacterCommand.Fabrication_GenerateResult)]
    public void FabricationGenerateResult(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<FabricationGenerateResult>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null && client.AssignedShard?.Fabrication != null)
        {
            client.AssignedShard.Fabrication.HandleFabricationGenerateResult(netPlayer, req);
        }
    }

    [MessageID(GssCharacterCommand.AcceptRewards)]
    public void AcceptRewards(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var cmd = packet.Unpack<AeroMessages.GSS.Character.Command.AcceptRewards>();
        _logger.Information("Character {EntityId} accepted rewards IndexId {IndexId}", entityId, cmd.IndexId);
    }

    [MessageID(GssCharacterCommand.RequestSelfRevive)]
    public void RequestSelfRevive(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player?.CharacterEntity;
        if (character == null)
        {
            return;
        }

        _logger.Information("Character {EntityId} requested self revive", entityId);
        client.AssignedShard.CharacterLifecycle?.TryRevive(character);
        character.SetRespawnTimes(null);
        character.SetPermissionFlag(AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.respawn_input, false);
    }

    [MessageID(GssCharacterCommand.RequestRespawn)]
    public void RequestRespawn(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player?.CharacterEntity;
        if (character == null)
        {
            return;
        }

        _logger.Information("Character {EntityId} requested respawn (tapout)", entityId);
        client.AssignedShard.PlayerRespawn?.ForceRespawn(character);
    }

    [MessageID(GssCharacterCommand.SelectEliteLevelsAward)]
    public void SelectEliteLevelsAward(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var cmd = packet.Unpack<SelectEliteLevelsAward>();
        var character = player?.CharacterEntity;
        if (character == null || character.ElitePoints == 0)
        {
            return;
        }

        if (cmd.Index < character.CurrentAvailableEliteUpgrades.Count)
        {
            var chosen = character.CurrentAvailableEliteUpgrades[(int)cmd.Index];
            character.EliteUpgrades.Add(chosen.UpgradeId);
            character.ElitePoints--;

            _logger.Information("Character {EntityId} selected Elite upgrade {UpgradeId} (index {Index}), remaining points: {Points}",
                entityId, chosen.UpgradeId, cmd.Index, character.ElitePoints);

            var netPlayer = player as INetworkPlayer;
            if (netPlayer?.NetChannels != null && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
            {
                ch.SendMessage(new EliteLevels_UpgradesChanged
                {
                    Unk1 = character.CurrentLoadout?.ChassisID ?? 76331,
                    PreviousUpgrades = character.GetElitePreviousUpgrades(),
                    Unk3 = 0
                }, entityId);

                ch.SendMessage(new EliteLevels_UnusedPointsChanged
                {
                    UnusedPoints = character.ElitePoints
                }, entityId);
            }

            if (character.ElitePoints > 0)
            {
                character.RollEliteUpgrades();
                if (netPlayer?.NetChannels != null && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch2))
                {
                    ch2.SendMessage(new EliteLevels_RerollCompleted
                    {
                        AvailableUpgrades = character.GetEliteAvailableUpgrades(),
                        Unk1 = 0
                    }, entityId);
                }
            }
            else
            {
                character.CurrentAvailableEliteUpgrades.Clear();
            }

            SaveProgression(player);
            if (netPlayer?.AssignedShard != null)
            {
                netPlayer.AssignedShard.EntityMan.SendEliteLevelsInitialization(netPlayer, character);
            }
        }
    }

    [MessageID(GssCharacterCommand.RevertAllEliteLevelsUpgrades)]
    public void RevertAllEliteLevelsUpgrades(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player?.CharacterEntity;
        if (character == null)
        {
            return;
        }

        uint refunded = (uint)character.EliteUpgrades.Count;
        character.ElitePoints += refunded;
        character.EliteUpgrades.Clear();

        _logger.Information("Character {EntityId} reverted all Elite upgrades, refunded {Refunded} points (total: {Total})",
            entityId, refunded, character.ElitePoints);

        if (character.ElitePoints > 0)
        {
            character.RollEliteUpgrades();
        }

        var netPlayer = player as INetworkPlayer;
        if (netPlayer?.NetChannels != null && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
        {
            ch.SendMessage(new EliteLevels_UpgradesChanged
            {
                Unk1 = character.CurrentLoadout?.ChassisID ?? 76331,
                PreviousUpgrades = [],
                Unk3 = 0
            }, entityId);

            ch.SendMessage(new EliteLevels_UnusedPointsChanged
            {
                UnusedPoints = character.ElitePoints
            }, entityId);

            if (character.ElitePoints > 0)
            {
                ch.SendMessage(new EliteLevels_RerollCompleted
                {
                    AvailableUpgrades = character.GetEliteAvailableUpgrades(),
                    Unk1 = 0
                }, entityId);
            }
        }

        SaveProgression(player);
        if (netPlayer?.AssignedShard != null)
        {
            netPlayer.AssignedShard.EntityMan.SendEliteLevelsInitialization(netPlayer, character);
        }
    }

    [MessageID(GssCharacterCommand.SlotModuleRequest)]
    public void SlotModuleRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.SlotModuleRequest>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null)
        {
            static int CountModules(INetworkPlayer p, ulong guid) =>
                p.Inventory != null && p.Inventory.TryGetItem(guid, out var it) && it.Modules != null ? it.Modules.Count(m => m != 0) : 0;
            var modulesBefore = CountModules(netPlayer, req.ItemGUID);
            var response = ModuleSocketService.ProcessSlotModuleRequest(netPlayer, req);

            // 850 "Equip Your New Module": an accepted module slotting is a gear change (BUG-0115).
            if (CountModules(netPlayer, req.ItemGUID) > modulesBefore)
            {
                client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "slot_gear");
            }

            if (netPlayer.NetChannels != null && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
            {
                ch.SendMessage(response, entityId);
            }

            if (netPlayer.CharacterEntity?.CurrentLoadout != null)
            {
                netPlayer.CharacterEntity.ApplyLoadout(netPlayer.CharacterEntity.CurrentLoadout);
            }
        }
    }

    [MessageID(GssCharacterCommand.SalvageRequest)]
    public void SalvageRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.SalvageRequest>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer?.Inventory == null || req.SalvageRequests == null)
        {
            return;
        }

        var responses = new System.Collections.Generic.List<ItemSalvageResponse>();
        var rewardsList = new System.Collections.Generic.List<RewardInfoData>();
        uint totalCrystite = 0;
        var componentGrants = new System.Collections.Generic.Dictionary<uint, uint>();

        foreach (var itemReq in req.SalvageRequests)
        {
            uint qty = itemReq.Quantity > 0 ? itemReq.Quantity : 1;
            if (itemReq.GUID != 0)
            {
                if (!netPlayer.Inventory.TryGetItem(itemReq.GUID, out var ownedItem) || ownedItem.SdbId != itemReq.SdbId)
                {
                    continue;
                }

                qty = 1;
            }

            var rootItem = SDBInterface.GetRootItem(itemReq.SdbId);
            byte rarity = rootItem?.Quality ?? 0;

            uint cyPerItem = rarity switch
            {
                0 => 10u,
                1 => 15u,
                2 => 45u,
                3 => 120u,
                4 => 350u,
                _ => 1000u
            };
            uint compId = rarity switch
            {
                3 => 75104u, // Salvaged Alloys
                4 => 75104u, // Salvaged Alloys
                2 => 75102u, // Salvaged Electronics
                _ => 75101u  // Salvaged Metal
            };
            uint compCount = (uint)Math.Max(1, (int)rarity);

            bool consumed = false;
            if (itemReq.GUID != 0)
            {
                consumed = netPlayer.Inventory.RemoveItem(itemReq.GUID);
            }
            else
            {
                consumed = netPlayer.Inventory.ConsumeItemOrResource(itemReq.SdbId, qty);
            }

            if (consumed)
            {
                uint cyGained = cyPerItem * qty;
                uint compsGained = compCount * qty;
                totalCrystite += cyGained;
                componentGrants[compId] = componentGrants.GetValueOrDefault(compId) + compsGained;

                responses.Add(new ItemSalvageResponse
                {
                    GUID = itemReq.GUID,
                    SdbId = itemReq.SdbId,
                    Quantity = qty
                });
            }
        }

        if (totalCrystite > 0)
        {
            netPlayer.Inventory.AddResource(10, totalCrystite);
            rewardsList.Add(new RewardInfoData
            {
                Unk = 0,
                Boosted = 0,
                SdbId = 10,
                Quantity = (ushort)Math.Min(ushort.MaxValue, totalCrystite),
                Quality = 0,
                Module1 = 0,
                Module2 = 0
            });
        }

        foreach (var kvp in componentGrants)
        {
            netPlayer.Inventory.AddResource(kvp.Key, kvp.Value);
            rewardsList.Add(new RewardInfoData
            {
                Unk = 0,
                Boosted = 0,
                SdbId = kvp.Key,
                Quantity = (ushort)Math.Min(ushort.MaxValue, kvp.Value),
                Quality = 0,
                Module1 = 0,
                Module2 = 0
            });
        }

        netPlayer.Inventory.SendFullInventory();

        var response = new SalvageResponse
        {
            Unk1 = 0,
            SalvageResponses = responses.ToArray()
        };

        if (netPlayer.NetChannels != null && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
        {
            ch.SendMessage(response, entityId);

            if (rewardsList.Count > 0)
            {
                var displayRewards = new DisplayRewards
                {
                    ResourceTargetId = new AeroMessages.Common.EntityId { Backing = 0 },
                    Experience = 0,
                    Reputations = [],
                    Rewards1 = [.. rewardsList],
                    Rewards2 = [],
                    Stats = [],
                    Unk1 = 0,
                    IndexId = 1,
                    DisplayQuality = 0,
                    ScreenType = 0,
                    ResourceTargetType = 0,
                    TitleTextId = 0
                };
                ch.SendMessage(displayRewards, entityId);
            }
        }

        _logger.Information("Player {PlayerId} salvaged {Count} items, awarded {Crystite} CY and {Comps} components",
            player.PlayerId, responses.Count, totalCrystite, componentGrants.Count);

        // 869 "Salvage the trinket Ratchet gave you".
        if (responses.Count > 0)
        {
            client.AssignedShard.Missions?.HandleClientUIEvent(netPlayer, "salvage");
        }
    }

    [MessageID(GssCharacterCommand.RepairRequest)]
    public void RepairRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.RepairRequest>();

        // Release gate 2026-09-28: authoritative repair (owned items, Crystite debit, durability restore).
        // Previously this answered Success=1 without repairing or charging anything.
        var result = player is INetworkPlayer netPlayer
            ? Systems.Transactions.TransactionService.Repair(netPlayer, req.Data ?? [])
            : Systems.Transactions.TransactionResult.Fail("ERR_NOT_CONNECTED", "No network player.");
        _logger.Information("Player {PlayerId} repair of {Count} items: {Success} {Code} {Message}", player.PlayerId, req.Data?.Length ?? 0, result.Success, result.Code, result.Message);

        var response = new RepairResponse
        {
            Success = (byte)(result.Success ? 1 : 0)
        };

        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.UnslotAllModulesRequest)]
    public void UnslotAllModulesRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.UnslotAllModulesRequest>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer != null)
        {
            var response = ModuleSocketService.ProcessUnslotAllModulesRequest(netPlayer, req);
            if (netPlayer.NetChannels != null && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
            {
                ch.SendMessage(response, entityId);
            }

            if (netPlayer.CharacterEntity?.CurrentLoadout != null)
            {
                netPlayer.CharacterEntity.ApplyLoadout(netPlayer.CharacterEntity.CurrentLoadout);
            }
        }
    }

    [MessageID(GssCharacterCommand.QueueUnstuck)]
    public void QueueUnstuck(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var character = player?.CharacterEntity;
        if (character == null)
        {
            return;
        }

        uint zoneId = player.CurrentZone?.ID ?? 448;
        var outposts = CustomDBInterface.GetZoneOutposts(zoneId);
        Vector3 safePos = new Vector3(-380f, -428f, 428.5f);
        float bestDist = float.MaxValue;

        foreach (var outpost in outposts.Values)
        {
            if (outpost.SpawnPoints != null && outpost.SpawnPoints.Count > 0)
            {
                foreach (var sp in outpost.SpawnPoints)
                {
                    float dist = Vector3.DistanceSquared(character.Position, sp.Position);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        safePos = sp.Position;
                    }
                }
            }
        }

        _logger.Information("Player {PlayerId} used /unstuck, repositioning from {OldPos} to safe spawn {SafePos}",
            player.PlayerId, character.Position, safePos);

        character.SetPosition(safePos);
        var forcedMove = new ForcedMovement
        {
            Data = new ForcedMovementData
            {
                Type = 1,
                Unk1 = 0,
                HaveUnk2 = 0,
                Params1 = new ForcedMovementType1Params { Position = safePos, Direction = character.AimDirection, Velocity = Vector3.Zero, Time = character.Shard.CurrentTime + 1 }
            },
            ShortTime = character.Shard.CurrentShortTime
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(forcedMove, character.EntityId);
    }

    [MessageID(GssCharacterCommand.PerformQuickChatCommand)]
    public void PerformQuickChatCommand(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.PerformQuickChatCommand>();
        _logger.Information("Player {PlayerId} performed quick chat command {Unk1}", player.PlayerId, req.Unk1);
    }

    [MessageID(GssCharacterCommand.FlushRewards)]
    public void FlushRewards(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger.Debug("Player {PlayerId} flushed pending rewards", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.DuelRequest)]
    public void DuelRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.DuelRequest>();
        var sourceChar = player.CharacterEntity;
        if (sourceChar == null) return;

        ulong targetEntityId = req.Unk1.TargetEntity;
        if (targetEntityId == 0 || targetEntityId == sourceChar.EntityId)
        {
            targetEntityId = req.Unk1.RequestingEntity.Backing;
        }
        if (targetEntityId == 0 || targetEntityId == sourceChar.EntityId)
        {
            targetEntityId = sourceChar.DuelOpponentId;
        }

        IEntity tEntity = null;
        if (targetEntityId != 0)
        {
            client.AssignedShard?.Entities?.TryGetValue(targetEntityId, out tEntity);
        }
        CharacterEntity targetChar = tEntity as CharacterEntity;

        var duelData = req.Unk1;
        duelData.Unk2 ??= string.Empty;
        duelData.Unk3 ??= string.Empty;
        duelData.TargetName ??= string.Empty;
        duelData.Unk5 ??= Array.Empty<ulong>();
        duelData.Unk6 ??= Array.Empty<ulong>();

        // 0 = challenge, 1 = accept, anything else = cancel
        if (duelData.Unk1 == 0) // Challenge
        {
            if (targetChar != null && targetChar.CurrentDuelState == global::GameServer.Enums.DuelState.None && sourceChar.CurrentDuelState == global::GameServer.Enums.DuelState.None)
            {
                sourceChar.CurrentDuelState = global::GameServer.Enums.DuelState.Challenged;
                sourceChar.DuelOpponentId = targetEntityId;
                targetChar.CurrentDuelState = global::GameServer.Enums.DuelState.Challenged;
                targetChar.DuelOpponentId = sourceChar.EntityId;
            }
        }
        else if (duelData.Unk1 == 1) // Accept
        {
            if (targetChar != null && sourceChar.CurrentDuelState == global::GameServer.Enums.DuelState.Challenged && targetChar.CurrentDuelState == global::GameServer.Enums.DuelState.Challenged
                && sourceChar.DuelOpponentId == targetEntityId && targetChar.DuelOpponentId == sourceChar.EntityId)
            {
                sourceChar.CurrentDuelState = global::GameServer.Enums.DuelState.Dueling;
                var center = (sourceChar.Position + targetChar.Position) / 2.0f;
                sourceChar.DuelArenaCenter = center;
                targetChar.CurrentDuelState = global::GameServer.Enums.DuelState.Dueling;
                targetChar.DuelArenaCenter = center;
            }
        }
        else // Cancel or other
        {
            if (targetChar != null && targetChar.DuelOpponentId == sourceChar.EntityId)
            {
                targetChar.EndDuel();
            }
            sourceChar.EndDuel();
        }

        var notif = new DuelNotification
        {
            Unk1 = duelData,
            Unk2 = targetEntityId != 0 ? targetEntityId : sourceChar.EntityId
        };

        if (client.NetChannels != null && client.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
        {
            ch.SendMessage(notif, entityId);
        }

        if (targetChar != null && targetChar.Player is INetworkPlayer targetPlayer && targetPlayer.NetChannels != null && targetPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var targetCh))
        {
            targetCh.SendMessage(notif, targetChar.EntityId);
        }
    }

    [MessageID(GssCharacterCommand.TimedDailyRewardRequest)]
    public void TimedDailyRewardRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.TimedDailyRewardRequest>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer == null || player.CharacterEntity?.Character_BaseController == null)
        {
            return;
        }

        _logger.Information("Player {PlayerId} sent TimedDailyRewardRequest {Request}", player.PlayerId, req.Request);

        var baseController = player.CharacterEntity.Character_BaseController;
        var currentTimed = baseController.TimedDailyRewardProp;
        byte currentStage = currentTimed.Stage;

        if (req.Request == AeroMessages.GSS.Character.Command.TimedDailyRewardRequest.RequestType.ROLL ||
            req.Request == AeroMessages.GSS.Character.Command.TimedDailyRewardRequest.RequestType.REROLL)
        {
            // BUG-0154: only a started, due timer can be rolled (no free re-rolls of an already paid stage).
            uint nowTime = client.AssignedShard?.CurrentTime ?? 0;
            if (currentTimed.State != TimedDailyRewardData.TimedDailyRewardState.STARTED || unchecked((int)(nowTime - currentTimed.CountdownToTime)) < 0)
            {
                _logger.Warning("Player {PlayerId} TimedDailyReward roll refused (state {State}, stage {Stage})", player.PlayerId, currentTimed.State, currentStage);
                return;
            }

            baseController.TimedDailyRewardProp = new TimedDailyRewardData
            {
                Stage = currentStage,
                State = TimedDailyRewardData.TimedDailyRewardState.ROLLED,
                RollNumber = 1,
                MaxRolls = 1,
                CountdownToTime = (uint)(client.AssignedShard?.CurrentTime ?? 0)
            };

            // AUDIT pass 7: the retail roll result is a powerup item (2016 capture: Unk1 = [124612, 0, 0], Unk2 = [1, …]);
            // COMMIT then runs the item's ability, which grants its zone-factor statusfx. Pass 7: the retail item of the
            // stage (stage 0 → 124612, stage 1 → 96769), else a pick from DailyRewardPool.
            uint rolledItem = DailyRewardPool.ForStage(currentStage)?.ItemId ?? 10u;
            baseController.TimedDailyRewardResultProp = new TimedDailyRewardResultData
            {
                Unk1 = new uint[] { rolledItem, 0, 0 },
                Unk2 = new uint[] { rolledItem == 10u ? 500u * (currentStage + 1u) : 1u, 0, 0 },
                Unk3 = 0
            };

            if (client.NetChannels != null && client.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
            {
                ch.SendChanges(baseController, entityId);
            }
        }
        else if (req.Request == AeroMessages.GSS.Character.Command.TimedDailyRewardRequest.RequestType.COMMIT)
        {
            if (currentTimed.State != TimedDailyRewardData.TimedDailyRewardState.ROLLED || baseController.TimedDailyRewardResultProp == null)
            {
                _logger.Warning("Player {PlayerId} TimedDailyReward commit refused (state {State})", player.PlayerId, currentTimed.State);
                return;
            }

            uint rolledItem = baseController.TimedDailyRewardResultProp?.Unk1?.FirstOrDefault() ?? 0u;
            var reward = DailyRewardPool.Items.FirstOrDefault(e => e.ItemId == rolledItem);
            if (reward != null && player.CharacterEntity.Shard?.Abilities != null)
            {
                player.CharacterEntity.Shard.Abilities.ExecuteAbility(player.CharacterEntity.Shard, player.CharacterEntity, reward.AbilityId, player.CharacterEntity.Shard.CurrentTime, new global::GameServer.Systems.Aptitude.AptitudeTargets());
            }
            else
            {
                uint crystiteReward = (currentStage + 1u) * 500u;
                netPlayer.Inventory.AddResource(10, crystiteReward);
            }

            baseController.TimedDailyRewardProp = Systems.Economy.PlaytimeReward.AfterCommit(currentStage, client.AssignedShard?.CurrentTime ?? 0);
            Systems.Economy.PlaytimeReward.Remember(player.CharacterId, currentStage, DateTime.UtcNow);
            baseController.TimedDailyRewardResultProp = null;

            if (client.NetChannels != null && client.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
            {
                ch.SendChanges(baseController, entityId);
            }
        }
    }

    [MessageID(GssCharacterCommand.RunTeamManagerCommand)]
    public void RunTeamManagerCommand(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var message = packet.Unpack<RunTeamManagerCommand>();
        var netPlayer = player as INetworkPlayer;
        if (netPlayer?.CharacterEntity == null || client.AssignedShard == null)
            return;

        var sourceCharacter = netPlayer.CharacterEntity;
        CharacterEntity targetCharacter = null;
        _logger?.Information("RunTeamManagerCommand {Type} by {Name} target={Target}", message.Type, sourceCharacter.StaticInfo.DisplayName, message.TargetName);
        
        if (!string.IsNullOrEmpty(message.TargetName))
        {
            foreach (var p in client.AssignedShard.Clients.Values)
            {
                if (p.CharacterEntity != null && string.Equals(p.CharacterEntity.StaticInfo.DisplayName, message.TargetName, StringComparison.OrdinalIgnoreCase))
                {
                    targetCharacter = p.CharacterEntity;
                    break;
                }
            }
        }

        switch (message.Type)
        {
            case AeroMessages.GSS.Character.Command.RunTeamManagerCommand.TeamManagerCommandType.Create:
                if (sourceCharacter.SquadId == 0)
                {
                    client.AssignedShard.Squads.CreateSquad(sourceCharacter);
                }
                break;
                
            case AeroMessages.GSS.Character.Command.RunTeamManagerCommand.TeamManagerCommandType.Invite:
                if (targetCharacter != null && targetCharacter != sourceCharacter)
                {
                    InviteToSquad(client.AssignedShard, sourceCharacter, targetCharacter);
                }
                break;
                
            case AeroMessages.GSS.Character.Command.RunTeamManagerCommand.TeamManagerCommandType.Accept:
                if (targetCharacter != null && targetCharacter.SquadId != 0)
                {
                    if (client.AssignedShard.Squads.Squads.TryGetValue(targetCharacter.SquadId, out var squad))
                    {
                        // QA 2026-10-06: joining needs a live invite into that squad (any player could join any squad).
                        if (!TakeSquadInvite(sourceCharacter, squad.SquadId))
                        {
                            _logger?.Warning("Refused squad accept by {Name}: no pending invite into squad {SquadId}", sourceCharacter.StaticInfo.DisplayName, squad.SquadId);
                        }
                        else if (squad.Members.Count < 5)
                        {
                            if (sourceCharacter.SquadId != 0 && client.AssignedShard.Squads.Squads.TryGetValue(sourceCharacter.SquadId, out var oldSquad))
                            {
                                client.AssignedShard.Squads.RemoveMember(oldSquad, sourceCharacter);
                            }
                            client.AssignedShard.Squads.AddMember(squad, sourceCharacter);
                        }
                    }
                }
                break;
                
            case AeroMessages.GSS.Character.Command.RunTeamManagerCommand.TeamManagerCommandType.Decline:
                // Ignored for now
                break;
                
            case AeroMessages.GSS.Character.Command.RunTeamManagerCommand.TeamManagerCommandType.Leave:
                if (sourceCharacter.SquadId != 0 && client.AssignedShard.Squads.Squads.TryGetValue(sourceCharacter.SquadId, out var sq))
                {
                    client.AssignedShard.Squads.RemoveMember(sq, sourceCharacter);
                }
                break;
                
            case AeroMessages.GSS.Character.Command.RunTeamManagerCommand.TeamManagerCommandType.Kick:
                if (targetCharacter != null && targetCharacter.SquadId == sourceCharacter.SquadId && sourceCharacter.IsSquadLeader)
                {
                    if (client.AssignedShard.Squads.Squads.TryGetValue(sourceCharacter.SquadId, out var squadToKickFrom))
                    {
                        client.AssignedShard.Squads.RemoveMember(squadToKickFrom, targetCharacter);
                    }
                }
                break;
                
            case AeroMessages.GSS.Character.Command.RunTeamManagerCommand.TeamManagerCommandType.Change:
                if (targetCharacter != null && targetCharacter.SquadId == sourceCharacter.SquadId && sourceCharacter.IsSquadLeader)
                {
                    if (client.AssignedShard.Squads.Squads.TryGetValue(sourceCharacter.SquadId, out var squadToChangeLeader))
                    {
                        client.AssignedShard.Squads.PromoteLeader(squadToChangeLeader, targetCharacter);
                    }
                }
                break;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, HashSet<uint>> _activePlayerBounties = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, uint> _trackedPlayerBounties = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, Dictionary<string, string>> _playerBountyVars = new();

    [MessageID(GssCharacterCommand.AssignBounties)]
    public void AssignBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _ = packet.Unpack<AeroMessages.GSS.Character.Command.AssignBounties>();
        SendBountyLists(client, player);
    }

    /// <summary>Round 9: available + active bounty lists for every category.</summary>
    private static void SendBountyLists(INetworkClient client, IPlayer player)
    {
        if (player.CharacterEntity == null)
        {
            return;
        }

        // Round 9: real bounties (Systems/Missions/BountyBoard) - SDB category-0 missions, per category and period.
        var now = System.DateTime.UtcNow;
        var missions = client.AssignedShard?.Missions;
        var mine = missions?.GetPlayerMissions(player.PlayerId) ?? [];
        var channel = client.NetChannels[ChannelType.ReliableGss];
        foreach (var (category, _) in Systems.Missions.BountyBoard.Categories)
        {
            var offers = Systems.Missions.BountyBoard.Offers(player.CharacterId, category, now);
            var available = offers.Where(o => !player.CharacterEntity.CompletedMissions.Contains(o.MissionId) && !mine.Any(m => m.MissionId == o.MissionId && m.Status == 2))
                .Select(o => Systems.Missions.BountyBoard.ToJson(o.MissionId, category, o.Rare, "available"));
            channel.SendMessage(new AeroMessages.GSS.Generic.BountyListAvailableAck { Success = 1, JSON = Systems.Missions.BountyBoard.CategoryJson(category, now, available) }, player.CharacterEntity.EntityId);

            var active = offers.Where(o => mine.Any(m => m.MissionId == o.MissionId && m.Status == 2))
                .Select(o => Systems.Missions.BountyBoard.ToJson(o.MissionId, category, o.Rare, "active"));
            channel.SendMessage(new AeroMessages.GSS.Generic.BountyListActiveAck { Success = 1, Unk2 = 0, JSON = Systems.Missions.BountyBoard.CategoryJson(category, now, active) }, player.CharacterEntity.EntityId);
        }

        channel.SendMessage(new AeroMessages.GSS.Generic.BountyListPreviousAck { Success = 1, JSON = "[]" }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.ActivateBounty)]
    public void ActivateBounty(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var message = packet.Unpack<AeroMessages.GSS.Character.Command.ActivateBounty>();
        bool ok = player is INetworkPlayer np && Systems.Missions.BountyBoard.IsBountyMission(message.Unk)
            && client.AssignedShard?.Missions?.ActivateSecondaryMission(np, message.Unk) == true;
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new AeroMessages.GSS.Generic.BountyActivationAck { BountyDefId = message.Unk, Success = (byte)(ok ? 1 : 0) }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.AbortBounty)]
    public void AbortBounty(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var message = packet.Unpack<AeroMessages.GSS.Character.Command.AbortBounty>();
        if (player is INetworkPlayer abortPlayer && Systems.Missions.BountyBoard.IsBountyMission(message.Unk))
        {
            client.AssignedShard?.Missions?.AbortMission(abortPlayer, message.Unk);
        }

        if (_trackedPlayerBounties.TryGetValue(player.CharacterEntity.EntityId, out var trackedId) && trackedId == message.Unk)
        {
            _trackedPlayerBounties.TryRemove(player.CharacterEntity.EntityId, out _);
        }

        client.NetChannels[ChannelType.ReliableGss].SendMessage(new AeroMessages.GSS.Generic.BountyAbortAck { BountyDefId = message.Unk, Success = 1 }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.ClaimBountyRewards)]
    public void ClaimBountyRewards(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var message = packet.Unpack<AeroMessages.GSS.Character.Command.ClaimBountyRewards>();
        
        var charEntity = player.CharacterEntity;
        if (charEntity != null)
        {
            if (charEntity.Character_BaseController != null)
            {
                charEntity.Character_BaseController.BountyPointsLastClaimedProp = (uint)System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            }

            charEntity.AddExperience(2500, rewardType: (byte)Enums.XpRewardType.FromEncounter);
            player.Inventory?.AddItemOrResource(10, 750);
        }

        if (_activePlayerBounties.TryGetValue(player.CharacterEntity.EntityId, out var activeSet))
        {
            lock (activeSet)
            {
                activeSet.Clear();
            }
        }

        _trackedPlayerBounties.TryRemove(player.CharacterEntity.EntityId, out _);
    }

    [MessageID(GssCharacterCommand.TrackBounty)]
    public void TrackBounty(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var message = packet.Unpack<AeroMessages.GSS.Character.Command.TrackBounty>();
        if (message == null || player?.CharacterEntity == null)
        {
            return;
        }

        _trackedPlayerBounties[player.CharacterEntity.EntityId] = message.Unk1;
        if (client?.NetChannels != null && client.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(new AeroMessages.GSS.Generic.DisplayUiTrackBounty { BountyDefId = message.Unk1 }, player.CharacterEntity.EntityId);
            channel.SendMessage(new AeroMessages.GSS.Generic.BountyStatusChanged { BountyDefId = message.Unk1, Status = 1 }, player.CharacterEntity.EntityId);
        }
    }

    [MessageID(GssCharacterCommand.SetBountyVar)]
    public void SetBountyVar(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var message = packet.Unpack<AeroMessages.GSS.Character.Command.SetBountyVar>();
        if (message == null || player?.CharacterEntity == null || string.IsNullOrEmpty(message.Unk2))
        {
            return;
        }

        var vars = _playerBountyVars.GetOrAdd(player.CharacterEntity.EntityId, _ => new());
        lock (vars)
        {
            vars[$"{message.Unk1}:{message.Unk2}"] = message.Unk3 ?? string.Empty;
        }
    }

    [MessageID(GssCharacterCommand.ListActiveBountyDetails)]
    public void ListActiveBountyDetails(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        SendBountyLists(client, player); // Round 9: real bounty board
    }

    [MessageID(GssCharacterCommand.DropCarryableObject)]
    public void DropCarryableObject(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.DropCarryableObject>();
        var character = player.CharacterEntity;
        if (character == null)
        {
            return;
        }

        if (!client.AssignedShard.Entities.TryGetValue(msg.Carryable.Backing, out var entity))
        {
            entity = client.AssignedShard.Entities.Values.FirstOrDefault(e => e.AeroEntityId.Backing == msg.Carryable.Backing);
        }

        if (entity is not Entities.Carryable.CarryableEntity carryable)
        {
            _logger?.Debug("DropCarryableObject: carryable entity 0x{Id:X16} not found", msg.Carryable.Backing);
            return;
        }

        // Only the current carrier can drop it.
        if (carryable.Carrier != character)
        {
            _logger?.Debug("DropCarryableObject: character 0x{CharId:X16} is not the carrier of 0x{ObjId:X16}", character.EntityId, carryable.EntityId);
            return;
        }

        // Clear carry slot on character's observer view.
        if (character.Character_BaseController.CarryableObjects_0Prop?.Target.Backing == carryable.EntityId ||
            character.Character_BaseController.CarryableObjects_0Prop?.Target.Backing == carryable.AeroEntityId.Backing)
        {
            character.Character_BaseController.CarryableObjects_0Prop = null;
        }
        else if (character.Character_BaseController.CarryableObjects_1Prop?.Target.Backing == carryable.EntityId ||
                 character.Character_BaseController.CarryableObjects_1Prop?.Target.Backing == carryable.AeroEntityId.Backing)
        {
            character.Character_BaseController.CarryableObjects_1Prop = null;
        }
        else if (character.Character_BaseController.CarryableObjects_2Prop?.Target.Backing == carryable.EntityId ||
                 character.Character_BaseController.CarryableObjects_2Prop?.Target.Backing == carryable.AeroEntityId.Backing)
        {
            character.Character_BaseController.CarryableObjects_2Prop = null;
        }

        // Drop at character's current position.
        carryable.SetPosition(character.Position);
        carryable.ClearCarrier();
        client.AssignedShard.EntityMan.FlushChanges(carryable);
        client.AssignedShard.EntityMan.FlushChanges(character);
        _logger?.Information("DropCarryableObject: character 0x{CharId:X16} dropped carryable 0x{ObjId:X16}", character.EntityId, carryable.EntityId);
    }

    [MessageID(GssCharacterCommand.PickupCarryableObjectByProximity)]
    public void PickupCarryableObjectByProximity(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.PickupCarryableObjectByProximity>();
        var character = player.CharacterEntity;
        if (character == null)
        {
            return;
        }

        if (!client.AssignedShard.Entities.TryGetValue(msg.Carryable.Backing, out var entity))
        {
            entity = client.AssignedShard.Entities.Values.FirstOrDefault(e => e.AeroEntityId.Backing == msg.Carryable.Backing);
        }

        if (entity is not Entities.Carryable.CarryableEntity carryable)
        {
            _logger?.Debug("PickupCarryableObjectByProximity: carryable entity 0x{Id:X16} not found", msg.Carryable.Backing);
            return;
        }

        // Validate pickup permissions using faction hostility.
        var stance = HostilityResolver.GetStance(character, carryable);
        bool isFriendly = stance == HostilityStance.Friendly || stance == HostilityStance.Self || stance == HostilityStance.Neutral;
        if (isFriendly && carryable.AllowFriendlyPickup == 0)
        {
            _logger?.Debug("PickupCarryableObjectByProximity: friendly pickup denied for 0x{ObjId:X16}", carryable.EntityId);
            return;
        }

        if (!isFriendly && carryable.AllowHostilePickup == 0)
        {
            _logger?.Debug("PickupCarryableObjectByProximity: hostile pickup denied for 0x{ObjId:X16}", carryable.EntityId);
            return;
        }

        // Set carrier and update character slot.
        carryable.SetCarrier(character);
        var carryObj = new AeroMessages.GSS.Character.CarryableObject { Target = carryable.AeroEntityId, TypeId = carryable.Type };
        if (character.Character_BaseController.CarryableObjects_0Prop == null)
        {
            character.Character_BaseController.CarryableObjects_0Prop = carryObj;
        }
        else if (character.Character_BaseController.CarryableObjects_1Prop == null)
        {
            character.Character_BaseController.CarryableObjects_1Prop = carryObj;
        }
        else if (character.Character_BaseController.CarryableObjects_2Prop == null)
        {
            character.Character_BaseController.CarryableObjects_2Prop = carryObj;
        }
        else
        {
            _logger?.Warning("PickupCarryableObjectByProximity: no free carry slot on character 0x{CharId:X16}", character.EntityId);
            carryable.ClearCarrier();
            return;
        }

        client.AssignedShard.EntityMan.FlushChanges(carryable);
        client.AssignedShard.EntityMan.FlushChanges(character);
        _logger?.Information("PickupCarryableObjectByProximity: character 0x{CharId:X16} picked up carryable 0x{ObjId:X16}", character.EntityId, carryable.EntityId);
    }

    [MessageID(GssCharacterCommand.ChangeLookAtTarget)]
    public void ChangeLookAtTarget(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        // Client notifies server of its current look-at-target (for NPC awareness, SIN display, etc.).
        // Server records it for NPC AI reactions; no immediate state broadcast needed.
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChangeLookAtTarget>();
        var character = player.CharacterEntity;
        if (character == null)
        {
            return;
        }

        // Store look-at state for future NPC reaction / SIN-targeting use.
        if (msg.HaveTarget == 1)
        {
            _logger?.Debug("ChangeLookAtTarget: character 0x{CharId:X16} is looking at entity 0x{TargetId:X16}", character.EntityId, msg.LookAtTarget.Target.Backing);
        }
        else
        {
            _logger?.Debug("ChangeLookAtTarget: character 0x{CharId:X16} cleared look-at target", character.EntityId);
        }
    }

    [MessageID(GssCharacterCommand.SinAcquire_Source)]
    public void SinAcquireSource(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        // Client notifies server when SIN scanner locks onto a target source.
        // Acknowledged — SIN card state is set via the aptitude SinAcquireCommand, not this packet.
        var character = player.CharacterEntity;
        if (character != null)
        {
            _logger?.Debug("SinAcquireSource: character 0x{CharId:X16} SIN source acquired", character.EntityId);
        }
    }

    [MessageID(GssCharacterCommand.NPCSetInteractionType)]
    public void NPCSetInteractionType(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        // Server-authoritative override: client requests an NPC change its interaction type.
        // In retail this was used for quest scripting. Log and ignore — interaction type is set
        // server-side via the aptitude SetInteractionTypeCommand.
        _logger?.Debug("NPCSetInteractionType: ignored (server-authoritative, set via aptitude chain)");
    }

    [MessageID(GssCharacterCommand.CameraPoseUpdate)]
    public void CameraPoseUpdate(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.CameraPoseUpdate>();
        if (msg.HaveEntity == 1)
        {
            _logger?.Debug("CameraPoseUpdate: Player {PlayerId} following entity 0x{EntityId:X16}", player?.PlayerId ?? 0, msg.FollowingEntity.Backing);
        }
        else if (msg.HavePosition == 1)
        {
            _logger?.Debug("CameraPoseUpdate: Player {PlayerId} camera position {Position}", player?.PlayerId ?? 0, msg.Position);
        }
    }

    [MessageID(GssCharacterCommand.AnimationUpdate)]
    public void AnimationUpdate(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.AnimationUpdate>();
        _logger?.Debug("AnimationUpdate: Character 0x{CharId:X16}, Unk1={Unk1}, Unk2={Unk2}, Unk3={Unk3}", player.CharacterEntity?.EntityId ?? 0, msg.Unk1, msg.Unk2, msg.Unk3);
    }

    [MessageID(GssCharacterCommand.AcquireWeaponTarget)]
    public void AcquireWeaponTarget(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.AcquireWeaponTarget>();
        _logger?.Debug("AcquireWeaponTarget: Character 0x{CharId:X16} locked target 0x{TargetId:X16}", player.CharacterEntity?.EntityId ?? 0, msg.Unk2);
    }

    [MessageID(GssCharacterCommand.LoseWeaponTarget)]
    public void LoseWeaponTarget(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LoseWeaponTarget>();
        _logger?.Debug("LoseWeaponTarget: Character 0x{CharId:X16} lost target 0x{TargetId:X16}", player.CharacterEntity?.EntityId ?? 0, msg.Unk2);
    }

    [MessageID(GssCharacterCommand.SetNoSpreadFlag)]
    public void SetNoSpreadFlag(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.SetNoSpreadFlag>();
        _logger?.Debug("SetNoSpreadFlag: Character 0x{CharId:X16} flag {Unk1}, {Unk2}", player.CharacterEntity?.EntityId ?? 0, msg.Unk1, msg.Unk2);
    }

    [MessageID(GssCharacterCommand.DockToPlayer)]
    public void DockToPlayer(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.DockToPlayer>();
        _logger?.Debug("DockToPlayer: Character 0x{CharId:X16} docking to entity 0x{TargetId:X16}", player.CharacterEntity?.EntityId ?? 0, msg.Unk1.Backing);
    }

    [MessageID(GssCharacterCommand.PerformDialog)]
    public void PerformDialog(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.PerformDialog>();
        _logger?.Debug("PerformDialog: Character 0x{CharId:X16} Dialog {Unk1}", player.CharacterEntity?.EntityId ?? 0, msg.Unk1);
    }

    [MessageID(GssCharacterCommand.NotifyDialogScriptComplete)]
    public void NotifyDialogScriptComplete(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.NotifyDialogScriptComplete>();
        _logger?.Debug("NotifyDialogScriptComplete: Character 0x{CharId:X16} Dialog {Unk1}", player.CharacterEntity?.EntityId ?? 0, msg.Unk1);
    }

    [MessageID(GssCharacterCommand.SetDialogTag)]
    public void SetDialogTag(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.SetDialogTag>();
        _logger?.Debug("SetDialogTag: Character 0x{CharId:X16} Tag '{Tag}'", player.CharacterEntity?.EntityId ?? 0, msg.Unk1);
    }

    [MessageID(GssCharacterCommand.TutorialEventTriggeredCmd)]
    public void TutorialEventTriggeredCmd(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.TutorialEventTriggeredCmd>();
        _logger?.Debug("TutorialEventTriggeredCmd: Character 0x{CharId:X16} Event {EventId}", player.CharacterEntity?.EntityId ?? 0, msg.Unk1);
    }

    [MessageID(GssCharacterCommand.ResetTutorialId)]
    public void ResetTutorialId(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ResetTutorialId>();
        _logger?.Debug("ResetTutorialId: Player {PlayerId} reset tutorial {TutorialId}", player?.PlayerId ?? 0, msg.Unk1);
    }

    [MessageID(GssCharacterCommand.BroadcastWeaponTweaks)]
    public void BroadcastWeaponTweaks(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.BroadcastWeaponTweaks>();
        _logger?.Debug("BroadcastWeaponTweaks: Character 0x{CharId:X16} Weapon {Weapon} Mode {Mode}", player.CharacterEntity?.EntityId ?? 0, msg.Weapon, msg.Mode);
    }

    [MessageID(GssCharacterCommand.ClearBounties)]
    public void ClearBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _activePlayerBounties.TryRemove(player.CharacterEntity.EntityId, out _);
        _trackedPlayerBounties.TryRemove(player.CharacterEntity.EntityId, out _);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new AeroMessages.GSS.Generic.BountyClearAck { Success = 1, Unk2 = 0 }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.ClearPreviousBounties)]
    public void ClearPreviousBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new AeroMessages.GSS.Generic.BountyClearPreviousAck { Success = 1, Unk2 = 0 }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.ListPreviousBounties)]
    public void ListPreviousBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new AeroMessages.GSS.Generic.BountyListPreviousAck { Success = 1, JSON = "[]" }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.RefreshBounties)]
    public void RefreshBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        SendBountyLists(client, player); // Round 9: real bounty board
    }

    [MessageID(GssCharacterCommand.RequestRerollBounties)]
    public void RequestRerollBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var req = packet.Unpack<AeroMessages.GSS.Character.Command.RequestRerollBounties>();
        uint bId = req.Unk1 != null && req.Unk1.Length > 0 ? req.Unk1[0] : 0;
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new AeroMessages.GSS.Generic.BountyRerollResponse { BountyDefId = bId, Success = 1, Response = "ok" }, player.CharacterEntity.EntityId);
    }

    [MessageID(GssCharacterCommand.MovementInputFake)]
    public void MovementInputFake(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var fakeInput = packet.Unpack<AeroMessages.GSS.Character.Command.MovementInputFake>();
        if (player.CharacterEntity == null || !player.CharacterEntity.Alive || player.Status == IPlayer.PlayerStatus.Loading)
        {
            return;
        }

        if (fakeInput.HaveMovementPoseData == 1)
        {
            var moveInput = new MovementInput
            {
                ShortTime = fakeInput.ShortTime,
                HorizontalInput = fakeInput.HorizontalInput,
                VerticalInput = fakeInput.VerticalInput,
                HeadingPitch = fakeInput.HeadingPitch,
                HeadingYaw = fakeInput.HeadingYaw,
                InputFlags = fakeInput.InputFlags,
                PoseData = fakeInput.Data,
                EndShort = fakeInput.EndShort,
                InterpolationDelay = fakeInput.InterpolationDelay
            };
            client.AssignedShard.Movement.CharacterMovementInput(client, player.CharacterEntity, moveInput);
        }
    }

    [MessageID(GssCharacterCommand.CallForHelp)]
    public void CallForHelp(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.CallForHelp>();
        var character = player.CharacterEntity;
        if (character == null)
        {
            return;
        }

        var calledEvt = new AeroMessages.GSS.Character.Event.CalledForHelp { ShortTime = (ushort)(msg.Time & 0xFFFF) };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(calledEvt, character.EntityId);
    }

    [MessageID(GssCharacterCommand.BattleframePurchased)]
    public void BattleframePurchased(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Information("BattleframePurchased received for player {PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.BuyBackPreviousDay)]
    public void BuyBackPreviousDay(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.BuyBackPreviousDay>();
        _logger?.Information("BuyBackPreviousDay day={Day} for player {PlayerId}", msg.Day, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ListAchievements)]
    public void ListAchievements(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        RequestAllAchievements(client, player, entityId, packet);
    }

    [MessageID(GssCharacterCommand.ListActiveBounties)]
    public void ListActiveBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        SendBountyLists(client, player); // Round 9: real bounty board
    }

    [MessageID(GssCharacterCommand.ListAvailableBounties)]
    public void ListAvailableBounties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        SendBountyLists(client, player); // Round 9: real bounty board
    }

    [MessageID(GssCharacterCommand.TargetAbility)]
    public void TargetAbility(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.TargetAbility>();
        _logger?.Debug("TargetAbility Unk1={Unk1} for player {PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.TempSlotAbilities)]
    public void TempSlotAbilities(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.TempSlotAbilities>();
        _logger?.Debug("TempSlotAbilities for player {PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.EquipExperimentalLoadout)]
    public void EquipExperimentalLoadout(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.EquipExperimentalLoadout>();
        var loadoutRefData = player.Inventory?.GetLoadoutReferenceData((int)msg.LoadoutId);
        if (loadoutRefData != null && player.CharacterEntity != null)
        {
            var loadout = new CharacterLoadout(loadoutRefData);
            bool frameChanged = player.CharacterEntity.SwitchFrameProgression(loadoutRefData.ChassisId);
            player.CharacterEntity.ApplyLoadout(loadout);
            LocalCharacterPersistence.SaveCharacterFrame(player.CharacterId, (int)loadoutRefData.ChassisId);
            if (frameChanged)
            {
                SaveProgression(player);
            }
        }
    }

    [MessageID(GssCharacterCommand.FlushCharacterCache)]
    public void FlushCharacterCache(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.FlushCharacterCache>();
        _logger?.Information("FlushCharacterCache player={PlayerId} all={All} items={Items} xp={XpLevel}", player.PlayerId, msg.All, msg.Items, msg.XpLevel);
    }

    [MessageID(GssCharacterCommand.FindServiceProvider)]
    public void FindServiceProvider(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.FindServiceProvider>();
        _logger?.Debug("FindServiceProvider type={Type} for player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.RequestNewActivity)]
    public void RequestNewActivity(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Debug("RequestNewActivity for player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.RequestTrackerUpdate)]
    public void RequestTrackerUpdate(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.RequestTrackerUpdate>();
        _logger?.Debug("RequestTrackerUpdate id={Id} for player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.RequestFrameLevelReset)]
    public void RequestFrameLevelReset(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.RequestFrameLevelReset>();
        _logger?.Information("RequestFrameLevelReset chassis={ChassisId} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.RerollEliteLevelsAwardList)]
    public void RerollEliteLevelsAwardList(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Information("RerollEliteLevelsAwardList player={PlayerId}", player?.PlayerId);
        var character = player?.CharacterEntity;
        if (character == null || character.ElitePoints == 0)
        {
            return;
        }

        // Round 22: the handler used to only log, so the client waited forever. Draw a new set of cards and send
        // the same RerollCompleted message SelectEliteLevelsAward uses. The advertised RerollCost (10) is not charged:
        // its currency is not established (see research/APPROXIMATION_REGISTER.md), same as RevertCost.
        character.RollEliteUpgrades();
        if (player is INetworkPlayer netPlayer && netPlayer.NetChannels != null && netPlayer.NetChannels.TryGetValue(ChannelType.ReliableGss, out var ch))
        {
            ch.SendMessage(new EliteLevels_RerollCompleted
            {
                AvailableUpgrades = character.GetEliteAvailableUpgrades(),
                Unk1 = 0
            }, character.EntityId);
        }

        SaveProgression(player);
    }

    [MessageID(GssCharacterCommand.SlotVisualMultiRequest)]
    public void SlotVisualMultiRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var request = packet.Unpack<AeroMessages.GSS.Character.Command.SlotVisualMultiRequest>();
        if (request.Visuals != null)
        {
            foreach (var visual in request.Visuals)
            {
                var slot = visual.VisualType switch
                {
                    LoadoutConfig_Visual.LoadoutVisualType.Glider => LoadoutSlotType.Glider,
                    LoadoutConfig_Visual.LoadoutVisualType.Vehicle => LoadoutSlotType.Vehicle,
                    _ => LoadoutSlotType.Backpack
                };
                player.CharacterEntity?.EquipVisualBySdbId(request.LoadoutId, (LoadoutVisualType)visual.VisualType, slot, visual.ItemSdbId);
            }
        }

        var response = new SlotVisualMultiResponse
        {
            ConfigId = request.ConfigId,
            LoadoutId = request.LoadoutId,
            Visuals = request.Visuals ?? [],
            Result = 1,
        };
        client.NetChannels[ChannelType.ReliableGss].SendMessage(response, entityId);
    }

    [MessageID(GssCharacterCommand.ToggleMarketplace)]
    public void ToggleMarketplace(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ToggleMarketplace>();
        _logger?.Debug("ToggleMarketplace state={State} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ListItemForSale)]
    public void ListItemForSale(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ListItemForSale>();
        _logger?.Information("ListItemForSale player={PlayerId} u1={U1} u2={U2} u3={U3} u4={U4} u5={U5} u6={U6} u7={U7} u8={U8}",
            player.PlayerId, msg.Unk1, msg.Unk2, msg.Unk3, msg.Unk4, msg.Unk5, msg.Unk6, msg.Unk7, msg.Unk8);
        if (player is not INetworkPlayer netPlayer || netPlayer.Inventory == null || netPlayer.CharacterEntity == null)
        {
            return;
        }

        // QA 2026-10-08: Market.SellItem / SellResourceStack -> (request id, item guid, sdb id, quantity, ?, price per unit, ?, ?).
        // The game server owns the live inventory, so it removes the goods here and then records the listing in the market host.
        Systems.Market.MarketSellService.List(netPlayer, msg.Unk1, msg.Unk2, msg.Unk3, msg.Unk4, msg.Unk6, _logger);
    }

    [MessageID(GssCharacterCommand.FillBuyOrder)]
    public void FillBuyOrder(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.FillBuyOrder>();
        // Market.FillBuyOrder(sdbId, itemGuid, quantity, pricePerUnit) -> (request id, item guid, sdb id, quantity, price).
        _logger?.Information("FillBuyOrder player={PlayerId} guid={Guid} sdb={Sdb} qty={Qty} price={Price}", player.PlayerId, msg.Unk2, msg.Unk3, msg.Unk4, msg.Unk5);
        if (player is INetworkPlayer netPlayer && netPlayer.CharacterEntity != null)
        {
            Systems.Market.MarketSellService.FillOrder(netPlayer, msg.Unk1, msg.Unk3, msg.Unk4, msg.Unk5, _logger);
        }
    }

    [MessageID(GssCharacterCommand.UpdateChatPartyMembers)]
    public void UpdateChatPartyMembers(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.UpdateChatPartyMembers>();
        _logger?.Information("UpdateChatPartyMembers player={PlayerId} inviting=0x{Inviting:X16} members={Members}", player.PlayerId,
            msg.InvitingEntity.Backing, string.Join(",", (msg.Data ?? []).Select(m => $"{m.Name}/0x{m.Id.Backing:X}/{m.State}")));

        // QA 2026-10-06 (19.5, INTEG-02 step 5): Squad.Invite(name) in the prod-1962 client sends this message
        // (one member: the invitee's name), not RunTeamManagerCommand. It used to be logged and dropped, so no squad
        // invite ever reached another player.
        var netPlayer = player as INetworkPlayer;
        var source = netPlayer?.CharacterEntity;
        if (source == null || client.AssignedShard == null)
        {
            return;
        }

        foreach (var member in msg.Data ?? [])
        {
            if (member.State == Systems.Squads.SquadService.StateAccept)
            {
                // Squad.AcceptInvite(leader): the member is the accepting player, InvitingEntity the inviter.
                // InvitingEntity is the party id the invite carried (the squad founder, kept after promotions)
                var inviter = FindCharacterById(client.AssignedShard, msg.InvitingEntity.Backing);
                var party = Systems.Squads.SquadService.ChatId(msg.InvitingEntity.Backing);
                var squad = client.AssignedShard.Squads.Squads.Values.FirstOrDefault(sq => sq.PartyId == party)
                            ?? (inviter != null && inviter.SquadId != 0 && client.AssignedShard.Squads.Squads.TryGetValue(inviter.SquadId, out var bySquad) ? bySquad : null);
                if (squad != null && TakeSquadInvite(source, squad.SquadId))
                {
                    if (source.SquadId != 0 && source.SquadId != squad.SquadId && client.AssignedShard.Squads.Squads.TryGetValue(source.SquadId, out var oldSquad))
                    {
                        client.AssignedShard.Squads.RemoveMember(oldSquad, source);
                    }

                    client.AssignedShard.Squads.AddMember(squad, source);
                }
                else
                {
                    _logger?.Warning("Refused squad accept by {Name}: no pending invite from 0x{Inviter:X16}", source.StaticInfo.DisplayName, msg.InvitingEntity.Backing);
                }

                continue;
            }

            if (member.State == Systems.Squads.SquadService.StatePromote || member.State == Systems.Squads.SquadService.StateKick)
            {
                // QA 2026-10-09: Squad.Promote(name) sends state 17, Squad.Kick(name) state 4 (leader only).
                var named = FindCharacterByName(client.AssignedShard, member.Name);
                if (named != null && named != source && source.IsSquadLeader && source.SquadId != 0 && named.SquadId == source.SquadId &&
                    client.AssignedShard.Squads.Squads.TryGetValue(source.SquadId, out var leaderSquad))
                {
                    if (member.State == Systems.Squads.SquadService.StatePromote)
                    {
                        client.AssignedShard.Squads.PromoteLeader(leaderSquad, named);
                    }
                    else
                    {
                        client.AssignedShard.Squads.RemoveMember(leaderSquad, named);
                    }

                    _logger?.Information("Squad {Action}: {Leader} -> {Target}", member.State == Systems.Squads.SquadService.StatePromote ? "promote" : "kick",
                        source.StaticInfo.DisplayName, named.StaticInfo.DisplayName);
                }

                continue;
            }

            if (member.State == 0)
            {
                // Squad.Leave() sends the player itself with state 0; a leader naming someone else kicks them.
                var named = FindCharacterByName(client.AssignedShard, member.Name);
                if (source.SquadId != 0 && client.AssignedShard.Squads.Squads.TryGetValue(source.SquadId, out var mySquad))
                {
                    if (named == null || named == source)
                    {
                        client.AssignedShard.Squads.RemoveMember(mySquad, source);
                    }
                    else if (source.IsSquadLeader && named.SquadId == source.SquadId)
                    {
                        client.AssignedShard.Squads.RemoveMember(mySquad, named);
                    }
                }

                continue;
            }

            if (member.State != Systems.Squads.SquadService.StateInvite)
            {
                // 12/13 (decline / other replies): forget the pending invite of this player.
                _pendingSquadInvites.TryRemove(source.EntityId, out _);
                continue;
            }

            var target = FindCharacterByName(client.AssignedShard, member.Name);
            if (target == null || target == source)
            {
                continue;
            }

            InviteToSquad(client.AssignedShard, source, target);
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, (ulong SquadId, DateTime At)> _pendingSquadInvites = new();
    private static readonly TimeSpan SquadInviteLifetime = TimeSpan.FromMinutes(2);

    private static CharacterEntity FindCharacterById(IShard shard, ulong id)
    {
        const ulong mask = 0xffffffffffffff00ul;
        foreach (var p in shard.Clients.Values)
        {
            if (p.CharacterEntity != null && (p.CharacterEntity.EntityId & mask) == (id & mask))
            {
                return p.CharacterEntity;
            }
        }

        return null;
    }

    private static CharacterEntity FindCharacterByName(IShard shard, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        foreach (var p in shard.Clients.Values)
        {
            if (p.CharacterEntity != null && string.Equals(p.CharacterEntity.StaticInfo.DisplayName, name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return p.CharacterEntity;
            }
        }

        return null;
    }

    private void InviteToSquad(IShard shard, CharacterEntity source, CharacterEntity target)
    {
        if (target.SquadId != 0 && target.SquadId == source.SquadId)
        {
            return;
        }

        if (source.SquadId == 0)
        {
            shard.Squads.CreateSquad(source);
        }

        if (shard.Squads.Squads.TryGetValue(source.SquadId, out var inviteSquad) && inviteSquad.Members.Count < 5 &&
            target.Player != null)
        {
            _pendingSquadInvites[target.EntityId] = (source.SquadId, DateTime.UtcNow);
            shard.Squads.SendInvite(inviteSquad, target);
            _logger?.Information("Squad invite {Source} -> {Target} (squad {SquadId})", source.StaticInfo.DisplayName, target.StaticInfo.DisplayName, source.SquadId);
        }
    }

    /// <summary>Consumes a live invite of <paramref name="invitee"/> into <paramref name="squadId"/>.</summary>
    private static bool TakeSquadInvite(CharacterEntity invitee, ulong squadId)
    {
        return _pendingSquadInvites.TryGetValue(invitee.EntityId, out var invite) && invite.SquadId == squadId &&
               DateTime.UtcNow - invite.At <= SquadInviteLifetime && _pendingSquadInvites.TryRemove(invitee.EntityId, out _);
    }

    [MessageID(GssCharacterCommand.UpdateShoppingList)]
    public void UpdateShoppingList(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.UpdateShoppingList>();
        _logger?.Debug("UpdateShoppingList player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.JobLedgerOperation)]
    public void JobLedgerOperation(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.JobLedgerOperation>();
        _logger?.Debug("JobLedgerOperation op={Op} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.JoinGroupLeader)]
    public void JoinGroupLeader(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Information("JoinGroupLeader player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LeaveArc)]
    public void LeaveArc(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Information("LeaveArc player={PlayerId}", player.PlayerId);
        if (player is INetworkPlayer arcPlayer)
        {
            Systems.Missions.ArcJobService.HandleUiMessage(arcPlayer, client.AssignedShard, "CancelArc", string.Empty, string.Empty);
        }
    }

    [MessageID(GssCharacterCommand.LeaveEncounterParty)]
    public void LeaveEncounterParty(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LeaveEncounterParty>();
        _logger?.Information("LeaveEncounterParty encounter=0x{EncounterId:X16} player={PlayerId}", msg.EncounterId.Backing, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LFGCheckin)]
    public void LFGCheckin(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LFGCheckin>();
        _logger?.Debug("LFGCheckin id={Id} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LFGLeave)]
    public void LFGLeave(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LFGLeave>();
        _logger?.Debug("LFGLeave id={Id} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.MatchAccept)]
    public void MatchAccept(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.MatchAccept>();
        _logger?.Information("MatchAccept match={MatchId} accept={Accept} player={PlayerId}", msg.MatchId, msg.Accept, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.MatchmakerSetPenalties)]
    public void MatchmakerSetPenalties(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.MatchmakerSetPenalties>();
        _logger?.Debug("MatchmakerSetPenalties player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeCreate)]
    public void ChallengeCreate(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeCreate>();
        _logger?.Information("ChallengeCreate player={PlayerId}", player.PlayerId);
        client.NetChannels[ChannelType.ReliableGss].SendMessage(new AeroMessages.GSS.Character.Event.ChallengeCreateResponse { Unk1 = 1 }, player.CharacterEntity?.EntityId ?? entityId);
    }

    [MessageID(GssCharacterCommand.ChallengeInvitation)]
    public void ChallengeInvitation(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeInvitation>();
        _logger?.Information("ChallengeInvitation target={Target} player={PlayerId}", msg.Unk2, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeInvitationResponse)]
    public void ChallengeInvitationResponse(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeInvitationResponse>();
        _logger?.Information("ChallengeInvitationResponse challenge={ChallengeId} accept={Accept} player={PlayerId}", msg.ChallengeId, msg.Unk2, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeInvitationSquadInfo)]
    public void ChallengeInvitationSquadInfo(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeInvitationSquadInfo>();
        _logger?.Debug("ChallengeInvitationSquadInfo player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeKick)]
    public void ChallengeKick(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeKick>();
        _logger?.Information("ChallengeKick target={Target} player={PlayerId}", msg.Unk2, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeLeave)]
    public void ChallengeLeave(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeLeave>();
        _logger?.Information("ChallengeLeave challenge={Id} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeReadyCheck)]
    public void ChallengeReadyCheck(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeReadyCheck>();
        _logger?.Debug("ChallengeReadyCheck challenge={Id} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeSetMatchParameters)]
    public void ChallengeSetMatchParameters(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeSetMatchParameters>();
        _logger?.Debug("ChallengeSetMatchParameters challenge={Id} param={Param} player={PlayerId}", msg.Unk1, msg.Unk2, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeSetPowerPrivilege)]
    public void ChallengeSetPowerPrivilege(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeSetPowerPrivilege>();
        _logger?.Debug("ChallengeSetPowerPrivilege challenge={Id} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeSetReady)]
    public void ChallengeSetReady(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeSetReady>();
        _logger?.Information("ChallengeSetReady ready={Ready} player={PlayerId}", msg.Unk2, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeSetRoleAndTeam)]
    public void ChallengeSetRoleAndTeam(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeSetRoleAndTeam>();
        _logger?.Debug("ChallengeSetRoleAndTeam role={Role} team={Team} player={PlayerId}", msg.Unk3, msg.Unk4, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeStartMatch)]
    public void ChallengeStartMatch(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeStartMatch>();
        _logger?.Information("ChallengeStartMatch challenge={Id} player={PlayerId}", msg.Unk1, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.ChallengeSwapTeam)]
    public void ChallengeSwapTeam(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.ChallengeSwapTeam>();
        _logger?.Debug("ChallengeSwapTeam player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.DeployableHardpointSelection)]
    public void DeployableHardpointSelection(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.DeployableHardpointSelection>();
        _logger?.Debug("DeployableHardpointSelection target=0x{Id:X16} slot={Slot} player={PlayerId}", msg.Unk1.Backing, msg.Unk2, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.NPCApplyEffect)]
    public void NPCApplyEffect(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.NPCApplyEffect>();
        _logger?.Debug("NPCApplyEffect effectId={EffectId} target=0x{Target:X16}", msg.Unk1, msg.Unk2);
    }

    [MessageID(GssCharacterCommand.NPCRemoveEffect)]
    public void NPCRemoveEffect(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.NPCRemoveEffect>();
        _logger?.Debug("NPCRemoveEffect effectId={EffectId}", msg.Unk1);
    }

    [MessageID(GssCharacterCommand.NPCCombatUpdate)]
    public void NPCCombatUpdate(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.NPCCombatUpdate>();
        _logger?.Debug("NPCCombatUpdate target=0x{Target:X16}", msg.Unk1);
    }

    [MessageID(GssCharacterCommand.NPCInteractWithTarget)]
    public void NPCInteractWithTarget(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.NPCInteractWithTarget>();
        _logger?.Debug("NPCInteractWithTarget target=0x{Target:X16} type={Type}", msg.Unk2, msg.Unk1);
    }

    [MessageID(GssCharacterCommand.SendMailToPlayer)]
    public void SendMailToPlayer(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.SendMailToPlayer>();
        _logger?.Information("SendMailToPlayer to={Recipient} subject={Subject} from player={PlayerId}", msg.Recipient, msg.Subject, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LogActivityPush)]
    public void LogActivityPush(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LogActivityPush>();
        _logger?.Debug("LogActivityPush id={Id} player={PlayerId}", msg.Unk, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LogDirectActivityRequest)]
    public void LogDirectActivityRequest(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LogDirectActivityRequest>();
        _logger?.Debug("LogDirectActivityRequest id={Id} player={PlayerId}", msg.Unk, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LogLongTimeWithoutPush)]
    public void LogLongTimeWithoutPush(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        _logger?.Debug("LogLongTimeWithoutPush player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LootDistributionSetState)]
    public void LootDistributionSetState(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LootDistributionSetState>();
        _logger?.Debug("LootDistributionSetState state={State} player={PlayerId}", msg.Unk2, player.PlayerId);
    }

    [MessageID(GssCharacterCommand.LootDistributionSetVotes)]
    public void LootDistributionSetVotes(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.LootDistributionSetVotes>();
        _logger?.Debug("LootDistributionSetVotes player={PlayerId}", player.PlayerId);
    }

    [MessageID(GssCharacterCommand.AiError)]
    public void AiError(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.AiError>();
        _logger?.Warning("AiError reported by client: {Error}", msg.Unk);
    }

    [MessageID(GssCharacterCommand.AiSignal)]
    public void AiSignal(INetworkClient client, IPlayer player, ulong entityId, GamePacket packet)
    {
        var msg = packet.Unpack<AeroMessages.GSS.Character.Command.AiSignal>();
        _logger?.Debug("AiSignal signal={Signal} info={Info}", msg.Unk1, msg.Unk2);
    }
}

