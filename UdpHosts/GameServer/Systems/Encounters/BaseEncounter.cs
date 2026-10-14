using System;
using System.Collections.Generic;
using System.Linq;
using Aero.Gen;
using AeroMessages.Common;
using AeroMessages.GSS.Generic;
using GameServer.Entities.Character;

namespace GameServer.Systems.Encounters;

public abstract class BaseEncounter : IEncounter
{
    protected static readonly Random Rng = new();

    protected BaseEncounter(IShard shard, ulong entityId, HashSet<INetworkPlayer> participants)
    {
        Shard = shard;
        EntityId = entityId;
        AeroEntityId = new EntityId() { Backing = EntityId, ControllerId = Controller.Encounter };
        Participants = participants != null
            ? new HashSet<INetworkPlayer>(participants.Where(p => p != null))
            : new HashSet<INetworkPlayer>();
    }

    protected BaseEncounter(IShard shard, ulong entityId, INetworkPlayer soloParticipant)
        : this(shard, entityId, soloParticipant != null ? [soloParticipant] : [])
    {
    }

    public IShard Shard { get; protected set; }
    public ulong EntityId { get; }
    public EntityId AeroEntityId { get; protected set; }

    public HashSet<INetworkPlayer> Participants { get; }
    public INetworkPlayer SoloParticipant => Participants.FirstOrDefault();
    public virtual IAeroEncounter View => null;

    public virtual void OnUpdate(ulong currentTime)
    {
    }

    public virtual void OnSignal()
    {
    }

    public virtual void OnSuccess()
    {
        // PIN RECONSTRUCTION AUDIT FIX (H-8): Base encounter success path.
        // Subclasses that call base.OnSuccess() will trigger encounter removal.
        // Encounter-specific rewards (XP, crystite, loot) must be dispatched BEFORE calling
        // base.OnSuccess() via the protected helpers:
        //   RewardWithResource(resourceId, quantity)          — grants resource to all participants
        //   RewardWithResource(resourceId, quantity, quality) — grants resource with quality tier
        // Example from ThumperEncounter, GliderChallenge, etc.:
        //   protected override void OnSuccess()
        //   {
        //       RewardWithResource(10, 150);  // 150 crystite
        //       base.OnSuccess();
        //   }
        // Note: If no subclass override provides rewards, the encounter completes silently.
        // This is intentional for encounters that handle rewards via their own event chain
        // (e.g. LootService drops, mission reward callbacks).
        Shard.EncounterMan?.Remove(this);
    }

    public virtual void OnFailure()
    {
        Shard.EncounterMan?.Remove(this);
    }

    protected void PlayDialog(uint id)
    {
        var msg = new PlayDialogScriptMessage() { DialogId = id, Unk1 = [0] };

        foreach (var p in Participants)
        {
            if (p?.NetChannels != null && p.CharacterEntity != null && p.NetChannels.ContainsKey(ChannelType.ReliableGss))
            {
                p.NetChannels[ChannelType.ReliableGss].SendMessage(msg, p.CharacterEntity.EntityId);
            }
        }
    }

    /// <summary>
    /// PIN RECONSTRUCTION (BUG-0078): awards a resource carrying its classic 0.7/0.8 quality level,
    /// so that what a player extracts from a rich vein is what later determines the quality of the
    /// items they craft from it.
    /// </summary>
    protected void RewardWithResource(uint resourceId, uint quantity, uint qualityLevel)
    {
        foreach (var p in Participants)
        {
            p?.Inventory?.AddResource(resourceId, quantity, qualityLevel);
        }
    }

    protected void RewardWithResource(uint resourceId, uint quantity)
    {
        foreach (var p in Participants)
        {
            // AUDIT pass 6: crystite rewards get the money gain modifiers (CharacterEntity.Gains.cs)
            uint q = resourceId == 10 && p?.CharacterEntity != null ? quantity + p.CharacterEntity.GainBonus(GainKind.Money, quantity) : quantity;
            p?.Inventory?.AddResource(resourceId, q);
        }
    }
}