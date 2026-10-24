using System.Numerics;
using AeroMessages.GSS.Character.View;
using GameServer.Entities.Character;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Cooldown;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class CooldownCommandTests
{
    [Fact]
    public void InflictCooldownCommand_SetsSlotCooldownEndTime()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 2001)
        {
            Character_CombatView = new CombatView()
        };

        // AUDIT: cooldowns are now stored per ability (and category/global) instead of only in a HUD prop.
        var context = new Context(shard, character) { AbilityId = 777 };
        var cmdDef = new InflictCooldownCommandDef
        {
            Id = 1,
            MainSlot = 1,
            LocalCooldown = 5000,
            Category = 12,
            CategoryCooldown = 2000,
            GlobalCooldown = 300,
            DurationRegop = 0
        };

        var cmd = new InflictCooldownCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.True(character.AbilityCooldowns[777] >= shard.CurrentTime + 5000);
        Assert.Equal(shard.CurrentTime + 2000u, character.CategoryCooldowns[12]);
        Assert.Equal(shard.CurrentTime + 300u, character.GlobalCooldownEnd);
    }

    [Fact]
    public void ResetCooldownsCommand_ResetsAllSlotCooldownsToZero()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 2002)
        {
            Character_CombatView = new CombatView()
        };
        character.Character_CombatView.AbilityCooldownEndMs_0Prop = shard.CurrentTime + 10000;
        character.Character_CombatView.AbilityCooldownEndMs_1Prop = shard.CurrentTime + 8000;
        character.Character_CombatView.AbilityCooldownEndMs_2Prop = shard.CurrentTime + 6000;
        character.Character_CombatView.AbilityCooldownEndMs_3Prop = shard.CurrentTime + 4000;

        var context = new Context(shard, character);
        var cmdDef = new ResetCooldownsCommandDef { Id = 2 };
        var cmd = new ResetCooldownsCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(0u, character.Character_CombatView.AbilityCooldownEndMs_0Prop);
        Assert.Equal(0u, character.Character_CombatView.AbilityCooldownEndMs_1Prop);
        Assert.Equal(0u, character.Character_CombatView.AbilityCooldownEndMs_2Prop);
        Assert.Equal(0u, character.Character_CombatView.AbilityCooldownEndMs_3Prop);
    }

    [Fact]
    public void ReduceCooldownsCommand_ReducesSlotCooldownsBySpecifiedAmount()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 2003)
        {
            Character_CombatView = new CombatView()
        };
        character.Character_CombatView.AbilityCooldownEndMs_0Prop = shard.CurrentTime + 10000;
        character.Character_CombatView.AbilityCooldownEndMs_1Prop = shard.CurrentTime + 8000;

        var context = new Context(shard, character)
        {
            Register = 3000f
        };

        var cmdDef = new ReduceCooldownsCommandDef { Id = 3 };
        var cmd = new ReduceCooldownsCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(shard.CurrentTime + 7000, character.Character_CombatView.AbilityCooldownEndMs_0Prop);
        Assert.Equal(shard.CurrentTime + 5000, character.Character_CombatView.AbilityCooldownEndMs_1Prop);
    }

    [Fact]
    public void ReduceCooldownsCommand_ClampsAtCurrentTime()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 2004)
        {
            Character_CombatView = new CombatView()
        };
        character.Character_CombatView.AbilityCooldownEndMs_0Prop = shard.CurrentTime + 1000;

        var context = new Context(shard, character)
        {
            Register = 5000f
        };

        var cmdDef = new ReduceCooldownsCommandDef { Id = 4 };
        var cmd = new ReduceCooldownsCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(shard.CurrentTime, character.Character_CombatView.AbilityCooldownEndMs_0Prop);
    }
}
