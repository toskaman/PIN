using System.Linq;
using GameServer.Systems.Missions;
using Xunit;

namespace PIN.Tests.Missions;

/// <summary>Round 25: every story instance plays the client's own dialogue chains (BUG-0125).</summary>
public sealed class StoryDialogScriptTests
{
    private static readonly uint[] StoryInstances = [815, 817, 495, 743, 751, 837, 810, 747, 836, 742, 838, 497, 506, 861, 862, 491, 863, 502, 1010, 507, 1045];

    [Fact]
    public void EveryStoryInstanceHasOriginalDialogue()
    {
        foreach (var mission in StoryInstances)
        {
            var scripted = MissionService.Sequences.ContainsKey(mission) ||
                           MissionService.StageDialogs.ContainsKey(mission) ||
                           MissionService.CompletionDialogs.ContainsKey(mission);
            Assert.True(scripted, $"mission {mission} has no original dialogue");
        }
    }

    [Theory]
    [InlineData(836u)]
    [InlineData(838u)]
    [InlineData(862u)]
    [InlineData(863u)]
    [InlineData(497u)]
    [InlineData(491u)]
    [InlineData(506u)]
    [InlineData(502u)]
    [InlineData(1010u)]
    [InlineData(507u)]
    [InlineData(1045u)]
    public void RemainingInstancesHaveInstanceSequences(uint mission)
    {
        Assert.True(MissionService.Sequences.TryGetValue(mission, out var rows) && rows.Count > 0);
        Assert.All(rows.Values.SelectMany(s => s.Beats), b =>
        {
            if (b.Kind == MissionService.BeatKind.Say)
            {
                Assert.InRange(b.DialogId, 40000u, 56000u);
            }
            else if (b.Kind == MissionService.BeatKind.Fight)
            {
                Assert.True(b.Count > 0 && b.Monsters is { Length: > 0 });
            }
        });
    }

    [Fact]
    public void SelfCompletingSequencesNeverShareARowWithDirectedContent()
    {
        // A self-completing sequence on a row that also has a directed timer/fight would complete the row twice.
        foreach (var (mission, rows) in MissionService.Sequences)
        {
            foreach (var (order, seq) in rows.Where(r => r.Value.CompleteStageAtEnd))
            {
                Assert.Null(MissionService.GetDirectedStep(mission, order));
            }
        }
    }

    [Fact]
    public void InstanceBossRowsAreNotCompletedBySequence()
    {
        // Rows closed by their real instance boss only play the run before it.
        foreach (var (mission, order) in new (uint, uint)[] { (497, 3), (506, 3), (491, 3), (863, 3), (502, 3), (1010, 4), (507, 3), (1045, 3) })
        {
            Assert.False(MissionService.Sequences[mission][order].CompleteStageAtEnd, $"{mission}/{order}");
        }
    }
}
