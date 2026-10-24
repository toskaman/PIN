using System;

namespace GameServer.Systems.WeaponSim;

/// <summary>
/// Outcome of a server-side weapon fire validation.
/// </summary>
public enum WeaponFireVerdict
{
    Accepted,
    RejectedRateOfFire,
    RejectedClipExhausted,
}

/// <summary>
/// PIN RELEASE GATE (2026-09-28): server-authoritative cadence and magazine bound for
/// <c>FireWeaponProjectile</c>. Before this gate the server spawned a damaging projectile for every
/// client request, so a modified client could fire at any rate and never reload.
/// <para>
/// Cadence: token bucket refilled by elapsed client fire time (the client stamps each projectile
/// with its own clock, which absorbs network bunching after lag) at the SDB rate
/// <c>RoundsPerCall / MsPerBurst</c> with <see cref="RateTolerance"/> slack. The accumulated client
/// time may never run ahead of real server elapsed time by more than <see cref="ClockSlackMs"/>, so a
/// forged timestamp cannot buy extra shots.
/// </para>
/// <para>
/// Magazine: the server does not yet model per-weapon ammo reserves (see RestockAmmoCommand), and
/// several perks/abilities refill the clip without a <c>ReloadWeapon</c> message. The bound is
/// therefore deliberately generous (<see cref="ClipToleranceFactor"/> x clip + <see cref="ClipToleranceShots"/>)
/// and skipped for regenerating (energy) clips: it stops infinite-ammo clients without rejecting
/// legitimate play. Exact retail tolerances are not known (no oracle) - see
/// research/testing/WEAPON_FIRE_VALIDATION_20260928.md.
/// </para>
/// </summary>
public sealed class WeaponFireGate
{
    public const float RateTolerance = 0.75f;
    public const uint ClockSlackMs = 1000;
    public const float ClipToleranceFactor = 2f;
    public const int ClipToleranceShots = 2;

    private bool _initialized;
    private uint _lastClientTime;
    private ulong _serverAnchor;
    private ulong _clientAccumMs;
    private float _tokens;
    private int _shotsSinceReload;

    public uint WeaponId { get; private set; }

    public byte FireMode { get; private set; }

    public int ShotsSinceReload => _shotsSinceReload;

    /// <summary>Projectile calls the client sends per burst (burst-duration weapons send one call per round).</summary>
    public static int CallsPerBurst(uint msBurstDuration, byte roundsPerBurst)
        => msBurstDuration > 0 && roundsPerBurst > 1 ? roundsPerBurst : 1;

    /// <summary>Maximum projectile calls one full clip allows, or 0 when the clip is not bounded.</summary>
    public static int CallsPerClip(ushort baseClipSize, sbyte ammoPerBurst, uint clipRegenMs, uint msBurstDuration, byte roundsPerBurst)
    {
        if (baseClipSize == 0 || ammoPerBurst <= 0 || clipRegenMs > 0)
        {
            return 0;
        }

        int calls = CallsPerBurst(msBurstDuration, roundsPerBurst);
        float ammoPerCall = (float)ammoPerBurst / calls;
        return Math.Max(1, (int)Math.Ceiling(baseClipSize / ammoPerCall));
    }

    public void Reset(uint weaponId, byte fireMode)
    {
        WeaponId = weaponId;
        FireMode = fireMode;
        _initialized = false;
        _shotsSinceReload = 0;
    }

    public void OnReload() => _shotsSinceReload = 0;

    /// <summary>Validates one projectile call. A rejected call leaves the gate state unchanged except for the clock.</summary>
    public WeaponFireVerdict TryFire(uint clientTime, ulong serverNow, uint msPerBurst, int callsPerBurst, int callsPerClip)
    {
        callsPerBurst = Math.Max(1, callsPerBurst);
        float capacity = callsPerBurst + 2;

        if (callsPerClip > 0 && _shotsSinceReload >= (int)(callsPerClip * ClipToleranceFactor) + ClipToleranceShots)
        {
            return WeaponFireVerdict.RejectedClipExhausted;
        }

        if (!_initialized)
        {
            _initialized = true;
            _lastClientTime = clientTime;
            _serverAnchor = serverNow;
            _clientAccumMs = 0;
            _tokens = capacity;
        }
        else
        {
            int rawDelta = unchecked((int)(clientTime - _lastClientTime));
            ulong delta = rawDelta > 0 ? (ulong)rawDelta : 0;
            ulong serverElapsed = serverNow >= _serverAnchor ? serverNow - _serverAnchor : 0;
            // Idle time does not bank: the client clock may trail the server by at most ClockSlackMs
            // (lag absorption) and lead it by at most ClockSlackMs (forged timestamps).
            if (serverElapsed > ClockSlackMs && _clientAccumMs < serverElapsed - ClockSlackMs)
            {
                _clientAccumMs = serverElapsed - ClockSlackMs;
            }

            ulong budget = serverElapsed + ClockSlackMs;
            ulong remaining = budget > _clientAccumMs ? budget - _clientAccumMs : 0;
            delta = Math.Min(delta, remaining);
            _clientAccumMs += delta;
            if (rawDelta > 0)
            {
                _lastClientTime = clientTime;
            }

            if (msPerBurst == 0)
            {
                _tokens = capacity;
            }
            else
            {
                float refill = (float)delta * callsPerBurst / (msPerBurst * RateTolerance);
                _tokens = Math.Min(capacity, _tokens + refill);
            }
        }

        if (msPerBurst != 0 && _tokens < 1f)
        {
            return WeaponFireVerdict.RejectedRateOfFire;
        }

        if (msPerBurst != 0)
        {
            _tokens -= 1f;
        }

        _shotsSinceReload++;
        return WeaponFireVerdict.Accepted;
    }
}
