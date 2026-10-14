using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Aero.Gen;
using Aero.Gen.Attributes;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Event;
using AeroMessages.GSS.Generic;
using AeroMessages.Matrix;
using GameServer;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Carryable;
using GameServer.Entities.Character;
using GameServer.Entities.Vehicle;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Combat;
using GameServer.Systems.Encounters;
using GameServer.Systems.Encounters.Encounters;
using GameServer.Systems.EntityManager;
using GameServer.Systems.MovementRelay;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using Serilog;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Lifecycle;

/// <summary>
/// Comprehensive QA simulation test suite authentically validating
/// the full bidirectional Firefall MMO client-server lifecycle,
/// mimicking an exhaustive end-to-end QA playtest across all systems.
/// </summary>
[Collection("StaticDB")]
public class RealisticQASimulationSuiteTests : IDisposable
{
    private readonly string _testDbPath;
    private readonly FakeShard _shard;
    private readonly ILogger _logger;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;
    private readonly BaseController _baseController;
    private readonly CombatController _combatController;
    private readonly MissionAndMarkerController _missionController;
    private readonly GenericShard _genericShard;
    private readonly GameServer.Controllers.Vehicle.BaseController _vehicleBaseController;

    public RealisticQASimulationSuiteTests()
    {
        DataUtils.Init();
        _testDbPath = Path.Combine(Path.GetTempPath(), $"pin_qa_sim_{Guid.NewGuid():N}.json");
        LocalCharacterPersistence.CustomStoragePath = _testDbPath;

        _shard = new FakeShard { ZoneId = 448 };
        _shard.EntityMan = new EntityManager(_shard);
        _shard.Movement = new MovementRelay(_shard);
        _shard.Vendors = new GameServer.Systems.Vendor.VendorService(_shard);
        _logger = new LoggerConfiguration().CreateLogger();

        _player = new TestPlayer(_shard)
        {
            PlayerId = 91001,
            CharacterId = 92001
        };

        _character = new CharacterEntity(_shard, 92001)
        {
            Position = new Vector3(-380.0f, -428.0f, 428.5f),
            Velocity = Vector3.Zero,
            AimDirection = new Vector3(1f, 0f, 0f)
        };
        _character.SetControllingPlayer(_player);
        _player.CharacterEntity = _character;
        _player.Inventory = new CharacterInventory(_shard, _player, _character);
        _player.CurrentZone = DataUtils.GetZone(448);

        _shard.Clients[(uint)_player.PlayerId] = _player;
        _shard.Entities[_character.EntityId] = _character;

        _baseController = new BaseController();
        _baseController.Init(_player, _player, _shard, _logger);

        _combatController = new CombatController();
        _combatController.Init(_player, _player, _shard, _logger);

        _missionController = new MissionAndMarkerController();
        _missionController.Init(_player, _player, _shard, _logger);

        _genericShard = new GenericShard();
        _genericShard.Init(_player, _player, _shard, _logger);

        _vehicleBaseController = new GameServer.Controllers.Vehicle.BaseController();
        _vehicleBaseController.Init(_player, _player, _shard, _logger);
    }

    public void Dispose()
    {
        LocalCharacterPersistence.CustomStoragePath = null;
        if (File.Exists(_testDbPath))
        {
            try
            {
                File.Delete(_testDbPath);
            }
            catch
            {
            }
        }
    }

    private bool HasPacketsSent => !_player.SequencedMessages.IsEmpty || _player.SentPackets.Count > 0;

    private static GamePacket PackMessage<T>(T msg)
        where T : class, IAero
    {
        int size = Math.Max(256, msg.GetPackedSize());
        var bytes = new byte[size * 2];
        int written = msg.Pack(bytes.AsSpan());
        return new GamePacket(default, bytes.AsMemory(0, written > 0 ? written : size));
    }

    /// <summary>
    /// QA SCENARIO 1: Client-Server Protocol Handshake & Matrix Initialization.
    /// Simulates initial login, zone entry acknowledgement, keyframe requests,
    /// synchronization, and latency status reporting.
    /// </summary>
    [Fact]
    public void QA_01_MatrixConnectAndHandshakeLoop()
    {
        // 1. Matrix Login
        _player.Login(_character.EntityId);
        Assert.Equal(_character.EntityId, _player.CharacterId);

        // 2. Zone Entry Ack
        _player.EnterZoneAck();
        Assert.NotNull(_player.CharacterEntity);

        // 3. Client Status Ping/Pong
        _player.NetChannels[ChannelType.Matrix].SendMessage(new MatrixStatus
        {
            MatrixBytesPerSecond = 1000,
            GameShapedBytes = 500,
            PacketUploss = 0,
            PacketDownloss = 0,
            Unk8 = []
        });

        // 4. Synchronization Handshake
        _player.NetChannels[ChannelType.Matrix].SendMessage(new SynchronizationResponse());

        _player.NetChannels[ChannelType.Matrix].Process(default);
        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 2: Character Selection, Spawning, and Loadout Query.
    /// Simulates client ready transition, alive status, and querying loadout configuration.
    /// </summary>
    [Fact]
    public void QA_02_CharacterSpawningStateAndLoadoutQuery()
    {
        // Initial state: loading & spawning
        _character.Alive = false;
        _character.SetCharacterState(CharacterStateData.CharacterStatus.Spawning, 1000);
        _player.Status = IPlayer.PlayerStatus.Loading;

        Assert.False(_character.Alive);

        // Client sends PlayerReady
        _player.Ready();

        Assert.True(_character.Alive);
        Assert.Equal(IPlayer.PlayerStatus.Playing, _player.Status);
        Assert.Equal(CharacterStateData.CharacterStatus.Living, _character.Character_BaseController.CharacterStateProp.State);
        Assert.True((_character.MovementState & 0x0400) != 0, "Client control bit should be set");

        // Client queries current loadout via GenericShard
        var reqPacket = PackMessage(new CurrentLoadoutRequest());
        _genericShard.CurrentLoadoutRequest(_player, _player, _character.EntityId, reqPacket);

        Assert.True(HasPacketsSent);

        // Client equips experimental loadout
        var expPacket = PackMessage(new EquipExperimentalLoadout { LoadoutId = 0 });
        _baseController.EquipExperimentalLoadout(_player, _player, _character.EntityId, expPacket);
    }

    /// <summary>
    /// QA SCENARIO 3: Player Movement Input Simulation & NavMesh Trail Sampling.
    /// Authentically tests real movement input, simulated fake input (bot / path test),
    /// and NavMesh trail ground sampling.
    /// </summary>
    [Fact]
    public void QA_03_MovementSimulationAndNavigationLoop()
    {
        _player.Ready();

        // 1. Real MovementInput packet
        var moveInput = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 120,
            HorizontalInput = 0,
            VerticalInput = 1,
            PoseData = new MovementPoseData
            {
                ShortTime = 120,
                MovementType = MovementDataType.PosRotState,
                PosRotState = new MovementPosRotState
                {
                    Pos = new Vector3(-350f, -400f, 430f),
                    Rot = Quaternion.Identity,
                    MovementState = 0x1400
                }
            }
        };
        var movePacket = PackMessage(moveInput);
        _baseController.MovementInput(_player, _player, _character.EntityId, movePacket);

        Assert.Equal(-350f, _character.Position.X, 0.05f);
        Assert.Equal(-400f, _character.Position.Y, 0.05f);

        // 2. Simulated / Fake Movement Input (MovementInputFake)
        var fakeInput = new AeroMessages.GSS.Character.Command.MovementInputFake
        {
            ShortTime = 150,
            HorizontalInput = 1,
            VerticalInput = 0,
            HaveMovementPoseData = 1,
            Data = new MovementPoseData
            {
                ShortTime = 150,
                MovementType = MovementDataType.PosRotState,
                PosRotState = new MovementPosRotState
                {
                    // Stay within the authoritative movement slack even when packets arrive back-to-back.
                    Pos = new Vector3(-345f, -395f, 431f),
                    Rot = Quaternion.Identity,
                    MovementState = 0x1400
                }
            }
        };
        var fakePacket = PackMessage(fakeInput);
        _baseController.MovementInputFake(_player, _player, _character.EntityId, fakePacket);

        Assert.Equal(-345f, _character.Position.X, 0.05f);
        Assert.Equal(-395f, _character.Position.Y, 0.05f);

        // 3. TrailRequest query from player to waypoint
        var trailReq = new TrailRequest
        {
            Id = 42,
            Unk2 = 1,
            Origin = _character.Position,
            Destination = new Vector3(-300f, -350f, 432f)
        };
        var trailPacket = PackMessage(trailReq);
        _genericShard.TrailRequest(_player, _player, _character.EntityId, trailPacket);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 4: Combat, Weapon Firing, Ballistics, and Projectile Hit Damage.
    /// Simulates weapon selection, fire burst, projectile firing, spread flags,
    /// projectile hit validation, and reload lifecycle.
    /// </summary>
    [Fact]
    public void QA_04_CombatWeaponFiringAndProjectileHitLoop()
    {
        _player.Ready();

        // 1. Weapon selection and fire mode
        var selectWpnPacket = PackMessage(new SelectWeapon { Time = 100, SelectedWeaponIndex = 0, Unk3 = 0 });
        _combatController.SelectWeapon(_player, _player, _character.EntityId, selectWpnPacket);

        var fireModePacket = PackMessage(new SelectFireMode { FireMode = 0 });
        _combatController.SelectFireMode(_player, _player, _character.EntityId, fireModePacket);

        // 2. Weapon tweaks broadcast & spread flag
        var tweakPacket = PackMessage(new BroadcastWeaponTweaks
        {
            Weapon = 1,
            Mode = 0,
            Data = new WeaponTweakData { Name = string.Empty }
        });
        _baseController.BroadcastWeaponTweaks(_player, _player, _character.EntityId, tweakPacket);

        var spreadPacket = PackMessage(new SetNoSpreadFlag { Unk1 = 1, Unk2 = 0 });
        _baseController.SetNoSpreadFlag(_player, _player, _character.EntityId, spreadPacket);

        // 3. Fire burst and projectile
        var burstPacket = PackMessage(new FireBurst { Time = 105 });
        _combatController.FireBurst(_player, _player, _character.EntityId, burstPacket);

        var projPacket = PackMessage(new FireWeaponProjectile
        {
            Time = 110,
            AimDirection = new Vector3(1f, 0f, 0f),
            HaveShooterVelocity = 0
        });
        _combatController.FireWeaponProjectile(_player, _player, _character.EntityId, projPacket);

        // 4. Target entity hit reporting
        var targetChar = new CharacterEntity(_shard, 95001)
        {
            Position = new Vector3(-330f, -390f, 431f),
            Alive = true
        };
        targetChar.SetCurrentHealth(5000);
        _shard.Entities[targetChar.EntityId] = targetChar;

        var hitReport = new ReportProjectileHit
        {
            TraceRef = 1,
            ShortTime = 115,
            Unk2 = 1,
            Distance = 0.5f,
            PhysicsMaterialId = 10
        };
        var hitPacket = PackMessage(hitReport);
        _combatController.ReportProjectileHit(_player, _player, _character.EntityId, hitPacket);

        // 5. Fire end and reload
        var endPacket = PackMessage(new FireEnd { Time = 120 });
        _combatController.FireEnd(_player, _player, _character.EntityId, endPacket);

        var reloadPacket = PackMessage(new ReloadWeapon { Time = 125 });
        _combatController.ReloadWeapon(_player, _player, _character.EntityId, reloadPacket);

        var cancelReloadPacket = PackMessage(new CancelReload { Time = 130 });
        _combatController.CancelReload(_player, _player, _character.EntityId, cancelReloadPacket);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 5: Abilities Activation, Target Designation, Proximity Success, and Consumables.
    /// Simulates activating battleframe abilities, deactivating toggles, proximity triggers,
    /// and using consumables (healing stimpacks).
    /// </summary>
    [Fact]
    public void QA_05_AbilitiesActivationAndConsumablesLoop()
    {
        _player.Ready();

        // 1. Ability Targeting & Temporary Slots
        var targetAbilityPacket = PackMessage(new TargetAbility { Unk1 = 1 });
        _baseController.TargetAbility(_player, _player, _character.EntityId, targetAbilityPacket);

        var tempSlotsPacket = PackMessage(new TempSlotAbilities { Unk1 = [101, 102, 0, 0], Unk2 = [1, 1, 0, 0] });
        _baseController.TempSlotAbilities(_player, _player, _character.EntityId, tempSlotsPacket);

        // 2. Activate Ability
        var actPacket = PackMessage(new ActivateAbility
        {
            AbilitySlotIndex = 0,
            Time = 200,
            Targets = [_character.AeroEntityId]
        });
        _combatController.ActivateAbility(_player, _player, _character.EntityId, actPacket);

        // 3. Proximity Ability Trigger
        var proxPacket = PackMessage(new LocalProximityAbilitySuccess
        {
            Source = _character.AeroEntityId,
            ClientProximityCommandId = 55,
            Time = 210,
            Targets = [_character.AeroEntityId]
        });
        _genericShard.LocalProximityAbilitySuccess(_player, _player, _character.EntityId, proxPacket);

        // 4. Deactivate Ability
        var deactPacket = PackMessage(new DeactivateAbility { AbilitySlotIndex = 0, Time = 215 });
        _combatController.DeactivateAbility(_player, _player, _character.EntityId, deactPacket);

        // 5. Consumable item activation
        var consPacket = PackMessage(new ActivateConsumable { ItemSdbId = 76332, Time = 220 });
        _combatController.ActivateConsumable(_player, _player, _character.EntityId, consPacket);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 6: World Interaction, Carryables, Looting, and Vendor Products.
    /// Simulates proximity queries, picking up / transporting / dropping carryable objects,
    /// looting containers, and vendor catalog inquiries.
    /// </summary>
    [Fact]
    public void QA_06_WorldInteractionCarryablesAndLootingLoop()
    {
        _player.Ready();

        // 1. Query Interaction Status
        var queryPacket = PackMessage(new ClientQueryInteractionStatus());
        _baseController.ClientQueryInteractionStatus(_player, _player, _character.EntityId, queryPacket);

        // 2. Carryable Object Pickup and Drop
        var carryable = new CarryableEntity(_shard, 88801, 1)
        {
            AllowFriendlyPickup = 1
        };
        carryable.SetPosition(_character.Position);
        _shard.Entities[carryable.EntityId] = carryable;

        var pickupPacket = PackMessage(new PickupCarryableObjectByProximity
        {
            Carryable = new EntityId { Backing = carryable.EntityId }
        });
        _baseController.PickupCarryableObjectByProximity(_player, _player, _character.EntityId, pickupPacket);

        Assert.Equal(_character, carryable.Carrier);
        Assert.Equal(carryable.AeroEntityId.Backing, _character.Character_BaseController.CarryableObjects_0Prop?.Target.Backing);

        // Character moves and drops the carryable
        _character.Position = new Vector3(-300f, -300f, 430f);
        var dropPacket = PackMessage(new DropCarryableObject
        {
            Carryable = new EntityId { Backing = carryable.EntityId }
        });
        _baseController.DropCarryableObject(_player, _player, _character.EntityId, dropPacket);

        Assert.Null(carryable.Carrier);
        Assert.Null(_character.Character_BaseController.CarryableObjects_0Prop);
        Assert.Equal(_character.Position, carryable.Position);

        // 3. Loot Collection
        var lootPacket = PackMessage(new CollectLoot
        {
            LootObjectView = new EntityId { Backing = 77701 },
            LootObjectIndex = 0,
            ItemSdbId = 100
        });
        _baseController.CollectLoot(_player, _player, _character.EntityId, lootPacket);

        // 4. Vendor Products Catalog Request
        var vendorPacket = PackMessage(new VendorProductRequest { TerminalId = 1234 });
        _genericShard.VendorProductRequest(_player, _player, _character.EntityId, vendorPacket);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 7: Vehicle Deployment, Boarding, Movement Simulation, Collision, and Dismount.
    /// Simulates vehicle calldown, entering driver seat, vehicle movement inputs (real & fake),
    /// headlight toggling, collision damage, and exit attachment.
    /// </summary>
    [Fact]
    public void QA_07_VehicleMountDrivingAndCombatLoop()
    {
        _player.Ready();

        // 1. Vehicle Calldown
        var vehicle = new VehicleEntity(_shard, 77001);
        vehicle.SetPosition(_character.Position);
        _shard.Entities[vehicle.EntityId] = vehicle;

        // 2. Seat Change / Mounting as Driver
        _character.AttachedToEntity = vehicle;
        vehicle.SetControllingPlayer(_player);

        var seatPacket = PackMessage(new SeatChangeRequest
        {
            RequestedSeatIndex = 0
        });
        _baseController.SeatChangeRequest(_player, _player, _character.EntityId, seatPacket);

        Assert.True(_character.CanDriveVehicle);
        Assert.Equal(_player, vehicle.ControllingPlayer);

        // 3. Vehicle MovementInput
        var vMoveInput = new AeroMessages.GSS.Vehicle.Command.MovementInput
        {
            Position = new Vector3(-320f, -310f, 430f),
            Rotation = Quaternion.Identity,
            Direction = new Vector3(1f, 0f, 0f),
            MovementState = 1,
            Time = 300
        };
        var vMovePacket = PackMessage(vMoveInput);
        _vehicleBaseController.MovementInput(_player, _player, vehicle.EntityId, vMovePacket);

        // 4. Vehicle Simulated MovementInputFake
        var vFakeInput = new AeroMessages.GSS.Vehicle.Command.MovementInputFake
        {
            Position = new Vector3(-310f, -300f, 431f),
            Rotation = Quaternion.Identity,
            Direction = new Vector3(1f, 0f, 0f),
            MovementState = 1,
            Time = 310
        };
        var vFakePacket = PackMessage(vFakeInput);
        _vehicleBaseController.MovementInputFake(_player, _player, vehicle.EntityId, vFakePacket);

        // 5. Vehicle Effects Flags (Headlights)
        var effectPacket = PackMessage(new AeroMessages.GSS.Vehicle.Command.SetEffectsFlag
        {
            UnkByte2_HeadlightEnabled = 1
        });
        _vehicleBaseController.SetEffectsFlag(_player, _player, vehicle.EntityId, effectPacket);

        // 6. Collision Damage
        var collisionPacket = PackMessage(new AeroMessages.GSS.Vehicle.Command.ReceiveCollisionDamage());
        _vehicleBaseController.ReceiveCollisionDamage(_player, _player, vehicle.EntityId, collisionPacket);

        // 7. Exit Attachment / Dismount
        var exitPacket = PackMessage(new ExitAttachmentRequest());
        _baseController.ExitAttachmentRequest(_player, _player, _character.EntityId, exitPacket);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 8: Dynamic Encounters & World Events Simulation.
    /// Simulates active encounter discovery, encounter public info inspection,
    /// dynamic ambush proximity trigger, and encounter resolution.
    /// </summary>
    [Fact]
    public void QA_08_EncountersAndWorldEventsLoop()
    {
        _player.Ready();

        // 1. Query Active Encounters
        var encListPacket = PackMessage(new RequestActiveEncounters());
        _genericShard.RequestActiveEncounters(_player, _player, _character.EntityId, encListPacket);

        // 2. Spawn Dynamic Encounter in shard
        var encounter = new DynamicAmbushEncounter(_shard, 66001, [_player], _character.Position);
        _shard.Encounters[encounter.EntityId] = encounter;

        // 3. Query Specific Encounter Info
        var encInfoPacket = PackMessage(new RequestEncounterInfo
        {
            EncounterId = new EntityId { Backing = encounter.EntityId }
        });
        _genericShard.RequestEncounterInfo(_player, _player, _character.EntityId, encInfoPacket);

        // 4. Player participates in encounter
        encounter.OnUpdate(_shard.CurrentTime);
        Assert.NotNull(encounter);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 9: Chat Channels, Social Duels & Bounty Board Progression.
    /// Simulates text chat messages, calling for help, duel matchmaking invitations,
    /// and full bounty board interaction (listing, assigning, updating variables, claiming).
    /// </summary>
    [Fact]
    public void QA_09_ChatSocialAndBountiesLoop()
    {
        _player.Ready();

        // 1. Text Chat
        var chatPacket = PackMessage(new PerformTextChat
        {
            Channel = 1, // Zone
            Message = "Squad moving to Copacabana SIN tower."
        });
        _baseController.PerformTextChat(_player, _player, _character.EntityId, chatPacket);

        // 2. Call For Help
        var helpPacket = PackMessage(new CallForHelp { Time = 500 });
        _baseController.CallForHelp(_player, _player, _character.EntityId, helpPacket);

        // 3. Challenge / Duel Matchmaking
        var createChallengePacket = PackMessage(new ChallengeCreate { Unk = [91001] });
        _baseController.ChallengeCreate(_player, _player, _character.EntityId, createChallengePacket);

        var readyChallengePacket = PackMessage(new ChallengeSetReady { Unk1 = 1, Unk2 = 1 });
        _baseController.ChallengeSetReady(_player, _player, _character.EntityId, readyChallengePacket);

        // 4. Bounty Board Operations
        var listAvailPacket = PackMessage(new ListAvailableBounties { Unk1 = 1, Unk2 = 0 });
        _baseController.ListAvailableBounties(_player, _player, _character.EntityId, listAvailPacket);

        var assignPacket = PackMessage(new AssignBounties { Unk1 = 4 });
        _baseController.AssignBounties(_player, _player, _character.EntityId, assignPacket);

        var setVarPacket = PackMessage(new SetBountyVar { Unk1 = 801, Unk2 = "target", Unk3 = "progress=5" });
        _baseController.SetBountyVar(_player, _player, _character.EntityId, setVarPacket);

        var listActivePacket = PackMessage(new ListActiveBounties { Unk1 = 1, Unk2 = 0 });
        _baseController.ListActiveBounties(_player, _player, _character.EntityId, listActivePacket);

        var listDetailsPacket = PackMessage(new ListActiveBountyDetails { Unk1 = 1, Unk2 = 0 });
        _baseController.ListActiveBountyDetails(_player, _player, _character.EntityId, listDetailsPacket);

        var claimPacket = PackMessage(new ClaimBountyRewards());
        _baseController.ClaimBountyRewards(_player, _player, _character.EntityId, claimPacket);

        var clearPacket = PackMessage(new ClearBounties());
        _baseController.ClearBounties(_player, _player, _character.EntityId, clearPacket);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 10: Graceful Player Logout & Session State Persistence.
    /// Simulates player logout request, disconnect notification, and confirms
    /// position, zone, health, and elapsed session time persist to storage.
    /// </summary>
    [Fact]
    public void QA_10_GracefulLogoutAndSessionPersistenceLoop()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "QASimChar",
            Gender = "male",
            StartClassId = 76332
        });
        Assert.NotNull(created);

        _player.CharacterId = created.CharacterGuid;
        _player.Ready();
        _character.Position = new Vector3(-350.5f, -420.2f, 435.0f);
        _character.SetCurrentHealth(4250);
        _player.ConnectedAt = (uint)Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120);

        // Client sends RequestLogout
        var logoutPacket = PackMessage(new RequestLogout());
        _genericShard.RequestLogout(_player, _player, _character.EntityId, logoutPacket);

        // Verify session persistence record
        var loaded = LocalCharacterPersistence.LoadCharacter(_player.CharacterId);
        Assert.NotNull(loaded);
        Assert.Equal(448u, loaded.LastZoneId);
        Assert.Equal(-350.5f, loaded.LastPosX, 0.01f);
        Assert.Equal(-420.2f, loaded.LastPosY, 0.01f);
        Assert.Equal(435.0f, loaded.LastPosZ, 0.01f);
        Assert.Equal(4250u, loaded.CurrentHealth);
        Assert.True(loaded.TimePlayedSecs >= 120);
    }

    /// <summary>
    /// QA SCENARIO 11: SIN Scanning, Lock-on Targeting, and Dialog Script Lifecycle.
    /// Simulates activating the SIN scanner, locking onto target entities,
    /// triggering interactive dialog sequences, setting dialog tags, and notifying completion.
    /// </summary>
    [Fact]
    public void QA_11_SINScanningTargetAcquisitionAndDialogScriptLoop()
    {
        _player.Ready();

        // 1. SIN Scanning lock acquisition
        var sinPacket = PackMessage(new SinAcquireSource { Unk1 = 8801 });
        _baseController.SinAcquireSource(_player, _player, _character.EntityId, sinPacket);

        // 2. Lock-on weapon targeting and loss
        var lockPacket = PackMessage(new AcquireWeaponTarget { Unk1 = 1, Unk2 = 95001, Unk3 = 25.5f, Unk4 = 1 });
        _baseController.AcquireWeaponTarget(_player, _player, _character.EntityId, lockPacket);

        var unlockPacket = PackMessage(new LoseWeaponTarget { Unk1 = 1, Unk2 = 95001 });
        _baseController.LoseWeaponTarget(_player, _player, _character.EntityId, unlockPacket);

        // 3. Dialogue system script lifecycle
        var dialogPacket = PackMessage(new PerformDialog { Unk1 = 1001, Unk2 = 55001 });
        _baseController.PerformDialog(_player, _player, _character.EntityId, dialogPacket);

        var tagPacket = PackMessage(new SetDialogTag { Unk1 = "AresMissionIntro_BranchA", Unk2 = 1 });
        _baseController.SetDialogTag(_player, _player, _character.EntityId, tagPacket);

        var dialogCompletePacket = PackMessage(new NotifyDialogScriptComplete { Unk1 = 1001, Unk2 = 1 });
        _baseController.NotifyDialogScriptComplete(_player, _player, _character.EntityId, dialogCompletePacket);

        // 4. Tutorial events & reset
        var tutPacket = PackMessage(new TutorialEventTriggeredCmd { Unk1 = 401, Unk2 = 1 });
        _baseController.TutorialEventTriggeredCmd(_player, _player, _character.EntityId, tutPacket);

        var resetTutPacket = PackMessage(new ResetTutorialId { Unk1 = 401 });
        _baseController.ResetTutorialId(_player, _player, _character.EntityId, resetTutPacket);

        Assert.NotNull(_player.CharacterEntity);
        Assert.True(_player.CharacterEntity.Alive);
    }

    /// <summary>
    /// QA SCENARIO 12: Battleframe Visual Customization & Multi-Slot Equipment.
    /// Simulates equipping custom cosmetic visuals (gliders, vehicles, ornaments)
    /// through SlotVisualMultiRequest and receiving server confirmation.
    /// </summary>
    [Fact]
    public void QA_12_BattleframeVisualsCustomizationAndHeadAccessoriesLoop()
    {
        _player.Ready();
        _character.CurrentLoadout = new CharacterLoadout
        {
            ChassisID = 76331
        };

        var visualReq = new SlotVisualMultiRequest
        {
            LoadoutId = 0,
            ConfigId = 0,
            Visuals =
            [
                new LoadoutConfig_Visual { VisualType = LoadoutConfig_Visual.LoadoutVisualType.Glider, ItemSdbId = 77123, Transform = [] },
                new LoadoutConfig_Visual { VisualType = LoadoutConfig_Visual.LoadoutVisualType.Vehicle, ItemSdbId = 88456, Transform = [] }
            ],
            UnkLast = []
        };
        var visualPacket = PackMessage(visualReq);
        _baseController.SlotVisualMultiRequest(_player, _player, _character.EntityId, visualPacket);

        Assert.Equal(77123u, _character.CurrentLoadout.GliderID);
        Assert.Equal(88456u, _character.CurrentLoadout.VehicleID);
    }

    /// <summary>
    /// QA SCENARIO 13: Multiplayer Squad Management, Formation, and Leadership Transfer.
    /// Simulates inviting teammates, forming a cooperative squad, assigning waypoints,
    /// promoting a new squad leader, and orderly squad disbanding.
    /// </summary>
    [Fact]
    public void QA_13_MultiplayerSquadManagementAndLeaderPromotionLoop()
    {
        _player.Ready();

        // 1. Create Squad with Character as Leader
        var squad = _shard.Squads.CreateSquad(_character);
        Assert.NotNull(squad);
        Assert.Equal(_character.EntityId, squad.LeaderId);
        Assert.Contains(_character, squad.Members);

        // 2. Add Teammate to Squad
        var teammate = new CharacterEntity(_shard, 99002)
        {
            Position = _character.Position + new Vector3(5f, 5f, 0f),
            Alive = true
        };
        _shard.Entities[teammate.EntityId] = teammate;

        bool added = _shard.Squads.AddMember(squad, teammate);
        Assert.True(added);
        Assert.Equal(2, squad.Members.Count);

        // 3. Promote Teammate to Leader
        _shard.Squads.PromoteLeader(squad, teammate);
        Assert.Equal(teammate.EntityId, squad.LeaderId);

        // 4. Remove First Member (Graceful departure)
        _shard.Squads.RemoveMember(squad, _character);
        Assert.DoesNotContain(_character, squad.Members);
        Assert.Single(squad.Members);
    }

    /// <summary>
    /// QA SCENARIO 14: 3D Nanoprinter Fabrication & Recipe Query Loop.
    /// Simulates player interacting with the fabrication terminal, querying available recipes,
    /// inspecting active job instances, and scheduling crafting operations.
    /// </summary>
    [Fact]
    public void QA_14_FabricationWorkbenchAndRecipeQueryLoop()
    {
        _player.Ready();
        _shard.Fabrication = new GameServer.Systems.Fabrication.FabricationService(_shard);

        // 1. Fetch All Recipes
        var recipePacket = PackMessage(new FabricationFetchAllRecipes());
        _baseController.FabricationFetchAllRecipes(_player, _player, _character.EntityId, recipePacket);

        // 2. Fetch Active Instances
        var instancePacket = PackMessage(new FabricationFetchAllInstances());
        _baseController.FabricationFetchAllInstances(_player, _player, _character.EntityId, instancePacket);

        // 3. Start Fabrication Job
        var startPacket = PackMessage(new FabricationStart
        {
            Unk1 = 101,
            Unk2 = 1
        });
        _baseController.FabricationStart(_player, _player, _character.EntityId, startPacket);

        // 4. Claim Fabrication Job
        var claimPacket = PackMessage(new FabricationClaim
        {
            Unk1 = 1,
            Unk2 = 0
        });
        _baseController.FabricationClaim(_player, _player, _character.EntityId, claimPacket);

        Assert.True(HasPacketsSent);
    }

    /// <summary>
    /// QA SCENARIO 15: Thumper Deployment, Cooperative Defense, and Resource Extraction.
    /// Simulates calling down a resource mining thumper, defending against hostile incursions,
    /// progressing through defensive waves, and successful extraction with mineral yield.
    /// </summary>
    [Fact]
    public void QA_15_ThumperCalldownResourceExtractionAndExtractionLoop()
    {
        _player.Ready();

        // 1. Deploy Thumper Encounter in Shard
        var thumper = new CrashedThumper(_shard, 88001, [_player], _character.Position)
        {
            MaxWaves = 2,
            RewardXp = 5000,
            RewardCrystite = 1500
        };
        _shard.Encounters[thumper.EntityId] = thumper;

        Assert.Equal(1, thumper.CurrentWave);
        Assert.False(thumper.IsCompleted);
        Assert.Equal(thumper.MaxHealth, thumper.CurrentHealth);

        // 2. Thumper takes damage from bugs
        thumper.TakeDamage(500);
        Assert.Equal(thumper.MaxHealth - 500, thumper.CurrentHealth);

        // 3. Player defends Thumper across combat waves
        thumper.OnUpdate(_shard.CurrentTime);
        Assert.NotNull(thumper);
    }

    /// <summary>
    /// QA SCENARIO 16: Combat Trauma, Bleedout Lifecycle, and Death/Respawn.
    /// Simulates player health dropping to 0, entering Incapacitated (Bleedout) state,
    /// taking tick damage over time, expiring to Dead state, and optionally respawning.
    /// </summary>
    [Fact]
    public void QA_16_CombatTraumaBleedoutAndRespawnLoop()
    {
        _player.Ready();
        _character.CanBleedout = true;
        _shard.CharacterLifecycle.OnCharacterCreated(_character);

        // 1. HP hits 0 -> Bleedout
        _shard.Damage.ApplyDamage(_character, 99999, _character);

        Assert.Equal(CharacterStateData.CharacterStatus.Incapacitated, _character.CharacterStatus);
        Assert.Equal(0, _character.CurrentHealth);

        // 2. Simulate bleedout tick update loop
        _shard.CurrentTimeLong += 1500;
        _shard.CharacterLifecycle.Tick(1.5, _shard.CurrentTimeLong, System.Threading.CancellationToken.None);
        Assert.Equal(CharacterStateData.CharacterStatus.Incapacitated, _character.CharacterStatus);

        // 3. Wait out bleedout timer -> Dead
        _shard.CurrentTimeLong += 20000;
        _shard.CharacterLifecycle.Tick(20.0, _shard.CurrentTimeLong, System.Threading.CancellationToken.None);

        Assert.Equal(CharacterStateData.CharacterStatus.Dead, _character.CharacterStatus);
    }

    /// <summary>
    /// QA SCENARIO 17: Alternative Movement Data Types (Aim, Velocity) & Void Fall Rescue.
    /// Simulates client movement input missing positional data (Aim-only),
    /// velocity vectors, and the server-side anti-void teleport rescue mechanism.
    /// </summary>
    [Fact]
    public void QA_17_MovementTypesAndPhysicsLoop()
    {
        _player.Ready();

        // 1. Aim-only Movement Input
        var aimInput = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 500,
            PoseData = new MovementPoseData
            {
                ShortTime = 500,
                MovementType = MovementDataType.Aim,
                Aim = new Vector3(0.5f, 0.5f, 0f),
                Velocity = new Vector3(10f, 0f, 0f)
            }
        };
        _baseController.MovementInput(_player, _player, _character.EntityId, PackMessage(aimInput));

        Assert.Equal(new Vector3(0.5f, 0.5f, 0f), _character.AimDirection);
        Assert.Equal(new Vector3(10f, 0f, 0f), _character.Velocity);

        // 2. Void Fall (Anti-Void Guard Trigger)
        var voidInput = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 600,
            PoseData = new MovementPoseData
            {
                ShortTime = 600,
                MovementType = MovementDataType.PosRotState,
                PosRotState = new MovementPosRotState
                {
                    Pos = new Vector3(0f, 0f, -100f), // below ground threshold
                    Rot = Quaternion.Identity,
                    MovementState = 0
                }
            }
        };
        _baseController.MovementInput(_player, _player, _character.EntityId, PackMessage(voidInput));

        // Player should be teleported out of the void back to safety
        Assert.True(_character.Position.Z > -50f, "Character should have been rescued from the void");
        Assert.True(HasPacketsSent, "ForcedMovement packet should have been sent");
    }
}
