using System;
using System.Collections.Generic;
using AeroMessages.GSS;
using GameServer.Entities.Character;
using GameServer.Systems.Aptitude;

namespace GameServer.Entities;

public abstract class BaseAptitudeEntity : BaseEntity, IAptitudeTarget
{
    public const byte MaxEffectCount = 32;
    public const byte InvalidIndex = 255;

    protected EffectState[] ActiveEffects = new EffectState[MaxEffectCount];

    public BaseAptitudeEntity(IShard shard, ulong eid, CharacterEntity owner = null)
    : base(shard, eid)
    {
        Owner = owner;
    }

    public CharacterEntity Owner { get; }

    public List<EffectState> GetActiveEffects() => [.. ActiveEffects];

    public override string ToString()
    {
        return $"{GetType().Name} ({EntityId})";
    }

    public EffectState AddEffect(Effect effect, Context context)
    {
        byte firstFreeIndex = InvalidIndex;
        for (byte i = 0; i < MaxEffectCount; i++)
        {
            if (ActiveEffects[i] == null)
            {
                if (firstFreeIndex == InvalidIndex)
                {
                    firstFreeIndex = i;
                }
            }

            if (ActiveEffects[i]?.Effect.Id == effect.Id)
            {
                // AUDIT: any re-application refreshes a replenishable duration.
                MarkReplenished(ActiveEffects[i]);

                if (ActiveEffects[i].Stacks < effect.MaxStackCount)
                {
                    ActiveEffects[i].Stacks += 1;
                }
                else
                {
                    return new EffectState() { MaxStacksExceeded = true };
                }

                return ActiveEffects[i];
            }
        }

        if (firstFreeIndex == InvalidIndex)
        {
            // fail!
            Logger.Warning("AddEffect but there are too many active effects!");
            firstFreeIndex = 31; // Lets not crash
        }

        var state = new EffectState
        {
            Effect = effect,
            Context = context,
            Time = Shard.CurrentTime,
            Stacks = 1,
            Index = firstFreeIndex,
            LastReplenishTime = Shard.CurrentTime,
        };
        context.EffectState = state;

        ActiveEffects[firstFreeIndex] = state;

        var wireTime = unchecked((uint)(state.Time + context.ClientClockOffset));

        // Retail capture (Charge 35366): effects applied by the activation itself carry the client's ActivatedTime
        // exactly (15252/15253 Time == AbilityActivated.ActivatedTime); the client matches its predicted effect on it.
        if (context.InitTime != 0 && unchecked((int)(wireTime - context.InitTime)) is >= 0 and < 60)
        {
            wireTime = context.InitTime;
        }

        var time = unchecked((ushort)wireTime);
        var data = new StatusEffectData
        {
            Id = state.Effect.Id,
            Initiator = state.Context.Initiator.AeroEntityId,
            Time = wireTime,
            MoreDataFlag = 0
        };
        var index = state.Index;
        if (!IsHiddenEffect(state.Effect.Id))
        {
            SetStatusEffect(index, time, data);
            Shard.EntityMan.FlushChanges(this); // Force flush so that we communicate every change
        }

        return state;
    }

    /// <summary>AUDIT: returns the active instance of an effect, or null.</summary>
    public EffectState FindEffect(uint effectId)
    {
        for (byte i = 0; i < MaxEffectCount; i++)
        {
            if (ActiveEffects[i]?.Effect.Id == effectId)
            {
                return ActiveEffects[i];
            }
        }

        return null;
    }

    public void MarkReplenished(EffectState state)
    {
        uint now = Shard.CurrentTime;
        if (state.LastReplenishTime != 0 && now > state.LastReplenishTime)
        {
            state.ReplenishInterval = now - state.LastReplenishTime;
        }

        state.LastReplenishTime = now;
    }

    public void ClearEffect(EffectState state)
    {
        ActiveEffects[state.Index] = null;
        var time = unchecked((ushort)(state.Context.Shard.CurrentTime + state.Context.ClientClockOffset));
        if (!IsHiddenEffect(state.Effect.Id))
        {
            ClearStatusEffect(state.Index, time, state.Effect.Id);
            Shard.EntityMan.FlushChanges(this); // Force flush so that we communicate every change
        }
    }

    /// <summary>
    /// QA 2026-10-15 (Charge camera lock): retail never replicated Hidden status effects (0 of the 125 effects in the
    /// 2016-11-15 capture are Hidden, while 3.3 % of SDB effects are; Charge's hidden 15456 never appeared in 10/10
    /// activations). The client runs those locally from its predicted chain; replicating them made the client keep
    /// Charge's MaxTurnRate/TurnSpeed x0 after the effect ended. Server logic still runs, only replication is skipped.
    /// </summary>
    internal static bool IsHiddenEffect(uint effectId)
    {
        if (!SkipHiddenEffectReplication)
        {
            return false;
        }

        try
        {
            return global::GameServer.StaticDB.SDBInterface.GetStatusEffectData(effectId)?.Hidden == 1;
        }
        catch (ArgumentNullException)
        {
            return false; // StaticDB not loaded (unit tests)
        }
    }

    /// <summary>Runtime switch for the hidden-effect replication experiment (QA 2026-10-15).</summary>
    public static bool SkipHiddenEffectReplication { get; set; } = true;

    public void ClearAllActiveEffects()
    {
        for (byte i = 0; i < MaxEffectCount; i++)
        {
            var state = ActiveEffects[i];
            if (state != null)
            {
                Shard.Abilities.DoRemoveEffect(state);
            }
        }
    }

    public abstract void SetStatusEffect(byte index, ushort time, StatusEffectData data);
    public abstract void ClearStatusEffect(byte index, ushort time, uint debugEffectId);
}