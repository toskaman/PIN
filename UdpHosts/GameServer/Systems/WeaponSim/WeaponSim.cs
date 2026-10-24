using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using AeroMessages.GSS.Generic;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using Serilog;

namespace GameServer.Systems.WeaponSim;

public class WeaponSim
{
    private readonly Dictionary<ulong, WeaponPlayerSim> _weaponSimState;
    private readonly Dictionary<ulong, WeaponFireGate> _fireGates = [];
    private readonly Dictionary<ulong, WeaponFireVerdict> _lastVerdicts = [];
    private readonly Shard _shard;
    private readonly ILogger _logger;
    private readonly ulong _updateIntervalMs = 50;
    private ulong _lastUpdate;

    public WeaponSim(Shard shard)
    {
        _shard = shard;
        _weaponSimState = [];
        _logger = shard.Logger.ForContext<WeaponSim>();
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        if (currentTime > _lastUpdate + _updateIntervalMs)
        {
            _lastUpdate = currentTime;
            var entities = GetWeaponSimPlayersEntities();
            foreach (var entity in entities)
            {
                ProcessEntity(entity as CharacterEntity);
            }
        }
    }

    /// <summary>
    /// Clears the magazine counter of the entity's fire gate. Called for the client's ReloadWeapon.
    /// </summary>
    public void OnWeaponReloaded(ulong entityId)
    {
        if (_fireGates.TryGetValue(entityId, out var gate))
        {
            gate.OnReload();
        }
    }

    /// <summary>Drops per-character weapon state when the character leaves this shard (no unbounded growth).</summary>
    public void ForgetEntity(ulong entityId)
    {
        _weaponSimState.Remove(entityId);
        _fireGates.Remove(entityId);
        _lastVerdicts.Remove(entityId);
    }

    /// <summary>Last fire verdict per entity, for diagnostics and tests.</summary>
    public WeaponFireVerdict? GetLastFireVerdict(ulong entityId) => _lastVerdicts.TryGetValue(entityId, out var v) ? v : null;

    /// <returns>true when projectiles were created; false when the request was rejected.</returns>
    public bool OnFireWeaponProjectile(CharacterEntity entity, uint time, Vector3 localAimDir, Vector3? shooterVelocity = null)
    {
        // Weapon
        var activeWeaponDetails = entity.GetActiveWeaponDetails();
        if (activeWeaponDetails == null || activeWeaponDetails.Weapon == null)
        {
            _logger.Warning("Will not fire projectile because failed to get active weapon from the entity");
            return false;
        }

        var weapon = activeWeaponDetails.Weapon;
        var spreadProfile = activeWeaponDetails.SpreadProfile;

        // Resolve weapon attributes: stats from weapon override template defaults
        var attrsDict = activeWeaponDetails.Attributes;
        float range = weapon.Range;
        if (attrsDict.TryGetValue((ushort)ItemAttributeId.WeaponRange, out var rangeAttr))
        {
            range = rangeAttr;
        }

        // Ammo
        var ammo = SDBInterface.GetAmmo(weapon.AmmoId);

        // AUDIT: ammo swapped in by abilities (SlotAmmo: Explosive Rounds, Penetrating Rounds, SIN Scrambler, ...).
        float ammoDamageMult = 1f, ammoDamageAdd = 0f;
        if (entity.AmmoOverrides.TryGetValue(entity.WeaponIndex.Index, out var ammoOverride) && SDBInterface.GetAmmo(ammoOverride.AmmoId) is { } overrideAmmo)
        {
            ammo = overrideAmmo;
            ammoDamageMult = ammoOverride.DamageMult > 0f ? ammoOverride.DamageMult : 1f;
            ammoDamageAdd = ammoOverride.DamageAdd;
        }

        if (ammo == null)
        {
            _logger.Warning("Will not fire weapon {WeaponId} because ammo {AmmoId} is absent from static DB", activeWeaponDetails.WeaponId, weapon.AmmoId);
            return false;
        }

        // Rejected fire must not mutate recoil/spread state.
        var verdict = ValidateFire(entity, activeWeaponDetails, time);
        _lastVerdicts[entity.EntityId] = verdict;
        if (verdict != WeaponFireVerdict.Accepted)
        {
            _logger.Warning("Rejected FireWeaponProjectile from {Entity}: {Verdict} (weapon {WeaponId}, time {Time})", entity.EntityId, verdict, activeWeaponDetails.WeaponId, time);
            return false;
        }

        var weaponSimState = GetOrCreateState(entity, activeWeaponDetails, time);

        // Ammo stat properties: stat ID from ammo points to weapon attribute to use
        float projectileSpeed = ammo.ProjectileSpeed;
        if (ammo.ProjectileSpeedStat != 0 && attrsDict.TryGetValue(ammo.ProjectileSpeedStat, out var speedAttr))
        {
            projectileSpeed = speedAttr;
        }

        float impactRadius = ammo.ImpactRadius;
        if (ammo.ImpactRadiusStat != 0 && attrsDict.TryGetValue(ammo.ImpactRadiusStat, out var impactAttr))
        {
            impactRadius = impactAttr;
        }

        float maxRadius = ammo.MaxRadius;
        if (ammo.MaxRadiusStat != 0 && attrsDict.TryGetValue(ammo.MaxRadiusStat, out var maxRadiusAttr))
        {
            maxRadius = maxRadiusAttr;
        }

        float damage = ResolveWeaponDamage(weapon, attrsDict);
        damage = (damage * ammoDamageMult) + ammoDamageAdd;

        // AUDIT: gear "Bonus Weapon Damage" registered by the core passive.
        float weaponBonus = entity.GetDamageBonus("weapon");
        if (weaponBonus != 0f)
        {
            damage *= 1f + weaponBonus;
        }

        // Projectile origin at the fire time, interpolated/predicted from movement samples
        var origin = entity.GetProjectileOrigin(time, localAimDir, shooterVelocity);

        // Determine number of rounds to fire with this proj
        // If weapon has burst duration, we expect to receive multiple proj calls and only fire 1.
        byte roundsToFire = 1;
        if (weapon.MsBurstDuration == 0 && weapon.RoundsPerBurst > 1)
        {
            roundsToFire = weapon.RoundsPerBurst;
        }

        // Calculate spreadPct
        WeaponSpreadMath.UpdateMovementState(spreadProfile, weaponSimState, entity.MovementStateContainer.MovementStateValue, time);
        WeaponSpreadMath.RecoilInterpUpdate(spreadProfile, weaponSimState, time, snapshot: true);
        float spreadPct = WeaponSpreadMath.GetCurrentSpreadPct(spreadProfile, weaponSimState, time);

        // Fire rounds
        for (byte round = 0; round < roundsToFire; round++)
        {
            Vector3 aimForward = localAimDir; // entity.AimDirection;
            Vector3 aimRight = Vector3.Normalize(Vector3.Cross(aimForward, Vector3.UnitZ));
            Vector3 aimUp = Vector3.Normalize(Vector3.Cross(aimRight, aimForward));
            Vector3 lastSpreadDirection = weaponSimState.LastSpreadDirection;
            uint lastSpreadTime = weaponSimState.LastSpreadTime;
            PRNG.PRNG.Spread(time, weapon.SlotIndex, round, aimForward, aimRight, aimUp, spreadPct, lastSpreadDirection, lastSpreadTime, out Vector3 direction);
            uint trace = PRNG.PRNG.Trace(time, round);
            _shard.ProjectileSim.FireProjectile(entity, trace, origin, direction, ammo, range, projectileSpeed, impactRadius, maxRadius, damage);
            weaponSimState.LastSpreadDirection = direction;
            weaponSimState.LastSpreadTime = time;
        }

        // Add spread
        uint totalBurstRounds = (uint)(weapon.MsBurstDuration == 0 && weapon.RoundsPerBurst > 1 ? weapon.RoundsPerBurst : 1);
        WeaponSpreadMath.ApplyBurstSpreadUpdate(spreadProfile, weaponSimState, roundsToFire, totalBurstRounds);

        weaponSimState.LastBurstTime = time;
        return true;
    }

    /// <summary>
    ///     Fires an ability projectile using the aim vector from the client's FireWeaponProjectile
    ///     Homing, aim-at-target and body/hardpoint origin offsets resolved via SDB.
    /// </summary>
    /// <param name="entity">Character that fires</param>
    /// <param name="pending">Ability projectile info</param>
    /// <param name="time">Time of firing</param>
    /// <param name="localAimDir">The aim direction at the time of firing</param>
    /// <param name="shooterVelocity">The shooter velocity at the time of firing</param>
    public void OnFireAbilityProjectile(CharacterEntity entity, PendingAbilityProjectile pending, uint time, Vector3 localAimDir, Vector3? shooterVelocity = null)
    {
        var ammo = SDBInterface.GetAmmo(pending.AmmoType);
        if (ammo == null)
        {
            _logger.Warning("Will not fire ability projectile because failed to get ammo {AmmoType} (exec {ExecId})", pending.AmmoType, pending.ExecutionId);
            return;
        }

        // Spawn origin with hardpoint offset resolution
        var origin = entity.GetProjectileOrigin(pending.QueueTime, localAimDir, shooterVelocity);
        if (pending.Hardpoint != 0)
        {
            var fwd = localAimDir != Vector3.Zero ? Vector3.Normalize(localAimDir) : entity.AimDirection;
            var rgt = Vector3.Normalize(Vector3.Cross(fwd, Vector3.UnitZ == fwd ? Vector3.UnitY : Vector3.UnitZ));
            var up = Vector3.Normalize(Vector3.Cross(rgt, fwd));
            float lateral = (pending.Hardpoint % 2 == 1) ? 0.4f : -0.4f;
            float vertical = (pending.Hardpoint >= 3) ? 0.35f : 0.0f;
            origin += (rgt * lateral) + (up * vertical);
        }

        var attrsDict = entity.GetActiveWeaponDetails()?.Attributes;

        float projectileSpeed = ammo.ProjectileSpeed;
        if (ammo.ProjectileSpeedStat != 0 && attrsDict != null && attrsDict.TryGetValue(ammo.ProjectileSpeedStat, out var speedAttr))
        {
            projectileSpeed = speedAttr;
        }

        float impactRadius = ammo.ImpactRadius;
        if (ammo.ImpactRadiusStat != 0 && attrsDict != null && attrsDict.TryGetValue(ammo.ImpactRadiusStat, out var impactAttr))
        {
            impactRadius = impactAttr;
        }

        float maxRadius = ammo.MaxRadius;
        if (ammo.MaxRadiusStat != 0 && attrsDict != null && attrsDict.TryGetValue(ammo.MaxRadiusStat, out var maxRadiusAttr))
        {
            maxRadius = maxRadiusAttr;
        }

        var activeWeaponDetails = entity.GetActiveWeaponDetails();
        float damage = pending.UseWeaponDamage && activeWeaponDetails != null && activeWeaponDetails.Weapon != null
            ? ResolveWeaponDamage(activeWeaponDetails.Weapon, attrsDict)
            : pending.Damage;

        byte roundsToFire = pending.BurstCount > 0 ? pending.BurstCount : (byte)1;
        Vector3 aimForward = Vector3.Normalize(localAimDir);
        Vector3 aimRight = Vector3.Normalize(Vector3.Cross(aimForward, Vector3.UnitZ));
        Vector3 aimUp = Vector3.Normalize(Vector3.Cross(aimRight, aimForward));

        for (byte round = 0; round < roundsToFire; round++)
        {
            PRNG.PRNG.Spread(time, 0, round, aimForward, aimRight, aimUp, pending.Spread, Vector3.Zero, 0, out Vector3 direction);
            uint trace = PRNG.PRNG.Trace(time, round);
            _shard.ProjectileSim.FireProjectile(entity, trace, origin, direction, ammo, pending.Range, projectileSpeed, impactRadius, maxRadius, damage, isAbilityProjectile: true);
        }

        _logger.Debug("Fired ability projectile ammo={AmmoType} range={Range} burst={Burst} entity={Entity} exec={ExecId}", pending.AmmoType, pending.Range, roundsToFire, entity.EntityId, pending.ExecutionId);
    }

    /// <summary>
    /// AUDIT: damage of one trigger pull of the entity's active weapon, resolved exactly like a fired projectile
    /// (weapon DamagePerRound / WeaponDamage attribute, ability ammo override, gear weapon bonus, rounds per burst).
    /// Used by NPC melee, which applies its hit directly instead of simulating a contact projectile.
    /// Returns 0 when the entity has no usable weapon.
    /// </summary>
    public static float ResolveHitDamage(CharacterEntity entity)
    {
        var details = entity?.GetActiveWeaponDetails();
        if (details?.Weapon == null)
        {
            return 0f;
        }

        var weapon = details.Weapon;
        float damage = ResolveWeaponDamage(weapon, details.Attributes);
        if (entity.AmmoOverrides.TryGetValue(entity.WeaponIndex.Index, out var ammoOverride))
        {
            damage = (damage * (ammoOverride.DamageMult > 0f ? ammoOverride.DamageMult : 1f)) + ammoOverride.DamageAdd;
        }

        float weaponBonus = entity.GetDamageBonus("weapon");
        if (weaponBonus != 0f)
        {
            damage *= 1f + weaponBonus;
        }

        if (weapon.MsBurstDuration == 0 && weapon.RoundsPerBurst > 1)
        {
            damage *= weapon.RoundsPerBurst;
        }

        return MathF.Max(0f, damage);
    }

    private static float ResolveWeaponDamage(WeaponTemplateResult weapon, IReadOnlyDictionary<ushort, float> attributes)
    {
        float damage = weapon.DamagePerRound;
        if (attributes != null && attributes.TryGetValue((ushort)ItemAttributeId.WeaponDamage, out var damageAttribute))
        {
            damage = damageAttribute;
        }

        return damage;
    }

    private WeaponFireVerdict ValidateFire(CharacterEntity entity, CharacterEntity.ActiveWeaponDetails details, uint time)
    {
        var weapon = details.Weapon;
        byte mode = entity.GetActiveFireModeIndex();
        if (!_fireGates.TryGetValue(entity.EntityId, out var gate))
        {
            gate = new WeaponFireGate();
            gate.Reset(details.WeaponId, mode);
            _fireGates[entity.EntityId] = gate;
        }
        else if (gate.WeaponId != details.WeaponId || gate.FireMode != mode)
        {
            gate.Reset(details.WeaponId, mode);
        }

        int callsPerBurst = WeaponFireGate.CallsPerBurst(weapon.MsBurstDuration, weapon.RoundsPerBurst);
        int callsPerClip = WeaponFireGate.CallsPerClip(weapon.BaseClipSize, weapon.AmmoPerBurst, weapon.ClipRegenMs, weapon.MsBurstDuration, weapon.RoundsPerBurst);
        uint msPerBurst = details.SpreadProfile.MsPerBurst != 0 ? details.SpreadProfile.MsPerBurst : weapon.MsPerBurst;
        return gate.TryFire(time, _shard.CurrentTimeLong, msPerBurst, callsPerBurst, callsPerClip);
    }

    // Keeps one spread state per fire mode (mirrors the client's firstMode/secondMode), so each mode
    // carries its own accumulated spread/heat history. On a weapon or fire-mode change the newly
    // activated mode is re-seeded to match the client switch handler (see WeaponSpreadMath.SeedModeStateOnSwitch).
    private WeaponModeState GetOrCreateState(CharacterEntity entity, CharacterEntity.ActiveWeaponDetails activeWeaponDetails, uint time)
    {
        if (!_weaponSimState.TryGetValue(entity.EntityId, out var player))
        {
            player = new WeaponPlayerSim();
            _weaponSimState[entity.EntityId] = player;
        }

        uint weaponId = activeWeaponDetails.WeaponId;
        byte activeMode = entity.GetActiveFireModeIndex();

        bool weaponChanged = player.WeaponId != weaponId;
        if (weaponChanged)
        {
            player.WeaponId = weaponId;
            player.Modes[0] = new WeaponModeState { WeaponId = weaponId };
            player.Modes[1] = new WeaponModeState { WeaponId = weaponId };
        }

        bool modeChanged = player.ActiveMode != activeMode;
        if (weaponChanged || modeChanged)
        {
            byte otherMode = (byte)(1 - activeMode);
            var otherDetails = entity.GetWeaponDetails(otherMode);
            bool otherHasWeapon = otherDetails != null && otherDetails.Weapon != null;

            bool newHasScope = activeWeaponDetails.Weapon.ScopeId != 0;
            bool newLinked = (activeWeaponDetails.Weapon.WeaponFlags & 8) != 0;
            bool otherLinked = otherHasWeapon && (otherDetails.Weapon!.WeaponFlags & 8) != 0;

            WeaponSpreadMath.SeedModeStateOnSwitch(
                activeWeaponDetails.SpreadProfile,
                player.Modes[activeMode],
                otherHasWeapon ? otherDetails.SpreadProfile : default,
                otherHasWeapon ? player.Modes[otherMode] : null,
                newHasScope,
                newLinked,
                otherLinked,
                time);

            player.ActiveMode = activeMode;
        }

        return player.Modes[activeMode];
    }

    private void ProcessEntity(CharacterEntity entity)
    {
        if (entity == null)
        {
            return;
        }

        ProcessWeaponSpread(entity);
        DebugWeaponSpread(entity);
    }

    private void ProcessWeaponSpread(CharacterEntity entity)
    {
        var activeWeaponDetails = entity.GetActiveWeaponDetails();
        if (activeWeaponDetails == null || activeWeaponDetails.Weapon == null)
        {
            return;
        }

        uint currentTime = _shard.CurrentTime;
        var weaponSimState = GetOrCreateState(entity, activeWeaponDetails, currentTime);

        WeaponSpreadMath.UpdateMovementState(activeWeaponDetails.SpreadProfile, weaponSimState, entity.MovementStateContainer.MovementStateValue, currentTime);
        WeaponSpreadMath.RecoilInterpUpdate(activeWeaponDetails.SpreadProfile, weaponSimState, currentTime, snapshot: false);
    }

    private void DebugWeaponSpread(CharacterEntity entity)
    {
        var client = entity?.Player;

        if (client?.Preferences == null || client.Preferences.DebugWeapon == 0)
        {
            return;
        }

        if (!client.CanReceiveGSS)
        {
            return;
        }

        var activeWeaponDetails = entity.GetActiveWeaponDetails();
        if (activeWeaponDetails == null || activeWeaponDetails.Weapon == null)
        {
            return;
        }

        var weapon = activeWeaponDetails.Weapon;
        var weaponId = activeWeaponDetails.WeaponId;
        uint time = _shard.CurrentTime;
        var weaponSimState = GetOrCreateState(entity, activeWeaponDetails, time);

        float spreadPct = WeaponSpreadMath.GetCurrentSpreadPct(activeWeaponDetails.SpreadProfile, weaponSimState, time);

        var ammo = SDBInterface.GetAmmo(weapon.AmmoId);
        var eventData = new DebugWeaponSimEventData()
        {
            WeaponName = weapon.DebugName,
            SpreadPct = spreadPct,
            WeaponId = weaponId,
            AccumulatedSpread = weaponSimState.AccumulatedSpread,
            SpreadHeat = weaponSimState.SpreadHeat,
            MovementStateValue = entity.MovementStateContainer.MovementStateValue,
            SpreadMovementState = weaponSimState.SpreadMovementState,
            AgilityFactor = weaponSimState.AgilityCurrent,
            BaseSpreadPct = activeWeaponDetails.SpreadProfile.BaseSpreadPct,
            OtherSpreadPct = activeWeaponDetails.SpreadProfile.OtherSpreadPct,
            Heat = weaponSimState.SpreadHeat,
            SpreadHeatAfterExponent = WeaponSpreadMath.ApplyRampExponent(weaponSimState.SpreadHeat, activeWeaponDetails.SpreadProfile.SpreadRampExponent),
            SpreadFactor = (WeaponSpreadMath.ApplyRampExponent(weaponSimState.SpreadHeat, activeWeaponDetails.SpreadProfile.SpreadRampExponent) * (1f - activeWeaponDetails.SpreadProfile.MinSpreadFrac)) + activeWeaponDetails.SpreadProfile.MinSpreadFrac,
            LastRecoilUpdate = weaponSimState.LastRecoilUpdate,
            AccumulatedWhenReturnStarted = weaponSimState.AccumulatedSpreadWhenReturnStarted,
            StartingSpread = activeWeaponDetails.SpreadProfile.StartingSpread,
            MinSpreadFrac = activeWeaponDetails.SpreadProfile.MinSpreadFrac,
            MsPerBurst = activeWeaponDetails.SpreadProfile.MsPerBurst,
            SpreadRampTime = activeWeaponDetails.SpreadProfile.SpreadRampTime,
            MsSpreadReturn = activeWeaponDetails.SpreadProfile.MsSpreadReturn,
            MsSpreadReturnDelay = activeWeaponDetails.SpreadProfile.MsSpreadReturnDelay,
            WeaponFlags = ((WeaponFlags)weapon.WeaponFlags).ToString(),
            AmmoFlags = ammo != null ? new AmmoFlags(ammo.Flags).ToString() : "[N/A]",
            AmmoName = ammo?.Name ?? "[N/A]",
            AmmoId = ammo?.Id ?? 0
        };

        try
        {
            var json = JsonSerializer.Serialize(eventData);

            var message = new TempConsoleMessage()
            {
                ConsoleNoticeMessage = string.Empty,
                ConsoleCommand = string.Empty,
                ChatNotification = string.Empty,
                DebugReportArgType = "WeaponSim.Spread",
                DebugReportArgData = json,
            };

            client.NetChannels[ChannelType.ReliableGss].SendMessage(message);
        }
        catch (Exception e)
        {
            _logger.Error(e, "Failed DebugWeaponSpread");
        }
    }

    private IEnumerable<INetworkPlayer> GetWeaponSimPlayers()
    {
        return _shard.Clients.Values.Where((client) => client.CanReceiveGSS);
    }

    private IEnumerable<IEntity> GetWeaponSimPlayersEntities()
    {
        return _shard.Entities.Values.Where((entity) => entity is CharacterEntity character && character.IsPlayerControlled);
    }

    // Per-player weapon sim state: one spread state per fire mode (main/alt)
    private sealed class WeaponPlayerSim
    {
        public uint WeaponId;
        public byte ActiveMode = 255;
        public WeaponModeState[] Modes = new WeaponModeState[2];
    }

    private record class DebugWeaponSimEventData
    {
        public string WeaponName { get; set; }
        public float SpreadPct { get; set; }
        public uint WeaponId { get; set; }
        public float AccumulatedSpread { get; set; }
        public float SpreadHeat { get; set; }
        public ushort MovementStateValue { get; set; }
        public byte SpreadMovementState { get; set; }
        public float AgilityFactor { get; set; }
        public float BaseSpreadPct { get; set; }
        public float OtherSpreadPct { get; set; }
        public float Heat { get; set; }
        public float SpreadHeatAfterExponent { get; set; }
        public float SpreadFactor { get; set; }
        public uint LastRecoilUpdate { get; set; }
        public float AccumulatedWhenReturnStarted { get; set; }
        public float StartingSpread { get; set; }
        public float MinSpreadFrac { get; set; }
        public uint MsPerBurst { get; set; }
        public uint SpreadRampTime { get; set; }
        public uint MsSpreadReturn { get; set; }
        public uint MsSpreadReturnDelay { get; set; }
        public string WeaponFlags { get; set; }
        public string AmmoFlags { get; set; }
        public string AmmoName { get; set; }
        public uint AmmoId { get; set; }
    }
}
