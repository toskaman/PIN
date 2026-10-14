using System;
using System.Numerics;
using GameServer;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Movement;
using GameServer.Systems.Aptitude.Commands.Target;
using GameServer.Systems.Combat;
using GameServer.Systems.NpcDeath;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class SkillDamageAndCameraTests
{
    [Fact]
    public void CameraTurnRate_DefaultsAndResetsToUnconstrained()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        character.SetControllingPlayer(new TestPlayer(shard));

        // 1. Verify default in BaseStatModifiers is -1.0f (unconstrained, NOT 1.0f which clamps to 1 deg/sec)
        Assert.True(character.BaseStatModifiers.TryGetValue(AptitudeStat.MaxTurnRate, out float baseVal));
        Assert.Equal(-1.0f, baseVal);

        // 2. Verify initial Character_CombatController property is -1.0f
        Assert.NotNull(character.Character_CombatController);
        Assert.Equal(-1.0f, character.Character_CombatController.MaxTurnRateProp.Value);
        Assert.Equal(1.0f, character.Character_CombatController.TurnSpeedProp.Value);

        // 3. Verify RefreshStatModifier restores -1.0f when no overrides exist
        character.RefreshStatModifier(AptitudeStat.MaxTurnRate);
        Assert.Equal(-1.0f, character.Character_CombatController.MaxTurnRateProp.Value);

        // 4. Verify adding a temporary stat modifier (e.g. Charge: MaxTurnRate * 0) locks camera to 0, then removal restores -1.0f
        var chargeModifier = new ActiveStatModifier { Stat = AptitudeStat.MaxTurnRate, Multi = 0.0f };
        character.AddStatModifier(1635056, chargeModifier);
        Assert.Equal(0.0f, character.Character_CombatController.MaxTurnRateProp.Value);

        character.RemoveStatModifier(1635056, AptitudeStat.MaxTurnRate);
        Assert.Equal(-1.0f, character.Character_CombatController.MaxTurnRateProp.Value);
    }

    [Fact]
    public void TargetConeAECommand_FiltersTargetsByAngleAndRange()
    {
        var shard = new FakeShard();
        var originCharacter = new CharacterEntity(shard, 2001)
        {
            Position = new Vector3(0, 0, 0),
            AimDirection = new Vector3(1, 0, 0), // Facing +X
        };
        shard.Entities[originCharacter.EntityId] = originCharacter;

        // Target 1: In front, 10m away (inside 60 deg cone)
        var inConeTarget = new CharacterEntity(shard, 2002)
        {
            Position = new Vector3(10, 0, 0),
        };
        shard.Entities[inConeTarget.EntityId] = inConeTarget;

        // Target 2: Behind, 10m away (outside cone)
        var behindTarget = new CharacterEntity(shard, 2003)
        {
            Position = new Vector3(-10, 0, 0),
        };
        shard.Entities[behindTarget.EntityId] = behindTarget;

        // Target 3: In front, 50m away (beyond range of 20m)
        var outOfRangeTarget = new CharacterEntity(shard, 2004)
        {
            Position = new Vector3(50, 0, 0),
        };
        shard.Entities[outOfRangeTarget.EntityId] = outOfRangeTarget;

        var context = new Context(shard, originCharacter);

        var cmdDef = new TargetConeAECommandDef
        {
            Range = 20f,
            Angle = 60f, // 60 degrees
            MaxTargets = 10,
            MinTargets = 1,
        };

        var command = new TargetConeAECommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Contains(inConeTarget, context.Targets);
        Assert.DoesNotContain(behindTarget, context.Targets);
        Assert.DoesNotContain(outOfRangeTarget, context.Targets);
    }

    [Fact]
    public void BullrushCommand_HitsForwardTargetsAndAppliesDamage()
    {
        var shard = new FakeShard();
        var damageSystem = new DamageSystem(shard.EventBus, null!, new StandardNpcDeathRules());
        shard.Damage = damageSystem;

        var charger = new CharacterEntity(shard, 3001)
        {
            Position = new Vector3(0, 0, 0),
            AimDirection = new Vector3(1, 0, 0), // Charging +X
        };
        shard.Entities[charger.EntityId] = charger;

        // Enemy in charging path, 10m ahead
        var enemyInPath = new CharacterEntity(shard, 3002)
        {
            Position = new Vector3(10, 0.5f, 0),
        };
        enemyInPath.SetMaxHealth(500, true);
        shard.Entities[enemyInPath.EntityId] = enemyInPath;

        // Enemy far off to the side (Y = 20)
        var bystander = new CharacterEntity(shard, 3003)
        {
            Position = new Vector3(10, 20, 0),
        };
        bystander.SetMaxHealth(500, true);
        shard.Entities[bystander.EntityId] = bystander;

        var context = new Context(shard, charger);

        var cmdDef = new BullrushCommandDef
        {
            Speed = 20f,
            Duration = 1000, // 1s at 20m/s = 20m distance
            ImpactEffect = 0, // Direct impact damage
        };

        var command = new BullrushCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Contains(enemyInPath, context.Targets);
        Assert.DoesNotContain(bystander, context.Targets);
        Assert.True(enemyInPath.CurrentHealth < 500, "Enemy in path should have taken damage");
        Assert.Equal(500, bystander.CurrentHealth);
    }

    [Fact]
    public void Thumper_Interaction_IsInteractableAndCanBeInteractedByPlayer()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var playerChar = new CharacterEntity(shard, 3001);
        playerChar.SetControllingPlayer(player);

        var npcOwner = new CharacterEntity(shard, 3002); // Like Aero in Copacabana
        var cmdDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = 766269,
            Health = 5000,
            CompletedAbility = 34216,
            LandedAbility = 34067,
            CalldownTimeMs = 5000,
        };

        var thumperEntity = new GameServer.Entities.Thumper.ThumperEntity(shard, 4001, 20, new Vector3(158f, 249f, 492f), npcOwner, cmdDef);
        var thumperEncounter = new GameServer.Systems.Encounters.Encounters.Thumper(shard, 5001, [npcOwner.Player], thumperEntity);
        thumperEntity.Encounter = new EncounterComponent { EncounterId = thumperEncounter.EntityId, Instance = thumperEncounter };

        // 1. In LANDING state, should NOT be interactable
        Assert.False(thumperEntity.IsInteractable());

        // 2. Transition to THUMPING state
        thumperEntity.TransitionToState(ThumperState.THUMPING);
        Assert.True(thumperEntity.IsInteractable());
        Assert.True(thumperEntity.CanBeInteractedBy(playerChar));
        Assert.Equal(6.0f, thumperEntity.Interaction.Radius);
        Assert.Equal(2000u, thumperEntity.Interaction.DurationMs);

        // 3. Player interacts: should add player to participants and transition to LEAVING
        thumperEncounter.OnInteraction(playerChar, thumperEntity);
        Assert.Contains(player, thumperEncounter.Participants);
        Assert.Equal((byte)ThumperState.LEAVING, thumperEntity.StateInfo.State);

        // 4. OnSuccess completion should execute safely without null reference exceptions
        thumperEncounter.OnSuccess();
    }

    [Fact]
    public void Ability_Charge_ExecutionAndRemoval_RestoresCameraTurnRateAndNoCombatFlags()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        character.SetControllingPlayer(new TestPlayer(shard));

        // Initial state: pitch unconstrained (-1.0f), yaw multiplier 1.0f, combat flags 0
        Assert.Equal(-1.0f, character.Character_CombatController.MaxTurnRateProp.Value);
        Assert.Equal(1.0f, character.Character_CombatController.TurnSpeedProp.Value);
        Assert.Equal((AeroMessages.GSS.Character.CombatFlagsData.CharacterCombatFlags)0, character.Character_CombatController.CombatFlagsProp.Value);

        // Simulate Ability 35366 (Charge) Effect 15456 & 15253:
        // Combat flags restrict weapon, melee, interaction
        var combatFlags = AeroMessages.GSS.Character.CombatFlagsData.CharacterCombatFlags.restrict_weapon
                        | AeroMessages.GSS.Character.CombatFlagsData.CharacterCombatFlags.restrict_melee
                        | AeroMessages.GSS.Character.CombatFlagsData.CharacterCombatFlags.restrict_interaction;
        character.AddCombatFlags(combatFlags);

        // Stat modifier 1635056 (MaxTurnRate * 0) and 1635057 (TurnSpeed * 0)
        character.AddStatModifier(1635056, new ActiveStatModifier { Stat = AptitudeStat.MaxTurnRate, Multi = 0.0f });
        character.AddStatModifier(1635057, new ActiveStatModifier { Stat = AptitudeStat.TurnSpeed, Multi = 0.0f });

        // While ability active: turn rates zeroed, flags set
        Assert.Equal(0.0f, character.Character_CombatController.MaxTurnRateProp.Value);
        Assert.Equal(0.0f, character.Character_CombatController.TurnSpeedProp.Value);
        Assert.Equal(combatFlags, character.Character_CombatController.CombatFlagsProp.Value);

        // When ability completes / effects removed:
        character.RemoveStatModifier(1635056, AptitudeStat.MaxTurnRate);
        character.RemoveStatModifier(1635057, AptitudeStat.TurnSpeed);
        character.RemoveCombatFlags(combatFlags);

        // Verification: pitch restored to -1.0f (unconstrained), yaw restored to 1.0f, combat flags clean 0
        Assert.Equal(-1.0f, character.Character_CombatController.MaxTurnRateProp.Value);
        Assert.Equal(1.0f, character.Character_CombatController.TurnSpeedProp.Value);
        Assert.Equal((AeroMessages.GSS.Character.CombatFlagsData.CharacterCombatFlags)0, character.Character_CombatController.CombatFlagsProp.Value);
    }

    [Fact]
    public void AirborneDurationCommand_GliderStatesAndGracePeriod_Passes()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        character.SetControllingPlayer(new TestPlayer(shard));
        shard.Entities[character.EntityId] = character;

        var cmdDef = new AirborneDurationCommandDef { Id = 1511096, Negate = 0 };
        var cmd = new GameServer.Systems.Aptitude.Commands.Duration.AirborneDurationCommand(cmdDef);

        var context = new Context(shard, character) { InitTime = 1000 };
        var result = new CommandResult();

        // 1. Initially grounded, but within grace period (GliderActivationTime set, < 4000ms elapsed): should PASS
        shard.CurrentTimeLong = 1500;
        character.GliderActivationTime = 1000; // pad launched at t=1000, now at t=1500 → within 4s grace
        character.IsAirborne = false;
        character.MovementStateContainer.Movestate = Movestate.Standing;
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        // 2. Gliding state (even if IsAirborne flag is false and grace period expired): should PASS
        shard.CurrentTimeLong = 6000;
        character.GliderActivationTime = 0; // clear activation time
        character.MovementStateContainer.Movestate = Movestate.Glider;
        result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.True(result.Success);

        // 3. Grounded and grace period expired (GliderActivationTime = 0 / elapsed > 4000ms): should FAIL
        character.MovementStateContainer.Movestate = Movestate.Standing;
        character.IsAirborne = false;
        result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.False(result.Success);

        // 4. Truly airborne (IsAirborne = true) after grace period: should PASS
        character.IsAirborne = true;
        result = new CommandResult();
        cmd.Execute(context, ref result);
        Assert.True(result.Success);
    }
}
