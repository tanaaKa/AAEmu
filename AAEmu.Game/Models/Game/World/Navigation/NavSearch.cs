using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.World.Navigation;

/// <summary>
/// The working memory of one route search, kept for the next one. Holds the nodes reached so far, a table to find them
/// again and a binary heap that hands out the most promising one first.
/// </summary>
internal sealed class NavSearch
{
    /// <summary>
    /// One end of a gap that the way leads through
    /// </summary>
    /// <param name="Place">How far to the side the way may go</param>
    /// <param name="Corner">What is there, a corner of something in the way when it lies away from the place</param>
    internal readonly record struct GapEnd(JVector Place, JVector Corner);

    internal struct Node
    {
        public NavBlock Block;
        public int Index;
        public int Parent;

        /// <summary>Place in the heap, -1 once the node is done</summary>
        public int HeapPlace;

        /// <summary>Length of the way here</summary>
        public float Cost;

        /// <summary>The length of the way here and of the straight line from here to the goal</summary>
        public float Estimate;

        /// <summary>Where the way comes in</summary>
        public JVector Place;

        /// <summary>The ends of the gap the way comes in through, seen in walking direction</summary>
        public GapEnd Left;
        public GapEnd Right;

        public readonly bool IsIndoor => Index >= Block.GroundCount;
    }

    private const int NoNode = -1;

    private int[] _table = new int[4096];
    private int[] _tableRound = new int[4096];
    private int[] _heap = new int[1024];
    private int _round;
    private int _heapCount;
    private JVector _goal;
    private float _maxCost;

    internal Node[] Nodes { get; private set; } = new Node[1024];
    internal int Count { get; private set; }

    /// <summary>The finished node that came nearest to the goal</summary>
    internal int Nearest { get; private set; }

    internal List<(GapEnd Left, GapEnd Right, bool IsIndoor)> Gaps { get; } = [];
    internal List<int> Chain { get; } = [];

    internal void Begin(JVector goal, float maxCost)
    {
        _goal = goal;
        _maxCost = maxCost;
        _round++;
        _heapCount = 0;
        Count = 0;
        Nearest = NoNode;
    }

    /// <summary>
    /// Notes a way to a node, when it is the first or a shorter one
    /// </summary>
    internal void Reach(NavBlock block, int index, int parent, JVector place, GapEnd left, GapEnd right, float cost)
    {
        var estimate = cost + Flat(place, _goal);
        if (estimate > _maxCost)
            return;

        var slot = Slot(block, index);
        int found;
        if (_tableRound[slot] == _round)
        {
            found = _table[slot];
            if (Nodes[found].HeapPlace < 0 || Nodes[found].Estimate <= estimate)
                return;
        }
        else
        {
            if ((Count + 1) * 2 > _table.Length)
            {
                GrowTable();
                slot = Slot(block, index);
            }

            if (Count == Nodes.Length)
            {
                var nodes = Nodes;
                Array.Resize(ref nodes, Count * 2);
                Nodes = nodes;
            }

            found = Count++;
            _table[slot] = found;
            _tableRound[slot] = _round;
            if (_heapCount == _heap.Length)
                Array.Resize(ref _heap, _heapCount * 2);
            Nodes[found].HeapPlace = _heapCount++;
        }

        ref var node = ref Nodes[found];
        node.Block = block;
        node.Index = index;
        node.Parent = parent;
        node.Cost = cost;
        node.Estimate = estimate;
        node.Place = place;
        node.Left = left;
        node.Right = right;
        MoveUp(node.HeapPlace, found);
    }

    /// <summary>
    /// Notes a way to a node that leads through a single point
    /// </summary>
    internal void Reach(NavBlock block, int index, int parent, JVector place, float cost)
    {
        var end = new GapEnd(place, place);
        Reach(block, index, parent, place, end, end, cost);
    }

    /// <summary>
    /// Whether the best way to a node is already known
    /// </summary>
    internal bool IsDone(NavBlock block, int index)
    {
        var slot = Slot(block, index);
        return _tableRound[slot] == _round && Nodes[_table[slot]].HeapPlace < 0;
    }

    /// <summary>
    /// Takes out the node with the shortest estimated way
    /// </summary>
    internal bool TryTakeNext(out int next)
    {
        next = NoNode;
        if (_heapCount == 0)
            return false;

        next = _heap[0];
        var last = _heap[--_heapCount];
        if (_heapCount > 0)
            MoveDown(0, last);

        ref var node = ref Nodes[next];
        node.HeapPlace = NoNode;
        if (Nearest < 0 || node.Estimate - node.Cost < Nodes[Nearest].Estimate - Nodes[Nearest].Cost)
            Nearest = next;
        return true;
    }

    private void MoveUp(int place, int node)
    {
        var estimate = Nodes[node].Estimate;
        while (place > 0)
        {
            var above = (place - 1) / 2;
            if (Nodes[_heap[above]].Estimate <= estimate)
                break;

            _heap[place] = _heap[above];
            Nodes[_heap[place]].HeapPlace = place;
            place = above;
        }

        _heap[place] = node;
        Nodes[node].HeapPlace = place;
    }

    private void MoveDown(int place, int node)
    {
        var estimate = Nodes[node].Estimate;
        while (true)
        {
            var below = place * 2 + 1;
            if (below >= _heapCount)
                break;

            if (below + 1 < _heapCount && Nodes[_heap[below + 1]].Estimate < Nodes[_heap[below]].Estimate)
                below++;
            if (Nodes[_heap[below]].Estimate >= estimate)
                break;

            _heap[place] = _heap[below];
            Nodes[_heap[place]].HeapPlace = place;
            place = below;
        }

        _heap[place] = node;
        Nodes[node].HeapPlace = place;
    }

    private int Slot(NavBlock block, int index)
    {
        var mask = _table.Length - 1;
        var slot = (int)((uint)(block.Id * 7919 + index) * 2654435761u >> 8) & mask;
        while (_tableRound[slot] == _round && (Nodes[_table[slot]].Index != index || Nodes[_table[slot]].Block != block))
            slot = (slot + 1) & mask;
        return slot;
    }

    private void GrowTable()
    {
        _table = new int[_table.Length * 2];
        _tableRound = new int[_table.Length];
        for (var i = 0; i < Count; i++)
        {
            var slot = Slot(Nodes[i].Block, Nodes[i].Index);
            _table[slot] = i;
            _tableRound[slot] = _round;
        }
    }

    internal static float Flat(JVector a, JVector b)
    {
        var (dx, dy) = (a.X - b.X, a.Y - b.Y);
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
