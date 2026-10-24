using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Damage;
using GameServer.Systems.Aptitude.Commands.Movement;
using PIN.Tests.TestHelpers;
using Serilog;
using WebHost.ClientApi.Characters;
using WebHost.ClientApi.Characters.Models;
using Xunit;

namespace PIN.Tests.Combat;

public class MitigationAndTetherTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FakeShard _shard;
    private readonly TestPlayer _player;
    private readonly CharacterEntity _character;
    private readonly CharacterInventory _inventory;

    public MitigationAndTetherTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "PIN_MitigationTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _shard = new FakeShard();
        _player = new TestPlayer();
        _character = new CharacterEntity(_shard, 1001);
        _character.SetMaxHealth(1000, true);
        _character.Position = new Vector3(0, 0, 0);

        _inventory = new CharacterInventory(_shard, _player, _character);
        _character.Player = _player;
        _player.CharacterEntity = _character;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch
        {
            // Ignored in cleanup
        }
    }

    [Fact]
    public void DamageMitigation_DefaultMultiplier_ReturnsOne()
    {
        float multZero = SDBInterface.GetDamageMitigationMultiplier(0, 0);
        Assert.Equal(1.0f, multZero);

        byte respId = _character.GetDamageResponseId();
        Assert.Equal(0, respId);
    }

    [Fact]
    public void DamageMitigation_ModifyDamageByTargetResponse_UpdatesRegister()
    {
        var context = new Context(_shard, _character)
        {
            Register = 200f,
        };
        context.Targets.Push(_character);

        var cmdDef = new ModifyDamageByTargetDamageResponseCommandDef { Id = 1 };
        var command = new ModifyDamageByTargetDamageResponseCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.True(context.Register > 0f);
    }

    [Fact]
    public void MovementTether_TargetBeyondTargetRange_PullsCloser()
    {
        var target = new CharacterEntity(_shard, 1002)
        {
            Position = new Vector3(20, 0, 0),
        };

        var context = new Context(_shard, _character);
        context.Targets.Push(target);

        var cmdDef = new MovementTetherCommandDef
        {
            TargetRange = 5f,
            MaxRange = 50f,
            MaxVelocity = 20f,
        };

        var command = new MovementTetherCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.True(target.Position.X < 20f, "Target should have been pulled closer towards initiator at X=0");
    }

    [Fact]
    public void MovementTether_TargetWithinTargetRange_DoesNotMove()
    {
        var target = new CharacterEntity(_shard, 1003)
        {
            Position = new Vector3(3, 0, 0),
        };

        var context = new Context(_shard, _character);
        context.Targets.Push(target);

        var cmdDef = new MovementTetherCommandDef
        {
            TargetRange = 5f,
            MaxRange = 50f,
            MaxVelocity = 20f,
        };

        var command = new MovementTetherCommand(cmdDef);
        var result = default(CommandResult);

        command.Execute(context, ref result);

        Assert.True(result.Success);
        Assert.Equal(3f, target.Position.X);
    }

    [Fact]
    public void CharacterInventory_ConsumeItem_DeductsFromInventory()
    {
        _inventory.CreateItem(766269);
        _inventory.CreateItem(766269);
        Assert.True(_inventory.HasItem(766269));

        bool consumedFirst = _inventory.ConsumeItem(766269, 1);
        Assert.True(consumedFirst);
        Assert.True(_inventory.HasItem(766269));

        bool consumedSecond = _inventory.ConsumeItem(766269, 1);
        Assert.True(consumedSecond);
        Assert.False(_inventory.HasItem(766269));

        bool consumedThird = _inventory.ConsumeItem(766269, 1);
        Assert.False(consumedThird);
    }

    [Fact]
    public void CharacterInventory_ConsumeItemOrResource_DeductsResources()
    {
        _inventory.AddResource(10, 500); // Crystite
        Assert.Equal(500u, _inventory.GetResourceQuantity(10));

        bool consumed = _inventory.ConsumeItemOrResource(10, 150);
        Assert.True(consumed);
        Assert.Equal(350u, _inventory.GetResourceQuantity(10));

        bool overConsumed = _inventory.ConsumeItemOrResource(10, 1000);
        Assert.False(overConsumed);
        Assert.Equal(350u, _inventory.GetResourceQuantity(10));
    }

    [Fact]
    public void CharactersRepository_ConsumeBagItem_RemovesAndPersists()
    {
        var customPath = Path.Combine(_tempDir, "custom_chars.json");
        var repo = new CharactersRepository(customPath);

        var character = repo.CreateCharacter(new CharacterCreate
        {
            Name = "TetherHero",
            VoiceSet = 1,
            Gender = "male",
        });

        Assert.NotNull(character);
        ulong guid = (ulong)character.CharacterGuid;

        var bagItem = new Items
        {
            ItemId = 99001,
            ItemSdbId = 76331,
            OwnerGuid = guid,
            CharacterGuid = guid,
        };
        repo.AddBagItem(guid, bagItem);

        var bag = repo.GetBag(guid);
        Assert.Contains(bag.Items.Cast<Items>(), i => i.ItemSdbId == 76331);

        bool consumed = repo.ConsumeBagItem(guid, 76331, 1);
        Assert.True(consumed);

        var bagAfter = repo.GetBag(guid);
        Assert.DoesNotContain(bagAfter.Items.Cast<Items>(), i => i.ItemSdbId == 76331);

        bool consumedAgain = repo.ConsumeBagItem(guid, 76331, 1);
        Assert.False(consumedAgain);
    }
}
