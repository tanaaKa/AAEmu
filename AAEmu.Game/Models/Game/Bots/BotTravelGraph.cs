using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.World;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The travel map of the main world, made once from what the server has loaded: where quest givers, merchants,
/// auctioneers and mailboxes stand and where carriages and airships stop. A client knows all of this from its
/// map; the bots get it from the spawners and the transport routes.
/// </summary>
public static class BotTravelGraph
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Name of the doodad function that opens the mailbox window</summary>
    private const string MailboxFuncType = "DoodadFuncNaviOpenMailbox";

    /// <summary>Points kept along a transport route are about this far apart, in meters</summary>
    private const float ViaSpacing = 40f;

    /// <summary>A route whose points are mostly higher than this above the ground is flown, in meters</summary>
    private const float AirborneHeight = 12f;

    /// <summary>How fast a transport goes when its template does not say, same sum as Transfer.GoToPath</summary>
    private const float TransferBaseSpeed = 1.6f;

    /// <summary>What getting back to the ground after a flight counts for, in seconds</summary>
    private const float DescendSeconds = 40f;

    private static readonly TimeSpan s_retryEmpty = TimeSpan.FromMinutes(1);

    private static BotTravelMap s_map;
    private static DateTime s_nextBuild;
    private static int s_building;
    private static string s_summary = "not made yet";

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: what the travel map holds</summary>
    public static string Diagnostics => s_summary;

    /// <summary>
    /// The travel map of a world
    /// </summary>
    /// <returns>Null for any world but the main one, and while the main world has nothing to put on a map yet</returns>
    public static BotTravelMap Get(WorldInstance world)
    {
        if (world == null || !ReferenceEquals(world, WorldManager.Instance.MainWorld))
            return null;

        var map = Volatile.Read(ref s_map);
        if (map != null)
            return map;

        var now = DateTime.UtcNow;
        if (now < s_nextBuild || Interlocked.Exchange(ref s_building, 1) != 0)
            return null;

        // Made on a thread of its own, reading the terrain for it takes long enough to stall every bot.
        // Callers go without a map until it is there.
        s_nextBuild = now + s_retryEmpty;
        Task.Run(() =>
        {
            try
            {
                var built = Build(world);
                if (built.Nodes.Count == 0)
                    s_summary = "nothing found to put on the map, trying again in a minute";
                else
                    Volatile.Write(ref s_map, built);
            }
            catch (Exception e)
            {
                Logger.Warn(e, "Bot travel map could not be made, trying again in a minute");
            }
            finally
            {
                Volatile.Write(ref s_building, 0);
            }
        });

        return null;
    }

    private static BotTravelMap Build(WorldInstance world)
    {
        var points = new List<BotTravelPoint>();
        var merchants = 0;
        var auctioneers = 0;
        var givers = 0;
        var mailboxes = 0;

        // NPCs, by what their template says they are
        var questGivers = BotQuestCatalog.GetGivers(world);
        var spawners = world.SpawnManager?.GetAllSpawners();
        if (spawners != null)
        {
            var seen = new HashSet<uint>();
            foreach (var spawner in spawners.OrderBy(entry => entry.Key).SelectMany(entry => entry.Value))
            {
                var where = spawner.Position;
                if (where == null)
                    continue;

                var position = new JVector(where.X, where.Y, where.Z);
                seen.Clear();
                seen.Add(spawner.UnitId);
                foreach (var member in spawner.SpawnableNpcs)
                    seen.Add(member.MemberId);

                foreach (var templateId in seen)
                {
                    if (templateId == 0)
                        continue;

                    var template = NpcManager.Instance.GetTemplate(templateId);
                    if (template == null)
                        continue;

                    var faction = (uint)template.FactionId;
                    if (template.Merchant)
                    {
                        points.Add(new BotTravelPoint(position, BotTravelPurpose.Merchant, 0, templateId, faction));
                        merchants++;
                    }

                    if (template.Auctioneer)
                    {
                        points.Add(new BotTravelPoint(position, BotTravelPurpose.Auction, 0, templateId, faction));
                        auctioneers++;
                    }

                    if (questGivers != null && questGivers.TryGetValue(templateId, out var quests) && quests.Count > 0)
                    {
                        // One point for the lowest and one for the highest quest, that gives the place its level range
                        points.Add(new BotTravelPoint(position, BotTravelPurpose.QuestHub, quests.Min(quest => quest.Level), templateId, faction));
                        points.Add(new BotTravelPoint(position, BotTravelPurpose.QuestHub, quests.Max(quest => quest.Level), templateId, faction));
                        givers++;
                    }
                }
            }
        }

        // Mailboxes are doodads, known by the function that opens the mail window
        var doodadSpawners = world.SpawnManager?.GetAllDoodadSpawners();
        if (doodadSpawners != null)
        {
            var isMailbox = new Dictionary<uint, bool>();
            foreach (var spawner in doodadSpawners.OrderBy(spawner => spawner.Id))
            {
                var where = spawner.Position;
                if (where == null || spawner.UnitId == 0)
                    continue;

                if (!isMailbox.TryGetValue(spawner.UnitId, out var mailbox))
                    isMailbox[spawner.UnitId] = mailbox = IsMailbox(spawner.UnitId);
                if (!mailbox)
                    continue;

                points.Add(new BotTravelPoint(new JVector(where.X, where.Y, where.Z), BotTravelPurpose.Mail, 0, spawner.UnitId));
                mailboxes++;
            }
        }

        // Stops of carriages and airships
        var hops = new List<(BotTransferHop Hop, float Speed, bool Airborne)>();
        var transfers = world.TransferManager?.GetTransfers();
        var routes = 0;
        if (transfers != null)
        {
            var seenTemplates = new HashSet<uint>();
            foreach (var transfer in transfers.OrderBy(transfer => transfer.TemplateId))
            {
                if (transfer.Template == null || transfer.Routes == null || transfer.Routes.Count == 0 || !seenTemplates.Add(transfer.TemplateId))
                    continue;

                var segments = transfer.Routes.OrderBy(route => route.Key)
                    .Select(route => (IReadOnlyList<JVector>)route.Value.Select(p => new JVector(p.X, p.Y, p.Z)).ToList())
                    .ToList();
                var speed = MathF.Max(1f, transfer.Template.PathSmoothing + TransferBaseSpeed);
                var airborne = IsAirborne(world, segments);
                routes++;

                foreach (var hop in BotTravelRules.TransferHops(segments, ViaSpacing))
                {
                    hops.Add((hop, speed, airborne));
                    points.Add(new BotTravelPoint(hop.From, BotTravelPurpose.TransferStop, 0, transfer.TemplateId));
                    points.Add(new BotTravelPoint(hop.To, BotTravelPurpose.TransferStop, 0, transfer.TemplateId));
                }
            }
        }

        // Stops of the transports bots get on, one point each
        var boarding = new List<(BotTransferLine Line, int FirstPoint)>();
        if (Config.TravelRides)
        {
            foreach (var line in BotTransfers.Load(world))
            {
                boarding.Add((line, points.Count));
                foreach (var stop in line.Schedule.Stops)
                    points.Add(new BotTravelPoint(OnGround(world, stop.Position), BotTravelPurpose.TransferStop, 0, line.Id));
            }
        }

        var firstBoarding = boarding.Count > 0 ? boarding[0].FirstPoint : points.Count;
        var nodes = BotTravelRules.Cluster(points, Config.TravelClusterRadius, out var nodeOfPoint);

        // The ends of the carriage roads went in before them, two for each road and in the order of the roads
        var links = new List<BotTravelLink>();
        var walkOptions = new BotTravelOptions
        {
            WalkSpeed = Config.RunSpeed,
            MountSpeed = Config.MountSpeed,
            CanMount = Config.Mounts,
            MountMinDistance = Config.MountMinDistance,
            MountOverheadSeconds = BotTraveller.MountOverheadSeconds
        };
        var firstStop = firstBoarding - hops.Count * 2;
        var flown = 0;
        for (var i = 0; i < hops.Count; i++)
        {
            var (hop, speed, airborne) = hops[i];
            var from = nodeOfPoint[firstStop + i * 2];
            var to = nodeOfPoint[firstStop + i * 2 + 1];
            if (from == to)
                continue;

            if (Config.TravelTransferTeleport)
            {
                links.Add(new BotTravelLink(from, to, BotTravelLegKind.Transfer, Config.TravelTransferWaitSeconds + hop.Length / speed, hop.Via));
            }
            else if (airborne)
            {
                // Cannot be walked, and bots cannot board
                flown++;
            }
            else
            {
                // Walked along the road the carriage takes, in either direction
                var seconds = BotTravelRules.MoveSeconds(hop.Length, walkOptions, out _);
                links.Add(new BotTravelLink(from, to, BotTravelLegKind.Transfer, seconds, hop.Via));
                links.Add(new BotTravelLink(to, from, BotTravelLegKind.Transfer, seconds, hop.Via.Reverse().ToList()));
            }
        }

        // From every stop of a transport to every other one
        var rides = 0;
        foreach (var (line, firstPoint) in boarding)
        {
            for (var from = 0; from < line.Schedule.Stops.Count; from++)
            {
                for (var to = 0; to < line.Schedule.Stops.Count; to++)
                {
                    var (start, end) = (nodeOfPoint[firstPoint + from], nodeOfPoint[firstPoint + to]);
                    if (start == end)
                        continue;

                    var seconds = line.Schedule.RideSeconds(from, to) + (line.IsAirship ? DescendSeconds : 0f);
                    links.Add(new BotTravelLink(start, end, BotTravelLegKind.Ride, seconds, null, new BotTravelRide(line.Id, from, to)));
                    rides++;
                }
            }
        }

        var hubs = nodes.Count(node => node.Purposes.HasFlag(BotTravelPurpose.QuestHub));
        s_summary = $"{nodes.Count} places ({hubs} quest hubs from {givers} quest givers, {merchants} merchants, {auctioneers} auctioneers, "
                    + $"{mailboxes} mailboxes), {routes} transport routes with {hops.Count} roads, {links.Count} links"
                    + (rides > 0 ? $", {rides} rides between the stops of {boarding.Count} transports" : flown > 0 ? $", {flown} rides by air left out" : "");
        Logger.Info($"Bot travel map: {s_summary}");
        return new BotTravelMap(nodes, links, Config.TravelWalkLinkDistance);
    }

    private static JVector OnGround(WorldInstance world, JVector position)
    {
        var height = world.Template?.GetHeight(position.X, position.Y) ?? 0f;
        return height > 0f ? position with { Z = height } : position;
    }

    private static bool IsMailbox(uint doodadTemplateId)
    {
        var template = DoodadManager.Instance.GetTemplate(doodadTemplateId);
        if (template == null)
            return false;

        foreach (var group in template.FuncGroups)
        {
            foreach (var func in DoodadManager.Instance.GetDoodadFuncs(group.Id))
            {
                if (string.Equals(func.FuncType, MailboxFuncType, StringComparison.Ordinal))
                    return true;
            }
        }

        // Data that does not use the function still calls the thing a mailbox
        var name = LocalizationManager.Instance.Get("doodad_almighties", "name", doodadTemplateId) ?? "";
        return name.Contains("mailbox", StringComparison.OrdinalIgnoreCase) || name.Contains("mail box", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a transport flies. Looked up from the ground below its route; without ground data the answer is
    /// yes, so that nobody is sent walking along an airship's route.
    /// </summary>
    private static bool IsAirborne(WorldInstance world, List<IReadOnlyList<JVector>> segments)
    {
        var floor = world.Template?.Floor;
        if (floor == null)
            return true;

        var heights = new List<float>();
        foreach (var segment in segments)
        {
            var stride = Math.Max(1, segment.Count / 12);
            for (var i = 0; i < segment.Count; i += stride)
            {
                var point = segment[i];
                heights.Add(point.Z - floor.GetFloor(point.X, point.Y, point.Z, FloorContext.Move));
            }
        }

        return BotTravelRules.IsAirborne(heights, AirborneHeight);
    }
}
