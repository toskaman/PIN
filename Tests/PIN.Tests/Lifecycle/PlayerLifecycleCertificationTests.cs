using System;
using System.IO;
using System.Net;
using System.Numerics;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using GameServer;
using GameServer.Controllers;
using GameServer.Controllers.Character;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Packets;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.EntityManager;
using GameServer.Test;
using PIN.Tests.TestHelpers;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Lifecycle;

[Collection("StaticDB")]
public class PlayerLifecycleCertificationTests : IDisposable
{
    private readonly string _testDbPath;
    private readonly FakeShard _shard;

    public PlayerLifecycleCertificationTests()
    {
        DataUtils.Init();
        _testDbPath = Path.Combine(Path.GetTempPath(), $"pin_test_lifecycle_{Guid.NewGuid():N}.json");
        _shard = new FakeShard { ZoneId = 448 };
        _shard.EntityMan = new EntityManager(_shard);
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

    [Fact]
    public void PlayerReady_TransitionsStateToLiving_AndSetsAliveTrue()
    {
        var player = new TestPlayer(_shard)
        {
            PlayerId = 70001,
            CharacterId = 80001
        };
        var character = new CharacterEntity(_shard, 80001);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(_shard, player, character);

        // Initial state before Ready: character is not alive yet (spawning)
        character.Alive = false;
        character.SetCharacterState(CharacterStateData.CharacterStatus.Spawning, 1000);
        player.Status = IPlayer.PlayerStatus.Loading;

        Assert.False(character.Alive);
        Assert.Equal(CharacterStateData.CharacterStatus.Spawning, character.Character_BaseController.CharacterStateProp.State);

        // Execute Ready transition
        player.Ready();

        Assert.Equal(IPlayer.PlayerStatus.Playing, player.Status);
        Assert.True((character.MovementState & 0x0400) != 0, "MovementState bit 0x0400 should be set for client control");
        Assert.True(character.Alive, "CharacterEntity.Alive must be true after PlayerReady");
        Assert.Equal(CharacterStateData.CharacterStatus.Living, character.Character_BaseController.CharacterStateProp.State);
    }

    [Fact]
    public void BaseController_MovementInput_DropsWhenNotAlive_AndAcceptsWhenLiving()
    {
        var player = new TestPlayer(_shard)
        {
            PlayerId = 70002,
            CharacterId = 80002
        };
        var character = new CharacterEntity(_shard, 80002);
        character.Position = new Vector3(-380.0f, -428.0f, 428.5f);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(_shard, player, character);

        var baseController = new BaseController();
        baseController.Init(player, player, _shard, Serilog.Log.Logger);

        var moveInput = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 100,
            PoseData = new AeroMessages.GSS.Character.MovementPoseData
            {
                ShortTime = 100,
                MovementType = AeroMessages.GSS.Character.MovementDataType.PosRotState,
                PosRotState = new AeroMessages.GSS.Character.MovementPosRotState
                {
                    Pos = new Vector3(-370.0f, -420.0f, 429.0f),
                    Rot = Quaternion.Identity,
                    MovementState = 0x1400
                }
            }
        };
        var bytes = new byte[moveInput.GetPackedSize()];
        moveInput.Pack(bytes);

        // Case 1: Player is Loading and Alive is false -> MovementInput is dropped
        character.Alive = false;
        player.Status = IPlayer.PlayerStatus.Loading;

        var droppedPacket = new GamePacket(default, bytes);
        baseController.MovementInput(player, player, character.EntityId, droppedPacket);

        // Position MUST NOT update while loading / not alive
        Assert.Equal(-380.0f, character.Position.X, 0.01f);
        Assert.Equal(-428.0f, character.Position.Y, 0.01f);
        Assert.Equal(428.5f, character.Position.Z, 0.01f);

        // Case 2: Player transitions to Ready -> MovementInput is accepted
        player.Ready();

        Assert.True(character.Alive);
        Assert.Equal(IPlayer.PlayerStatus.Playing, player.Status);
        Assert.Equal(CharacterStateData.CharacterStatus.Living, character.Character_BaseController.CharacterStateProp.State);

        var acceptedPacket = new GamePacket(default, bytes);
        baseController.MovementInput(player, player, character.EntityId, acceptedPacket);

        // Position MUST update to packet position now that player is Ready and Living
        Assert.Equal(-370.0f, character.Position.X, 0.01f);
        Assert.Equal(-420.0f, character.Position.Y, 0.01f);
        Assert.Equal(429.0f, character.Position.Z, 0.01f);
    }

    [Fact]
    public void Respawn_RestoresPlayableStateAndAlive()
    {
        var player = new TestPlayer(_shard)
        {
            PlayerId = 70003,
            CharacterId = 80003
        };
        var character = new CharacterEntity(_shard, 80003);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;

        // Simulate death
        character.Alive = false;
        character.SetCharacterState(CharacterStateData.CharacterStatus.Dead, 1000);
        player.Status = IPlayer.PlayerStatus.Playing;

        Assert.False(character.Alive);
        Assert.Equal(CharacterStateData.CharacterStatus.Dead, character.Character_BaseController.CharacterStateProp.State);

        // Execute respawn
        player.Respawn();

        Assert.True(character.Alive);
        Assert.Equal(CharacterStateData.CharacterStatus.Living, character.Character_BaseController.CharacterStateProp.State);
        Assert.Equal(IPlayer.PlayerStatus.Playing, player.Status);
    }

    [Fact]
    public void LocalCharacterPersistence_MultiplayerIsolation_DoesNotCrossContaminate()
    {
        LocalCharacterPersistence.CustomStoragePath = _testDbPath;
        var repo = new CharactersRepository(_testDbPath);
        var charA = repo.CreateCharacter(new CharacterCreate
        {
            Name = "PlayerA",
            Gender = "male",
            StartClassId = 76331
        });
        var charB = repo.CreateCharacter(new CharacterCreate
        {
            Name = "PlayerB",
            Gender = "female",
            StartClassId = 76332
        });

        Assert.NotNull(charA);
        Assert.NotNull(charB);

        // Verify charA and charB load their respective records
        var loadedA = LocalCharacterPersistence.LoadCharacter(charA.CharacterGuid);
        var loadedB = LocalCharacterPersistence.LoadCharacter(charB.CharacterGuid);

        Assert.NotNull(loadedA);
        Assert.NotNull(loadedB);
        Assert.Equal("PlayerA", loadedA.Name);
        Assert.Equal("PlayerB", loadedB.Name);

        // Non-existent GUID MUST return null, NOT fall back to the active character (charB)
        var unknown = LocalCharacterPersistence.LoadCharacter(0x9999888877776600ul);
        Assert.Null(unknown);

        // Saving achievement or streak for unknown GUID must fail gracefully and NOT corrupt charA/charB
        bool achSaved = LocalCharacterPersistence.SaveAchievement(0x9999888877776600ul, 12345);
        Assert.False(achSaved);

        var reloadedA = LocalCharacterPersistence.LoadCharacter(charA.CharacterGuid);
        Assert.DoesNotContain(12345u, reloadedA!.CompletedAchievements ?? []);
    }

    [Fact]
    public void LocalCharacterPersistence_SessionSaveAndLoad_RoundTripsCoordinates()
    {
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "LifecycleChar",
            Gender = "female",
            StartClassId = 76332
        });

        Assert.NotNull(created);
        LocalCharacterPersistence.CustomStoragePath = _testDbPath;

        var targetZone = 448u;
        var targetOutpost = 17u;
        var expectedPos = new Vector3(-350.5f, -400.2f, 430.8f);
        var expectedHealth = 18000u;

        bool saved = LocalCharacterPersistence.SaveCharacterSession(
            created.CharacterGuid,
            targetZone,
            targetOutpost,
            additionalTimePlayedSecs: 600,
            expectedPos.X,
            expectedPos.Y,
            expectedPos.Z,
            expectedHealth);

        Assert.True(saved);

        var loaded = LocalCharacterPersistence.LoadCharacter(created.CharacterGuid);
        Assert.NotNull(loaded);
        Assert.Equal(targetZone, loaded.LastZoneId);
        Assert.Equal(expectedPos.X, loaded.LastPosX, 0.01f);
        Assert.Equal(expectedPos.Y, loaded.LastPosY, 0.01f);
        Assert.Equal(expectedPos.Z, loaded.LastPosZ, 0.01f);
        Assert.Equal(expectedHealth, loaded.CurrentHealth);
        Assert.True(loaded.TimePlayedSecs >= 600);
    }

    [Fact]
    public void FindClosestAvailableOutpost_WithNullOrMissingKeys_DoesNotCrash()
    {
        var netPlayer = new NetworkPlayer(new IPEndPoint(IPAddress.Loopback, 20000), 1, Serilog.Log.Logger);
        netPlayer.Init(_shard);

        // Case 1: Null zone
        uint res1 = netPlayer.FindClosestAvailableOutpost(null!, 17);
        Assert.Equal(0u, res1);

        // Case 2: Zone with no outposts in shard
        var emptyZone = new Zone { ID = 9999, DefaultOutpostId = 0 };
        uint res2 = netPlayer.FindClosestAvailableOutpost(emptyZone, 17);
        Assert.Equal(0u, res2);

        // Case 3: Target outpost does not exist in zone outposts
        var zone448 = DataUtils.GetZone(448);
        uint res3 = netPlayer.FindClosestAvailableOutpost(zone448, 999999);
        Assert.True(res3 == zone448.DefaultOutpostId || res3 == 0);

        // Case 4: Zone with null POIs
        var nullPoiZone = new Zone { ID = 448, DefaultOutpostId = 17 };
        uint res4 = netPlayer.FindClosestAvailableOutpost(nullPoiZone, 17);
        Assert.True(res4 == 17 || res4 == 0);
    }

    [Fact]
    public void Respawn_WithMissingPoisOrInvalidOutpost_FallsBackGracefully_AndAcceptsMovement()
    {
        var player = new TestPlayer(_shard)
        {
            PlayerId = 70004,
            CharacterId = 80004
        };
        var character = new CharacterEntity(_shard, 80004);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(_shard, player, character);

        // Setup zone without outposts or spawn POIs
        player.CurrentZone = new Zone { ID = 8888, DefaultOutpostId = 0 };

        // Simulate death
        character.Alive = false;
        character.SetCharacterState(CharacterStateData.CharacterStatus.Dead, 1000);
        player.Status = IPlayer.PlayerStatus.Playing;

        // Execute respawn - must not throw KeyNotFoundException
        player.Respawn();

        Assert.True(character.Alive);
        Assert.Equal(CharacterStateData.CharacterStatus.Living, character.Character_BaseController.CharacterStateProp.State);
        Assert.True((character.MovementState & 0x0400) != 0);

        // Verify movement packet is accepted after respawn
        var baseController = new BaseController();
        baseController.Init(player, player, _shard, Serilog.Log.Logger);

        var moveInput = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 200,
            PoseData = new AeroMessages.GSS.Character.MovementPoseData
            {
                ShortTime = 200,
                MovementType = AeroMessages.GSS.Character.MovementDataType.PosRotState,
                PosRotState = new AeroMessages.GSS.Character.MovementPosRotState
                {
                    Pos = new Vector3(-375.0f, -425.0f, 429.0f),
                    Rot = Quaternion.Identity,
                    MovementState = 0x1400
                }
            }
        };
        var bytes = new byte[moveInput.GetPackedSize()];
        moveInput.Pack(bytes);

        var packet = new GamePacket(default, bytes);
        baseController.MovementInput(player, player, character.EntityId, packet);

        Assert.Equal(-375.0f, character.Position.X, 0.01f);
        Assert.Equal(-425.0f, character.Position.Y, 0.01f);
        Assert.Equal(429.0f, character.Position.Z, 0.01f);
    }

    [Fact]
    public void MultiplePlayers_SimultaneousJoinAndMovement_IsolationMaintained()
    {
        var playerA = new TestPlayer(_shard)
        {
            PlayerId = 70010,
            CharacterId = 80010
        };
        var charA = new CharacterEntity(_shard, 80010) { Position = new Vector3(100f, 100f, 400f) };
        charA.SetControllingPlayer(playerA);
        playerA.CharacterEntity = charA;
        playerA.Inventory = new CharacterInventory(_shard, playerA, charA);

        var playerB = new TestPlayer(_shard)
        {
            PlayerId = 70020,
            CharacterId = 80020
        };
        var charB = new CharacterEntity(_shard, 80020) { Position = new Vector3(200f, 200f, 400f) };
        charB.SetControllingPlayer(playerB);
        playerB.CharacterEntity = charB;
        playerB.Inventory = new CharacterInventory(_shard, playerB, charB);

        _shard.EntityMan.Add(charA.EntityId, charA);
        _shard.EntityMan.Add(charB.EntityId, charB);

        playerA.Ready();
        playerB.Ready();

        Assert.True(charA.Alive);
        Assert.True(charB.Alive);

        var controllerA = new BaseController();
        controllerA.Init(playerA, playerA, _shard, Serilog.Log.Logger);
        var controllerB = new BaseController();
        controllerB.Init(playerB, playerB, _shard, Serilog.Log.Logger);

        // Player A moves to (110, 115, 401)
        var inputA = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 300,
            PoseData = new AeroMessages.GSS.Character.MovementPoseData
            {
                ShortTime = 300,
                MovementType = AeroMessages.GSS.Character.MovementDataType.PosRotState,
                PosRotState = new AeroMessages.GSS.Character.MovementPosRotState
                {
                    Pos = new Vector3(110f, 115f, 401f),
                    Rot = Quaternion.Identity,
                    MovementState = 0x1400
                }
            }
        };
        var bytesA = new byte[inputA.GetPackedSize()];
        inputA.Pack(bytesA);
        controllerA.MovementInput(playerA, playerA, charA.EntityId, new GamePacket(default, bytesA));

        // Player B moves to (250, 260, 405)
        var inputB = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 300,
            PoseData = new AeroMessages.GSS.Character.MovementPoseData
            {
                ShortTime = 300,
                MovementType = AeroMessages.GSS.Character.MovementDataType.PosRotState,
                PosRotState = new AeroMessages.GSS.Character.MovementPosRotState
                {
                    Pos = new Vector3(250f, 260f, 405f),
                    Rot = Quaternion.Identity,
                    MovementState = 0x1400
                }
            }
        };
        var bytesB = new byte[inputB.GetPackedSize()];
        inputB.Pack(bytesB);
        controllerB.MovementInput(playerB, playerB, charB.EntityId, new GamePacket(default, bytesB));

        // Assert isolated positions: no cross-talk
        Assert.Equal(110f, charA.Position.X, 0.01f);
        Assert.Equal(115f, charA.Position.Y, 0.01f);
        Assert.Equal(401f, charA.Position.Z, 0.01f);

        Assert.Equal(250f, charB.Position.X, 0.01f);
        Assert.Equal(260f, charB.Position.Y, 0.01f);
        Assert.Equal(405f, charB.Position.Z, 0.01f);

        // Disconnect Player A, ensure Player B can still move without errors
        _shard.EntityMan.Remove(charA.EntityId);
        inputB.PoseData.PosRotState.Pos = new Vector3(255f, 265f, 406f);
        inputB.Pack(bytesB);
        controllerB.MovementInput(playerB, playerB, charB.EntityId, new GamePacket(default, bytesB));

        Assert.Equal(255f, charB.Position.X, 0.01f);
        Assert.Equal(265f, charB.Position.Y, 0.01f);
        Assert.Equal(406f, charB.Position.Z, 0.01f);
    }

    [Fact]
    public void Reconnect_FullLifecycle_RestoresSavedPositionAndEnablesMovement()
    {
        LocalCharacterPersistence.CustomStoragePath = _testDbPath;
        var repo = new CharactersRepository(_testDbPath);
        var created = repo.CreateCharacter(new CharacterCreate
        {
            Name = "ReconnectChar",
            Gender = "male",
            StartClassId = 76331
        });
        Assert.NotNull(created);

        // Player played and saved at specific coordinates in Zone 448
        var savedPos = new Vector3(-350.5f, -400.2f, 430.8f);
        LocalCharacterPersistence.SaveCharacterSession(
            created.CharacterGuid,
            448,
            17,
            additionalTimePlayedSecs: 300,
            savedPos.X,
            savedPos.Y,
            savedPos.Z,
            15000);

        // Simulate reconnect
        var loaded = LocalCharacterPersistence.LoadCharacter(created.CharacterGuid);
        Assert.NotNull(loaded);
        Assert.Equal(savedPos.X, loaded.LastPosX, 0.01f);
        Assert.Equal(savedPos.Y, loaded.LastPosY, 0.01f);
        Assert.Equal(savedPos.Z, loaded.LastPosZ, 0.01f);

        var player = new TestPlayer(_shard)
        {
            PlayerId = 70030,
            CharacterId = created.CharacterGuid
        };
        var character = new CharacterEntity(_shard, created.CharacterGuid);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(_shard, player, character);
        player.CurrentZone = DataUtils.GetZone(448);
        player.CurrentSpawnPoint = new SpawnPoint { Position = new Vector3(loaded.LastPosX, loaded.LastPosY, loaded.LastPosZ) };
        character.PositionAtSpawnPoint(player.CurrentSpawnPoint);

        Assert.Equal(savedPos.X, character.Position.X, 0.01f);
        Assert.Equal(savedPos.Y, character.Position.Y, 0.01f);
        Assert.Equal(savedPos.Z, character.Position.Z, 0.01f);

        // Ready transition
        player.Ready();
        Assert.True(character.Alive);
        Assert.Equal(CharacterStateData.CharacterStatus.Living, character.Character_BaseController.CharacterStateProp.State);

        // Movement immediately operable from reconnected location
        var baseController = new BaseController();
        baseController.Init(player, player, _shard, Serilog.Log.Logger);

        var moveInput = new AeroMessages.GSS.Character.Command.MovementInput
        {
            ShortTime = 400,
            PoseData = new AeroMessages.GSS.Character.MovementPoseData
            {
                ShortTime = 400,
                MovementType = AeroMessages.GSS.Character.MovementDataType.PosRotState,
                PosRotState = new AeroMessages.GSS.Character.MovementPosRotState
                {
                    Pos = new Vector3(-345.0f, -395.0f, 431.0f),
                    Rot = Quaternion.Identity,
                    MovementState = 0x1400
                }
            }
        };
        var bytes = new byte[moveInput.GetPackedSize()];
        moveInput.Pack(bytes);

        baseController.MovementInput(player, player, character.EntityId, new GamePacket(default, bytes));

        Assert.Equal(-345.0f, character.Position.X, 0.01f);
        Assert.Equal(-395.0f, character.Position.Y, 0.01f);
        Assert.Equal(431.0f, character.Position.Z, 0.01f);
    }

    [Fact]
    public void GenericShard_RequestLogout_WithNullOrCustomZone_DoesNotThrow()
    {
        var player = new TestPlayer(_shard)
        {
            PlayerId = 70040,
            CharacterId = 80040
        };
        var character = new CharacterEntity(_shard, 80040) { Position = new Vector3(0, 0, 0) };
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;

        var genericShard = new GenericShard();
        genericShard.Init(player, player, _shard, Serilog.Log.Logger);

        // Case 1: CurrentZone is null
        player.CurrentZone = null!;
        genericShard.RequestLogout(player, player, character.EntityId, new GamePacket());

        // Case 2: CurrentZone has null POIs
        player.CurrentZone = new Zone { ID = 448, DefaultOutpostId = 17 };
        genericShard.RequestLogout(player, player, character.EntityId, new GamePacket());

        // Case 3: CharacterEntity is null
        player.CharacterEntity = null;
        genericShard.RequestLogout(player, player, 0, new GamePacket());
    }

    [Fact]
    public void BrandNewCharacterWithoutExistingLocalRecord_InitializesSuccessfullyAndEnablesMovement()
    {
        Assert.True(PIN.Tests.Audit.AuditSdb.Available);
        _ = PIN.Tests.Audit.AuditSdb.Raw;

        var player = new TestPlayer(_shard)
        {
            PlayerId = 70050,
            CharacterId = 80050
        };

        // Initialize with null/unregistered persistence
        var character = new CharacterEntity(_shard, 80050);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;

        var inventory = new CharacterInventory(_shard, player, character);
        player.Inventory = inventory;
        inventory.LoadHardcodedInventory();

        // Ensure FallbackData initializes Assault chassis 76164
        character.Load(HardcodedCharacterData.FallbackData);
        Assert.Equal(76164u, character.CurrentBattleframeSDBId);

        // Verify loadout resolution succeeds
        int loadoutId = inventory.GetLoadoutIdForChassis(character.CurrentBattleframeSDBId);
        Assert.True(loadoutId > 0);

        var refData = inventory.GetLoadoutReferenceData(loadoutId);
        Assert.NotNull(refData);

        var loadout = new CharacterLoadout(refData);
        Assert.Equal(76164u, loadout.ChassisID);
        character.ApplyLoadout(loadout);

        // Verify Ready() lifecycle unlocks movement bit and living state
        player.Ready();

        Assert.Equal(IPlayer.PlayerStatus.Playing, player.Status);
        Assert.True(character.Alive);
        Assert.Equal(CharacterStateData.CharacterStatus.Living, character.Character_BaseController.CharacterStateProp.State);
        Assert.True((character.MovementState & 0x0400) != 0);
        Assert.True(character.Character_CombatController.PermissionFlagsProp.Value.HasFlag(AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.movement));
        Assert.True(character.Character_CombatController.PermissionFlagsProp.Value.HasFlag(AeroMessages.GSS.Character.Controller.PermissionFlagsData.CharacterPermissionFlags.jetpack));
    }
}
