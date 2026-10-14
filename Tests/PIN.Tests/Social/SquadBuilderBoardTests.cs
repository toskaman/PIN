using System;
using System.Text.Json;
using WebHost.ClientApi.Services;
using Xunit;

namespace PIN.Tests.Social;

/// <summary>Round 6: the Squad Builder board keeps posts and serves them in the SquadBuilder.lua shape.</summary>
public class SquadBuilderBoardTests
{
    [Fact]
    public void Posts_AreListed_Filtered_Paged_AndReplacedPerName()
    {
        var board = new SquadBuilderBoard();
        var a = board.Post("lfp", new SquadBuilderPost { Name = "Alice", Title = "Baneclaw run", Description = "Raid\\nneed healers", MinLevel = 40, MaxLevel = 45, CurrentPlayers = 3, MaxPlayers = 5 });
        board.Post("lfp", new SquadBuilderPost { Name = "Bob", Title = "Chosen strike", MinLevel = 10, MaxLevel = 20, CurrentPlayers = 1, MaxPlayers = 5 });
        board.Post("lfs", new SquadBuilderPost { Name = "Carol", Title = "Carol", Description = "any", Level = 30 });

        Assert.True(a.Id > 0);
        Assert.Equal(2, board.Query("lfp", null, null, 1, 10).TotalCount);
        Assert.Single(board.Query("lfp", 42, null, 1, 10).Results);
        Assert.Single(board.Query("lfp", null, "HEALERS", 1, 10).Results);
        Assert.Single(board.Query("lfp", null, null, 2, 1).Results);
        Assert.Single(board.Query("lfs", 33, null, 1, 10).Results);
        Assert.Empty(board.Query("lfs", 40, null, 1, 10).Results);

        // Re-posting under the same name replaces the old post (client: "SB_POST_OVERWRITE").
        var again = board.Post("lfp", new SquadBuilderPost { Name = "alice", Title = "Kanaloa", MinLevel = 40, MaxLevel = 45 });
        var (results, total) = board.Query("lfp", null, null, 1, 10);
        Assert.Equal(2, total);
        Assert.Contains(results, p => p.Id == again.Id);
        Assert.DoesNotContain(results, p => p.Id == a.Id);

        Assert.True(board.Remove("lfp", again.Id));
        Assert.False(board.Remove("lfp", again.Id));
    }

    [Fact]
    public void Posts_Expire()
    {
        var now = new DateTime(2026, 9, 28, 12, 0, 0, DateTimeKind.Utc);
        var board = new SquadBuilderBoard { Clock = () => now };
        board.Post("lfs", new SquadBuilderPost { Name = "Dan", Title = "Dan", Level = 12 });
        now = now.AddMinutes(61);
        Assert.Equal(0, board.Query("lfs", null, null, 1, 10).TotalCount);
    }

    [Fact]
    public void Controller_ReturnsTheStoredPost_WithItsId()
    {
        SquadBuilderBoard.Shared.Clear();
        var controller = new WebHost.ClientApi.Controllers.TradeController();
        var posted = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(controller.SquadBuilderPost("lfs", new SquadBuilderPost { Name = "Eve", Title = "Eve", Level = 20 }));
        var json = JsonSerializer.Serialize(posted.Value);
        Assert.Contains("\"id\":", json);
        var list = JsonSerializer.Serialize(controller.SquadBuilderList("lfs", null, null));
        Assert.Contains("\"total_count\":1", list);
        Assert.Contains("\"name\":\"Eve\"", list);
        SquadBuilderBoard.Shared.Clear();
    }
}
