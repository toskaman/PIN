using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.ResourceNode.View;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;

namespace GameServer.Entities.Thumper;

public sealed class ThumperEntity : BaseAptitudeEntity, IAptitudeTarget
{
    public ThumperEntity(
        IShard shard,
        ulong eid,
        uint nodeType,
        Vector3 position,
        CharacterEntity owner,
        ResourceNodeBeaconCalldownCommandDef commandDef)
        : base(shard, eid, owner)
    {
        AeroEntityId = new EntityId() { Backing = EntityId, ControllerId = Controller.ResourceNode };
        NodeType = nodeType;
        BeaconType = commandDef.ResourceNodeBeaconId;
        Scoping = new ScopingComponent() { Global = true };
        Position = position;
        LandedAbility = commandDef.LandedAbility;
        CompletedAbility = commandDef.CompletedAbility;
        CalldownTimeMs = commandDef.CalldownTimeMs;

        var beacon = StaticDB.SDBInterface.GetResourceNodeBeacon(commandDef.ResourceNodeBeaconId);
        uint matrixHealth = GetBaseHealthForBeacon(commandDef.ResourceNodeBeaconId, beacon?.Scale ?? 0.5f);

        MaxHealth = commandDef.Health > 0 ? (uint)commandDef.Health : matrixHealth;
        CurrentHealth = MaxHealth;
        Interaction = new InteractionComponent()
          {
              Type = InteractionType.GenericHold,
              CompletedAbilityId = CompletedAbility,
              Radius = 6.0f,
              Height = 5.0f,
              DurationMs = 2000,
          };
        InitFields();
        InitViews();
    }

    public ObserverView ResourceNode_ObserverView { get; set; }

    public INetworkPlayer Player { get; set; }
    public bool IsPlayerOwned => Player != null;

    public uint NodeType { get; set; }
    public uint BeaconType { get; set; }
    public float Progress { get; set; }
    public ThumpingCharacterInfoStruct ThumpingCharacterInfo { get; set; }
    public StateInfoStruct StateInfo { get; set; }
    public ScopeBubbleInfoData ScopeBubble { get; set; } = new ScopeBubbleInfoData()
    {
        Layer = 0,
        Unk2 = 1
    };
    public float Scale { get; set; }

    public uint LandedAbility { get; set; }
    public uint CompletedAbility { get; set; }
    public uint CalldownTimeMs { get; set; }
    public uint MaxHealth { get; set; }
    public uint CurrentHealth { get; private set; }

    /// <summary>True when the health of the thumper is zero.</summary>
    public bool IsDestroyed => CurrentHealth == 0;

    /// <summary>
    ///     True when NPCs can attack the thumper: it has health, and its
    ///     state is between warm-up and departure.
    /// </summary>
    public bool IsAttackable => CurrentHealth > 0
        && StateInfo.State is >= (byte)ThumperState.WARMINGUP and < (byte)ThumperState.LEAVING;

    public static uint GetBaseHealthForBeacon(uint beaconType, float scale = 0.5f)
    {
        // PIN RECONSTRUCTION (user decision, BUG-0075): the 0.7/0.8 open beta system is
        // authoritative for thumpers. Beacons 3701-3708 are the open beta personal/squad tiers, so
        // their tier and class come from that table and are NOT overridden by whatever the shipped
        // 1.7 client SDB says - the shipped DB carries the later, rebalanced values.
        var isOpenBetaBeacon = beaconType is >= 3701 and <= 3708;
        var beacon = isOpenBetaBeacon ? null : StaticDB.SDBInterface.GetResourceNodeBeacon(beaconType);
        var tier = isOpenBetaBeacon
            ? ((beaconType - 3701u) % 4u + 1u)
            : (beacon != null && beacon.Tier > 0 ? (uint)beacon.Tier : 1u);
        var isSquad = isOpenBetaBeacon
            ? beaconType >= 3705
            : ((beacon != null && beacon.Scale >= 0.9f) || scale >= 0.9f);
        return isSquad ? tier switch
        {
            1 => 15000u,
            2 => 28000u,
            3 => 45000u,
            _ => 75000u
        } : tier switch
        {
            1 => 2500u,
            2 => 5000u,
            3 => 8500u,
            _ => 14000u
        };
    }

    public ushort StatusEffectsChangeTime_0 { get; set; }
    public ushort StatusEffectsChangeTime_1 { get; set; }
    public ushort StatusEffectsChangeTime_2 { get; set; }
    public ushort StatusEffectsChangeTime_3 { get; set; }
    public ushort StatusEffectsChangeTime_4 { get; set; }
    public ushort StatusEffectsChangeTime_5 { get; set; }
    public ushort StatusEffectsChangeTime_6 { get; set; }
    public ushort StatusEffectsChangeTime_7 { get; set; }
    public ushort StatusEffectsChangeTime_8 { get; set; }
    public ushort StatusEffectsChangeTime_9 { get; set; }
    public ushort StatusEffectsChangeTime_10 { get; set; }
    public ushort StatusEffectsChangeTime_11 { get; set; }
    public ushort StatusEffectsChangeTime_12 { get; set; }
    public ushort StatusEffectsChangeTime_13 { get; set; }
    public ushort StatusEffectsChangeTime_14 { get; set; }
    public ushort StatusEffectsChangeTime_15 { get; set; }
    public ushort StatusEffectsChangeTime_16 { get; set; }
    public ushort StatusEffectsChangeTime_17 { get; set; }
    public ushort StatusEffectsChangeTime_18 { get; set; }
    public ushort StatusEffectsChangeTime_19 { get; set; }
    public ushort StatusEffectsChangeTime_20 { get; set; }
    public ushort StatusEffectsChangeTime_21 { get; set; }
    public ushort StatusEffectsChangeTime_22 { get; set; }
    public ushort StatusEffectsChangeTime_23 { get; set; }
    public ushort StatusEffectsChangeTime_24 { get; set; }
    public ushort StatusEffectsChangeTime_25 { get; set; }
    public ushort StatusEffectsChangeTime_26 { get; set; }
    public ushort StatusEffectsChangeTime_27 { get; set; }
    public ushort StatusEffectsChangeTime_28 { get; set; }
    public ushort StatusEffectsChangeTime_29 { get; set; }
    public ushort StatusEffectsChangeTime_30 { get; set; }
    public ushort StatusEffectsChangeTime_31 { get; set; }
    public StatusEffectData? StatusEffects_0 { get; set; }
    public StatusEffectData? StatusEffects_1 { get; set; }
    public StatusEffectData? StatusEffects_2 { get; set; }
    public StatusEffectData? StatusEffects_3 { get; set; }
    public StatusEffectData? StatusEffects_4 { get; set; }
    public StatusEffectData? StatusEffects_5 { get; set; }
    public StatusEffectData? StatusEffects_6 { get; set; }
    public StatusEffectData? StatusEffects_7 { get; set; }
    public StatusEffectData? StatusEffects_8 { get; set; }
    public StatusEffectData? StatusEffects_9 { get; set; }
    public StatusEffectData? StatusEffects_10 { get; set; }
    public StatusEffectData? StatusEffects_11 { get; set; }
    public StatusEffectData? StatusEffects_12 { get; set; }
    public StatusEffectData? StatusEffects_13 { get; set; }
    public StatusEffectData? StatusEffects_14 { get; set; }
    public StatusEffectData? StatusEffects_15 { get; set; }
    public StatusEffectData? StatusEffects_16 { get; set; }
    public StatusEffectData? StatusEffects_17 { get; set; }
    public StatusEffectData? StatusEffects_18 { get; set; }
    public StatusEffectData? StatusEffects_19 { get; set; }
    public StatusEffectData? StatusEffects_20 { get; set; }
    public StatusEffectData? StatusEffects_21 { get; set; }
    public StatusEffectData? StatusEffects_22 { get; set; }
    public StatusEffectData? StatusEffects_23 { get; set; }
    public StatusEffectData? StatusEffects_24 { get; set; }
    public StatusEffectData? StatusEffects_25 { get; set; }
    public StatusEffectData? StatusEffects_26 { get; set; }
    public StatusEffectData? StatusEffects_27 { get; set; }
    public StatusEffectData? StatusEffects_28 { get; set; }
    public StatusEffectData? StatusEffects_29 { get; set; }
    public StatusEffectData? StatusEffects_30 { get; set; }
    public StatusEffectData? StatusEffects_31 { get; set; }

    public override void SetStatusEffect(byte index, ushort time, StatusEffectData data)
    {
        Logger.Debug("Thumper.SetStatusEffect Index {index}, Time {time}, Id {id}", index, time, data.Id);

        // Member
        GetType().GetProperty($"StatusEffectsChangeTime_{index}").SetValue(this, time, null);
        GetType().GetProperty($"StatusEffects_{index}").SetValue(this, data, null);

        // ObserverView
        ResourceNode_ObserverView.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(ResourceNode_ObserverView, time, null);
        ResourceNode_ObserverView.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(ResourceNode_ObserverView, data, null);
    }

    public override void ClearStatusEffect(byte index, ushort time, uint debugEffectId)
    {
        Logger.Debug("Thumper.ClearStatusEffect Index {index}, Time {time}, Id {debugEffectId}", index, time, debugEffectId);

        // Member
        GetType().GetProperty($"StatusEffectsChangeTime_{index}").SetValue(this, time, null);
        GetType().GetProperty($"StatusEffects_{index}").SetValue(this, null, null);

        // ObserverView
        ResourceNode_ObserverView.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(ResourceNode_ObserverView, time, null);
        ResourceNode_ObserverView.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(ResourceNode_ObserverView, null, null);
    }

    public void SetProgress(float newProgress)
    {
        Progress = newProgress;
        ResourceNode_ObserverView.ProgressProp = Progress;
    }

    public void SetHostilityInfo(HostilityInfoData newValue)
    {
        HostilityInfo = newValue;
        ResourceNode_ObserverView.HostilityInfoProp = HostilityInfo;
    }

    /// <summary>
    ///     Decreases the thumper health. At zero health, the thumper goes
    ///     to the DESTROYED state.
    /// </summary>
    public void Damage(uint amount)
    {
        if (IsDestroyed)
        {
            return;
        }

        CurrentHealth = amount >= CurrentHealth ? 0 : CurrentHealth - amount;
        ResourceNode_ObserverView.CurrentHealthPctProp = (byte)(CurrentHealth * 100 / MaxHealth);

        if (IsDestroyed)
        {
            TransitionToState(ThumperState.DESTROYED);
        }
    }

    public void TransitionToState(ThumperState newState)
    {
        StateInfo = new StateInfoStruct()
                    {
                        State = (byte)newState,
                        Time = Shard.CurrentTime,
                        CountdownTime = Shard.CurrentTime + newState.CountdownTime(),
                    };
        ResourceNode_ObserverView.StateInfoProp = StateInfo;
        Shard.EntityMan?.FlushChanges(this);
    }

    public override bool IsInteractable()
    {
        return StateInfo.State is (byte)ThumperState.THUMPING or (byte)ThumperState.COMPLETED;
    }

    public override bool CanBeInteractedBy(IEntity other)
    {
        if (!IsInteractable() || other is not CharacterEntity character || !character.IsPlayerControlled)
        {
            return false;
        }

        if (Encounter?.Instance is Systems.Encounters.Encounters.Thumper thumperEncounter)
        {
            if (thumperEncounter.Participants != null && thumperEncounter.Participants.Count > 0)
            {
                if (thumperEncounter.Participants.Contains(character.Player) || thumperEncounter.Participants.Contains(null))
                {
                    return true;
                }
            }
        }

        return true;
    }

    private void InitFields()
    {
        HostilityInfo = new HostilityInfoData { Flags = 0 | HostilityInfoData.HostilityFlags.Faction, FactionId = 1 };
        ThumpingCharacterInfo = new ThumpingCharacterInfoStruct
        {
            OwnerId1 = Owner?.AeroEntityId ?? default,
            OwnerId2 = Owner?.AeroEntityId ?? default,
            Owner = Owner?.ToString() ?? string.Empty,
            Unk = 0f,
        };
        StateInfo = new StateInfoStruct
        {
            State = (byte)ThumperState.LANDING,
            Time = Shard.CurrentTime,
            CountdownTime = Shard.CurrentTime + CalldownTimeMs
        };
    }

    private void InitViews()
    {
        ResourceNode_ObserverView = new ObserverView
        {
            NodeTypeProp = NodeType,
            BeaconIdProp = BeaconType,
            PositionProp = Position,
            ThumpingCharacterInfoProp = ThumpingCharacterInfo,
            StateInfoProp = StateInfo,
            CurrentHealthPctProp = 100,
            MaxHealthProp = MaxHealth,
            ProgressProp = Progress,
            HostilityInfoProp = HostilityInfo,
            PersonalFactionStanceProp = null,
            ScopeBubbleInfoProp = ScopeBubble
        };
    }
}