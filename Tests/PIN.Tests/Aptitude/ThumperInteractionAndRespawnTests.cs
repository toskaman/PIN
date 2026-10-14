using System.Collections.Generic;
using System.Numerics;
using AeroMessages.GSS.Character;
using GameServer;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.Entities.Thumper;
using GameServer.Enums;
using GameServer.StaticDB.Records.apt;
using GameServer.StaticDB.Records.aptfs;
using GameServer.StaticDB.Records.customdata;
using GameServer.Systems.Aptitude;
using GameServer.Systems.Aptitude.Commands.Modifier;
using GameServer.Systems.Aptitude.Commands.SetFlags;
using GameServer.Systems.Encounters.Encounters;
using PIN.Tests.TestHelpers;
using Xunit;

namespace PIN.Tests.Aptitude;

public class ThumperInteractionAndRespawnTests
{
    [Fact]
    public void CombatFlagsCommand_UnderApplyEffect_TracksInActivesAndRemovesCleanly()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1001);
        character.SetControllingPlayer(new TestPlayer(shard));

        var context = new Context(shard, character)
        {
            ExecutionHint = ExecutionHint.ApplyEffect
        };

        var def = new CombatFlagsCommandDef
        {
            RestrictMovement = 1,
            RestrictWeapon = 1,
            RestrictSprint = 1,
            RestrictAbilities = 1
        };
        var cmd = new CombatFlagsCommand(def);
        var result = new CommandResult { Success = true };

        // 1. Execute under ApplyEffect registers into context.Actives without directly modifying flags
        cmd.Execute(context, ref result);
        Assert.True(result.Success);
        Assert.True(context.Actives.ContainsKey(cmd));
        var activeContext = context.Actives[cmd] as CombatFlagsActiveContext;
        Assert.NotNull(activeContext);
        Assert.True(activeContext.Flags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_movement));

        // 2. OnApply applies flags to character
        cmd.OnApply(context, activeContext);
        var activeFlags = character.Character_CombatController.CombatFlagsProp.Value;
        Assert.True(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_movement));
        Assert.True(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_weapon));
        Assert.True(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_sprint));
        Assert.True(activeFlags.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_abilities));

        // 3. OnRemove completely clears the flags
        cmd.OnRemove(context, activeContext);
        var clearedFlags = character.Character_CombatController.CombatFlagsProp.Value;
        Assert.Equal((CombatFlagsData.CharacterCombatFlags)0, clearedFlags);
    }

    [Fact]
    public void CombatFlags_StackMultipleCommands_RestoresPreviousFlagsOnPartialRemove()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1002);
        character.SetControllingPlayer(new TestPlayer(shard));

        // Flag A: restrict_movement
        character.AddCombatFlags(CombatFlagsData.CharacterCombatFlags.restrict_movement);
        Assert.Equal(CombatFlagsData.CharacterCombatFlags.restrict_movement, character.Character_CombatController.CombatFlagsProp.Value);

        // Flag B: restrict_weapon | restrict_sprint
        character.AddCombatFlags(CombatFlagsData.CharacterCombatFlags.restrict_weapon | CombatFlagsData.CharacterCombatFlags.restrict_sprint);
        var combined = character.Character_CombatController.CombatFlagsProp.Value;
        Assert.True(combined.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_movement));
        Assert.True(combined.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_weapon));
        Assert.True(combined.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_sprint));

        // Remove Flag A -> Flag B should persist
        character.RemoveCombatFlags(CombatFlagsData.CharacterCombatFlags.restrict_movement);
        var remaining = character.Character_CombatController.CombatFlagsProp.Value;
        Assert.False(remaining.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_movement));
        Assert.True(remaining.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_weapon));
        Assert.True(remaining.HasFlag(CombatFlagsData.CharacterCombatFlags.restrict_sprint));

        // Remove Flag B -> completely 0
        character.RemoveCombatFlags(CombatFlagsData.CharacterCombatFlags.restrict_weapon | CombatFlagsData.CharacterCombatFlags.restrict_sprint);
        Assert.Equal((CombatFlagsData.CharacterCombatFlags)0, character.Character_CombatController.CombatFlagsProp.Value);
    }

    [Fact]
    public void Respawn_ClearsCombatFlagsAndStatModifiers()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1003);
        var player = new TestPlayer(shard);
        character.SetControllingPlayer(player);

        // Simulate stuck state before death: combat flags and speed debuff
        character.AddCombatFlags(CombatFlagsData.CharacterCombatFlags.restrict_movement | CombatFlagsData.CharacterCombatFlags.restrict_abilities);
        character.AddStatModifier(1, new ActiveStatModifier { Stat = AptitudeStat.Speed, Multi = 0.6f, Add = 0.0f });

        Assert.NotEqual((CombatFlagsData.CharacterCombatFlags)0, character.Character_CombatController.CombatFlagsProp.Value);
        Assert.Equal(0.6f, character.GetCurrentStatModifierValue(AptitudeStat.Speed));

        // Perform respawn cleanup
        character.ClearAllActiveEffects();
        character.ClearAllCombatFlags();
        character.ClearAllStatModifiers();

        // Verify full restoration
        Assert.Equal((CombatFlagsData.CharacterCombatFlags)0, character.Character_CombatController.CombatFlagsProp.Value);
        Assert.Equal(1.0f, character.GetCurrentStatModifierValue(AptitudeStat.Speed));
    }

    [Fact]
    public void StatModifierCommand_Op2_CalculatesPercentCorrectly()
    {
        var shard = new FakeShard();
        var character = new CharacterEntity(shard, 1004);
        character.SetControllingPlayer(new TestPlayer(shard));

        var context = new Context(shard, character);

        // Op 2 with Value 60 (Thumper channel speed slow: 60% speed)
        var smDef = new StatModifierCommandDef
        {
            Id = 1135848,
            Stat = (ushort)AptitudeStat.Speed,
            Op = 2,
            Value = 60,
            ValueRegop = 0
        };

        var cmd = new StatModifierCommand(smDef);
        var result = new CommandResult { Success = true };

        cmd.Execute(context, ref result);
        Assert.True(result.Success);
        Assert.True(context.Actives.ContainsKey(cmd));

        cmd.OnApply(context, context.Actives[cmd]);
        Assert.True(context.StatChangelist.ContainsKey(AptitudeStat.Speed));
        var mod = context.StatChangelist[AptitudeStat.Speed];

        // Must scale by 0.01f so 60 becomes 0.6f, not 60.0f
        Assert.Equal(0.6f, mod.Multi, 0.0001f);
        Assert.Equal(0.0f, mod.Add);

        cmd.OnRemove(context, context.Actives[cmd]);
        Assert.False(context.StatChangelist.ContainsKey(AptitudeStat.Speed));
    }

    [Fact]
    public void Thumper_OnInteraction_CompletedTransitionsToLeaving()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 1005);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;

        var commandDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = 1,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 5000,
            Health = 2000,
        };

        var thumperEntity = new ThumperEntity(shard, 5002, 1, new Vector3(50, 50, 0), character, commandDef);
        thumperEntity.TransitionToState(ThumperState.COMPLETED);

        var participants = new HashSet<INetworkPlayer> { player };
        var thumper = new Thumper(shard, 6002, participants, thumperEntity);

        Assert.Equal((byte)ThumperState.COMPLETED, thumperEntity.StateInfo.State);

        thumper.OnInteraction(thumperEntity, character);

        Assert.Equal((byte)ThumperState.LEAVING, thumperEntity.StateInfo.State);
    }

    [Fact]
    public void Thumper_OnSuccess_AwardsOreAndSetsDisplayRewardsMetadata()
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 1006);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);

        var commandDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = 1,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 5000,
            Health = 2000,
        };

        var thumperEntity = new ThumperEntity(shard, 5003, 20, new Vector3(50, 50, 0), character, commandDef);
        thumperEntity.SetProgress(1.0f);

        var participants = new HashSet<INetworkPlayer> { player };
        var thumper = new Thumper(shard, 6003, participants, thumperEntity);

        uint startingOre = player.Inventory.GetResourceQuantity(30404);

        thumper.OnSuccess();

        uint endingOre = player.Inventory.GetResourceQuantity(30404);
        Assert.True(endingOre > startingOre, "Player should receive extracted ore on Thumper completion");
    }

    [Theory]
    [InlineData(3701u, 1u, 2500u, 250u, 500u)]   // Stock Personal
    [InlineData(3702u, 2u, 5000u, 400u, 1200u)]  // Personal I (Screenshot verified: 400 Capacity)
    [InlineData(3703u, 3u, 8500u, 650u, 2500u)]  // Personal II
    [InlineData(3704u, 4u, 14000u, 1000u, 4000u)]// Personal III (Screenshot verified: 1000 Capacity)
    public void Thumper_PersonalTiers_ExactOpenBetaCapacitiesAndHealth(uint beaconId, uint tier, uint expectedHp, uint expectedOre, uint expectedCrystite)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 2000 + beaconId);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);

        var commandDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = beaconId,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 5000,
            Health = 0 // Test authentic fallback
        };

        var thumperEntity = new ThumperEntity(shard, 7000 + beaconId, 0, new Vector3(50, 50, 0), character, commandDef);
        thumperEntity.SetProgress(1.0f);

        Assert.Equal(expectedHp, thumperEntity.MaxHealth);
        Assert.Equal(expectedHp, thumperEntity.CurrentHealth);

        var participants = new HashSet<INetworkPlayer> { player };
        var thumper = new Thumper(shard, 8000 + beaconId, participants, thumperEntity);

        thumper.OnSuccess();

        Assert.Equal(expectedCrystite, player.Inventory.GetResourceQuantity(10));
        Assert.Equal(expectedOre, player.Inventory.GetResourceQuantity(30404));
    }

    [Theory]
    [InlineData(3705u, 1u, 15000u, 350u, 3500u)]  // Stock Squad
    [InlineData(3706u, 2u, 28000u, 600u, 8000u)]  // Squad I
    [InlineData(3707u, 3u, 45000u, 900u, 15000u)] // Squad II (Screenshot verified: 900 Shared Capacity)
    [InlineData(3708u, 4u, 75000u, 1250u, 25000u)]// Squad III
    public void Thumper_SquadTiers_ExactOpenBetaCapacitiesAndHealth(uint beaconId, uint tier, uint expectedHp, uint expectedOre, uint expectedCrystite)
    {
        var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 3000 + beaconId);
        character.SetControllingPlayer(player);
        player.CharacterEntity = character;
        player.Inventory = new CharacterInventory(shard, player, character);

        var commandDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = beaconId,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 5000,
            Health = 0 // Test authentic fallback
        };

        var thumperEntity = new ThumperEntity(shard, 9000 + beaconId, 0, new Vector3(50, 50, 0), character, commandDef);
        thumperEntity.SetProgress(1.0f);

        Assert.Equal(expectedHp, thumperEntity.MaxHealth);
        Assert.Equal(expectedHp, thumperEntity.CurrentHealth);

        var participants = new HashSet<INetworkPlayer> { player };
        var thumper = new Thumper(shard, 10000 + beaconId, participants, thumperEntity);

        thumper.OnSuccess();

        Assert.Equal(expectedCrystite, player.Inventory.GetResourceQuantity(10));
        Assert.Equal(expectedOre, player.Inventory.GetResourceQuantity(30404));
    }

    [Fact]
    public void Thumper_CoopMultiplayer_AutoAddsNearbyDefendersToParticipants()
    {
        var shard = new FakeShard();

        // 1. Owner places thumper at (100, 100, 0)
        var ownerPlayer = new TestPlayer(shard);
        var ownerChar = new CharacterEntity(shard, 4001);
        ownerChar.Position = new Vector3(100, 100, 0);
        ownerChar.SetControllingPlayer(ownerPlayer);
        ownerPlayer.CharacterEntity = ownerChar;
        shard.Clients[ownerPlayer.SocketId] = ownerPlayer;

        var commandDef = new ResourceNodeBeaconCalldownCommandDef
        {
            ResourceNodeBeaconId = 1,
            LandedAbility = 100,
            CompletedAbility = 101,
            CalldownTimeMs = 5000,
            Health = 2000
        };

        var thumperEntity = new ThumperEntity(shard, 7001, 1, new Vector3(100, 100, 0), ownerChar, commandDef);
        thumperEntity.TransitionToState(ThumperState.THUMPING);

        // Participants initially contains only the owner
        var participants = new HashSet<INetworkPlayer> { ownerPlayer };
        var thumper = new Thumper(shard, 8001, participants, thumperEntity);

        // 2. Defender player is 25 meters away (defending nearby, <= 60m)
        var defenderPlayer = new TestPlayer(shard) { SocketId = 2 };
        var defenderChar = new CharacterEntity(shard, 4002);
        defenderChar.Position = new Vector3(125, 100, 0);
        defenderChar.SetControllingPlayer(defenderPlayer);
        defenderPlayer.CharacterEntity = defenderChar;
        shard.Clients[defenderPlayer.SocketId] = defenderPlayer;

        // 3. Bystander player is 150 meters away (too far away to participate)
        var bystanderPlayer = new TestPlayer(shard) { SocketId = 3 };
        var bystanderChar = new CharacterEntity(shard, 4003);
        bystanderChar.Position = new Vector3(250, 100, 0);
        bystanderChar.SetControllingPlayer(bystanderPlayer);
        bystanderPlayer.CharacterEntity = bystanderChar;
        shard.Clients[bystanderPlayer.SocketId] = bystanderPlayer;

        // Verify initially participants only has owner
        Assert.Single(participants);
        Assert.Contains(ownerPlayer, participants);

        // 4. Execute OnUpdate while THUMPING -> AutoEnrollNearbyDefenders triggers
        thumper.OnUpdate(1000);

        // Participants now includes owner + nearby defender, but NOT bystander
        Assert.Equal(2, thumper.Participants.Count);
        Assert.Contains(ownerPlayer, thumper.Participants);
        Assert.Contains(defenderPlayer, thumper.Participants);
        Assert.DoesNotContain(bystanderPlayer, thumper.Participants);
    }
}
