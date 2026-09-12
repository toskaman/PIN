using System.Numerics;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Enums;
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
    public void CameraTurnRate_DefaultsAndResetsToOne()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        character.SetControllingPlayer(new TestPlayer(shard));

        // 1. Verify default in BaseStatModifiers is 1.0f (NOT 0.0f)
        Assert.True(character.BaseStatModifiers.TryGetValue(AptitudeStat.MaxTurnRate, out float baseVal));
        Assert.Equal(1.0f, baseVal);

        // 2. Verify initial Character_CombatController property is 1.0f
        Assert.NotNull(character.Character_CombatController);
        Assert.Equal(1.0f, character.Character_CombatController.MaxTurnRateProp.Value);

        // 3. Verify RefreshStatModifier restores 1.0f when no overrides exist
        character.RefreshStatModifier(AptitudeStat.MaxTurnRate);
        Assert.Equal(1.0f, character.Character_CombatController.MaxTurnRateProp.Value);

        // 4. Verify adding a temporary stat modifier and removing it restores 1.0f
        var modifier = new ActiveStatModifier { Stat = AptitudeStat.MaxTurnRate, Multi = 0.5f };
        character.AddStatModifier(1, modifier);
        Assert.Equal(0.5f, character.Character_CombatController.MaxTurnRateProp.Value);

        character.RemoveStatModifier(1, AptitudeStat.MaxTurnRate);
        Assert.Equal(1.0f, character.Character_CombatController.MaxTurnRateProp.Value);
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
}
