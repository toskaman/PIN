using System.Collections.Generic;
using System;
using System.Threading;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Thumper;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB;
using GameServer.Systems.NpcDeath;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.Combat;

public class DamageSystem
{
    private static readonly ILogger Logger = Log.ForContext<DamageSystem>();

    private readonly IEventBus _eventBus;
    private readonly IShard _shard;
    private readonly INpcDeathRules _rules;

    public DamageSystem(IEventBus eventBus, IShard shard, INpcDeathRules rules)
    {
        _eventBus = eventBus;
        _shard = shard;
        _rules = rules;
    }

    public void ApplyDamage(IEntity target, int amount, IEntity source = null)
    {
        ApplyDamage(target, amount, source, global::GameServer.Systems.Aptitude.DamageKind.Unknown, false);
    }

    /// <summary>AUDIT: overload that tells ability triggers what dealt the damage.</summary>
    public void ApplyDamage(IEntity target, int amount, IEntity source, global::GameServer.Systems.Aptitude.DamageKind kind, bool headshot)
    {
        if (amount <= 0)
        {
            return;
        }

        // AUDIT FIX: aptitude stat modifiers now affect damage (Heavy Armor, Fortify, invulnerability windows,
        // damage-dealt buffs...). They were written by StatModifier but never read anywhere.
        amount = ScaleByStats(amount, target, source);
        if (amount <= 0)
        {
            return;
        }

        if (target is CharacterEntity character)
        {
            ApplyDamageToCharacter(character, amount, source);
        }
        else if (target is DeployableEntity deployable)
        {
            ApplyDamageToDeployable(deployable, amount, source);
        }
        else if (target is ThumperEntity thumper)
        {
            thumper.Damage((uint)amount);
        }
        else if (target is VehicleEntity vehicle)
        {
            ApplyDamageToVehicle(vehicle, amount, source);
        }
        else if (target is global::GameServer.Entities.TinyObject.TinyObjectEntity tiny)
        {
            // AUDIT: tiny objects have no health; a hit runs their HitStatusfx effect (dbcharacter::TinyObject), e.g. the
            // Fuel Cloud "ignites if you deal damage to it". Initiator = the tiny object's container (item stats).
            if (tiny.HitEffectId != 0 && _shard?.Abilities != null)
            {
                var initiator = tiny.Container as global::GameServer.Systems.Aptitude.IAptitudeTarget ?? tiny;
                _shard.Abilities.DoApplyEffect(tiny.HitEffectId, tiny, new global::GameServer.Systems.Aptitude.Context(_shard, initiator)
                {
                    Self = tiny,
                    InitTime = _shard.CurrentTime,
                    InitPosition = tiny.Position,
                });
            }

            return;
        }
        else
        {
            Logger.Warning("ApplyDamage called on non-damageable entity {EntityId}, ignoring", target.EntityId);
            return;
        }

        // AUDIT: remember when/how much damage was taken and dealt (aptitude requirements read these).
        uint now = _shard?.CurrentTime ?? 0;
        if (target is CharacterEntity damaged)
        {
            damaged.LastDamageTakenTime = now;
            damaged.LastDamageTakenAmount = amount;
        }

        if (source is CharacterEntity dealer)
        {
            dealer.LastDamageDealtTime = now;
            dealer.LastDamageDealtAmount = amount;
        }

        _eventBus.Publish(new EntityDamagedEvent(target, amount, source));
        _shard?.EntityMan?.FlushChanges(target);

        if (source != null)
        {
            _shard?.Abilities?.OnDamageDealt(source, target, amount, kind, headshot);
        }
    }

    public void ApplyHeal(IEntity target, int amount, IEntity source = null)
    {
        if (amount <= 0)
        {
            return;
        }

        // AUDIT FIX: HealingReceived stat (e.g. anti-heal / null-healing effects, healing boosts).
        if (target is CharacterEntity healed)
        {
            amount = (int)MathF.Round(amount * healed.GetStatMultiplier(global::GameServer.Enums.AptitudeStat.HealingReceived));
            if (amount <= 0)
            {
                return;
            }
        }

        if (target is CharacterEntity character)
        {
            ApplyHealToCharacter(character, amount, source);
        }
        else if (target is DeployableEntity deployable)
        {
            ApplyHealToDeployable(deployable, amount, source);
        }
        else if (target is VehicleEntity vehicle)
        {
            ApplyHealToVehicle(vehicle, amount, source);
        }
        else if (target is global::GameServer.Entities.TinyObject.TinyObjectEntity)
        {
            return; // AUDIT: tiny objects have no health (area heals may include them in their target list)
        }
        else
        {
            Logger.Warning("ApplyHeal called on non-damageable entity {EntityId}, ignoring", target.EntityId);
            return;
        }

        _eventBus.Publish(new EntityHealedEvent(target, amount, source));
        _shard?.EntityMan?.FlushChanges(target);

        // AUDIT: healing/shielding triggers of the healer (Siphoning Unit, Rally, Dynamic Relay).
        if (source is global::GameServer.Systems.Aptitude.IAptitudeTarget healer && !ReferenceEquals(source, target))
        {
            _shard?.Abilities?.RaiseTrigger(healer, global::GameServer.Systems.Aptitude.AbilityTriggerEvent.HealingDealt, target as global::GameServer.Systems.Aptitude.IAptitudeTarget, amount);
        }
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        if (_shard?.Entities != null)
        {
            TickHealthRegen();
            foreach (var entity in _shard.Entities.Values)
            {
                if (entity is CharacterEntity charEnt && charEnt.CurrentDuelState == global::GameServer.Enums.DuelState.Dueling)
                {
                    if (System.Numerics.Vector3.Distance(charEnt.Position, charEnt.DuelArenaCenter) > 50.0f)
                    {
                        if (_shard.Entities.TryGetValue(charEnt.DuelOpponentId, out var opp) && opp is CharacterEntity oppChar)
                        {
                            oppChar.EndDuel();
                        }
                        charEnt.EndDuel();
                    }
                }
            }
        }
    }

    /// <summary>Out-of-combat delay before passive health regeneration starts (approximation, see APPROXIMATION_REGISTER).</summary>
    public const uint HealthRegenDelayMs = 5000;

    private readonly Dictionary<ulong, double> _regenCarry = new();

    /// <summary>
    /// Release round 12: battleframes carry a Health Regen stat (item attribute 7, plus flat bonus 1396; SDB text:
    /// "Health Regeneration per second", "out of combat health regeneration") that the server never applied, so a hurt
    /// player stayed hurt forever. Health and Health Regen share one Power-Rating curve (PowerRatingLevelSync), so the
    /// per-second rate is attribute 7 scaled like Health (MaxHealth / attribute 6) plus the flat bonus. Regeneration
    /// starts once the player has neither taken nor dealt damage for <see cref="HealthRegenDelayMs"/>.
    /// </summary>
    private uint _lastRegenTick;

    private void TickHealthRegen()
    {
        var now = _shard.CurrentTime;
        // Shard time (ms) rather than the tick's deltaTime, whose unit differs between hosts.
        var elapsedSeconds = _lastRegenTick == 0 ? 0 : Math.Min(1.0, unchecked(now - _lastRegenTick) / 1000.0);
        _lastRegenTick = now;
        if (elapsedSeconds <= 0)
        {
            return;
        }

        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not CharacterEntity c || !c.IsPlayerControlled || !c.Alive ||
                c.CurrentHealth <= 0 || c.CurrentHealth >= c.MaxHealth.Value)
            {
                continue;
            }

            var lastCombat = Math.Max(c.LastDamageTakenTime, c.LastDamageDealtTime);
            if (lastCombat != 0 && unchecked(now - lastCombat) < HealthRegenDelayMs)
            {
                continue;
            }

            var perSecond = HealthRegenPerSecond(c);
            if (perSecond <= 0)
            {
                continue;
            }

            _regenCarry.TryGetValue(c.EntityId, out var carry);
            carry += perSecond * elapsedSeconds;
            var whole = (int)carry;
            if (whole > 0)
            {
                c.SetCurrentHealth(c.CurrentHealth + whole);
                carry -= whole;
            }

            _regenCarry[c.EntityId] = carry;
        }
    }

    public static double HealthRegenPerSecond(CharacterEntity c)
    {
        var attrs = c.CurrentLoadout?.ItemAttributes;
        if (attrs == null)
        {
            return 0;
        }

        attrs.TryGetValue(7, out var regen);
        attrs.TryGetValue(1396, out var flatBonus);
        attrs.TryGetValue(6, out var healthUnits);
        var scale = healthUnits > 0 ? c.MaxHealth.Value / healthUnits : 1f;
        return Math.Max(0, regen * scale + flatBonus);
    }

    /// <summary>AUDIT: applies the target's DamageTaken and the source's DamageDealt aptitude stat multipliers.</summary>
    public static int ScaleByStats(int amount, IEntity target, IEntity source)
    {
        float mult = 1f;
        if (target is CharacterEntity t)
        {
            mult *= t.GetStatMultiplier(global::GameServer.Enums.AptitudeStat.DamageTaken);
        }

        if (source is CharacterEntity s)
        {
            mult *= s.GetStatMultiplier(global::GameServer.Enums.AptitudeStat.DamageDealt);
            mult *= s.OutgoingDamageScale;
        }

        if (Math.Abs(mult - 1f) < 0.0001f)
        {
            return amount;
        }

        return (int)MathF.Round(amount * mult);
    }

    private void ApplyDamageToCharacter(CharacterEntity character, int amount, IEntity source)
    {
        if (source != null)
        {
            character.LastAttacker = source;
            character.LastAttackedTime = _shard != null ? _shard.CurrentTime : 0;
            character.RecordDamageContributor(source, (uint)amount);
        }

        int remaining = amount;

        if (character.CurrentShields > 0)
        {
            int shieldAbsorb = int.Min(remaining, character.CurrentShields);
            character.SetCurrentShields(character.CurrentShields - shieldAbsorb);
            remaining -= shieldAbsorb;
        }

        if (character.CurrentDuelState == global::GameServer.Enums.DuelState.Dueling && remaining >= character.CurrentHealth)
        {
            remaining = character.CurrentHealth - 1;
            if (source is CharacterEntity sourceChar)
            {
                sourceChar.EndDuel();
            }
            character.EndDuel();
        }

        if (remaining > 0)
        {
            character.SetCurrentHealth(character.CurrentHealth - remaining);
        }
    }

    private void ApplyHealToCharacter(CharacterEntity character, int amount, IEntity source)
    {
        character.SetCurrentHealth(character.CurrentHealth + amount);
    }

    private void ApplyDamageToDeployable(DeployableEntity deployable, int amount, IEntity source)
    {
        if (deployable.IsDead)
        {
            return;
        }

        deployable.SetCurrentHealth(deployable.CurrentHealth - amount);

        if (deployable.CurrentHealth > 0)
        {
            return;
        }

        deployable.MarkDead();

        var deployableInfo = SDBInterface.GetDeployable(deployable.Type);
        deployable.SetGibVisuals(deployableInfo?.GibsetId ?? 0);
        Logger.Information("{Name} destroyed", deployable);

        if (deployableInfo?.DeathAbilityid is > 0)
        {
            _shard?.Abilities?.ExecuteDeployableAbility(_shard, deployable, deployableInfo.DeathAbilityid);
        }

        _shard?.EntityMan?.SetRemainingLifetime(deployable, (uint)_rules.CorpseLingerMs);
    }

    private void ApplyHealToDeployable(DeployableEntity deployable, int amount, IEntity source)
    {
        if (deployable.IsDead)
        {
            return;
        }

        deployable.SetCurrentHealth(deployable.CurrentHealth + amount);
    }

    private void ApplyDamageToVehicle(VehicleEntity vehicle, int amount, IEntity source)
    {
        int remaining = amount;

        if (vehicle.CurrentShields > 0)
        {
            int shieldAbsorb = System.Math.Min(remaining, (int)vehicle.CurrentShields);
            vehicle.SetCurrentShields(vehicle.CurrentShields - (uint)shieldAbsorb);
            remaining -= shieldAbsorb;
        }

        if (remaining > 0)
        {
            var newHealth = (uint)System.Math.Max(0, (int)vehicle.CurrentHealth - remaining);
            vehicle.SetCurrentHealth(newHealth);
            if (newHealth == 0)
            {
                vehicle.EjectAllOccupants();
                vehicle.Alive = false;
            }
        }
    }

    private void ApplyHealToVehicle(VehicleEntity vehicle, int amount, IEntity source)
    {
        uint newHealth = System.Math.Min(vehicle.MaxHealth, vehicle.CurrentHealth + (uint)amount);
        vehicle.SetCurrentHealth(newHealth);
        if (newHealth > 0)
        {
            vehicle.Alive = true;
        }
    }
}
