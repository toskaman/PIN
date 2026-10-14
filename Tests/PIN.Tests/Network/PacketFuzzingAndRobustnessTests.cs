using System;
using System.Collections.Generic;
using System.Numerics;
using AeroMessages.Common;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Event;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.Packets;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Serilog;
using Shared.Udp;
using Xunit;

namespace PIN.Tests.Network;

public class PacketFuzzingAndRobustnessTests
{
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;
    private readonly ILogger _logger;

    public PacketFuzzingAndRobustnessTests()
    {
        _logger = new LoggerConfiguration().CreateLogger();
        _shard = new FakeShard();
        _player = new TestPlayer(_shard);
        _character = new CharacterEntity(_shard, 2001)
        {
            Position = new Vector3(100, 200, 10),
            Player = _player,
        };
        _player.CharacterEntity = _character;
        _player.Inventory = new CharacterInventory(_shard, _player, _character);
    }

    [Fact]
    public void NetworkClient_HandlePacket_TruncatedData_DoesNotThrow()
    {
        var dummyEndpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 12345);

        // 0-byte packet
        var zeroPacket = new Packet(dummyEndpoint, Array.Empty<byte>());
        _player.HandlePacket(zeroPacket.PacketData, zeroPacket);

        // 1-byte packet
        var oneByte = new byte[] { 0x01 };
        var onePacket = new Packet(dummyEndpoint, oneByte);
        _player.HandlePacket(onePacket.PacketData, onePacket);

        // 2-byte packet with length 0
        var twoByte = new byte[] { 0x00, 0x00 };
        var twoPacket = new Packet(dummyEndpoint, twoByte);
        _player.HandlePacket(twoPacket.PacketData, twoPacket);

        // Packet claiming length larger than available payload
        var corruptLen = new byte[] { 0x00, 0x50, 0x01, 0x02 };
        var corruptPacket = new Packet(dummyEndpoint, corruptLen);
        _player.HandlePacket(corruptPacket.PacketData, corruptPacket);

        Assert.True(true, "Truncated packets handled cleanly without throwing exceptions");
    }

    [Fact]
    public void NetworkClient_HandlePacket_InvalidChannel_DoesNotThrow()
    {
        var dummyEndpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 12345);

        // Header with channel = 3 (UnreliableGss) but header length smaller than headerSize
        var smallHeader = new byte[] { 0x03, 0x00 };
        var packet = new Packet(dummyEndpoint, smallHeader);
        _player.HandlePacket(packet.PacketData, packet);

        Assert.True(true);
    }

    [Fact]
    public void Channel_HandlePacket_ResendCountOverflow_SafelyIgnored()
    {
        var channel = _player.NetChannels[ChannelType.ReliableGss];

        // Create a GamePacketHeader with ResendCount = 7 (exceeds _xorByte.Length = 3)
        // Bit structure of GamePacketHeader:
        // Channel: 2 bits
        // ResendCount: 3 bits (0b111 = 7)
        // IsSplit: 1 bit
        // Length: 10 bits
        var header = new GamePacketHeader(0b00_111_0_0000000100);
        var payload = new byte[] { 0x00, 0x01, 0xAA, 0xBB };
        var packet = new GamePacket(header, payload);

        channel.HandlePacket(packet);

        // Process should not crash with IndexOutOfRangeException
        channel.Process(System.Threading.CancellationToken.None);

        Assert.True(true, "ResendCount overflow handled without crashing");
    }

    [Fact]
    public void Channel_HandlePacket_SplitPacketsDuplicateSeq_DoesNotThrow()
    {
        var channel = _player.NetChannels[ChannelType.ReliableGss];

        // IsSplit = 1, length = 6
        var splitHeader = new GamePacketHeader(0b00_000_1_0000000110);
        var seq1Payload = new byte[] { 0x00, 0x01, 0x10, 0x20, 0x30, 0x40 };

        var packet1 = new GamePacket(splitHeader, seq1Payload);
        var packet2Duplicate = new GamePacket(splitHeader, seq1Payload);

        channel.HandlePacket(packet1);
        channel.HandlePacket(packet2Duplicate);

        // Process should not throw ArgumentException: An item with the same key has already been added
        channel.Process(System.Threading.CancellationToken.None);

        Assert.True(true, "Duplicate split packet handled without key collision exception");
    }

    [Fact]
    public void CharacterEntity_SetPoseData_ExcessiveVelocity_ClampedToMax()
    {
        var pose = new MovementPoseData
        {
            ShortTime = 100,
            Velocity = new Vector3(300, 0, 0), // Speedhack velocity
            PosRotState = new MovementPosRotState
            {
                Pos = new Vector3(105, 200, 10),
                Rot = Quaternion.Identity,
                MovementState = 0,
            }
        };

        _character.SetPoseData(pose, 100);

        Assert.True(_character.Velocity.Length() <= CharacterEntity.MaxAuthoritativeVelocity + 0.01f,
            $"Velocity {_character.Velocity.Length()} should be clamped to {CharacterEntity.MaxAuthoritativeVelocity}");
    }

    [Fact]
    public void CharacterEntity_SetPoseData_NaNOrInfinity_Rejected()
    {
        var initialPos = _character.Position;

        var nanPose = new MovementPoseData
        {
            ShortTime = 101,
            Velocity = new Vector3(float.NaN, 0, 0),
            PosRotState = new MovementPosRotState
            {
                Pos = new Vector3(float.PositiveInfinity, float.NaN, 0),
                Rot = Quaternion.Identity,
                MovementState = 0,
            }
        };

        _character.SetPoseData(nanPose, 101);

        Assert.Equal(initialPos, _character.Position);
        Assert.Equal(Vector3.Zero, _character.Velocity);
    }

    [Fact]
    public void CharacterEntity_SetPoseData_StalePoseAfterServerTeleport_IsIgnoredUntilArrival()
    {
        var destination = new Vector3(100, 20, 30);
        _character.BeginServerTeleport(destination); // as TeleportServerCommand does
        _character.Position = destination;

        MovementPoseData Pose(Vector3 pos, ushort time) => new()
        {
            ShortTime = time,
            MovementType = MovementDataType.PosRotState,
            Velocity = Vector3.Zero,
            PosRotState = new MovementPosRotState { Pos = pos, Rot = Quaternion.Identity, MovementState = 0 },
        };

        // Sent by the client before it applied the ForcedMovement: still at the old place, 6 m away.
        _character.SetPoseData(Pose(new Vector3(94, 20, 30), 110), 110);
        Assert.Equal(destination, _character.Position);
        Assert.True(_character.IsTeleporting);

        // The client has landed at the destination: accepted, teleport done.
        var landed = new Vector3(100.5f, 20, 29.8f);
        _character.SetPoseData(Pose(landed, 111), 111);
        Assert.Equal(landed, _character.Position);
        Assert.False(_character.IsTeleporting);
    }

    [Fact]
    public void CharacterEntity_SetPoseData_ExcessiveTeleportStep_ClampedToMaxDistance()
    {
        var initialPos = new Vector3(10, 20, 30);
        _character.Position = initialPos;
        _character.IsTeleporting = false;

        var farPose = new MovementPoseData
        {
            ShortTime = 102,
            Velocity = Vector3.Zero,
            PosRotState = new MovementPosRotState
            {
                Pos = new Vector3(500, 20, 30), // 490m instant teleport
                Rot = Quaternion.Identity,
                MovementState = 0,
            }
        };

        _character.SetPoseData(farPose, 102);

        var dist = Vector3.Distance(initialPos, _character.Position);
        Assert.True(dist <= CharacterEntity.MaxTeleportStepDistance + 0.01f,
            $"Distance {dist} should be clamped to {CharacterEntity.MaxTeleportStepDistance}");
    }

    [Fact]
    public void Thumper_OnSuccess_AwardsCrystiteAndSendsDisplayRewards()
    {
        var commandDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = 1,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 5000,
            Health = 2000,
        };

        var thumperEntity = new ThumperEntity(_shard, 5001, 1, new Vector3(50, 50, 0), _character, commandDef);
        thumperEntity.SetProgress(1.0f);

        var participants = new HashSet<INetworkPlayer> { _player };
        var thumper = new Thumper(_shard, 6001, participants, thumperEntity);

        // Player starting Crystite
        uint startingCrystite = _player.Inventory.GetResourceQuantity(10);

        thumper.OnSuccess();

        uint endingCrystite = _player.Inventory.GetResourceQuantity(10);
        Assert.True(endingCrystite > startingCrystite, "Participants should receive extracted Crystite on Thumper completion");
    }
}
