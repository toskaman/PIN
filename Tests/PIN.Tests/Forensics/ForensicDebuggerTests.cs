using System;
using System.IO;
using System.Linq;
using System.Numerics;
using AeroMessages.GSS.Character;
using AeroMessages.GSS.Character.Command;
using AeroMessages.GSS.Character.Controller;
using GameServer.Entities.Character;
using GameServer.Forensics;
using GameServer.Systems.MovementRelay;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Forensics;

public class ForensicDebuggerTests
{
    [Fact]
    public void FlightRecorder_RingBuffer_PreservesBoundedOrder()
    {
        var recorder = new FlightRecorder(capacity: 5);

        for (int i = 1; i <= 8; i++)
        {
            recorder.Record(new ForensicEvent
            {
                Subsystem = "Test",
                Event = $"Event {i}",
                TimestampMs = i * 1000
            });
        }

        var last = recorder.GetLast(10);
        Assert.Equal(5, last.Count);
        Assert.Equal("Event 4", last[0].Event);
        Assert.Equal("Event 5", last[1].Event);
        Assert.Equal("Event 6", last[2].Event);
        Assert.Equal("Event 7", last[3].Event);
        Assert.Equal("Event 8", last[4].Event);
    }

    [Fact]
    public void StateDiff_DetectsKeyPropertyChanges()
    {
        var before = new PlayerSnapshot
        {
            PlayerId = 12345,
            MovementState = "Walking",
            Alive = true,
            GliderActive = false,
            GliderProfileId = 0,
            MovementPermission = true,
            GliderPermission = false,
            CurrentHealth = 1000,
            MaxHealth = 1000
        };

        var after = new PlayerSnapshot
        {
            PlayerId = 12345,
            MovementState = "Glider",
            Alive = true,
            GliderActive = true,
            GliderProfileId = 4,
            MovementPermission = false,
            GliderPermission = true,
            CurrentHealth = 850,
            MaxHealth = 1000
        };

        var diff = StateDiff.Compute(before, after);

        Assert.Contains(diff.Changes, c => c.Contains("movementState: Walking → Glider"));
        Assert.Contains(diff.Changes, c => c.Contains("gliderActive: False → True"));
        Assert.Contains(diff.Changes, c => c.Contains("gliderProfileId: 0 → 4"));
        Assert.Contains(diff.Changes, c => c.Contains("movementPermission: True → False"));
        Assert.Contains(diff.Changes, c => c.Contains("gliderPermission: False → True"));
        Assert.Contains(diff.Changes, c => c.Contains("health: 1000 → 850"));
    }

    [Fact]
    public void InvariantEngine_DetectsAndRecordsViolations()
    {
        var engine = new InvariantEngine();

        var invalidSnapshot = new PlayerSnapshot
        {
            PlayerStatus = "Playing",
            Alive = true,
            MovementPermission = false, // Violation: playing & alive must have movement
            GliderActive = false,
            GliderProfileId = 0,
            GliderPermission = true, // Violation: inactive glider must not hold glider permission
            CurrentHealth = -50
        };

        engine.CheckPlayerInvariants(invalidSnapshot);

        Assert.True(engine.Violations.Count >= 2);
        Assert.Contains(engine.Violations, v => v.Rule == "PLAYING_PLAYER_HAS_MOVEMENT");
        Assert.Contains(engine.Violations, v => v.Rule == "HEALTH_NON_NEGATIVE");
    }

    [Fact]
    public void BugReport_SavesCompleteForensicPackage()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"pin_test_bugreport_{Guid.NewGuid():N}");
        try
        {
            var report = new BugReport
            {
                Title = "Test Glider Freeze",
                Description = "Simulated freeze on glider landing",
                RootCauseCategory = RootCauseCategory.ClientPhysics,
                FirstDivergence = "MovementRelay did not reset glider permission",
                PlayerBefore = new PlayerSnapshot { MovementState = "Glider", CurrentHealth = 1000 },
                PlayerAfter = new PlayerSnapshot { MovementState = "Walking", CurrentHealth = 1000 },
                FlightRecorder =
                [
                    new ForensicEvent { Subsystem = "Glider", Event = "Launch" },
                    new ForensicEvent { Subsystem = "Glider", Event = "Land" }
                ]
            };

            report.Save(tempDir);

            var bugDir = Path.Combine(tempDir, report.BugId);
            Assert.True(Directory.Exists(bugDir));
            Assert.True(File.Exists(Path.Combine(bugDir, "report.json")));
            Assert.True(File.Exists(Path.Combine(bugDir, "report.md")));
            Assert.True(File.Exists(Path.Combine(bugDir, "player_state_before.json")));
            Assert.True(File.Exists(Path.Combine(bugDir, "player_state_after.json")));
            Assert.True(File.Exists(Path.Combine(bugDir, "flight_recorder.json")));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }

    [Fact]
    public void ForensicDebugger_ExplainMovementFailure_IdentifiesStaleGliderLock()
    {
        var snap = new PlayerSnapshot
        {
            MovementPermission = false,
            GliderActive = true,
            GliderProfileId = 4
        };

        var explanation = ForensicDebugger.Instance.ExplainMovementFailure(snap);
        Assert.Contains("STALE GLIDER LOCK", explanation);
    }

    [Fact]
    public void GliderFreezeBugFix_GliderStallingOnGround_ReleasesGliderLock()
    {
        var shard = new FakeShard { ZoneId = 448 };
        var player = new TestPlayer(shard)
        {
            PlayerId = 999111,
            CharacterId = 888222,
            Status = GameServer.IPlayer.PlayerStatus.Playing
        };
        var character = new CharacterEntity(shard, player.CharacterId);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;

        // Put player into active glider state with profile 4 and glider permission
        character.SetGliderProfileId(4);
        character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider, true);
        character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.glider_hud, true);
        character.SetPermissionFlag(PermissionFlagsData.CharacterPermissionFlags.movement, false);
        character.GliderActivationTime = shard.CurrentTimeLong - 5000; // Past grace period

        Assert.Equal(4u, character.Character_CombatController.GliderProfileIdProp);
        Assert.False(character.CurrentPermissions[PermissionFlagsData.CharacterPermissionFlags.movement]);

        // Simulate incoming movement packet where character is in GliderStalling but on ground (GroundTime > 0)
        var relay = new MovementRelay(shard);
        var input = new MovementInput
        {
            ShortTime = 120,
            PoseData = new MovementPoseData
            {
                PosRotState = new MovementPosRotState
                {
                    Pos = new Vector3(-380.0f, -428.0f, 430.0f),
                    Rot = Quaternion.Identity,
                    MovementState = (short)Movestate.GliderStalling
                },
                Velocity = Vector3.Zero,
                GroundTimePositiveAirTimeNegative = 200, // Grounded!
                TimeSinceLastJump = 100
            }
        };

        relay.CharacterMovementInput(player, character, input);

        // Verify that the glider lock was released!
        Assert.Equal(0u, character.Character_CombatController.GliderProfileIdProp);
        Assert.True(character.CurrentPermissions[PermissionFlagsData.CharacterPermissionFlags.movement]);
        Assert.False(character.CurrentPermissions[PermissionFlagsData.CharacterPermissionFlags.glider]);
        Assert.False(character.CurrentPermissions[PermissionFlagsData.CharacterPermissionFlags.glider_hud]);
    }
}
