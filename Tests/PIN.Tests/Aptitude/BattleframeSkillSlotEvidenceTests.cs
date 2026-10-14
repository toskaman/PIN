using System;
using System.Collections.Generic;
using System.Linq;
using GameServer.Data;
using GameServer.Entities.Character;
using GameServer.StaticDB;
using PIN.Tests.Audit;
using PIN.Tests.TestHelpers;
using Xunit;
using Xunit.Abstractions;

namespace PIN.Tests.Aptitude;

/// <summary>
/// Verifies the server's starting skill slots against the exact local prod-1962
/// static DB. This intentionally does not assert that an empty slot is unlocked
/// at level one: that requires a build-matched progression oracle.
/// </summary>
[Collection("StaticDB")]
public class BattleframeSkillSlotEvidenceTests
{
    private static readonly LoadoutSlotType[] SkillSlots =
    [
        LoadoutSlotType.Ability1,
        LoadoutSlotType.Ability2,
        LoadoutSlotType.Ability3,
        LoadoutSlotType.AbilityHKM
    ];

    private readonly ITestOutputHelper _output;

    public BattleframeSkillSlotEvidenceTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void PlayableFrameStartingSkills_ResolveToRealSdbAbilityChains()
    {
        Assert.True(AuditSdb.Available, "The exact local clientdb.sd2 is required for this evidence test.");
        _ = AuditSdb.Raw;

        using var shard = new FakeShard();
        var player = new TestPlayer(shard);
        var character = new CharacterEntity(shard, 0x8866) { Player = player };
        var inventory = new CharacterInventory(shard, player, character);
        inventory.LoadHardcodedInventory();

        var failures = new List<string>();
        foreach (var (createId, chassisId) in HardcodedCharacterData.TempCharCreateLoadouts
                     .Where(entry => entry.Key >= 286 && entry.Key <= 300)
                     .OrderBy(entry => entry.Key))
        {
            if (!inventory.EnsureBattleframeLoadout(chassisId))
            {
                failures.Add($"{createId}/{chassisId}: loadout not generated");
                continue;
            }

            var loadoutId = inventory.GetLoadoutIdForChassis(chassisId);
            var loadout = inventory.GetLoadoutReferenceData(loadoutId);
            if (loadout == null)
            {
                failures.Add($"{createId}/{chassisId}: loadout not retrievable");
                continue;
            }

            var routed = new CharacterLoadout(loadout);
            var sdbDefaults = SDBUtils.GetDefaultLoadoutSlots(createId);
            var observed = new List<string>();
            foreach (var slot in SkillSlots)
            {
                var itemId = loadout.SlottedItemsPvE.GetValueOrDefault(slot);
                var slotIndex = (byte)CharacterLoadout.LoadoutToAbilitySlotMap[slot];
                Assert.Equal(itemId, routed.GetAbilityModuleIdBySlotIndex(slotIndex));
                var sdbItemId = sdbDefaults?.GetValueOrDefault((byte)slot)?.DefaultPveModule ?? 0;
                if (itemId == 0)
                {
                    observed.Add($"{slot}=EMPTY (SDB default {sdbItemId})");
                    continue;
                }

                var abilityId = SDBInterface.GetAbilityModule(itemId)?.AbilityChainId ?? 0;
                var chainId = abilityId == 0 ? 0 : SDBInterface.GetAbilityData(abilityId)?.Chain ?? 0;
                observed.Add($"{slot}={itemId}/{abilityId}/{chainId} (SDB default {sdbItemId})");
                if (chainId == 0)
                {
                    failures.Add($"{createId}/{chassisId}: {slot} item {itemId} has no executable SDB chain");
                }
            }

            _output.WriteLine($"{createId}/{chassisId}: {string.Join(", ", observed)}");
        }

        Assert.Empty(failures);
    }
}
