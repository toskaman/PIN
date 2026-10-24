using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB;

namespace GameServer.Systems.Aptitude;

/// <summary>Gameplay events that registered ability triggers react to (AUDIT reconstruction).</summary>
public enum AbilityTriggerEvent
{
    AbilityActivated,
    DamageDealt,
    AbilityDamageDealt,
    WeaponDamageDealt,
    WeaponHeadshot,
    WeaponBodyshot,
    HealingDealt,
    DeployableSpawned,

    /// <summary>
    /// AUDIT pass 9: a battleframe ability (Ability1-3 / HKM slot, not the auxiliary weapon or medical system) was
    /// activated. Retail capture: Health Surge's heal (5487) followed 10 of 10 Charge activations but none of the 8
    /// Energy Sword (auxiliary) activations made with the same loadout.
    /// </summary>
    FrameAbilityActivated,
}

/// <summary>What dealt a piece of damage (lets triggers tell ability damage from weapon damage).</summary>
public enum DamageKind
{
    Unknown,
    Ability,
    Weapon,
}

/// <summary>
/// AUDIT: reconstruction of RegisterAbilityTrigger / ActivateAbilityTrigger.
///
/// The retail server's trigger data (which event fires which ability) was never released: the SDB only holds the
/// id of each RegisterAbilityTrigger command. For the battleframe specialties, however, the SDB still contains the
/// abilities the triggers fire, with names/descriptions that state the event, e.g.
///   35862 "Energy Intakes (Archangel Passive) - Trigger": "Called on damage dealt, restores ... energy",
///   35579 "Personal Shield Activation (mammoth Passive)": "Provides a shield ... every time he uses an ability",
///   35685 "Reparing Nanites - Deployable spawned": "Ability trigger on deployable spawned".
/// <see cref="Reconstruction"/> maps each registering ability to (event, fired ability) from that evidence. Triggers
/// without such evidence stay no-ops (logged once by the command). Active abilities broadcast AbilityActivated
/// through the ActivateAbilityTrigger command the SDB places right after their cooldown checks.
/// </summary>
public partial class AbilitySystem
{
    /// <summary>Registering ability id -> (event, ability fired). Evidence: dbitems/apt names and descriptions (see summary).</summary>
    public static readonly IReadOnlyDictionary<uint, (AbilityTriggerEvent Event, uint AbilityId)[]> Reconstruction = new Dictionary<uint, (AbilityTriggerEvent, uint)[]>
    {
        // Mammoth - Personal Shield: "When activating an ability, the Mammoth briefly becomes Shielded" -> 35579 "Personal Shield Activation"
        [35501] = [(AbilityTriggerEvent.AbilityActivated, 35579)],

        // Arsenal - Ammo Deployer: "When activating an ability, the Arsenal will deploy ammo" -> 35865 "Ammo Deployer Effect" (SpawnLoot)
        [35864] = [(AbilityTriggerEvent.AbilityActivated, 35865)],

        // Graviton - Radiation Leak: "Consecutively activating abilities causes a build up of radiation" -> 35878 "Radiation Leak Activate"
        [35879] = [(AbilityTriggerEvent.AbilityActivated, 35878)],

        // Archangel - Energy Intakes: "Restores a small amount of energy upon dealing damage" -> 35862 "... - Trigger: Called on damage dealt"
        [35861] = [(AbilityTriggerEvent.DamageDealt, 35862)],

        // Biotech - Siphoning Unit (3 triggers): 35482 "Called on damage/healing dealt", 39825 "Called on ability damage dealt",
        // 41208 "Called on signature weapon damage dealt" - each returns a percentage back to the Biotech as health.
        [35566] = [(AbilityTriggerEvent.HealingDealt, 35482), (AbilityTriggerEvent.AbilityDamageDealt, 39825), (AbilityTriggerEvent.WeaponDamageDealt, 41208)],

        // Dragonfly - Rally: 36999 "Gives the Dragonfly bonus damage for healing someone", 37000 "bonus healing for damaging something"
        [35509] = [(AbilityTriggerEvent.HealingDealt, 36999), (AbilityTriggerEvent.DamageDealt, 37000)],

        // Electron - Dynamic Relay: 37170 "bonus rate of fire for shielding someone", 37171 "bonus shielding for damaging something"
        [37169] = [(AbilityTriggerEvent.HealingDealt, 37170), (AbilityTriggerEvent.DamageDealt, 37171)],

        // Engineer - Repairing Nanites (registered by effect 4064 of ability 35684): 35685 "Ability trigger on deployable spawned"
        [35684] = [(AbilityTriggerEvent.DeployableSpawned, 35685)],

        // Nighthawk - Ambush: 37104 "Activates when a Nighthawk lands a headshot", 37105 "... lands a non-headshot or misses a shot"
        [35348] = [(AbilityTriggerEvent.WeaponHeadshot, 37104), (AbilityTriggerEvent.WeaponBodyshot, 37105)],

        // Perk Health Surge (85818) → 36581 "Power Surge": "Activating an ability heals the user for 15% of their maximum health
        // over 10 seconds" → 36580 "Power Surge - Apply healing effect" (effect 5487). Retail capture 2016-11-15: with the
        // Mammoth loadout (Health Surge slotted), 5487 was added on 10 of 10 Charge activations and on none of the Energy Sword
        // activations of the same loadout (pass 9) → frame abilities only.
        [36581] = [(AbilityTriggerEvent.FrameAbilityActivated, 36580)],

        // Firecat - Incinerator: 35614 "Incinerator - Activated" puts a burning (Fuel Cloud damage) debuff on the target
        [35613] = [(AbilityTriggerEvent.AbilityDamageDealt, 35614)],

        // Tigerclaw - Auxiliary Tanks / E-Tank (item 116550 -> ability 35582)
        [35582] = [(AbilityTriggerEvent.AbilityActivated, 35583)],

        // Rhino - Imminent Threat (item 116552 -> ability 35377)
        [35377] = [(AbilityTriggerEvent.AbilityActivated, 35579)],

        // Recluse - Necrotic Poison (item 116557 -> ability 35621, triggers 35623)
        [35621] = [(AbilityTriggerEvent.AbilityDamageDealt, 35623)],

        // Bastion - Overseer (item 116553 -> ability 35576, triggers 35685 deployable repair/buff)
        [35576] = [(AbilityTriggerEvent.DeployableSpawned, 35685)],
    };

    private readonly Dictionary<ulong, List<(AbilityTriggerEvent Event, uint AbilityId, uint Source)>> _triggers = new();

    [ThreadStatic]
    private static int _triggerDepth;

    /// <summary>Called by RegisterAbilityTrigger: registers the reconstructed triggers of the ability being executed.</summary>
    public bool RegisterReconstructedTriggers(IAptitudeTarget owner, uint registeringAbilityId)
    {
        if (owner == null || !Reconstruction.TryGetValue(registeringAbilityId, out var entries))
        {
            return false;
        }

        if (!_triggers.TryGetValue(owner.EntityId, out var list))
        {
            _triggers[owner.EntityId] = list = new();
        }

        foreach (var (ev, ability) in entries)
        {
            if (!list.Any(t => t.Event == ev && t.AbilityId == ability))
            {
                list.Add((ev, ability, registeringAbilityId));
            }
        }

        return true;
    }

    public void ClearTriggers(ulong ownerEntityId) => _triggers.Remove(ownerEntityId);

    public IReadOnlyList<(AbilityTriggerEvent Event, uint AbilityId, uint Source)> GetTriggers(ulong ownerEntityId) =>
        _triggers.TryGetValue(ownerEntityId, out var l) ? l : Array.Empty<(AbilityTriggerEvent, uint, uint)>();

    /// <summary>Fires the owner's triggers for an event. Triggered abilities never re-raise events (no feedback loops).</summary>
    public void RaiseTrigger(IAptitudeTarget owner, AbilityTriggerEvent ev, IAptitudeTarget target = null, float amount = 0f)
    {
        if (owner == null || _triggerDepth > 0 || !_triggers.TryGetValue(owner.EntityId, out var list) || list.Count == 0)
        {
            return;
        }

        foreach (var (e, abilityId, _) in list.ToArray())
        {
            if (e != ev)
            {
                continue;
            }

            var data = SDBInterface.GetAbilityData(abilityId);
            if (data == null || data.Chain == 0)
            {
                continue;
            }

            _triggerDepth++;
            try
            {
                var chain = Factory.LoadChain(data.Chain);
                var result = new CommandResult { Success = true };
                var context = new Context(_shard, owner)
                {
                    ChainId = data.Chain,
                    AbilityId = abilityId,
                    Targets = target != null ? new AptitudeTargets(target) : new AptitudeTargets(),
                    InitTime = _shard.CurrentTime,
                    ExecutionHint = ExecutionHint.Trigger,
                    TriggerAmount = amount,
                };
                chain.Execute(context, ref result);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Triggered ability {AbilityId} ({Event}) failed for {Owner}", abilityId, ev, owner);
            }
            finally
            {
                _triggerDepth--;
            }
        }
    }

    /// <summary>Damage bookkeeping hook (DamageSystem): raises the dealer's damage triggers.</summary>
    public void OnDamageDealt(IEntity source, IEntity target, int amount, DamageKind kind, bool headshot)
    {
        if (_triggers.Count == 0)
        {
            return;
        }

        // deployables/turrets credit their owner
        IAptitudeTarget dealer = source is CharacterEntity c ? c : ((source as BaseAptitudeEntity)?.Owner ?? source as IAptitudeTarget);
        if (dealer == null)
        {
            return;
        }

        var t = target as IAptitudeTarget;
        RaiseTrigger(dealer, AbilityTriggerEvent.DamageDealt, t, amount);
        if (kind == DamageKind.Ability)
        {
            RaiseTrigger(dealer, AbilityTriggerEvent.AbilityDamageDealt, t, amount);
        }
        else if (kind == DamageKind.Weapon)
        {
            RaiseTrigger(dealer, AbilityTriggerEvent.WeaponDamageDealt, t, amount);
            RaiseTrigger(dealer, headshot ? AbilityTriggerEvent.WeaponHeadshot : AbilityTriggerEvent.WeaponBodyshot, t, amount);
        }
    }
}
