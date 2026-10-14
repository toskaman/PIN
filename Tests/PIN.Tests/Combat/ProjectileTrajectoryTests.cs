using System;
using System.Numerics;
using Xunit;

namespace PIN.Tests.Combat;

public class ProjectileTrajectoryTests
{
    private static (bool Reachable, float LowPitchDeg, float HighPitchDeg) CalculateBallisticAngles(
        float horizontalDistance,
        float deltaZ,
        float speed,
        float gravity)
    {
        var g = gravity;
        var v2 = speed * speed;
        var discriminant = (v2 * v2) - (g * ((g * horizontalDistance * horizontalDistance) + (2f * deltaZ * v2)));

        if (discriminant <= 0f)
        {
            return (false, 0f, 0f);
        }

        var tanLow = (v2 - MathF.Sqrt(discriminant)) / (g * horizontalDistance);
        var tanHigh = (v2 + MathF.Sqrt(discriminant)) / (g * horizontalDistance);

        var lowPitchDeg = MathF.Atan(tanLow) * (180f / MathF.PI);
        var highPitchDeg = MathF.Atan(tanHigh) * (180f / MathF.PI);

        return (true, lowPitchDeg, highPitchDeg);
    }

    [Fact]
    public void StandardCombat_LowArc_ProvidesDirectFlatFire_NotSkyShot()
    {
        // 20 meters, level height, 40 m/s projectile speed, 9.8 m/s^2 gravity
        var (reachable, lowPitch, highPitch) = CalculateBallisticAngles(20f, 0f, 40f, 9.8f);

        Assert.True(reachable);

        // Low arc pitch angle is a gentle ~3.5 degrees (direct-fire torso compensation)
        Assert.InRange(lowPitch, 2.5f, 4.5f);

        // High arc would have been ~86.5 degrees (the defect that fired into the clouds!)
        Assert.InRange(highPitch, 84f, 88f);
    }

    [Fact]
    public void MediumDistance_LowArc_RemainsLowAngle()
    {
        // 35 meters, 45 m/s projectile speed (e.g. Thresher / Aranha spit)
        var (reachable, lowPitch, highPitch) = CalculateBallisticAngles(35f, 0f, 45f, 9.8f);

        Assert.True(reachable);
        Assert.InRange(lowPitch, 4.0f, 7.5f);
        Assert.True(highPitch > 80f);
    }

    [Fact]
    public void TargetOnLedge_LowArc_CompensatesElevationAccurately()
    {
        // Target is 3 meters above shooter, 18 meters away
        var (reachable, lowPitch, highPitch) = CalculateBallisticAngles(18f, 3f, 40f, 9.8f);

        Assert.True(reachable);
        // Elevation pitch is ~12-16 degrees, perfectly aimed at target, not 85+ degrees into sky
        Assert.InRange(lowPitch, 10f, 18f);
    }

    [Fact]
    public void OutOfBallisticReach_IdentifiesUnreachableCleanly()
    {
        // Target is 150 meters away, projectile speed only 15 m/s -> physically unreachable
        var (reachable, _, _) = CalculateBallisticAngles(150f, 0f, 15f, 9.8f);

        Assert.False(reachable);
    }

    [Fact]
    public void NetworkPlayer_Preferences_InitializedByDefault()
    {
        var player = new GameServer.NetworkPlayer(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 12345), 1, Serilog.Log.Logger);
        Assert.NotNull(player.Preferences);
        Assert.Equal(0, player.Preferences.DebugWeapon);
    }
}
