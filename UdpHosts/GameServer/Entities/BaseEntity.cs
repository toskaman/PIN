using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS;
using Serilog;

namespace GameServer.Entities;

public class BaseEntity : IEntity
{
    protected static readonly ILogger Logger = Log.ForContext<BaseEntity>();

    public BaseEntity(IShard shard, ulong id)
    {
        Shard = shard;
        EntityId = id;
        AeroEntityId = new EntityId() { Backing = EntityId, ControllerId = Controller.Generic };
    }

    public ulong EntityId { get; }
    public EntityId AeroEntityId { get; protected set; }
    public IShard Shard { get; private set; }

    /// <summary>Moves this entity to another shard (zone transfer, release gate 2026-09-28). Caller detaches it first.</summary>
    public void RehomeTo(IShard shard) => Shard = shard ?? throw new System.ArgumentNullException(nameof(shard));
    public Vector3 Position { get; set; } = Vector3.Zero;
    public Quaternion Orientation { get; set; } = Quaternion.Identity;
    public HostilityInfoData HostilityInfo { get; set; }

    public CollisionComponent Collision { get; set; }
    public InteractionComponent Interaction { get; set; }
    public ScopingComponent Scoping { get; set; }
    public EncounterComponent Encounter { get; set; }

    public virtual bool IsInteractable()
    {
        return Interaction != null && Interaction.Type != 0;
    }

    public virtual bool CanBeInteractedBy(IEntity other)
    {
        return IsInteractable();
    }

    public byte GetInteractionType()
    {
        return (Interaction != null) ? (byte)Interaction.Type : (byte)0;
    }

    public uint GetInteractionDuration()
    {
        return (Interaction != null) ? Interaction.DurationMs : 0;
    }

    public bool IsGlobalScope()
    {
        return (Scoping != null) && Scoping.Global;
    }

    public float GetScopeRange()
    {
        return (Scoping != null && Scoping.Range > 0) ? Scoping.Range : 380f;
    }
}