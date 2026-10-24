using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AeroMessages.GSS;
using GameServer.Entities.Character;
using GameServer.Entities.Deployable;
using GameServer.Entities.TinyObject;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.StaticDB.Records.dbcharacter;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Target;
using GameServer.Systems.Aptitude.Commands.TinyObject;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

[Collection("StaticDB")]
public class TinyObjectCommandTests : System.IDisposable
{
    private readonly PIN.Tests.TestHelpers.SdbTableGuard _sdbGuard = new();

    public void Dispose() => _sdbGuard.Dispose(); // restore the real tables (pass 9)

    [Fact]
    public void TinyObjectCreateCommand_SpawnsTinyObjectAndAddsToContainer()
    {
        SetupTestTinyObject(42);
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001)
        {
            Position = new Vector3(10f, 20f, 30f),
            HostilityInfo = new HostilityInfoData { FactionId = 1 }
        };
        shard.Entities[character.EntityId] = character;

        var context = new Context(shard, character);
        var cmdDef = new TinyObjectCreateCommandDef
        {
            Id = 1,
            Type = 42
        };

        var cmd = new TinyObjectCreateCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(character.OwnedTinyObjects);
        Assert.Single(context.Targets);

        var tiny = context.Targets.First() as TinyObjectEntity;
        Assert.NotNull(tiny);
        Assert.Equal(42u, tiny.Info.Id);
        Assert.Equal(character, tiny.Container);
        Assert.Equal(character, tiny.Owner);
        Assert.Equal(new Vector3(10f, 20f, 30f), tiny.Position);
        Assert.Equal(new Vector3(10f, 20f, 30f), tiny.Data.Position);
    }

    [Fact]
    public void TargetMyTinyObjectsCommand_PushesAllOwnedTinyObjects()
    {
        SetupTestTinyObject(42);
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        shard.Entities[character.EntityId] = character;

        var tiny1 = shard.EntityMan.SpawnTinyObject(42, new Vector3(1, 0, 0), character);
        var tiny2 = shard.EntityMan.SpawnTinyObject(42, new Vector3(2, 0, 0), character);

        var context = new Context(shard, character);
        var cmdDef = new TargetMyTinyObjectsCommandDef { Id = 2 };
        var cmd = new TargetMyTinyObjectsCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(2, context.Targets.Count);
        Assert.Contains(tiny1, context.Targets);
        Assert.Contains(tiny2, context.Targets);
    }

    [Fact]
    public void TargetTinyObjectCommand_FiltersForTinyObjects()
    {
        SetupTestTinyObject(42);
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        shard.Entities[character.EntityId] = character;

        var tiny = shard.EntityMan.SpawnTinyObject(42, new Vector3(1, 0, 0), character);
        var otherChar = new CharacterEntity(shard, 1002);

        var context = new Context(shard, character);
        context.Targets.Push(character);
        context.Targets.Push(otherChar);
        context.Targets.Push(tiny);

        var cmdDef = new TargetTinyObjectCommandDef { Id = 3 };
        var cmd = new TargetTinyObjectCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(context.Targets);
        Assert.Contains(tiny, context.Targets);
        Assert.Equal(3, context.FormerTargets.Count);
    }

    [Fact]
    public void TargetByObjectTypeCommand_FiltersTinyObjects_WhenTinyObjectFlagEnabled()
    {
        SetupTestTinyObject(42);
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        shard.Entities[character.EntityId] = character;

        var tiny = shard.EntityMan.SpawnTinyObject(42, new Vector3(1, 0, 0), character);
        var otherChar = new CharacterEntity(shard, 1002);
        var deployable = new DeployableEntity(shard, 1003, 1, 0, character);

        var context = new Context(shard, character);
        context.Targets.Push(otherChar);
        context.Targets.Push(deployable);
        context.Targets.Push(tiny);

        var cmdDef = new TargetByObjectTypeCommandDef
        {
            Id = 4,
            Tinyobject = 1,
            Character = 0,
            Deployable = 0,
            Vehicle = 0,
            FailNoTargets = 0
        };
        var cmd = new TargetByObjectTypeCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Single(context.Targets);
        Assert.Contains(tiny, context.Targets);
    }

    [Fact]
    public void TinyObjectUpdateCommand_UpdatesDataAndContainer()
    {
        SetupTestTinyObject(42);
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        shard.Entities[character.EntityId] = character;

        var tiny = shard.EntityMan.SpawnTinyObject(42, new Vector3(10, 20, 30), character);
        tiny.Position = new Vector3(50, 60, 70);

        var context = new Context(shard, character);
        context.Targets.Push(tiny);

        var cmdDef = new TinyObjectUpdateCommandDef { Id = 5 };
        var cmd = new TinyObjectUpdateCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(new Vector3(50, 60, 70), tiny.Data.Position);
    }

    [Fact]
    public void TinyObjectDestroyCommand_DestroysTinyObjectAndClearsContainer()
    {
        SetupTestTinyObject(42);
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        shard.Entities[character.EntityId] = character;

        var tiny = shard.EntityMan.SpawnTinyObject(42, new Vector3(1, 2, 3), character);
        Assert.Single(character.OwnedTinyObjects);
        Assert.True(shard.Entities.ContainsKey(tiny.EntityId));

        var context = new Context(shard, character);
        context.Targets.Push(tiny);

        var cmdDef = new TinyObjectDestroyCommandDef { Id = 6 };
        var cmd = new TinyObjectDestroyCommand(cmdDef);
        var result = default(CommandResult);
        cmd.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Empty(character.OwnedTinyObjects);
        Assert.False(shard.Entities.ContainsKey(tiny.EntityId));
    }

    [Fact]
    public void EntityManager_CharacterRemoval_CleansUpOwnedTinyObjects()
    {
        SetupTestTinyObject(42);
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        shard.Entities[character.EntityId] = character;

        var tiny1 = shard.EntityMan.SpawnTinyObject(42, new Vector3(1, 0, 0), character);
        var tiny2 = shard.EntityMan.SpawnTinyObject(42, new Vector3(2, 0, 0), character);

        Assert.Equal(2, character.OwnedTinyObjects.Count);
        Assert.True(shard.Entities.ContainsKey(tiny1.EntityId));
        Assert.True(shard.Entities.ContainsKey(tiny2.EntityId));

        shard.EntityMan.Remove(character.EntityId);

        Assert.False(shard.Entities.ContainsKey(character.EntityId));
        Assert.False(shard.Entities.ContainsKey(tiny1.EntityId));
        Assert.False(shard.Entities.ContainsKey(tiny2.EntityId));
    }

    private static void SetupTestTinyObject(uint typeId = 42)
    {
        var dict = new Dictionary<uint, TinyObject>
        {
            [typeId] = new TinyObject
            {
                Id = typeId,
                Size = 1.0f,
                Flags = 0,
                HitStatusfxId = 0,
                PfxId = 0,
                PosefileId = 0,
                SpawnPfxId = 0,
                SpawnStatusfxId = 0
            }
        };
        SDBInterface.SetTinyObjectsForTesting(dict);
    }
}
