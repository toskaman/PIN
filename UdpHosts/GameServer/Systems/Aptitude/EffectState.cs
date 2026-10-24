namespace GameServer.Systems.Aptitude;

public class EffectState
{
    public Effect Effect;
    public Context Context;
    public byte Index;
    public uint Time;
    public ulong LastUpdateTime;
    public byte Stacks = 1;
    public bool MaxStacksExceeded;

    // AUDIT: replenishable-duration bookkeeping (ReplenishEffectDuration / ReplenishableDuration).
    public uint LastReplenishTime;
    public uint ReplenishInterval;

    // AUDIT: absolute expiry (shard time, ms) for effects without a DURATION chain, set by RegisterTimedTrigger. 0 = none.
    public ulong ExpireAt;
}