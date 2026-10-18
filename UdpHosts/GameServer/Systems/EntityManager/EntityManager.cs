using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using Aero.Gen;
using Aero.Protocol;
using AeroMessages.GSS.AreaVisualData.View;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Melding.View;
using GameServer.Data;
using GameServer.Entities;
using GameServer.Entities.AreaVisualData;
using GameServer.Entities.Carryable;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.Melding;
using GameServer.Entities.MeldingBubble;
using GameServer.Entities.Outpost;
using GameServer.Entities.Thumper;
using GameServer.Entities.TinyObject;
using GameServer.Entities.Turret;
using GameServer.Entities.Vehicle;
using GameServer.Extensions;
using GameServer.Protocol;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.StaticDB.Records.customdata.Encounters;
using GameServer.Systems.Aptitude;
using GameServer.Systems.EntityManager.Spatial;
using Serilog;
using Timer = System.Threading.Timer;

namespace GameServer.Systems.EntityManager;

public class EntityManager
{
    private const byte _serverId = 31;
    private readonly IShard _shard;
    private readonly ILogger _logger;
    private readonly ulong _updateFlushIntervalMs = 5;
    private readonly ulong _scopeInIntervalMs = 20;
    private readonly ulong _scopeCheckIntervalMs = 5000;
    private readonly ulong _lifetimeCheckIntervalMs = 1000;

    // Fast-movers (vehicles) can cross the default 400m scope range in well under the
    // 5000ms full scope pass (e.g. a ground vehicle at 100 km/h covers ~140m in that
    // window), so approaching players/vehicles can pop in very late. Rather than
    // shortening the full O(entities x players) pass for everyone - which would be an
    // expensive, unproven change to a hot path - vehicles are re-checked on their own,
    // much shorter interval against a small spatial index of player positions, which is
    // cheap because vehicle count and player count are both small relative to total
    // entity count. The regular 5000ms pass remains the correctness safety net (scope-out
    // for vehicles, and everything else) and is untouched.
    private readonly ulong _fastScopeCheckIntervalMs = 250;
    private readonly SpatialGrid<INetworkPlayer> _playerGrid = new(cellSize: 100f);

    private readonly ConcurrentDictionary<ulong, HashSet<INetworkPlayer>> _scopedPlayersByEntity = new();
    private readonly ConcurrentQueue<ScopeInRequest> _queuedScopeIn = new();
    private readonly ConcurrentDictionary<ulong, Lifetime> _lifetimeByEntity = new();
    private uint _counter;
    private ulong _lastUpdateFlush;
    private ulong _lastScopeIn;
    private ulong _lastScopeCheck;
    private ulong _lastFastScopeCheck;
    private ulong _lastLifetimeCheck;
    private bool _hasSpawnedZoneEntities;

    // PIN RECONSTRUCTION FIX (BUG-0072): tracks which zone ids have already had their
    // zone entities (deployables/meldings/outposts/temp test entities) spawned on this
    // shard, so ActivateZoneEntities can be called repeatedly (e.g. once from Tick()'s
    // startup path and again from Shard.ActivateZone on a zone switch) without double-
    // spawning a zone that was already populated.
    private readonly System.Collections.Generic.HashSet<uint> _activatedZoneIds = new();
    private readonly ConcurrentQueue<uint> _pendingAmbientZones = new();

    public EntityManager(IShard shard)
    {
        _shard = shard;
        _logger = shard.Logger.ForContext<EntityManager>();
    }

    public int GetNumberOfScopedEntities(IPlayer player)
    {
        return _scopedPlayersByEntity.Values.Count(set =>
        {
            lock (set)
            {
                return set.Contains(player);
            }
        });
    }

    public bool HasScopedInEntity(ulong entityId, INetworkPlayer player)
    {
        if (_scopedPlayersByEntity.TryGetValue(entityId, out var players))
        {
            lock (players)
            {
                return players.Contains(player);
            }
        }

        return false;
    }

    public CharacterEntity SpawnCharacter(uint typeId, Vector3 position, CharacterEntity owner = null, bool canBleedout = false, byte level = 0)
    {
        var characterEntity = new CharacterEntity(_shard, _shard.GetNextGuid(), owner);
        byte mobLevel = level > 0 ? level : GetInferredLevelForPosition(position);
        characterEntity.SetLevel(mobLevel);
        characterEntity.LoadMonster(typeId);
        characterEntity.CanBleedout = canBleedout;
        characterEntity.SetCharacterState(CharacterStateData.CharacterStatus.Living, _shard.CurrentTime);

        // Ground height snapping for non-flying entities
        if (_shard.Physics != null && !IsFlyingMonster(typeId))
        {
            var groundZ = _shard.Physics.GetGroundHeight(position, probeUp: 5f, probeDown: 50f);
            if (groundZ.HasValue)
            {
                position.Z = groundZ.Value;
            }
        }

        characterEntity.SetPosition(position);
        characterEntity.SetSpawnPose();
        _shard.Physics?.CreateKineticEntity(characterEntity);
        _shard.Physics?.UpdateEntity(characterEntity);
        _shard.CharacterLifecycle?.OnCharacterCreated(characterEntity);
        Add(characterEntity.EntityId, characterEntity);
        return characterEntity;
    }

    public CharacterEntity SpawnCharacter(uint typeId, Vector3 position, Quaternion orientation, CharacterEntity owner = null, bool canBleedout = false, byte level = 0)
    {
        var entity = SpawnCharacter(typeId, position, owner, canBleedout, level);
        entity.SetOrientation(orientation);
        var forward = Vector3.Transform(Vector3.UnitY, orientation);
        entity.SetAimDirection(forward);
        entity.SetSpawnPose();
        return entity;
    }

    public byte GetInferredLevelForPosition(Vector3 position)
    {
        if (_shard != null && _shard.Outposts != null && _shard.Settings != null &&
            _shard.Outposts.TryGetValue(_shard.Settings.ZoneId, out var zoneOutposts) && zoneOutposts.Count > 0)
        {
            var nearest = zoneOutposts.Values.MinBy(op => Vector3.DistanceSquared(position, op.Position));
            if (nearest != null)
            {
                var band = SDBInterface.GetLevelBand((uint)nearest.Outpost.LevelBandId);
                if (band != null && band.Min > 0)
                {
                    return (byte)Math.Clamp((band.Min + band.Max) / 2, 1, 50);
                }
            }
        }

        uint zoneId = _shard?.Settings?.ZoneId ?? 448;
        return zoneId switch
        {
            1030 => 20,
            162 => 35,
            _ => 3
        };
    }

    public bool IsFlyingMonster(uint typeId)
    {
        if (typeId == 0)
        {
            return false;
        }

        var monster = SDBInterface.GetMonster(typeId);
        if (monster != null)
        {
            if (!string.IsNullOrEmpty(monster.Behavior) &&
                (monster.Behavior.Contains("fly", StringComparison.OrdinalIgnoreCase) ||
                 monster.Behavior.Contains("drone", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (monster.CharinfoId != 0)
            {
                var charInfo = SDBInterface.GetCharInfo(monster.CharinfoId);
                if (charInfo?.Name != null)
                {
                    var name = charInfo.Name;
                    if (name.Contains("flyer", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("wasp", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("drone", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("ship", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("mosquito", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("hovering", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("uav", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    public VehicleEntity SpawnVehicle(ushort typeId, Vector3 position, Quaternion orientation, CharacterEntity owner, bool autoMount = false)
    {
        // AUDIT FIX: a calldown request carrying an unknown vehicle id (stale hotbar, bad client data) threw a
        // NullReferenceException inside GetDetailedVehicleInfo and aborted the whole ability chain.
        if (SDBInterface.GetVehicleInfo(typeId) == null)
        {
            _shard.Logger?.Warning("SpawnVehicle: unknown vehicle type {TypeId}", typeId);
            return null;
        }

        VehicleInfoResult vehicleInfo;
        try
        {
            vehicleInfo = SDBUtils.GetDetailedVehicleInfo(typeId);
        }
        catch (Exception ex)
        {
            _shard.Logger?.Warning(ex, "SpawnVehicle: incomplete SDB data for vehicle type {TypeId}", typeId);
            return null;
        }

        var vehicleEntity = new VehicleEntity(_shard, _shard.GetNextGuid(), owner);
        vehicleEntity.Position = position;
        vehicleEntity.Orientation = orientation;
        vehicleEntity.Load(vehicleInfo);
        position.Z += vehicleInfo.SpawnHeight;
        vehicleEntity.SetSpawnPose(new AeroMessages.GSS.Vehicle.Controller.SpawnPoseData()
        {
            Position = position,
            Rotation = orientation,
            Direction = vehicleEntity.AimDirection,
            Time = _shard.CurrentTime,
        });
        vehicleEntity.SetPoseData(new AeroMessages.GSS.Vehicle.Command.MovementInput()
        {
            Position = position,
            Rotation = orientation,
            Direction = vehicleEntity.AimDirection,
            MovementState = 0x1000,
            Time = _shard.CurrentTime,
        });
        vehicleEntity.Scoping = new ScopingComponent() { Range = vehicleInfo.ScopeRange };
        if (owner is { IsPlayerControlled: true })
        {
            vehicleEntity.SetOwningPlayer(owner.Player);
        }

        _shard.Physics?.CreateKineticEntity(vehicleEntity);
        _shard.Physics?.UpdateEntity(vehicleEntity);

        Add(vehicleEntity.EntityId, vehicleEntity);

        if (owner != null && autoMount)
        {
            vehicleEntity.AddOccupant(owner);
        }

        if (vehicleEntity.SpawnAbility != 0)
        {
            _shard.Abilities.HandleActivateAbility(_shard, vehicleEntity, vehicleEntity.SpawnAbility);
        }

        return vehicleEntity;
    }

    [ThreadStatic]
    private static int _spawnDeployableDepth;

    public DeployableEntity SpawnDeployable(uint typeId, Vector3 position, Quaternion orientation, CharacterEntity owner = null, bool useOwnerFaction = false, byte overrideFactionId = 0)
    {
        if (_spawnDeployableDepth >= 5)
        {
            _logger.Warning("Prevented recursive SpawnDeployable loop for typeId {TypeId}", typeId);
            return null;
        }

        _spawnDeployableDepth++;
        try
        {
            var deployableInfo = SDBInterface.GetDeployable(typeId);
            var deployableEntity = new DeployableEntity(_shard, _shard.GetNextGuid(), typeId, 0, owner);
        var aimDirection = deployableInfo != null
            ? new Vector3(deployableInfo.AimDirection.x, deployableInfo.AimDirection.y, deployableInfo.AimDirection.z)
            : Vector3.UnitZ;
        var scale = deployableInfo?.Scale > 0 ? deployableInfo.Scale : 1.0f;
        var hitpoints = deployableInfo?.StartHitpoints > 0 ? deployableInfo.StartHitpoints : 1000;

        deployableEntity.SetPosition(position);
        deployableEntity.SetOrientation(orientation);
        deployableEntity.SetAimDirection(aimDirection);
        deployableEntity.Scale = scale;
        deployableEntity.SetMaxHealth(hitpoints);
        deployableEntity.SetCurrentHealth(hitpoints);

        // Determine faction
        byte factionId = 1;
        if (useOwnerFaction)
        {
            if (owner == null)
            {
                _logger.Warning("Cant use owner faction when owner is not provided!");
            }
            else
            {
                factionId = owner.HostilityInfo.FactionId;
            }
        }
        else if (overrideFactionId != 0)
        {
            factionId = overrideFactionId;
        }
        else if (deployableInfo != null && deployableInfo.DefaultFaction != 0)
        {
            factionId = deployableInfo.DefaultFaction;
        }
        else
        {
            _logger.Debug("Default faction of deployable {typeId} is 0 (neutral)", typeId);
        }

        // Set faction
        var hostilityInfo = deployableEntity.HostilityInfo;
        hostilityInfo.FactionId = factionId;
        deployableEntity.SetHostilityInfo(hostilityInfo);

        if (owner != null)
        {
            owner.OwnedDeployables.Add(deployableEntity);
        }

        if (deployableInfo?.InteractionType is > 0)
        {
            deployableEntity.Interaction = new InteractionComponent()
            {
                Radius = deployableInfo.InteractRadius,
                Height = deployableInfo.InteractHeight,
                CompletedAbilityId = deployableInfo.InteractCompletedAbilityid,
                StartedAbilityId = deployableInfo.InteractAbilityid,
                DurationMs = deployableInfo.InteractionDurationMs,
                Type = (InteractionType)deployableInfo.InteractionType
            };
        }
        else if (typeId == 372 || typeId == 1369 || typeId == 2122 || typeId == 3646 || deployableInfo?.SpawnAbilityid == 34017)
        {
            // Glider Pad interaction fallback for pads with InteractionType = 0 in SDB
            deployableEntity.Interaction = new InteractionComponent()
            {
                Radius = 4.0f,
                Height = 3.0f,
                CompletedAbilityId = 34017,
                StartedAbilityId = 0,
                DurationMs = 0,
                Type = InteractionType.Generic
            };
        }

        if (deployableInfo?.ScopeRange > 0)
        {
            deployableEntity.Scoping = new ScopingComponent() { Range = deployableInfo.ScopeRange };
        }

        if (deployableInfo != null)
        {
            if (deployableInfo.CollisionId == 0)
            {
                _logger.Debug("Deployable {typeId} info has no collision id (non-collidable / trigger)", typeId);
            }

            deployableEntity.Collision = new CollisionComponent() { HitboxCollisionId = deployableInfo.CollisionId, Scale = deployableInfo.Scale };
        }

        if (_shard.Physics != null)
        {
            _shard.Physics.CreateKineticEntity(deployableEntity);
            _shard.Physics.UpdateEntity(deployableEntity);
        }

        Add(deployableEntity.EntityId, deployableEntity);

        if (deployableInfo?.SpawnAbilityid is > 0 && _shard.Abilities != null)
        {
            _shard.Abilities.ExecuteDeployableAbility(_shard, deployableEntity, deployableInfo.SpawnAbilityid);
        }

        if (deployableInfo?.ConstructedAbilityid is > 0 && _shard.Abilities != null)
        {
            // AUDIT pass 9: run on the shard tick (was a thread-pool Timer racing the game loop)
            var buildTime = deployableInfo?.BuildTimeMs ?? 0;
            var constructedAbility = deployableInfo.ConstructedAbilityid;
            _shard.Abilities.ScheduleOnTick(_shard.CurrentTimeLong + buildTime, () =>
            {
                if (_shard.Entities.ContainsKey(deployableEntity.EntityId))
                {
                    _shard.Abilities.ExecuteDeployableAbility(_shard, deployableEntity, constructedAbility);
                }
            });
        }

        if (deployableInfo?.TurretType is > 0)
        {
            deployableEntity.Turret = SpawnTurret(deployableInfo.TurretType, deployableEntity);
            deployableEntity.AddHardpoint(deployableInfo.HardpointType, deployableEntity.Turret.EntityId, AeroMessages.Common.Controller.Turret);
        }

        if (deployableInfo?.PoweredOnAbility is > 0)
        {
            deployableEntity.PoweredOnAbility = deployableInfo.PoweredOnAbility;
            var poweredOnAbility = deployableInfo.PoweredOnAbility;

            if (deployableEntity.Turret != null)
            {
                if (poweredOnAbility == 34214)
                {
                    // Fixes AA and Heavy Flak Turrets, taken from Anti-Armor Turret id 3823
                    poweredOnAbility = 40497;
                }
            }

            var buildTime = deployableInfo?.BuildTimeMs ?? 0;
            _shard.Abilities?.ScheduleOnTick(_shard.CurrentTimeLong + buildTime, () =>
            {
                if (_shard.Entities.ContainsKey(deployableEntity.EntityId))
                {
                    _logger.ForContext<AbilitySystem>().Information("Deployable: Executing powered on ability {PoweredOnAbility}", poweredOnAbility);
                    _shard.Abilities.ExecuteDeployableAbility(_shard, deployableEntity, poweredOnAbility);
                }
            });
        }

        if (deployableInfo?.PoweredOffAbility is > 0)
        {
            deployableEntity.PoweredOffAbility = deployableInfo.PoweredOffAbility;
        }

        var gliderDef = CustomDBInterface.GetGliderChallengeByRegistrar(typeId);
        if (gliderDef != null)
        {
            deployableEntity.Interaction = new InteractionComponent
            {
                Type = InteractionType.GenericHold,
                DurationMs = 500,
                Radius = 6.0f,
                Height = 3.0f
            };
            deployableEntity.Encounter = new EncounterComponent
            {
                SpawnDef = gliderDef,
                Events = EncounterComponent.Event.Interaction
            };
        }

        if (typeId == 820 && deployableEntity.Encounter == null)
        {
            var zoneRaces = CustomDBInterface.GetZoneLgvRaces(_shard.ZoneId).Values;
            LgvRaceDef closestRace = null;
            float closestDistSq = float.MaxValue;
            foreach (var race in zoneRaces)
            {
                var diff = race.Terminal.Position - position;
                var distSq = diff.LengthSquared();
                if (distSq < closestDistSq)
                {
                    closestDistSq = distSq;
                    closestRace = race;
                }
            }

            if (closestRace != null)
            {
                deployableEntity.Interaction = new InteractionComponent
                {
                    Type = InteractionType.GenericHold,
                    DurationMs = 500,
                    Radius = 6.0f,
                    Height = 3.0f
                };
                deployableEntity.Encounter = new EncounterComponent
                {
                    SpawnDef = closestRace,
                    Events = EncounterComponent.Event.Interaction
                };
            }
        }

        if (typeId == 3046 || typeId == 2243 || typeId == 2245 || typeId == 2137 || (typeId >= 2758 && typeId <= 2776))
        {
            deployableEntity.Interaction ??= new InteractionComponent();
            deployableEntity.Interaction.Type = InteractionType.Generic;
            deployableEntity.Interaction.DurationMs = 0;
            deployableEntity.Interaction.Radius = 5.0f;
            deployableEntity.Interaction.Height = 3.0f;
        }

        // AUDIT: "deployable spawned" ability triggers of the owner (Engineer Repairing Nanites).
        if (owner != null)
        {
            _shard.Abilities?.RaiseTrigger(owner, global::GameServer.Systems.Aptitude.AbilityTriggerEvent.DeployableSpawned, deployableEntity);
        }

        return deployableEntity;
        }
        finally
        {
            _spawnDeployableDepth--;
        }
    }

    public TurretEntity SpawnTurret(uint typeId, BaseEntity parent, byte parentChildIndex = 0, byte posture = 0, uint gunnerPoseId = 0)
    {
        return SpawnTurret(typeId, parent, Vector3.Zero, parentChildIndex, posture, gunnerPoseId);
    }

    public TurretEntity SpawnTurret(uint typeId, BaseEntity parent, Vector3 gunnerPoseOffset, byte parentChildIndex = 0, byte posture = 0, uint gunnerPoseId = 0)
    {
        if (posture == 0)
        {
            var turretDef = SDBInterface.GetTurret(typeId);
            if (turretDef != null)
            {
                posture = turretDef.Posture;
            }
        }

        var turretEntity = new TurretEntity(_shard, _shard.GetNextGuid(), typeId, parent, parentChildIndex, posture, gunnerPoseId, gunnerPoseOffset);

        Add(turretEntity.EntityId, turretEntity);

        return turretEntity;
    }

    public MeldingEntity SpawnMelding(string perimiterSetName, ActiveDataStruct activeData)
    {
        var meldingEntity = new MeldingEntity(_shard, _shard.GetNextGuid(), perimiterSetName);
        meldingEntity.SetActiveData(activeData);
        Add(meldingEntity.EntityId, meldingEntity);
        return meldingEntity;
    }

    public AreaVisualDataEntity SpawnAreaVisualData(Vector3 position, ScopingComponent scoping)
    {
        var areaVisualData = new AreaVisualDataEntity(_shard, _shard.GetNextGuid(), position)
        {
            Scoping = scoping,
            Position = position,
        };
        Add(areaVisualData.EntityId, areaVisualData);
        return areaVisualData;
    }

    public AreaVisualDataEntity SpawnJobBoardMarker(Vector3 position, IEntity parentEntity = null)
    {
        // PIN RECONSTRUCTION FIX (BUG-0082, 2026-09-22): This used to call the shared
        // SpawnAreaVisualData(...) helper, which Add()s the entity to the world immediately.
        // Add() synchronously scopes in every already-connected, already-Playing/Loading client
        // via OnAddedEntity -> ScopeIn (unconditionally for a Global-scoped entity like this
        // one - see ShouldBeScoped/entity.IsGlobalScope()). ScopeIn only sends a view keyframe
        // for whichever AreaVisualData_* views are non-null AT THAT INSTANT; a still-null view
        // is silently skipped there and is never retroactively resent as a full keyframe -
        // FlushViewChangesToScoped only ever sends later property *deltas*, and a delta for a
        // view a client never received an initial keyframe for cannot be applied client-side.
        // AddMapMarker(...) below is what actually creates AreaVisualData_MapMarkerView, so
        // calling Add() before it (as the shared helper does) meant any client already scoped
        // in at that exact instant would never receive the Job Board's map/radar icon at all -
        // it would silently and permanently stay off their map. Every other Spawn* method in
        // this class (SpawnDeployable, SpawnMelding, SpawnOutpost, SpawnThumper,
        // SpawnTinyObject, SpawnCarryable, ...) fully configures the entity first and calls
        // Add() last, specifically to avoid this; SpawnJobBoardMarker was the one path that
        // didn't follow that convention. The entity is now constructed and its map marker fully
        // populated first, with Add() called last, matching the rest of the codebase.
        var areaVisualData = new AreaVisualDataEntity(_shard, _shard.GetNextGuid(), position)
        {
            Scoping = new ScopingComponent { Global = true },
            Position = position,
        };
        areaVisualData.SetPosition(position);

        // PIN RECONSTRUCTION FIX (2026-09-19, revised): The client's
        // EncounterManager.lua calls Encounter.GetEncounter(marker_data.
        // encounter_id) whenever EncounterId is non-zero, and throws
        // "Parameter 1 is not a valid encounter ID" for any id that isn't a
        // live dynamic GSS Encounter - confirmed live in the client's
        // console.log for this exact marker. The Job Board is a static POI,
        // not an Encounter, so EncounterId must stay zero (same fix already
        // applied to the personal Job Board marker in
        // MissionService.InitializePlayerMissions, BUG-060).
        //
        // EncounterMarkerId is a *different* field: MapMarker_Handler.lua
        // uses it purely as this marker's own lookup/dedup key
        // (GetMarkerFromEncMarkerId) and never feeds it into
        // Encounter.GetEncounter(), so it does not carry the same crash risk.
        // Zeroing it too (as an earlier revision of this fix did) collapsed
        // every job board (Copacabana/FOB/Sunken Harbor/Thump Dump) onto the
        // same id=0 key, which made the icon disappear from the World Map
        // entirely instead of just fixing the crash. Keeping it unique per
        // marker (the parent deployable's id when known, otherwise this
        // AreaVisualData's own id) avoids that collision while still keeping
        // EncounterId at zero.
        var encounterMarkerId = parentEntity?.AeroEntityId ?? areaVisualData.AeroEntityId;
        if (encounterMarkerId.Backing == 0)
        {
            encounterMarkerId = areaVisualData.AeroEntityId;
        }

        areaVisualData.AddMapMarker(new MapMarkerData
        {
            MarkerType = 292, // ARES Job Board (LocnameId 229229, IconId 448115)
            TitleId = 229229, // "Job Requests"
            DescriptionId = 229229,
            Position = position,
            EncounterId = new AeroMessages.Common.EntityId { Backing = 0 },
            EncounterMarkerId = encounterMarkerId,
            HasDuration = 0
        });

        // Add() last (see fix comment above): every view/property the client needs is already
        // in place, so any client already connected and scope-eligible right now gets a
        // complete keyframe (ObserverView + MapMarkerView) in the same ScopeIn pass.
        Add(areaVisualData.EntityId, areaVisualData);
        return areaVisualData;
    }

    public AreaVisualDataEntity SpawnLoot(Vector3 position, uint lootSdbId, uint quantity = 1, uint lifetimeMs = 60_000)
    {
        return SpawnLootBatch(position, [(lootSdbId, quantity)], lifetimeMs);
    }

    public AreaVisualDataEntity SpawnLootBatch(Vector3 position, IEnumerable<(uint LootSdbId, uint Quantity)> items, uint lifetimeMs = 60_000)
    {
        var areaVisualData = SpawnAreaVisualData(position, new ScopingComponent { Range = 100 });
        foreach (var (sdbId, qty) in items)
        {
            if (sdbId == 0)
            {
                continue;
            }

            areaVisualData.AddLootObject(new LootObjectData
            {
                Time = _shard.CurrentTime,
                Position = position,
                LootSdbId = sdbId,
                Quantity = (byte)Math.Clamp(qty, 1, 255),
                Unk7 = new uint[2] { 0, 0 },
            });
        }

        SetRemainingLifetime(areaVisualData, lifetimeMs);
        return areaVisualData;
    }

    public OutpostEntity SpawnOutpost(Outpost outpost)
    {
        var outpostEntity = new OutpostEntity(_shard, _shard.GetNextGuid((byte)AeroMessages.Common.Controller.Outpost), outpost);
        Add(outpostEntity.EntityId, outpostEntity);

        if (!_shard.Outposts.TryGetValue(outpost.ZoneId, out var zoneOutposts))
        {
            zoneOutposts = new ConcurrentDictionary<uint, OutpostEntity>();
            _shard.Outposts[outpost.ZoneId] = zoneOutposts;
        }

        zoneOutposts[outpost.Id] = outpostEntity;
        return outpostEntity;
    }

    public ThumperEntity SpawnThumper(
        uint nodeType,
        Vector3 position,
        CharacterEntity owner,
        ResourceNodeBeaconCalldownCommandDef commandDef)
    {
        var beacon = SDBInterface.GetResourceNodeBeacon(commandDef.ResourceNodeBeaconId);
        var thumperEntity = new ThumperEntity(_shard, _shard.GetNextGuid(), nodeType, position, owner, commandDef);
        thumperEntity.Scale = beacon?.Scale ?? 1.0f;
        Add(thumperEntity.EntityId, thumperEntity);
        return thumperEntity;
    }

    public CarryableEntity SpawnCarryable(uint type, Vector3 position)
    {
        var carryableEntity = new CarryableEntity(_shard, _shard.GetNextGuid(), type);
        carryableEntity.SetPosition(position);
        Add(carryableEntity.EntityId, carryableEntity);
        return carryableEntity;
    }

    public TinyObjectEntity SpawnTinyObject(uint type, Vector3 position, CharacterEntity container)
    {
        var containerIndex = container.GetFreeTinyIndex();
        if (containerIndex == CharacterEntity.InvalidIndex && container.OwnedTinyObjects.Count > 0)
        {
            // AUDIT: all 32 TinyObjectView slots are used (e.g. several Fuel Ball impacts of 15 tiny objects each):
            // the oldest tiny object makes room instead of writing to an invalid slot.
            Remove(container.OwnedTinyObjects[0]);
            containerIndex = container.GetFreeTinyIndex();
        }

        if (containerIndex == CharacterEntity.InvalidIndex)
        {
            return null;
        }

        var tinyObjectInfo = SDBInterface.GetTinyObject(type);
        var hostility = container.HostilityInfo;
        var tinyObjectEntity = new TinyObjectEntity(_shard, _shard.GetNextGuid(), tinyObjectInfo, position, hostility, container, containerIndex);
        if (tinyObjectEntity.Collision != null && _shard.Physics != null)
        {
            _shard.Physics.CreateKineticEntity(tinyObjectEntity);
            _shard.Physics.UpdateEntity(tinyObjectEntity);
        }

        Add(tinyObjectEntity.EntityId, tinyObjectEntity);
        container.SetTinyObject(containerIndex, tinyObjectEntity.Data);
        container.OwnedTinyObjects.Add(tinyObjectEntity);

        if (tinyObjectEntity.SpawnEffectId != 0)
        {
            // AUDIT FIX: the tiny object's effects read the creator's item stats (LoadRegisterFromItemStat FromInitiator=1,
            // e.g. Smoke Screen, Trailblaze) and compare hostility from the initiator, so the initiator is the container
            // character and the tiny object is the effect's self.
            _shard.Abilities.DoApplyEffect(tinyObjectEntity.SpawnEffectId, tinyObjectEntity, new Context(_shard, container)
            {
                Self = tinyObjectEntity,
                InitTime = _shard.CurrentTime,
                InitPosition = position,
            });
        }

        return tinyObjectEntity;
    }

    public void TempSpawnTestEntities()
    {
        return;
        if (_shard.ZoneId == 448)
        {
            // Copacabana Plaza Hub (Outpost 23) - Main Player Starting Hub
            SpawnCharacter(356, new Vector3(-432.0f, -380.0f, 439.15f), Quaternion.Identity); // Aero (NPC 356)
            var jobBoardCopa = SpawnDeployable(3046, new Vector3(-377.0f, -455.0f, 434.0f), Quaternion.Identity); // Job Board / Mission Terminal
            SpawnJobBoardMarker(new Vector3(-377.0f, -455.0f, 434.0f), jobBoardCopa);
            SpawnDeployable(395, new Vector3(-426.0f, -378.0f, 439.15f), Quaternion.Identity); // Battleframe Garage Station
            SpawnDeployable(156, new Vector3(-422.0f, -380.0f, 439.15f), Quaternion.Identity); // Molecular Printer
            SpawnDeployable(2739, new Vector3(-424.0f, -385.0f, 439.15f), Quaternion.Identity); // Resupply Depot / Ammo Terminal
            SpawnCharacter(290, new Vector3(-438.0f, -385.0f, 439.15f), Quaternion.Identity); // Accord Plaza Guard
            SpawnCharacter(290, new Vector3(-420.0f, -375.0f, 439.15f), Quaternion.Identity); // Accord Gate Guard
            SpawnCharacter(290, new Vector3(-430.0f, -390.0f, 439.15f), Quaternion.Identity); // Accord Command Guard

            // Forward Operating Base (Outpost 17)
            SpawnCharacter(356, new Vector3(167.84642f, 262.20822f, 491.88f)); // Aero at FOB
            SpawnCharacter(290, new Vector3(171.5f, 260.5f, 491.88f), new Quaternion(0f, 0f, 0.7071f, 0.7071f)); // Accord Commander facing West
            SpawnCharacter(290, new Vector3(173.0f, 264.0f, 491.88f), new Quaternion(0f, 0f, 0.7071f, 0.7071f)); // Accord Medical Officer facing West
            SpawnCharacter(290, new Vector3(172.0f, 268.0f, 492.32f), Quaternion.Identity); // North Gate Guard (facing North ramp)
            SpawnCharacter(290, new Vector3(165.0f, 236.0f, 495.83f), new Quaternion(0f, 0f, 1f, 0f)); // South Approach Guard (facing South walkway)
            SpawnCharacter(290, new Vector3(164.0f, 258.0f, 491.88f), new Quaternion(0f, 0f, 0.7071f, 0.7071f)); // Command Deck Guard (facing West)
            SpawnCharacter(290, new Vector3(168.0f, 238.0f, 495.83f), new Quaternion(0f, 0f, -0.9238f, 0.3826f)); // Garage Security Guard (facing South-East)

            // Battleframe Garage Station (Deployable 395)
            SpawnDeployable(395, new Vector3(170.84642f, 243.20822f, 491.71597f), new Quaternion(0f, 0f, 0.92874485f, 0.37071964f));

            // Molecular Printer / Crafting Terminal (Deployable 156)
            SpawnDeployable(156, new Vector3(177.09631f, 245.79558f, 491.7f), new Quaternion(0f, 0f, 0.9955702f, -0.09402133f));

            // Job Board / Mission Terminal (Deployable 3046)
            var jobBoardFob = SpawnDeployable(3046, new Vector3(164.5f, 252.0f, 491.8f), Quaternion.Identity);
            SpawnJobBoardMarker(new Vector3(164.5f, 252.0f, 491.8f), jobBoardFob);

            // Resupply Depot / Ammo Terminal (Deployable 2739)
            SpawnDeployable(2739, new Vector3(173.5f, 246.0f, 491.7f), Quaternion.Identity);

            // Copa Cruisin' Glider Challenge (Mission 673)
            SpawnDeployable(2525, new Vector3(185.0f, 275.0f, 493.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(188.0f, 278.0f, 493.5f), Quaternion.Identity);

            // Sunken Harbor Hub (Outpost 18)
            SpawnCharacter(290, new Vector3(-1056.0f, -884.0f, 432.23f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(-1048.0f, -892.0f, 432.23f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(-1060.0f, -890.0f, 432.23f), Quaternion.Identity);
            SpawnDeployable(395, new Vector3(-1058.0f, -895.0f, 432.23f), Quaternion.Identity);
            SpawnDeployable(156, new Vector3(-1046.0f, -885.0f, 432.23f), Quaternion.Identity);
            var jobBoardSh = SpawnDeployable(3046, new Vector3(-1050.0f, -882.0f, 432.23f), Quaternion.Identity);
            SpawnJobBoardMarker(new Vector3(-1050.0f, -882.0f, 432.23f), jobBoardSh);
            SpawnDeployable(2739, new Vector3(-1054.0f, -890.0f, 432.23f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(-1042.0f, -875.0f, 435.0f), Quaternion.Identity);

            // Thump Dump Hub (Outpost 30)
            SpawnCharacter(290, new Vector3(-1632.0f, 1455.0f, 640.95f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(-1645.0f, 1445.0f, 640.95f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(-1630.0f, 1440.0f, 640.95f), Quaternion.Identity);
            SpawnDeployable(395, new Vector3(-1642.0f, 1458.0f, 640.95f), Quaternion.Identity);
            SpawnDeployable(156, new Vector3(-1634.0f, 1460.0f, 640.95f), Quaternion.Identity);
            var jobBoardTd = SpawnDeployable(3046, new Vector3(-1638.0f, 1448.0f, 640.95f), Quaternion.Identity);
            SpawnJobBoardMarker(new Vector3(-1638.0f, 1448.0f, 640.95f), jobBoardTd);
            SpawnDeployable(2739, new Vector3(-1635.0f, 1452.0f, 640.95f), Quaternion.Identity);
            // Pinpoint Glider Challenge (Mission 675)
            SpawnDeployable(2527, new Vector3(-1648.0f, 1465.0f, 642.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(-1645.0f, 1468.0f, 642.5f), Quaternion.Identity);

            // Shanty Town - Shanty Streamline Glider Challenge (Mission 674)
            SpawnDeployable(2526, new Vector3(-1455.0f, 355.0f, 542.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(-1452.0f, 358.0f, 542.5f), Quaternion.Identity);

            // Trans-Hub Command (Outpost 21)
            SpawnCharacter(290, new Vector3(142.0f, -1872.0f, 539.24f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(132.0f, -1882.0f, 539.24f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(145.0f, -1880.0f, 539.24f), Quaternion.Identity);
            SpawnDeployable(395, new Vector3(140.0f, -1868.0f, 539.24f), Quaternion.Identity);
            SpawnDeployable(156, new Vector3(134.0f, -1870.0f, 539.24f), Quaternion.Identity);
            var jobBoardTh = SpawnDeployable(3046, new Vector3(136.0f, -1874.0f, 539.24f), Quaternion.Identity);
            SpawnJobBoardMarker(new Vector3(136.0f, -1874.0f, 539.24f), jobBoardTh);
            SpawnDeployable(2739, new Vector3(138.0f, -1880.0f, 539.24f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(148.0f, -1865.0f, 541.0f), Quaternion.Identity);

            // Ambient Hostile Mob Camps with Respawn System
            _shard.Spawners?.InitializeZoneSpawns(448);
        }

        // Sertao Continent
        if (_shard.ZoneId == 1030)
        {
            // Dredge Hub (Outpost 55)
            SpawnCharacter(290, new Vector3(-460.0f, -235.0f, 736.7f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(-470.0f, -240.0f, 736.7f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(-455.0f, -230.0f, 736.7f), Quaternion.Identity);
            SpawnDeployable(395, new Vector3(-462.0f, -242.0f, 736.7f), Quaternion.Identity);
            SpawnDeployable(156, new Vector3(-465.0f, -228.0f, 736.7f), Quaternion.Identity);
            var jobBoardDr = SpawnDeployable(3046, new Vector3(-458.0f, -232.0f, 736.7f), Quaternion.Identity);
            SpawnJobBoardMarker(new Vector3(-458.0f, -232.0f, 736.7f), jobBoardDr);
            SpawnDeployable(2739, new Vector3(-466.0f, -238.0f, 736.7f), Quaternion.Identity);
            // Dredge Drift Glider Challenge (Mission 676)
            SpawnDeployable(2528, new Vector3(-450.0f, -225.0f, 738.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(-448.0f, -222.0f, 738.5f), Quaternion.Identity);

            // FOB Sagan Hub (Outpost 56)
            SpawnCharacter(290, new Vector3(675.0f, 455.0f, 724.0f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(668.0f, 448.0f, 724.0f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(680.0f, 458.0f, 724.0f), Quaternion.Identity);
            SpawnDeployable(395, new Vector3(670.0f, 460.0f, 724.0f), Quaternion.Identity);
            SpawnDeployable(156, new Vector3(678.0f, 446.0f, 724.0f), Quaternion.Identity);
            var jobBoardSagan = SpawnDeployable(3046, new Vector3(672.0f, 450.0f, 724.0f), Quaternion.Identity);
            SpawnJobBoardMarker(new Vector3(672.0f, 450.0f, 724.0f), jobBoardSagan);
            SpawnDeployable(2739, new Vector3(676.0f, 452.0f, 724.0f), Quaternion.Identity);
            // Spire Spiral Glider Challenge (Mission 677)
            SpawnDeployable(2529, new Vector3(685.0f, 465.0f, 726.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(688.0f, 468.0f, 726.5f), Quaternion.Identity);

            // Dust Eater Glider Challenge (Mission 678)
            SpawnDeployable(2530, new Vector3(493.0f, -1014.0f, 762.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(496.0f, -1011.0f, 762.5f), Quaternion.Identity);

            _shard.Spawners?.InitializeZoneSpawns(1030);
        }

        // Diamond Head / Devil's Tusk
        if (_shard.ZoneId == 162)
        {
            // FOB Zephyr Hub (Outpost 72)
            SpawnCharacter(290, new Vector3(815.0f, -230.0f, 85.0f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(810.0f, -235.0f, 85.0f), Quaternion.Identity);
            SpawnCharacter(290, new Vector3(820.0f, -225.0f, 85.0f), Quaternion.Identity);
            SpawnDeployable(395, new Vector3(812.0f, -240.0f, 85.0f), Quaternion.Identity);
            SpawnDeployable(156, new Vector3(818.0f, -222.0f, 85.0f), Quaternion.Identity);
            var jobBoardZephyr = SpawnDeployable(3046, new Vector3(814.0f, -228.0f, 85.0f), Quaternion.Identity);
            SpawnJobBoardMarker(new Vector3(814.0f, -228.0f, 85.0f), jobBoardZephyr);
            SpawnDeployable(2739, new Vector3(816.0f, -232.0f, 85.0f), Quaternion.Identity);
            // Lava Lounge Glider Challenge (Mission 679)
            SpawnDeployable(2531, new Vector3(825.0f, -220.0f, 87.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(828.0f, -217.0f, 87.5f), Quaternion.Identity);

            // Fire Whiplash Glider Challenge (Mission 680)
            SpawnDeployable(2532, new Vector3(1222.0f, 475.0f, 72.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(1225.0f, 478.0f, 72.5f), Quaternion.Identity);

            // Upheaval Glider Challenge (Mission 681)
            SpawnDeployable(2533, new Vector3(516.0f, 657.0f, 137.0f), Quaternion.Identity);
            SpawnDeployable(372, new Vector3(519.0f, 660.0f, 137.5f), Quaternion.Identity);

            _shard.Spawners?.InitializeZoneSpawns(162);
        }

        // Checkerboard, Harvester/Crash Down
        if (_shard.ZoneId == 12 || _shard.ZoneId == 1003)
        {
            // Battleframe Station
            SpawnDeployable(395, new Vector3(0, 0, 0f), Quaternion.Identity);

            bool vehicleTest = true;
            bool factionTest = false;
            if (vehicleTest)
            {
                var owner = SpawnCharacter(2312, new Vector3(1.5f, 3f, 0f));
                SpawnVehicle(116, new Vector3(-1.5f, 3f, 0f), Quaternion.Identity, owner, false);
                SpawnVehicle(201, new Vector3(-5.5f, 9f, 0f), Quaternion.Identity, owner, false);
            }

            if (factionTest)
            {
                SpawnCharacter(290, new Vector3(1.5f, 15f, 0f)); // Accord Assault (1)
                SpawnCharacter(1196, new Vector3(3.5f, 15f, 0f)); // Chosen Fiend (2)
                SpawnCharacter(528, new Vector3(5.5f, 15f, 0f)); // Melded Aranha (6)
                SpawnCharacter(2342, new Vector3(7.5f, 15f, 0f)); // Aranha (7)
                SpawnCharacter(2407, new Vector3(9.5f, 15f, 0f)); // Tanken Saboteur (17)
                SpawnCharacter(1304, new Vector3(11.5f, 15f, 0f)); // Black Hills Bandit (22)
            }
        }
    }

    /// <summary>
    /// PIN RECONSTRUCTION FIX (BUG-0072): idempotent wrapper around <see cref="SpawnZoneEntities"/>.
    /// Safe to call multiple times for the same <paramref name="zoneId"/> (a no-op after the first
    /// call) so both the normal Tick() startup path and Shard.ActivateZone (invoked when a player
    /// transitions into a zone this shard has not hosted yet) can call it without spawning
    /// duplicate deployables/meldings/outposts/NPCs for a zone that is already populated.
    /// </summary>
    public void ActivateZoneEntities(uint zoneId)
    {
        if (_shard.Settings.LoadZoneEntities)
        {
            // Zone transitions may arrive on a network thread. The next entity tick loads
            // the latest ambient catalog before processing the slower static-entity queue.
            _pendingAmbientZones.Enqueue(zoneId);
        }

        if (!_activatedZoneIds.Add(zoneId))
        {
            return;
        }

        if (_shard.Settings.LoadZoneEntities)
        {
            SpawnZoneEntities(zoneId);
        }
    }

    private readonly System.Collections.Generic.Queue<Action> _zoneEntitySpawnQueue = new();

    public void SpawnZoneEntities(uint zoneId)
    {
        // Deployable
        foreach (var entry in CustomDBInterface.GetZoneDeployables(zoneId))
        {
            var deployable = entry.Value;
            _zoneEntitySpawnQueue.Enqueue(() => SpawnDeployable(deployable.Type, deployable.Position, deployable.Orientation));
        }

        // Melding
        foreach (var entry in CustomDBInterface.GetZoneMeldings(zoneId))
        {
            var melding = entry.Value;
            _zoneEntitySpawnQueue.Enqueue(() => SpawnMelding(melding.PerimiterSetName, new ActiveDataStruct()
            {
                TimestampMicro = melding.Unk1,
                Unk2 = melding.Unk2,
                Unk3 = melding.Unk3,
                FromPoints = melding.ControlPoints,
                FromTangents = melding.Offsets,
                ToPoints = melding.ControlPoints,
                ToTangets = melding.Offsets,
            }));
        }

        // Outpost
        foreach (var entry in CustomDBInterface.GetZoneOutposts(zoneId))
        {
            var outpost = entry.Value;
            _zoneEntitySpawnQueue.Enqueue(() => SpawnOutpost(outpost));
        }

        // Testing
        _zoneEntitySpawnQueue.Enqueue(() => TempSpawnTestEntities());
    }

    public void SetRemainingLifetime(IEntity entity, uint timeMs)
    {
        var tracker = _lifetimeByEntity.TryGetValue(entity.EntityId, out var value) ? value : new Lifetime();

        tracker.ExpireAt = _shard.CurrentTimeLong + timeMs;
        _lifetimeByEntity[entity.EntityId] = tracker;
    }

    public void Tick(double deltaTime, ulong currentTime, CancellationToken ct)
    {
        // Spawn entities on first real tick
        if (!_hasSpawnedZoneEntities && currentTime != 0)
        {
            _hasSpawnedZoneEntities = true;

            // PIN RECONSTRUCTION FIX (BUG-0072): routed through ActivateZoneEntities (instead of
            // calling SpawnZoneEntities directly) so the _activatedZoneIds bookkeeping stays
            // consistent, preventing a double-spawn if Shard.ActivateZone is ever later called
            // with this same starting zone id again.
            ActivateZoneEntities(_shard.ZoneId);
        }

        uint ambientZoneId = 0;
        while (_pendingAmbientZones.TryDequeue(out var queuedZoneId))
        {
            ambientZoneId = queuedZoneId;
        }

        if (ambientZoneId != 0)
        {
            _shard.Spawners?.InitializeZoneSpawns(ambientZoneId);
        }

        // Process queued spawns over multiple ticks to prevent main thread blocking (infinite loading)
        // while also preventing background thread physics corruption
        if (_zoneEntitySpawnQueue.Count > 0)
        {
            int spawnedThisTick = 0;
            // Spawn up to 200 entities per tick to keep tick times low (60 ticks/sec target = 16ms budget)
            while (spawnedThisTick < 200 && _zoneEntitySpawnQueue.TryDequeue(out var spawnAction))
            {
                spawnAction();
                spawnedThisTick++;
            }
        }

        // Process queued scope-ins
        if (!_queuedScopeIn.IsEmpty && currentTime > _lastScopeIn + _scopeInIntervalMs)
        {
            var processed = 0;

            while (processed < 10 && _queuedScopeIn.TryDequeue(out ScopeInRequest request))
            {
                ScopeIn(request.Player, request.Entity);
                processed++;
            }

            _lastScopeIn = currentTime;
        }

        // Flush changes periodically
        if (currentTime > _lastUpdateFlush + _updateFlushIntervalMs)
        {
            _lastUpdateFlush = currentTime;
            if (_shard.Clients.Count > 0)
            {
                foreach (var entity in _shard.Entities.Values)
                {
                    if (entity is CharacterEntity { IsPlayerControlled: true })
                    {
                        FlushChanges(entity);
                    }
                    else if (_scopedPlayersByEntity.TryGetValue(entity.EntityId, out var scoped) && scoped.Count > 0)
                    {
                        FlushChanges(entity);
                    }
                }
            }
        }

        // Check if any entities have ran out lifetime
        if (currentTime > _lastLifetimeCheck + _lifetimeCheckIntervalMs)
        {
            _lastLifetimeCheck = currentTime;
            foreach ((ulong entityId, Lifetime tracker) in _lifetimeByEntity)
            {
                if (currentTime > tracker.ExpireAt)
                {
                    Remove(entityId);
                }
            }
        }

        // Fast-mover scope check: catches vehicles crossing scope range between the
        // much less frequent full passes below. See the comment on _fastScopeCheckIntervalMs.
        if (currentTime > _lastFastScopeCheck + _fastScopeCheckIntervalMs)
        {
            _lastFastScopeCheck = currentTime;
            FastMoverScopeCheck();
        }

        // Check if we should scope in/out entities for each player
        if (currentTime > _lastScopeCheck + _scopeCheckIntervalMs)
        {
            _lastScopeCheck = currentTime;
            var clients = _shard.Clients.Values;
            if (clients.Count > 0)
            {
                var entities = _shard.Entities.Values;
                foreach (var entity in entities)
                {
                    if (!_scopedPlayersByEntity.TryGetValue(entity.EntityId, out var currentlyScoped))
                    {
                        continue;
                    }

                    foreach (var player in clients)
                    {
                        if (!player.CanReceiveGSS)
                        {
                            continue;
                        }

                        bool isScoped = currentlyScoped.Contains(player);
                        bool shouldBeScoped = ShouldBeScoped(player, entity);
                        if (isScoped != shouldBeScoped)
                        {
                            if (shouldBeScoped)
                            {
                                _queuedScopeIn.Enqueue(new ScopeInRequest { Player = player, Entity = entity });
                            }
                            else
                            {
                                ScopeOut(player, entity);
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    ///    Re-checks scope-in for vehicle entities against a fresh spatial index of player
    ///    positions. Runs on <see cref="_fastScopeCheckIntervalMs"/>, much shorter than the
    ///    full <see cref="_scopeCheckIntervalMs"/> pass, so approaching high-speed vehicles
    ///    are detected quickly. Only queues scope-*in*: scope-out (and every other entity
    ///    type) is still handled correctly by the full pass, so this is purely additive and
    ///    cannot cause an entity to be missed.
    /// </summary>
    private void FastMoverScopeCheck()
    {
        var clients = _shard.Clients.Values;
        if (clients.Count == 0)
        {
            return;
        }

        _playerGrid.Clear();
        foreach (var player in clients)
        {
            if (player.CanReceiveGSS && player.CharacterEntity != null)
            {
                _playerGrid.Insert(player, player.CharacterEntity.Position);
            }
        }

        foreach (var entity in _shard.Entities.Values)
        {
            if (entity is not VehicleEntity vehicle)
            {
                continue;
            }

            if (!_scopedPlayersByEntity.TryGetValue(vehicle.EntityId, out var currentlyScoped))
            {
                continue;
            }

            foreach (var player in _playerGrid.QueryRadius(vehicle.Position, vehicle.GetScopeRange()))
            {
                if (currentlyScoped.Contains(player))
                {
                    continue;
                }

                if (ShouldBeScoped(player, vehicle))
                {
                    _queuedScopeIn.Enqueue(new ScopeInRequest { Player = player, Entity = vehicle });
                }
            }
        }
    }

    public void Add(ulong guid, IEntity entity)
    {
        _ = _scopedPlayersByEntity.TryAdd(guid, []);
        _shard.Entities[guid] = entity;
        OnAddedEntity(entity);
    }

    public void Add(IEntity entity)
    {
        var guid = new Core.Data.EntityGuid(_serverId, _shard.CurrentTime, _counter++, (byte)AeroMessages.Common.Controller.Character);
        _ = _scopedPlayersByEntity.TryAdd(guid.Full, []);
        _shard.Entities[guid.Full] = entity;
        OnAddedEntity(entity);
    }

    public void Remove(IEntity entity)
    {
        Remove(entity.EntityId);
    }

    public void Remove(Core.Data.EntityGuid guid)
    {
        Remove(guid.Full);
    }

    public void Remove(ulong guid)
    {
        _shard.Entities.TryGetValue(guid, out IEntity entity);
        if (entity != null)
        {
            if (entity is BaseAptitudeEntity aptitudeEntity)
            {
                aptitudeEntity.ClearAllActiveEffects();
            }

            if (entity is CharacterEntity characterEntity)
            {
                if (characterEntity.OwnedDeployables.Count > 0)
                {
                    var owned = characterEntity.OwnedDeployables.ToList();
                    foreach (var deployable in owned)
                    {
                        Remove(deployable.EntityId);
                    }
                }

                if (characterEntity.OwnedTinyObjects.Count > 0)
                {
                    var owned = characterEntity.OwnedTinyObjects.ToList();
                    foreach (var tiny in owned)
                    {
                        Remove(tiny.EntityId);
                    }
                }

                if (_shard.CharacterLifecycle != null)
                {
                    _shard.CharacterLifecycle.OnCharacterRemoved(characterEntity);
                }
            }
            else if (entity is DeployableEntity deployable)
            {
                if (deployable.Turret != null)
                {
                    var turret = deployable.Turret;
                    deployable.Turret = null;
                    Remove(turret.EntityId);
                }

                if (deployable.Owner is CharacterEntity owner)
                {
                    owner.OwnedDeployables.Remove(deployable);
                }
            }
            else if (entity is VehicleEntity vehicle)
            {
                vehicle.EjectAllOccupants();

                if (vehicle.Turrets.Count > 0)
                {
                    var turrets = vehicle.Turrets.ToList();
                    vehicle.Turrets.Clear();
                    foreach (var vTurret in turrets)
                    {
                        Remove(vTurret.EntityId);
                    }
                }
            }
            else if (entity is TurretEntity turret)
            {
                if (turret.Turret_ObserverView != null && turret.Turret_ObserverView.WeaponBurstFiredProp > turret.Turret_ObserverView.WeaponBurstEndedProp)
                {
                    turret.SetFireEnd(Math.Max(_shard.CurrentTime, turret.Turret_ObserverView.WeaponBurstFiredProp));
                    FlushChanges(turret);
                }
            }
            else if (entity is TinyObjectEntity tinyObject)
            {
                if (tinyObject.Container is CharacterEntity charContainer)
                {
                    charContainer.ClearTinyObject(tinyObject.ContainerIndex);
                    charContainer.OwnedTinyObjects.Remove(tinyObject);
                }
                else if (tinyObject.Container is AreaVisualDataEntity avdContainer)
                {
                    avdContainer.ClearTinyObject(tinyObject.ContainerIndex);
                }
            }

            if (_shard.Physics?.HasEntity(entity) == true)
            {
                _shard.Physics.RemoveEntity(entity);
            }

            OnRemovedEntity(entity);
            _shard.Entities.Remove(guid);
            _ = _scopedPlayersByEntity.TryRemove(guid, out _);
            _ = _lifetimeByEntity.TryRemove(guid, out _);
        }
    }

    private readonly ConcurrentDictionary<(ulong EntityId, byte Typecode), uint> _lastOwnViewKeyframe = new();

    /// <summary>BUG-0133: true when the owner's view must be keyframed again (first time, or our state changed since).</summary>
    private bool ShouldResendOwnViewKeyframe(ulong entityId, byte typecode, uint ourChecksum)
    {
        var key = (entityId, typecode);
        if (_lastOwnViewKeyframe.TryGetValue(key, out var last) && last == ourChecksum)
        {
            return false;
        }

        _lastOwnViewKeyframe[key] = ourChecksum;
        return true;
    }

    public void KeyframeRequest(INetworkClient client, IPlayer player, ulong entityId, byte typecode, uint clientChecksum)
    {
        WireIds.ResolveGssRoute(client.AssignedShard.Settings.GssProtocolVersion, typecode, out var ns, out var ordinal);

        _shard.Entities.TryGetValue(entityId, out IEntity entity);
        if (entity == null && player?.CharacterEntity != null && player.CharacterEntity.EntityId == entityId)
        {
            entity = player.CharacterEntity;
            // Zone transfer: the client can request its own keyframe before EnterZoneAck; register the scope set too,
            // otherwise RegisterZoneCharacter skips Add and the self scope-in after EnterZoneAck is dropped.
            _ = _scopedPlayersByEntity.TryAdd(entityId, []);
            _shard.Entities[entityId] = entity;
        }

        if (entity == null)
        {
           // Expected under normal entity churn: the client's view can lag a tick behind the
           // server (e.g. many short-lived tiny objects from combat), so it can ask for an entity
           // that was already removed. The scope-out/controller-remove below self-heals the
           // client's view, so this is routine rather than an error.
           _logger.Debug("KeyframeRequest failed to find {Entity} (tc-{TypeCode}, ns={Ns}, ord={Ord})", entityId, typecode, ns, ordinal);

           // Directly send view scope out using the received wire typecode. This fails for controllers.
           if (player?.CharacterEntity == null || player.CharacterEntity.EntityId != entityId)
           {
               client.NetChannels[ChannelType.ReliableGss].SendScopeOut(entityId, typecode);
               if (player != null)
               {
                   client.NetChannels[ChannelType.ReliableGss].SendControllerRemoveByTypecode(entityId, typecode, player.PlayerId);
               }
           }
           return;
        }

        switch (entity)
        {
            case CharacterEntity character:
                bool isCharacterController = character.IsPlayerControlled && character.Player == player;
                if (ns != GssTables.Ns.Character)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssCharacterView)ordinal)
                {
                    case GssCharacterView.BaseController:
                        if (isCharacterController && character.Character_BaseController != null)
                        {
                            uint ourChecksum = character.Character_BaseController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(character.Character_BaseController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssCharacterView.MissionAndMarkerController:
                        if (isCharacterController && character.Character_MissionAndMarkerController != null)
                        {
                            uint ourChecksum = character.Character_MissionAndMarkerController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(character.Character_MissionAndMarkerController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssCharacterView.CombatController:
                        if (isCharacterController && character.Character_CombatController != null)
                        {
                            uint ourChecksum = character.Character_CombatController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(character.Character_CombatController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssCharacterView.LocalEffectsController:
                        if (isCharacterController && character.Character_LocalEffectsController != null)
                        {
                            uint ourChecksum = character.Character_LocalEffectsController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(character.Character_LocalEffectsController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssCharacterView.SpectatorController:
                        if (isCharacterController && character.Character_SpectatorController != null)
                        {
                            uint ourChecksum = character.Character_SpectatorController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(character.Character_SpectatorController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssCharacterView.ObserverView:
                        if (character.Character_ObserverView != null)
                        {
                            uint ourChecksum = character.Character_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(character.Character_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    case GssCharacterView.EquipmentView:
                        if (character.Character_EquipmentView != null)
                        {
                            uint ourChecksum = character.Character_EquipmentView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                if (isCharacterController && !ShouldResendOwnViewKeyframe(entity.EntityId, typecode, ourChecksum))
                                {
                                    // BUG-0133: the owner's client never reproduces our checksum for its own view, so it re-requested
                                    // a keyframe every ~7 s forever (retail: 2 keyframes per session). Answer with its own checksum
                                    // until our state actually changes.
                                    client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                                    break;
                                }

                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(character.Character_EquipmentView, entity.EntityId);
                            }
                        }

                        break;
                    case GssCharacterView.CombatView:
                        if (character.Character_CombatView != null)
                        {
                            uint ourChecksum = character.Character_CombatView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                if (isCharacterController && !ShouldResendOwnViewKeyframe(entity.EntityId, typecode, ourChecksum))
                                {
                                    // BUG-0133: the owner's client never reproduces our checksum for its own view, so it re-requested
                                    // a keyframe every ~7 s forever (retail: 2 keyframes per session). Answer with its own checksum
                                    // until our state actually changes.
                                    client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                                    break;
                                }

                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(character.Character_CombatView, entity.EntityId);
                            }
                        }

                        break;
                    case GssCharacterView.MovementView:
                        if (character.Character_MovementView != null)
                        {
                            uint ourChecksum = character.Character_MovementView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(character.Character_MovementView, entity.EntityId);
                            }
                        }

                        break;
                    case GssCharacterView.TinyObjectView:
                        if (character.Character_TinyObjectView != null)
                        {
                            uint ourChecksum = character.Character_TinyObjectView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(character.Character_TinyObjectView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case MeldingEntity melding:
                if (ns != GssTables.Ns.Melding)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssMeldingView)ordinal)
                {
                    case GssMeldingView.ObserverView:
                        if (melding.Melding_ObserverView != null)
                        {
                            uint ourChecksum = melding.Melding_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(melding.Melding_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case MeldingBubbleEntity meldingBubble:
                if (ns != GssTables.Ns.MeldingBubble)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssMeldingBubbleView)ordinal)
                {
                    case GssMeldingBubbleView.ObserverView:
                        if (meldingBubble.MeldingBubble_ObserverView != null)
                        {
                            uint ourChecksum = meldingBubble.MeldingBubble_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(meldingBubble.MeldingBubble_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case AreaVisualDataEntity areaVisualData:
                if (ns != GssTables.Ns.AreaVisualData)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssAreaVisualDataView)ordinal)
                {
                    case GssAreaVisualDataView.ObserverView:
                        if (areaVisualData.AreaVisualData_ObserverView != null)
                        {
                            uint ourChecksum = areaVisualData.AreaVisualData_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(areaVisualData.AreaVisualData_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    case GssAreaVisualDataView.ParticleEffectsView:
                        if (areaVisualData.AreaVisualData_ParticleEffectsView != null)
                        {
                            uint ourChecksum = areaVisualData.AreaVisualData_ParticleEffectsView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(areaVisualData.AreaVisualData_ParticleEffectsView, entity.EntityId);
                            }
                        }

                        break;
                    case GssAreaVisualDataView.MapMarkerView:
                        if (areaVisualData.AreaVisualData_MapMarkerView != null)
                        {
                            uint ourChecksum = areaVisualData.AreaVisualData_MapMarkerView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(areaVisualData.AreaVisualData_MapMarkerView, entity.EntityId);
                            }
                        }

                        break;
                    case GssAreaVisualDataView.TinyObjectView:
                        if (areaVisualData.AreaVisualData_TinyObjectView != null)
                        {
                            uint ourChecksum = areaVisualData.AreaVisualData_TinyObjectView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(areaVisualData.AreaVisualData_TinyObjectView, entity.EntityId);
                            }
                        }

                        break;
                    case GssAreaVisualDataView.LootObjectView:
                        if (areaVisualData.AreaVisualData_LootObjectView != null)
                        {
                            uint ourChecksum = areaVisualData.AreaVisualData_LootObjectView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(areaVisualData.AreaVisualData_LootObjectView, entity.EntityId);
                            }
                        }

                        break;
                    case GssAreaVisualDataView.ForceShieldView:
                        if (areaVisualData.AreaVisualData_ForceShieldView != null)
                        {
                            uint ourChecksum = areaVisualData.AreaVisualData_ForceShieldView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(areaVisualData.AreaVisualData_ForceShieldView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case VehicleEntity vehicle:
                bool isVehicleController = vehicle.IsPlayerControlled && vehicle.ControllingPlayer == player;
                if (ns != GssTables.Ns.Vehicle)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssVehicleView)ordinal)
                {
                    case GssVehicleView.BaseController:
                        if (isVehicleController && vehicle.Vehicle_BaseController != null)
                        {
                            uint ourChecksum = vehicle.Vehicle_BaseController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(vehicle.Vehicle_BaseController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssVehicleView.CombatController:
                        if (isVehicleController && vehicle.Vehicle_CombatController != null)
                        {
                            uint ourChecksum = vehicle.Vehicle_CombatController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(vehicle.Vehicle_CombatController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssVehicleView.ObserverView:
                        if (vehicle.Vehicle_ObserverView != null)
                        {
                            uint ourChecksum = vehicle.Vehicle_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(vehicle.Vehicle_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    case GssVehicleView.CombatView:
                        if (vehicle.Vehicle_CombatView != null)
                        {
                            uint ourChecksum = vehicle.Vehicle_CombatView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(vehicle.Vehicle_CombatView, entity.EntityId);
                            }
                        }

                        break;
                    case GssVehicleView.MovementView:
                        if (vehicle.Vehicle_MovementView != null)
                        {
                            uint ourChecksum = vehicle.Vehicle_MovementView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(vehicle.Vehicle_MovementView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case DeployableEntity deployable:
                if (ns != GssTables.Ns.Deployable)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssDeployableView)ordinal)
                {
                    case GssDeployableView.HardpointView:
                        if (deployable.Deployable_HardpointView != null)
                        {
                            uint ourChecksum = deployable.Deployable_HardpointView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(deployable.Deployable_HardpointView, entity.EntityId);
                            }
                        }

                        break;
                    case GssDeployableView.ObserverView:
                        if (deployable.Deployable_ObserverView != null)
                        {
                            uint ourChecksum = deployable.Deployable_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(deployable.Deployable_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case TurretEntity turret:
                bool isTurretController = turret.IsPlayerControlled && turret.ControllingPlayer == player;
                if (ns != GssTables.Ns.Turret)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssTurretView)ordinal)
                {
                    case GssTurretView.BaseController:
                        if (isTurretController && turret.Turret_BaseController != null)
                        {
                            uint ourChecksum = turret.Turret_BaseController.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(turret.Turret_BaseController, entity.EntityId, player.PlayerId);
                            }
                        }

                        break;
                    case GssTurretView.ObserverView:
                        if (turret.Turret_ObserverView != null)
                        {
                            uint ourChecksum = turret.Turret_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(turret.Turret_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case OutpostEntity outpost:
                if (ns != GssTables.Ns.Outpost)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssOutpostView)ordinal)
                {
                    case GssOutpostView.ObserverView:
                        if (outpost.Outpost_ObserverView != null)
                        {
                            uint ourChecksum = outpost.Outpost_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(outpost.Outpost_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case ThumperEntity thumper:
                if (ns != GssTables.Ns.ResourceNode)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssResourceNodeView)ordinal)
                {
                    case GssResourceNodeView.ObserverView:
                        if (thumper.ResourceNode_ObserverView != null)
                        {
                            uint ourChecksum = thumper.ResourceNode_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(thumper.ResourceNode_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            case CarryableEntity carryable:
                if (ns != GssTables.Ns.CarryableObject)
                {
                    _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                    break;
                }

                switch ((GssCarryableObjectView)ordinal)
                {
                    case GssCarryableObjectView.ObserverView:
                        if (carryable.CarryableObject_ObserverView != null)
                        {
                            uint ourChecksum = carryable.CarryableObject_ObserverView.SerializeToChecksum();
                            if (clientChecksum == ourChecksum)
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendChecksum(entity.EntityId, typecode, clientChecksum);
                            }
                            else
                            {
                                client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(carryable.CarryableObject_ObserverView, entity.EntityId);
                            }
                        }

                        break;
                    default:
                        _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                        break;
                }

                break;

            default:
                _logger.Warning("Unhandled KeyframeRequest for {TypeCode} (ns-{Ns} view-{ViewOrdinal})", typecode, ns, ordinal);
                break;
        }
    }

    public void SendEliteLevelsInitialization(INetworkPlayer player, CharacterEntity character)
    {
        player.NetChannels[ChannelType.ReliableGss].SendMessage(new EliteLevels_Initialized_Info
        {
            LevelsPerRare = 10,
            AwardFrameMinLevel = 40,
            RevertCost = 50,
            RerollCost = 10
        }, character.EntityId);

        uint currentFrameId = character.CurrentLoadout?.ChassisID ?? 76331;
        uint[] standardFrames = [75772, 76164, 75774, 75775, 75773];
        var allFrameIds = standardFrames.Contains(currentFrameId)
            ? standardFrames
            : standardFrames.Append(currentFrameId).ToArray();

        var eliteFrames = new List<EliteFrameInfoAll>();
        foreach (var fid in allFrameIds)
        {
            if (fid == currentFrameId)
            {
                eliteFrames.Add(new EliteFrameInfoAll
                {
                    ChassisId_1 = fid,
                    ChassisId_2 = fid,
                    EliteRank = character.EliteRank,
                    EliteXP = character.EliteXp,
                    ElitePoints = character.ElitePoints,
                    AvailableUpgrades = character.GetEliteAvailableUpgrades(),
                    PreviousUpgrades = character.GetElitePreviousUpgrades()
                });
            }
            else
            {
                eliteFrames.Add(new EliteFrameInfoAll
                {
                    ChassisId_1 = fid,
                    ChassisId_2 = fid,
                    EliteRank = 0,
                    EliteXP = 0,
                    ElitePoints = 0,
                    AvailableUpgrades = [],
                    PreviousUpgrades = []
                });
            }
        }

        player.NetChannels[ChannelType.ReliableGss].SendMessage(new EliteLevels_InitAllFrames()
        {
            CurrentFrame_Id = currentFrameId,
            Frames = [.. eliteFrames]
        },
        character.EntityId);

    }

    public void ScopeIn(INetworkPlayer player, IEntity entity)
    {
        // Avoid sending messages if player is not in the appropriate state
        if (!player.CanReceiveGSS)
        {
            return;
        }

        // The entity can die or despawn while its scope-in request waits in
        // the queue. NPCs that die in combat make this frequent. A direct
        // index then stops the server with a KeyNotFoundException.
        if (!_scopedPlayersByEntity.TryGetValue(entity.EntityId, out var scopedPlayers)
            && _shard.Entities.TryGetValue(entity.EntityId, out var liveEntity) && ReferenceEquals(liveEntity, entity))
        {
            scopedPlayers = _scopedPlayersByEntity.GetOrAdd(entity.EntityId, _ => []);
        }

        if (scopedPlayers == null)
        {
            return;
        }

        lock (scopedPlayers)
        {
            if (!scopedPlayers.Add(player))
            {
                return;
            }
        }

        if (entity is CharacterEntity character)
        {
            if (character.IsPlayerControlled && character.Player == player)
            {
                var baseController = character.Character_BaseController;
                var combatController = character.Character_CombatController;
                var missionController = character.Character_MissionAndMarkerController;
                var effectsController = character.Character_LocalEffectsController;
                var specController = character.Character_SpectatorController;

                bool haveBaseController = baseController != null;
                bool haveCombatController = combatController != null;
                bool haveMissionController = missionController != null;
                bool haveEffectsController = effectsController != null;
                bool haveSpecController = specController != null;

                if (haveBaseController && haveCombatController && haveMissionController && haveEffectsController)
                {
                    // Client OnExperienceChanged (fired by the BaseController keyframe) reads the elitelevels cache: fill it first.
                    SendEliteLevelsInitialization(player, character);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(baseController, entity.EntityId, player.PlayerId);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(combatController, entity.EntityId, player.PlayerId);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(effectsController, entity.EntityId, player.PlayerId);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(missionController, entity.EntityId, player.PlayerId);
                    uint currentFrameId = character.CurrentLoadout?.ChassisID ?? 76331;
                    SendEliteLevelsInitialization(player, character); // again once controllers exist, in case the early copy was dropped

                    player.NetChannels[ChannelType.ReliableGss].SendMessage(new CharacterLoaded(), entity.EntityId);
                    player.NetChannels[ChannelType.ReliableGss].SendMessage(new ProgressionXPRefresh()
                    {
                        Frames = [
                            new ()
                            {
                                ChassisID = currentFrameId,
                                XpValue1 = character.ProgressionXp,
                                XpValue2 = character.ProgressionXp,
                                CurrentLevel = (byte)character.CurrentLevel,
                                Unk = 0,
                            },
                        ]
                    },
                    entity.EntityId);
                }
            }

            var observer = character.Character_ObserverView;
            var equipment = character.Character_EquipmentView;
            var combat = character.Character_CombatView;
            var movement = character.Character_MovementView;
            var tinyobject = character.Character_TinyObjectView;

            bool haveObserver = observer != null;
            bool haveEquipment = equipment != null;
            bool haveCombat = combat != null;
            bool haveMovement = movement != null;
            bool haveTinyObject = tinyobject != null;

            if (haveObserver && haveEquipment && haveCombat && haveMovement)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(equipment, entity.EntityId);
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(combat, entity.EntityId);
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(movement, entity.EntityId);
            }

            if (haveTinyObject)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(tinyobject, entity.EntityId);
            }
        }
        else if (entity is MeldingEntity melding)
        {
            var observer = melding.Melding_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                 player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }
        }
        else if (entity is MeldingBubbleEntity meldingBubble)
        {
            var observer = meldingBubble.MeldingBubble_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                 player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }
        }
        else if (entity is VehicleEntity vehicle)
        {
            if (vehicle.IsPlayerControlled && vehicle.ControllingPlayer == player)
            {
                var baseController = vehicle.Vehicle_BaseController;
                var combatController = vehicle.Vehicle_CombatController;

                bool haveBaseController = baseController != null;
                bool haveCombatController = combatController != null;

                if (haveBaseController && haveCombatController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(baseController, entity.EntityId, player.PlayerId);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(combatController, entity.EntityId, player.PlayerId);
                }
            }

            var observer = vehicle.Vehicle_ObserverView;
            var combat = vehicle.Vehicle_CombatView;
            var movement = vehicle.Vehicle_MovementView;

            bool haveObserver = observer != null;
            bool haveCombat = combat != null;
            bool haveMovement = movement != null;

            if (haveObserver && haveCombat && haveMovement)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(combat, entity.EntityId);
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(movement, entity.EntityId);
            }
        }
        else if (entity is DeployableEntity deployable)
        {
            var observer = deployable.Deployable_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }

            var hardpoint = deployable.Deployable_HardpointView;
            bool haveHardpoint = hardpoint != null;
            if (haveHardpoint)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(hardpoint, entity.EntityId);
            }
        }
        else if (entity is TurretEntity turret)
        {
            if (turret.IsPlayerControlled && turret.ControllingPlayer == player)
            {
                var baseController = turret.Turret_BaseController;

                bool haveBaseController = baseController != null;

                if (haveBaseController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerKeyframe(baseController, entity.EntityId, player.PlayerId);
                }
            }

            var observer = turret.Turret_ObserverView;

            bool haveObserver = observer != null;

            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }
        }
        else if (entity is OutpostEntity outpost)
        {
            var observer = outpost.Outpost_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }
        }
        else if (entity is ThumperEntity thumper)
        {
            var observer = thumper.ResourceNode_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }
        }
        else if (entity is CarryableEntity carryable)
        {
            var observer = carryable.CarryableObject_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }
        }
        else if (entity is AreaVisualDataEntity avd)
        {
            var observer = avd.AreaVisualData_ObserverView;
            if (observer != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(observer, entity.EntityId);
            }

            var particleEffects = avd.AreaVisualData_ParticleEffectsView;
            if (particleEffects != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(particleEffects, entity.EntityId);
            }

            var mapMarker = avd.AreaVisualData_MapMarkerView;
            if (mapMarker != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(mapMarker, entity.EntityId);
            }

            var tinyObject = avd.AreaVisualData_TinyObjectView;
            if (tinyObject != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(tinyObject, entity.EntityId);
            }

            var lootObject = avd.AreaVisualData_LootObjectView;
            if (lootObject != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(lootObject, entity.EntityId);
            }

            var forceShield = avd.AreaVisualData_ForceShieldView;
            if (forceShield != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(forceShield, entity.EntityId);
            }
        }

        if (player.CharacterEntity != null && entity.IsInteractable() && entity.CanBeInteractedBy(player.CharacterEntity))
        {
            var interactiveMsg = new AeroMessages.GSS.Character.Event.AddOrUpdateInteractives
            {
                Entities = [entity.AeroEntityId.Backing],
                InteractionTypes = [entity.GetInteractionType()],
                InteractionDurationsMs = [entity.GetInteractionDuration()]
            };
            player.NetChannels[ChannelType.ReliableGss].SendMessage(interactiveMsg, player.CharacterEntity.EntityId);
        }
    }

    public void ScopeOut(INetworkPlayer player, IEntity entity)
    {
        // The entity can already be removed. Refer to the same guard in ScopeIn.
        if (!_scopedPlayersByEntity.TryGetValue(entity.EntityId, out var scopedPlayers))
        {
            return;
        }

        lock (scopedPlayers)
        {
            if (!scopedPlayers.Remove(player))
            {
                return;
            }
        }

        // Avoid sending messages if player is not in the appropriate state
        if (!player.CanReceiveGSS)
        {
            return;
        }

        if (entity is CharacterEntity character)
        {
            if (character.IsPlayerControlled && character.Player == player)
            {
                var baseController = character.Character_BaseController;
                var combatController = character.Character_CombatController;
                var missionController = character.Character_MissionAndMarkerController;
                var effectsController = character.Character_LocalEffectsController;
                var specController = character.Character_SpectatorController;

                bool haveBaseController = baseController != null;
                bool haveCombatController = combatController != null;
                bool haveMissionController = missionController != null;
                bool haveEffectsController = effectsController != null;
                bool haveSpecController = specController != null;

                if (haveBaseController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(baseController, entity.EntityId, player.PlayerId);
                }

                if (haveCombatController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(combatController, entity.EntityId, player.PlayerId);
                }

                if (haveMissionController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(missionController, entity.EntityId, player.PlayerId);
                }

                if (haveEffectsController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(effectsController, entity.EntityId, player.PlayerId);
                }

                if (haveSpecController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(specController, entity.EntityId, player.PlayerId);
                }
            }

            var observer = character.Character_ObserverView;
            var equipment = character.Character_EquipmentView;
            var combat = character.Character_CombatView;
            var movement = character.Character_MovementView;
            var tinyobject = character.Character_TinyObjectView;

            bool haveObserver = observer != null;
            bool haveEquipment = equipment != null;
            bool haveCombat = combat != null;
            bool haveMovement = movement != null;
            bool haveTinyObject = tinyobject != null;

            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }

            if (haveEquipment)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(equipment, entity.EntityId);
            }

            if (haveCombat)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(combat, entity.EntityId);
            }

            if (haveMovement)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(movement, entity.EntityId);
            }

            if (haveTinyObject)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(tinyobject, entity.EntityId);
            }
        }
        else if (entity is MeldingEntity melding)
        {
            var observer = melding.Melding_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }
        }
        else if (entity is MeldingBubbleEntity meldingBubble)
        {
            var observer = meldingBubble.MeldingBubble_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }
        }
        else if (entity is VehicleEntity vehicle)
        {
            if (vehicle.IsPlayerControlled && vehicle.ControllingPlayer == player)
            {
                var baseController = vehicle.Vehicle_BaseController;
                var combatController = vehicle.Vehicle_CombatController;

                bool haveBaseController = baseController != null;
                bool haveCombatController = combatController != null;

                if (haveBaseController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(baseController, entity.EntityId, player.PlayerId);
                }

                if (haveCombatController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(combatController, entity.EntityId, player.PlayerId);
                }
            }

            var observer = vehicle.Vehicle_ObserverView;
            var combat = vehicle.Vehicle_CombatView;
            var movement = vehicle.Vehicle_MovementView;

            bool haveObserver = observer != null;
            bool haveCombat = combat != null;
            bool haveMovement = movement != null;

            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }

            if (haveCombat)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(combat, entity.EntityId);
            }

            if (haveMovement)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(movement, entity.EntityId);
            }
        }
        else if (entity is DeployableEntity deployable)
        {
            var observer = deployable.Deployable_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }

            var hardpoint = deployable.Deployable_HardpointView;
            bool haveHardpoint = hardpoint != null;
            if (haveHardpoint)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(hardpoint, entity.EntityId);
            }
        }
        else if (entity is TurretEntity turret)
        {
            if (turret.IsPlayerControlled && turret.ControllingPlayer == player)
            {
                var baseController = turret.Turret_BaseController;

                bool haveBaseController = baseController != null;

                if (haveBaseController)
                {
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(baseController, entity.EntityId, player.PlayerId);
                }
            }

            var observer = turret.Turret_ObserverView;

            bool haveObserver = observer != null;

            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }
        }
        else if (entity is OutpostEntity outpost)
        {
            var observer = outpost.Outpost_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }
        }
        else if (entity is ThumperEntity thumper)
        {
            var observer = thumper.ResourceNode_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }
        }
        else if (entity is CarryableEntity carryable)
        {
            var observer = carryable.CarryableObject_ObserverView;
            bool haveObserver = observer != null;
            if (haveObserver)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }
        }
        else if (entity is AreaVisualDataEntity avd)
        {
            var observer = avd.AreaVisualData_ObserverView;
            if (observer != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(observer, entity.EntityId);
            }

            var particleEffects = avd.AreaVisualData_ParticleEffectsView;
            if (particleEffects != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(particleEffects, entity.EntityId);
            }

            var mapMarker = avd.AreaVisualData_MapMarkerView;
            if (mapMarker != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(mapMarker, entity.EntityId);
            }

            var tinyObject = avd.AreaVisualData_TinyObjectView;
            if (tinyObject != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(tinyObject, entity.EntityId);
            }

            var lootObject = avd.AreaVisualData_LootObjectView;
            if (lootObject != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(lootObject, entity.EntityId);
            }

            var forceShield = avd.AreaVisualData_ForceShieldView;
            if (forceShield != null)
            {
                player.NetChannels[ChannelType.ReliableGss].SendViewScopeOut(forceShield, entity.EntityId);
            }
        }

        if (player.CharacterEntity != null && entity.IsInteractable())
        {
            var removeMsg = new AeroMessages.GSS.Character.Event.RemoveInteractives
            {
                Entities = [entity.AeroEntityId]
            };
            player.NetChannels[ChannelType.ReliableGss].SendMessage(removeMsg, player.CharacterEntity.EntityId);
        }
    }

    public void RemoveControllers(INetworkPlayer player, IEntity entity)
    {
        if (entity is VehicleEntity vehicle)
        {
            if (vehicle.IsPlayerControlled && vehicle.ControllingPlayer == player)
            {
                var baseController = vehicle.Vehicle_BaseController;
                var combatController = vehicle.Vehicle_CombatController;

                bool haveBaseController = baseController != null;
                bool haveCombatController = combatController != null;

                if (haveBaseController && haveCombatController)
                {
                    // By forcing a flush we ensure that the update to the vehicle state to remove the controlling player are sent down before we remove the controllers. Without this the order of messages won't match the capture and it doesn't behave as we want.
                    FlushViewChangesToPlayer(baseController, entity.EntityId, player);
                    FlushViewChangesToPlayer(combatController, entity.EntityId, player);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(baseController, entity.EntityId, player.PlayerId);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(combatController, entity.EntityId, player.PlayerId);
                }
            }
        }
        else if (entity is TurretEntity turret)
        {
            if (turret.IsPlayerControlled && turret.ControllingPlayer == player)
            {
                var baseController = turret.Turret_BaseController;

                bool haveBaseController = baseController != null;

                if (haveBaseController)
                {
                    // By forcing a flush we ensure that the update to the turret state to remove the controlling player are sent down before we remove the controllers. Without this the order of messages won't match the capture and it doesn't behave as we want.
                    FlushViewChangesToPlayer(baseController, entity.EntityId, player);
                    player.NetChannels[ChannelType.ReliableGss].SendControllerRemove(baseController, entity.EntityId, player.PlayerId);
                }
            }
        }
    }

    public void FlushChanges(IEntity entity)
    {
        if (entity is CharacterEntity character)
        {
            if (character.IsPlayerControlled)
            {
                FlushViewChangesToPlayer(character.Character_BaseController, character.EntityId, character.Player);
                FlushViewChangesToPlayer(character.Character_CombatController, character.EntityId, character.Player);
                FlushViewChangesToPlayer(character.Character_MissionAndMarkerController, character.EntityId, character.Player);
                FlushViewChangesToPlayer(character.Character_LocalEffectsController, character.EntityId, character.Player);
                FlushViewChangesToPlayer(character.Character_SpectatorController, character.EntityId, character.Player);
            }

            // We don't flush Character_MovementView as those changes are basically handled entirely by CurrentPoseUpdate
            FlushViewChangesToScoped(character.Character_ObserverView, character.EntityId);
            FlushViewChangesToScoped(character.Character_EquipmentView, character.EntityId);
            FlushViewChangesToScoped(character.Character_CombatView, character.EntityId);
            FlushViewChangesToScoped(character.Character_TinyObjectView, character.EntityId);
        }
        else if (entity is MeldingEntity melding)
        {
            FlushViewChangesToScoped(melding.Melding_ObserverView, melding.EntityId);
        }
        else if (entity is MeldingBubbleEntity meldingBubble)
        {
            FlushViewChangesToScoped(meldingBubble.MeldingBubble_ObserverView, meldingBubble.EntityId);
        }
        else if (entity is VehicleEntity vehicle)
        {
            if (vehicle.IsPlayerControlled)
            {
                FlushViewChangesToPlayer(vehicle.Vehicle_BaseController, vehicle.EntityId, vehicle.ControllingPlayer);
                FlushViewChangesToPlayer(vehicle.Vehicle_CombatController, vehicle.EntityId, vehicle.ControllingPlayer);
            }

            FlushViewChangesToScoped(vehicle.Vehicle_ObserverView, vehicle.EntityId);
            FlushViewChangesToScoped(vehicle.Vehicle_CombatView, vehicle.EntityId);
            FlushViewChangesToScoped(vehicle.Vehicle_MovementView, vehicle.EntityId);
        }
        else if (entity is OutpostEntity outpost)
        {
            FlushViewChangesToScoped(outpost.Outpost_ObserverView, outpost.EntityId);
        }
        else if (entity is DeployableEntity deployable)
        {
            FlushViewChangesToScoped(deployable.Deployable_ObserverView, deployable.EntityId);
        }
        else if (entity is TurretEntity turret)
        {
            if (turret.IsPlayerControlled)
            {
                FlushViewChangesToPlayer(turret.Turret_BaseController, turret.EntityId, turret.ControllingPlayer);
            }

            FlushViewChangesToScoped(turret.Turret_ObserverView, turret.EntityId);
        }
        else if (entity is ThumperEntity thumper)
        {
            FlushViewChangesToScoped(thumper.ResourceNode_ObserverView, thumper.EntityId);
        }
        else if (entity is AreaVisualDataEntity avd)
        {
            FlushViewChangesToScoped(avd.AreaVisualData_ObserverView, avd.EntityId);
            FlushViewChangesToScoped(avd.AreaVisualData_ParticleEffectsView, avd.EntityId);
            FlushViewChangesToScoped(avd.AreaVisualData_MapMarkerView, avd.EntityId);
            FlushViewChangesToScoped(avd.AreaVisualData_TinyObjectView, avd.EntityId);
            FlushViewChangesToScoped(avd.AreaVisualData_LootObjectView, avd.EntityId);
            FlushViewChangesToScoped(avd.AreaVisualData_ForceShieldView, avd.EntityId);
        }
    }

    public void FlushViewChangesToPlayer<TPacket>(TPacket view, ulong entityId, INetworkPlayer player)
    where TPacket : class, IAeroViewInterface
    {
        if (view == null || player == null)
        {
            return;
        }

        try
        {
            bool shouldFlush = view.GetPackedChangesSize() > 0;
            bool shouldSend = player.Status.Equals(IPlayer.PlayerStatus.Playing) || player.Status.Equals(IPlayer.PlayerStatus.Loading);
            if (shouldFlush && shouldSend)
            {
                player.NetChannels[ChannelType.ReliableGss].SendChanges(view, entityId);
            }
        }
        catch (Exception ex)
        {
            _logger.Debug("FlushViewChangesToPlayer caught exception on entity {entityId}: {ex}", entityId, ex.Message);
        }
    }

    public void FlushViewChangesToScoped<TPacket>(TPacket view, ulong entityId)
    where TPacket : class, IAeroViewInterface
    {
        if (view == null)
        {
            return;
        }

        try
        {
            // We can only call SerializeChangesToMemory once but we need to send to multiple players.
            bool shouldFlush = view.GetPackedChangesSize() > 0;
            if (shouldFlush)
            {
                view.SerializeChangesToMemory(out var update);
                if (_scopedPlayersByEntity.TryGetValue(entityId, out var scopedPlayers))
                {
                    INetworkPlayer[] targets;
                    lock (scopedPlayers)
                    {
                        targets = scopedPlayers.ToArray();
                    }

                    foreach (var client in targets)
                    {
                        bool shouldSend = client.Status.Equals(IPlayer.PlayerStatus.Playing) || client.Status.Equals(IPlayer.PlayerStatus.Loading);
                        if (shouldSend)
                        {
                            client.NetChannels[ChannelType.UnreliableGss].SendChanges(view, entityId, update);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Debug("FlushViewChangesToScoped caught exception on entity {entityId}: {ex}", entityId, ex.Message);
        }
    }

    public void SendToScoped<TNormal>(IEntity entity, TNormal message)
    where TNormal : class, IAero
    {
        var entityId = entity.EntityId;
        if (_scopedPlayersByEntity.TryGetValue(entityId, out var scopedPlayers))
        {
            INetworkPlayer[] targets;
            lock (scopedPlayers)
            {
                targets = scopedPlayers.ToArray();
            }

            foreach (var client in targets)
            {
                if (client.CanReceiveGSS)
                {
                    client.NetChannels[ChannelType.UnreliableGss].SendMessage(message, entityId);
                }
            }
        }
    }

    public void SendToScopedReliable<TNormal>(IEntity entity, TNormal message)
    where TNormal : class, IAero
    {
        var entityId = entity.EntityId;
        if (_scopedPlayersByEntity.TryGetValue(entityId, out var scopedPlayers))
        {
            INetworkPlayer[] targets;
            lock (scopedPlayers)
            {
                targets = scopedPlayers.ToArray();
            }

            foreach (var client in targets)
            {
                if (client.CanReceiveGSS)
                {
                    client.NetChannels[ChannelType.ReliableGss].SendMessage(message, entityId);
                }
            }
        }
    }

    public void BroadcastVisualKeyframes(CharacterEntity character)
    {
        if (character == null)
        {
            return;
        }

        var entityId = character.EntityId;
        if (_scopedPlayersByEntity.TryGetValue(entityId, out var scopedPlayers))
        {
            INetworkPlayer[] targets;
            lock (scopedPlayers)
            {
                targets = scopedPlayers.ToArray();
            }

            foreach (var client in targets)
            {
                if (client != null && client != character.Player && client.CanReceiveGSS)
                {
                    if (character.Character_ObserverView != null)
                    {
                        client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(character.Character_ObserverView, entityId);
                    }

                    if (character.Character_EquipmentView != null)
                    {
                        client.NetChannels[ChannelType.ReliableGss].SendViewKeyframe(character.Character_EquipmentView, entityId);
                    }
                }
            }
        }
    }

    public void OnPlayerJoin(INetworkPlayer player)
    {
        // Immediately scope in the player's own CharacterEntity synchronously
        // This ensures base/combat/effects controllers, loadout, and equipment views are received first
        if (player.CharacterEntity != null && player.CanReceiveGSS)
        {
            ScopeIn(player, player.CharacterEntity);
        }

        var entities = _shard.Entities.Values;

        foreach (var entity in entities)
        {
            if (entity == player.CharacterEntity)
            {
                continue;
            }

            bool shouldBeScoped = ShouldBeScoped(player, entity);
            if (shouldBeScoped)
            {
                _queuedScopeIn.Enqueue(new ScopeInRequest { Player = player, Entity = entity });
            }
        }
    }

    /// <summary>
    /// Release gate 2026-09-28 (multi-shard): removes vehicles owned by <paramref name="player"/> from this shard.
    /// Deployables and tiny objects already go with the character entity (see <see cref="Remove(ulong)"/>); a
    /// called-down vehicle would otherwise stay behind, ownerless, in the zone the player left.
    /// </summary>
    public int RemoveVehiclesOwnedBy(INetworkPlayer player)
    {
        if (player == null)
        {
            return 0;
        }

        var owned = _shard.Entities.Values.OfType<VehicleEntity>().Where(v => v.OwningPlayer == player).ToList();
        foreach (var vehicle in owned)
        {
            Remove(vehicle.EntityId);
        }

        return owned.Count;
    }

    public void OnPlayerLeft(INetworkPlayer player)
    {
        // Round 24c (BUG-0132): on a zone transfer the client stays connected and keeps every entity of the
        // old zone it was never told to drop; their bodies then sit outside the new zone's broadphase
        // ("Rigid Body(n) is outside Broadphase, and will not be added to the new world", hundreds per
        // transition). Scope them out properly while the client can still receive GSS messages.
        if (player.CanReceiveGSS)
        {
            foreach (var (entityId, scoped) in _scopedPlayersByEntity.ToArray())
            {
                bool had;
                lock (scoped)
                {
                    had = scoped.Contains(player);
                }

                if (had && entityId != (player.CharacterEntity?.EntityId ?? 0) && _shard.Entities.TryGetValue(entityId, out var entity))
                {
                    try
                    {
                        ScopeOut(player, entity);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "Scope-out of {EntityId} on player leave failed", entityId);
                    }
                }
            }
        }

        foreach (var scopedPlayers in _scopedPlayersByEntity.Values)
        {
            lock (scopedPlayers)
            {
                scopedPlayers.Remove(player);
            }
        }
    }

    private bool ShouldBeScoped(INetworkPlayer player, IEntity entity)
    {
        if (player.CharacterEntity == null)
        {
            // If we somehow don't have a CharacterEntity, we can't check positions.
            return false;
        }

        float distanceThreshold = entity.GetScopeRange();
        var entityPosition = entity.Position;

        if (entity == player.CharacterEntity)
        {
            // Players local character should probably always be scoped in
            return true;
        }
        else if (entity == player.CharacterEntity.AttachedToEntity)
        {
            // If players local character is attached to something, don't scope that out
            return true;
        }
        else if (entity.IsGlobalScope())
        {
            return true;
        }
        else
        {
            var playerPosition = player.CharacterEntity.Position;
            float distSq = Vector3.DistanceSquared(entityPosition, playerPosition);
            return distSq <= (distanceThreshold * distanceThreshold);
        }
    }

    private void OnAddedEntity(IEntity entity)
    {
        foreach (var client in _shard.Clients.Values)
        {
            if (client.CanReceiveGSS && ShouldBeScoped(client, entity))
            {
                ScopeIn(client, entity);
            }
        }
    }

    private void OnRemovedEntity(IEntity entity)
    {
        if (_scopedPlayersByEntity.TryGetValue(entity.EntityId, out var scopedPlayers))
        {
            INetworkPlayer[] targets;
            lock (scopedPlayers)
            {
                targets = scopedPlayers.ToArray();
            }

            foreach (var client in targets)
            {
                ScopeOut(client, entity);
            }
        }
    }

    private class ScopeInRequest
    {
        public INetworkPlayer Player;
        public IEntity Entity;
    }

    private class Lifetime
    {
        public ulong ExpireAt;
    }
}
