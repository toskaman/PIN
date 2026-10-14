using System;
using System.Linq;
using System.Numerics;
using GameServer;
using GameServer.Entities;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using GameServer.StaticDB.Records.customdata.Encounters;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Races;

public class GliderChallengeTests
{
    [Fact]
    public void AllNineGliderChallenges_HaveDefinitionsAndRegistrarDeployables()
    {
        uint[] expectedRegistrars = [2525, 2526, 2527, 2528, 2529, 2530, 2531, 2532, 2533];
        uint[] expectedMissions = [673, 674, 675, 676, 677, 678, 679, 680, 681];

        for (int i = 0; i < expectedRegistrars.Length; i++)
        {
            var registrarId = expectedRegistrars[i];
            var missionId = expectedMissions[i];

            var def = CustomDBInterface.GetGliderChallengeByRegistrar(registrarId);
            Assert.NotNull(def);
            Assert.Equal(registrarId, def.RegistrarDeployableId);
            Assert.Equal(missionId, def.MissionId);
            Assert.True(def.TimeLimitMs > 0);
            Assert.True(def.GoldTimeMs < def.SilverTimeMs);
            Assert.True(def.SilverTimeMs < def.BronzeTimeMs);
            Assert.True(def.BronzeTimeMs <= def.TimeLimitMs);
        }
    }

    [Fact]
    public void SpawnDeployable_GliderRegistrar_WiredWithInteractionAndEncounter()
    {
        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        shard.EntityMan = entityMan;

        var deployable = entityMan.SpawnDeployable(2525, new Vector3(185f, 275f, 493f), Quaternion.Identity);
        Assert.NotNull(deployable);
        Assert.NotNull(deployable.Interaction);
        Assert.Equal(InteractionType.GenericHold, deployable.Interaction.Type);
        Assert.NotNull(deployable.Encounter);
        Assert.NotNull(deployable.Encounter.SpawnDef);

        var gliderDef = Assert.IsType<GliderChallengeDef>(deployable.Encounter.SpawnDef);
        Assert.Equal(2525u, gliderDef.RegistrarDeployableId);
        Assert.Equal(673u, gliderDef.MissionId);
    }

    [Fact]
    public void GliderChallenge_OnProximity_AwardsGoldTierRewardsAndCompletes()
    {
        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        shard.EntityMan = entityMan;

        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10001, null) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);
        shard.Entities[character.EntityId] = character;

        var def = CustomDBInterface.GetGliderChallengeByRegistrar(2525);
        Assert.NotNull(def);

        var challengeGuid = shard.GetNextGuid();
        var challenge = new GliderChallenge(shard, challengeGuid, player, def);
        shard.Encounters[challengeGuid] = challenge;

        // Player starts with 0 XP and 0 doubloons
        Assert.Equal(0u, character.ProgressionXp);
        Assert.Equal(0u, player.Inventory.GetResourceQuantity(77324));

        // Trigger finish line proximity
        var finishLine = shard.Entities.Values.OfType<GameServer.Entities.AreaVisualData.AreaVisualDataEntity>().FirstOrDefault();
        Assert.NotNull(finishLine);

        challenge.OnProximity(finishLine, player);

        // Within gold threshold -> 3000 XP awarded (advancing Level 1 -> 2 if SDB progression loaded, or 3000 XP without SDB), 2 Mustang Doubloons (item 77324), Crystite awarded
        Assert.True(character.ProgressionXp == 3000u || (character.CurrentLevel >= 2 && character.ProgressionXp == 0u));
        Assert.Equal(2u, player.Inventory.GetResourceQuantity(77324));
        Assert.True(player.Inventory.GetResourceQuantity(10) >= 50);

        // Encounter cleanup
        Assert.DoesNotContain(challengeGuid, shard.Encounters.Keys);
        Assert.DoesNotContain(finishLine.EntityId, shard.Entities.Keys);
    }

    [Fact]
    public void GliderChallenge_OnTimeOut_FailsAndCleansUp()
    {
        var shard = new FakeShard();
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        shard.EntityMan = entityMan;

        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 10001, null) { Player = player };
        player.CharacterEntity = character;
        player.Inventory = new GameServer.Data.CharacterInventory(shard, player, character);
        shard.Entities[character.EntityId] = character;

        var def = CustomDBInterface.GetGliderChallengeByRegistrar(2526);
        Assert.NotNull(def);

        var challengeGuid = shard.GetNextGuid();
        var challenge = new GliderChallenge(shard, challengeGuid, player, def);
        shard.Encounters[challengeGuid] = challenge;

        var finishLine = shard.Entities.Values.OfType<GameServer.Entities.AreaVisualData.AreaVisualDataEntity>().FirstOrDefault();
        Assert.NotNull(finishLine);

        // Timeout triggers failure
        challenge.OnTimeOut();

        // 0 XP, cleaned up
        Assert.Equal(0u, character.ProgressionXp);
        Assert.DoesNotContain(challengeGuid, shard.Encounters.Keys);
        Assert.DoesNotContain(finishLine.EntityId, shard.Entities.Keys);
    }

    [Fact]
    public void SpawnDeployable_RaceTerminal820_WiredWithInteractionAndEncounter()
    {
        var shard = new FakeShard { ZoneId = 448 };
        var entityMan = new GameServer.Systems.EntityManager.EntityManager(shard);
        shard.EntityMan = entityMan;

        var deployable = entityMan.SpawnDeployable(820, new Vector3(164.5f, 252.0f, 491.8f), Quaternion.Identity);
        Assert.NotNull(deployable);
        Assert.NotNull(deployable.Interaction);
        Assert.Equal(InteractionType.GenericHold, deployable.Interaction.Type);
        Assert.NotNull(deployable.Encounter);
        Assert.NotNull(deployable.Encounter.SpawnDef);

        var raceDef = Assert.IsType<LgvRaceDef>(deployable.Encounter.SpawnDef);
        Assert.Equal(448u, raceDef.ZoneId);
        Assert.True(raceDef.Id > 0);
    }
}
