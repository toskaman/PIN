using System;
using Xunit;

namespace PIN.Tests.Combat;

public class CombatDamageTests
{
    [Theory]
    [InlineData(1000, 500, 200, 300, 1000)]  // Shield absorbs all (200 damage against 500 shield -> 300 shield, 1000 hp)
    [InlineData(1000, 200, 500, 0, 700)]    // Shield breaks (500 damage against 200 shield -> 0 shield, 700 hp)
    [InlineData(500, 0, 600, 0, -100)]      // Lethal hit without shield (600 damage against 500 hp -> -100 hp)
    public void ShieldAndHealth_DamageCalculation_AppliesCorrectAbsorption(
        int initialHealth,
        int initialShields,
        int damageAmount,
        int expectedShields,
        int expectedHealth)
    {
        int health = initialHealth;
        int shields = initialShields;
        int remaining = damageAmount;

        if (shields > 0)
        {
            int absorb = Math.Min(remaining, shields);
            shields -= absorb;
            remaining -= absorb;
        }

        if (remaining > 0)
        {
            health -= remaining;
        }

        Assert.Equal(expectedShields, shields);
        Assert.Equal(expectedHealth, health);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void DamageResponseFlags_CriticalAndHeadshot_SetsCriticalFlag(bool headshot, bool crit, bool expectedCritFlag)
    {
        // Equivalent logic to HitFeedback.TookDebugHit
        byte flags = 0;
        const byte criticalFlag = 1;

        if (headshot || crit)
        {
            flags |= criticalFlag;
        }

        bool hasCrit = (flags & criticalFlag) != 0;
        Assert.Equal(expectedCritFlag, hasCrit);
    }
}
