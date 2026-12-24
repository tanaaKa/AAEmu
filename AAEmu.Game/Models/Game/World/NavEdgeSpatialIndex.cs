using System.Runtime.InteropServices;

using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.World;

/// <summary>
/// XY grid of navmesh edges for bounded <see cref="NavSurfaceSampler"/> queries (Greptile P2).
/// Lists an edge only in the cells it crosses, a query goes through the cells around it from the inside out.
/// </summary>
public sealed class NavEdgeSpatialIndex
{
    public const float DefaultCellSize = 8f;

    private readonly float _cellSize;
    private readonly JVector[] _nodes;
    private readonly (int A, int B)[] _edges;

    /// <summary>Where the edges of a cell begin in the list below and how many there are</summary>
    private readonly Dictionary<(int cx, int cy), (int Start, int Count)> _cells = [];
    private readonly int[] _edgesByCell;

    public int EdgeInsertions => _edgesByCell.Length;
    public int CellCount => _cells.Count;

    /// <param name="nodes">The places the edges run between</param>
    /// <param name="edges">The edges, each as the numbers of two places</param>
    /// <param name="cellSize">Length of a side of the cells, in meters</param>
    public NavEdgeSpatialIndex(JVector[] nodes, IEnumerable<(int A, int B)> edges, float cellSize = DefaultCellSize)
    {
        _cellSize = cellSize > 0f ? cellSize : DefaultCellSize;
        _nodes = nodes;
        _edges = [.. edges];

        var found = new List<((int cx, int cy) Cell, int Edge)>(_edges.Length * 3);
        for (var i = 0; i < _edges.Length; i++)
            FindCells(nodes[_edges[i].A], nodes[_edges[i].B], i, found);

        foreach (var (cell, _) in found)
            CollectionsMarshal.GetValueRefOrAddDefault(_cells, cell, out _).Count++;

        var start = 0;
        foreach (var cell in _cells.Keys)
        {
            ref var range = ref CollectionsMarshal.GetValueRefOrNullRef(_cells, cell);
            (range.Start, start) = (start, start + range.Count);
            range.Count = 0;
        }

        _edgesByCell = new int[found.Count];
        foreach (var (cell, edge) in found)
        {
            ref var range = ref CollectionsMarshal.GetValueRefOrNullRef(_cells, cell);
            _edgesByCell[range.Start + range.Count++] = edge;
        }
    }

    /// <summary>
    /// Finds the cells an edge runs through, column by column
    /// </summary>
    private void FindCells(JVector a, JVector b, int edge, List<((int cx, int cy) Cell, int Edge)> found)
    {
        if (b.X < a.X)
            (a, b) = (b, a);

        double width = (double)b.X - a.X;
        double rise = (double)b.Y - a.Y;
        for (var cx = CellOf(a.X); cx <= CellOf(b.X); cx++)
        {
            var from = width > 0d ? a.Y + rise * Math.Clamp(((double)cx * _cellSize - a.X) / width, 0d, 1d) : a.Y;
            var to = width > 0d ? a.Y + rise * Math.Clamp(((cx + 1d) * _cellSize - a.X) / width, 0d, 1d) : b.Y;
            var last = CellOf((float)Math.Max(from, to));
            for (var cy = CellOf((float)Math.Min(from, to)); cy <= last; cy++)
                found.Add(((cx, cy), edge));
        }
    }

    /// <summary>
    /// Finds the edge nearest to a place among those near its height
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="zHint">The height</param>
    /// <param name="maxVerticalSep">How far above or below it an edge may run there</param>
    /// <param name="maxXyRadius">How far to the side it may be</param>
    /// <param name="z">Height of the edge at the point nearest to the place</param>
    /// <returns>False when there is none</returns>
    public bool TryFindNearest(float x, float y, float zHint, float maxVerticalSep, float maxXyRadius, out float z)
    {
        z = 0f;
        var found = false;
        var nearestSq = maxXyRadius * maxXyRadius;
        var (centerX, centerY) = (CellOf(x), CellOf(y));
        var lastRing = (int)MathF.Ceiling(maxXyRadius / _cellSize);
        for (var ring = 0; ring <= lastRing; ring++)
        {
            if (ring > 0)
            {
                // No edge that is only in this ring of cells or further out comes nearer than its inner border
                var border = MathF.Min(
                    MathF.Min(x - (centerX - ring + 1) * _cellSize, (centerX + ring) * _cellSize - x),
                    MathF.Min(y - (centerY - ring + 1) * _cellSize, (centerY + ring) * _cellSize - y));
                if (border > 0f && border * border > nearestSq)
                    break;
            }

            for (var cx = centerX - ring; cx <= centerX + ring; cx++)
            {
                var step = ring > 0 && cx > centerX - ring && cx < centerX + ring ? ring * 2 : 1;
                for (var cy = centerY - ring; cy <= centerY + ring; cy += step)
                {
                    if (!_cells.TryGetValue((cx, cy), out var range))
                        continue;

                    foreach (var edge in _edgesByCell.AsSpan(range.Start, range.Count))
                    {
                        var (a, b) = (_nodes[_edges[edge].A], _nodes[_edges[edge].B]);

                        // Drop edges whose endpoints are on a different floor than zHint
                        if (MathF.Abs(a.Z - zHint) > maxVerticalSep && MathF.Abs(b.Z - zHint) > maxVerticalSep)
                            continue;

                        if (!NavSurfaceSampler.TryProjectOnEdgeXy(x, y, a, b, out var t, out _, out _, out var distSq))
                            continue;

                        if (distSq > nearestSq || found && distSq == nearestSq)
                            continue;

                        var edgeZ = NavSurfaceSampler.LerpEdgeZ(a, b, t);
                        if (MathF.Abs(edgeZ - zHint) > maxVerticalSep)
                            continue;

                        nearestSq = distSq;
                        z = edgeZ;
                        found = true;
                    }
                }
            }
        }

        return found;
    }

    private int CellOf(float v)
    {
        return (int)MathF.Floor(v / _cellSize);
    }
}
