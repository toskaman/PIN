using System;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS;
using GameServer.Entities.Character;
using GameServer.Systems.Aptitude;

namespace GameServer.Entities.AbilityObject;

public sealed class AbilityObjectEntity : BaseAptitudeEntity
{
    public AbilityObjectEntity(IShard shard, ulong eid, CharacterEntity owner = null)
        : base(shard, eid, owner)
    {
        AeroEntityId = new EntityId() { Backing = EntityId, ControllerId = Controller.Generic };
        Collision = new CollisionComponent
        {
            HitboxCollisionId = 0, // Catch-all default trigger for now until we load it from SDB
            Scale = 1.0f
        };
    }

    public override void SetStatusEffect(byte index, ushort time, StatusEffectData data)
    {
        // Ability objects do not currently replicate status effects to clients via a dedicated view
    }

    public override void ClearStatusEffect(byte index, ushort time, uint debugEffectId)
    {
        // Ability objects do not currently replicate status effects to clients via a dedicated view
    }
}
