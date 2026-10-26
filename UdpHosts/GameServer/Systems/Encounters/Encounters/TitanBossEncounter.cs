#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using AeroMessages.GSS.Generic.Event.EncounterView;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.Systems.CharacterLifecycle;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.Encounters.Encounters;

public enum TitanType
{
    Baneclaw,
    Kanaloa,
    Miru,
    Necronus,
    BlackwaterCore,
    HighTide,
    ShadowOperative,    // M01 (Zone 1100)
    SiegeWalker,        // M02 (Zone 1104)
    AmbushCommander,    // M03 (Zone 1003)
    AerodroneSquadron,  // M04 (Zone 1102)
    BarrierInquisitor,  // M05 (Zone 1117)
    SiegeBattery,       // M06 (Zone 1113)
    TankenWarlord,      // M07 (Zone 1101)
    ThrasherBehemoth,   // M08 (Zone 1134)
    ExtractionCarrier,  // M09 (Zone 1099)
    BanditChief,        // M10 (Zone 1106)
    ChosenHarbinger,    // M11 (Zone 1114)
    PrisonWarden,       // M12 (Zone 1155)
    SpeedsterSquad,     // M13 (Zone 1154)
    CryoMech,           // M14 (Zone 1008)
    Agrievan,           // M15 (Zone 803)
    Colossus,           // M16 (Zone 864)
    AliyanTarantus,     // M17 (Zone 1151)
    OphanimOverseer,    // M18 (Zone 1007)
    GateKeeper,         // M19 (Zone 1171)
    CoreTitan,          // M22 (Zone 1181)
    StrikeCommander,    // OP03 (Zone 1089)
    Siegemaster,        // Holdout Jericho (Zone 1163)
}

public enum TitanPhase
{
    Intro,
    CombatPhase1,           // 100% -> 75% HP
    ShieldedMinionPhase2,   // 75% HP: Invulnerability Shield, Arena Hazard, Minion Swarm
    CombatPhase3,           // 75% -> 25% HP: Shield broken, frenzied assault
    EnragePhase4,           // 25% -> 0% HP: Enrage burn phase, arena wide hazard pulses
    Victory,
    Failed
}

public record TitanEncounterConfig
{
    public TitanType Type { get; init; } = TitanType.Baneclaw;
    public string BossName { get; init; } = "Baneclaw";
    public uint BossMonsterId { get; init; } = 599; // Baneclaw SDB 150615
    /// <summary>Optional second boss used by encounters whose retail script has a boss duo.</summary>
    public uint SecondaryBossMonsterId { get; init; }
    public int MaxHealth { get; init; } = 100_000;
    public uint[] MinionMonsterIds { get; init; } = [1184, 528, 2342]; // Crystite Aranha, Toxic Aranha, Melded Aranha
    public int MinionCount { get; init; } = 6;
    public string HazardName { get; init; } = "Toxic Melding Spores";
    public int HazardDamage { get; init; } = 75;

    /// <summary>Round 24c (BUG-0134): scale on the boss's own damage (1 = SDB damage unchanged).</summary>
    public float BossDamageScale { get; init; } = 1f;
    public ulong HazardIntervalMs { get; init; } = 2000;
    public uint RewardXp { get; init; } = 2000;
    public uint RewardCrystite { get; init; } = 1500;
    public uint RewardAmp { get; init; } = 25;
    public uint[] LootTableIds { get; init; } = [5314, 5431];
    public float ArenaRadius { get; init; } = 100f;
}

public class TitanBossEncounter : BaseEncounter, IDisposable
{
    private static readonly ILogger Logger = Log.ForContext<TitanBossEncounter>();
    private readonly HudTimerView _view = new();

    public override IAeroEncounter View => _view;
    public TitanEncounterConfig Config { get; }
    public TitanPhase CurrentPhase { get; private set; } = TitanPhase.Intro;
    public CharacterEntity? BossEntity { get; private set; }
    public CharacterEntity? SecondaryBossEntity { get; private set; }
    public Vector3 ArenaCenter { get; }
    public List<ulong> MinionEntityIds { get; } = [];

    private ulong _nextHazardTickAt;
    private ulong _phaseStartedAt;
    private bool _hasAnnouncedEnrage;
    private readonly HashSet<ulong> _defeatedBossEntityIds = [];
    private readonly IDisposable? _deathSubscription;
    private int _terminalState;
    private bool _disposed;

    public bool HasVerifiedVictory => !_disposed && _terminalState == 1 && AllBossesDefeated();

    public bool IsEligibleParticipant(INetworkPlayer player) =>
        player?.CharacterEntity != null && Participants.Contains(player) &&
        ReferenceEquals(player.CharacterEntity.Shard, Shard) &&
        player.CurrentZone?.ID == Shard.ZoneId && Shard.Clients.Values.Contains(player);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _deathSubscription?.Dispose();
    }

    public TitanBossEncounter(IShard shard, ulong entityId, HashSet<INetworkPlayer> participants, Vector3 arenaCenter, TitanEncounterConfig? config = null)
        : base(shard, entityId, participants)
    {
        ArenaCenter = arenaCenter;
        Config = config ?? GetDefaultConfig(TitanType.Baneclaw);

        SpawnBoss();
        TransitionToPhase(TitanPhase.CombatPhase1);
        Shard.EncounterMan?.StartUpdatingEncounter(this);
        _deathSubscription = Shard.EventBus?.Subscribe<CharacterDiedEvent>(OnCharacterDied);
    }

    public static TitanEncounterConfig GetDefaultConfig(TitanType type) => type switch
    {
        TitanType.Baneclaw => new TitanEncounterConfig
        {
            Type = TitanType.Baneclaw,
            BossName = "Baneclaw",
            BossMonsterId = 599,
            MaxHealth = 100_000,
            MinionMonsterIds = [1184, 528, 2342],
            MinionCount = 6,
            HazardName = "Toxic Melding Spores",
            HazardDamage = 75,
            LootTableIds = [5314, 5431],
            RewardXp = 2000,
            RewardCrystite = 1500,
            RewardAmp = 25,
            ArenaRadius = 120f
        },
        TitanType.Kanaloa => new TitanEncounterConfig
        {
            Type = TitanType.Kanaloa,
            BossName = "Kanaloa the Destroyer",
            BossMonsterId = 2342,
            MaxHealth = 120_000,
            MinionMonsterIds = [506, 1198],
            MinionCount = 8,
            HazardName = "Molten Magma Surge",
            HazardDamage = 90,
            LootTableIds = [6128, 6129],
            RewardXp = 2500,
            RewardCrystite = 2000,
            RewardAmp = 35,
            ArenaRadius = 100f
        },
        TitanType.Miru => new TitanEncounterConfig
        {
            Type = TitanType.Miru,
            BossName = "Rashnu the Adjudicator",
            BossMonsterId = 2159,
            MaxHealth = 150_000,
            MinionMonsterIds = [1196, 2104],
            MinionCount = 10,
            HazardName = "Volcanic Ash Fall",
            HazardDamage = 110,
            LootTableIds = [6648, 6649],
            RewardXp = 3000,
            RewardCrystite = 2500,
            RewardAmp = 50,
            ArenaRadius = 130f
        },
        TitanType.Necronus => new TitanEncounterConfig
        {
            Type = TitanType.Necronus,
            BossName = "Necronus the Melded Titan",
            BossMonsterId = 22,
            MaxHealth = 140_000,
            MinionMonsterIds = [910, 2136],
            MinionCount = 8,
            HazardName = "Encroaching Melding Gas",
            HazardDamage = 85,
            LootTableIds = [6128, 6648],
            RewardXp = 3500,
            RewardCrystite = 2500,
            RewardAmp = 40,
            ArenaRadius = 110f
        },
        TitanType.BlackwaterCore => new TitanEncounterConfig
        {
            Type = TitanType.BlackwaterCore,
            BossName = "Necronus",
            BossMonsterId = 22, // Round 9: SDB monster 22; achievement 509 "Defeat the Necronus in Razor's Edge"
            MaxHealth = 110_000,
            MinionMonsterIds = [910, 2136, 1184],
            MinionCount = 6,
            HazardName = "Toxic Blight Spores",
            HazardDamage = 70,
            LootTableIds = [5314, 6128],
            RewardXp = 3000,
            RewardCrystite = 2000,
            RewardAmp = 30,
            ArenaRadius = 100f
        },
        TitanType.HighTide => new TitanEncounterConfig
        {
            Type = TitanType.HighTide,
            BossName = "Reaper Chief Malakor",
            BossMonsterId = 1523,
            MaxHealth = 115_000,
            MinionMonsterIds = [1514, 1515],
            MinionCount = 8,
            HazardName = "Submerged Tidal Surge",
            HazardDamage = 80,
            LootTableIds = [6648, 6649],
            RewardXp = 3200,
            RewardCrystite = 2200,
            RewardAmp = 35,
            ArenaRadius = 120f
        },
        TitanType.ShadowOperative => new TitanEncounterConfig
        {
            Type = TitanType.ShadowOperative,
            BossName = "Chosen Shadow Operative",
            BossMonsterId = 1196,
            MaxHealth = 25_000,
            MinionMonsterIds = [1184, 528],
            MinionCount = 4,
            HazardName = "Shadow Distortion Field",
            HazardDamage = 25,
            RewardXp = 2000,
            RewardCrystite = 500,
            RewardAmp = 10,
            ArenaRadius = 80f
        },
        TitanType.SiegeWalker => new TitanEncounterConfig
        {
            Type = TitanType.SiegeWalker,
            BossName = "Chosen Siege Walker",
            BossMonsterId = 543,
            MaxHealth = 30_000,
            MinionMonsterIds = [1196, 484],
            MinionCount = 4,
            HazardName = "Siege Bombardment",
            HazardDamage = 30,
            RewardXp = 2200,
            RewardCrystite = 600,
            RewardAmp = 10,
            ArenaRadius = 90f
        },
        TitanType.AmbushCommander => new TitanEncounterConfig
        {
            Type = TitanType.AmbushCommander,
            BossName = "Chosen Ambush Commander",
            BossMonsterId = 2104,
            MaxHealth = 35_000,
            MinionMonsterIds = [1196, 543],
            MinionCount = 4,
            HazardName = "Dropship Mortar Barrage",
            HazardDamage = 35,
            RewardXp = 2500,
            RewardCrystite = 700,
            RewardAmp = 12,
            ArenaRadius = 90f
        },
        TitanType.AerodroneSquadron => new TitanEncounterConfig
        {
            Type = TitanType.AerodroneSquadron,
            BossName = "Chosen Aerodrone Leader",
            BossMonsterId = 1196,
            MaxHealth = 40_000,
            MinionMonsterIds = [484, 1184],
            MinionCount = 5,
            HazardName = "Razorwind Strafing Fire",
            HazardDamage = 40,
            RewardXp = 2800,
            RewardCrystite = 800,
            RewardAmp = 15,
            ArenaRadius = 90f
        },
        TitanType.BarrierInquisitor => new TitanEncounterConfig
        {
            Type = TitanType.BarrierInquisitor,
            BossName = "Melding Barrier Inquisitor",
            BossMonsterId = 2104,
            MaxHealth = 45_000,
            MinionMonsterIds = [910, 2136],
            MinionCount = 5,
            HazardName = "Barrier Melding Flux",
            HazardDamage = 45,
            RewardXp = 3000,
            RewardCrystite = 900,
            RewardAmp = 15,
            ArenaRadius = 90f
        },
        TitanType.SiegeBattery => new TitanEncounterConfig
        {
            Type = TitanType.SiegeBattery,
            BossName = "Chosen Siege Battery Commander",
            BossMonsterId = 543,
            MaxHealth = 50_000,
            MinionMonsterIds = [1196, 484],
            MinionCount = 5,
            HazardName = "Heavy Artillery Crossfire",
            HazardDamage = 50,
            RewardXp = 3200,
            RewardCrystite = 1000,
            RewardAmp = 18,
            ArenaRadius = 80f
        },
        TitanType.TankenWarlord => new TitanEncounterConfig
        {
            Type = TitanType.TankenWarlord,
            BossName = "Tanken Warlord",
            BossMonsterId = 1304,
            MaxHealth = 55_000,
            MinionMonsterIds = [2407, 1304],
            MinionCount = 6,
            HazardName = "Bandit Chemical Grenades",
            HazardDamage = 50,
            RewardXp = 3500,
            RewardCrystite = 1100,
            RewardAmp = 20,
            ArenaRadius = 80f
        },
        TitanType.ThrasherBehemoth => new TitanEncounterConfig
        {
            Type = TitanType.ThrasherBehemoth,
            BossName = "Mutated Thrasher Behemoth",
            BossMonsterId = 2342,
            MaxHealth = 60_000,
            MinionMonsterIds = [1184, 528],
            MinionCount = 6,
            HazardName = "Toxic Slime Puddles",
            HazardDamage = 55,
            RewardXp = 3800,
            RewardCrystite = 1200,
            RewardAmp = 20,
            ArenaRadius = 80f
        },
        TitanType.ExtractionCarrier => new TitanEncounterConfig
        {
            Type = TitanType.ExtractionCarrier,
            BossName = "Executioner", // Round 22l: mission 836 row 11 "Defeat The Executioner" (was Pterothan 2104)
            BossMonsterId = 2332,
            MaxHealth = 65_000,
            MinionMonsterIds = [1196, 543],
            MinionCount = 6,
            HazardName = "Chosen Tractor Beam Field",
            HazardDamage = 60,
            RewardXp = 4000,
            RewardCrystite = 1300,
            RewardAmp = 22,
            ArenaRadius = 90f
        },
        TitanType.BanditChief => new TitanEncounterConfig
        {
            Type = TitanType.BanditChief,
            BossName = "Bandit Chief & Mech",
            BossMonsterId = 1304,
            MaxHealth = 70_000,
            MinionMonsterIds = [2407, 1304],
            MinionCount = 6,
            HazardName = "Overclocked Flamethrower Jets",
            HazardDamage = 60,
            RewardXp = 4200,
            RewardCrystite = 1400,
            RewardAmp = 22,
            ArenaRadius = 90f
        },
        TitanType.ChosenHarbinger => new TitanEncounterConfig
        {
            Type = TitanType.ChosenHarbinger,
            BossName = "Ogrix", // Round 22l: mission 838 row 20 "Defeat Ogrix" (was Rashnu 2159)
            BossMonsterId = 2272,
            MaxHealth = 75_000,
            MinionMonsterIds = [1196, 2104],
            MinionCount = 6,
            HazardName = "Harbinger Disruption Field",
            HazardDamage = 65,
            RewardXp = 4500,
            RewardCrystite = 1500,
            RewardAmp = 25,
            ArenaRadius = 80f
        },
        TitanType.PrisonWarden => new TitanEncounterConfig
        {
            Type = TitanType.PrisonWarden,
            BossName = "Chosen Prison Warden",
            BossMonsterId = 543,
            MaxHealth = 80_000,
            MinionMonsterIds = [1196, 484],
            MinionCount = 6,
            HazardName = "Prison Lockdown Lasers",
            HazardDamage = 70,
            RewardXp = 4800,
            RewardCrystite = 1600,
            RewardAmp = 25,
            ArenaRadius = 90f
        },
        TitanType.SpeedsterSquad => new TitanEncounterConfig
        {
            Type = TitanType.SpeedsterSquad,
            BossName = "Tanken Speedster Squad Captain",
            BossMonsterId = 1304,
            MaxHealth = 85_000,
            MinionMonsterIds = [2407, 1304],
            MinionCount = 6,
            HazardName = "Nitro Ignition Exhaust",
            HazardDamage = 70,
            RewardXp = 5000,
            RewardCrystite = 1700,
            RewardAmp = 28,
            ArenaRadius = 100f
        },
        TitanType.CryoMech => new TitanEncounterConfig
        {
            Type = TitanType.CryoMech,
            BossName = "Cryo-Mech Destroyer",
            BossMonsterId = 2159,
            MaxHealth = 90_000,
            MinionMonsterIds = [910, 2136],
            MinionCount = 7,
            HazardName = "Cryogenic Frostbite Zone",
            HazardDamage = 75,
            RewardXp = 5200,
            RewardCrystite = 1800,
            RewardAmp = 28,
            ArenaRadius = 90f
        },
        TitanType.Agrievan => new TitanEncounterConfig
        {
            Type = TitanType.Agrievan,
            BossName = "Agrievan",
            BossMonsterId = 2276, // Round 9: SDB monster 2276 Agrievan
            MaxHealth = 95_000,
            MinionMonsterIds = [1196, 2104],
            MinionCount = 7,
            HazardName = "Melded Core Rupture",
            HazardDamage = 75,
            RewardXp = 5500,
            RewardCrystite = 1900,
            RewardAmp = 30,
            ArenaRadius = 90f
        },
        TitanType.Colossus => new TitanEncounterConfig
        {
            Type = TitanType.Colossus,
            BossName = "Ancient Chosen Colossus",
            BossMonsterId = 22,
            MaxHealth = 100_000,
            MinionMonsterIds = [910, 2136],
            MinionCount = 7,
            HazardName = "Subterranean Tremor Pulses",
            HazardDamage = 80,
            // APPROXIMATION (BUG-0134): SDB monster 22 fires "Terrorclaw Spittle" every 5 s, whose effect 6958 deals 35% of the
            // victim's max health (+ dealer bonus): 3 hits killed a full-health frame long before a solo player could drain
            // the 100k boss. No retail number for this fight is available; scaled to ~9% of max health per hit.
            BossDamageScale = 0.25f,
            RewardXp = 5800,
            RewardCrystite = 2000,
            RewardAmp = 30,
            ArenaRadius = 100f
        },
        TitanType.AliyanTarantus => new TitanEncounterConfig
        {
            Type = TitanType.AliyanTarantus,
            BossName = "Aliyan & Tarantus Boss Duo",
            BossMonsterId = 2286, // SDB Aliyan
            SecondaryBossMonsterId = 2287, // SDB Tarantus
            MaxHealth = 105_000,
            MinionMonsterIds = [1184, 2342],
            MinionCount = 8,
            HazardName = "Aranha Venom Rain",
            HazardDamage = 80,
            RewardXp = 6000,
            RewardCrystite = 2100,
            RewardAmp = 32,
            ArenaRadius = 80f
        },
        TitanType.OphanimOverseer => new TitanEncounterConfig
        {
            Type = TitanType.OphanimOverseer,
            BossName = "Ophanim Overseer",
            BossMonsterId = 2159,
            MaxHealth = 110_000,
            MinionMonsterIds = [1196, 2104],
            MinionCount = 8,
            HazardName = "Ophanim Radiance Burn",
            HazardDamage = 85,
            RewardXp = 6200,
            RewardCrystite = 2200,
            RewardAmp = 32,
            ArenaRadius = 90f
        },
        TitanType.GateKeeper => new TitanEncounterConfig
        {
            Type = TitanType.GateKeeper,
            BossName = "Serkan",
            BossMonsterId = 1658, // Round 9: SDB monster 1658; Gatecrasher = Serkan's arcfolder
            MaxHealth = 115_000,
            MinionMonsterIds = [1196, 543],
            MinionCount = 8,
            HazardName = "Overcharged Arc Radiation",
            HazardDamage = 85,
            RewardXp = 6500,
            RewardCrystite = 2300,
            RewardAmp = 35,
            ArenaRadius = 90f
        },
        TitanType.CoreTitan => new TitanEncounterConfig
        {
            Type = TitanType.CoreTitan,
            BossName = "Septix",
            BossMonsterId = 3133, // Round 9: SDB monster 3133; achievements "Homecoming: Defeat Septix/Pyrexion"
            MaxHealth = 130_000,
            MinionMonsterIds = [910, 2136, 1184],
            MinionCount = 8,
            HazardName = "Cataclysmic Core Collapse",
            HazardDamage = 90,
            RewardXp = 7000,
            RewardCrystite = 2500,
            RewardAmp = 40,
            ArenaRadius = 100f
        },
        TitanType.StrikeCommander => new TitanEncounterConfig
        {
            Type = TitanType.StrikeCommander,
            BossName = "Warden Raul Moreno",
            BossMonsterId = 2927, // Round 9: SDB monster 2927; achievement 1017 "kill the warden"
            MaxHealth = 120_000,
            MinionMonsterIds = [1196, 543],
            MinionCount = 8,
            HazardName = "Orbital Incursion Strikes",
            HazardDamage = 85,
            RewardXp = 3500,
            RewardCrystite = 2000,
            RewardAmp = 30,
            ArenaRadius = 110f
        },
        TitanType.Siegemaster => new TitanEncounterConfig
        {
            Type = TitanType.Siegemaster,
            BossName = "Chosen Siegemaster",
            BossMonsterId = 543,
            MaxHealth = 125_000,
            MinionMonsterIds = [1196, 2104],
            MinionCount = 8,
            HazardName = "Jericho Siege Shelling",
            HazardDamage = 85,
            RewardXp = 3500,
            RewardCrystite = 2000,
            RewardAmp = 30,
            ArenaRadius = 110f
        },
        _ => new TitanEncounterConfig()
    };

    private void SpawnBoss()
    {
        var spawnPos = ArenaCenter;
        var ground = Shard.Physics?.GetGroundHeight(spawnPos);
        if (ground.HasValue)
        {
            spawnPos.Z = ground.Value + 0.5f;
        }

        BossEntity = Shard.EntityMan?.SpawnCharacter(Config.BossMonsterId, spawnPos);
        if (BossEntity != null)
        {
            BossEntity.SetMaxHealth(Config.MaxHealth, true);
            BossEntity.OutgoingDamageScale = Config.BossDamageScale;
            _view.health_hudProp = BossEntity.AeroEntityId;
            Logger.Information("TitanBossEncounter: Spawned {BossName} (ID {EntityId}) with {Health} HP at {Pos}",
                Config.BossName, BossEntity.EntityId, Config.MaxHealth, spawnPos);
        }
        else
        {
            Logger.Error("TitanBossEncounter: Failed to spawn boss monster {BossMonsterId}", Config.BossMonsterId);
        }

        if (Config.SecondaryBossMonsterId == 0)
        {
            return;
        }

        var secondaryPosition = spawnPos + new Vector3(12f, 0f, 0f);
        SecondaryBossEntity = Shard.EntityMan?.SpawnCharacter(Config.SecondaryBossMonsterId, secondaryPosition);
        if (SecondaryBossEntity != null)
        {
            SecondaryBossEntity.SetMaxHealth(Config.MaxHealth, true);
            Logger.Information("TitanBossEncounter: Spawned secondary boss {BossMonsterId} (ID {EntityId}) with {Health} HP at {Pos}",
                Config.SecondaryBossMonsterId, SecondaryBossEntity.EntityId, Config.MaxHealth, secondaryPosition);
        }
        else
        {
            Logger.Error("TitanBossEncounter: Failed to spawn secondary boss monster {BossMonsterId}", Config.SecondaryBossMonsterId);
        }
    }

    private void OnCharacterDied(CharacterDiedEvent evt)
    {
        if (!_disposed && _terminalState == 0 && evt.Target != null && ReferenceEquals(evt.Target.Shard, Shard) &&
            (ReferenceEquals(evt.Target, BossEntity) || ReferenceEquals(evt.Target, SecondaryBossEntity)))
        {
            // CharacterDiedEvent is authoritative even when the entity's vitals are
            // still visible to the encounter for the remainder of the tick.
            _defeatedBossEntityIds.Add(evt.Target.EntityId);
            if (!AllBossesDefeated())
            {
                return;
            }

            if (CurrentPhase != TitanPhase.Victory && CurrentPhase != TitanPhase.Failed)
            {
                OnSuccess();
            }
        }
    }

    private bool IsBossEntity(ulong entityId) =>
        BossEntity?.EntityId == entityId || SecondaryBossEntity?.EntityId == entityId;

    private bool AllBossesDefeated()
    {
        bool Defeated(CharacterEntity? boss) => boss != null &&
            (_defeatedBossEntityIds.Contains(boss.EntityId) ||
             (Shard.Entities.TryGetValue(boss.EntityId, out var current) && ReferenceEquals(current, boss) && boss.CurrentHealth <= 0));
        bool primaryDefeated = Defeated(BossEntity);
        bool secondaryDefeated = Config.SecondaryBossMonsterId == 0 || Defeated(SecondaryBossEntity);
        return primaryDefeated && secondaryDefeated;
    }

    private float HighestLivingBossHealthPct()
    {
        float highest = 0f;
        foreach (var boss in new[] { BossEntity, SecondaryBossEntity })
        {
            if (boss == null || boss.CurrentHealth <= 0 || !Shard.Entities.ContainsKey(boss.EntityId) || boss.MaxHealth.Value <= 0)
            {
                continue;
            }

            highest = MathF.Max(highest, (float)boss.CurrentHealth / boss.MaxHealth.Value);
        }

        return highest;
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (_disposed || _terminalState != 0)
        {
            return;
        }

        if (BossEntity == null || (Config.SecondaryBossMonsterId != 0 && SecondaryBossEntity == null))
        {
            OnFailure();
            return;
        }

        if (AllBossesDefeated())
        {
            if (CurrentPhase != TitanPhase.Victory && CurrentPhase != TitanPhase.Failed)
            {
                OnSuccess();
            }
            return;
        }

        if ((!_defeatedBossEntityIds.Contains(BossEntity.EntityId) && !Shard.Entities.ContainsKey(BossEntity.EntityId)) ||
            (SecondaryBossEntity != null && !_defeatedBossEntityIds.Contains(SecondaryBossEntity.EntityId) && !Shard.Entities.ContainsKey(SecondaryBossEntity.EntityId)))
        {
            OnFailure();
            return;
        }

        // Add nearby players as participants
        foreach (var client in Shard.Clients.Values)
        {
            if (client.CharacterEntity != null && ReferenceEquals(client.CharacterEntity.Shard, Shard) && client.CurrentZone?.ID == Shard.ZoneId &&
                Vector3.Distance(client.CharacterEntity.Position, ArenaCenter) <= Config.ArenaRadius)
            {
                Participants.Add(client);
            }
        }

        if (_view.health_hudProp == null && BossEntity != null)
        {
            _view.health_hudProp = BossEntity.AeroEntityId;
        }

        float healthPct = HighestLivingBossHealthPct();

        switch (CurrentPhase)
        {
            case TitanPhase.CombatPhase1:
            {
                // Transition to Shielded Phase at 75% HP
                if (healthPct <= 0.75f)
                {
                    TransitionToPhase(TitanPhase.ShieldedMinionPhase2);
                }
                break;
            }

            case TitanPhase.ShieldedMinionPhase2:
            {
                // 1. Tick arena environmental hazard
                TickArenaHazard(currentTime);

                // 2. Refresh living minion list
                MinionEntityIds.RemoveAll(id => !Shard.Entities.ContainsKey(id));

                // 3. Keep invulnerability shield fully topped up
                if (BossEntity.CurrentShields < 900_000)
                {
                    BossEntity.SetCurrentShields(1_000_000);
                }

                if (SecondaryBossEntity != null && SecondaryBossEntity.CurrentShields < 900_000)
                {
                    SecondaryBossEntity.SetCurrentShields(1_000_000);
                }

                // 4. Break shield once all minions are defeated
                if (MinionEntityIds.Count == 0)
                {
                    Logger.Information("TitanBossEncounter: All minions defeated! {BossName}'s shield has broken!", Config.BossName);
                    BossEntity.SetCurrentShields(0);
                    SecondaryBossEntity?.SetCurrentShields(0);
                    TransitionToPhase(TitanPhase.CombatPhase3);
                }
                break;
            }

            case TitanPhase.CombatPhase3:
            {
                // Transition to Enrage Phase at 25% HP
                if (healthPct <= 0.25f)
                {
                    TransitionToPhase(TitanPhase.EnragePhase4);
                }
                break;
            }

            case TitanPhase.EnragePhase4:
            {
                // Enraged burn phase: Periodic hazard pulses across entire arena
                TickArenaHazard(currentTime);
                break;
            }
        }
    }

    public void TransitionToPhase(TitanPhase newPhase)
    {
        if (_disposed || _terminalState != 0 || newPhase is TitanPhase.Victory or TitanPhase.Failed)
        {
            return;
        }

        CurrentPhase = newPhase;
        _phaseStartedAt = Shard.CurrentTimeLong;

        Logger.Information("TitanBossEncounter: {BossName} transitioned to {Phase}", Config.BossName, newPhase);

        switch (newPhase)
        {
            case TitanPhase.CombatPhase1:
                BroadcastToParticipants($"[ENCOUNTER] {Config.BossName} emerges! Engage the Titan!");
                break;

            case TitanPhase.ShieldedMinionPhase2:
                BroadcastToParticipants($"[WARNING] {Config.BossName} activates an impenetrable shield and submerges! {Config.HazardName} fills the arena! Destroy the minion swarm to break the shield!");
                BossEntity?.SetMaxShields(1_000_000, true);
                SecondaryBossEntity?.SetMaxShields(1_000_000, true);
                SpawnMinionSwarm();
                _nextHazardTickAt = Shard.CurrentTimeLong + Config.HazardIntervalMs;
                break;

            case TitanPhase.CombatPhase3:
                BroadcastToParticipants($"[ALERT] The shield collapsed! {Config.BossName} resurfaces in fury! Focus fire!");
                break;

            case TitanPhase.EnragePhase4:
                if (!_hasAnnouncedEnrage)
                {
                    _hasAnnouncedEnrage = true;
                    BroadcastToParticipants($"[DANGER] {Config.BossName} ENRAGES! Final burn phase! Finish the Titan before the arena is consumed!");
                }
                _nextHazardTickAt = Shard.CurrentTimeLong + (Config.HazardIntervalMs / 2); // Double hazard pulse rate in enrage
                break;

            case TitanPhase.Victory:
                BroadcastToParticipants($"[VICTORY] {Config.BossName} has been vanquished! Claim your spoils of war!");
                break;
        }
    }

    private void SpawnMinionSwarm()
    {
        MinionEntityIds.Clear();
        if (Config.MinionMonsterIds.Length == 0)
        {
            return;
        }

        for (int i = 0; i < Config.MinionCount; i++)
        {
            var monsterId = Config.MinionMonsterIds[i % Config.MinionMonsterIds.Length];
            var angle = (float)(i * (Math.PI * 2.0 / Config.MinionCount));
            var offset = new Vector3(MathF.Cos(angle) * 25f, MathF.Sin(angle) * 25f, 0.5f);
            var spawnPos = ArenaCenter + offset;
            var ground = Shard.Physics?.GetGroundHeight(spawnPos);
            if (ground.HasValue)
            {
                spawnPos.Z = ground.Value + 0.5f;
            }

            var minion = Shard.EntityMan?.SpawnCharacter(monsterId, spawnPos);
            if (minion != null)
            {
                MinionEntityIds.Add(minion.EntityId);
                var targetPlayer = Participants.FirstOrDefault()?.CharacterEntity;
                if (targetPlayer != null)
                {
                    Shard.AI?.IssueOrder(minion.EntityId, new AttackEntityOrder(targetPlayer.EntityId));
                }
                else
                {
                    Shard.AI?.IssueOrder(minion.EntityId, new DefendPointOrder(ArenaCenter, 30f));
                }
            }
        }
    }

    private void TickArenaHazard(ulong currentTime)
    {
        if (currentTime < _nextHazardTickAt)
        {
            return;
        }

        _nextHazardTickAt = currentTime + (CurrentPhase == TitanPhase.EnragePhase4
            ? Config.HazardIntervalMs / 2
            : Config.HazardIntervalMs);

        foreach (var p in Participants)
        {
            if (p.CharacterEntity != null && p.CharacterEntity.CurrentHealth > 0 &&
                Vector3.Distance(p.CharacterEntity.Position, ArenaCenter) <= Config.ArenaRadius)
            {
                Shard.Damage?.ApplyDamage(p.CharacterEntity, Config.HazardDamage, BossEntity);
            }
        }
    }

    public override void OnSuccess()
    {
        if (_disposed || _terminalState != 0 || CurrentPhase == TitanPhase.Failed || !AllBossesDefeated())
        {
            return;
        }

        _terminalState = 1;
        CurrentPhase = TitanPhase.Victory;

        // Round 28: an instance boss killed while nobody stood inside the arena radius (long-range kill, boss
        // pulled out of its arena, kill from the corridor before the story reaches the arena) paid nobody and
        // never reached the mission: the boss was gone and the bound row soft-locked (1010 "Complete Mission",
        // dungeon.matrix EARLY_ORDER). A story instance belongs to its party: every player inside it who is on
        // that instance's story mission takes part. Open-world and raid arenas keep the arena-enrollment rule.
        if (global::GameServer.Systems.Missions.MissionService.ZoneToMissionMap.TryGetValue(Shard.ZoneId, out var instanceMission))
        {
            foreach (var client in Shard.Clients.Values)
            {
                if (client.CharacterEntity != null && ReferenceEquals(client.CharacterEntity.Shard, Shard) && client.CurrentZone?.ID == Shard.ZoneId &&
                    Shard.Missions?.GetPlayerMission(client.PlayerId, instanceMission) is { Status: 2 })
                {
                    Participants.Add(client);
                }
            }
        }

        var recipients = Participants.Where(IsEligibleParticipant).ToList();
        Logger.Information("TitanBossEncounter: VICTORY against {BossName}! Distributing rewards...", Config.BossName);

        // Round 9: instance completion achievements (SDB clientmissions::Mission, is_achievement = 1).
        uint[] achievements = Shard.ZoneId switch
        {
            1051 => [401],        // The Bigger They Are... (Kill Baneclaw)
            833 => [509, 450],    // Titan Falls / Wings of War (Razor's Edge)
            1069 => [717],        // Operation Miru
            1093 => [842],        // Operation High Tide
            1089 => [1012, 1017], // Operation The ARES-Team / Please Stay Down!
            1173 => [1018],       // Defense of Dredge
            1181 => [1201],       // Homecoming: Defeat Septix
            _ => [],
        };
        foreach (var p in recipients)
        {
            foreach (var id in achievements)
            {
                p.CharacterEntity?.UnlockAchievement(id);
            }

            // Round 9: "Complete X Operations/Epic Missions in a group" (bounties 894/902/1020).
            if (recipients.Count >= 2)
            {
                Shard.Missions?.OnEncounterCompleted(p, "operations or missions in a group", "epic missions in a group", "operations in a group");
            }

            Shard.Missions?.OnEncounterCompleted(p, "ares mission", "operation");

            if (Shard.ZoneId == 1051)
            {
                Systems.Achievements.AchievementTracker.Record(p.CharacterEntity, Systems.Achievements.AchievementCounter.BaneclawKill);
            }
        }

        // Despawn any lingering minions
        foreach (var id in MinionEntityIds)
        {
            Shard.EntityMan?.Remove(id);
        }
        MinionEntityIds.Clear();

        // Award participants and notify mission progression
        foreach (var p in recipients)
        {
            if (p.CharacterEntity != null)
            {
                p.CharacterEntity.AddExperience(Config.RewardXp, rewardType: (byte)XpRewardType.FromEncounter);
                if (Config.RewardCrystite > 0)
                {
                    p.Inventory?.AddItemOrResource(10, Config.RewardCrystite); // Crystite
                }
                if (Config.RewardAmp > 0)
                {
                    p.Inventory?.AddItemOrResource(80404, Config.RewardAmp); // AMP
                }

                // Send reward fanfare modal
                if (p.NetChannels != null && p.NetChannels.TryGetValue(ChannelType.ReliableGss, out var reliableChannel))
                {
                    var displayRewards = new DisplayRewards
                    {
                        ResourceTargetId = new EntityId { Backing = 0 },
                        Experience = Config.RewardXp,
                        Reputations = [],
                        Rewards1 = Config.RewardCrystite > 0
                            ? [new RewardInfoData { SdbId = 10, Quantity = (ushort)Config.RewardCrystite, Quality = 0 }]
                            : [],
                        Rewards2 = [],
                        Stats = [new StatInfo { NameId = 1001, Type = StatInfo.StatType.Amount, Value = 1.0f, Unk3 = string.Empty }],
                        Unk1 = 0,
                        IndexId = 1,
                        DisplayQuality = 2, // Rare/Epic celebration
                        ScreenType = 0,
                        ResourceTargetType = 0,
                        TitleTextId = 11861,
                    };
                    reliableChannel.SendMessage(displayRewards, p.CharacterEntity.EntityId);
                }
            }

            Shard.Missions?.OnInstanceEncounterWon(p, this);
        }

        BroadcastToParticipants($"[REWARD] {Config.RewardXp} XP, {Config.RewardCrystite} Crystite, {Config.RewardAmp} AMP granted!");
        _view.health_hudProp = null;
        Dispose();
        base.OnSuccess();
    }

    public override void OnFailure()
    {
        if (_disposed || _terminalState != 0)
        {
            return;
        }

        _terminalState = 2;
        CurrentPhase = TitanPhase.Failed;
        Logger.Warning("TitanBossEncounter: FAILED! {BossName} wiped the raid party!", Config.BossName);

        foreach (var id in MinionEntityIds)
        {
            Shard.EntityMan?.Remove(id);
        }
        MinionEntityIds.Clear();

        if (BossEntity != null)
        {
            Shard.EntityMan?.Remove(BossEntity.EntityId);
        }

        if (SecondaryBossEntity != null)
        {
            Shard.EntityMan?.Remove(SecondaryBossEntity.EntityId);
        }

        BroadcastToParticipants($"[DEFEAT] All raid members were eliminated. {Config.BossName} reigns supreme.");
        _view.health_hudProp = null;
        Dispose();
        base.OnFailure();
    }

    private void BroadcastToParticipants(string message)
    {
        foreach (var p in Participants)
        {
            p.SendDebugChat(message);
        }
    }
}
