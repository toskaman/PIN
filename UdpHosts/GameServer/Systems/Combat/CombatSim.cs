using System;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Thumper;
using GameServer.Entities.Vehicle;
using GameServer.StaticDB;
using GameServer.Systems.SystemEvents;
using Serilog;

namespace GameServer.Systems.Combat;

public class CombatSim
{
    private static readonly ILogger _logger = Log.ForContext<CombatSim>();

    private readonly IShard _shard; // Time in HitFeedback, EntityManager doesnt have Entities
    private readonly IEventBus _eventBus;
    private readonly EntityManager.EntityManager _entityMan;
    private readonly DamageSystem _damage;
    private readonly HitFeedback _feedback;
    private readonly FactionHostility _hostility;

    public CombatSim(IEventBus eventBus, EntityManager.EntityManager entityMan, DamageSystem damage, IShard shard)
    {
        _eventBus = eventBus;
        _entityMan = entityMan;
        _damage = damage;
        _shard = shard;

        _feedback = new HitFeedback(_shard);
        _hostility = new FactionHostility();

        _eventBus.Subscribe<ProjectileHitEvent>(OnProjectileHit);
    }

    private void OnProjectileHit(ProjectileHitEvent evt)
    {
        _shard.Entities.TryGetValue(evt.TargetId, out IEntity target);
        _shard.Entities.TryGetValue(evt.SourceId, out IEntity source);

        if (target == null)
        {
            _logger.Warning("Dropping ProjectileHitEvent hit because could not get target {targetId}", evt.TargetId);
            return;
        }

        if (source == null)
        {
            _logger.Warning("Dropping ProjectileHitEvent hit because could not get source {sourceId}", evt.SourceId);
            return;
        }

        if (!IsDamageable(target))
        {
            return;
        }

        if (!IsHostile(source, target))
        {
            return;
        }

        var dmg = evt.DamageAmount;
        if (evt.DamageMod > 0f)
        {
            dmg = (int)MathF.Round(dmg * evt.DamageMod);
        }
        else if (evt.HeadShot)
        {
            dmg = (int)MathF.Round(dmg * 1.5f);
        }

        // Apply SDB armor class / damage response mitigation curve
        byte responseId = GetDamageResponseId(target);
        float mitigation = SDBInterface.GetDamageMitigationMultiplier(responseId, evt.DamageType);
        if (mitigation > 0f && Math.Abs(mitigation - 1.0f) > 0.001f)
        {
            dmg = Math.Max(1, (int)MathF.Round(dmg * mitigation));
        }

        if (dmg <= 0)
        {
            return;
        }

        _damage.ApplyDamage(target, dmg, source, global::GameServer.Systems.Aptitude.DamageKind.Weapon, evt.HeadShot);
        _feedback.TookDebugHit(target, source, dmg, evt.HeadShot, evt.Crit);
        if (source is CharacterEntity sourceChar && sourceChar.IsPlayerControlled && sourceChar.Player?.Preferences?.DebugWeapon != 0)
        {
            _eventBus.Enqueue(new DebugChatDirectMessageEvent($"You hit {evt.ShapeName} of {target}", sourceChar.Player));
        }
    }

    private byte GetDamageResponseId(IEntity entity)
    {
        if (entity is CharacterEntity character)
        {
            return character.GetDamageResponseId();
        }

        return 0;
    }

    private bool IsDamageable(IEntity target)
    {
        return target switch
        {
            CharacterEntity character => character.IsAlive && character.CurrentHealth > 0,
            ThumperEntity thumper => thumper.IsAttackable,
            DeployableEntity deployable => !deployable.IsDead && deployable.CurrentHealth > 0,
            VehicleEntity vehicle => vehicle.Alive && vehicle.CurrentHealth > 0,
            _ => false
        };
    }

    private uint GetFactionId(IEntity entity)
    {
        if (entity is CharacterEntity character)
        {
            return character.HostilityInfo.FactionId;
        }

        if (entity is ThumperEntity thumper)
        {
            return thumper.HostilityInfo.FactionId;
        }

        if (entity is DeployableEntity deployable)
        {
            return deployable.HostilityInfo.FactionId;
        }

        if (entity is VehicleEntity vehicle)
        {
            return vehicle.HostilityInfo.FactionId;
        }

        return 0;
    }

    private bool IsHostile(IEntity source, IEntity target)
    {
        if (source.EntityId == target.EntityId)
        {
            return false;
        }

        // Neutral-fauna Monster records can take player weapon damage without becoming aggressive.
        // Keep allied NPCs protected, and keep attack selection/aggression in HostilityResolver.
        if (source is CharacterEntity { IsPlayerControlled: true } &&
            target is CharacterEntity { IsPlayerControlled: false } monster &&
            SDBInterface.GetMonster(monster.TypeId) != null &&
            FactionHostility.GetFactionGroup(monster.HostilityInfo.FactionId) == FactionHostility.FactionGroup.Neutral)
        {
            return true;
        }

        uint sourceFaction = GetFactionId(source);
        uint targetFaction = GetFactionId(target);

        // Entities of the same non-zero faction are allies (e.g. players in Accord)
        if (sourceFaction != 0 && sourceFaction == targetFaction)
        {
            return false;
        }

        if (sourceFaction != 0 && targetFaction != 0)
        {
            return _hostility.IsHostileFaction(sourceFaction, targetFaction);
        }

        return true;
    }
}
