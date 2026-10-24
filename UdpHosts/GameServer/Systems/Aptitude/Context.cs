using System;
using System.Collections.Generic;
using System.Numerics;
using GameServer.Enums;

namespace GameServer.Systems.Aptitude;

public class Context
{
    public Context(IShard shard, IAptitudeTarget initiator)
    {
        Shard = shard;
        Initiator = initiator;
        Self = initiator;
        Abilities = shard.Abilities;
        Targets = new AptitudeTargets();
        FormerTargets = new AptitudeTargets();
        InitPosition = initiator.Position;
        InitOrientation = initiator.Orientation;
        ExecutionId = Guid.NewGuid();
    }

    public uint ChainId { get; set; }
    public uint AbilityId { get; set; }
    public bool Success { get; set; }
    public IShard Shard { get; set; }
    public AbilitySystem Abilities { get; set; }
    public IAptitudeTarget Self { get; set; }
    public IAptitudeTarget Initiator { get; set; }
    public AptitudeTargets Targets { get; set; }
    public AptitudeTargets FormerTargets { get; set; }
    public Stack<AptitudeTargets> TargetStack { get; set; } = new();
    public float Register { get; set; }
    public float FormerRegister { get; set; }
    public int Bonus { get; set; }
    public uint InitTime { get; set; }

    /// <summary>Client activation clock minus server clock at activation (QA 2026-10-15, Charge pitch lock): the
    /// replicated status effect / cancel times are on the client's ability timeline, as in the retail capture.</summary>
    public int ClientClockOffset { get; set; }
    public Vector3 InitPosition { get; set; }
    public Quaternion InitOrientation { get; set; }
    public ExecutionHint ExecutionHint { get; set; }
    public Guid ExecutionId { get; set; }
    public CommandResult PreviousResult { get; set; }

    // AUDIT: runtime bookkeeping shared by activation/cooldown/consumable/replenish commands.

    /// <summary>Set once an activation command (Instant/Staged/Timed) has committed the activation.</summary>
    public bool ActivationCommitted { get; set; }

    /// <summary>Set once AbilityActivated has been sent to the owning client for this execution.</summary>
    public bool ActivationMessageSent { get; set; }

    /// <summary>Item that triggered this execution (consumable / calldown / ability module), 0 if none.</summary>
    public uint ItemSdbId { get; set; }

    /// <summary>Set when a ConsumeItem command in the chain already consumed <see cref="ItemSdbId"/>.</summary>
    public bool ItemConsumed { get; set; }

    /// <summary>Round 26: package rewards rolled by ShowRewardScreen, granted by ConsumeItem when it removes the package.</summary>
    public List<(uint SdbId, uint Quantity)> PendingPackageRewards { get; set; }

    /// <summary>Set by ReplenishEffectDuration: the next effect application refreshes an existing instance instead of stacking.</summary>
    public bool ReplenishNextEffect { get; set; }

    /// <summary>AUDIT: the effect instance this context belongs to (set for effect apply/update/duration/remove chains).</summary>
    public EffectState EffectState { get; set; }

    /// <summary>AUDIT: position chosen by SetTargetOffset (aim point / initiation point), used by RequireInRange(Useoffset).</summary>
    public System.Numerics.Vector3? OffsetPosition { get; set; }

    // AUDIT: vehicle spawned by a calldown command of this execution (used by MountVehicle).
    public global::GameServer.Entities.IEntity SpawnedVehicle { get; set; }

    /// <summary>AUDIT: item stat most recently loaded by LoadRegisterFromItemStat (tells ModifyDamage* what the register holds).</summary>
    public ushort LastItemStat { get; set; }

    /// <summary>AUDIT: weapon damage chosen by SetWeaponDamage for InflictDamage/HealDamage with Weapondamage=1.</summary>
    public float? WeaponDamage { get; set; }

    /// <summary>AUDIT: amount (damage/healing) of the event that fired this triggered ability (LoadRegisterFromDamage).</summary>
    public float TriggerAmount { get; set; }

    public Dictionary<ICommand, ICommandActiveContext> Actives { get; set; } = [];

    public Dictionary<AptitudeStat, ActiveStatModifier> StatChangelist { get; } = new();

    public static Context CopyContext(Context original)
    {
        return new Context(original.Shard, original.Initiator)
        {
            ChainId = original.ChainId,
            AbilityId = original.AbilityId,
            Success = original.Success,
            Shard = original.Shard,
            Abilities = original.Abilities,
            Self = original.Self,
            Initiator = original.Initiator,
            Targets = original.Targets,
            FormerTargets = original.FormerTargets,
            TargetStack = original.TargetStack,
            Register = original.Register,
            Bonus = original.Bonus,
            InitTime = original.InitTime,
            ClientClockOffset = original.ClientClockOffset,
            InitPosition = original.InitPosition,
            InitOrientation = original.InitOrientation,
            ExecutionHint = original.ExecutionHint,
            ExecutionId = original.ExecutionId,
            ItemSdbId = original.ItemSdbId,
        };
    }

    /*
    public uint NamedVar;
    public uint Interaction;
    public uint SourceContext;
    public uint SourceEffect;
    */
}