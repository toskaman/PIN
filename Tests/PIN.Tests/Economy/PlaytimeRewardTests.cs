using AeroMessages.GSS.Character.Controller;
using GameServer.Systems.Economy;
using Xunit;

namespace PIN.Tests.Economy;

/// <summary>BUG-0154: playtime reward timer states.</summary>
public class PlaytimeRewardTests
{
    [Fact]
    public void FreshCharacter_GetsStageZeroReadyNow_AndRespawnKeepsTheTimer()
    {
        var started = PlaytimeReward.OnSpawn(default, 1000);
        Assert.Equal(TimedDailyRewardData.TimedDailyRewardState.STARTED, started.State);
        Assert.Equal(0, started.Stage);
        Assert.Equal(1000u, started.CountdownToTime);

        var later = PlaytimeReward.AfterCommit(0, 5000);
        Assert.Equal(1, later.Stage);
        Assert.Equal(5000u + PlaytimeReward.StageDelayMs, later.CountdownToTime);
        Assert.Equal(later, PlaytimeReward.OnSpawn(later, 9000));
    }

    [Fact]
    public void Relog_ResumesTodaysStage_InsteadOfRestarting()
    {
        var now = new System.DateTime(2026, 11, 11, 12, 0, 0, System.DateTimeKind.Utc);
        PlaytimeReward.Remember(424242, 0, now);
        var resumed = PlaytimeReward.OnSpawn(default, 100, 424242, now.AddMinutes(5));
        Assert.Equal(1, resumed.Stage);
        Assert.Equal(TimedDailyRewardData.TimedDailyRewardState.STARTED, resumed.State);
        Assert.InRange(resumed.CountdownToTime, 100u + 9 * 60 * 1000, 100u + 10 * 60 * 1000);

        var nextDay = PlaytimeReward.OnSpawn(default, 100, 424242, now.AddDays(1));
        Assert.Equal(0, nextDay.Stage);
    }

    [Fact]
    public void LastStage_EndsIdle()
    {
        var done = PlaytimeReward.AfterCommit(PlaytimeReward.MaxStage, 1);
        Assert.Equal(TimedDailyRewardData.TimedDailyRewardState.IDLE, done.State);
        Assert.Equal(done, PlaytimeReward.OnSpawn(done, 2));
    }
}
