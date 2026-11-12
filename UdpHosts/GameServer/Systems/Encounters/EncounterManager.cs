using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Encounters.Encounters;

namespace GameServer.Systems.Encounters;

public class EncounterManager
{
    public Factory Factory;

    private const ulong _updateFlushIntervalMs = 40;
    private const ulong _lifetimeCheckIntervalMs = 1000;
    private const ulong _dynamicEncounterScheduleIntervalMs = 120_000;
    public const int MaxConcurrentDynamicEncounters = 3;
    // Round 7 (owner decision): twice as many world events (every 150 s instead of 300 s), up to four at a time,
    // spread over different areas of the zone (at least MinWorldEventSpacing metres apart).
    private const ulong _worldEventScheduleIntervalMs = 150_000;
    public const int MaxConcurrentWorldEvents = 4;
    public const float MinWorldEventSpacing = 300f;
    private static readonly Random _rng = new();

    private readonly Dictionary<BaseEntity, IProximityHandler> _entitiesToCheckProximity = [];
    private readonly Dictionary<ulong, IEncounter> _uiQueries = [];
    private readonly HashSet<IEncounter> _encountersToUpdate = [];
    private readonly ConcurrentDictionary<ulong, Lifetime> _lifetimeByEncounter = new();

    private readonly IShard _shard;
    private ulong _lastUpdateFlush;
    private ulong _lastLifetimeCheck;
    private ulong _lastDynamicEncounterSchedule;
    private ulong _lastWorldEventSchedule;
    private bool _hasSpawnedZoneEncounters;

    // PIN RECONSTRUCTION FIX (BUG-0083, 2026-09-22): raid/operation instance zones and the canonical
    // Titan World Boss encounter each one hosts. Before this fix, TitanBossEncounter was only ever
    // constructed by the "titan spawn" GM admin command (TitanServerCommand.cs) - a real player who
    // matchmade into one of these zones via BaseController.MatchQueue (the dungeon-finder UI's
    // FetchQueueInfo/MatchQueue flow, and the WebHost ZonesController REST API backing it) was warped
    // into a zone with no boss actually present, i.e. an empty dungeon. Arena centers match the
    // positions already exercised by Tests/PIN.Tests/Missions/DungeonRealPlayerCertificationTests.cs.
    private static readonly Dictionary<uint, (TitanType Type, Vector3 ArenaCenter)> _instanceTitanBosses = new()
    {
        // Raids & Operations
        [1051] = (TitanType.Baneclaw, new Vector3(-56f, -36f, 216f)),       // Baneclaw's Lair (Baneclaw Raid)
        [1022] = (TitanType.Kanaloa, new Vector3(500f, 500f, 100f)),        // Kanaloa Caldera (Kanaloa Raid)
        [1069] = (TitanType.Miru, new Vector3(-253f, -238f, 60f)),          // Operation Miru
        [1173] = (TitanType.Necronus, new Vector3(-116f, 67f, 191f)),       // Defense of Dredge
        [833]  = (TitanType.BlackwaterCore, new Vector3(-117f, 388f, 43f)),  // Blackwater Anomaly / M20 Razor's Edge
        [1093] = (TitanType.HighTide, new Vector3(-811f, -749f, 45f)),      // Operation High Tide
        [1089] = (TitanType.StrikeCommander, new Vector3(867f, 176f, 77f)),  // OP03 Operation: The ARES Team
        [1163] = (TitanType.Siegemaster, new Vector3(-344f, 440f, 578f)),   // Holdout: Jericho

        // 20 Accord Story Mission Zones (M01 - M20, M22)
        [1100] = (TitanType.ShadowOperative, new Vector3(-65f, -52.5f, 20.2f)), // BUG-0128: was off the map           // M01 Everything Is Shadow
        [1104] = (TitanType.SiegeWalker, new Vector3(-576f, -932f, 418f)),           // M02 Bathsheba
        [1003] = (TitanType.AmbushCommander, new Vector3(106.4f, -79.2f, 87.2f)), // BUG-0128: was off the map        // M03 Crash Down
        [1102] = (TitanType.AerodroneSquadron, new Vector3(671.4f, -206f, 401.3f)), // BUG-0128: was off the map     // M04 Razorwind
        [1117] = (TitanType.BarrierInquisitor, new Vector3(15f, -18f, 408f)), // BUG-0128: was off the map     // M05 No Exit
        [1113] = (TitanType.SiegeBattery, new Vector3(-55f, 14.5f, 124f)),           // M06 Safe House
        [1101] = (TitanType.TankenWarlord, new Vector3(76f, -4.7f, 71.5f)), // BUG-0128: was off the map          // M07 Trespass
        [1134] = (TitanType.ThrasherBehemoth, new Vector3(-107f, 224f, -10f)),       // M08 Catch Of The Day
        [1099] = (TitanType.ExtractionCarrier, new Vector3(-22.2f, 8.3f, 488.9f)), // BUG-0128: was off the map     // M09 Taken
        [1106] = (TitanType.BanditChief, new Vector3(289.1f, -322f, 480.9f)), // BUG-0128: was off the map           // M10 Off The Grid
        [1114] = (TitanType.ChosenHarbinger, new Vector3(4.8f, 134.89f, 48.3f)),     // M11 Consequence
        [1155] = (TitanType.PrisonWarden, new Vector3(-378.9f, -316f, 111.5f)), // BUG-0128: was off the map           // M12 Prison Break
        [1154] = (TitanType.SpeedsterSquad, new Vector3(-65f, 72.5f, 38.4f)), // BUG-0128: was off the map         // M13 Accelerate
        [1008] = (TitanType.CryoMech, new Vector3(151f, 198f, 21f)),                 // M14 Icebreaker
        [803]  = (TitanType.Agrievan, new Vector3(618f, 75f, 1009f)),                // M15 Agrievan
        [864]  = (TitanType.Colossus, new Vector3(-354f, -12f, -7f)),                // M16 Unearthed
        [1151] = (TitanType.AliyanTarantus, new Vector3(67.18f, -29.68f, 77.99f)),   // M17 SOS
        [1007] = (TitanType.OphanimOverseer, new Vector3(397.8f, 344.7f, 15.9f)), // BUG-0128: was off the map         // M18 Vagrant Dawn
        [1171] = (TitanType.GateKeeper, new Vector3(-129.8f, -193.7f, 65.6f)), // BUG-0128: was off the map              // M19 Gatecrasher
        [1181] = (TitanType.CoreTitan, new Vector3(-325f, 83f, 86f)),                // M22 Homecoming
    };

    private static readonly Dictionary<uint, Vector3[]> _dungeonPatrolPoints = new()
    {
        [1100] = [new Vector3(-51.1f, 7.5f, 20.4f)],
        [1104] = [new Vector3(-867f, -831f, 455f), new Vector3(-162.9f, -25.5f, 405.2f)],
        [1003] = [new Vector3(62.5f, -139.2f, 93.7f), new Vector3(92.5f, -139.2f, 96.1f)],
        [1102] = [new Vector3(619.4f, -236f, 402.1f), new Vector3(657.4f, -266f, 404.6f)],
        [1117] = [new Vector3(83f, -48f, 406.9f), new Vector3(57.1f, -63f, 407.1f)],
        [1113] = [new Vector3(-35f, 10f, 124f)],
        [1101] = [new Vector3(66f, -4.7f, 71.5f)],
        [1134] = [new Vector3(-50f, 150f, -5f)],
        [1099] = [new Vector3(-82.2f, 8.3f, 491.7f), new Vector3(-52.2f, 8.3f, 490.3f)],
        [1106] = [new Vector3(117.1f, -292f, 480.2f), new Vector3(247f, -277f, 483f)],
        [1114] = [new Vector3(20f, 100f, 48f)],
        [1155] = [new Vector3(-348.9f, -160.1f, 115.9f)],
        [1154] = [new Vector3(-75f, 72.5f, 38.4f)],
        [1008] = [new Vector3(164.6f, -99.2f, 21.1f), new Vector3(194.6f, -99.2f, 23.3f)],
        [803]  = [new Vector3(650f, 95f, 1008f)],
        [864]  = [new Vector3(-312f, 324f, 0.5f)], // BUG-0131: was exactly on the zone spawn (floor 0.1 measured in game)
        [1151] = [new Vector3(30f, 0f, 78f)],
        [1007] = [new Vector3(412.8f, 266.8f, 10.7f), new Vector3(352.8f, 386.8f, -0.4f)],
        [1171] = [new Vector3(-9.8f, -297.7f, 57.8f), new Vector3(-69.8f, -207.7f, 72.9f)],
        [833]  = [new Vector3(-97f, 388f, 43.1f)],
        [1181] = [new Vector3(-325f, 74f, 13f)], // BUG-0131: was exactly on the zone spawn, minions spawned on top of the player
        [1089] = [new Vector3(-486f, -500f, 343f), new Vector3(-180f, -457f, 388f)],
        [1163] = [new Vector3(-131f, 70f, 400f), new Vector3(-226f, 64f, 422f)],
    };

    // PIN RECONSTRUCTION FIX (BUG-0083, 2026-09-22): guards SpawnInstanceBossIfNeeded so re-activating
    // an already-activated instance zone (e.g. a squad leaving and later re-queuing) does not spawn a
    // second boss, mirroring EntityManager's own _activatedZoneIds idempotency pattern.
    private readonly HashSet<uint> _spawnedTitanZones = [];
    private readonly Dictionary<uint, ulong> _instanceBossGuids = [];
    private readonly Dictionary<uint, List<ulong>> _instancePatrolGuids = [];

    public EncounterManager(IShard shard)
    {
        _shard = shard;
        Factory = new Factory(shard);
    }

    public void SendUiQuery(NewUiQuery uiQuery, INetworkPlayer target, IEncounter encounter)
    {
        _uiQueries.Add(uiQuery.QueryGuid, encounter);

        target.NetChannels[ChannelType.ReliableGss].SendMessage(uiQuery, target.CharacterEntity.EntityId);
    }

    public void HandleUiQueryResponse(UiQueryResponse uiQueryResponse, INetworkPlayer player)
    {
        if (_uiQueries.TryGetValue(uiQueryResponse.QueryGuid, out var encounter)
            && encounter is IDonationHandler donationHandler)
        {
            donationHandler.OnDonation(uiQueryResponse, player);

            _uiQueries.Remove(uiQueryResponse.QueryGuid);
        }
    }

    public Thumper CreateThumper(
        uint nodeType,
        Vector3 position,
        CharacterEntity owner,
        ResourceNodeBeaconCalldownCommandDef commandDef)
    {
        var thumperEntity = _shard.EntityMan.SpawnThumper(nodeType, position, owner, commandDef);

        var participants = new HashSet<INetworkPlayer>();
        if (owner?.Player != null)
        {
            participants.Add(owner.Player);
        }

        var thumper = new Thumper(
          _shard,
          _shard.GetNextGuid(),
          participants,
          thumperEntity);

        thumperEntity.Encounter = new EncounterComponent() { EncounterId = thumper.EntityId, Instance = thumper };

        Add(thumper.EntityId, thumper);

        return thumper;
    }

    public void SpawnZoneEncounters(uint zoneId)
    {
        foreach (var entry in CustomDBInterface.GetZoneMeldingRepulsors(zoneId))
        {
            var guid = _shard.GetNextGuid((byte)Controller.Encounter);
            Add(guid, new MeldingRepulsor(_shard, guid, [], entry.Value));
        }

        foreach (var entry in CustomDBInterface.GetZoneLgvRaces(zoneId))
        {
            var t = entry.Value.Terminal;
            var terminal = _shard.EntityMan.SpawnDeployable(820, t.Position, t.Orientation);
            terminal.Interaction = new InteractionComponent
            {
                Type = InteractionType.GenericHold,
                DurationMs = 500,
                Radius = 6.0f,
                Height = 3.0f
            };
            terminal.Encounter = new EncounterComponent() { SpawnDef = entry.Value, Events = EncounterComponent.Event.Interaction };
        }
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0083, 2026-09-22): spawns the canonical Titan World Boss for a
    /// raid/operation instance zone the first time that zone is activated, so a player who
    /// matchmakes in via BaseController.MatchQueue actually finds the boss encounter present rather
    /// than an empty zone. Called from Shard.ActivateZone (the same single-shard zone-switch path
    /// BUG-0072 introduced for EntityManager.ActivateZoneEntities). No-ops for zones with no known
    /// Titan boss and for a zone whose boss has already been spawned once.
    /// </summary>
    public void SpawnInstanceBossIfNeeded(uint zoneId)
    {
        if (!_shard.Settings.LoadZoneEntities)
        {
            return;
        }

        if (!_instanceTitanBosses.TryGetValue(zoneId, out var titan))
        {
            return;
        }

        // Release gate 2026-09-28: a boss that was defeated or removed no longer blocks a new run. The guard
        // only prevents a duplicate while the zone's boss encounter is still alive on this shard.
        if (_spawnedTitanZones.Contains(zoneId) && (!_instanceBossGuids.TryGetValue(zoneId, out var liveGuid) || !_shard.Encounters.ContainsKey(liveGuid)))
        {
            _spawnedTitanZones.Remove(zoneId);
        }

        if (!_spawnedTitanZones.Add(zoneId))
        {
            return;
        }

        // A new run replaces only this manager's previous patrols. Live-instance reentry returns above.
        if (_instancePatrolGuids.Remove(zoneId, out var previousPatrols))
        {
            foreach (var patrolGuid in previousPatrols)
            {
                _shard.EntityMan?.Remove(patrolGuid);
            }
        }

        if (zoneId == 1163)
        {
            // Round 9: Holdout: Jericho is a wave-survival around a Melding repulsor, not a boss fight.
            var holdoutGuid = _shard.GetNextGuid((byte)Controller.Encounter);
            _shard.Encounters[holdoutGuid] = new HoldoutEncounter(_shard, holdoutGuid, titan.ArenaCenter);
            _instanceBossGuids[zoneId] = holdoutGuid;
            return;
        }

        var config = TitanBossEncounter.GetDefaultConfig(titan.Type);
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var encounter = new TitanBossEncounter(_shard, guid, [], titan.ArenaCenter, config);
        Add(guid, encounter);
        _instanceBossGuids[zoneId] = guid;

        _shard.Logger.Information(
            "EncounterManager: auto-spawned instance boss {BossName} (guid {Guid:x8}) for zone {ZoneId} at {ArenaCenter}",
            config.BossName, guid, zoneId, titan.ArenaCenter);

        if (_dungeonPatrolPoints.TryGetValue(zoneId, out var patrolPoints) && _shard.EntityMan != null)
        {
            var patrolGuids = new List<ulong>(patrolPoints.Length);
            _instancePatrolGuids[zoneId] = patrolGuids;
            foreach (var point in patrolPoints)
            {
                var minionId = config.MinionMonsterIds.Length > 0 ? config.MinionMonsterIds[0] : 1196u;
                var enemy = _shard.EntityMan.SpawnCharacter(minionId, point);
                if (enemy != null)
                {
                    patrolGuids.Add(enemy.EntityId);
                }

                if (enemy != null && _shard.AI != null)
                {
                    _shard.AI.IssueOrder(enemy.EntityId, new DefendPointOrder(point, 20f));
                }
            }
        }
    }

    public DynamicAmbushEncounter SpawnChosenDropPod(Vector3 position, HashSet<INetworkPlayer> participants = null)
    {
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var config = new DynamicAmbushConfig
        {
            Type = DynamicAmbushType.ChosenDropPod,
            Name = "Chosen Drop Pod Incursion",
            MonsterTypeIds = [1196, 1196, 543, 484],
            RewardXp = 2000,
            RewardCrystite = 750,
            LifetimeSeconds = 300
        };
        var encounter = new DynamicAmbushEncounter(_shard, guid, participants, position, config);
        Add(guid, encounter);
        return encounter;
    }

    public DynamicAmbushEncounter SpawnBanditAmbush(Vector3 position, HashSet<INetworkPlayer> participants = null)
    {
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var config = new DynamicAmbushConfig
        {
            Type = DynamicAmbushType.BanditAmbush,
            Name = "Bandit Ambush Patrol",
            MonsterTypeIds = [1304, 1304, 2407, 2407],
            RewardXp = 1500,
            RewardCrystite = 500,
            LifetimeSeconds = 300
        };
        var encounter = new DynamicAmbushEncounter(_shard, guid, participants, position, config);
        Add(guid, encounter);
        return encounter;
    }

    public CrashedLgv SpawnCrashedLgv(Vector3 position, HashSet<INetworkPlayer>? participants = null)
    {
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var encounter = new CrashedLgv(_shard, guid, participants, position);
        Add(guid, encounter);
        return encounter;
    }

    public CrashedThumper SpawnCrashedThumper(Vector3 position, HashSet<INetworkPlayer>? participants = null)
    {
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var encounter = new CrashedThumper(_shard, guid, participants, position);
        Add(guid, encounter);
        return encounter;
    }

    public MeldingTornado SpawnMeldingTornado(Vector3 position, HashSet<INetworkPlayer>? participants = null)
    {
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var encounter = new MeldingTornado(_shard, guid, participants, position);
        Add(guid, encounter);
        return encounter;
    }

    /// <summary>
    /// PIN RECONSTRUCTION (Safe Zones): protects town hubs (Copacabana, Sunken Harbor, Trans-Hub,
    /// Thump Dump, Dredge, FOB Sagan) from dynamic enemy ambushes (drop pods and bandit raids).
    /// </summary>
    public static bool IsInSafeZone(uint zoneId, Vector3 position)
    {
        if (zoneId == 448) // New Eden
        {
            // Copacabana Hub: center (-360, -400), radius ~280m (covers lower plaza, ramps, garage, clinic, gates)
            var copaCenter = new Vector2(-360f, -400f);
            if (Vector2.DistanceSquared(new Vector2(position.X, position.Y), copaCenter) <= 280f * 280f)
            {
                return true;
            }

            // Sunken Harbor Hub
            var sunkenCenter = new Vector2(-1250f, -500f);
            if (Vector2.DistanceSquared(new Vector2(position.X, position.Y), sunkenCenter) <= 220f * 220f)
            {
                return true;
            }

            // Trans-Hub / Watchtower
            var transCenter = new Vector2(176f, 250f);
            if (Vector2.DistanceSquared(new Vector2(position.X, position.Y), transCenter) <= 180f * 180f)
            {
                return true;
            }

            // Thump Dump
            var thumpDumpCenter = new Vector2(-250f, -950f);
            if (Vector2.DistanceSquared(new Vector2(position.X, position.Y), thumpDumpCenter) <= 200f * 200f)
            {
                return true;
            }
        }
        else if (zoneId == 1030) // Sertao
        {
            // Dredge Hub
            var dredgeCenter = new Vector2(-1020f, -500f);
            if (Vector2.DistanceSquared(new Vector2(position.X, position.Y), dredgeCenter) <= 250f * 250f)
            {
                return true;
            }

            // FOB Sagan
            var saganCenter = new Vector2(650f, 1060f);
            if (Vector2.DistanceSquared(new Vector2(position.X, position.Y), saganCenter) <= 200f * 200f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// PIN RELEASE GATE (2026-09-28): production scheduler for the crashed LGV, crashed thumper and Melding
    /// tornado world events. Before this, <see cref="SpawnCrashedLgv"/>, <see cref="SpawnCrashedThumper"/> and
    /// <see cref="SpawnMeldingTornado"/> had no caller outside tests and GM commands, so these events never
    /// appeared in the open world. Same zone restriction and safe-zone rule as the ambush director. Interval
    /// (5 min), concurrency (1) and 80-150 m placement are reconstruction values, not a retail oracle; the
    /// event kinds come from Red 5's Steam achievements (see research/testing/DYNAMIC_EVENT_GUARD_20260927.md).
    /// </summary>
    public IEncounter TryScheduleWorldEvent(int? forcedKind = null)
    {
        if (_shard.ZoneId is not (448 or 1030 or 162))
        {
            return null;
        }

        if (_shard.Clients == null || _shard.Clients.Count == 0)
        {
            return null;
        }

        var active = _shard.Encounters.Values.Where(IsWorldEvent).ToList();
        if (active.Count >= MaxConcurrentWorldEvents)
        {
            return null;
        }

        var occupied = active.Select(WorldEventPosition).ToList();

        // Round 7: anchors are the players (events near someone) and the zone's outposts (events in other areas).
        var anchors = new List<(Vector3 Position, float MinOffset, float MaxOffset)>();
        foreach (var p in _shard.Clients.Values)
        {
            if (p?.CharacterEntity != null && !IsInSafeZone(_shard.ZoneId, p.CharacterEntity.Position))
            {
                anchors.Add((p.CharacterEntity.Position, 80f, 150f));
            }
        }

        if (anchors.Count == 0)
        {
            return null;
        }

        if (_shard.Outposts != null && _shard.Outposts.TryGetValue(_shard.ZoneId, out var outposts) && outposts != null)
        {
            foreach (var outpost in outposts.Values)
            {
                if (outpost != null)
                {
                    anchors.Add((outpost.Position, 100f, 250f));
                }
            }
        }

        foreach (var anchor in anchors.OrderBy(_ => _rng.Next()).ToList())
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var angle = _rng.NextDouble() * Math.PI * 2;
            var distance = anchor.MinOffset + ((float)_rng.NextDouble() * (anchor.MaxOffset - anchor.MinOffset));
            var position = anchor.Position + new Vector3((float)Math.Cos(angle) * distance, (float)Math.Sin(angle) * distance, 0f);
            if (IsInSafeZone(_shard.ZoneId, position) || occupied.Any(o => Vector2.Distance(new Vector2(o.X, o.Y), new Vector2(position.X, position.Y)) < MinWorldEventSpacing))
            {
                continue;
            }

            var ground = _shard.Physics?.GetGroundHeight(position);
            if (ground.HasValue)
            {
                position.Z = ground.Value + 0.5f;
            }

            var participants = _shard.Clients.Values
                .Where(p => p?.CharacterEntity != null && Vector3.Distance(p.CharacterEntity.Position, position) <= 200f)
                .ToHashSet();
            int kind = forcedKind ?? _rng.Next(3);
            IEncounter encounter = kind switch
            {
                0 => SpawnCrashedLgv(position, participants),
                1 => SpawnCrashedThumper(position, participants),
                _ => SpawnMeldingTornado(position, participants),
            };
            _shard.Logger?.Information("EncounterManager: scheduled world event {Kind} at {Position} in zone {ZoneId} ({Active}/{Max} active)", encounter.GetType().Name, position, _shard.ZoneId, active.Count + 1, MaxConcurrentWorldEvents);
            return encounter;
        }

        return null;
    }

    public static bool IsWorldEvent(IEncounter encounter) => encounter is CrashedLgv or CrashedThumper or MeldingTornado;

    private static Vector3 WorldEventPosition(IEncounter encounter) => encounter switch
    {
        CrashedLgv lgv => lgv.WreckPosition,
        CrashedThumper thumper => thumper.ThumperPosition,
        MeldingTornado tornado => tornado.TornadoCenter,
        _ => Vector3.Zero,
    };

    public DynamicAmbushEncounter TryScheduleDynamicEncounter()
    {
        // The ambient director has catalogs only for these open-world zones. An instance
        // activation must not inherit the outdoor ambush scheduler from the shared shard.
        if (_shard.ZoneId is not (448 or 1030 or 162))
        {
            return null;
        }

        if (_shard.Clients == null || _shard.Clients.Count == 0)
        {
            return null;
        }

        int activeCount = _shard.Encounters.Values.Count(e => e is DynamicAmbushEncounter);
        if (activeCount >= MaxConcurrentDynamicEncounters)
        {
            return null;
        }

        var eligiblePlayers = _shard.Clients.Values
            .Where(p => p?.CharacterEntity != null && !IsInSafeZone(_shard.ZoneId, p.CharacterEntity.Position))
            .ToList();
        if (eligiblePlayers.Count == 0)
        {
            return null;
        }

        var candidatePlayer = eligiblePlayers[_rng.Next(eligiblePlayers.Count)];

        var angle = _rng.NextDouble() * Math.PI * 2;
        var distance = 40.0f + (float)_rng.NextDouble() * 20.0f;
        var spawnPos = candidatePlayer.CharacterEntity.Position + new Vector3(
            (float)Math.Cos(angle) * distance,
            (float)Math.Sin(angle) * distance,
            0f);

        if (IsInSafeZone(_shard.ZoneId, spawnPos))
        {
            return null;
        }

        var ground = _shard.Physics?.GetGroundHeight(spawnPos);
        if (ground.HasValue)
        {
            spawnPos.Z = ground.Value + 0.5f;
        }

        // Round 9: any of the retail open-world encounter kinds the bounties name.
        var season = Encounters.AmbientEncounterCatalog.All.Where(c => !c.Seasonal || Systems.Missions.BountyBoard.IsLunarNewYear(DateTime.UtcNow)).ToArray();
        var config = season[_rng.Next(season.Length)];
        var participants = new HashSet<INetworkPlayer> { candidatePlayer };
        var guid = _shard.GetNextGuid((byte)Controller.Encounter);
        var encounter = new DynamicAmbushEncounter(_shard, guid, participants, spawnPos, config);
        Add(guid, encounter);
        return encounter;
    }

    public void SetRemainingLifetime(ICanTimeout encounter, uint timeMs)
    {
        var tracker = _lifetimeByEncounter.TryGetValue(encounter.EntityId, out var value) ? value : new Lifetime();

        tracker.ExpireAt = _shard.CurrentTimeLong + timeMs;
        _lifetimeByEncounter[encounter.EntityId] = tracker;
    }

    public void StartUpdatingEncounter(IEncounter encounter)
    {
        _encountersToUpdate.Add(encounter);
    }

    public void StopUpdatingEncounter(IEncounter encounter)
    {
        _encountersToUpdate.Remove(encounter);
    }

    public void AddCheckingOfProximity(BaseEntity entity, IProximityHandler encounter)
    {
        _entitiesToCheckProximity.Add(entity, encounter);
    }

    // Release gate 2026-09-28 (multi-shard): players that left this shard (zone transfer or disconnect).
    // Queued because DetachPlayer/MigrateOut run on the network thread while encounters live on the shard tick.
    private readonly ConcurrentQueue<INetworkPlayer> _departedPlayers = new();

    /// <summary>Queues cleanup of <paramref name="player"/>'s encounter participation; applied on the next tick.</summary>
    public void OnPlayerLeft(INetworkPlayer player)
    {
        if (player != null)
        {
            _departedPlayers.Enqueue(player);
        }
    }

    /// <summary>
    /// Drops departed players from every encounter they took part in (so rewards and HUD updates stop targeting a
    /// player that is now in another shard) and abandons a player thumper nobody is left to defend.
    /// </summary>
    public int ProcessDepartures()
    {
        int abandoned = 0;
        while (_departedPlayers.TryDequeue(out var player))
        {
            if (_shard.Clients.Values.Contains(player))
            {
                continue; // came back before the tick (e.g. transfer into the same shard)
            }

            foreach (var encounter in _shard.Encounters.Values.ToList())
            {
                if (encounter?.Participants == null || !encounter.Participants.Remove(player))
                {
                    continue;
                }

                if (_hudRecipients.TryGetValue(encounter.EntityId, out var recipients))
                {
                    recipients.Remove(player);
                }

                if (encounter is DynamicAmbushEncounter arcEncounter && arcEncounter.Config.ArcId != 0)
                {
                    Missions.ArcJobService.OnJobFailed(player.CharacterId, arcEncounter.Config.ArcId, encounter.EntityId);
                    if (!encounter.Participants.Any(p => p != null && _shard.Clients.Values.Contains(p)))
                    {
                        encounter.OnFailure();
                        abandoned++;
                    }

                    continue;
                }

                if (encounter is Thumper && !encounter.Participants.Any(p => p != null && _shard.Clients.Values.Contains(p)))
                {
                    encounter.OnFailure();
                    abandoned++;
                }
            }
        }

        return abandoned;
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        ProcessDepartures();

        if (!_hasSpawnedZoneEncounters && currentTime != 0)
        {
            _hasSpawnedZoneEncounters = true;

            if (_shard.Settings.LoadZoneEntities)
            {
                SpawnZoneEncounters(_shard.ZoneId);
                SpawnInstanceBossIfNeeded(_shard.ZoneId);
            }
        }

        if (currentTime > _lastUpdateFlush + _updateFlushIntervalMs)
        {
            _lastUpdateFlush = currentTime;

            foreach (var encounter in _encountersToUpdate.ToList())
            {
                try
                {
                    encounter.OnUpdate(currentTime);
                }
                catch (Exception ex)
                {
                    _shard.Logger.Error(ex, "Error updating encounter {EncounterId}", encounter.EntityId);
                }
            }

            foreach (var encounter in _shard.Encounters.Values.ToList())
            {
                if (encounter.View != null)
                {
                    SyncEncounterHud(encounter);
                }
            }

            foreach (var (entity, encounter) in _entitiesToCheckProximity.ToList())
            {
                if (entity == null || encounter == null || entity.Encounter == null)
                {
                    continue;
                }

                foreach (var p in encounter.Participants)
                {
                    if (p?.CharacterEntity == null)
                    {
                        continue;
                    }

                    if (!_shard.EntityMan.HasScopedInEntity(entity.EntityId, p))
                    {
                        continue;
                    }

                    if (Vector3.Distance(entity.Position, p.CharacterEntity.Position) < entity.Encounter.ProximityDistance)
                    {
                        encounter.OnProximity(entity, p);
                    }
                }
            }
        }

        if (currentTime > _lastLifetimeCheck + _lifetimeCheckIntervalMs)
        {
            _lastLifetimeCheck = currentTime;

            foreach ((ulong entityId, Lifetime tracker) in _lifetimeByEncounter.ToList())
            {
                if (currentTime > tracker.ExpireAt)
                {
                    _lifetimeByEncounter.TryRemove(entityId, out _);
                    if (_shard.Encounters.TryGetValue(entityId, out var e) && e is ICanTimeout encounter)
                    {
                        encounter.OnTimeOut();
                    }
                }
            }
        }

        if (currentTime > _lastDynamicEncounterSchedule + _dynamicEncounterScheduleIntervalMs)
        {
            _lastDynamicEncounterSchedule = currentTime;
            TryScheduleDynamicEncounter();
        }

        if (currentTime > _lastWorldEventSchedule + _worldEventScheduleIntervalMs)
        {
            _lastWorldEventSchedule = currentTime;
            TryScheduleWorldEvent();
            TryScheduleWorldEvent(); // round 7: a second event in another area
        }
    }

    public void Add(ulong guid, IEncounter encounter)
    {
        _shard.Encounters.Add(guid, encounter);
        SyncEncounterHud(encounter);
    }

    // Release gate 2026-09-28 (BUG-0083 follow-up): players that already received the encounter HUD scope-in.
    private readonly Dictionary<ulong, HashSet<INetworkPlayer>> _hudRecipients = [];

    /// <summary>
    /// Keeps each participant's encounter HUD (boss health bar, timers) current: pending view changes go to players
    /// that already have the HUD (EncounterUIUpdate - previously never sent: FlushChanges had no caller), and a player
    /// who joined after creation gets a full-state EncounterUIScopeIn (previously only participants present at Add()
    /// ever saw the HUD, i.e. nobody for an instance boss spawned before the party arrived).
    /// </summary>
    public void SyncEncounterHud(IEncounter encounter)
    {
        if (encounter?.View == null)
        {
            return;
        }

        if (!_hudRecipients.TryGetValue(encounter.EntityId, out var recipients))
        {
            recipients = [];
            _hudRecipients[encounter.EntityId] = recipients;
        }

        var current = encounter.Participants.Where(p => p?.CharacterEntity != null).ToList();
        recipients.RemoveWhere(r => !current.Contains(r));

        if (recipients.Count > 0 && encounter.View.GetPackedChangesSize() > 0)
        {
            FlushChanges(encounter, recipients);
        }

        var late = current.Where(p => !recipients.Contains(p)).ToList();
        if (late.Count == 0)
        {
            return;
        }

        MarkAllHudFieldsChanged(encounter.View);
        ScopeIn(encounter, late);
        foreach (var p in late)
        {
            recipients.Add(p);
        }
    }

    /// <summary>Re-assigns every generated shadow-field property so the next PackChanges carries the full state.</summary>
    public static void MarkAllHudFieldsChanged(Aero.Gen.IAeroEncounter view)
    {
        foreach (var prop in view.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (prop.Name.EndsWith("Prop", StringComparison.Ordinal) && prop.CanRead && prop.CanWrite && prop.GetIndexParameters().Length == 0)
            {
                prop.SetValue(view, prop.GetValue(view));
            }
        }
    }

    public void Remove(IEncounter encounter)
    {
        if (encounter == null)
        {
            return;
        }

        Remove(encounter.EntityId);
    }

    public void Remove(ulong guid)
    {
        if (_shard.Encounters.TryGetValue(guid, out IEncounter encounter))
        {
            StopUpdatingEncounter(encounter);
            _lifetimeByEncounter.TryRemove(guid, out _);

            if (encounter is IProximityHandler proximityHandler)
            {
                var keysToRemove = _entitiesToCheckProximity.Where(kvp => ReferenceEquals(kvp.Value, proximityHandler)).Select(kvp => kvp.Key).ToList();
                foreach (var key in keysToRemove)
                {
                    _entitiesToCheckProximity.Remove(key);
                }
            }

            ScopeOut(encounter);
            _hudRecipients.Remove(guid);
            _shard.Encounters.Remove(guid);
            if (encounter is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    private void ScopeIn(IEncounter encounter, IEnumerable<INetworkPlayer> recipients)
    {
        if (encounter.View == null || encounter.View.GetPackedChangesSize() == 0)
        {
            return;
        }

        var size = encounter.View.GetPackedChangesSize();
        var serializedData = new Memory<byte>(new byte[size]);
        encounter.View.PackChanges(serializedData.Span);

        var msg = new EncounterUIScopeIn(size)
                  {
                      EncounterId = encounter.AeroEntityId,
                      Header = encounter.View.GetHeader(),
                      SinCard = [],
                      SchemaVersion = 2,
                      ShadowFieldValues = serializedData.ToArray()
                  };

        foreach (var player in recipients)
        {
            if (player?.CharacterEntity != null &&
                player.NetChannels != null &&
                player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
            {
                channel.SendMessage(msg, player.CharacterEntity.EntityId);
            }
        }
    }

    private void FlushChanges(IEncounter encounter, IEnumerable<INetworkPlayer> recipients)
    {
        if (encounter.View == null || encounter.View.GetPackedChangesSize() == 0)
        {
            return;
        }

        var size = encounter.View.GetPackedChangesSize();
        var serializedData = new Memory<byte>(new byte[size]);
        encounter.View.PackChanges(serializedData.Span);

        var msg = new EncounterUIUpdate(size)
                  {
                      EncounterId = encounter.AeroEntityId,
                      ShadowFieldValues = serializedData.ToArray(),
                      BlobData = [],
                  };

        foreach (var player in recipients)
        {
            if (player?.CharacterEntity != null &&
                player.NetChannels != null &&
                player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
            {
                channel.SendMessage(msg, player.CharacterEntity.EntityId);
            }
        }
    }

    private void ScopeOut(IEncounter encounter)
    {
        if (encounter.View == null)
        {
            return;
        }

        var msg = new EncounterUIScopeOut() { EncounterId = encounter.AeroEntityId };
        foreach (var player in encounter.Participants)
        {
            if (player?.CharacterEntity != null &&
                player.NetChannels != null &&
                player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
            {
                channel.SendMessage(msg, player.CharacterEntity.EntityId);
            }
        }
    }

    private class Lifetime
    {
        public ulong ExpireAt;
    }
}
