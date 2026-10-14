using System.Linq;
using System.Numerics;
using GameServer.Systems.EntityManager.Spatial;
using Xunit;

namespace PIN.Tests.Spatial;

public class SpatialGridTests
{
    [Fact]
    public void Constructor_WithNonPositiveCellSize_Throws()
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new SpatialGrid<string>(0f));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => new SpatialGrid<string>(-5f));
    }

    [Fact]
    public void Insert_ThenQueryRadius_FindsItemNearItself()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("a", new Vector3(10, 10, 0));

        var found = grid.QueryRadius(new Vector3(10, 10, 0), radius: 5f).ToList();

        Assert.Contains("a", found);
    }

    [Fact]
    public void QueryRadius_ItemFarAway_IsNotFound()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("far", new Vector3(10000, 10000, 0));

        var found = grid.QueryRadius(new Vector3(0, 0, 0), radius: 100f).ToList();

        Assert.DoesNotContain("far", found);
    }

    [Fact]
    public void QueryRadius_ItemInNeighboringCell_IsStillFound()
    {
        // cellSize 50: (49,0) and (51,0) are in adjacent cells, but only 2 units apart.
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("edge", new Vector3(51, 0, 0));

        var found = grid.QueryRadius(new Vector3(49, 0, 0), radius: 10f).ToList();

        Assert.Contains("edge", found);
    }

    [Fact]
    public void Move_ToNewCell_UpdatesQueryResults()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("mover", new Vector3(0, 0, 0));
        Assert.Contains("mover", grid.QueryRadius(new Vector3(0, 0, 0), 10f).ToList());

        grid.Move("mover", new Vector3(1000, 1000, 0));

        Assert.DoesNotContain("mover", grid.QueryRadius(new Vector3(0, 0, 0), 10f).ToList());
        Assert.Contains("mover", grid.QueryRadius(new Vector3(1000, 1000, 0), 10f).ToList());
    }

    [Fact]
    public void Move_WithinSameCell_IsCheapNoOpAndStillFound()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("item", new Vector3(5, 5, 0));

        grid.Move("item", new Vector3(6, 6, 0));

        Assert.Contains("item", grid.QueryRadius(new Vector3(6, 6, 0), 5f).ToList());
        Assert.Equal(1, grid.Count);
    }

    [Fact]
    public void Move_UntrackedItem_InsertsIt()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);

        grid.Move("new", new Vector3(1, 1, 0));

        Assert.Equal(1, grid.Count);
        Assert.Contains("new", grid.QueryRadius(new Vector3(1, 1, 0), 5f).ToList());
    }

    [Fact]
    public void Insert_SameItemTwice_MovesRatherThanDuplicates()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("dup", new Vector3(0, 0, 0));
        grid.Insert("dup", new Vector3(200, 200, 0));

        Assert.Equal(1, grid.Count);
        Assert.DoesNotContain("dup", grid.QueryRadius(new Vector3(0, 0, 0), 5f).ToList());
        Assert.Contains("dup", grid.QueryRadius(new Vector3(200, 200, 0), 5f).ToList());
    }

    [Fact]
    public void Remove_ItemNoLongerFoundByQuery()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("gone", new Vector3(0, 0, 0));

        grid.Remove("gone");

        Assert.DoesNotContain("gone", grid.QueryRadius(new Vector3(0, 0, 0), 100f).ToList());
        Assert.Equal(0, grid.Count);
    }

    [Fact]
    public void Remove_UntrackedItem_IsNoOp()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);

        grid.Remove("never-inserted");

        Assert.Equal(0, grid.Count);
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("a", new Vector3(0, 0, 0));
        grid.Insert("b", new Vector3(1000, 1000, 0));

        grid.Clear();

        Assert.Equal(0, grid.Count);
        Assert.Empty(grid.QueryRadius(new Vector3(0, 0, 0), 10000f));
    }

    [Fact]
    public void QueryRadius_MultipleItemsInSameCell_ReturnsAll()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("a", new Vector3(1, 1, 0));
        grid.Insert("b", new Vector3(2, 2, 0));
        grid.Insert("c", new Vector3(3, 3, 0));

        var found = grid.QueryRadius(new Vector3(0, 0, 0), 10f).ToList();

        Assert.Equal(3, found.Count);
        Assert.Contains("a", found);
        Assert.Contains("b", found);
        Assert.Contains("c", found);
    }

    [Fact]
    public void QueryRadius_IgnoresZAxis()
    {
        // The grid buckets on X/Y only (horizontal plane); Z (altitude) should not
        // affect whether an item is found, matching how GetScopeRange() is a purely
        // horizontal-distance check in EntityManager.ShouldBeScoped.
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("highUp", new Vector3(0, 0, 5000));

        var found = grid.QueryRadius(new Vector3(0, 0, 0), 10f).ToList();

        Assert.Contains("highUp", found);
    }

    [Fact]
    public void QueryRadius_OnEmptyGrid_ReturnsEmpty()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);

        var found = grid.QueryRadius(new Vector3(0, 0, 0), 100f).ToList();

        Assert.Empty(found);
    }

    [Fact]
    public void QueryRadius_NegativeCoordinates_WorksCorrectly()
    {
        var grid = new SpatialGrid<string>(cellSize: 50f);
        grid.Insert("negative", new Vector3(-1234.5f, -678.9f, 0));

        var found = grid.QueryRadius(new Vector3(-1234.5f, -678.9f, 0), 10f).ToList();

        Assert.Contains("negative", found);
    }

    [Fact]
    public void Insert_ManyItemsAcrossWideArea_QueryOnlyReturnsNearbyOnes()
    {
        var grid = new SpatialGrid<string>(cellSize: 100f);

        for (var i = 0; i < 200; i++)
        {
            grid.Insert($"item-{i}", new Vector3(i * 200f, 0, 0));
        }

        var found = grid.QueryRadius(new Vector3(0, 0, 0), 50f).ToList();

        Assert.Single(found);
        Assert.Equal("item-0", found[0]);
    }
}
