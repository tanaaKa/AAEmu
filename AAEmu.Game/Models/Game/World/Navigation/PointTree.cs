using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.World.Navigation;

/// <summary>
/// A fixed set of points sorted into a k-d tree, which finds the nearest one without looking at all of them
/// </summary>
public sealed class PointTree
{
    private readonly JVector[] _points;
    private readonly int[] _ids;
    private readonly byte[] _axes;

    public int Count => _points.Length;

    /// <param name="points">The points, a lookup returns the place of a point in this list</param>
    public PointTree(IReadOnlyList<JVector> points)
    {
        _points = new JVector[points.Count];
        _ids = new int[points.Count];
        _axes = new byte[points.Count];
        for (var i = 0; i < _points.Length; i++)
        {
            _points[i] = points[i];
            _ids[i] = i;
        }

        Sort(0, _points.Length);
    }

    /// <summary>
    /// The nearest point to a position
    /// </summary>
    /// <param name="position">Where to look from</param>
    /// <param name="maxDistance">Points further away than this do not count</param>
    /// <param name="firstId">Points before this place in the list do not count</param>
    /// <param name="endId">Points from this place in the list on do not count</param>
    /// <returns>The place of the point in the list, -1 when there is none</returns>
    public int Nearest(JVector position, float maxDistance = float.MaxValue, int firstId = 0, int endId = int.MaxValue)
    {
        var best = -1;
        var bestSquared = maxDistance < 1e18f ? maxDistance * maxDistance : float.MaxValue;
        Visit(0, _points.Length, position, firstId, endId, ref best, ref bestSquared);
        return best;
    }

    private void Visit(int from, int to, JVector position, int firstId, int endId, ref int best, ref float bestSquared)
    {
        while (from < to)
        {
            var middle = (from + to) / 2;
            var point = _points[middle];
            var id = _ids[middle];
            if (id >= firstId && id < endId)
            {
                var squared = (point - position).LengthSquared();
                if (squared < bestSquared)
                {
                    bestSquared = squared;
                    best = id;
                }
            }

            if (to - from == 1)
                return;

            var side = Along(position, _axes[middle]) - Along(point, _axes[middle]);
            if (side < 0f)
            {
                Visit(from, middle, position, firstId, endId, ref best, ref bestSquared);
                from = middle + 1;
            }
            else
            {
                Visit(middle + 1, to, position, firstId, endId, ref best, ref bestSquared);
                to = middle;
            }

            // The other half is only worth a look when it begins nearer than the best point so far
            if (side * side >= bestSquared)
                return;
        }
    }

    /// <summary>
    /// Splits a range at its middle point along the direction it is widest in, over and over
    /// </summary>
    private void Sort(int from, int to)
    {
        while (to - from > 1)
        {
            var min = _points[from];
            var max = min;
            for (var i = from + 1; i < to; i++)
            {
                min = JVector.Min(min, _points[i]);
                max = JVector.Max(max, _points[i]);
            }

            var size = max - min;
            var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
            var middle = (from + to) / 2;
            Select(from, to - 1, middle, axis);
            _axes[middle] = (byte)axis;
            Sort(from, middle);
            from = middle + 1;
        }
    }

    /// <summary>
    /// Moves the point that belongs at a place there, with the smaller ones before it and the greater ones after it
    /// </summary>
    private void Select(int left, int right, int place, int axis)
    {
        while (left < right)
        {
            var pivot = Along(_points[place], axis);
            var i = left;
            var j = right;
            do
            {
                while (Along(_points[i], axis) < pivot)
                    i++;
                while (pivot < Along(_points[j], axis))
                    j--;
                if (i > j)
                    continue;

                (_points[i], _points[j]) = (_points[j], _points[i]);
                (_ids[i], _ids[j]) = (_ids[j], _ids[i]);
                i++;
                j--;
            }
            while (i <= j);

            if (j < place)
                left = i;
            if (place < i)
                right = j;
        }
    }

    private static float Along(JVector point, int axis)
    {
        return axis == 0 ? point.X : axis == 1 ? point.Y : point.Z;
    }
}
