using GameServer.Systems.Missions;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Round 26: the QA harness must tell timer-driven stages apart from stages the player has to act on.</summary>
public class SelfAdvancingStageTests
{
    [Theory]
    [InlineData(810u, 3u, true)]   // M07 "Activate Hologram Module": a 15 s Bathsheba line, then the row closes
    [InlineData(810u, 7u, true)]   // "Avoid EMP Arcs": Wait(8)
    [InlineData(868u, 0u, true)]   // directed Timed step
    [InlineData(868u, 3u, false)]  // directed Fight step (Aranha wave)
    [InlineData(810u, 99u, false)] // no script: never assumed self-advancing
    [InlineData(1u, 0u, false)]
    public void IsSelfAdvancingStage_MatchesTheStageScript(uint mission, uint stage, bool expected)
        => Assert.Equal(expected, MissionService.IsSelfAdvancingStage(mission, stage));
}
