using System;
using System.Collections.Generic;
using System.Numerics;

namespace GameServer.Systems.EntityManager.Spatial;

/// <summary>
///    A uniform spatial hash grid over the XY (horizontal) plane. Z is ignored for
///    bucketing purposes since entities in this game are scoped by horizontal range
///    (see <c>IEntity.GetScopeRange()</c>), not by altitude.
///
///    This is a general-purpose accelerator: instead of comparing every tracked item
///    against every query point (O(N) per query), items are bucketed into fixed-size
///    cells so a radius query only has to look at the handful of cells the query
///    circle actually overlaps.
///
///    Thread-safety: this type is NOT thread-safe. Callers that mutate/query it from
///    multiple threads must synchronize externally (the same way the rest of
///    <see cref="GameServer.Systems.EntityManager.EntityManager"/> already does for
///    its own state).
/// </summary>
/// <typeparam name="T">The type of item stored in the grid. Must support equality
/// (used as a dictionary/hashset key) so an item can be located and removed/moved.</typeparam>
public class SpatialGrid<T>
    where T : notnull
{
    private readonly float _cellSize;
    private readonly Dictionary<(long X, long Y), HashSet<T>> _cells = new();
    private readonly Dictionary<T, (long X, long Y)> _itemCells = new();

    /// <summary>
    ///    Creates a new grid.
    /// </summary>
    /// <param name="cellSize">
    ///    Width/height of a single square cell, in world units. Should be picked relative
    ///    to the typical query radius: too small and queries touch many cells (overhead),
    ///    too large and cells hold many unrelated items (defeats the purpose). A cell size
    ///    on the order of the typical scope range works well in practice.
    /// </param>
    public SpatialGrid(float cellSize)
    {
        if (cellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize), "Cell size must be positive.");
        }

        _cellSize = cellSize;
    }

    public int Count => _itemCells.Count;

    private (long X, long Y) CellOf(Vector3 position)
    {
        return ((long)Math.Floor(position.X / _cellSize), (long)Math.Floor(position.Y / _cellSize));
    }

    /// <summary>
    ///    Inserts an item at the given position. If the item is already present, it is
    ///    moved to the new position instead (so callers can treat Insert as an upsert).
    /// </summary>
    public void Insert(T item, Vector3 position)
    {
        if (_itemCells.ContainsKey(item))
        {
            Move(item, position);
            return;
        }

        var cell = CellOf(position);
        AddToCell(item, cell);
        _itemCells[item] = cell;
    }

    /// <summary>
    ///    Removes an item from the grid. No-op if the item isn't tracked.
    /// </summary>
    public void Remove(T item)
    {
        if (!_itemCells.TryGetValue(item, out var cell))
        {
            return;
        }

        RemoveFromCell(item, cell);
        _itemCells.Remove(item);
    }

    /// <summary>
    ///    Updates an item's position. If it crosses into a new cell, it is re-bucketed;
    ///    otherwise this is a cheap no-op. If the item isn't tracked yet, it is inserted.
    /// </summary>
    public void Move(T item, Vector3 newPosition)
    {
        var newCell = CellOf(newPosition);

        if (_itemCells.TryGetValue(item, out var oldCell))
        {
            if (oldCell == newCell)
            {
                return;
            }

            RemoveFromCell(item, oldCell);
        }

        AddToCell(item, newCell);
        _itemCells[item] = newCell;
    }

    /// <summary>
    ///    Returns every item whose cell overlaps the query circle. This is a broad-phase
    ///    query: it can return items slightly outside <paramref name="radius"/> (anything
    ///    in a touched cell is returned), so callers that need an exact result should
    ///    follow up with a precise distance check on the returned candidates - which is
    ///    exactly what the existing <c>ShouldBeScoped</c> distance check already does.
    /// </summary>
    public IEnumerable<T> QueryRadius(Vector3 center, float radius)
    {
        var (minX, minY) = CellOf(center - new Vector3(radius, radius, 0));
        var (maxX, maxY) = CellOf(center + new Vector3(radius, radius, 0));

        for (var x = minX; x <= maxX; x++)
        {
            for (var y = minY; y <= maxY; y++)
            {
                if (_cells.TryGetValue((x, y), out var items))
                {
                    foreach (var item in items)
                    {
                        yield return item;
                    }
                }
            }
        }
    }

    /// <summary>
    ///    Removes every item from the grid, keeping cell capacity allocated for reuse.
    /// </summary>
    public void Clear()
    {
        _cells.Clear();
        _itemCells.Clear();
    }

    private void AddToCell(T item, (long X, long Y) cell)
    {
        if (!_cells.TryGetValue(cell, out var items))
        {
            items = [];
            _cells[cell] = items;
        }

        items.Add(item);
    }

    private void RemoveFromCell(T item, (long X, long Y) cell)
    {
        if (_cells.TryGetValue(cell, out var items))
        {
            items.Remove(item);
            if (items.Count == 0)
            {
                _cells.Remove(cell);
            }
        }
    }
}
