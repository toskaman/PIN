#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Vehicle;
using GameServer.Enums;
using Serilog;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
/// Crashed LGV world event, rebuilt in round 6 (2026-09-28) from the prod-1962 SDB (research/testing/ROUND6_RESEARCH_20260928.md).
/// <para>
/// A stalled LGV (deployable 738, interaction 2 s) is announced by the SIN ("It looks like there is a stalled LGV in your
/// vicinity", dialog 11048). Interacting with it starts one of the two variants the achievements name:
/// </para>
/// <list type="bullet">
/// <item><b>Defend</b> ("Defend a Crashed LGV"): the SIN sends a Data-Worm (deployable 744, 4000 hit points, dialogs
/// 11049/11051) that extracts the LGV's hard drive while bandit waves attack it; "We're halfway there" (11052), "Only one
/// minute left" (11053); success 11055, failure when the worm dies 11054.</item>
/// <item><b>Courier</b> ("Courier a Crashed LGV"): the bike "doesn't look too banged up" and "was en route to deliver a
/// hard-locked parcel" (11138→11139); the player rides the Courier Cycle (vehicle 38) to the destination before the timer
/// ends. Delivery: "they've just credited our account" (11140→11339→11340 "Self-destruct imminent"→11341 "get off that
/// bike") and the bike self-destructs; timeout 11141/11142; bike lost 11172.</item>
/// </list>
/// Reconstruction values (no retail number found): extraction time (180 s, the dialogs require &gt; 120 s), bandit waves,
/// variant split, courier time limit, rewards.
/// </summary>
public class CrashedLgv : BaseEncounter, ICanTimeout, IInteractionHandler
{
    public static readonly uint[] BanditMonsterIds = [1304, 1304, 2407, 2407];

    /// <summary>SDB 85679 "1-Use Cobra LGV" - the single-use Cobra the player guide names as a possible reward.</summary>
    public const uint OneUseCobraLgvSdbId = 85679;

    public const ushort WreckDeployableId = 738;
    public const ushort DataWormDeployableId = 744;
    public const ushort CourierCycleVehicleId = 38;
    public const ushort MapMarkerType = 25;
    public const uint TitleTextId = 150809;

    /// <summary>Daily mission 435 "DAILY: Bike Shop - Complete a Crashed LGV event".</summary>
    public const uint DailyBikeShopMissionId = 435;

    public const uint DialogStalledLgv = 11048;
    public const uint DialogSendingWorm = 11049;
    public const uint DialogWormWorking = 11051;
    public const uint DialogHalfway = 11052;
    public const uint DialogOneMinuteLeft = 11053;
    public const uint DialogWormDead = 11054;
    public const uint DialogExtractionComplete = 11055;
    public const uint DialogCourierStart = 11138;
    public const uint DialogCourierDelivered = 11140;
    public const uint DialogCourierOutOfTime = 11141;
    public const uint DialogSelfDestruct = 11142;
    public const uint DialogLostTheLgv = 11172;

    private static readonly ILogger Logger = Log.ForContext<CrashedLgv>();

    private readonly DeployableEntity? _wreck;
    private DeployableEntity? _worm;
    private VehicleEntity? _bike;
    private INetworkPlayer? _courier;
    private ulong _lastUpdate;
    private ulong _lastWaveAt;
    private ulong _courierDeadline;
    private ulong _cleanupAt;
    private bool _saidHalfway;
    private bool _saidOneMinute;

    public CrashedLgv(
        IShard shard,
        ulong entityId,
        HashSet<INetworkPlayer>? participants,
        Vector3 wreckPosition,
        uint lifetimeSeconds = 300)
        : base(shard, entityId, participants ?? [])
    {
        WreckPosition = wreckPosition;
        WormHealth = MaxWormHealth;
        _lastUpdate = Shard.CurrentTimeLong;

        try
        {
            _wreck = Shard.EntityMan?.SpawnDeployable(WreckDeployableId, wreckPosition, Quaternion.Identity);
            if (_wreck != null)
            {
                _wreck.Encounter = new EncounterComponent { EncounterId = entityId, Instance = this, Events = EncounterComponent.Event.Interaction };
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "CrashedLgv {EncounterId}: could not spawn the wreck deployable", entityId);
        }

        PlayDialog(DialogStalledLgv);
        Shard.EncounterMan?.SetRemainingLifetime(this, lifetimeSeconds * 1000);
        Shard.EncounterMan?.StartUpdatingEncounter(this);
    }

    public CrashedLgv(IShard shard, ulong entityId, HashSet<INetworkPlayer>? participants)
        : this(shard, entityId, participants, Vector3.Zero, 300)
    {
    }

    public enum LgvPhase
    {
        Stalled,
        Extracting,
        Courier,
        Done,
    }

    public enum LgvVariant
    {
        None,
        Defend,
        Courier,
    }

    /// <summary>Chance that interacting starts the courier variant instead of the data-worm defense (reconstruction: 50/50).</summary>
    public static double CourierChance { get; set; } = 0.5;

    /// <summary>Per-participant chance of the 1-Use Cobra LGV on success (reconstruction value).</summary>
    public static double CobraRewardChance { get; set; } = 0.1;

    /// <summary>Random source (replaceable for deterministic tests).</summary>
    public static Func<double> Roll { get; set; } = Random.Shared.NextDouble;

    public Vector3 WreckPosition { get; }

    public LgvPhase Phase { get; private set; } = LgvPhase.Stalled;

    public LgvVariant Variant { get; private set; } = LgvVariant.None;

    public bool IsCompleted { get; private set; }

    public bool Succeeded { get; private set; }

    public DeployableEntity? Wreck => _wreck;

    public DeployableEntity? DataWorm => _worm;

    public VehicleEntity? Bike => _bike;

    // --- Defend variant -------------------------------------------------------------------------------------------

    /// <summary>SDB deployable 744 "Data-Worm" start_hitpoints.</summary>
    public float MaxWormHealth { get; init; } = 4000f;

    public float WormHealth { get; private set; }

    /// <summary>Extraction duration; "We're halfway there" must come before "Only one minute left", so &gt; 120 s.</summary>
    public float ExtractSeconds { get; init; } = 180f;

    /// <summary>Extraction progress 0..1.</summary>
    public float ExtractProgress { get; private set; }

    public int MaxWaves { get; init; } = 4;

    public int CurrentWave { get; private set; }

    public float AttackRadius { get; init; } = 25f;

    public float DamagePerBanditPerSecond { get; init; } = 25f;

    public float WaveIntervalSeconds { get; init; } = 40f;

    public List<ulong> ActiveWaveMobIds { get; } = [];

    // --- Courier variant ------------------------------------------------------------------------------------------

    public Vector3 Destination { get; private set; }

    public float DeliverRadius { get; init; } = 20f;

    /// <summary>A destination is an outpost at least this far from the wreck (else a point this far away).</summary>
    public float MinCourierDistance { get; init; } = 150f;

    public float CourierSpeed { get; init; } = 12f;

    /// <summary>"Self-destruct imminent" plays after the delivery dialog; the bike is removed after this delay.</summary>
    public float SelfDestructSeconds { get; init; } = 12f;

    // --- Rewards (reconstruction values) -------------------------------------------------------------------------

    public uint RewardXp { get; init; } = 2500;

    public uint RewardCrystite { get; init; } = 800;

    public void OnInteraction(BaseEntity actingEntity, BaseEntity target)
    {
        if (Phase != LgvPhase.Stalled || actingEntity is not CharacterEntity { Player: INetworkPlayer player })
        {
            return;
        }

        Begin(player, Roll() < CourierChance ? LgvVariant.Courier : LgvVariant.Defend);
    }

    /// <summary>Starts a variant for <paramref name="player"/> (the interaction entry point; public for tests and admin).</summary>
    public void Begin(INetworkPlayer player, LgvVariant variant)
    {
        if (Phase != LgvPhase.Stalled || variant == LgvVariant.None)
        {
            return;
        }

        Participants.Add(player);
        Variant = variant;
        _lastUpdate = Shard.CurrentTimeLong;
        if (variant == LgvVariant.Defend)
        {
            StartDefend();
        }
        else
        {
            StartCourier(player);
        }
    }

    public override void OnUpdate(ulong currentTime)
    {
        if (Phase == LgvPhase.Done)
        {
            if (currentTime >= _cleanupAt)
            {
                End();
            }

            return;
        }

        float dt = currentTime > _lastUpdate ? (currentTime - _lastUpdate) / 1000f : 0f;
        _lastUpdate = currentTime;
        EnrollNearbyPlayers();

        if (Phase == LgvPhase.Extracting)
        {
            UpdateDefend(currentTime, dt);
        }
        else if (Phase == LgvPhase.Courier)
        {
            UpdateCourier(currentTime);
        }
    }

    public void OnTimeOut()
    {
        if (IsCompleted)
        {
            End();
            return;
        }

        if (Phase == LgvPhase.Stalled)
        {
            Logger.Information("CrashedLgv {EncounterId}: nobody investigated the stalled LGV", EntityId);
            Finish(false, 0);
            return;
        }

        Logger.Information("CrashedLgv {EncounterId} timed out in phase {Phase}", EntityId, Phase);
        if (Phase == LgvPhase.Courier)
        {
            PlayDialog(DialogCourierOutOfTime);
            PlayDialog(DialogSelfDestruct);
        }

        Finish(false, 0);
    }

    public override void OnSuccess() => Finish(true, Variant == LgvVariant.Courier ? SelfDestructSeconds : 0);

    public override void OnFailure() => Finish(false, 0);

    private void StartDefend()
    {
        Phase = LgvPhase.Extracting;
        PlayDialog(DialogSendingWorm);
        try
        {
            _worm = Shard.EntityMan?.SpawnDeployable(DataWormDeployableId, WreckPosition + new Vector3(2f, 0f, 0f), Quaternion.Identity);
            _worm?.SetMaxHealth((int)MaxWormHealth);
            _worm?.SetCurrentHealth((int)MaxWormHealth);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "CrashedLgv {EncounterId}: could not spawn the data-worm", EntityId);
        }

        PlayDialog(DialogWormWorking);
        Shard.EncounterMan?.SetRemainingLifetime(this, (uint)((ExtractSeconds + 60f) * 1000));
        SpawnNextWave(Shard.CurrentTimeLong);
    }

    private void UpdateDefend(ulong currentTime, float dt)
    {
        PruneDeadMobs();

        // Real damage dealt to the worm deployable counts as well as the bandits' siege model.
        if (_worm != null && _worm.CurrentHealth < WormHealth)
        {
            WormHealth = _worm.CurrentHealth;
        }

        int attackers = CountAttackersNearWorm();
        if (attackers > 0 && dt > 0)
        {
            WormHealth = Math.Max(0f, WormHealth - (attackers * DamagePerBanditPerSecond * dt));
            _worm?.SetCurrentHealth((int)WormHealth);
        }

        if (WormHealth <= 0f)
        {
            PlayDialog(DialogWormDead);
            Logger.Information("CrashedLgv {EncounterId}: data-worm destroyed", EntityId);
            Finish(false, 0);
            return;
        }

        if (dt > 0)
        {
            ExtractProgress = Math.Min(1f, ExtractProgress + (dt / ExtractSeconds));
        }

        if (!_saidHalfway && ExtractProgress >= 0.5f)
        {
            _saidHalfway = true;
            PlayDialog(DialogHalfway);
        }

        if (!_saidOneMinute && (1f - ExtractProgress) * ExtractSeconds <= 60f)
        {
            _saidOneMinute = true;
            PlayDialog(DialogOneMinuteLeft);
        }

        if (CurrentWave < MaxWaves && (ActiveWaveMobIds.Count == 0 || currentTime >= _lastWaveAt + (ulong)(WaveIntervalSeconds * 1000)))
        {
            SpawnNextWave(currentTime);
        }

        if (ExtractProgress >= 1f)
        {
            PlayDialog(DialogExtractionComplete);
            OnSuccess();
        }
    }

    private void StartCourier(INetworkPlayer player)
    {
        Phase = LgvPhase.Courier;
        _courier = player;
        PlayDialog(DialogCourierStart);

        if (_wreck != null)
        {
            Shard.EntityMan?.Remove(_wreck);
        }

        try
        {
            _bike = Shard.EntityMan?.SpawnVehicle(CourierCycleVehicleId, WreckPosition, Quaternion.Identity, player.CharacterEntity, true);
            if (_bike != null && player.CharacterEntity != null)
            {
                _bike.AddOccupant(player.CharacterEntity);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "CrashedLgv {EncounterId}: could not spawn the courier cycle", EntityId);
            _bike = null;
        }

        Destination = ChooseDestination();
        float distance = Vector3.Distance(WreckPosition, Destination);
        float limitSeconds = Math.Clamp((distance / CourierSpeed) + 30f, 90f, 300f);
        _courierDeadline = Shard.CurrentTimeLong + (ulong)(limitSeconds * 1000);
        Shard.EncounterMan?.SetRemainingLifetime(this, (uint)((limitSeconds + 5f) * 1000));

        player.CharacterEntity?.AddMapMarker(
            EntityId,
            new PersonalMapMarkerData
            {
                EncounterId = AeroEntityId,
                EncounterMarkerId = new EntityId { Backing = AeroEntityId.Backing, ControllerId = Controller.Generic },
                TitleId = TitleTextId,
                HasDuration = 0,
                Position = Destination,
                MarkerType = MapMarkerType,
            });
        Logger.Information("CrashedLgv {EncounterId}: courier run to {Destination} ({Distance:F0} m, {Limit:F0} s)", EntityId, Destination, distance, limitSeconds);
    }

    private void UpdateCourier(ulong currentTime)
    {
        if (_bike != null && (Shard.Entities == null || !Shard.Entities.ContainsKey(_bike.EntityId) || _bike.CurrentHealth == 0 && _bike.MaxHealth > 0))
        {
            PlayDialog(DialogLostTheLgv);
            Logger.Information("CrashedLgv {EncounterId}: courier cycle lost", EntityId);
            _bike = null;
            Finish(false, 0);
            return;
        }

        bool delivered = Participants.Any(p => p?.CharacterEntity is { } c &&
            Vector3.Distance(c.Position, Destination) <= DeliverRadius &&
            (_bike == null || ReferenceEquals(c.AttachedToEntity, _bike)));
        if (delivered)
        {
            PlayDialog(DialogCourierDelivered);
            OnSuccess();
            return;
        }

        if (currentTime >= _courierDeadline)
        {
            PlayDialog(DialogCourierOutOfTime);
            PlayDialog(DialogSelfDestruct);
            Finish(false, 0);
        }
    }

    private Vector3 ChooseDestination()
    {
        if (Shard.Outposts != null && Shard.Outposts.TryGetValue(Shard.ZoneId, out var outposts) && outposts != null)
        {
            var best = outposts.Values
                .Where(o => o != null && Vector3.Distance(o.Position, WreckPosition) >= MinCourierDistance)
                .OrderBy(o => Vector3.Distance(o.Position, WreckPosition))
                .FirstOrDefault();
            if (best != null)
            {
                return best.Position;
            }
        }

        return WreckPosition + new Vector3(MinCourierDistance * 2f, 0f, 0f);
    }

    private void Finish(bool success, float cleanupDelaySeconds)
    {
        if (IsCompleted)
        {
            return;
        }

        IsCompleted = true;
        Succeeded = success;
        Phase = LgvPhase.Done;
        Logger.Information("CrashedLgv {EncounterId} ({Variant}) {Result}", EntityId, Variant, success ? "succeeded" : "failed");
        if (success)
        {
            GrantRewards();
        }

        DespawnActiveMobs();
        if (_worm != null)
        {
            Shard.EntityMan?.Remove(_worm);
            _worm = null;
        }

        if (_wreck != null && Shard.Entities != null && Shard.Entities.ContainsKey(_wreck.EntityId))
        {
            Shard.EntityMan?.Remove(_wreck);
        }

        _courier?.CharacterEntity?.RemoveEncounterMapMarkers(EntityId);
        _cleanupAt = Shard.CurrentTimeLong + (ulong)(cleanupDelaySeconds * 1000);
        if (cleanupDelaySeconds <= 0)
        {
            End();
        }
    }

    private void End()
    {
        if (_bike != null)
        {
            if (Shard.Entities != null && Shard.Entities.ContainsKey(_bike.EntityId))
            {
                Shard.EntityMan?.Remove(_bike);
            }

            _bike = null;
        }

        Shard.EncounterMan?.StopUpdatingEncounter(this);
        Shard.EncounterMan?.Remove(this);
    }

    private void GrantRewards()
    {
        const uint crystiteResourceId = 10;
        foreach (var p in Participants)
        {
            if (p?.CharacterEntity == null)
            {
                continue;
            }

            p.CharacterEntity.AddExperience(RewardXp, rewardType: (byte)XpRewardType.FromEncounter);
            if (RewardCrystite > 0)
            {
                p.Inventory?.AddItemOrResource(crystiteResourceId, RewardCrystite);
            }

            if (Roll() < CobraRewardChance)
            {
                p.Inventory?.CreateItem(OneUseCobraLgvSdbId);
            }

            Systems.Economy.EconomyRewards.OnActivity(p, Systems.Economy.RewardSource.CrashedLgv);
            Systems.Achievements.AchievementTracker.OnWorldEvent(
                p.CharacterEntity,
                Variant == LgvVariant.Courier ? Systems.Achievements.AchievementCounter.CrashedLgvCourier : Systems.Achievements.AchievementCounter.CrashedLgvDefend);

            try
            {
                Shard.Missions?.OnEncounterCompleted(p, "crashed lgv", "lgv event", "grease monkey");
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "CrashedLgv: daily mission progress skipped");
            }
        }
    }

    private void EnrollNearbyPlayers()
    {
        if (Shard.Clients != null)
        {
            var center = Phase == LgvPhase.Courier ? (Vector3?)null : WreckPosition;
            foreach (var client in Shard.Clients.Values)
            {
                if (center.HasValue && client?.CharacterEntity != null && !Participants.Contains(client) &&
                    Vector3.Distance(client.CharacterEntity.Position, center.Value) <= 60.0f)
                {
                    Participants.Add(client);
                }
            }
        }

        Participants.RemoveWhere(p => p == null || p.CharacterEntity == null);
    }

    private int CountAttackersNearWorm()
    {
        var target = _worm?.Position ?? WreckPosition;
        int count = 0;
        foreach (var id in ActiveWaveMobIds)
        {
            if (Shard.Entities != null && Shard.Entities.TryGetValue(id, out var e) && e is CharacterEntity mob &&
                mob.CurrentHealth > 0 && Vector3.Distance(mob.Position, target) <= AttackRadius)
            {
                count++;
            }
        }

        return count;
    }

    private void PruneDeadMobs()
    {
        if (Shard.Entities == null)
        {
            return;
        }

        ActiveWaveMobIds.RemoveAll(id => !Shard.Entities.TryGetValue(id, out var e) || (e is CharacterEntity c && (c.CurrentHealth <= 0 || !c.Alive)));
    }

    private void SpawnNextWave(ulong now)
    {
        if (IsCompleted || Shard.EntityMan == null || CurrentWave >= MaxWaves)
        {
            return;
        }

        CurrentWave++;
        _lastWaveAt = now;
        int count = 2 + CurrentWave; // 3, 4, 5, 6 bandits
        const float spawnRadius = 30f;
        for (int i = 0; i < count; i++)
        {
            var angle = (float)(i * (Math.PI * 2.0 / count));
            var pos = WreckPosition + new Vector3(MathF.Cos(angle) * spawnRadius, MathF.Sin(angle) * spawnRadius, 0.5f);
            var ground = Shard.Physics?.GetGroundHeight(pos);
            if (ground.HasValue)
            {
                pos.Z = ground.Value + 0.5f;
            }

            try
            {
                var mob = Shard.EntityMan.SpawnCharacter(BanditMonsterIds[i % BanditMonsterIds.Length], pos);
                if (mob != null)
                {
                    ActiveWaveMobIds.Add(mob.EntityId);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "CrashedLgv {EncounterId}: failed to spawn bandit", EntityId);
            }
        }

        Logger.Information("CrashedLgv {EncounterId}: bandit wave {Wave}/{Max} ({Count} mobs)", EntityId, CurrentWave, MaxWaves, ActiveWaveMobIds.Count);
    }

    private void DespawnActiveMobs()
    {
        if (Shard.EntityMan == null)
        {
            return;
        }

        foreach (var mobId in ActiveWaveMobIds.ToList())
        {
            if (Shard.Entities != null && Shard.Entities.TryGetValue(mobId, out var entity))
            {
                Shard.EntityMan.Remove(entity);
            }
        }

        ActiveWaveMobIds.Clear();
    }
}
