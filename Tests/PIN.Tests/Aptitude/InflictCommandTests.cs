using System.Numerics;
using GameServer;
using GameServer.Entities.Character;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Cooldown;
using GameServer.Systems.Aptitude.Commands.Damage;
using GameServer.Systems.Combat;
using GameServer.Systems.NpcDeath;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class InflictCommandTests
{
    [Fact]
    public void InflictDamageCommand_AppliesDamageToTarget()
    {
        var shard = new FakeShard();
        var damageSystem = new DamageSystem(shard.EventBus, null!, new StandardNpcDeathRules());
        shard.Damage = damageSystem;

        var targetCharacter = new CharacterEntity(shard, 1001)
        {
            Position = new Vector3(0, 0, 0),
        };
        targetCharacter.SetMaxHealth(500, true);
        shard.Entities[targetCharacter.EntityId] = targetCharacter;

        var sourceCharacter = new CharacterEntity(shard, 1002)
        {
            Position = new Vector3(5, 0, 0),
        };
        sourceCharacter.SetMaxHealth(500, true);
        shard.Entities[sourceCharacter.EntityId] = sourceCharacter;

        var context = new Context(shard, sourceCharacter);
        context.Targets.Push(targetCharacter);

        var cmdDef = new InflictDamageCommandDef
        {
            Damagepoints = 150,
            DamagepointsRegop = 0,
            Splashrange = 0,
        };

        var command = new InflictDamageCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(350, targetCharacter.CurrentHealth);
    }

    [Fact]
    public void InflictCooldownCommand_UpdatesSlotCooldown()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 2001);
        shard.Entities[character.EntityId] = character;

        // AUDIT: MainSlot=1 (set on every SDB def) means "the ability this chain belongs to", not HUD slot 1.
        // The cooldown is stored server-side for that ability (and mirrored to the HUD slot that holds it).
        var context = new Context(shard, character) { AbilityId = 4242 };
        var cmdDef = new InflictCooldownCommandDef
        {
            LocalCooldown = 4000,
            DurationRegop = 0,
            MainSlot = 1,
        };

        var command = new InflictCooldownCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(shard.CurrentTime + 4000u, character.AbilityCooldowns[4242]);
        Assert.Equal(shard.CurrentTime, character.AbilityCooldownStarts[4242]);
    }
}
