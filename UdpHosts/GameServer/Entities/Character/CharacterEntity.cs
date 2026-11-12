using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Character.View;
using AeroMessages.GSS.Generic;
using BepuUtilities;
using GameServer.Data;
using GameServer.Entities.Deployable;
using GameServer.Entities.TinyObject;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.StaticDB.Records.dbitems;
using GameServer.StaticDB.Records.dbvisualrecords;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Encounters;
using GameServer.Systems.MovementRelay;
using GameServer.Systems.WeaponSim;
using GameServer.Test;
using GrpcGameServerAPIClient;
using Serilog;
using GibVisuals = AeroMessages.GSS.Character.GibVisuals;
using LoadoutVisualType = AeroMessages.GSS.Character.LoadoutConfig_Visual.LoadoutVisualType;

namespace GameServer.Entities.Character;

/// <summary>
/// Base Character
/// </summary>
public sealed partial class CharacterEntity : BaseAptitudeEntity, IAptitudeTarget
{
    public const byte MaxMapMarkerCount = 64;
    public const byte MaxTinyCount = 32;
    public const float MaxAuthoritativeVelocity = 120f;
    public const float MaxTeleportStepDistance = 150f;

    /// <summary>
    /// Burst tolerance for the time-based movement budget; consumed distance is replenished only by elapsed time.
    /// </summary>
    public const float MovementSlackDistance = 10f;

    /// <summary>Release 2026-10-03: monotonic clock in milliseconds for the movement budget (replaceable by tests).</summary>
    internal static Func<long> MovementClockMs { get; set; } = () => Environment.TickCount64;

    private long _lastPoseAcceptedMs = -1;
    private float _movementDistanceCredit = MovementSlackDistance;
    private const int _maxMovementSamples = 32; // ~1.6s at 20 samples/s
    private const int _maxExtrapolationMs = 100; // How far to predict beyond the newest sample
    private const float _fallbackRunSpeed = 4.5f; // NOTE (Polish): Fallback value. Should derive from SDB/character stats if possible.
    private const float _fallbackSprintSpeed = 7.0f; // NOTE (Polish): Fallback value. Should derive from SDB/character stats if possible.
    private const float _fallbackCrouchSpeed = 2.5f; // NOTE (Polish): Fallback value. Should derive from SDB/character stats if possible.
    private const int _maxAbilityProjectilePending = 8; // safety cap for queued ability projectiles
    private const uint _abilityProjectileStaleMs = 1000; // a queued ability projectile older than this is dropped
    private readonly MapMarkerState[] _mapMarkers = new MapMarkerState[MaxMapMarkerCount];
    private readonly MovementSample[] _movementSamples = new MovementSample[_maxMovementSamples];
    private readonly Dictionary<AptitudeStat, ActiveStatModifier> _statOverrides = new();
    private readonly System.Collections.Generic.List<CombatFlagsData.CharacterCombatFlags> _activeCombatFlags = [];
    private readonly Queue<PendingAbilityProjectile> _pendingAbilityProjectiles = new();
    private int _movementSampleCount;
    private int _movementSampleNewest;
    private ActiveWeaponDetails[,] _weaponDetailsCache;

    public CharacterEntity(IShard shard, ulong eid, CharacterEntity owner = null)
        : base(shard, eid, owner)
    {
        AeroEntityId = new EntityId() { Backing = EntityId, ControllerId = Controller.Character };

        InitFields();
        InitViews();

        // AUDIT FIX: every aptitude stat now has a neutral base (1.0 multiplier). Missing bases logged
        // "MISSING BaseStatModifier" and, worse, the gameplay-relevant ones (DamageTaken, DamageDealt,
        // HealingReceived, MaxHealth, energy, cooldown, XP...) were never applied anywhere.
        foreach (AptitudeStat stat in Enum.GetValues<AptitudeStat>())
        {
            BaseStatModifiers.TryAdd(stat, 1.0f);
        }
    }

    /// <summary>AUDIT: multiplier of a stat (base x all active modifiers), clamped to a sane non-negative value.</summary>
    /// <summary>Round 24c (BUG-0134): extra scale on all damage this character deals (instance-boss tuning; 1 = unchanged).</summary>
    public float OutgoingDamageScale { get; set; } = 1f;

    public float GetStatMultiplier(AptitudeStat stat)
    {
        float v = GetCurrentStatModifierValue(stat);
        return float.IsNaN(v) || float.IsInfinity(v) ? 1f : Math.Max(0f, v);
    }

    private int _unmodifiedMaxHealth = -1;
    private int _unmodifiedMaxShields = -1;
    private EnergyParamsData? _unmodifiedEnergy;

    public DuelState CurrentDuelState { get; set; } = DuelState.None;
    public ulong DuelOpponentId { get; set; }
    public Vector3 DuelArenaCenter { get; set; }

    public void EndDuel()
    {
        CurrentDuelState = DuelState.None;
        DuelOpponentId = 0;
        DuelArenaCenter = Vector3.Zero;
    }

    public BaseController Character_BaseController { get; set; }
    public CombatController Character_CombatController { get; set; }
    public MissionAndMarkerController Character_MissionAndMarkerController { get; set; }
    public LocalEffectsController Character_LocalEffectsController { get; set; }
    public SpectatorController Character_SpectatorController { get; set; }
    public ObserverView Character_ObserverView { get; set; }
    public EquipmentView Character_EquipmentView { get; set; }
    public CombatView Character_CombatView { get; set; }
    public MovementView Character_MovementView { get; set; }
    public TinyObjectView Character_TinyObjectView { get; set; }

    public bool IsTinyObjectActive => Character_TinyObjectView != null;

    public new CharacterCollisionComponent Collision { get; set; }
    public INetworkPlayer Player { get; set; }
    public bool IsPlayerControlled => Player != null;
    public uint CurrentBattleframeSDBId { get; set; } = 76164;
    public Vector3 Velocity { get; set; }
    public Vector3 AimDirection { get; set; }
    public short MovementState { get; set; }
    public ushort MovementShortTime { get; set; }
    public bool Alive { get; set; } = true;
    public bool CanBleedout { get; set; }
    public short TimeSinceLastJump { get; set; }
    public bool IsAirborne { get; set; }
    public bool IsTeleporting
    {
        get => _isTeleporting;
        set
        {
            _isTeleporting = value;
            _teleportDestination = null;
        }
    }

    private bool _isTeleporting;
    private Vector3? _teleportDestination;
    private long _teleportStartedMs = -1;

    /// <summary>While a server teleport is pending, client poses farther than this from the destination are stale
    /// (sent before the client applied the ForcedMovement) and are ignored for up to <see cref="TeleportGraceMs"/>.</summary>
    public const float TeleportArrivalRadius = 4f;
    public const long TeleportGraceMs = 3000;

    /// <summary>Starts a server-driven teleport to <paramref name="destination"/> (call before moving the entity and
    /// sending ForcedMovement): the next client pose is accepted only once it reports the destination.</summary>
    public void BeginServerTeleport(Vector3 destination)
    {
        IsTeleporting = true;
        _teleportDestination = destination;
        _teleportStartedMs = MovementClockMs();
    }
    public bool IsMoving { get => MovementStateContainer.Sprint || MovementStateContainer.Movement; }
    public bool IsCrouching { get => MovementStateContainer.Crouch; }
    public bool IsAttached { get => AttachedToEntity != null; }
    public bool IsAlive { get => CharacterState.State.Equals(CharacterStateData.CharacterStatus.Living); }
    public CharacterStateData.CharacterStatus CharacterStatus => CharacterState.State;
    public bool IsDeadOrIncapacitated => !Alive || CharacterStatus == CharacterStateData.CharacterStatus.Dead || CharacterStatus == CharacterStateData.CharacterStatus.Incapacitated;
    public bool CanDriveVehicle => Alive && !IsDeadOrIncapacitated;
    public bool IsInForcedMovement { get; set; }
    public ulong GliderActivationTime { get; set; }
    public bool IsShooting => Character_CombatView != null && Character_CombatView.WeaponBurstFiredProp > Character_CombatView.WeaponBurstEndedProp;
    public List<uint> ExtraLootTables { get; } = [];
    public uint TypeId { get; set; }
    public HashSet<uint> CompletedAchievements { get; } = [];
    public uint TotalAchievementPoints { get; set; }
    public uint ActiveMissionId { get; set; }
    public HashSet<uint> CompletedMissions { get; } = [];
    public bool TutorialCompleted { get; set; }
    public ulong ZoneUnlocks { get; set; }
    public ulong RegionUnlocks { get; set; }

    public Dictionary<PermissionFlagsData.CharacterPermissionFlags, bool> CurrentPermissions { get; set; } = new Dictionary<PermissionFlagsData.CharacterPermissionFlags, bool>()
    {
        { PermissionFlagsData.CharacterPermissionFlags.movement, true },
        { PermissionFlagsData.CharacterPermissionFlags.sprint, true },
        { PermissionFlagsData.CharacterPermissionFlags.jump, true },
        { PermissionFlagsData.CharacterPermissionFlags.interact, true },
        { PermissionFlagsData.CharacterPermissionFlags.weapon, true },
        { PermissionFlagsData.CharacterPermissionFlags.melee, true },
        { PermissionFlagsData.CharacterPermissionFlags.abilities, true },
        { PermissionFlagsData.CharacterPermissionFlags.flashlight, true },
        { PermissionFlagsData.CharacterPermissionFlags.unk_8, false },
        { PermissionFlagsData.CharacterPermissionFlags.cheat_jump_midair, false },
        { PermissionFlagsData.CharacterPermissionFlags.glider, false },
        { PermissionFlagsData.CharacterPermissionFlags.unk_11, false },
        { PermissionFlagsData.CharacterPermissionFlags.jetpack, true },
        { PermissionFlagsData.CharacterPermissionFlags.map, true },
        { PermissionFlagsData.CharacterPermissionFlags.unk_14, true },
        { PermissionFlagsData.CharacterPermissionFlags.spectate_input, true },
        { PermissionFlagsData.CharacterPermissionFlags.new_character, false },
        { PermissionFlagsData.CharacterPermissionFlags.glider_hud, false },
        { PermissionFlagsData.CharacterPermissionFlags.crouch, true },
        { PermissionFlagsData.CharacterPermissionFlags.cheat_float, false },
        { PermissionFlagsData.CharacterPermissionFlags.detect_resources, false },
        { PermissionFlagsData.CharacterPermissionFlags.unk_21, true },
        { PermissionFlagsData.CharacterPermissionFlags.calldown_abilities, true },
        { PermissionFlagsData.CharacterPermissionFlags.unk_23, true },
        { PermissionFlagsData.CharacterPermissionFlags.emotes, true },
        { PermissionFlagsData.CharacterPermissionFlags.unk_25, true },
        { PermissionFlagsData.CharacterPermissionFlags.unk_26, true },
        { PermissionFlagsData.CharacterPermissionFlags.self_revive, true },
        { PermissionFlagsData.CharacterPermissionFlags.respawn_input, false },
        { PermissionFlagsData.CharacterPermissionFlags.free_repairs, false },
        { PermissionFlagsData.CharacterPermissionFlags.battleframe_abilities, true },
        { PermissionFlagsData.CharacterPermissionFlags.unk_31, true },
    };

    public ulong CurrentPermissionsValue => GetCurrentPermissionsValue();

    public StaticInfoData StaticInfo { get; set; }
    public ulong ArmyGUID { get; set; }
    public sbyte ArmyIsOfficer { get; set; }
    public ulong SquadId { get; set; }
    public bool IsSquadLeader { get; set; }
    public CharacterStateData CharacterState { get; set; }
    public int TimePlayed { get; set; }
    public MaxVital MaxShields { get; private set; }
    public MaxVital MaxHealth { get; private set; }
    public int CurrentHealth { get; private set; }
    public int CurrentShields { get; private set; }
    public GibVisuals GibVisualsInfo { get; set; }
    public ProcessDelayData ProcessDelay { get; set; }
    public EmoteData Emote { get; set; }
    public DockedParamsData DockedParams { get; set; }
    public AssetOverridesField AssetOverrides { get; set; }
    public VisualOverridesField VisualOverrides { get; set; }
    public EquipmentData CurrentEquipment { get; set; }
    public CharacterStatsData CharacterStats { get; set; }
    public EnergyParamsData EnergyParams { get; set; }
    public ScopeBubbleInfoData ScopeBubble { get; set; }
    public CharacterSpawnPose SpawnPose { get; set; }
    public byte EffectsFlags { get; set; }
    public WeaponIndexData WeaponIndex { get; set; }
    public FireModeData FireMode_0 { get; set; }
    public FireModeData FireMode_1 { get; set; }
    public PermissionFlagsData PermissionFlags { get; set; }
    public AuthorizedTerminalData AuthorizedTerminal { get; set; } = new AuthorizedTerminalData { TerminalType = 0, TerminalId = 0, TerminalEntityId = 0 };
    public AttachedToData? AttachedTo { get; set; }
    public IEntity AttachedToEntity { get; set; }
    public int SelectedLoadout { get; set; }
    public uint CurrentLevel { get; set; } = 1;

    /// <summary>Client clock minus server clock, measured at the last ability activation (QA 2026-10-15).
    /// Stat/flag change times are replicated on the client's timeline so they sort after its predicted entries.</summary>
    public int ClientClockOffset { get; set; }

    public uint ProgressionXp { get; set; } = 0;

    private uint _redBeans;

    /// <summary>
    /// Red Bean balance (release gate 2026-09-28). The controller wallet was hardcoded to 999 Red Beans for every
    /// character; it now mirrors the saved balance and every change goes through <see cref="SetRedBeans"/>.
    /// </summary>
    public uint RedBeans => Character_BaseController?.WalletProp.Beans ?? _redBeans;

    public void SetInventoryWeight(int current, int limit)
    {
        var c = Character_BaseController;
        if (c == null)
        {
            return;
        }

        if (c.CurrentWeightProp != current)
        {
            c.CurrentWeightProp = current;
        }

        if (c.EncumberedWeightProp != limit)
        {
            c.EncumberedWeightProp = limit;
        }
    }

    public void SetRedBeans(uint beans)
    {
        _redBeans = beans;
        if (Character_BaseController != null)
        {
            Character_BaseController.WalletProp = new WalletData { Beans = beans, Epoch = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        }
    }

    /// <summary>Per-chassis level/XP (release gate 2026-09-28); CurrentLevel/ProgressionXp mirror the progression frame.</summary>
    public FrameProgressionBook FrameProgression { get; } = new();

    /// <summary>
    /// Chassis that owns CurrentLevel/ProgressionXp. Separate from CurrentBattleframeSDBId because a temporary
    /// polymorph loadout changes the worn chassis without changing whose progression is earned.
    /// </summary>
    public uint ProgressionChassisId { get; private set; }

    /// <summary>Binds the progression of <paramref name="chassisId"/> without saving the previous frame (initial load).</summary>
    public void BindFrameProgression(uint chassisId)
    {
        ProgressionChassisId = chassisId;
        var (level, xp) = FrameProgression.Get(chassisId);
        FrameProgression.Record(chassisId, level, xp);
        SetLevel(level);
        SetProgressionXp(xp);
    }

    /// <summary>
    /// Stores the active frame's level/XP and restores <paramref name="newChassisId"/>'s own progression.
    /// Returns true when the progression frame changed.
    /// </summary>
    public bool SwitchFrameProgression(uint newChassisId)
    {
        if (newChassisId == 0 || newChassisId == ProgressionChassisId)
        {
            return false;
        }

        if (ProgressionChassisId != 0)
        {
            FrameProgression.Record(ProgressionChassisId, CurrentLevel, ProgressionXp);
        }

        BindFrameProgression(newChassisId);

        if (IsPlayerControlled && Player?.NetChannels != null && Player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(new ProgressionXPRefresh
            {
                Frames = [
                    new ProgressionFrameInfo
                    {
                        ChassisID = newChassisId,
                        XpValue1 = ProgressionXp,
                        XpValue2 = ProgressionXp,
                        CurrentLevel = CurrentLevel,
                        Unk = 0
                    }
                ]
            }, EntityId);
        }

        return true;
    }

    /// <summary>Level of a specific chassis: the live level for the progression frame, the stored level otherwise.</summary>
    public uint GetFrameLevel(uint chassisId)
        => ProgressionChassisId == 0 || chassisId == ProgressionChassisId ? CurrentLevel : FrameProgression.Get(chassisId).Level;

    /// <summary>Snapshot for background persistence.</summary>
    public Dictionary<uint, (uint Level, uint Xp)> SnapshotFrameProgression()
    {
        if (ProgressionChassisId != 0)
        {
            FrameProgression.Record(ProgressionChassisId, CurrentLevel, ProgressionXp);
        }

        return FrameProgression.Frames.ToDictionary(f => f.Key, f => f.Value);
    }
    public uint EliteRank { get; set; } = 0;
    public uint EliteXp { get; set; } = 0;
    public uint ElitePoints { get; set; } = 0;
    public List<uint> EliteUpgrades { get; } = [];
    public List<EliteAvailableUpgradeInfo> CurrentAvailableEliteUpgrades { get; set; } = [];
    public IEntity LastAttacker { get; set; }

    public ulong LastAttackedTime { get; set; }

    // AUDIT: combat bookkeeping read by aptitude requirements (RequireTookDamage, RequireNotRespawned,
    // RequireInCombat, LoadRegisterFromDamage, ...).
    public uint LastDamageTakenTime { get; set; }
    public int LastDamageTakenAmount { get; set; }
    public uint LastDamageDealtTime { get; set; }
    public int LastDamageDealtAmount { get; set; }
    public uint LastSpawnTime { get; set; }

    /// <summary>AUDIT: execution ids of the passive abilities currently applied (see AbilitySystem.RefreshPassiveAbilities).</summary>
    public HashSet<Guid> PassiveExecutionIds { get; } = new();

    /// <summary>AUDIT: set when passives must be (re)applied (loadout change, respawn); consumed by AbilitySystem.Tick.</summary>
    public bool PassivesDirty { get; set; }

    /// <summary>
    /// AUDIT: gear damage/healing bonuses registered by the core passive (ModifyDamageBy* commands fed with the
    /// "Bonus Ability Damage" / "Bonus Weapon Damage" / "Bonus Healing Dealt" / "Bonus Repairing Dealt" item stats),
    /// keyed by (kind, command id) so re-running passives replaces instead of stacking. Values are fractions (0.05 = +5%).
    /// </summary>
    public Dictionary<(string Kind, uint CommandId), float> DamageBonuses { get; } = new();

    public float GetDamageBonus(string kind)
    {
        float sum = 0f;
        foreach (var kv in DamageBonuses)
        {
            if (kv.Key.Kind == kind)
            {
                sum += kv.Value;
            }
        }

        return sum;
    }

    /// <summary>AUDIT: ammo swapped in by SlotAmmo, keyed by net weapon index (0 holstered, 1 primary, 2 secondary).</summary>
    public Dictionary<byte, (uint AmmoId, float DamageMult, float DamageAdd)> AmmoOverrides { get; } = new();

    // AUDIT: damage type forced onto a weapon by SetWeaponDamageType (weapon index -> damage type), rolled back with its effect.
    public Dictionary<byte, byte> WeaponDamageTypeOverrides { get; } = new();

    /// <summary>AUDIT: damage type of the active weapon: SetWeaponDamageType override, else the weapon item's display damage type.</summary>
    public byte GetActiveWeaponDamageType()
    {
        byte index = WeaponIndex.Index;
        if (WeaponDamageTypeOverrides.TryGetValue(index, out var forced) || WeaponDamageTypeOverrides.TryGetValue(byte.MaxValue, out forced))
        {
            return forced;
        }

        var weaponId = GetActiveWeaponDetails()?.WeaponId ?? 0;
        return weaponId != 0 ? SDBInterface.GetRootItem(weaponId)?.DisplayDamageType ?? 0 : (byte)0;
    }

    /// <summary>AUDIT: named aptitude variables (NamedVariableAssign / LoadRegisterFromNamedVar).</summary>
    public Dictionary<string, float> NamedVariables { get; } = new();

    // AUDIT: per-character unlocks, keyed like the UnlocksUpdate groups ("certificate", "warpaints", "ornaments", ...).
    public Dictionary<string, HashSet<uint>> Unlocks { get; } = new();

    // AUDIT: expiry (unix seconds) of time-limited unlocks (rentals: cache_item_unlocks), keyed "group:id".
    public Dictionary<string, uint> UnlockExpiry { get; } = new();

    public bool HasUnlock(string group, uint id)
    {
        if (!Unlocks.TryGetValue(group, out var set) || !set.Contains(id))
        {
            return false;
        }

        return !UnlockExpiry.TryGetValue($"{group}:{id}", out var expiry) || expiry > (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    public void AddUnlocksWithoutNotify(string group, IEnumerable<uint> ids)
    {
        if (!Unlocks.TryGetValue(group, out var set))
        {
            Unlocks[group] = set = [];
        }

        foreach (var id in ids)
        {
            set.Add(id);
        }
    }

    /// <summary>AUDIT: grants unlocks, tells the client (partial UnlocksUpdate) and persists them. Returns the new ids.</summary>
    public List<uint> GrantUnlocks(string group, IEnumerable<uint> ids, uint expiresUnix = 0)
    {
        var added = new List<uint>();
        if (!Unlocks.TryGetValue(group, out var set))
        {
            Unlocks[group] = set = [];
        }

        foreach (var id in ids)
        {
            if (id == 0)
            {
                continue;
            }

            bool isNew = set.Add(id);
            if (expiresUnix != 0)
            {
                // a rental extends from the later of now and the current expiry
                var key = $"{group}:{id}";
                uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                uint current = !isNew && UnlockExpiry.TryGetValue(key, out var e) && e > now ? e : now;
                UnlockExpiry[key] = current + (expiresUnix - now);
                added.Add(id);
            }
            else if (isNew)
            {
                UnlockExpiry.Remove($"{group}:{id}");
                added.Add(id);
            }
        }

        if (added.Count == 0)
        {
            return added;
        }

        if (!ServerOnlyUnlockGroups.Contains(group) && Player?.NetChannels != null && Player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(new AeroMessages.GSS.Character.Event.UnlocksUpdate
            {
                ClearExistingData = 0,
                Groups =
                [
                    new AeroMessages.GSS.Character.Event.UnlockGroup
                    {
                        Key = group,
                        AddEntries = added.Select(v => UnlockEntry(group, v)).ToArray(),
                        RemEntries = []
                    }
                ]
            }, EntityId);
        }

        if (group == "statusfx")
        {
            ApplyAccountStatusEffects();
        }

        if (Player is NetworkPlayer)
        {
            // only real sessions are persisted (test doubles must never touch ServerData/characters.json)
            var guid = Player.CharacterId;
            var copy = added.ToArray();
            var expiries = copy.Where(v => UnlockExpiry.ContainsKey($"{group}:{v}")).ToDictionary(v => $"{group}:{v}", v => UnlockExpiry[$"{group}:{v}"]);
            System.Threading.Tasks.Task.Run(() => Data.LocalCharacterPersistence.SaveCharacterUnlocks(guid, group, copy, expiries));
        }

        return added;
    }

    /// <summary>
    /// AUDIT: account status effects ("statusfx" unlocks: VIP 5262, daily-reward boosts 6917/7479/6878 in the retail
    /// capture) are real apt status effects (StatModifiers on the gain stats). While the unlock is active the effect is
    /// kept on the character: applied at login and when granted, removed at the unlock's expiry.
    /// </summary>
    /// <summary>AUDIT: account status effect of VIP membership (retail web store product "VIP Membership" = statusfx 5262).</summary>
    public const uint VipStatusEffectId = 5262;

    public void ApplyAccountStatusEffects()
    {
        if (Shard?.Abilities == null || !Unlocks.TryGetValue("statusfx", out var ids))
        {
            return;
        }

        uint nowUnix = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var id in ids.ToList())
        {
            if (!HasUnlock("statusfx", id) || StaticDB.SDBInterface.GetStatusEffectData(id) == null)
            {
                continue;
            }

            var state = GetActiveEffects().FirstOrDefault(e => e?.Effect?.Id == id);
            if (state == null)
            {
                Shard.Abilities.DoApplyEffect(id, this, new Systems.Aptitude.Context(Shard, this) { InitTime = Shard.CurrentTime });
                state = GetActiveEffects().FirstOrDefault(e => e?.Effect?.Id == id);
            }

            if (state != null && UnlockExpiry.TryGetValue($"statusfx:{id}", out var expiry) && expiry > nowUnix)
            {
                state.ExpireAt = Shard.CurrentTimeLong + ((ulong)(expiry - nowUnix) * 1000);
            }
        }

        // AUDIT pass 6: the client lists account status effects in BaseController.PermanentStatusEffects. Retail 2016
        // capture: {Id=6917, Unk2=900, Unk3=<expiry in Âµs>} for a 15-minute daily boost, Unk2=0 for founder bonuses.
        if (Character_BaseController != null)
        {
            Character_BaseController.PermanentStatusEffectsProp = new PermanentStatusEffectsData
            {
                Effects = ids.Where(id => HasUnlock("statusfx", id)).Select(id =>
                {
                    uint exp = UnlockExpiry.TryGetValue($"statusfx:{id}", out var e) ? e : 0;
                    return new PermanentStatusEffectsInnerData
                    {
                        Id = id,
                        Unk2 = exp > nowUnix ? exp - nowUnix : 0,
                        Unk3 = exp > 0 ? (ulong)exp * 1_000_000UL : 0,
                    };
                }).ToArray(),
            };
        }

        RefreshGainModifiers();
    }

    /// <summary>AUDIT: monster the entity is polymorphed into (NPCEquipMonster), 0 when not polymorphed.</summary>
    public uint PolymorphMonsterId { get; private set; }

    private StaticInfoData? _prePolymorphStaticInfo;
    private CharacterLoadout _prePolymorphLoadout;
    private bool _polymorphChassisFromEquipLoadout;

    public bool IsPolymorphed => _prePolymorphStaticInfo != null;

    private void SavePrePolymorph()
    {
        if (!IsPolymorphed)
        {
            _prePolymorphStaticInfo = StaticInfo;
            _prePolymorphLoadout = CurrentLoadout;
            _polymorphChassisFromEquipLoadout = false;
        }
    }

    /// <summary>
    /// AUDIT: EquipLoadout of the polymorph consumables: wear the "Polymorph: X Battleframe" chassis (weapons kept)
    /// until <see cref="EndPolymorph"/>.
    /// </summary>
    public void PolymorphChassis(uint chassisId)
    {
        if (chassisId == 0)
        {
            return;
        }

        SavePrePolymorph();
        var loadout = CurrentLoadout?.CloneForOverride() ?? new CharacterLoadout();
        loadout.ChassisID = chassisId;
        _polymorphChassisFromEquipLoadout = true;
        ApplyLoadout(loadout);
    }

    /// <summary>
    /// AUDIT: NPCEquipMonster: take the appearance of a dbcharacter::Monster (head, char info, voice, colours,
    /// ornaments; the player keeps its name and target flags). Unless an EquipLoadout already set the polymorph
    /// battleframe, the monster's chassis and weapons are worn too, as <see cref="LoadMonster"/> does for NPCs.
    /// </summary>
    public void PolymorphMonster(uint monsterId)
    {
        var m = SDBInterface.GetMonster(monsterId);
        if (m == null)
        {
            return;
        }

        SavePrePolymorph();
        PolymorphMonsterId = monsterId;
        var baseInfo = _prePolymorphStaticInfo ?? StaticInfo;
        var ornaments = new[] { m.OrnamentsMapGroupId_1, m.OrnamentsMapGroupId_2, m.OrnamentsMapGroupId_3, m.OrnamentsMapGroupId_4 }.Where(o => o != 0).ToArray();
        var info = baseInfo;
        info.Gender = (byte)(m.Gender == 'F' ? 1 : 0);
        info.Race = m.Race;
        info.CharInfoId = m.CharinfoId;
        info.HeadMain = m.HeadId;
        info.Eyes = m.EyesId;
        info.CharacterTypeId = m.Id;
        info.VoiceSet = m.VoiceSet;
        info.HeadAccessories = [m.HeadAcc1Id, m.HeadAcc2Id];
        info.Visuals = new VisualsBlock
        {
            Decals = [],
            Gradients = [],
            Colors = [m.SkinColor, m.LipColor, m.EyeColor, m.HairColor, m.FacialHairColor],
            Palettes = [],
            Patterns = [],
            OrnamentGroupIds = ornaments,
            CziMapAssetIds = [],
            MorphWeights = [],
            Overlays = []
        };
        SetStaticInfo(info);

        if (!_polymorphChassisFromEquipLoadout && m.ChassisId != 0)
        {
            var loadout = new CharacterLoadout
            {
                LoadoutID = CurrentLoadout?.LoadoutID ?? 0,
                ChassisID = m.ChassisId,
                BackpackID = m.BackpackId,
                ChassisWarpaint = SDBUtils.GetChassisWarpaint(m.ChassisId, m.FullbodyWarpaintPaletteId, m.ArmorWarpaintPaletteId, m.BodysuitWarpaintPaletteId, m.GlowWarpaintPaletteId),
            };
            loadout.SlottedItems[LoadoutSlotType.Primary] = m.Weapon1Id;
            loadout.SlottedItems[LoadoutSlotType.Secondary] = m.Weapon2Id;
            ApplyLoadout(loadout);
        }
        else if (CurrentLoadout != null)
        {
            ApplyLoadout(CurrentLoadout); // refresh the chassis visual record for the new char info
        }
    }

    private readonly Dictionary<LoadoutSlotType, uint> _temporaryWeaponOriginals = [];

    /// <summary>
    /// AUDIT: TemporaryEquipment ("your equipped weapon is replaced by a Chemical Sprayer"): the weapon slot holds
    /// <paramref name="itemId"/> until <see cref="EndTemporaryWeapon"/>. The item attributes of the loadout are kept, so the
    /// ability's item stats (duration, potency) still read the frame's values.
    /// </summary>
    public void BeginTemporaryWeapon(LoadoutSlotType slot, uint itemId)
    {
        if (CurrentLoadout == null || itemId == 0)
        {
            return;
        }

        if (!_temporaryWeaponOriginals.ContainsKey(slot))
        {
            _temporaryWeaponOriginals[slot] = CurrentLoadout.SlottedItems.GetValueOrDefault(slot);
        }

        var loadout = CurrentLoadout.CloneForOverride();
        loadout.SlottedItems[slot] = itemId;
        ApplyLoadout(loadout);
    }

    public bool HasTemporaryWeapon(LoadoutSlotType slot) => _temporaryWeaponOriginals.ContainsKey(slot);

    public void EndTemporaryWeapon(LoadoutSlotType slot)
    {
        if (CurrentLoadout == null || !_temporaryWeaponOriginals.Remove(slot, out var original))
        {
            return;
        }

        var loadout = CurrentLoadout.CloneForOverride();
        loadout.SlottedItems[slot] = original;
        ApplyLoadout(loadout);
    }

    /// <summary>AUDIT: end of the polymorph: restore the appearance and loadout saved before it.</summary>
    public void EndPolymorph()
    {
        if (!IsPolymorphed)
        {
            return;
        }

        SetStaticInfo(_prePolymorphStaticInfo!.Value);
        if (_prePolymorphLoadout != null)
        {
            ApplyLoadout(_prePolymorphLoadout);
        }

        _prePolymorphStaticInfo = null;
        _prePolymorphLoadout = null;
        _polymorphChassisFromEquipLoadout = false;
        PolymorphMonsterId = 0;
    }

    /// <summary>
    /// AUDIT: unlock groups kept by the server only. The 1.7 client has no emote unlock type (UnlocksManager.lua lists
    /// none; ChatInput.lua sends emotes "fire and forget blindly"), so purchased emotes are stored and persisted but
    /// never sent in UnlocksUpdate.
    /// </summary>
    public static readonly HashSet<string> ServerOnlyUnlockGroups = new(StringComparer.Ordinal) { "item", "emotes", Systems.Economy.EconomyRewards.MasteryUnlockGroup };

    /// <summary>AUDIT: wire entry of an unlock; time-limited ones carry their expiry in Unk2 (retail statusfx layout).</summary>
    public AeroMessages.GSS.Character.Event.UnlockGroupEntry UnlockEntry(string group, uint id)
    {
        var entry = new AeroMessages.GSS.Character.Event.UnlockGroupEntry { UnlockId = id };
        if (UnlockExpiry.TryGetValue($"{group}:{id}", out var expiry))
        {
            entry.HaveUnk2 = 1;
            entry.Unk2 = expiry;
        }

        return entry;
    }

    // AUDIT: faction reputation totals (dbcharacter::Faction id -> points), changed by AddFactionReputation.
    public Dictionary<uint, int> FactionReputation { get; } = new();

    public int AddFactionReputation(uint factionId, int amount)
    {
        if (amount > 0)
        {
            amount += (int)GainBonus(GainKind.Reputation, (uint)amount);
        }

        int total = FactionReputation.GetValueOrDefault(factionId) + amount;
        FactionReputation[factionId] = total;
        if (Player?.NetChannels != null && Player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            channel.SendMessage(new FactionReputationUpdate
            {
                Data = [new FactionReputationData { FactionId = (byte)factionId, Points = unchecked((uint)total) }],
                HideUiNotification = 0,
            }, EntityId);
        }

        // Round 26: reputation gains feed "Earn X reputation for any faction" rows.
        if (amount > 0 && Player is INetworkPlayer repPlayer)
        {
            Shard?.Missions?.OnPlayerStat(repPlayer, Systems.Missions.MissionStat.Reputation, (uint)amount);
        }

        if (Player is NetworkPlayer)
        {
            var guid = Player.CharacterId;
            System.Threading.Tasks.Task.Run(() => LocalCharacterPersistence.SaveCharacterReputation(guid, factionId, total));
        }

        return total;
    }

    // AUDIT: SIN acquisition (revealed on the SIN radar) held by active effects; read by RequireSinAcquired (Ambush).
    public int SinAcquiredCount { get; set; }
    public bool IsSinAcquired => SinAcquiredCount > 0;

    // AUDIT: HostilityHack (SIN Scrambler). While > 0 this NPC is treated as an enemy by its own allies.
    public int HostilityHackCount { get; set; }
    public bool IsHostilityHacked => HostilityHackCount > 0;

    /// <summary>AUDIT: ability physics objects (AddPhysics / RequireAbilityPhysics), by the command that created them.</summary>
    public Dictionary<uint, int> AbilityPhysics { get; } = new();
    public Dictionary<ulong, long> DamageContributors { get; } = new();

    public void RecordDamageContributor(IEntity source, uint amount)
    {
        if (source == null || amount == 0)
        {
            return;
        }

        ulong contributorId = source.EntityId;
        if (source is DeployableEntity dep && dep.Owner != null)
        {
            contributorId = dep.Owner.EntityId;
        }

        DamageContributors[contributorId] = DamageContributors.GetValueOrDefault(contributorId) + amount;
    }

    public List<DeployableEntity> OwnedDeployables { get; set; } = [];
    public List<TinyObjectEntity> OwnedTinyObjects { get; } = [];
    public RespawnTimesData? RespawnTimes { get; private set; }
    public IEntity InteractionTarget { get; set; }
    public IEntity LastInteractionTarget { get; set; }
    public uint InteractionStartTime { get; set; }
    public System.Threading.Timer InteractionTimer { get; set; }

    public void CancelInteractionTimer()
    {
        try
        {
            InteractionTimer?.Dispose();
            InteractionTimer = null;
        }
        catch
        {
        }
    }

    public Dictionary<uint, uint> AbilityCooldowns { get; } = new();

    // AUDIT: full cooldown state (start times, category cooldowns, global cooldown) so the server can enforce and
    // report the same cooldowns the client predicts from InstantActivation/InflictCooldown/TimeCooldown.
    public Dictionary<uint, uint> AbilityCooldownStarts { get; } = new();
    public Dictionary<uint, uint> CategoryCooldowns { get; } = new();
    public Dictionary<uint, uint> CategoryCooldownStarts { get; } = new();
    public uint GlobalCooldownStart { get; set; }
    public uint GlobalCooldownEnd { get; set; }
    public uint LastActivatedAbilityId { get; set; }
    public uint LastActivatedTime { get; set; }

    public float CurrentEnergy
    {
        get
        {
            if (EnergyParams.Max <= 0)
            {
                return 0f;
            }

            uint now = Shard.CurrentTime;
            if (now <= EnergyParams.Time)
            {
                return 0f;
            }

            uint elapsed = now - EnergyParams.Time;
            if (elapsed < EnergyParams.Delay)
            {
                return 0f;
            }

            float rechargeTime = (elapsed - EnergyParams.Delay) / 1000f;
            float rechargeRate = EnergyParams.Recharge > 0 ? EnergyParams.Recharge : 156f;
            return Math.Min(EnergyParams.Max, rechargeTime * rechargeRate);
        }
    }

    public ushort StatusEffectsChangeTime_0 { get; set; }
    public ushort StatusEffectsChangeTime_1 { get; set; }
    public ushort StatusEffectsChangeTime_2 { get; set; }
    public ushort StatusEffectsChangeTime_3 { get; set; }
    public ushort StatusEffectsChangeTime_4 { get; set; }
    public ushort StatusEffectsChangeTime_5 { get; set; }
    public ushort StatusEffectsChangeTime_6 { get; set; }
    public ushort StatusEffectsChangeTime_7 { get; set; }
    public ushort StatusEffectsChangeTime_8 { get; set; }
    public ushort StatusEffectsChangeTime_9 { get; set; }
    public ushort StatusEffectsChangeTime_10 { get; set; }
    public ushort StatusEffectsChangeTime_11 { get; set; }
    public ushort StatusEffectsChangeTime_12 { get; set; }
    public ushort StatusEffectsChangeTime_13 { get; set; }
    public ushort StatusEffectsChangeTime_14 { get; set; }
    public ushort StatusEffectsChangeTime_15 { get; set; }
    public ushort StatusEffectsChangeTime_16 { get; set; }
    public ushort StatusEffectsChangeTime_17 { get; set; }
    public ushort StatusEffectsChangeTime_18 { get; set; }
    public ushort StatusEffectsChangeTime_19 { get; set; }
    public ushort StatusEffectsChangeTime_20 { get; set; }
    public ushort StatusEffectsChangeTime_21 { get; set; }
    public ushort StatusEffectsChangeTime_22 { get; set; }
    public ushort StatusEffectsChangeTime_23 { get; set; }
    public ushort StatusEffectsChangeTime_24 { get; set; }
    public ushort StatusEffectsChangeTime_25 { get; set; }
    public ushort StatusEffectsChangeTime_26 { get; set; }
    public ushort StatusEffectsChangeTime_27 { get; set; }
    public ushort StatusEffectsChangeTime_28 { get; set; }
    public ushort StatusEffectsChangeTime_29 { get; set; }
    public ushort StatusEffectsChangeTime_30 { get; set; }
    public ushort StatusEffectsChangeTime_31 { get; set; }
    public StatusEffectData? StatusEffects_0 { get; set; }
    public StatusEffectData? StatusEffects_1 { get; set; }
    public StatusEffectData? StatusEffects_2 { get; set; }
    public StatusEffectData? StatusEffects_3 { get; set; }
    public StatusEffectData? StatusEffects_4 { get; set; }
    public StatusEffectData? StatusEffects_5 { get; set; }
    public StatusEffectData? StatusEffects_6 { get; set; }
    public StatusEffectData? StatusEffects_7 { get; set; }
    public StatusEffectData? StatusEffects_8 { get; set; }
    public StatusEffectData? StatusEffects_9 { get; set; }
    public StatusEffectData? StatusEffects_10 { get; set; }
    public StatusEffectData? StatusEffects_11 { get; set; }
    public StatusEffectData? StatusEffects_12 { get; set; }
    public StatusEffectData? StatusEffects_13 { get; set; }
    public StatusEffectData? StatusEffects_14 { get; set; }
    public StatusEffectData? StatusEffects_15 { get; set; }
    public StatusEffectData? StatusEffects_16 { get; set; }
    public StatusEffectData? StatusEffects_17 { get; set; }
    public StatusEffectData? StatusEffects_18 { get; set; }
    public StatusEffectData? StatusEffects_19 { get; set; }
    public StatusEffectData? StatusEffects_20 { get; set; }
    public StatusEffectData? StatusEffects_21 { get; set; }
    public StatusEffectData? StatusEffects_22 { get; set; }
    public StatusEffectData? StatusEffects_23 { get; set; }
    public StatusEffectData? StatusEffects_24 { get; set; }
    public StatusEffectData? StatusEffects_25 { get; set; }
    public StatusEffectData? StatusEffects_26 { get; set; }
    public StatusEffectData? StatusEffects_27 { get; set; }
    public StatusEffectData? StatusEffects_28 { get; set; }
    public StatusEffectData? StatusEffects_29 { get; set; }
    public StatusEffectData? StatusEffects_30 { get; set; }
    public StatusEffectData? StatusEffects_31 { get; set; }

    public CharacterLoadout CurrentLoadout { get; set; }

    public Dictionary<AptitudeStat, float> BaseStatModifiers { get; set; } = new()
    {
        { AptitudeStat.Speed,         1.0f },
        { AptitudeStat.FireRateModifier,     1.0f },
        { AptitudeStat.ForwardSpeed,      1.0f },
        { AptitudeStat.JumpHeight,       1.0f },
        { AptitudeStat.AirControl,       1.0f },
        { AptitudeStat.ThrustStrength,   1.0f },
        { AptitudeStat.ThrustAirControl,     1.0f },
        { AptitudeStat.Friction,             1.0f },
        { AptitudeStat.AmmoConsumption,      1.0f },
        { AptitudeStat.MaxTurnRate,          0.0f }, // retail 2016-11-15 CombatController: MaxTurnRate = 0 at login and through Charge (QA 2026-10-15)
        { AptitudeStat.TurnSpeed,            1.0f },
        { AptitudeStat.TimeDilation,         1.0f },
        { AptitudeStat.AccuracyModifier,     1.0f },
        { AptitudeStat.Gravity,          1.0f },
        { AptitudeStat.AirResistance,    1.0f },
        { AptitudeStat.WeaponChargeupMod,    1.0f },
        { AptitudeStat.WeaponDamageDealtMod, 1.0f },
    };

    internal MovementStateContainer MovementStateContainer { get; set; } = new();

    public override string ToString()
    {
        return IsPlayerControlled ? StaticInfo.DisplayName : base.ToString();
    }

    public void LoadMonster(uint typeId)
    {
        TypeId = typeId;

        var monsterInfo = SDBInterface.GetMonster(typeId);
        if (monsterInfo == null)
        {
            return;
        }

        var chassisWarpaint = SDBUtils.GetChassisWarpaint(monsterInfo.ChassisId, monsterInfo.FullbodyWarpaintPaletteId, monsterInfo.ArmorWarpaintPaletteId, monsterInfo.BodysuitWarpaintPaletteId, monsterInfo.GlowWarpaintPaletteId);

        // NOTE (Architecture): Consider internalizing into the CharacterLoadout instead?
        var loadout = new CharacterLoadout
        {
            ChassisID = monsterInfo.ChassisId,
            BackpackID = monsterInfo.BackpackId,
            ChassisWarpaint = chassisWarpaint
        };
        loadout.SlottedItems[LoadoutSlotType.Primary] = monsterInfo.Weapon1Id;
        loadout.SlottedItems[LoadoutSlotType.Secondary] = monsterInfo.Weapon2Id;

        var ornaments = new List<uint>();
        if (monsterInfo.OrnamentsMapGroupId_1 != 0)
        {
            ornaments.Add(monsterInfo.OrnamentsMapGroupId_1);
        }

        if (monsterInfo.OrnamentsMapGroupId_2 != 0)
        {
            ornaments.Add(monsterInfo.OrnamentsMapGroupId_2);
        }

        if (monsterInfo.OrnamentsMapGroupId_3 != 0)
        {
            ornaments.Add(monsterInfo.OrnamentsMapGroupId_3);
        }

        if (monsterInfo.OrnamentsMapGroupId_4 != 0)
        {
            ornaments.Add(monsterInfo.OrnamentsMapGroupId_4);
        }

        SetStaticInfo(new StaticInfoData()
        {
            DisplayName = "_noname",
            UniqueName = string.Empty,
            Gender = (byte)(monsterInfo.Gender == 'F' ? 1 : 0),
            Race = monsterInfo.Race,
            CharInfoId = monsterInfo.CharinfoId,
            HeadMain = monsterInfo.HeadId,
            Eyes = monsterInfo.EyesId,
            Unk_1 = 0xff,
            TargetFlags = TargetFlags.IsNPC,
            StaffFlags = 0,
            CharacterTypeId = monsterInfo.Id,
            VoiceSet = monsterInfo.VoiceSet,
            TitleId = monsterInfo.Title,
            NameLocalizationId = monsterInfo.LocalizedNameId,
            HeadAccessories = [monsterInfo.HeadAcc1Id, monsterInfo.HeadAcc2Id],
            LoadoutVehicle = 0,
            LoadoutGlider = 0,
            Visuals = new VisualsBlock
            {
                Decals = [],
                Gradients = [],
                Colors =
                [
                    monsterInfo.SkinColor,
                    monsterInfo.LipColor,
                    monsterInfo.EyeColor,
                    monsterInfo.HairColor,
                    monsterInfo.FacialHairColor
                ],
                Palettes = [],
                Patterns = [],
                OrnamentGroupIds = [.. ornaments],
                CziMapAssetIds = [],
                MorphWeights = [],
                Overlays = []
            },
            ArmyTag = string.Empty
        });

        SetHostilityInfo(new HostilityInfoData
        {
            Flags = 0 | HostilityInfoData.HostilityFlags.Faction,
            FactionId = (byte)monsterInfo.FactionId
        });

        SetNpcType((ushort)monsterInfo.Id);

        ApplyLoadout(loadout);

        // Equip the weapon using SetWeaponIndex (synthetic client action)
        if (monsterInfo.Weapon1Id != 0)
        {
            SetWeaponIndex(new WeaponIndexData()
            {
                Index = 1, Unk1 = 1, Unk2 = 0, Time = Shard.CurrentTime
            });
        }
        else if (monsterInfo.Weapon2Id != 0)
        {
            SetWeaponIndex(new WeaponIndexData()
            {
                Index = 2, Unk1 = 1, Unk2 = 0, Time = Shard.CurrentTime
            });
        }

        // Calculate and set max health based on MonsterScaling and DifficultyCost
        byte mobLevel = (byte)Math.Clamp(CurrentLevel > 0 ? CurrentLevel : 1, 1, 50);
        var scaling = SDBInterface.GetMonsterScaling(mobLevel);
        uint baseHp = scaling != null && scaling.Health > 0 ? scaling.Health : (uint)(100 + (mobLevel - 1) * 25);
        float costFactor = monsterInfo.DifficultyCost > 0
            ? (monsterInfo.DifficultyCost / 10.0f)
            : (monsterInfo.Id == 609 ? 30.0f : 5.0f);
        uint calculatedHp = (uint)Math.Clamp(Math.Round(baseHp * costFactor), 50, 250000);
        SetMaxHealth((int)calculatedHp, true);
    }

    public void LoadRemote(CharacterAndBattleframeVisuals remoteData)
    {
        var headAccessories = remoteData.CharacterVisuals?.HeadAccessories != null
            ? remoteData.CharacterVisuals.HeadAccessories.ToList<WebIdValueColor>().Select(item => (uint)item.Id).ToList()
            : [];

        if (remoteData.CharacterVisuals?.Hair != null && remoteData.CharacterVisuals.Hair.Id > 0 && !headAccessories.Contains((uint)remoteData.CharacterVisuals.Hair.Id))
        {
            headAccessories.Add((uint)remoteData.CharacterVisuals.Hair.Id);
        }

        if (remoteData.CharacterVisuals?.FacialHair != null && remoteData.CharacterVisuals.FacialHair.Id > 0 && !headAccessories.Contains((uint)remoteData.CharacterVisuals.FacialHair.Id))
        {
            headAccessories.Add((uint)remoteData.CharacterVisuals.FacialHair.Id);
        }

        var ornaments = remoteData.CharacterVisuals?.Ornaments != null
            ? remoteData.CharacterVisuals.Ornaments.ToList<WebId>().Select(item => (uint)item.Id).ToList()
            : new List<uint>();

        Load(new BasicCharacterData()
        {
            CharacterInfo = new Data.BasicCharacterInfo()
            {
                Name = remoteData.CharacterInfo?.Name ?? string.Empty,
                Gender = (byte)(remoteData.CharacterInfo?.Gender ?? 0),
                Race = (byte)(remoteData.CharacterInfo?.Race ?? 0),
                TitleId = (ushort)(remoteData.CharacterInfo?.TitleId ?? 0),
                CurrentBattleframeSDBId = remoteData.CharacterInfo?.CurrentBattleframeSDBId ?? 76331,
                ArmyGuid = remoteData.CharacterInfo?.ArmyGuid ?? 0,
                ArmyTag = remoteData.CharacterInfo?.ArmyTag ?? string.Empty,
                ArmyIsOfficer = remoteData.CharacterInfo?.ArmyIsOfficer ?? false,
                TimePlayed = (int)(remoteData.CharacterInfo?.TimePlayed ?? 0),
            },
            CharacterVisuals = new Data.BasicCharacterVisuals()
            {
                Vehicle = (uint)(remoteData.CharacterVisuals?.Vehicle?.Id ?? 0),
                Glider = (uint)(remoteData.CharacterVisuals?.Glider?.Id ?? 0),

                Head = (uint)(remoteData.CharacterVisuals?.Head?.Id ?? 10032),
                Eyes = (uint)(remoteData.CharacterVisuals?.Eyes?.Id ?? 0),
                VoiceSet = (uint)(remoteData.CharacterVisuals?.VoiceSet?.Id ?? 1001),

                HeadAccessories = [.. headAccessories],
                Ornaments = [.. ornaments],

                SkinColor = remoteData.CharacterVisuals?.SkinColor?.Value?.Color ?? 4273365544,
                LipColor = remoteData.CharacterVisuals?.LipColor?.Value?.Color ?? 4294903873,
                EyeColor = remoteData.CharacterVisuals?.EyeColor?.Value?.Color ?? 1633685600,
                HairColor = remoteData.CharacterVisuals?.HairColor?.Value?.Color ?? 1917780001,
                FacialHairColor = remoteData.CharacterVisuals?.FacialHairColor?.Value?.Color ?? 1917780001
            }
        });
    }

    public void Load(BasicCharacterData data)
    {
        var info = data.CharacterInfo;
        var visuals = data.CharacterVisuals;

        SetStaticInfo(new StaticInfoData
        {
            DisplayName = info?.Name ?? string.Empty,
            UniqueName = info?.Name ?? string.Empty,
            Gender = (byte)(info?.Gender ?? 0),
            Race = (byte)(info?.Race ?? 0),
            TitleId = info?.TitleId ?? 0,

            CharInfoId = 1,
            Unk_1 = 0xff,
            TargetFlags = 0,
            StaffFlags = 0x3,
            CharacterTypeId = 0,
            NameLocalizationId = 0,

            HeadMain = visuals?.Head ?? 10032,
            Eyes = visuals?.Eyes ?? 0,
            VoiceSet = visuals?.VoiceSet ?? 1001,
            HeadAccessories = visuals?.HeadAccessories ?? [],
            LoadoutVehicle = visuals?.Vehicle ?? 0,
            LoadoutGlider = visuals?.Glider ?? 0,
            Visuals = new VisualsBlock
            {
                Decals = [],
                Gradients = [],
                Colors =
                [
                    visuals?.SkinColor ?? 4273365544,
                    visuals?.LipColor ?? 4294903873,
                    visuals?.EyeColor ?? 1633685600,
                    visuals?.HairColor ?? 1917780001,
                    visuals?.FacialHairColor ?? 1917780001
                ],
                Palettes = [],
                Patterns = [],
                OrnamentGroupIds = visuals?.Ornaments ?? [],
                CziMapAssetIds = [],
                MorphWeights = [],
                Overlays = []
            },
            ArmyTag = DataUtils.FormatArmyTag(info?.ArmyTag) ?? string.Empty
        });

        SetTimePlayed(info?.TimePlayed ?? 0);
        SetArmyGUID(info?.ArmyGuid ?? 0);
        SetArmyIsOfficer((sbyte)((info?.ArmyIsOfficer ?? false) ? 1 : 0));

        if (info != null)
        {
            SetLevel(info.CurrentLevel > 0 ? info.CurrentLevel : 1);
            SetProgressionXp(info.Experience);
            if (info.CurrentBattleframeSDBId > 0)
            {
                CurrentBattleframeSDBId = info.CurrentBattleframeSDBId;
            }
        }
    }

    public void SetLevel(uint level)
    {
        CurrentLevel = Math.Clamp(level, 1, 45);
        
        int effectiveLevel = (int)CurrentLevel;
        if (Shard != null && Shard.ZoneId != 0)
        {
            var zoneRec = SDBInterface.GetZoneRecord(Shard.ZoneId);
            if (zoneRec != null && zoneRec.LevelBand != 0)
            {
                var levelBand = SDBInterface.GetLevelBand(zoneRec.LevelBand);
                if (levelBand != null && levelBand.Max > 0 && effectiveLevel > levelBand.Max)
                {
                    effectiveLevel = levelBand.Max;
                }
            }
        }

        if (CurrentLoadout != null)
        {
            CurrentLoadout.SetEffectiveLevel(effectiveLevel);
        }

        if (Character_EquipmentView != null)
        {
            Character_EquipmentView.LevelProp = (byte)CurrentLevel;
            Character_EquipmentView.EffectiveLevelProp = (byte)effectiveLevel;
            Character_EquipmentView.ScalingLevelProp = CurrentLevel;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.LevelProp = (byte)CurrentLevel;
            Character_BaseController.EffectiveLevelProp = (byte)effectiveLevel;
        }
    }

    public void SetEliteLevel(uint rank)
    {
        EliteRank = rank;
        if (Character_EquipmentView != null)
        {
            Character_EquipmentView.EliteLevelProp = EliteRank;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.EliteLevelProp = EliteRank;
        }
    }

    public static uint GetEliteLevelXpCost(uint rank)
    {
        // Forensic canonical formula reverse-engineered from FirefallClient.exe VA 0x00781204:
        // CVar elitelevels.xp.per.level = 250000
        // CVar elitelevels.xp.per.level.linear = 50000
        // CVar elitelevels.xp.per.level.quadratic = 200
        // n = (rank >= 1) ? (rank - 1) : 0
        // Cost = 200 * n^2 + 50000 * n + 250000
        uint n = rank >= 1 ? (rank - 1) : 0;
        return (uint)(200 * n * n + 50000 * n + 250000);
    }

    public EliteAvailableUpgradeInfo[] GetEliteAvailableUpgrades()
    {
        if (ElitePoints == 0)
        {
            return [];
        }

        if (CurrentAvailableEliteUpgrades.Count == 0)
        {
            RollEliteUpgrades();
        }

        return [.. CurrentAvailableEliteUpgrades];
    }

    public ElitePreviousUpgradeInfo[] GetElitePreviousUpgrades()
    {
        if (EliteUpgrades == null || EliteUpgrades.Count == 0)
        {
            return [];
        }

        return EliteUpgrades
            .GroupBy(id => id)
            .Select(g => new ElitePreviousUpgradeInfo
            {
                UpgradeId = g.Key,
                Count = (uint)g.Count()
            })
            .ToArray();
    }

    public void RollEliteUpgrades()
    {
        // These cards are the existing stat-only pool, not the retail rare/item pool.
        // V74 encodes category 1, the SDB upgrade ID, float bonus bits and NameId.
        var eligible = new List<EliteAvailableUpgradeInfo>();
        foreach (var upgrade in SDBInterface.EliteStatUpgrades)
        {
            uint nextLevel = (uint)EliteUpgrades.Count(id => id == upgrade.Id) + 1;
            var bonus = SDBInterface.EliteStatBonuses.FirstOrDefault(
                entry => entry.TableId == upgrade.TableId && entry.UpgradeLevel == nextLevel);
            if (bonus == null || !float.IsFinite(bonus.Bonus) || bonus.Bonus <= 0)
            {
                continue;
            }

            eligible.Add(new EliteAvailableUpgradeInfo
            {
                UpgradeId = upgrade.Id,
                Unk_1 = 1,
                StatValue = BitConverter.SingleToUInt32Bits(bonus.Bonus),
                // Client RE (FirefallClient.exe 0xe28a62..0xe28d5a): a category-1 card needs at least one uint;
                // data[0] is exposed to the UI as "upgrade_level". An empty array logs "Found 0 uint data entries".
                AdditionalInfo = [nextLevel],
                LocalizationId = upgrade.NameId
            });
        }

        CurrentAvailableEliteUpgrades = eligible.OrderBy(_ => Random.Shared.Next()).Take(3).ToList();
    }

    public void SetProgressionXp(uint xp)
    {
        ProgressionXp = xp;
        if (Character_BaseController != null)
        {
            Character_BaseController.ProgressionXpProp = ProgressionXp;
        }
    }

    public void AddExperience(uint amount, ulong? sourceEntity = null, byte rewardType = (byte)XpRewardType.Kill)
    {
        if (amount == 0 || !IsPlayerControlled || Player == null)
        {
            return;
        }

        // AUDIT: account gain modifiers (boosts, founder bonus, daily reward, VIP: CharacterEntity.Gains.cs). The bonus
        // part is reported in RewardInfo.BonusValue as the retail server did (2016 capture: RewardValue=5, BonusValue=1
        // with the Ã—1.15 permanent XP bonus active).
        uint bonus = GainBonus(GainKind.Xp, amount);
        amount += bonus;

        uint oldLevel = CurrentLevel;
        uint oldEliteRank = EliteRank;
        const uint MaxProgressionLevel = 45;

        if (CurrentLevel < MaxProgressionLevel)
        {
            ProgressionXp += amount;

            while (CurrentLevel < MaxProgressionLevel)
            {
                var levelData = SDBInterface.GetFrameProgressionLevel(CurrentLevel);
                if (levelData == null || levelData.XpCost == 0)
                {
                    break;
                }

                if (ProgressionXp >= levelData.XpCost)
                {
                    ProgressionXp -= levelData.XpCost;
                    CurrentLevel++;
                    Logger.Information("Player {PlayerId} ({Name}) leveled up to Level {Level}!", Player.PlayerId, StaticInfo.DisplayName, CurrentLevel);
                }
                else
                {
                    break;
                }
            }

            // Round 7: a battleframe reaching level 45 earns its Pilot Token (once per chassis).
            if (Player is INetworkPlayer masteryPlayer)
            {
                Systems.Economy.EconomyRewards.OnFrameLevel(masteryPlayer, ProgressionChassisId, oldLevel, CurrentLevel);
            }

            // Round 8: "Double Digits" ... "Does it Every Time" (any battleframe at level 10/20/30/40/45).
            if (CurrentLevel > oldLevel)
            {
                Systems.Achievements.AchievementTracker.OnFrameLevel(this, CurrentLevel);
                if (Player is INetworkPlayer levelPlayer)
                {
                    Shard?.Missions?.OnPlayerLevelChanged(levelPlayer);
                }
            }

            // Cap transition: excess XP at Level 45 spills into Elite XP
            if (CurrentLevel >= MaxProgressionLevel && ProgressionXp > 0)
            {
                EliteXp += ProgressionXp;
                ProgressionXp = 0;
            }
        }
        else
        {
            // At max level 45, experience is routed into Elite XP track
            EliteXp += amount;
        }

        // Process Elite Ranks
        uint advancedEliteRanks = 0;
        if (CurrentLevel >= MaxProgressionLevel)
        {
            while (true)
            {
                uint cost = GetEliteLevelXpCost(EliteRank);
                if (EliteXp >= cost)
                {
                    EliteXp -= cost;
                    EliteRank++;
                    ElitePoints++;
                    advancedEliteRanks++;
                    Logger.Information("Player {PlayerId} ({Name}) reached Elite Rank {Rank}! Total points available: {Points}",
                        Player.PlayerId, StaticInfo.DisplayName, EliteRank, ElitePoints);
                }
                else
                {
                    break;
                }
            }
        }

        if (advancedEliteRanks > 0)
        {
            Systems.Achievements.AchievementTracker.OnEliteRank(this, EliteRank);
        }

        SetLevel(CurrentLevel);
        SetProgressionXp(ProgressionXp);
        SetEliteLevel(EliteRank);

        // Send ProgressionXPRefresh to client
        var refresh = new ProgressionXPRefresh
        {
            Frames = [
                new ProgressionFrameInfo
                {
                    ChassisID = CurrentLoadout?.ChassisID ?? 76331,
                    XpValue1 = ProgressionXp,
                    XpValue2 = ProgressionXp,
                    CurrentLevel = CurrentLevel,
                    Unk = 0
                }
            ]
        };
        Player.NetChannels[ChannelType.ReliableGss].SendMessage(refresh, EntityId);

        // Send RewardInfo (0x70) so floating XP numbers and sound trigger on HUD without opening the reward screen
        var rewardInfo = new RewardInfo
        {
            RewardType = rewardType,
            BonusType = rewardType, // retail: BonusType = RewardType, also when BonusValue is 0
            RelatedEntity = new EntityId { Backing = sourceEntity ?? EntityId },
            RewardValue = amount,
            KillCount = 0,
            BonusValue = bonus
        };
        Player.NetChannels[ChannelType.ReliableGss].SendMessage(rewardInfo, EntityId);

        // If player leveled up, send LevelUpEvent (0x33) to trigger level up celebration and unlocks
        if (CurrentLevel > oldLevel)
        {
            // Release gate 2026-09-28: the frame's perk pool grows with its level.
            if (Player?.Inventory != null && ProgressionChassisId != 0)
            {
                Player.Inventory.SetPerkBandwidth(Player.Inventory.GetLoadoutIdForChassis(ProgressionChassisId), Systems.Transactions.PerkLoadoutRules.BandwidthForLevel(CurrentLevel));
            }

            var levelUp = new LevelUpEvent
            {
                FrameId = CurrentLoadout?.ChassisID ?? 76331,
                NewLevel = (byte)CurrentLevel,
                NumberOfLevelsAdvanced = (byte)(CurrentLevel - oldLevel),
                UnkByteArray = []
            };
            Player.NetChannels[ChannelType.ReliableGss].SendMessage(levelUp, EntityId);
        }

        // If player is in Elite Mode, send EliteLevels updates
        if (CurrentLevel >= MaxProgressionLevel)
        {
            Player.NetChannels[ChannelType.ReliableGss].SendMessage(new EliteLevels_IncreaseXp
            {
                XP = EliteXp
            }, EntityId);

            if (advancedEliteRanks > 0)
            {
                RollEliteUpgrades();
                Player.NetChannels[ChannelType.ReliableGss].SendMessage(new EliteLevels_IncreaseLevel
                {
                    Unk1 = EliteRank,
                    Unk2 = 0,
                    AvailableUpgrades = GetEliteAvailableUpgrades(),
                    Unk4 = 0
                }, EntityId);

                Player.NetChannels[ChannelType.ReliableGss].SendMessage(new EliteLevels_UnusedPointsChanged
                {
                    UnusedPoints = ElitePoints
                }, EntityId);
            }
        }

        Shard?.EntityMan?.FlushChanges(this);

        // Round 26: XP income feeds "Earn X experience" mission/bounty rows.
        if (Player is INetworkPlayer earner)
        {
            Shard?.Missions?.OnPlayerStat(earner, Systems.Missions.MissionStat.XpEarned, amount);
        }

        // PIN RECONSTRUCTION FIX (2026-09-19): AddExperience fires on every kill/objective/mission
        // reward, and LocalCharacterPersistence.SaveCharacterProgression does synchronous file I/O
        // (read+deserialize+serialize+write the whole character list under a shared lock). Doing
        // that inline on the game tick thread caused a visible hitch/freeze for every player on the
        // shard each time anyone gained XP. Moved to a background thread; the persistence layer's
        // own FileLock still serializes concurrent writes safely, it just no longer blocks gameplay.
        var frames = SnapshotFrameProgression();
        uint legacyFrameLevel = FrameProgression.DefaultLevel;
        var eliteUpgrades = EliteUpgrades.ToList();
        uint level = CurrentLevel, xp = ProgressionXp, eliteRank = EliteRank, eliteXp = EliteXp, elitePoints = ElitePoints;
        ulong characterId = Player.CharacterId;
        System.Threading.Tasks.Task.Run(() => LocalCharacterPersistence.SaveCharacterProgression(characterId, (int)level, xp, eliteRank, eliteXp, elitePoints, eliteUpgrades, frames, legacyFrameLevel));
    }


    public bool UnlockAchievement(uint achievementId)
    {
        if (!CompletedAchievements.Add(achievementId))
        {
            return false;
        }

        var mission = SDBInterface.GetMission(achievementId);
        if (mission != null)
        {
            TotalAchievementPoints += mission.Points;
        }

        if (Player?.NetChannels != null && Player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
        {
            var unlockedEvt = new AchievementUnlocked
            {
                AchievementId = achievementId
            };
            channel.SendMessage(unlockedEvt, EntityId);

            // Do not send TotalAchievementPoints: crashes client at 0xecb130 due to null [Player + 0x43c4]
        }

        if (Player != null)
        {
            // PIN RECONSTRUCTION FIX (2026-09-19): see AddExperience above - keep achievement saves off the game tick thread too.
            System.Threading.Tasks.Task.Run(() => LocalCharacterPersistence.SaveAchievement(Player.CharacterId, achievementId));
        }

        return true;
    }

    public void ApplyLoadout(CharacterLoadout loadout)
    {
        Shard?.Admin?.ApplyEquipmentOverrides(Player, loadout);
        
        int effectiveLevel = (int)CurrentLevel;
        if (Shard != null && Shard.ZoneId != 0)
        {
            var zoneRec = SDBInterface.GetZoneRecord(Shard.ZoneId);
            if (zoneRec != null && zoneRec.LevelBand != 0)
            {
                var levelBand = SDBInterface.GetLevelBand(zoneRec.LevelBand);
                if (levelBand != null && levelBand.Max > 0 && effectiveLevel > levelBand.Max)
                {
                    effectiveLevel = levelBand.Max;
                }
            }
        }
        
        loadout?.SetEffectiveLevel(effectiveLevel); // AUDIT pass 9: attribute category 1 = the level's Power Rating scalar
        CurrentLoadout = loadout;
        
        if (Character_EquipmentView != null)
        {
            Character_EquipmentView.EffectiveLevelProp = (byte)effectiveLevel;
        }
        if (Character_BaseController != null)
        {
            Character_BaseController.EffectiveLevelProp = (byte)effectiveLevel;
        }
        
        PassivesDirty = true;
        if (loadout != null && loadout.ChassisID > 0)
        {
            CurrentBattleframeSDBId = loadout.ChassisID;
        }
        RebuildWeaponDetailsCache(loadout);

        var emptyVisuals = new VisualsBlock
        {
            Decals = [],
            Gradients = [],
            Colors = [],
            Palettes = [],
            Patterns = [],
            OrnamentGroupIds = [],
            CziMapAssetIds = [],
            MorphWeights = [],
            Overlays = []
        };

        var chassis = new SlottedItem
        {
            SdbId = loadout.ChassisID,
            SlotIndex = 255,
            Flags = 0,
            Unk2 = 0,
            Modules = loadout.GetChassisModules() ?? [],
            Visuals = loadout.GetChassisVisuals()
        };
        var backpack = new SlottedItem
        {
            SdbId = loadout.BackpackID,
            SlotIndex = 255,
            Flags = 0,
            Unk2 = 0,
            Modules = loadout.GetBackpackModules() ?? [],
            Visuals = emptyVisuals
        };
        var primary = new SlottedWeapon
        {
            Item = new SlottedItem
            {
                SdbId = loadout.SlottedItems.GetValueOrDefault(LoadoutSlotType.Primary),
                SlotIndex = 255,
                Flags = 0,
                Unk2 = 0,
                Modules = [],
                Visuals = new VisualsBlock
                {
                    Decals = [],
                    Gradients = [],
                    Colors = [0x322c0000, 0x543110a2, 0x65b42104],
                    Palettes = [],
                    Patterns = [],
                    OrnamentGroupIds = [],
                    CziMapAssetIds = [],
                    MorphWeights = [],
                    Overlays = []
                }
            },
            Unk1 = 0,
            Unk2 = 0
        };
        var secondary = new SlottedWeapon
        {
            Item = new SlottedItem
            {
                SdbId = loadout.SlottedItems.GetValueOrDefault(LoadoutSlotType.Secondary, 0u),
                SlotIndex = 255,
                Flags = 0,
                Unk2 = 0,
                Modules = [],
                Visuals = new VisualsBlock
                {
                    Decals = [],
                    Gradients = [],
                    Colors = [0x322c0000, 0x543110a2, 0x65b42104],
                    Palettes = [],
                    Patterns = [],
                    OrnamentGroupIds = [],
                    CziMapAssetIds = [],
                    MorphWeights = [],
                    Overlays = []
                }
            },
            Unk1 = 0,
            Unk2 = 0
        };

        SetCurrentEquipment(new EquipmentData
        {
            Chassis = chassis,
            Backpack = backpack,
            PrimaryWeapon = primary,
            SecondaryWeapon = secondary,
            EndUnk1 = 0,
            EndUnk2 = 0
        });

        SetCharacterStats(new CharacterStatsData
        {
            ItemAttributes = loadout.GetItemAttributes(),
            Unk1 = 0,
            WeaponA = loadout.GetPrimaryWeaponAttributes(),
            Unk2 = 0,
            WeaponB = loadout.GetSecondaryWeaponAttributes(),
            Unk3 = 0,
            AttributeCategories1 = loadout.GetItemModuleScalars(), // level Power Rating scalar (pass 9, retail capture)
            AttributeCategories2 = loadout.GetItemCharacterScalars()
        });

        SelectedLoadout = loadout.LoadoutID;

        if (Character_BaseController != null)
        {
            Character_BaseController.SelectedLoadoutProp = SelectedLoadout;
        }

        if (chassis.SdbId != 0)
        {
            var gender = StaticInfo.Gender;
            var race = StaticInfo.Race;
            var charInfoId = StaticInfo.CharInfoId;

            CharInfo charInfo = null;
            Battleframe battleframeRecord = null;
            PoseType poseTypeRecord = null;
            List<BattleframeVisuals> battleframeVisualGroupRecords = null;
            BattleframeVisuals battleframeVisualGroupRecord = null;
            VisualRecord battleframeVisualRecord = null;

            try
            {
                charInfo = SDBInterface.GetCharInfo(charInfoId) ?? new CharInfo { Id = charInfoId, Name = "Player" };
                battleframeRecord = SDBInterface.GetBattleframe(chassis.SdbId) ?? SDBInterface.GetBattleframe(76332) ?? new Battleframe { VisualGroup = 1, PosetypeId = 1 };
                poseTypeRecord = (battleframeRecord != null ? SDBInterface.GetPoseType(battleframeRecord.PosetypeId) : null) ?? new PoseType { PoseId = 1, PhysicsRadius = 0.5f, PhysicsHeight = 2.0f, PhysicsMass = 80f };
                battleframeVisualGroupRecords = (battleframeRecord != null ? SDBInterface.GetBattleframeVisuals(battleframeRecord.VisualGroup) : null) ?? [];

                // Find the most appropriate visual record
                for (int retry = 3; retry >= 0 && battleframeVisualGroupRecord == null; retry--)
                {
                    foreach (var record in battleframeVisualGroupRecords)
                    {
                        bool matchesRace = record.Race == race;
                        bool matchesAnyRace = record.Race == 255;
                        bool matchesGender =
                            (record.Gender == 'F' && gender == 1) ||
                            (record.Gender == 'M' && gender == 0);
                        bool matchesAnyGender = record.Gender == 'X';

                        bool valid = retry switch
                        {
                            3 => matchesRace && matchesGender,
                            2 => matchesAnyRace && matchesAnyGender,
                            1 => matchesRace || matchesGender,
                            0 => true,
                            _ => false
                        };

                        if (valid)
                        {
                            if (retry < 2)
                            {
                                Log.Warning(
                                    "Picking uncertain Battleframe VisualRecord {recordId} of group {visualGroup} for chassi {chassiId}.",
                                    record.VisualrecId,
                                    battleframeRecord.VisualGroup,
                                    chassis.SdbId);
                            }

                            Log.Debug(
                                "Selected Battleframe VisualRecord {recordId} of group {visualGroup} for chassi {chassiId} (Had Gender {genderChar}, Race {raceId} ({raceStr}))",
                                record.VisualrecId,
                                battleframeRecord.VisualGroup,
                                chassis.SdbId,
                                gender == 1 ? "F" : "M",
                                race,
                                (CharacterRace)race);

                            battleframeVisualGroupRecord = record;
                            break;
                        }
                    }
                }

                battleframeVisualRecord = (battleframeVisualGroupRecord != null ? SDBInterface.GetVisualRecord(battleframeVisualGroupRecord.VisualrecId) : null) ?? new VisualRecord { Id = 1 };
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to get pose or visualrecord for chassi {chassiId}; using fallback defaults", chassis.SdbId);
                charInfo ??= new CharInfo { Id = charInfoId, Name = "Player" };
                battleframeRecord ??= new Battleframe { VisualGroup = 1, PosetypeId = 1 };
                poseTypeRecord ??= new PoseType { PoseId = 1, PhysicsRadius = 0.5f, PhysicsHeight = 2.0f, PhysicsMass = 80f };
                battleframeVisualRecord ??= new VisualRecord { Id = 1 };
            }

            // We should have the data now since we survived
            Log.Debug(
                "ApplyLoadout Collision Debug | CharInfo: {id} ({name}) | RequiresRagdoll: {requiresRagdoll} | ChassisId: {chassisId} | PoseType: {poseId} | Physics: (R={radius}, H={height}, M={mass}) | VisualGroup: {visualGroup} | VisualRecord: {visualRecord} | StandingCollisionId: {standingCollisionId} | HitboxCollisionId: {hitboxCollisionId} | RagdollCollisionId: {ragdollCollisionId}",
                charInfo.Id,
                charInfo.Name,
                charInfo.RequiresRagdoll,
                chassis.SdbId,
                poseTypeRecord.PoseId,
                poseTypeRecord.PhysicsRadius,
                poseTypeRecord.PhysicsHeight,
                poseTypeRecord.PhysicsMass,
                battleframeRecord.VisualGroup,
                battleframeVisualRecord.Id,
                poseTypeRecord.StandingCollisionid,
                battleframeVisualRecord.HitboxCollisionId,
                battleframeVisualRecord.RagdollCollisionId);

            // Scale
            // max_rand_scale, min_rand_scale
            float scale = battleframeRecord.MinRandScale;
            if (battleframeRecord.MinRandScale != battleframeRecord.MaxRandScale)
            {
                scale = (float)(battleframeRecord.MinRandScale + Random.Shared.NextDouble() * (battleframeRecord.MaxRandScale - battleframeRecord.MinRandScale));
                Log.Debug("Battleframe {battleframe} assigned randomized scale: {scale} (range [{min}, {max}])", battleframeRecord.Id, scale, battleframeRecord.MinRandScale, battleframeRecord.MaxRandScale);
            }

            Collision = new CharacterCollisionComponent
            {
                RequiresRagdoll = charInfo.RequiresRagdoll == 1,
                PoseTypeRecord = poseTypeRecord,
                RagdollCollisionId = battleframeVisualRecord.RagdollCollisionId,
                HitboxCollisionId = battleframeVisualRecord.HitboxCollisionId,
                Scale = scale,
            };
        }
    }

    // AUDIT FIX: NPC characters (and players before their first loadout) have no CurrentLoadout; item-stat loads
    // from their ability/effect chains threw NullReferenceException (runtime audit, e.g. ability 116).
    public float GetItemAttribute(ushort id) => CurrentLoadout?.ItemAttributes?.GetValueOrDefault(id) ?? 0f;

    public void AddStatModifier(uint reference, ActiveStatModifier mod)
    {
        _statOverrides[mod.Stat] = mod;
        RefreshStatModifier(mod.Stat);
    }

    public void RemoveStatModifier(uint reference, AptitudeStat stat)
    {
        if (_statOverrides.Remove(stat))
        {
            RefreshStatModifier(stat);
        }
    }

    public void ClearAllStatModifiers()
    {
        var stats = _statOverrides.Keys.ToList();
        _statOverrides.Clear();
        foreach (var stat in stats)
        {
            RefreshStatModifier(stat);
        }
    }

    public void RefreshStatModifier(AptitudeStat stat)
    {
        ApplyVitalModifiers(stat);
        if (GainStats.ContainsKey((int)stat))
        {
            RefreshGainModifiers();
        }

        if (Character_CombatController != null)
        {
            StatMultiplierData value = new()
            {
                Value = GetCurrentStatModifierValue(stat),
                Time = unchecked((uint)(Shard.CurrentTime + ClientClockOffset)),
            };

            Logger.Debug("StatModifier {Stat} set to {Value}", stat, value.Value);

            switch (stat)
            {
                case AptitudeStat.Speed:
                    Character_CombatController.RunSpeedMultProp = value;
                    break;
                case AptitudeStat.FireRateModifier:
                    Character_CombatController.FireRateModifierProp = value;
                    break;
                case AptitudeStat.ForwardSpeed:
                    Character_CombatController.FwdRunSpeedMultProp = value;
                    break;
                case AptitudeStat.JumpHeight:
                    Character_CombatController.JumpHeightMultProp = value;
                    break;
                case AptitudeStat.AirControl:
                    Character_CombatController.AirControlMultProp = value;
                    break;
                case AptitudeStat.ThrustStrength:
                    Character_CombatController.ThrustStrengthMultProp = value;
                    break;
                case AptitudeStat.ThrustAirControl:
                    Character_CombatController.ThrustAirControlProp = value;
                    break;
                case AptitudeStat.Friction:
                    Character_CombatController.FrictionProp = value;
                    break;
                case AptitudeStat.AmmoConsumption:
                    Character_CombatController.AmmoConsumptionProp = value;
                    break;
                case AptitudeStat.MaxTurnRate:
                    Character_CombatController.MaxTurnRateProp = value;
                    break;
                case AptitudeStat.TurnSpeed:
                    Character_CombatController.TurnSpeedProp = value;
                    break;
                case AptitudeStat.TimeDilation:
                    Character_CombatController.TimeDilationProp = value;
                    break;
                case AptitudeStat.AccuracyModifier:
                    Character_CombatController.AccuracyModifierProp = value;
                    break;
                case AptitudeStat.Gravity:
                    Character_CombatController.GravityMultProp = value;
                    break;
                case AptitudeStat.AirResistance:
                    Character_CombatController.AirResistanceMultProp = value;
                    break;
                case AptitudeStat.WeaponChargeupMod:
                    Character_CombatController.WeaponChargeupModProp = value;
                    break;
                case AptitudeStat.WeaponDamageDealtMod:
                    Character_CombatController.WeaponDamageDealtModProp = value;
                    break;
            }

            Shard.EntityMan?.FlushChanges(this);
        }
    }

    /// <summary>
    /// AUDIT: server-side stats that are not a CombatController multiplier: max health/shields and energy.
    /// (DamageTaken/DamageDealt/HealingReceived are read by DamageSystem, CooldownModifier by AbilityCooldownHelper.)
    /// </summary>
    private void ApplyVitalModifiers(AptitudeStat stat)
    {
        switch (stat)
        {
            case AptitudeStat.MaxHealth when _unmodifiedMaxHealth >= 0:
            {
                int newMax = (int)MathF.Round(_unmodifiedMaxHealth * GetStatMultiplier(AptitudeStat.MaxHealth));
                int oldMax = MaxHealth.Value;
                int newCurrent = CurrentHealth + Math.Max(0, newMax - oldMax); // gaining max health also grants it
                SetMaxHealthRaw(Math.Max(1, newMax), false);
                SetCurrentHealth(Math.Min(newCurrent, MaxHealth.Value));
                break;
            }

            case AptitudeStat.MaxShields when _unmodifiedMaxShields >= 0:
                SetMaxShieldsRaw((int)MathF.Round(_unmodifiedMaxShields * GetStatMultiplier(AptitudeStat.MaxShields)), false);
                break;

            case AptitudeStat.MaxEnergy:
            case AptitudeStat.EnergyRechargeRate:
            case AptitudeStat.EnergyRechargeDelay:
            {
                _unmodifiedEnergy ??= EnergyParams;
                var b = _unmodifiedEnergy.Value;
                var current = CurrentEnergy;
                float baseRecharge = b.Recharge > 0 ? b.Recharge : 156f;
                var p = new EnergyParamsData
                {
                    Max = b.Max * GetStatMultiplier(AptitudeStat.MaxEnergy),
                    Recharge = Math.Max(1f, baseRecharge * GetStatMultiplier(AptitudeStat.EnergyRechargeRate)),
                    Delay = (uint)MathF.Round(b.Delay * GetStatMultiplier(AptitudeStat.EnergyRechargeDelay)),
                };

                // keep the current energy level continuous across the parameter change
                uint now = Shard.CurrentTime;
                float keep = Math.Min(current, p.Max);
                ulong back = (ulong)p.Delay + (ulong)(keep / p.Recharge * 1000f);
                p.Time = back >= now ? 1u : (uint)(now - back);
                EnergyParams = p;

                if (Character_BaseController != null)
                {
                    Character_BaseController.EnergyParamsProp = EnergyParams;
                }

                break;
            }
        }
    }

    public float GetCurrentStatModifierValue(AptitudeStat stat)
    {
        float value;
        if (!BaseStatModifiers.TryGetValue(stat, out value))
        {
            Logger.Warning("MISSING BaseStatModifier for {Stat}", stat);
            value = 1.0f;
        }

        // From status effect contexts
        foreach (var effect in GetActiveEffects())
        {
            if (effect is { Context: { } ctx } && ctx.StatChangelist.TryGetValue(stat, out var mod))
            {
                value = FoldStatModifier(value, mod);
            }
        }

        // From custom overrides
        if (_statOverrides.TryGetValue(stat, out var overrideMod))
        {
            value = FoldStatModifier(value, overrideMod);
        }

        return value;
    }

    public void SetCharacterStats(CharacterStatsData value)
    {
        CharacterStats = value;
        Character_EquipmentView.CharacterStatsProp = CharacterStats;

        if (Character_BaseController != null)
        {
            Character_BaseController.CharacterStatsProp = CharacterStats;
        }
    }

    public void SetStaticInfo(StaticInfoData value)
    {
        StaticInfo = value;
        Character_ObserverView.StaticInfoProp = StaticInfo;

        if (Character_BaseController != null)
        {
            Character_BaseController.StaticInfoProp = StaticInfo;
        }
    }

    public void SetTimePlayed(int value)
    {
        TimePlayed = value;

        if (Character_BaseController != null)
        {
            Character_BaseController.TimePlayedProp = TimePlayed;
        }
    }

    public void SetArmyGUID(ulong value)
    {
        ArmyGUID = value;
        Character_ObserverView.ArmyGUIDProp = ArmyGUID;

        if (Character_BaseController != null)
        {
            Character_BaseController.ArmyGUIDProp = ArmyGUID;
        }
    }

    public void SetArmyIsOfficer(sbyte value)
    {
        ArmyIsOfficer = value;

        if (Character_BaseController != null)
        {
            Character_BaseController.ArmyIsOfficerProp = ArmyIsOfficer;
        }
    }

    public void SetCurrentEquipment(EquipmentData value)
    {
        CurrentEquipment = value;
        Character_EquipmentView.CurrentEquipmentProp = CurrentEquipment;

        if (Character_BaseController != null)
        {
            Character_BaseController.CurrentEquipmentProp = CurrentEquipment;
        }
    }

    public void SetAimDirection(Vector3 newDirection)
    {
        AimDirection = newDirection;
        RefreshMovementView();
    }

    public void SetCharacterState(CharacterStateData.CharacterStatus characterStatus, uint time)
    {
        CharacterState = new CharacterStateData
        {
            State = characterStatus, Time = time
        };
        Character_ObserverView.CharacterStateProp = CharacterState;

        if (Character_BaseController != null)
        {
            Character_BaseController.CharacterStateProp = CharacterState;
        }
    }

    public void SetControllingPlayer(INetworkPlayer player)
    {
        Player = player;
        InitControllers();
    }

    public void SetEffectsFlags(byte value)
    {
        EffectsFlags = value;
        Character_ObserverView.EffectsFlagsProp = EffectsFlags;
    }

    public void SetEmote(EmoteData value)
    {
        Emote = value;
        Character_ObserverView.EmoteIDProp = Emote;

        if (Character_BaseController != null)
        {
            Character_BaseController.EmoteIDProp = Emote;
        }
    }

    public void SetFireBurst(uint time)
    {
        Character_CombatView.WeaponBurstFiredProp = time;
    }

    public void SetFireCancel(uint time)
    {
        Character_CombatView.WeaponBurstCancelledProp = time;
    }

    public void SetFireEnd(uint time)
    {
        Character_CombatView.WeaponBurstEndedProp = time;
    }

    public void SetFireMode(byte index, FireModeData value)
    {
        switch (index)
        {
            case 0:
                FireMode_0 = value;
                Character_CombatView.FireMode_0Prop = FireMode_0;
                if (Character_CombatController != null)
                {
                    Character_CombatController.FireMode_0Prop = FireMode_0;
                }

                break;
            case 1:
                FireMode_1 = value;
                Character_CombatView.FireMode_1Prop = FireMode_1;
                if (Character_CombatController != null)
                {
                    Character_CombatController.FireMode_1Prop = FireMode_1;
                }

                break;
        }
    }

    public void SetPoseData(MovementPoseData poseData, ushort shortTime)
    {
        if (poseData.MovementType.HasFlag(MovementDataType.PosRotState))
        {
            var targetPos = poseData.PosRotState.Pos;

            // Anti-cheat & validation: reject NaNs or Infs
            if (float.IsNaN(targetPos.X) || float.IsNaN(targetPos.Y) || float.IsNaN(targetPos.Z) ||
                float.IsInfinity(targetPos.X) || float.IsInfinity(targetPos.Y) || float.IsInfinity(targetPos.Z))
            {
                targetPos = Position;
            }

            // Consume a cumulative distance budget. Regranting jitter slack on every packet permits unlimited
            // small steps at high packet frequency. Only monotonic elapsed time replenishes consumed credit.
            var nowMs = MovementClockMs();
            if (!IsTeleporting && Position != Vector3.Zero)
            {
                float maxStep = MaxTeleportStepDistance;
                if (_lastPoseAcceptedMs >= 0)
                {
                    var elapsedSeconds = Math.Max(0, nowMs - _lastPoseAcceptedMs) / 1000f;
                    _movementDistanceCredit = Math.Min(MaxTeleportStepDistance, _movementDistanceCredit + (MaxAuthoritativeVelocity * elapsedSeconds));
                    maxStep = _movementDistanceCredit;
                }

                var delta = targetPos - Position;
                if (delta.LengthSquared() > maxStep * maxStep)
                {
                    targetPos = Position + (Vector3.Normalize(delta) * maxStep);
                }

                if (_lastPoseAcceptedMs >= 0)
                {
                    _movementDistanceCredit = Math.Max(0, _movementDistanceCredit - Vector3.Distance(Position, targetPos));
                }
            }
            else
            {
                // 2026-10-04 (TestDrive tandem.teleport): the first pose after a server teleport was often one the
                // client sent before applying the ForcedMovement, so it snapped the character back to where it was.
                // Ignore such stale poses until the client reports the destination (or the grace period ends).
                if (IsTeleporting && _teleportDestination is { } destination
                    && nowMs - _teleportStartedMs < TeleportGraceMs
                    && Vector3.DistanceSquared(targetPos, destination) > TeleportArrivalRadius * TeleportArrivalRadius)
                {
                    targetPos = destination;
                }
                else
                {
                    IsTeleporting = false;
                }

                _movementDistanceCredit = MovementSlackDistance;
            }

            Position = targetPos;
            _lastPoseAcceptedMs = nowMs;
            Orientation = poseData.PosRotState.Rot;
            MovementState = poseData.PosRotState.MovementState;
        }

        var targetVel = poseData.Velocity;

        // Anti-cheat & validation: reject NaNs or Infs
        if (float.IsNaN(targetVel.X) || float.IsNaN(targetVel.Y) || float.IsNaN(targetVel.Z) ||
            float.IsInfinity(targetVel.X) || float.IsInfinity(targetVel.Y) || float.IsInfinity(targetVel.Z))
        {
            targetVel = Vector3.Zero;
        }

        // Clamp velocity vector magnitude to maximum authoritative velocity
        if (targetVel.LengthSquared() > MaxAuthoritativeVelocity * MaxAuthoritativeVelocity)
        {
            targetVel = Vector3.Normalize(targetVel) * MaxAuthoritativeVelocity;
        }

        Velocity = targetVel;
        if (poseData.MovementType.HasFlag(MovementDataType.Aim) && poseData.Aim != Vector3.Zero)
        {
            AimDirection = poseData.Aim;
        }

        MovementShortTime = shortTime;
        RefreshMovementView();
    }

    public void SetPosition(Vector3 newPosition)
    {
        Position = newPosition;
        RefreshMovementView();
    }

    public void SetWeaponReloaded(uint time)
    {
        Character_CombatView.WeaponReloadedProp = time;
    }

    public void SetWeaponReloadCancelled(uint time)
    {
        Character_CombatView.WeaponReloadCancelledProp = time;
    }

    public void SetOrientation(Quaternion newOrientation)
    {
        Orientation = newOrientation;
        RefreshMovementView();
    }

    public void PositionAtSpawnPoint(SpawnPoint spawnPoint)
    {
        Position = spawnPoint.Position;
        Orientation = spawnPoint.Orientation;
        AimDirection = spawnPoint.AimDirection;
        RefreshMovementView();
    }

    public void SetSpawnPose()
    {
        SpawnPose = new CharacterSpawnPose
        {
            Time = Shard.CurrentTime,
            Position = Position,
            Rotation = Orientation,
            AimDirection = AimDirection,
            Velocity = Velocity,
            MovementState = 0x1400,
            Unk1 = 0,
            Unk2 = 0,
            JetpackEnergy = 0x639c,
            AirGroundTimer = 0,
            JumpTimer = 0,
            HaveDebugData = 0
        };
        Character_ObserverView.SpawnTimeProp = Shard.CurrentTime;
        if (Character_BaseController != null)
        {
            Character_BaseController.SpawnPoseProp = SpawnPose;
            Character_BaseController.SpawnTimeProp = Shard.CurrentTime;
        }
    }

    public void SetSpawnTime(uint time)
    {
        LastSpawnTime = time;
        Character_ObserverView.SpawnTimeProp = time;

        if (Character_BaseController != null)
        {
            Character_BaseController.SpawnTimeProp = time;
        }
    }

    public void SetNpcType(ushort npcType)
    {
        Character_ObserverView.NPCTypeProp = npcType;
    }

    public void SetWeaponIndex(WeaponIndexData value)
    {
        WeaponIndex = value;
        Character_CombatView.WeaponIndexProp = WeaponIndex;

        if (Character_CombatController != null)
        {
            Character_CombatController.WeaponIndexProp = WeaponIndex;
        }
    }

    private readonly Dictionary<PermissionFlagsData.CharacterPermissionFlags, ulong> _permissionWriteVersions = new();

    public ulong GetPermissionWriteVersion(PermissionFlagsData.CharacterPermissionFlags flag)
        => _permissionWriteVersions.TryGetValue(flag, out var version) ? version : 0;

    public void SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags flag, bool value)
    {
        _permissionWriteVersions[flag] = GetPermissionWriteVersion(flag) + 1;
        CurrentPermissions[flag] = value;
        PermissionFlags = new PermissionFlagsData
        {
            Time = Shard.CurrentTime,
            Value = (PermissionFlagsData.CharacterPermissionFlags)GetCurrentPermissionsValue(),
        };

        if (Character_CombatController != null)
        {
            Character_CombatController.PermissionFlagsProp = PermissionFlags;

            if (flag == PermissionFlagsData.CharacterPermissionFlags.glider)
            {
                if (value)
                {
                    if (Character_CombatController.GliderProfileIdProp == 0)
                    {
                        Character_CombatController.GliderProfileIdProp = 4;
                    }
                }
                else
                {
                    Character_CombatController.GliderProfileIdProp = 0;
                    GliderActivationTime = 0;
                }
            }
        }
    }

    public void SetGliderProfileId(uint profileId)
    {
        if (Character_CombatController != null)
        {
            Character_CombatController.GliderProfileIdProp = profileId;
            if (profileId == 0)
            {
                GliderActivationTime = 0;
            }
        }
    }

    public void SetHoverProfileId(uint profileId)
    {
        if (Character_CombatController != null)
        {
            Character_CombatController.HoverProfileIdProp = profileId;
        }
    }

    private long _authorizedTerminalAt = long.MinValue / 2;

    public void SetAuthorizedTerminal(AuthorizedTerminalData value)
    {
        // PIN (BUG-0151): the terminal ability (AuthorizeTerminal) and EndInteraction both authorize the same garage.
        // Each property write reached the client as another ON_TERMINAL_AUTHORIZED, and the garage UI toggled its
        // window/panel on every one of them (Character Overview opened empty). The same terminal re-authorized within
        // the same interaction (2 s) is a no-op; a later use of the same terminal still reopens its UI.
        var now = Environment.TickCount64;
        if (value.TerminalType != 0 && AuthorizedTerminal.TerminalType == value.TerminalType && AuthorizedTerminal.TerminalId == value.TerminalId &&
            AuthorizedTerminal.TerminalEntityId == value.TerminalEntityId && now - _authorizedTerminalAt < 2000)
        {
            return;
        }

        _authorizedTerminalAt = now;
        AuthorizedTerminal = value;

        if (Character_BaseController != null)
        {
            Character_BaseController.AuthorizedTerminalProp = AuthorizedTerminal;
        }
    }

    public override void SetStatusEffect(byte index, ushort time, StatusEffectData data)
    {
        Logger.Debug("Character.SetStatusEffect Index {Index}, Time {Time}, Id {Id}", index, time, data.Id);

        // Member
        GetType().GetProperty($"StatusEffectsChangeTime_{index}").SetValue(this, time, null);
        GetType().GetProperty($"StatusEffects_{index}").SetValue(this, data, null);

        // CombatController
        if (Character_CombatController != null)
        {
            Character_CombatController.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Character_CombatController, time, null);
            Character_CombatController.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Character_CombatController, data, null);
        }

        // CombatView
        Character_CombatView.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Character_CombatView, time, null);
        Character_CombatView.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Character_CombatView, data, null);
    }

    public override void ClearStatusEffect(byte index, ushort time, uint debugEffectId)
    {
        Logger.Debug("Character.ClearStatusEffect Index {Index}, Time {Time}, Id {DebugEffectId}", index, time, debugEffectId);

        // Member
        GetType().GetProperty($"StatusEffectsChangeTime_{index}").SetValue(this, time, null);
        GetType().GetProperty($"StatusEffects_{index}").SetValue(this, null, null);

        // CombatController
        if (Character_CombatController != null)
        {
            Character_CombatController.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Character_CombatController, time, null);
            Character_CombatController.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Character_CombatController, null, null);
        }

        // CombatView
        Character_CombatView.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Character_CombatView, time, null);
        Character_CombatView.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Character_CombatView, null, null);
    }

    public void SetAttachedTo(AttachedToData newValue, IEntity entity, uint pose, Vector3 poseOffset)
    {
        AttachedToEntity = entity;
        AttachedTo = newValue;
        if (Collision != null)
        {
            Collision.AttachmentPoseId = pose;
            Collision.AttachmentPoseOffset = poseOffset;
        }

        if (Character_ObserverView != null)
        {
            Character_ObserverView.AttachedToProp = AttachedTo;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.AttachedToProp = AttachedTo;
        }
    }

    public void ClearAttachedTo()
    {
        AttachedToEntity = null;
        AttachedTo = null;
        if (Collision != null)
        {
            Collision.AttachmentPoseId = 0;
            Collision.AttachmentPoseOffset = Vector3.Zero;
        }

        if (Character_ObserverView != null)
        {
            Character_ObserverView.AttachedToProp = AttachedTo;
            Character_ObserverView.SnapMountProp = 0;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.AttachedToProp = AttachedTo;
            Character_BaseController.SnapMountProp = 0;
        }
    }

    public void DismountVehicle(bool notifyClient = true)
    {
        if (AttachedToEntity != null || AttachedTo != null)
        {
            var attached = AttachedToEntity;
            if (attached is Vehicle.VehicleEntity vehicle)
            {
                vehicle.RemoveOccupant(this);
            }
            else if (attached is Turret.TurretEntity turret)
            {
                if (turret.Parent is Vehicle.VehicleEntity parentVehicle)
                {
                    parentVehicle.RemoveOccupant(this);
                }
                else
                {
                    turret.SetControllingPlayer(null);
                }
            }

            ClearAttachedTo();

            if (notifyClient && IsPlayerControlled && Player?.NetChannels != null && Player.NetChannels.TryGetValue(ChannelType.ReliableGss, out var channel))
            {
                channel.SendMessage(new ExitingAttachment { Direction = new Vector3(-0.5f, -0.5f, -0.47f) }, EntityId);
            }
        }
    }

    public void HackClearAllStatusEffects()
    {
        var time = Shard.CurrentShortTime;
        for (int index = 0; index < 32; index++)
        {
            Logger.Debug("Character.ClearStatusEffect Index {Index}, Time {Time}", index, time);

            // Member
            GetType().GetProperty($"StatusEffectsChangeTime_{index}").SetValue(this, time, null);
            GetType().GetProperty($"StatusEffects_{index}").SetValue(this, null, null);

            // CombatController
            if (Character_CombatController != null)
            {
                Character_CombatController.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Character_CombatController, time, null);
                Character_CombatController.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Character_CombatController, null, null);
            }

            // CombatView
            Character_CombatView.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Character_CombatView, time, null);
            Character_CombatView.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Character_CombatView, null, null);
        }

        Shard.EntityMan?.FlushChanges(this);
    }

    public byte AddMapMarker(PersonalMapMarkerData data)
    {
        return AddMapMarker(data.EncounterId.Backing, data);
    }

    public byte AddMapMarker(ulong encounterId, PersonalMapMarkerData data)
    {
        byte firstFreeIndex = InvalidIndex;
        for (byte i = 0; i < MaxMapMarkerCount; i++)
        {
            if (_mapMarkers[i] == null)
            {
                firstFreeIndex = i;
                break;
            }
        }

        if (firstFreeIndex == InvalidIndex)
        {
            Logger.Warning("AddMapMarkers but there are too many active map markers!");
            firstFreeIndex = MaxMapMarkerCount - 1; // Lets not crash
        }

        var state = new MapMarkerState
        {
            Key = encounterId,
            EncounterId = data.EncounterId,
            EncounterMarkerId = data.EncounterMarkerId,
        };

        _mapMarkers[firstFreeIndex] = state;

        SetMapMarker(firstFreeIndex, data);
        Shard.EntityMan?.FlushChanges(this);
        return firstFreeIndex;
    }

    public void RemoveMapMarker(byte index)
    {
        if (index >= MaxMapMarkerCount || _mapMarkers[index] == null)
        {
            return;
        }

        _mapMarkers[index] = null;
        SetMapMarker(index, null);
        Shard.EntityMan?.FlushChanges(this);
    }

    public void RemoveEncounterMapMarkers(ulong encounterId)
    {
        var changed = false;
        for (byte i = 0; i < _mapMarkers.Length; i++)
        {
            if (_mapMarkers[i] == null)
            {
                continue;
            }

            if (_mapMarkers[i].Key == encounterId || _mapMarkers[i].EncounterId.Backing == encounterId || _mapMarkers[i].EncounterId.Id == encounterId)
            {
                _mapMarkers[i] = null;
                SetMapMarker(i, null);
                changed = true;
            }
        }

        if (changed)
        {
            Shard.EntityMan?.FlushChanges(this);
        }
    }

    public bool HasMapMarker(ulong encounterId)
    {
        for (byte i = 0; i < _mapMarkers.Length; i++)
        {
            if (_mapMarkers[i] != null && (_mapMarkers[i].Key == encounterId || _mapMarkers[i].EncounterId.Backing == encounterId || _mapMarkers[i].EncounterId.Id == encounterId))
            {
                return true;
            }
        }
        return false;
    }

    public void ClearMapMarkers()
    {
        var changed = false;
        for (byte i = 0; i < _mapMarkers.Length; i++)
        {
            if (_mapMarkers[i] != null)
            {
                _mapMarkers[i] = null;
                SetMapMarker(i, null);
                changed = true;
            }
        }

        if (changed)
        {
            Shard.EntityMan?.FlushChanges(this);
        }
    }

    public void AddCombatFlags(CombatFlagsData.CharacterCombatFlags flags)
    {
        if (flags != 0)
        {
            lock (_activeCombatFlags)
            {
                _activeCombatFlags.Add(flags);
                UpdateCombinedCombatFlags();
            }
        }
    }

    public void RemoveCombatFlags(CombatFlagsData.CharacterCombatFlags flags)
    {
        if (flags != 0)
        {
            lock (_activeCombatFlags)
            {
                _activeCombatFlags.Remove(flags);
                UpdateCombinedCombatFlags();
            }
        }
    }

    public void ClearAllCombatFlags()
    {
        lock (_activeCombatFlags)
        {
            _activeCombatFlags.Clear();
            UpdateCombinedCombatFlags();
        }
    }

    public void SetCombatFlags(CombatFlagsData value)
    {
        if (Character_CombatController != null)
        {
            Character_CombatController.CombatFlagsProp = value;
        }

        if (Character_CombatView != null)
        {
            Character_CombatView.CombatFlagsProp = value;
        }
    }

    public void EquipItemByGUID(int loadoutId, LoadoutSlotType slot, ulong guid)
    {
        Player?.Inventory?.EquipItemByGUID(loadoutId, slot, guid);
        if (CurrentLoadout != null)
        {
            ApplyLoadout(CurrentLoadout);
        }
    }

    public void EquipVisualBySdbId(int loadoutId, LoadoutVisualType visualSlot, LoadoutSlotType slot, uint sdb_id)
    {
        Player?.Inventory?.EquipVisualBySdbId(loadoutId, visualSlot, slot, sdb_id);
        if (CurrentLoadout != null)
        {
            if (visualSlot == LoadoutVisualType.Glider)
            {
                CurrentLoadout.GliderID = sdb_id;
            }
            else if (visualSlot == LoadoutVisualType.Vehicle)
            {
                CurrentLoadout.VehicleID = sdb_id;
            }

            ApplyLoadout(CurrentLoadout);
        }
    }

#nullable enable

    public Dictionary<ushort, float> GetActiveWeaponAttributes()
    {
        var details = GetActiveWeaponDetails();
        return details?.Attributes ?? [];
    }

    public ActiveWeaponDetails? GetActiveWeaponDetails()
    {
        if (_weaponDetailsCache == null)
        {
            return null;
        }

        byte index = WeaponIndex.Index;
        if (index > 2)
        {
            Logger.Warning("GetActiveWeaponDetails failed because invalid selected weapon index {Index}", index);
            return null;
        }

        return _weaponDetailsCache[index, IsAltFireMode() ? 1 : 0];
    }

    public byte GetActiveFireModeIndex()
    {
        return (byte)(IsAltFireMode() ? 1 : 0);
    }

    public ActiveWeaponDetails? GetWeaponDetails(byte modeIndex)
    {
        if (_weaponDetailsCache == null)
        {
            return null;
        }

        byte index = WeaponIndex.Index;
        if (index > 2 || modeIndex > 1)
        {
            return null;
        }

        return _weaponDetailsCache[index, modeIndex];
    }

    /// <summary>
    ///     Returns the muzzle height for NPC projectiles. It is the top of
    ///     the scaled physics capsule of the rig. The AIEngine value
    ///     NpcMuzzleFraction adjusts it.
    /// </summary>
    public float GetNpcMuzzleHeight()
    {
        var height = 1.62f;
        if (Collision is CharacterCollisionComponent { PoseTypeRecord: not null } collision
            && collision.PoseTypeRecord.PhysicsHeight > 0.1f)
        {
            height = collision.PoseTypeRecord.PhysicsHeight * Math.Max(collision.Scale, 0.1f);
        }

        return Math.Clamp(height * AIEngine.NpcMuzzleFraction, 0.3f, 4f);
    }

    public Vector3 GetProjectileOrigin()
    {
        return GetProjectileOrigin(AimDirection);
    }

    public Vector3 GetProjectileOrigin(Vector3 aimDirection)
    {
        return CalculateProjectileOrigin(Position, Orientation, IsCrouching, aimDirection, GetMuzzleBaseHeight());
    }

    /// <summary>
    ///     Gets the projectile origin at the given client time, using the interpolated/predicted pose
    /// </summary>
    /// <param name="clientTimeMs">Client time in ms to evaluate the pose at</param>
    /// <param name="aimDirection">The aim direction at the time of firing</param>
    /// <param name="shooterVelocity">Optional shooter velocity at the time of firing, used to seed the prediction</param>
    /// <returns>The world space projectile origin</returns>
    public Vector3 GetProjectileOrigin(uint clientTimeMs, Vector3 aimDirection, Vector3? shooterVelocity = null)
    {
        TryGetInterpolatedPose(clientTimeMs, shooterVelocity, out var position, out var orientation, out var movementState);
        var crouching = new MovementStateContainer { MovementStateValue = (ushort)movementState }.Crouch;
        return CalculateProjectileOrigin(position, orientation, crouching, aimDirection, GetMuzzleBaseHeight());
    }

    /// <summary>
    ///     PIN RECONSTRUCTION (bug fix, 21/09): the standing-height muzzle offset used below was a
    ///     fixed 1.62m for every character (see CalculateProjectileOrigin's original comment:
    ///     "TODO: Should probably vary by character"). That is a reasonable player-avatar height,
    ///     but every non-player character used the same constant, while
    ///     <see cref="AIEngine"/>.ComputeAttackAim already computes its AIM VECTOR from the
    ///     scale-aware <see cref="GetNpcMuzzleHeight"/> (PhysicsHeight * Scale, clamped 0.3-4m) for
    ///     exactly this reason - its own comment there: "Start the solution at the true muzzle
    ///     height... A different start height makes the arc miss the target." The two never
    ///     agreed: the aim solution assumed one origin height, then the projectile actually spawned
    ///     from a different, fixed one - for any NPC whose real muzzle height differs from 1.62m.
    ///     Reported live as some enemies' shots firing from meters above their model. Routing both
    ///     through the same height fixes that mismatch by construction. Player characters keep the
    ///     original fixed height unchanged - only <see cref="IsPlayerControlled"/> == false picks up
    ///     the scale-aware value, since this was never reported for player-fired shots.
    /// </summary>
    private float GetMuzzleBaseHeight()
    {
        return IsPlayerControlled ? 1.62f : GetNpcMuzzleHeight();
    }

    /// <summary>
    ///     Queues an ability projectile to be fired.
    /// </summary>
    /// <param name="projectile">Pending data</param>
    public void EnqueueAbilityProjectile(PendingAbilityProjectile projectile)
    {
        if (_pendingAbilityProjectiles.Count >= _maxAbilityProjectilePending)
        {
            _pendingAbilityProjectiles.Dequeue();
        }

        _pendingAbilityProjectiles.Enqueue(projectile);
    }

    /// <summary>
    ///     Consumes the oldest pending ability projectile that is still valid for the given fire time,
    ///     returning null when none is pending.
    /// </summary>
    /// <param name="fireTime">Gametime</param>
    /// <returns>PendingAbilityProjectile or null if none can be consumed</returns>
    public PendingAbilityProjectile? TryConsumeAbilityProjectile(uint fireTime)
    {
        while (_pendingAbilityProjectiles.Count > 0)
        {
            var front = _pendingAbilityProjectiles.Peek();
            int age = (int)(fireTime - front.ActivationTime);
            if (age < -(_abilityProjectileStaleMs / 2) || age > (int)_abilityProjectileStaleMs)
            {
                _pendingAbilityProjectiles.Dequeue();
                continue;
            }

            _pendingAbilityProjectiles.Dequeue();
            return front;
        }

        return null;
    }

    /// <summary>
    ///     Drops any pending ability projectiles that are too old relative to the given time.
    /// </summary>
    /// <param name="currentTime">Gametime</param>
    public void ExpireAbilityProjectiles(uint currentTime)
    {
        while (_pendingAbilityProjectiles.Count > 0)
        {
            var front = _pendingAbilityProjectiles.Peek();
            int age = (int)(currentTime - front.ActivationTime);
            if (age < -(_abilityProjectileStaleMs / 2) || age > (int)_abilityProjectileStaleMs)
            {
                _pendingAbilityProjectiles.Dequeue();
                continue;
            }

            break;
        }
    }

    /// <summary>
    ///     Records a movement sample from a client MovementInput command.
    ///     Only called on the shard thread. Samples older than the newest recorded one are ignored.
    /// </summary>
    /// <param name="sample">The movement sample to record</param>
    public void RecordMovementSample(MovementSample sample)
    {
        if (_movementSampleCount > 0)
        {
            var newest = _movementSamples[_movementSampleNewest];
            if (MovementSample.MsSince(newest.ShortTime, sample.ShortTime) > 0x8000)
            {
                return; // Out-of-order or stale sample
            }
        }

        var index = (_movementSampleNewest + 1) % _maxMovementSamples;
        _movementSamples[index] = sample;
        _movementSampleNewest = index;
        if (_movementSampleCount < _maxMovementSamples)
        {
            _movementSampleCount++;
        }
    }

    /// <summary>
    ///     Gets the character position at the given client time, interpolating between the two newest
    ///     movement samples when the time falls between them, or extrapolating from the newest sample
    ///     when the time is in the future relative to it.
    /// </summary>
    /// <param name="clientTimeMs">Client time in ms to evaluate the position at</param>
    /// <param name="shooterVelocity">Optional shooter velocity at the given time, used to seed the extrapolation</param>
    /// <returns>The estimated character position at the given time</returns>
    public Vector3 GetInterpolatedPosition(uint clientTimeMs, Vector3? shooterVelocity = null)
    {
        TryGetInterpolatedPose(clientTimeMs, shooterVelocity, out var position, out _, out _);
        return position;
    }

    /// <summary>
    ///     Gets the character pose (position, orientation, movement state) at the given client time,
    ///     using the same interpolation/extrapolation rules as <see cref="GetInterpolatedPosition" />.
    ///     Falls back to the current entity state when no samples have been recorded.
    /// </summary>
    /// <param name="clientTimeMs">Client time in ms to evaluate the pose at</param>
    /// <param name="shooterVelocity">Optional shooter velocity at the given time, used to seed the extrapolation</param>
    /// <param name="position">The estimated position at the given time</param>
    /// <param name="orientation">The estimated orientation at the given time</param>
    /// <param name="movementState">The estimated movement state value at the given time</param>
    /// <returns>True when the pose was derived from recorded samples, false when falling back to the current entity state</returns>
    public bool TryGetInterpolatedPose(uint clientTimeMs, Vector3? shooterVelocity, out Vector3 position, out Quaternion orientation, out short movementState)
    {
        position = Position;
        orientation = Orientation;
        movementState = MovementState;

        if (_movementSampleCount == 0)
        {
            return false;
        }

        var target = (ushort)clientTimeMs;
        var newest = _movementSamples[_movementSampleNewest];
        var previous = _movementSampleCount > 1 ? _movementSamples[(_movementSampleNewest + _maxMovementSamples - 1) % _maxMovementSamples] : default;
        var ageSinceNewest = MovementSample.MsSince(newest.ShortTime, target);

        if (ageSinceNewest > 0x8000)
        {
            // Target is in the past relative to the newest sample (e.g. fire packet arrived before the next movement packet)
            if (_movementSampleCount > 1)
            {
                var ageSincePrevious = MovementSample.MsSince(previous.ShortTime, target);
                if (ageSincePrevious <= 0x8000)
                {
                    // Target lies between the two newest samples: interpolate
                    var span = MovementSample.MsSince(previous.ShortTime, newest.ShortTime);
                    var alpha = span > 0 ? ageSincePrevious / (float)span : 1f;
                    position = Vector3.Lerp(previous.Position, newest.Position, alpha);
                    QuaternionEx.Slerp(previous.Orientation, newest.Orientation, alpha, out orientation);
                    movementState = ageSincePrevious * 2 < span ? previous.MovementState : newest.MovementState;
                    return true;
                }

                // Target is before all buffered samples: use the oldest one
                var oldest = _movementSamples[(_movementSampleNewest - _movementSampleCount + 1 + _maxMovementSamples) % _maxMovementSamples];
                position = oldest.Position;
                orientation = oldest.Orientation;
                movementState = oldest.MovementState;
                return true;
            }

            position = newest.Position;
            orientation = newest.Orientation;
            movementState = newest.MovementState;
            return true;
        }

        // Target is at or after the newest sample: extrapolate, clamped to MaxExtrapolationMs
        var elapsedMs = Math.Min((int)ageSinceNewest, _maxExtrapolationMs);
        if (elapsedMs > 0)
        {
            var velocity = shooterVelocity ?? newest.Velocity;
            if (velocity.LengthSquared() < 0.25f)
            {
                var estimated = EstimateInputVelocity(newest);
                if (estimated != Vector3.Zero)
                {
                    velocity = estimated;
                }
            }

            position = newest.Position + (velocity * (elapsedMs / 1000f));
        }
        else
        {
            position = newest.Position;
        }

        orientation = newest.Orientation;
        movementState = newest.MovementState;
        return true;
    }

    public void SetHostilityInfo(HostilityInfoData newValue)
    {
        HostilityInfo = newValue;

        if (Character_ObserverView != null)
        {
            Character_ObserverView.HostilityInfoProp = HostilityInfo;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.HostilityInfoProp = HostilityInfo;
        }
    }

    public void SetMaxHealth(int newValue, bool resetCurrent)
    {
        // AUDIT: remember the unmodified value so MaxHealth stat modifiers scale from it (see ApplyVitalModifiers).
        _unmodifiedMaxHealth = newValue;
        float mult = BaseStatModifiers.ContainsKey(AptitudeStat.MaxHealth) ? GetStatMultiplier(AptitudeStat.MaxHealth) : 1f;
        SetMaxHealthRaw((int)MathF.Round(newValue * mult), resetCurrent);
    }

    private void SetMaxHealthRaw(int newValue, bool resetCurrent)
    {
        MaxHealth = new()
        {
            Value = newValue,
            Time = Shard.CurrentTime,
        };

        if (Character_ObserverView != null)
        {
            Character_ObserverView.MaxHealthProp = MaxHealth;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.MaxHealthProp = MaxHealth;
        }

        if (resetCurrent)
        {
            SetCurrentHealth(MaxHealth.Value);
        }
        else
        {
            SetCurrentHealth(Math.Min(MaxHealth.Value, CurrentHealth));
        }
    }

    public void SetMaxShields(int newValue, bool resetCurrent)
    {
        _unmodifiedMaxShields = newValue;
        float mult = BaseStatModifiers.ContainsKey(AptitudeStat.MaxShields) ? GetStatMultiplier(AptitudeStat.MaxShields) : 1f;
        SetMaxShieldsRaw((int)MathF.Round(newValue * mult), resetCurrent);
    }

    /// <summary>AUDIT: temporary absorb pool (AddAppendageHealthPool): raises max and current shields, negative removes it.</summary>
    public void AddBonusShields(int amount)
    {
        int newMax = Math.Max(0, MaxShields.Value + amount);
        int newCurrent = amount > 0 ? CurrentShields + amount : Math.Min(CurrentShields, newMax);
        SetMaxShieldsRaw(newMax, false);
        SetCurrentShields(newCurrent);
    }

    private void SetMaxShieldsRaw(int newValue, bool resetCurrent)
    {
        MaxShields = new()
        {
            Value = newValue,
            Time = Shard.CurrentTime,
        };

        if (Character_BaseController != null)
        {
            Character_BaseController.MaxShieldsProp = MaxShields;
        }

        if (resetCurrent)
        {
            SetCurrentShields(MaxShields.Value);
        }
        else
        {
            SetCurrentShields(Math.Min(MaxShields.Value, CurrentShields));
        }
    }

    public void SetCurrentHealth(int newValue)
    {
        CurrentHealth = Math.Min(Math.Max(0, newValue), MaxHealth.Value);
        byte pct = MaxHealth.Value > 0 ? (byte)(((float)CurrentHealth / MaxHealth.Value) * 100) : (byte)0;

        if (Character_ObserverView != null)
        {
            Character_ObserverView.CurrentHealthPctProp = pct;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.CurrentHealthProp = CurrentHealth;
        }
    }

    public void SetCurrentShields(int newValue)
    {
        CurrentShields = Math.Min(Math.Max(0, newValue), MaxShields.Value);

        if (Character_BaseController != null)
        {
            Character_BaseController.CurrentShieldsProp = CurrentShields;
        }
    }

    public void ConsumeEnergy(float amount)
    {
        float current = CurrentEnergy;
        float remaining = Math.Max(0f, current - amount);
        uint now = Shard.CurrentTime;
        float rechargeRate = EnergyParams.Recharge > 0 ? EnergyParams.Recharge : 156f;
        float neededRechargeSec = remaining / rechargeRate;
        uint newTime = now - EnergyParams.Delay - (uint)(neededRechargeSec * 1000f);
        EnergyParams = new EnergyParamsData
        {
            Max = EnergyParams.Max,
            Delay = EnergyParams.Delay,
            Recharge = EnergyParams.Recharge,
            Time = newTime
        };
        if (Character_BaseController != null)
        {
            Character_BaseController.EnergyParamsProp = EnergyParams;
        }
    }

    public void SetRespawnTimes(RespawnTimesData? newValue)
    {
        RespawnTimes = newValue;

        if (Character_ObserverView != null)
        {
            Character_ObserverView.RespawnTimesProp = RespawnTimes;
        }

        if (Character_BaseController != null)
        {
            Character_BaseController.RespawnTimesProp = RespawnTimes;
        }
    }

    public void SetGibVisualsInfo(uint gibVisualsId, uint time)
    {
        GibVisualsInfo = new GibVisuals { Id = gibVisualsId, Time = time };
        Character_ObserverView.GibVisualsIDProp = GibVisualsInfo;

        if (Character_BaseController != null)
        {
            Character_BaseController.GibVisualsIdProp = GibVisualsInfo;
        }
    }

    public bool TryGetGibVisualsId(out uint gibVisualsId)
    {
        gibVisualsId = 0;
        uint chassisId = CurrentLoadout?.ChassisID ?? 0;
        if (chassisId == 0)
        {
            return false;
        }

        var battleframe = SDBInterface.GetBattleframe(chassisId);
        if (battleframe == null || battleframe.GibsetId == 0)
        {
            return false;
        }

        gibVisualsId = battleframe.GibsetId;
        return true;
    }

    public byte GetDamageResponseId()
    {
        if (IsPlayerControlled)
        {
            uint chassisId = CurrentLoadout?.ChassisID ?? 0;
            if (chassisId != 0)
            {
                var battleframe = SDBInterface.GetBattleframe(chassisId);
                if (battleframe != null)
                {
                    return battleframe.DamageResponse;
                }
            }
        }
        else if (TypeId != 0)
        {
            var monsterInfo = SDBInterface.GetMonster(TypeId);
            if (monsterInfo != null)
            {
                return monsterInfo.DamageResponseId;
            }
        }

        return 0;
    }

    public ulong GetCurrentPermissionsValue()
    {
        ulong result = 0ul;
        foreach (var pair in CurrentPermissions)
        {
            if (pair.Value)
            {
                result += (ulong)pair.Key;
            }
        }

        return result;
    }

    public void AddTinyObject(TinyObjectData data)
    {
        uint index = GetFreeTinyIndex();
        if (index == InvalidIndex)
        {
            index = 0;
        }

        SetTinyObject(index, data);
    }

    public uint GetFreeTinyIndex()
    {
        InitTinyObjectView();
        return GetFreeIndexOfArrayProperty(Character_TinyObjectView, "TinyObjects", MaxTinyCount);
    }

    public void SetTinyObject(uint index, TinyObjectData data)
    {
        SetIndexOfArrayProperty(Character_TinyObjectView, "TinyObjects", index, data);
    }

    public void ClearTinyObject(uint index)
    {
        ClearIndexOfArrayProperty(Character_TinyObjectView, "TinyObjects", index);
    }

    public void SetInteractionTarget(IEntity target)
    {
        if (target != null)
        {
            LastInteractionTarget = target;
        }

        if (target == null)
        {
            CancelInteractionTimer();
            if (Emote.Id == 1111)
            {
                SetEmote(new EmoteData { Id = 0, Time = Shard?.CurrentTime ?? 0 });
            }
        }

        InteractionTarget = target;
    }

    internal static float FoldStatModifier(float value, ActiveStatModifier mod)
    {
        // AUDIT pass 8: Op 5 below 1 (e.g. "The Militant: Damage Taken -15%" = effect 12758 DamageTaken Ã—0.85, "Combat
        // Enhancer: -10% Damage taken" = 12341 Ã—0.9) is the mirror of Op 5 above 1: multiply, but not past the modifier's
        // own value (the strongest one wins). The cap test below only handled values above 1, so these reductions did
        // nothing at all.
        if (mod.HasCap && mod.Add == 0f && mod.Multi < 1f)
        {
            if (mod.Cap < value)
            {
                value = Math.Max(value * mod.Multi, mod.Cap);
            }

            return value;
        }

        if (mod.HasCap)
        {
            if (mod.Cap > value)
            {
                value = (value * mod.Multi) + mod.Add;
                if (value >= mod.Cap)
                {
                    value = mod.Cap;
                }
            }
        }
        else
        {
            value = (value * mod.Multi) + mod.Add;
        }

        return value;
    }

    private static Vector3 CalculateProjectileOrigin(Vector3 position, Quaternion orientation, bool crouching, Vector3 aimDirection, float standingHeight)
    {
        var muzzleBase = new Vector3(0.2f, 0.0f, standingHeight);
        if (crouching)
        {
            // PIN RECONSTRUCTION (bug fix, 21/09): crouch height used to be hardcoded to 1.08m -
            // exactly two thirds of the old fixed 1.62m standing height. Keep that same ratio now
            // that standing height can vary by character (see GetMuzzleBaseHeight above), instead
            // of clamping every crouching character to the same 1.08m regardless of how tall they
            // stand - which would reintroduce the same mismatch this fix removes for NPCs.
            muzzleBase.Z = standingHeight * (1.08f / 1.62f);
        }

        var muzzleBaseWorld = QuaternionEx.Transform(muzzleBase, QuaternionEx.Inverse(orientation)); // Match the characters orientation
        var muzzleOffset = new Vector3(aimDirection.X, aimDirection.Y, aimDirection.Z) * 0.1f; // Offset like a sphere based on aim
        var muzzleOffsetWorld = muzzleBaseWorld + muzzleOffset; // Apply offset to base in world
        return position + muzzleOffsetWorld; // Translate to character
    }

    /// <summary>
    ///     Estimates the velocity the character is starting to move at, based on the movement input
    ///     axes and modifiers of a sample, for use when the recorded velocity is near zero
    /// </summary>
    private Vector3 EstimateInputVelocity(MovementSample sample)
    {
        var magnitude = MathF.Sqrt((sample.HorizontalInput * sample.HorizontalInput) + (sample.VerticalInput * sample.VerticalInput));
        if (magnitude < 1f)
        {
            return Vector3.Zero;
        }

        var state = new MovementStateContainer { MovementStateValue = (ushort)sample.MovementState };
        float speed;

        uint chassisId = CurrentLoadout?.ChassisID ?? CurrentBattleframeSDBId;
        var frame = SDBInterface.GetBattleframe(chassisId);
        if (frame != null)
        {
            speed = state.Sprint ? frame.FastSpeed : state.Crouch ? (frame.NormalSpeed * frame.CrouchSpeedMult) : frame.NormalSpeed;
        }
        else
        {
            var monsterInfo = SDBInterface.GetMonster(TypeId);
            if (monsterInfo != null && monsterInfo.NormalSpeed > 0f)
            {
                speed = state.Sprint && monsterInfo.FastSpeed > 0f ? monsterInfo.FastSpeed : state.Crouch ? (monsterInfo.NormalSpeed * 0.5f) : monsterInfo.NormalSpeed;
            }
            else
            {
                speed = state.Sprint ? _fallbackSprintSpeed : state.Crouch ? _fallbackCrouchSpeed : _fallbackRunSpeed;
            }
        }

        // Match the orientation convention used by CalculateProjectileOrigin (local offset transformed by the inverse orientation)
        var forward = QuaternionEx.Transform(new Vector3(0f, 0f, 1f), QuaternionEx.Inverse(sample.Orientation));
        var right = QuaternionEx.Transform(new Vector3(1f, 0f, 0f), QuaternionEx.Inverse(sample.Orientation));
        var direction = (forward * (sample.VerticalInput / magnitude)) + (right * (sample.HorizontalInput / magnitude));
        return Vector3.Normalize(direction) * speed;
    }

    private static void BuildWeaponSlotDetails(ActiveWeaponDetails[,] cache, int index, uint weaponId, StatsData[] weaponAttributes)
    {
        if (weaponId == 0)
        {
            cache[index, 0] = ActiveWeaponDetails.Empty;
            cache[index, 1] = ActiveWeaponDetails.Empty;
            return;
        }

        var weaponDetails = SDBUtils.GetDetailedWeaponInfo(weaponId);
        if (weaponDetails == null)
        {
            cache[index, 0] = ActiveWeaponDetails.Empty;
            cache[index, 1] = ActiveWeaponDetails.Empty;
            return;
        }

        var attributes = weaponAttributes.ToDictionary(p => p.Id, p => p.Value);

        // Weapons missing the Weapon Spread attribute fall back to MinSpread/MaxSpread in WeaponSpreadProfile.Build.
        float? weaponAttributeSpread = attributes.TryGetValue((ushort)ItemAttributeId.WeaponSpread, out var spreadAttr) ? spreadAttr : null;
        float weaponAttributeRateOfFire = attributes.GetValueOrDefault((ushort)ItemAttributeId.RateOfFire, 1f);

        // Base/other are built for the active fire mode (Main or Alt/Underbarrel) with the
        // main weapon's Weapon Spread attribute scale, matching the client pipeline.
        float msPerBurstOverride = attributes.TryGetValue((ushort)ItemAttributeId.RateOfFire, out var rofAttr) ? rofAttr : 0f;

        var main = new ActiveWeaponDetails()
        {
            Weapon = weaponDetails.Main,
            WeaponId = weaponId,
            SpreadProfile = WeaponSpreadProfile.Build(weaponDetails.Main, weaponId, weaponAttributeSpread, weaponDetails.Main.MaxSpread, msPerBurstOverride),
            RateOfFire = weaponAttributeRateOfFire,
            Attributes = attributes,
        };

        cache[index, 0] = main;
        cache[index, 1] = weaponDetails.Alt != null
            ? new ActiveWeaponDetails()
            {
                Weapon = weaponDetails.Alt,
                WeaponId = weaponId,
                SpreadProfile = WeaponSpreadProfile.Build(weaponDetails.Alt, weaponId, weaponAttributeSpread, weaponDetails.Main.MaxSpread, msPerBurstOverride),
                RateOfFire = weaponAttributeRateOfFire,
                Attributes = attributes,
            }
            : main;
    }

    private bool IsAltFireMode()
    {
        return FireMode_0.Mode != 0 || FireMode_1.Mode != 0;
    }

    private void UpdateCombinedCombatFlags()
    {
        CombatFlagsData.CharacterCombatFlags combined = 0;
        foreach (var f in _activeCombatFlags)
        {
            combined |= f;
        }

        SetCombatFlags(new CombatFlagsData { Value = combined, Time = unchecked((uint)(Shard.CurrentTime + ClientClockOffset)) });
    }

    private void RebuildWeaponDetailsCache(CharacterLoadout loadout)
    {
        var cache = new ActiveWeaponDetails[3, 2];
        cache[0, 0] = ActiveWeaponDetails.Empty;
        cache[0, 1] = ActiveWeaponDetails.Empty;

        BuildWeaponSlotDetails(cache, 1, loadout.SlottedItems.GetValueOrDefault(LoadoutSlotType.Primary), loadout.GetPrimaryWeaponAttributes());
        BuildWeaponSlotDetails(cache, 2, loadout.SlottedItems.GetValueOrDefault(LoadoutSlotType.Secondary), loadout.GetSecondaryWeaponAttributes());

        _weaponDetailsCache = cache;
    }

    private void InitTinyObjectView()
    {
        if (Character_TinyObjectView != null)
        {
            return;
        }

        Character_TinyObjectView = new TinyObjectView();
    }

    private void SetIndexOfArrayProperty(IAeroViewInterface view, string propertyName, uint index, object data)
    {
        view.GetType().GetProperty($"{propertyName}_{index}Prop")?.SetValue(view, data, null);
    }

    private void ClearIndexOfArrayProperty(IAeroViewInterface view, string propertyName, uint index)
    {
        view.GetType().GetProperty($"{propertyName}_{index}Prop")?.SetValue(view, null, null);
    }

    private uint GetFreeIndexOfArrayProperty(IAeroViewInterface view, string propertyName, uint max)
    {
        uint firstFreeIndex = InvalidIndex;
        for (byte i = 0; i < max; i++)
        {
            var obj = view.GetType().GetProperty($"{propertyName}_{i}Prop")?.GetValue(view);
            if (obj == null)
            {
                if (firstFreeIndex == InvalidIndex)
                {
                    firstFreeIndex = i;
                    break;
                }
            }
        }

        return firstFreeIndex;
    }

    private bool IsArrayPropertyEmpty(IAeroViewInterface view, string propertyName, uint max)
    {
        bool result = false;
        for (byte i = 0; i < max; i++)
        {
            var obj = view.GetType().GetProperty($"{propertyName}_{i}Prop")?.GetValue(view);
            if (obj != null)
            {
                result = true;
                break;
            }
        }

        return result;
    }

    private void InitFields()
    {
        Position = new Vector3();
        Orientation = Quaternion.Identity;
        Velocity = new Vector3();
        AimDirection = new Vector3(0.70707911253f, 0.707134246826f, 0.000504541851114f); // Look kinda forward instead of up
        MovementState = 0x1000;
        MovementShortTime = Shard.CurrentShortTime;

        Alive = true;
        TimeSinceLastJump = 0;
        IsAirborne = false;

        var emptyVisuals = new VisualsBlock
        {
            Decals = [],
            Gradients = [],
            Colors = [],
            Palettes = [],
            Patterns = [],
            OrnamentGroupIds = [],
            CziMapAssetIds = [],
            MorphWeights = [],
            Overlays = []
        };

        StaticInfo = new StaticInfoData
        {
            DisplayName = string.Empty,
            UniqueName = string.Empty,
            ArmyTag = string.Empty,
            HeadAccessories = [],
            Visuals = emptyVisuals
        };
        CharacterState = new CharacterStateData { State = CharacterStateData.CharacterStatus.Living, Time = Shard.CurrentTime };
        HostilityInfo = new HostilityInfoData { Flags = 0 | HostilityInfoData.HostilityFlags.Faction, FactionId = 1 };
        SetMaxShields(0, true);
        SetMaxHealth(19192, true);
        GibVisualsInfo = new GibVisuals { Id = 0, Time = Shard.CurrentTime };
        ProcessDelay = new ProcessDelayData { Unk1 = 30721, Unk2 = 236 };
        Emote = new EmoteData { Id = 0, Time = 0 };
        DockedParams = new DockedParamsData { Unk1 = new EntityId { Backing = 0 }, Unk2 = Vector3.Zero, Unk3 = 0 };
        AssetOverrides = new AssetOverridesField { Ids = [] };
        VisualOverrides = new VisualOverridesField { Data = [] };
        CurrentEquipment = new EquipmentData
        {
            Chassis = new SlottedItem { Modules = [], Visuals = emptyVisuals },
            Backpack = new SlottedItem { Modules = [], Visuals = emptyVisuals },
            PrimaryWeapon = new SlottedWeapon { Item = new SlottedItem { Modules = [], Visuals = emptyVisuals } },
            SecondaryWeapon = new SlottedWeapon { Item = new SlottedItem { Modules = [], Visuals = emptyVisuals } }
        };
        CharacterStats = new CharacterStatsData
        {
            ItemAttributes =
            [
                new() { Id = 5, Value = 156.414169f }, new() { Id = 6, Value = 1037.8347f }, new() { Id = 7, Value = 177.44128f }, new() { Id = 12, Value = 16.250000f }, new() { Id = 35, Value = 300 },
                new() { Id = 36, Value = 250 }, new() { Id = 37, Value = 2.092090f }, new() { Id = 142, Value = 12.55f }, new() { Id = 143, Value = 1136 }, new() { Id = 144, Value = 18.433180f },
                new() { Id = 173, Value = 10 }, new() { Id = 186, Value = 11.40f }, new() { Id = 959, Value = 1 }, new() { Id = 1050, Value = 34.5f }, new() { Id = 1051, Value = 13.824884f },
                new() { Id = 1052, Value = 5.5f }, new() { Id = 1121, Value = 150 }, new() { Id = 1146, Value = 10.0f }, new() { Id = 1367, Value = 85 }, new() { Id = 1368, Value = 100 },
                new() { Id = 1370, Value = 65 }, new() { Id = 1371, Value = 120 }, new() { Id = 1372, Value = 140 }, new() { Id = 1377, Value = 140.531250f }, new() { Id = 1395, Value = 75 },
                new() { Id = 1419, Value = 32.769249f }, new() { Id = 1420, Value = 16901.744141f }, new() { Id = 1439, Value = 15279.667969f }, new() { Id = 1451, Value = 681 },
                new() { Id = 1583, Value = 1 }, new() { Id = 1620, Value = 5049.767090f }, new() { Id = 1622, Value = 8 }, new() { Id = 1733, Value = 1.800000f }, new() { Id = 1736, Value = 60 },
                new() { Id = 1737, Value = 5486.919434f }, new() { Id = 1746, Value = 9.320923f }, new() { Id = 1785, Value = 1.084000f }, new() { Id = 1835, Value = 5932.512207f },
                new() { Id = 1904, Value = 4 }, new() { Id = 1905, Value = 2 }, new() { Id = 1987, Value = 8 }, new() { Id = 2034, Value = 22 }, new() { Id = 2037, Value = 9887.518555f },
                new() { Id = 2039, Value = 9 }, new() { Id = 2042, Value = 12.252850f }
            ],
            Unk1 = 0,
            WeaponA = [],
            Unk2 = 0,
            WeaponB = [],
            Unk3 = 0,
            AttributeCategories1 = [],
            AttributeCategories2 = []
        };

        EnergyParams = new EnergyParamsData { Max = 1000.0f, Delay = 500, Recharge = 156.0f, Time = Shard.CurrentTime };
        ScopeBubble = new ScopeBubbleInfoData { Layer = 0, Unk2 = 0 };
        SpawnPose = new CharacterSpawnPose
        {
            Time = Shard.CurrentTime,
            Position = Position,
            Rotation = Orientation,
            AimDirection = AimDirection,
            Velocity = Velocity,
            MovementState = 0x1400,
            Unk1 = 0,
            Unk2 = 0,
            JetpackEnergy = 0x639c,
            AirGroundTimer = 0,
            JumpTimer = 0,
            HaveDebugData = 0
        };

        EffectsFlags = 0;
        FireMode_0 = new FireModeData { Mode = 0, Time = Shard.CurrentTime };
        FireMode_1 = new FireModeData { Mode = 0, Time = Shard.CurrentTime };
        WeaponIndex = new WeaponIndexData { Index = 0, Unk1 = 1, Unk2 = 0, Time = Shard.CurrentTime };

        PermissionFlags = new PermissionFlagsData
        {
            Time = Shard.CurrentTime,
            Value = (PermissionFlagsData.CharacterPermissionFlags)GetCurrentPermissionsValue(),
        };
    }

    private void InitControllers()
    {
        Character_BaseController = new BaseController
        {
            TimePlayedProp = TimePlayed,
            CurrentWeightProp = 0,
            EncumberedWeightProp = Systems.Transactions.InventoryCapacity.EncumberedBase,
            AuthorizedTerminalProp = AuthorizedTerminal,
            PingTimeProp = 0, // Shard.CurrentTime,
            StaticInfoProp = StaticInfo,
            SpawnTimeProp = Shard.CurrentTime,
            VisualOverridesProp = VisualOverrides,
            CurrentEquipmentProp = CurrentEquipment,
            SelectedLoadoutProp = SelectedLoadout,
            SelectedLoadoutIsPvPProp = 0,
            GibVisualsIdProp = GibVisualsInfo,
            SpawnPoseProp = SpawnPose,
            ProcessDelayProp = ProcessDelay,
            SpectatorModeProp = 0,
            CinematicCameraProp = null,
            CharacterStateProp = CharacterState,
            HostilityInfoProp = HostilityInfo,
            PersonalFactionStanceProp = null,
            CurrentHealthProp = CurrentHealth,
            CurrentShieldsProp = CurrentShields,
            MaxShieldsProp = MaxShields,
            MaxHealthProp = MaxHealth,
            CurrentDurabilityPctProp = 100,
            EnergyParamsProp = EnergyParams,
            CharacterStatsProp = CharacterStats,
            EmoteIDProp = Emote,
            AttachedToProp = null,
            SnapMountProp = 0,
            SinFlagsProp = 0,
            SinFlagsPrivateProp = 0,
            SinFactionsAcquiredByProp = null,
            SinTeamsAcquiredByProp = null,
            ArmyGUIDProp = ArmyGUID,
            ArmyIsOfficerProp = ArmyIsOfficer,
            EncounterPartyTupleProp = null,
            DockedParamsProp = DockedParams,
            LookAtTargetProp = null,
            ZoneUnlocksProp = 0,
            RegionUnlocksProp = 0,
            ChatPartyLeaderIdProp = new EntityId { Backing = 0 },
            ScopeBubbleInfoProp = ScopeBubble,
            CarryableObjects_0Prop = null,
            CarryableObjects_1Prop = null,
            CarryableObjects_2Prop = null,
            CachedAssetsProp = null,
            RespawnTimesProp = null,
            ProgressionXpProp = ProgressionXp,
            PermanentStatusEffectsProp = new PermanentStatusEffectsData { Effects = [] },
            XpBoostModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            XpPermanentModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            XpZoneModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            XpVipModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            XpEventModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ResourceBoostModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ResourcePermanentModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ResourceZoneModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ResourceVipModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ResourceEventModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            MoneyBoostModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            MoneyPermanentModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            MoneyZoneModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            MoneyVipModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            MoneyEventModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ReputationBoostModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ReputationPermanentModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ReputationZoneModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ReputationVipModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            ReputationEventModifierProp = new StatModifierData { ModifierId = 0, StatValue = 0.0f },
            WalletProp = new WalletData { Beans = RedBeans, Epoch = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds() },
            LoyaltyProp = new LoyaltyData { Current = 0, Lifetime = 0, Tier = 0 },
            LevelProp = (byte)CurrentLevel,
            EffectiveLevelProp = (byte)(CurrentLoadout?.EffectiveLevel ?? (int)CurrentLevel),
            LevelResetCountProp = 0,
            OldestDeployablesProp = new OldestDeployablesField { Data = [] },
            PerkRespecsProp = 0,
            ArcStatusProp = null,
            LeaveZoneTimeProp = null,
            ChatMuteStatusProp = 0,
            TimedDailyRewardProp = new TimedDailyRewardData
                                {
                                    Stage = 0,
                                    State = 0,
                                    RollNumber = 0,
                                    MaxRolls = 0,
                                    CountdownToTime = 0
                                },
            TimedDailyRewardResultProp = null,
            SinCardTypeProp = 0,
            SinCardFields_0Prop = null,
            SinCardFields_1Prop = null,
            SinCardFields_2Prop = null,
            SinCardFields_3Prop = null,
            SinCardFields_4Prop = null,
            SinCardFields_5Prop = null,
            SinCardFields_6Prop = null,
            SinCardFields_7Prop = null,
            SinCardFields_8Prop = null,
            SinCardFields_9Prop = null,
            SinCardFields_10Prop = null,
            SinCardFields_11Prop = null,
            SinCardFields_12Prop = null,
            SinCardFields_13Prop = null,
            SinCardFields_14Prop = null,
            SinCardFields_15Prop = null,
            SinCardFields_16Prop = null,
            SinCardFields_17Prop = null,
            SinCardFields_18Prop = null,
            SinCardFields_19Prop = null,
            SinCardFields_20Prop = null,
            SinCardFields_21Prop = null,
            SinCardFields_22Prop = null,
            AssetOverridesProp = AssetOverrides,
            FriendCountProp = 0, // :'(
            CAISStatusProp = new CAISStatusData { State = CAISStatusData.CAISState.None, Elapsed = 0 },
            ScalingLevelProp = 0,
            PvPRankProp = 0,
            PvPRankPointsProp = 0,
            PvPTokensProp = 0,
            BountyPointsLastClaimedProp = 0,
            EliteLevelProp = 1
        };

        Character_CombatController = new CombatController
        {
            RunSpeedMultProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            FwdRunSpeedMultProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            JumpHeightMultProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            AirControlMultProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            ThrustStrengthMultProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            ThrustAirControlProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            FrictionProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            AmmoConsumptionProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            MaxTurnRateProp = new StatMultiplierData { Value = 0.0f, Time = Shard.CurrentTime },
            TurnSpeedProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            TimeDilationProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            FireRateModifierProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            AccuracyModifierProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            GravityMultProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            AirResistanceMultProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            WeaponChargeupModProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            WeaponDamageDealtModProp = new StatMultiplierData { Value = 1.0f, Time = Shard.CurrentTime },
            FireMode_0Prop = FireMode_0,
            FireMode_1Prop = FireMode_1,
            WeaponIndexProp = WeaponIndex,
            WeaponFireBaseTimeProp = new WeaponFireBaseTimeData { ChangeTime = 0, Unk = 0 },
            WeaponAgilityModProp = 1.0f,
            CombatFlagsProp = new CombatFlagsData { Value = 0, Time = Shard.CurrentTime },
            PermissionFlagsProp = PermissionFlags,
            NemesesProp = new NemesesData { Values = [] },
            SuperChargeProp = new SuperChargeData { Value = 100, Op = 0 }
        };
        Character_MissionAndMarkerController = new MissionAndMarkerController();
        Character_LocalEffectsController = new LocalEffectsController();
    }

    private void InitViews()
    {
        Character_ObserverView = new ObserverView
        {
            StaticInfoProp = StaticInfo,
            SpawnTimeProp = Shard.CurrentTime,
            EffectsFlagsProp = EffectsFlags,
            GibVisualsIDProp = GibVisualsInfo,
            ProcessDelayProp = ProcessDelay,
            CharacterStateProp = CharacterState,
            HostilityInfoProp = HostilityInfo,
            PersonalFactionStanceProp = null,
            CurrentHealthPctProp = 100,
            MaxHealthProp = MaxHealth,
            EmoteIDProp = Emote,
            AttachedToProp = null,
            SnapMountProp = 0,
            SinFlagsProp = 0,
            SinFactionsAcquiredByProp = null,
            SinTeamsAcquiredByProp = null,
            ArmyGUIDProp = 0,
            OwnerIdProp = Owner?.EntityId ?? 0,
            NPCTypeProp = 0,
            DockedParamsProp = DockedParams,
            LookAtTargetProp = null,
            WaterLevelAndDescProp = 0,
            CarryableObjects_0Prop = null,
            CarryableObjects_1Prop = null,
            CarryableObjects_2Prop = null,
            RespawnTimesProp = null,
            SinCardTypeProp = 0,
            SinCardFields_0Prop = null,
            SinCardFields_1Prop = null,
            SinCardFields_2Prop = null,
            SinCardFields_3Prop = null,
            SinCardFields_4Prop = null,
            SinCardFields_5Prop = null,
            SinCardFields_6Prop = null,
            SinCardFields_7Prop = null,
            SinCardFields_8Prop = null,
            SinCardFields_9Prop = null,
            SinCardFields_10Prop = null,
            SinCardFields_11Prop = null,
            SinCardFields_12Prop = null,
            SinCardFields_13Prop = null,
            SinCardFields_14Prop = null,
            SinCardFields_15Prop = null,
            SinCardFields_16Prop = null,
            SinCardFields_17Prop = null,
            SinCardFields_18Prop = null,
            SinCardFields_19Prop = null,
            SinCardFields_20Prop = null,
            SinCardFields_21Prop = null,
            SinCardFields_22Prop = null,
            AssetOverridesProp = AssetOverrides
        };
        Character_EquipmentView = new EquipmentView
        {
            VisualOverridesProp = VisualOverrides,
            CurrentEquipmentProp = CurrentEquipment,
            LevelProp = (byte)CurrentLevel,
            EffectiveLevelProp = (byte)(CurrentLoadout?.EffectiveLevel ?? (int)CurrentLevel),
            CurrentDurabilityPctProp = 100,
            CharacterStatsProp = CharacterStats,
            ScalingLevelProp = CurrentLevel,
            PvPRankProp = 0,
            EliteLevelProp = 0
        };
        Character_CombatView = new CombatView
        {
            FireMode_0Prop = FireMode_0,
            FireMode_1Prop = FireMode_1,
            WeaponIndexProp = WeaponIndex,
            WeaponAgilityModProp = 1.0f,
            CombatFlagsProp = new CombatFlagsData { Value = 0, Time = Shard.CurrentTime },
            MimicParentProp = new EntityId { Backing = 0 },
            MimicOffsetProp = Vector3.Zero,

            ClipEmptyBeginProp = Shard.CurrentTime,
            ClipEmptyEndProp = Shard.CurrentTime,
            WeaponBurstFiredProp = Shard.CurrentTime,
            WeaponBurstEndedProp = Shard.CurrentTime,
            WeaponBurstCancelledProp = Shard.CurrentTime,
            WeaponReloadedProp = Shard.CurrentTime,
            WeaponReloadCancelledProp = Shard.CurrentTime,
            AbilityCooldownEndMs_0Prop = Shard.CurrentTime,
            AbilityCooldownEndMs_1Prop = Shard.CurrentTime,
            AbilityCooldownEndMs_2Prop = Shard.CurrentTime,
            AbilityCooldownEndMs_3Prop = Shard.CurrentTime,
            EquipmentLoadTimeProp = Shard.CurrentTime,
            Ammo_0Prop = 88,
            Ammo_1Prop = 88,
            AltAmmo_0Prop = 52,
            AltAmmo_1Prop = 52,
        };
        Character_MovementView = new MovementView
        {
            MovementProp = new AeroMessages.GSS.Character.MovementData
            {
                Position = Position,
                Rotation = Orientation,
                Aim = AimDirection,
                MovementState = (ushort)MovementState,
                Time = Shard.CurrentTime
            }
        };
    }

    public void RefreshMovementView()
    {
        Character_MovementView.MovementProp = new MovementData
        {
            Position = Position,
            Rotation = Orientation,
            Aim = AimDirection,
            MovementState = (ushort)MovementState,
            Time = Shard.CurrentTime
        };
    }

    private void RefreshAllStatusEffects()
    {
        for (int i = 0; i < 32; i++)
        {
            var sourceTime = GetType().GetProperty($"StatusEffectsChangeTime_{i}")?.GetValue(this);
            var sourceData = GetType().GetProperty($"StatusEffects_{i}")?.GetValue(this);

            Character_CombatView.GetType().GetProperty($"StatusEffectsChangeTime_{i}Prop")?.SetValue(Character_CombatView, sourceTime, null);
            Character_CombatView.GetType().GetProperty($"StatusEffects_{i}Prop")?.SetValue(Character_CombatView, sourceData, null);

            if (Character_CombatController != null)
            {
                Character_CombatController.GetType().GetProperty($"StatusEffectsChangeTime_{i}Prop")?.SetValue(Character_CombatController, sourceTime, null);
                Character_CombatController.GetType().GetProperty($"StatusEffects_{i}Prop")?.SetValue(Character_CombatController, sourceData, null);
            }
        }
    }

    private void SetMapMarker(byte index, PersonalMapMarkerData? data)
    {
        Character_MissionAndMarkerController?.GetType().GetProperty($"PersonalMapMarkers_{index}Prop")
                                            ?.SetValue(Character_MissionAndMarkerController, data);
    }

    public class ActiveWeaponDetails
    {
        public static readonly ActiveWeaponDetails Empty = new()
        {
            Weapon = null,
            WeaponId = 0,
            SpreadProfile = default,
            RateOfFire = 0,
            Attributes = [],
        };

        public WeaponTemplateResult? Weapon;
        public uint WeaponId;
        public WeaponSpreadProfile SpreadProfile;
        public float RateOfFire;
        public Dictionary<ushort, float> Attributes = [];

        public bool IsEmpty => Weapon == null;

        public string DisplayName => Weapon?.DebugName ?? "(not a weapon)";

        public float Spread => SpreadProfile.OtherSpreadPct;
    }
}
