using System.Collections.Concurrent;
using System.Diagnostics;

using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.IO;
using AAEmu.Game.Models.ClientData;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// A place where bots go on board and ashore
/// </summary>
/// <param name="Stand">Dry ground somebody can walk to</param>
/// <param name="Berth">Deep water right in front of it</param>
public sealed record BotHarbor(JVector Stand, JVector Berth);

/// <summary>
/// A way over the sea from one harbor to another
/// </summary>
/// <param name="Way">The corners of the way, the last one is the berth it ends at</param>
/// <param name="Length">In meters</param>
public sealed record BotVoyage(BotHarbor From, BotHarbor To, IReadOnlyList<JVector> Way, float Length);

/// <summary>
/// What bots know of the sea of the main world. Everything is worked out on another thread, and whoever asks too early gets
/// no answer yet.
/// </summary>
public static class BotSeaChart
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Harbors are looked for this far around a place, in meters</summary>
    private const float HarborRange = 900f;

    /// <summary>Places closer together than this share their harbor, in meters</summary>
    private const float HarborGrid = 400f;

    /// <summary>The game looks for deep water up to this far in front of somebody who calls a ship, in meters</summary>
    private const float MaxBerthDistance = 40f;

    /// <summary>A ship keeps this far from the shore or the pier, in meters</summary>
    private const float ShipClearance = 12f;

    private const float MinBerthDepth = 6.5f;
    private const float MarchLength = 110f;
    private const float MarchStep = 3f;
    private const int Directions = 16;
    private const int MaxCoastSquares = 60;
    private const int MaxStands = 10;
    private const float MaxStart = 700f;
    private const int SamplesPerSquare = 8;

    private static readonly ConcurrentDictionary<(int, int), Task<BotHarbor>> s_harbors = new();
    private static readonly ConcurrentDictionary<(BotHarbor, BotHarbor), Task<BotVoyage>> s_voyages = new();

    /// <summary>One search at a time, the game needs the processors more</summary>
    private static readonly SemaphoreSlim s_turn = new(1);

    private static BotSeaGrid s_grid;
    private static int s_isBuilding;

    /// <summary>The depths, null until they have been read</summary>
    public static BotSeaGrid Grid => Volatile.Read(ref s_grid);

    /// <summary>For /bot info</summary>
    public static string Diagnostics => Grid == null
        ? "no sea chart yet"
        : $"{s_harbors.Values.Count(task => task.IsCompletedSuccessfully && task.Result != null)} harbors and "
          + $"{s_voyages.Values.Count(task => task.IsCompletedSuccessfully && task.Result != null)} ways over the sea known";

    /// <summary>
    /// Has the depths read, once
    /// </summary>
    /// <returns>True when they are there</returns>
    public static bool Prepare(WorldInstance world)
    {
        if (Grid != null)
            return true;
        if (world?.Template == null || Interlocked.Exchange(ref s_isBuilding, 1) != 0)
            return false;

        var thread = new Thread(() =>
        {
            try
            {
                var started = Stopwatch.GetTimestamp();
                var grid = Build(world.Template);
                Volatile.Write(ref s_grid, grid);
                Logger.Info($"Bots know the sea now, {grid.Width} by {grid.Height} squares read in {Stopwatch.GetElapsedTime(started).TotalSeconds:F1} s");
            }
            catch (Exception e)
            {
                Logger.Warn(e, "The sea chart for bots could not be made");
            }
        })
        {
            IsBackground = true,
            Name = "BotSeaChart",
            Priority = ThreadPriority.BelowNormal
        };
        thread.Start();
        return false;
    }

    /// <summary>
    /// The harbor somebody can walk to from a place
    /// </summary>
    /// <returns>Null when there is none or when the search still goes on</returns>
    public static BotHarbor HarborNear(WorldInstance world, JVector place)
    {
        if (Grid is not { } grid || BotTravelGraph.Get(world) is not { } map)
            return null;

        var key = ((int)(place.X / HarborGrid), (int)(place.Y / HarborGrid));
        return Answer(s_harbors.GetOrAdd(key, _ => Search(() => FindHarbor(world, grid, map, place), $"a harbor near {place.X:0} {place.Y:0}")));
    }

    /// <summary>
    /// The way between two harbors
    /// </summary>
    /// <returns>Null when there is none or when the search still goes on</returns>
    public static BotVoyage VoyageBetween(BotHarbor from, BotHarbor to)
    {
        if (Grid is not { } grid || from == to)
            return null;

        return Answer(s_voyages.GetOrAdd((from, to), _ => Search(() =>
        {
            var way = grid.FindRoute(from.Berth, to.Berth);
            return way == null ? null : new BotVoyage(from, to, way, BotTravelRules.PathLength([from.Berth, .. way]));
        }, $"a way over the sea to {to.Berth.X:0} {to.Berth.Y:0}")));
    }

    /// <summary>
    /// Has every way worked out again that is asked for from now on, after something turned up in the water
    /// </summary>
    public static void Block(JVector place)
    {
        Grid?.Block(place.X, place.Y);
        s_voyages.Clear();
    }

    private static T Answer<T>(Task<T> task) where T : class
    {
        return task.IsCompletedSuccessfully ? task.Result : null;
    }

    private static Task<T> Search<T>(Func<T> search, string what) where T : class
    {
        return Task.Run(async () =>
        {
            await s_turn.WaitAsync();
            try
            {
                return search();
            }
            catch (Exception e)
            {
                Logger.Warn(e, $"Bots could not look for {what}");
                return null;
            }
            finally
            {
                s_turn.Release();
            }
        });
    }

    #region Depths

    /// <summary>
    /// Reads the height files without keeping them, the whole map would take more memory than the game itself
    /// </summary>
    private static BotSeaGrid Build(WorldTemplate template)
    {
        const int SquaresPerCell = (int)(WorldManager.CELL_SIZE / BotSeaGrid.SquareSize);
        var grid = new BotSeaGrid(template.CellX * SquaresPerCell, template.CellY * SquaresPerCell);
        for (var cellX = 0; cellX < template.CellX; cellX++)
        for (var cellY = 0; cellY < template.CellY; cellY++)
        {
            var zoneKey = template.ZoneKeyByRegions[cellX * WorldManager.SECTORS_PER_CELL + WorldManager.SECTORS_PER_CELL / 2,
                cellY * WorldManager.SECTORS_PER_CELL + WorldManager.SECTORS_PER_CELL / 2];
            var nodes = zoneKey == 0 ? null : ReadNodes(template, cellX, cellY);
            if (nodes == null)
                continue;

            for (var x = 0; x < SquaresPerCell; x++)
            for (var y = 0; y < SquaresPerCell; y++)
                grid[cellX * SquaresPerCell + x, cellY * SquaresPerCell + y] = Depth(template, nodes, x, y);
        }

        return grid;
    }

    private static List<NodeCell> ReadNodes(WorldTemplate template, int cellX, int cellY)
    {
        var file = Path.Combine("game", "worlds", template.Name, "cells", $"{cellX:000}_{cellY:000}", "client", "terrain", "heightmap.dat");
        if (!ClientFileManager.FileExists(file))
            return null;

        using var stream = ClientFileManager.GetFileStream(file);
        if (stream == null)
            return null;

        using var reader = new BinaryReader(stream);
        var map = new Hmap();
        if (map.Read(reader, false) < 0)
            return null;

        // The order WorldCell reads them in
        var nodes = map.Nodes.OrderBy(node => node.BoxHeightmap.Min.X).ThenBy(node => node.BoxHeightmap.Min.Y).Where(node => node.pHMData.Length > 0).ToList();
        return nodes.Count == WorldManager.SECTORS_PER_CELL * WorldManager.SECTORS_PER_CELL ? nodes : null;
    }

    private static byte Depth(WorldTemplate template, List<NodeCell> nodes, int squareX, int squareY)
    {
        const int UnitsPerSquare = (int)BotSeaGrid.SquareSize / 2;
        const int Step = UnitsPerSquare / SamplesPerSquare;
        var highest = 0f;
        for (var i = 0; i < UnitsPerSquare; i += Step)
        for (var j = 0; j < UnitsPerSquare; j += Step)
        {
            var (x, y) = (squareX * UnitsPerSquare + i, squareY * UnitsPerSquare + j);
            var node = nodes[x / WorldManager.SECTOR_HMAP_RESOLUTION * WorldManager.SECTORS_PER_CELL + y / WorldManager.SECTOR_HMAP_RESOLUTION];
            highest = MathF.Max(highest, node.GetHeight((ushort)(x % WorldManager.SECTOR_HMAP_RESOLUTION), (ushort)(y % WorldManager.SECTOR_HMAP_RESOLUTION)));
        }

        return (byte)Math.Clamp(template.OceanLevel - highest, 0f, 255f);
    }

    #endregion

    #region Harbors

    private static BotHarbor FindHarbor(WorldInstance world, BotSeaGrid grid, BotTravelMap map, JVector place)
    {
        var (middleX, middleY) = BotSeaGrid.SquareOf(place.X, place.Y);
        const int Range = (int)(HarborRange / BotSeaGrid.SquareSize);
        var coast = new List<(float Distance, float X, float Y)>();
        for (var x = middleX - Range; x <= middleX + Range; x++)
        for (var y = middleY - Range; y <= middleY + Range; y++)
        {
            if (!grid.IsCoast(x, y))
                continue;
            var middle = BotSeaGrid.MiddleOf(x, y);
            coast.Add((MathF.Sqrt(MathF.Pow(middle.X - place.X, 2f) + MathF.Pow(middle.Y - place.Y, 2f)), middle.X, middle.Y));
        }

        var tried = 0;
        foreach (var (_, x, y) in coast.OrderBy(square => square.Distance).Take(MaxCoastSquares))
        {
            if (Shore(world, x, y) is not { } harbor)
                continue;
            if (IsReachable(world, map, harbor.Stand))
                return harbor;
            if (++tried >= MaxStands)
                break;
        }

        return null;
    }

    /// <summary>
    /// The nearest dry ground around a place on the water, in a straight line over the last deep water in front of it
    /// </summary>
    private static BotHarbor Shore(WorldInstance world, float x, float y)
    {
        BotHarbor best = null;
        var shortest = float.MaxValue;
        for (var direction = 0; direction < Directions; direction++)
        {
            var angle = direction * MathF.Tau / Directions;
            var (dx, dy) = (MathF.Cos(angle), MathF.Sin(angle));
            var level = world.Template.OceanLevel;
            var berthAt = 0f;
            for (var distance = MarchStep; distance <= MarchLength && distance < shortest; distance += MarchStep)
            {
                var floor = world.Template.Floor.GetFloor(x + dx * distance, y + dy * distance, level + 2f, FloorContext.Spawn);
                if (level - floor >= MinBerthDepth && berthAt >= distance - MarchStep * 1.5f)
                {
                    berthAt = distance;
                    continue;
                }

                if (floor < level + 0.3f)
                {
                    if (distance - berthAt > MaxBerthDistance)
                        break;
                    continue;
                }

                // A cliff is no place to stand
                if (floor > level + 6f || distance - berthAt > MaxBerthDistance)
                    break;

                shortest = distance;
                berthAt = MathF.Max(0f, MathF.Min(berthAt, distance - ShipClearance));
                best = new BotHarbor(new JVector(x + dx * distance, y + dy * distance, floor), new JVector(x + dx * berthAt, y + dy * berthAt, level));
                break;
            }
        }

        return best;
    }

    private static bool IsReachable(WorldInstance world, BotTravelMap map, JVector stand)
    {
        var starts = map.Nodes.Select(node => node.Position).Where(start => (start - stand).Length() <= MaxStart)
            .OrderBy(start => (start - stand).Length()).Take(2);
        return starts.Any(start => world.Template.NavMesh.Find(start, stand, true).Kind is NavRouteKind.Straight or NavRouteKind.Complete);
    }

    #endregion
}
