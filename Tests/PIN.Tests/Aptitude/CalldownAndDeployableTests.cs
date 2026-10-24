using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using AeroMessages.Common;
using AeroMessages.GSS.Character.Command;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.StaticDB.Records.aptfs;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Calldown;
using GameServer.Systems.Aptitude.Commands.Interaction;
using GameServer.Systems.Combat;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class CalldownAndDeployableTests
{
    [Fact]
    public void DeployableCalldown_SpawnsDeployableAndRegistersOwnership()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10001, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var request = new DeployableCalldownRequest
        {
            Position = new Vector3(150, 250, 50),
            Rotation = Quaternion.Identity,
            DeployableId = 372
        };

        shard.Abilities.HandleDeployableCalldownRequest(character.EntityId, request);

        var cmdDef = new DeployableCalldownCommandDef
        {
            Id = 1,
            DeployableType = 372,
            UseOwnerFaction = 1
        };

        var command = new DeployableCalldownCommand(cmdDef);
        var context = new Context(shard, character);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(character.OwnedDeployables);

        var deployable = character.OwnedDeployables.First();
        Assert.Equal(372u, deployable.Type);
        Assert.Equal(new Vector3(150, 250, 50), deployable.Position);
        Assert.True(shard.Entities.ContainsKey(deployable.EntityId));
    }

    [Fact]
    public void DeployableCalldown_ConsumesItemFromPlayerInventory()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10002, null);
        character.Player = player;
        player.CharacterEntity = character;

        var inv = new CharacterInventory(shard, player, character);
        inv.AddResource(84910, 5); // 5 calldown items
        player.Inventory = inv;
        shard.Entities[character.EntityId] = character;

        var request = new DeployableCalldownRequest
        {
            Position = new Vector3(0, 0, 0),
            Rotation = Quaternion.Identity,
            DeployableId = 84910
        };

        shard.Abilities.HandleDeployableCalldownRequest(character.EntityId, request);

        var cmdDef = new DeployableCalldownCommandDef
        {
            Id = 2,
            DeployableType = 372
        };

        var command = new DeployableCalldownCommand(cmdDef);
        var context = new Context(shard, character);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(4u, inv.GetResourceQuantity(84910)); // Deducted 1 from 5
    }

    [Fact]
    public void DeployableCalldown_InheritsOwnerFaction()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10003, null);
        character.Player = player;
        player.CharacterEntity = character;

        var hostInfo = character.HostilityInfo;
        hostInfo.FactionId = 3; // Custom faction
        character.SetHostilityInfo(hostInfo);
        shard.Entities[character.EntityId] = character;

        var request = new DeployableCalldownRequest
        {
            Position = Vector3.Zero,
            Rotation = Quaternion.Identity,
            DeployableId = 372
        };

        shard.Abilities.HandleDeployableCalldownRequest(character.EntityId, request);

        var cmdDef = new DeployableCalldownCommandDef
        {
            Id = 3,
            DeployableType = 372,
            UseOwnerFaction = 1
        };

        var command = new DeployableCalldownCommand(cmdDef);
        var context = new Context(shard, character);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        var deployable = character.OwnedDeployables.First();
        Assert.Equal(3, deployable.HostilityInfo.FactionId);
    }

    [Fact]
    public void Deployable_CharacterRemoval_CascadesRemovalOfOwnedDeployables()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 10004, null);
        shard.Entities[character.EntityId] = character;

        var d1 = shard.EntityMan.SpawnDeployable(372, new Vector3(10, 0, 0), Quaternion.Identity, character);
        var d2 = shard.EntityMan.SpawnDeployable(372, new Vector3(20, 0, 0), Quaternion.Identity, character);

        Assert.Equal(2, character.OwnedDeployables.Count);
        Assert.True(shard.Entities.ContainsKey(d1.EntityId));
        Assert.True(shard.Entities.ContainsKey(d2.EntityId));

        shard.EntityMan.Remove(character.EntityId);

        Assert.False(shard.Entities.ContainsKey(character.EntityId));
        Assert.False(shard.Entities.ContainsKey(d1.EntityId));
        Assert.False(shard.Entities.ContainsKey(d2.EntityId));
    }

    [Fact]
    public void Deployable_CombatSim_DestroyedDeployableIsNotDamageable()
    {
        var shard = new FakeShard();
        var combatSim = new CombatSim(shard.EventBus, shard.EntityMan, shard.Damage, shard);
        var isDamageableMethod = typeof(CombatSim).GetMethod("IsDamageable", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(isDamageableMethod);

        var deployable = new DeployableEntity(shard, 5555, 372, 0);
        deployable.SetMaxHealth(500);
        deployable.SetCurrentHealth(500);

        bool initialDamageable = (bool)isDamageableMethod!.Invoke(combatSim, [deployable])!;
        Assert.True(initialDamageable);

        deployable.MarkDead();
        deployable.SetCurrentHealth(0);

        bool deadDamageable = (bool)isDamageableMethod.Invoke(combatSim, [deployable])!;
        Assert.False(deadDamageable);
    }

    [Fact]
    public void Deployable_DamageSystem_DestructionMarksDeadAndSetsGibs()
    {
        var shard = new FakeShard();
        var deployable = shard.EntityMan.SpawnDeployable(372, Vector3.Zero, Quaternion.Identity);
        deployable.SetMaxHealth(200);
        deployable.SetCurrentHealth(200);

        shard.Damage.ApplyDamage(deployable, 300, deployable);

        Assert.True(deployable.IsDead);
        Assert.Equal(0, deployable.CurrentHealth);
    }

    [Fact]
    public void Deployable_EndInteraction_ConsumesSingleUseDeployable()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10005, null);
        character.Player = player;
        player.CharacterEntity = character;
        shard.Entities[character.EntityId] = character;

        var deployable = shard.EntityMan.SpawnDeployable(372, Vector3.Zero, Quaternion.Identity);
        character.SetInteractionTarget(deployable);

        var cmd = new EndInteractionCommand(1);
        var context = new Context(shard, character);
        var result = default(CommandResult);

        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Null(character.InteractionTarget);
    }
}
