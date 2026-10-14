using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.AreaVisualData;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Controller;
using AeroMessages.GSS.Generic.Event.EncounterView;
using GameServer.Entities;
using GameServer.Entities.AreaVisualData;
using GameServer.StaticDB.Records.customdata.Encounters;
using SinCardTimer = AeroMessages.GSS.Timer;

namespace GameServer.Systems.Encounters.Encounters;

/// <summary>
/// PIN RECONSTRUCTION FIX (BUG-0071): the glider ring course the NPE asks for in mission 471
/// ("Fly Through the Rings to the Mountain Base"). Before this existed, no ring was ever spawned
/// and the objective completed the instant the player touched the glider pad, because
/// MissionService's keyword fallback matched the pad's own "glider" event against it.
///
/// The course spawns one visible ring per <see cref="GliderRingCourseDef.Rings"/> entry, each a
/// proximity-checked AreaVisualData entity carrying the same particle effect the race finish lines
/// already use, and drives the client's race HUD (<see cref="RaceView"/>) so the player sees a
/// ring counter exactly as the original game's glider races did.
///
/// Completion is deliberately forgiving, because this sits in the new player experience and must
/// never soft-lock a character: passing the last ring completes it, and so does simply reaching the
/// destination the objective names (the Mountain Base) even if rings were missed on the way down.
/// </summary>
public class GliderRingCourse : BaseEncounter, IProximityHandler, ICanTimeout
{
    private const uint _pfxRing = 230432; // JetBall_GoalRing_01: persistent looping 3D ring
    private const uint _pfxBeam = 256342; // NPE_GliderTraining_Beam_01: authentic NPE beacon beam
    private const ushort _mapMarkerRace = 26;

    private readonly GliderRingCourseDef _def;
    private readonly List<AreaVisualDataEntity> _ringEntities = [];
    private readonly ulong _startTime;
    private AreaVisualDataEntity _destinationMarker;
    private byte? _guidanceMarkerIndex;
    private int _ringsPassed;
    private bool _finished;

    public GliderRingCourse(IShard shard, ulong entityId, INetworkPlayer soloParticipant, GliderRingCourseDef def)
        : base(shard, entityId, soloParticipant)
    {
        _def = def;
        _startTime = Shard.CurrentTimeLong;

        Shard.EncounterMan?.SetRemainingLifetime(this, def.TimeLimitMs);

        View = new RaceView()
        {
            race_typeProp = 1,
            track_nameProp = 0,
            challenge_nameProp = 0,
            waypoint_counterProp = 0,
            waypoint_goalProp = (ushort)System.Math.Min(def.Rings.Length, ushort.MaxValue),
            lap_counterProp = 0,
            lap_goalProp = 1,
            objective_timerProp = new SinCardTimer()
            {
                Micro = (_startTime + def.TimeLimitMs) * 1000,
                State = SinCardTimer.TimerState.CountingDown,
            },
            race_startedProp = 1,
        };

        SpawnRings();
        SpawnDestinationTrigger();
        UpdateGuidanceMarker();
    }

    public override RaceView View { get; }

    public GliderRingCourseDef Def => _def;

    public int RingsPassed => _ringsPassed;

    public bool Finished => _finished;

    public void OnProximity(BaseEntity sourceEntity, INetworkPlayer player)
    {
        if (_finished || player != SoloParticipant || sourceEntity == null)
        {
            return;
        }

        if (_destinationMarker != null && sourceEntity.EntityId == _destinationMarker.EntityId)
        {
            // Reaching the Mountain Base finishes the course even if rings were missed - the
            // objective's own wording makes the destination the real goal, and the NPE must not
            // strand a player who glided past a ring.
            Complete();
            return;
        }

        var index = _ringEntities.FindIndex(r => r != null && r.EntityId == sourceEntity.EntityId);
        if (index < 0 || index < _ringsPassed)
        {
            return;
        }

        // Count every ring up to and including this one, so clipping the edge of one ring and
        // catching the next still advances the course rather than dead-ending it.
        _ringsPassed = index + 1;
        View.waypoint_counterProp = (ushort)System.Math.Min(_ringsPassed, ushort.MaxValue);

        Shard.Logger?.Information(
            "GliderRingCourse (mission {MissionId}): player passed ring {Ring}/{Total}",
            _def.MissionId,
            _ringsPassed,
            _def.Rings.Length);

        if (_ringsPassed >= _def.Rings.Length)
        {
            Complete();
            return;
        }

        UpdateGuidanceMarker();
    }

    public void OnTimeOut()
    {
        if (_finished)
        {
            return;
        }

        // A timed-out NPE glide must still not block progression: award the objective and clean up.
        Shard.Logger?.Information(
            "GliderRingCourse (mission {MissionId}) timed out after {Passed}/{Total} rings; completing objective anyway to avoid blocking the NPE",
            _def.MissionId,
            _ringsPassed,
            _def.Rings.Length);

        Complete();
    }

    public override void OnSuccess()
    {
        Cleanup();
        base.OnSuccess();
    }

    public override void OnFailure()
    {
        Cleanup();
        base.OnFailure();
    }

    private void SpawnRings()
    {
        if (Shard.EntityMan == null)
        {
            return;
        }

        for (int i = 0; i < _def.Rings.Length; i++)
        {
            var ringPosition = _def.Rings[i];
            var nextPos = (i + 1 < _def.Rings.Length) ? _def.Rings[i + 1] : _def.Destination;
            var flightDir = Vector3.Normalize(nextPos - ringPosition);
            var rotation = flightDir.LengthSquared() > 0.001f
                ? Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateLookAt(Vector3.Zero, flightDir, Vector3.UnitZ))
                : Quaternion.Identity;

            var ring = Shard.EntityMan.SpawnAreaVisualData(ringPosition, new ScopingComponent() { Range = 600 });
            ring.SetPosition(ringPosition);
            ring.AddParticleEffect(new ParticleEffect()
            {
                PfxEntityId = AeroEntityId,
                PfxAssetId = _pfxRing,
                Position = ringPosition,
                Rotation = rotation,
                Unk9 = 1,
                Unk10 = 1,
                Scale = 2.5f,
                HaveUnk4 = 0,
                HaveUnk12 = 0,
            });

            ring.Encounter = new EncounterComponent()
            {
                EncounterId = EntityId,
                Instance = this,
                Events = EncounterComponent.Event.Proximity,
                ProximityDistance = _def.RingRadius,
            };

            Shard.EncounterMan?.AddCheckingOfProximity(ring, this);
            _ringEntities.Add(ring);
        }
    }

    private void SpawnDestinationTrigger()
    {
        if (Shard.EntityMan == null)
        {
            return;
        }

        _destinationMarker = Shard.EntityMan.SpawnAreaVisualData(_def.Destination, new ScopingComponent() { Range = 600 });
        _destinationMarker.SetPosition(_def.Destination);
        _destinationMarker.AddParticleEffect(new ParticleEffect()
        {
            PfxEntityId = AeroEntityId,
            PfxAssetId = _pfxBeam,
            Position = _def.Destination,
            Rotation = Quaternion.Identity,
            Unk9 = 1,
            Unk10 = 1,
            Scale = 1.0f,
            HaveUnk4 = 0,
            HaveUnk12 = 0,
        });
        _destinationMarker.Encounter = new EncounterComponent()
        {
            EncounterId = EntityId,
            Instance = this,
            Events = EncounterComponent.Event.Proximity,
            ProximityDistance = 80,
        };

        Shard.EncounterMan?.AddCheckingOfProximity(_destinationMarker, this);
    }

    private void UpdateGuidanceMarker()
    {
        var character = SoloParticipant?.CharacterEntity;
        if (character == null)
        {
            return;
        }

        var target = _ringsPassed < _def.Rings.Length ? _def.Rings[_ringsPassed] : _def.Destination;

        if (_guidanceMarkerIndex.HasValue)
        {
            character.RemoveMapMarker(_guidanceMarkerIndex.Value);
            _guidanceMarkerIndex = null;
        }

        _guidanceMarkerIndex = character.AddMapMarker(
            EntityId,
            new PersonalMapMarkerData()
            {
                EncounterId = AeroEntityId,
                EncounterMarkerId = new EntityId()
                {
                    Backing = AeroEntityId.Backing,
                    ControllerId = Controller.Generic,
                },
                TitleId = 0,
                HasDuration = 0,
                Position = target,
                MarkerType = _mapMarkerRace,
            });
    }

    private void Complete()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;

        CompleteMissionObjective();
        OnSuccess();
    }

    /// <summary>
    /// Completes the mission's ring objective directly, rather than firing a keyword UI event -
    /// the whole point of BUG-0071 is that keyword matching cannot tell the two glider stages apart.
    /// </summary>
    private void CompleteMissionObjective()
    {
        var player = SoloParticipant;
        if (player == null || Shard.Missions == null)
        {
            return;
        }

        var missionState = Shard.Missions.GetPlayerMission(player.PlayerId, _def.MissionId);
        if (missionState == null)
        {
            return;
        }

        var objective = missionState.Objectives.Values
            .Where(o => o.Status != 2)
            .Where(o => IsRingObjective(o))
            .OrderBy(o => o.Order)
            .FirstOrDefault();

        if (objective == null)
        {
            return;
        }

        Shard.Missions.CompleteObjective(player, _def.MissionId, objective.ObjectiveIdx);
    }

    private static bool IsRingObjective(Missions.ObjectiveProgress objective)
    {
        var title = (objective.Title ?? string.Empty).ToLowerInvariant();

        // "Fly Through the Rings to the Mountain Base" - deliberately matched on Title only. Both
        // stages of mission 471 share the Description "Fly Through Each Ring that Appears", which is
        // exactly why the old description-based matching completed this stage from a pad touch.
        return title.Contains("ring") || title.Contains("fly through");
    }

    private void Cleanup()
    {
        if (_guidanceMarkerIndex.HasValue)
        {
            SoloParticipant?.CharacterEntity?.RemoveMapMarker(_guidanceMarkerIndex.Value);
            _guidanceMarkerIndex = null;
        }

        foreach (var ring in _ringEntities)
        {
            if (ring != null)
            {
                Shard.EntityMan?.Remove(ring);
            }
        }

        _ringEntities.Clear();

        if (_destinationMarker != null)
        {
            Shard.EntityMan?.Remove(_destinationMarker);
            _destinationMarker = null;
        }
    }
}
