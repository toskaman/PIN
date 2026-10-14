using System;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS;
using AeroMessages.GSS.Deployable.View;
using GameServer.Entities.Character;
using GameServer.Entities.Turret;
using GameServer.Systems.Aptitude;

namespace GameServer.Entities.Deployable;

public sealed class DeployableEntity : BaseAptitudeEntity, IAptitudeTarget
{
    public record class HardpointData(uint Type, ulong EntityId);
    public System.Collections.Generic.List<HardpointData> Hardpoints { get; } = new();

    public DeployableEntity(IShard shard, ulong eid, uint type, uint abilitySrcId, CharacterEntity owner = null)
        : base(shard, eid, owner)
    {
        AeroEntityId = new EntityId() { Backing = EntityId, ControllerId = Controller.Deployable };
        Type = type;
        AbilitySrcId = abilitySrcId;
        InitFields();
        InitViews();
    }

    public ObserverView Deployable_ObserverView { get; set; }
    public HardpointView Deployable_HardpointView { get; set; }

    public INetworkPlayer Player { get; set; }
    public bool IsPlayerOwned => Player != null;
    public Vector3 AimPosition { get; set; }
    public Vector3 AimDirection { get; set; }
    public TurretEntity Turret { get; set; }

    public uint ConstructedTime { get; set; }
    public uint Type { get; set; }
    public uint AbilitySrcId { get; set; }
    public uint GibVisualsID { get; set; }
    public float Scale { get; set; }
    public int MaxHealth { get; private set; }
    public int CurrentHealth { get; private set; }
    public bool IsDead { get; private set; }
    public uint PoweredOnAbility { get; set; }
    public uint PoweredOffAbility { get; set; }
    public byte Level => Deployable_ObserverView?.LevelProp ?? 0;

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
        Logger.Debug("Deployable.SetStatusEffect Index {index}, Time {time}, Id {id}", index, time, data.Id);

        // Member
        GetType().GetProperty($"StatusEffectsChangeTime_{index}").SetValue(this, time, null);
        GetType().GetProperty($"StatusEffects_{index}").SetValue(this, data, null);

        // ObserverView
        Deployable_ObserverView.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Deployable_ObserverView, time, null);
        Deployable_ObserverView.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Deployable_ObserverView, data, null);
    }

    public override void ClearStatusEffect(byte index, ushort time, uint debugEffectId)
    {
        Logger.Debug("Deployable.ClearStatusEffect Index {index}, Time {time}, Id {debugEffectId}", index, time, debugEffectId);

        // Member
        GetType().GetProperty($"StatusEffectsChangeTime_{index}").SetValue(this, time, null);
        GetType().GetProperty($"StatusEffects_{index}").SetValue(this, null, null);

        // ObserverView
        Deployable_ObserverView.GetType().GetProperty($"StatusEffectsChangeTime_{index}Prop").SetValue(Deployable_ObserverView, time, null);
        Deployable_ObserverView.GetType().GetProperty($"StatusEffects_{index}Prop").SetValue(Deployable_ObserverView, null, null);
    }

    public void SetPosition(Vector3 newPosition)
    {
        Position = newPosition;
        Deployable_ObserverView.PositionProp = Position;
    }

    public void SetOrientation(Quaternion newOrientation)
    {
        Orientation = newOrientation;
        Deployable_ObserverView.OrientationProp = Orientation;
    }

    public void SetAimDirection(Vector3 newDirection)
    {
        AimDirection = newDirection;
        Deployable_ObserverView.AimDirectionProp = AimDirection;
    }

    public void SetAimPosition(Vector3 newPosition)
    {
        AimPosition = newPosition;
        Deployable_ObserverView.AimPositionProp = AimPosition;
    }

    public void SetHostilityInfo(HostilityInfoData newValue)
    {
        HostilityInfo = newValue;
        Deployable_ObserverView.HostilityInfoProp = HostilityInfo;
    }

    public void SetMaxHealth(int newValue)
    {
        MaxHealth = newValue;
        Deployable_ObserverView.MaxHealthProp = MaxHealth;
    }

    public void SetCurrentHealth(int newValue)
    {
        CurrentHealth = Math.Min(Math.Max(0, newValue), MaxHealth);
        byte pct = MaxHealth > 0 ? (byte)(((float)CurrentHealth / MaxHealth) * 100) : (byte)0;

        Deployable_ObserverView.CurrentHealthPctProp = pct;
    }

    public void Upgrade(byte level = 1)
    {
        if (Deployable_ObserverView != null)
        {
            Deployable_ObserverView.LevelProp = (byte)Math.Min(255, Deployable_ObserverView.LevelProp + level);
            Deployable_ObserverView.ScalingLevelProp = Deployable_ObserverView.LevelProp;
            Shard.EntityMan?.FlushChanges(this);
        }
    }

    public void SetGibVisuals(uint gibVisualsId)
    {
        GibVisualsID = gibVisualsId;
        Deployable_ObserverView.GibVisualsIDProp = GibVisualsID;
    }

    public void MarkDead()
    {
        IsDead = true;
    }

    public override bool IsInteractable()
    {
        if (Encounter != null && !Encounter.Handles(EncounterComponent.Event.Interaction))
        {
            return false;
        }

        return Interaction != null && Interaction.Type != 0;
    }

    public override bool CanBeInteractedBy(IEntity other)
    {
        return IsInteractable();
    }

    /// <summary>
    /// Removes any nearby shutter-door deployables (type 3014) and despawns them for observing
    /// clients. Returns the pre-removal positions of every door that was actually removed, so
    /// callers that know which character triggered the open (e.g. a terminal interaction) can
    /// additionally push that character through the now-gone door - see
    /// <see cref="PushCharacterThroughDoors"/> and BUG-0073 in research/BUG_DATABASE.md for why
    /// that extra step exists: removing the networked door entity alone does not reliably clear
    /// whatever the client renders/collides with at that doorway.
    /// </summary>
    /// <summary>Retail shutter-door "open" status effect, applied through the player's LocalEffectsController.</summary>
    public const uint ShutterDoorOpenLocalEffect = 11488;

    /// <summary>Effect 11488's own duration (TimeDuration 5000ms) plus a little slack for latency.</summary>
    public const double ShutterDoorOpenSeconds = 6.0;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, (OpenedDoor Door, DateTime Until)> _openForCharacter = new();

    /// <summary>
    /// Opens the shutter door (type 3014) nearest to <paramref name="terminalPosition"/> for one character, the way
    /// the retail server did: a LocalEffectsController entry {door, effect 11488, time}. Returns the door, or null.
    /// </summary>
    public static DeployableEntity OpenShutterDoorForCharacter(IShard shard, CharacterEntity character, Vector3 terminalPosition, float radius = 12.0f)
    {
        var effects = character?.Character_LocalEffectsController;
        if (shard?.Entities == null || effects == null)
        {
            return null;
        }

        var door = shard.Entities.Values
            .OfType<DeployableEntity>()
            .Where(d => d.Type == 3014 && Vector3.Distance(d.Position, terminalPosition) <= radius)
            .OrderBy(d => Vector3.DistanceSquared(d.Position, terminalPosition))
            .FirstOrDefault();
        if (door == null)
        {
            return null;
        }

        var props = typeof(AeroMessages.GSS.Character.Controller.LocalEffectsController).GetProperties()
            .Where(p => p.Name.StartsWith("LocalStatusEffects_") && p.Name.EndsWith("Prop"))
            .OrderBy(p => int.Parse(p.Name["LocalStatusEffects_".Length..^"Prop".Length]))
            .ToList();
        System.Reflection.PropertyInfo free = null;
        foreach (var prop in props)
        {
            var cur = (AeroMessages.GSS.Character.Controller.LocalEffectsData?)prop.GetValue(effects);
            if (cur.HasValue && cur.Value.Effect == ShutterDoorOpenLocalEffect && cur.Value.Entity.Backing == door.AeroEntityId.Backing)
            {
                // Effect 11488 only lasts 5s on the client (DurationChain 1097197 = TimeDuration 5000ms), then the
                // door closes again; a new authorization re-applies it with a fresh time.
                free = prop;
                break;
            }

            if (!cur.HasValue && free == null)
            {
                free = prop;
            }
        }

        if (free == null)
        {
            return null;
        }

        free.SetValue(effects, new AeroMessages.GSS.Character.Controller.LocalEffectsData
        {
            Entity = door.AeroEntityId,
            Effect = ShutterDoorOpenLocalEffect,
            Time = shard.CurrentTime,
        });
        _openForCharacter[character.EntityId] = (new OpenedDoor(door.Position, door.Orientation), DateTime.UtcNow.AddSeconds(ShutterDoorOpenSeconds));
        Serilog.Log.Information("Shutter door {DoorId} at {Pos} opened for character {CharId} ({Slot})", door.EntityId, door.Position, character.EntityId, free.Name);
        return door;
    }

    public static System.Collections.Generic.List<OpenedDoor> OpenNearbyShutterDoors(IShard shard, Vector3 position, float radius = 15.0f)
    {
        if (shard?.Entities == null || shard.EntityMan == null)
        {
            return [];
        }

        var shutterDoors = shard.Entities.Values
            .OfType<DeployableEntity>()
            .Where(d => d.Type == 3014 && Vector3.Distance(d.Position, position) <= radius)
            .ToList();

        var removedDoors = new System.Collections.Generic.List<OpenedDoor>();
        foreach (var door in shutterDoors)
        {
            Serilog.Log.Information("Opening/removing shutter door {DoorId} at {Pos}", door.EntityId, door.Position);
            removedDoors.Add(new OpenedDoor(door.Position, door.Orientation));
            RegisterOpenPassage(shard, new OpenedDoor(door.Position, door.Orientation));
            shard.EntityMan.Remove(door);
        }

        return removedDoors;
    }

    // PIN RECONSTRUCTION FIX (BUG-0073 follow-up): doorways whose shutter door has been opened.
    // The client keeps a blocking surface ~0.4m outside an opened shutter's centre (verified live
    // 2026-10-09 at the inner Verides door: the networked door is gone, a zone reload does not
    // clear it, and the deployable itself has CollisionId 0). Until the real client mechanism is
    // known, an opened doorway is made traversable in BOTH directions by carrying a character
    // who walks into it across to the far side (see TryTraverseOpenPassage, driven from MovementRelay).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IShard, System.Collections.Concurrent.ConcurrentDictionary<Vector3, OpenedDoor>> _openPassages = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, DateTime> _lastPassageTraverse = new();

    public static void RegisterOpenPassage(IShard shard, OpenedDoor door)
    {
        if (shard == null)
        {
            return;
        }

        _openPassages.GetOrCreateValue(shard)[door.Position] = door;
    }

    public static bool TryTraverseOpenPassage(IShard shard, CharacterEntity character)
    {
        if (shard?.Movement == null || character?.Player == null
            || !_openForCharacter.TryGetValue(character.EntityId, out var open) || DateTime.UtcNow > open.Until)
        {
            return false;
        }

        if (_lastPassageTraverse.TryGetValue(character.EntityId, out var last) && (DateTime.UtcNow - last).TotalSeconds < 3.0)
        {
            return false;
        }

        foreach (var door in new[] { open.Door })
        {
            var rel = character.Position - door.Position;
            if (Math.Abs(rel.Z) > 3.0f)
            {
                continue;
            }

            rel.Z = 0;
            var dist = rel.Length();
            if (dist > 1.6f || dist < 0.05f)
            {
                continue;
            }

            // Only carry a character who is actually walking INTO the doorway. Using the movement
            // direction (not just position) avoids ping-ponging on stale client poses right after
            // a carry, and picks the right door axis when the approach is diagonal.
            var vel = new Vector3(character.Velocity.X, character.Velocity.Y, 0f);
            if (vel.Length() < 0.5f)
            {
                // Pressing against the blocking surface reports ~zero velocity; fall back to where
                // the character is facing.
                vel = new Vector3(character.AimDirection.X, character.AimDirection.Y, 0f);
                if (vel.Length() < 0.3f)
                {
                    continue;
                }
            }

            var heading = Vector3.Normalize(vel);
            if (Vector3.Dot(heading, -rel / dist) < 0.2f)
            {
                continue;
            }

            var through = ResolveDoorwayAxis(door.Orientation, heading);
            var along = -Vector3.Dot(rel, through); // how far the character stands on its own side
            var lateral = (rel + (through * along)).Length();
            if (along < 0.2f || lateral > 1.5f)
            {
                continue;
            }

            var destination = new Vector3(
                door.Position.X + (through.X * 3.5f),
                door.Position.Y + (through.Y * 3.5f),
                Math.Max(character.Position.Z, door.Position.Z) + 0.3f);

            _lastPassageTraverse[character.EntityId] = DateTime.UtcNow;
            Serilog.Log.Information("TryTraverseOpenPassage: carrying {EntityId} through opened door at {Door} to {To}", character.EntityId, door.Position, destination);
            shard.Movement.TeleportCharacter(character.Player, character, destination);
            return true;
        }

        return false;
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0073): shutter-door deployables (type 3014) have no server-side
    /// collision (CollisionId 0 - "non-collidable/trigger" in the SDB), and removing the networked
    /// entity is confirmed to reach the client (ScopeOut), yet players still reported an invisible
    /// wall at the doorway after opening it. The real client-side mechanism that clears whatever
    /// actually blocks that passage (almost certainly baked level collision) could not be
    /// identified from this codebase alone. Since the confirmed-working <c>ForcedMovement</c> Type 1
    /// mechanism (the same one used for teleport/respawn, and for the glider pad fix) can reposition
    /// a character regardless of local client collision, this nudges the interacting character a
    /// short distance past the door's position - in the direction they were already heading through
    /// it - so they end up on the far side even if the passage never visually/physically "opens" for
    /// them. This is a pragmatic workaround, not a resolution of the underlying client protocol gap.
    /// </summary>
    public static void PushCharacterThroughDoors(IShard shard, CharacterEntity character, System.Collections.Generic.List<OpenedDoor> removedDoors, float pushDistance = 3.0f)
    {
        if (shard?.Movement == null || character?.Player == null || removedDoors == null || removedDoors.Count == 0)
        {
            return;
        }

        // If several doors were removed by this interaction, push through whichever one the
        // character is actually standing closest to.
        var door = removedDoors
            .OrderBy(d => Vector3.DistanceSquared(d.Position, character.Position))
            .First();

        var approach = door.Position - character.Position;
        approach.Z = 0;
        var distanceToDoor = approach.Length();

        // Only meant to nudge a character standing near the door they just opened (e.g. via a
        // terminal interaction). Guard against ever being called from a context where the character
        // is far away - this must never turn into a long-distance teleport.
        const float maxPushTriggerDistance = 25.0f;
        if (distanceToDoor > maxPushTriggerDistance)
        {
            return;
        }

        if (distanceToDoor < 0.01f)
        {
            approach = character.AimDirection != Vector3.Zero ? character.AimDirection : Vector3.UnitX;
            approach.Z = 0;
            if (approach.LengthSquared() < 0.001f)
            {
                approach = Vector3.UnitX;
            }
            else
            {
                approach = Vector3.Normalize(approach);
            }
        }
        else
        {
            approach /= distanceToDoor;
        }

        var through = ResolveDoorwayAxis(door.Orientation, approach);

        var destination = new Vector3(
            door.Position.X + (through.X * pushDistance),
            door.Position.Y + (through.Y * pushDistance),
            door.Position.Z);

        Serilog.Log.Information("PushCharacterThroughDoors: nudging character {EntityId} from {From} to {To} (door at {Door})", character.EntityId, character.Position, destination, door.Position);
        shard.Movement.TeleportCharacter(character.Player, character, destination);
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0073): picks the axis a character should be moved along to end up
    /// on the far side of a doorway. The raw character-to-door vector is a poor answer on its own,
    /// because the control terminal is usually offset to one side of the door it opens - for the two
    /// tutorial pairs in zone 448 the offset is roughly 45 degrees and roughly 0 degrees - so simply
    /// extending that vector past the door can drive the character into the wall beside the opening
    /// rather than through it. Shutter doors carry a pure yaw orientation in the static data, so
    /// snap the approach direction onto whichever of the door's own horizontal axes it best matches,
    /// then orient that axis to point away from the character.
    /// </summary>
    public static Vector3 ResolveDoorwayAxis(Quaternion doorOrientation, Vector3 approachDirection)
    {
        Vector3[] candidates =
        [
            Vector3.Transform(Vector3.UnitX, doorOrientation),
            Vector3.Transform(Vector3.UnitY, doorOrientation)
        ];

        var best = approachDirection;
        var bestAlignment = -1.0f;

        foreach (var candidate in candidates)
        {
            var axis = new Vector3(candidate.X, candidate.Y, 0f);

            if (axis.LengthSquared() < 0.0001f)
            {
                continue;
            }

            axis = Vector3.Normalize(axis);

            var dot = Vector3.Dot(axis, approachDirection);
            var alignment = Math.Abs(dot);

            if (alignment > bestAlignment)
            {
                bestAlignment = alignment;
                best = dot < 0 ? -axis : axis;
            }
        }

        return best;
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0073): the pose of a shutter door at the moment it was removed.
    /// The orientation matters as much as the position - see <see cref="ResolveDoorwayAxis"/>.
    /// </summary>
    public readonly record struct OpenedDoor(Vector3 Position, Quaternion Orientation);

    private void InitFields()
    {
        Position = new Vector3();
        Orientation = Quaternion.Identity;
        AimPosition = new Vector3();
        AimDirection = new Vector3(0.70707911253f, 0.707134246826f, 1f);
        HostilityInfo = new HostilityInfoData { Flags = 0 | HostilityInfoData.HostilityFlags.Faction, FactionId = 1 };
        ConstructedTime = Shard.CurrentTime;
    }

    private void InitViews()
    {
        Deployable_ObserverView = new ObserverView
        {
            TypeProp = Type,
            OwningEntityProp = Owner?.AeroEntityId ?? new EntityId { Backing = 0 },
            AbilitySrcIdProp = AbilitySrcId,
            PositionProp = Position,
            OrientationProp = Orientation,
            AimPositionProp = AimPosition,
            AimDirectionProp = AimDirection,
            ConstructedTimeProp = ConstructedTime,
            CurrentHealthPctProp = 100,
            MaxHealthProp = MaxHealth,
            LevelProp = 0,
            ScalingLevelProp = 0,
            GibVisualsIDProp = GibVisualsID,
            HostilityInfoProp = HostilityInfo,
            AttachedToProp = new EntityId { Backing = 0 },
            CharacterStatsProp = new CharacterStatsData
            {
                ItemAttributes = [],
                Unk1 = 0,
                WeaponA = [],
                Unk2 = 0,
                WeaponB = [],
                Unk3 = 0,
                AttributeCategories1 = [],
                AttributeCategories2 = []
            },
            WarpaintColorsProp = [],
            PersonalFactionStanceProp = null,
            SinFlagsProp = 0,
            SinFactionsAcquiredByProp = null,
            SinTeamsAcquiredByProp = null,
            SinCardTypeProp = 0,
            SinCardFields_0Prop = null,
            SinCardFields_1Prop = null,
            SinCardFields_2Prop = null,
            SinCardFields_3Prop = null,
            SinCardFields_4Prop = null,
            SinCardFields_5Prop = null,
            SinCardFields_6Prop = null,
            SinCardFields_7Prop = null,
            SinCardFields_8Prop = null,
            SinCardFields_9Prop = null,
            SinCardFields_10Prop = null,
            SinCardFields_11Prop = null,
            SinCardFields_12Prop = null,
            SinCardFields_13Prop = null,
            SinCardFields_14Prop = null,
            SinCardFields_15Prop = null,
            SinCardFields_16Prop = null,
            SinCardFields_17Prop = null,
            SinCardFields_19Prop = null,
        };

        // Hardpoints are added post-construction via AddHardpoint()
    }

    public void AddHardpoint(uint type, ulong entityId, AeroMessages.Common.Controller controllerId)
    {
        Hardpoints.Add(new HardpointData(type, entityId));
        if (Deployable_HardpointView == null)
        {
            Deployable_HardpointView = new HardpointView
            {
                HardpointChildTypeProp = type,
                HardpointChildIdProp = new HardpointChildIDData 
                { 
                    HaveChild = (byte)(entityId != 0 ? 1 : 0),
                    ChildId = new EntityId { Backing = entityId, ControllerId = controllerId }
                }
            };
        }
    }
}