using System.Linq;
using GameServer.Data;
using GameServer.StaticDB;
using Xunit;

namespace PIN.Tests.Audit;

/// <summary>AUDIT pass 10: level sync of the Power-Rating attributes and the level health bonus (retail capture 2016-11-15).</summary>
[Collection("StaticDB")]
public class Pass10FidelityTests
{
    private static float Factor(uint item, ushort attribute, int level, int effectiveLevel)
    {
        var row = SDBInterface.GetItemAttributeRange(item)[attribute];
        return PowerRatingLevelSync.Factor(row, SDBInterface.GetRootItem(item).Level, level, effectiveLevel);
    }

    [Fact]
    public void PowerRatingCurves_AreReadFromTheSdb()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        var (ability, health) = PowerRatingLevelSync.Curves();
        Assert.Equal(12.40625f, ability[40], 0.001f);
        Assert.Equal(16.10938f, ability[45], 0.001f);
        Assert.Equal(34.59375f, ability[60], 0.001f);
        Assert.Equal(60.40625f, health[40], 0.001f);
        Assert.Equal(86.1875f, health[45], 0.001f);
        Assert.Equal(173f, health[55], 0.001f);
    }

    [Fact]
    public void SyncedCharacter_UsesTheUnitAtItemLevelMinus10_CappedAtEffectiveLevelPlus15()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        // retail / PIN item value, Level 45 character at EffectiveLevel 30
        Assert.Equal(2481.901f / 4168.533f, Factor(113552, 1420, 45, 30), 0.002f); // Charge (level 50 → 40)
        Assert.Equal(402.858f / 864.485f, Factor(134616, 954, 45, 30), 0.002f);    // RC-06 Behemoth (level 60 → 45)
        Assert.Equal(3992.812f / 6768.007f, Factor(130000, 1734, 40, 30), 0.002f); // Incendiary Grenade (level 45 → 35)
        Assert.Equal(805.715f / 1343.87f, Factor(129056, 1737, 45, 30), 0.002f);   // Medical System healing (level 55 → 45)
        Assert.Equal(86.1875f / 173f, Factor(126575, 6, 45, 30), 0.002f);          // Accord Chassis health (health curve)
        Assert.Equal(1f, Factor(129056, 7, 45, 30));                            // Health Regen: not synced in retail
        Assert.Equal(1f, Factor(113552, 1420, 45, 45));                         // not synced
        Assert.Equal(1f, Factor(113552, 1420, 30, 30));
    }

    [Fact]
    public void LevelItemAttributes_AddTheEffectiveLevelHealth()
    {
        if (!AuditSdb.Available)
        {
            return;
        }

        _ = AuditSdb.Raw;
        Assert.Equal(1930f, SDBInterface.GetLevelItemAttributes(30)[6]);
        var loadout = new CharacterLoadout(new LoadoutReferenceData { LoadoutId = 1, ChassisId = 76335 });
        loadout.SetLevels(40, 30);
        Assert.Equal(100f + 1930f, loadout.ItemAttributes[6], 0.01f);
        loadout.SetLevels(40, 40);
        Assert.Equal(100f + 4120f, loadout.ItemAttributes[6], 0.01f);
    }

    [Fact]
    public void RetailCharacterStats_AllAgree()
    {
        var (match, total, _) = CharacterStatsReplayTests.Compare();
        if (total == 0)
        {
            return;
        }

        Assert.True(total >= 135 && match == total, $"character stats: {match} of {total}");
    }
}
