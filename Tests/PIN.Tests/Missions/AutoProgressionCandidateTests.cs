using GameServer.StaticDB.Records.clientmissions;
using GameServer.Systems.Missions;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Round 26: the "any uncompleted mission" fallback must never hand out a mission without content.</summary>
public class AutoProgressionCandidateTests
{
    [Theory]
    [InlineData(489u)]
    [InlineData(493u)]
    [InlineData(503u)]
    [InlineData(744u)]
    [InlineData(809u)]
    [InlineData(822u)]
    [InlineData(865u)]
    public void ContentlessMissions_AreNeverAutoAssigned(uint id)
        => Assert.False(MissionService.IsAutoProgressionCandidate(new Mission { Id = id, Category = 12, Frequency = 2 }));

    [Fact]
    public void OrdinaryStoryMission_StaysACandidate()
        => Assert.True(MissionService.IsAutoProgressionCandidate(new Mission { Id = 470, Category = 12, Frequency = 1 }));
}
