using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Features;
using AAEmu.Game.Models.Game.Housing;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using Jitter2.LinearMath;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about land that need no game state, so they can be tested on their own
/// </summary>
public static class BotLandRules
{
    /// <summary>How many tax certificates pay an amount of tax, the server counts one for every gold</summary>
    public static int CertificatesFor(long taxCopper)
    {
        return taxCopper <= 0 ? 0 : (int)Math.Ceiling(taxCopper / 10000d);
    }

    /// <summary>
    /// Whether a bot goes looking for land of its own
    /// </summary>
    /// <param name="level">The bot's level</param>
    /// <param name="minLevel">The level from which bots claim land</param>
    /// <param name="spendable">What the bot may spend</param>
    /// <param name="cost">What the design, the deposit and the first tax cost together</param>
    /// <param name="botPlots">How many plots bots hold already</param>
    /// <param name="maxPlots">How many plots all bots together may hold</param>
    public static bool MayClaim(int level, int minLevel, long spendable, long cost, int botPlots, int maxPlots)
    {
        return level >= minLevel && botPlots < maxPlots && spendable >= cost;
    }

    /// <summary>
    /// The design bots build with: one that stands at once without building materials, with the lowest tax
    /// </summary>
    /// <returns>0 when the game data has none</returns>
    public static uint PickDesign(IEnumerable<(uint Id, int BuildSteps, float GardenRadius, long Tax, bool HasItem)> designs)
    {
        uint best = 0;
        var bestTax = long.MaxValue;
        var bestRadius = float.MaxValue;
        foreach (var (id, buildSteps, gardenRadius, tax, hasItem) in designs)
        {
            if (buildSteps > 0 || gardenRadius <= 0f || !hasItem)
                continue;

            if (tax < bestTax || (tax == bestTax && gardenRadius < bestRadius))
            {
                best = id;
                bestTax = tax;
                bestRadius = gardenRadius;
            }
        }

        return best;
    }

    /// <summary>
    /// The house bots build: one that is raised with building packs the game data has items for, with the lowest
    /// tax, and among those the one that takes the fewest packs
    /// </summary>
    /// <returns>0 when the game data has none</returns>
    public static uint PickHouseDesign(IEnumerable<(uint Id, int Packs, float GardenRadius, long Tax, bool Buildable)> designs)
    {
        uint best = 0;
        var bestTax = long.MaxValue;
        var bestPacks = int.MaxValue;
        foreach (var (id, packs, gardenRadius, tax, buildable) in designs)
        {
            if (packs <= 0 || gardenRadius <= 0f || !buildable)
                continue;

            if (tax < bestTax || (tax == bestTax && packs < bestPacks))
            {
                best = id;
                bestTax = tax;
                bestPacks = packs;
            }
        }

        return best;
    }

    /// <summary>Whether a bot is one of those that build a house and not a farm, decided by its name so that it stays the same</summary>
    public static bool WantsHouse(string botName, int percent)
    {
        if (percent <= 0)
            return false;

        var hash = 23;
        foreach (var c in botName ?? "")
            hash = unchecked(hash * 37 + char.ToLowerInvariant(c));

        return (hash % 100 + 100) % 100 < percent;
    }

    /// <summary>
    /// A place for a decoration in a garden, counted from the middle of the plot
    /// </summary>
    /// <param name="angle">The direction from the middle, in radians</param>
    /// <param name="fraction">How far out between the inner and the outer edge, 0 to 1</param>
    /// <param name="radius">Half the side of the plot</param>
    /// <param name="inner">How much of the middle the building takes</param>
    public static JVector DecorSpot(float angle, float fraction, float radius, float inner)
    {
        var outer = Math.Max(0.5f, radius - 1f);
        var from = Math.Clamp(inner, 0f, outer);
        var distance = from + (outer - from) * Math.Clamp(fraction, 0f, 1f);
        return new JVector(MathF.Cos(angle) * distance, MathF.Sin(angle) * distance, 0f);
    }

    /// <summary>True when a point lies inside an outline, looked at from above</summary>
    public static bool Inside(IReadOnlyList<JVector> outline, float x, float y)
    {
        if (outline == null || outline.Count < 3)
            return false;

        var inside = false;
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            var a = outline[i];
            var b = outline[j];
            if (a.Y > y != b.Y > y && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }

        return inside;
    }

    /// <summary>
    /// The places in a housing area where a square plot fits with all four corners inside, on a grid
    /// </summary>
    /// <param name="outline">The outline of the housing area</param>
    /// <param name="radius">Half the side of the plot</param>
    /// <param name="gap">The room left between two plots</param>
    /// <param name="max">The most places returned</param>
    public static List<JVector> PlotSpots(IReadOnlyList<JVector> outline, float radius, float gap, int max = 2000)
    {
        var spots = new List<JVector>();
        if (outline == null || outline.Count < 3 || radius <= 0f)
            return spots;

        var minX = outline.Min(point => point.X);
        var maxX = outline.Max(point => point.X);
        var minY = outline.Min(point => point.Y);
        var maxY = outline.Max(point => point.Y);
        var z = outline.Average(point => point.Z);
        var step = radius * 2f + Math.Max(0f, gap);

        for (var x = minX + radius; x <= maxX - radius && spots.Count < max; x += step)
        {
            for (var y = minY + radius; y <= maxY - radius && spots.Count < max; y += step)
            {
                if (Inside(outline, x, y) && Inside(outline, x - radius, y - radius) && Inside(outline, x + radius, y - radius)
                    && Inside(outline, x - radius, y + radius) && Inside(outline, x + radius, y + radius))
                    spots.Add(new JVector(x, y, z));
            }
        }

        return spots;
    }

    /// <summary>True when two square plots are closer to each other than the gap asks for</summary>
    public static bool Overlaps(JVector center, float radius, JVector otherCenter, float otherRadius, float gap)
    {
        var reach = radius + otherRadius + Math.Max(0f, gap);
        return MathF.Abs(center.X - otherCenter.X) < reach && MathF.Abs(center.Y - otherCenter.Y) < reach;
    }

    /// <summary>True when a point is on a plot and not right at its edge or on the building in its middle</summary>
    public static bool InGarden(JVector center, float radius, JVector point, float edge, float middle)
    {
        var dx = MathF.Abs(point.X - center.X);
        var dy = MathF.Abs(point.Y - center.Y);
        return dx <= radius - edge && dy <= radius - edge && (dx >= middle || dy >= middle);
    }

    /// <summary>True when the ground under a plot is level enough to build on</summary>
    public static bool LevelEnough(IReadOnlyList<float> heights, float maxDifference)
    {
        return heights == null || heights.Count == 0 || heights.Max() - heights.Min() <= maxDifference;
    }
}

/// <summary>
/// Has a bot take a plot of land in a housing area and keep it: it walks there and puts down a farm or a house
/// the way a client does with a design, raises a house with building packs, pays the tax that comes by mail and
/// sets a few decorations in the garden. The farmer plants on the plot of a farm afterwards.
/// </summary>
public class BotLand(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private sealed record HousingArea(uint Id, string Name, List<JVector> Outline, JVector Center);

    private sealed record Decor(uint DesignId, uint ItemId, int Price);

    private enum Stage
    {
        None,
        ToClaim,
        ToBuild,
        Building,
        ToDecorate
    }

    /// <summary>The ground under a plot may differ this much in height, in meters</summary>
    private const float MaxSlope = 3f;

    /// <summary>How many free places a bot looks at in a housing area</summary>
    private const int SpotsLookedAt = 300;

    /// <summary>How close to the middle of its plot a bot stands to work on it, in meters</summary>
    private const float WorkDistance = 4f;

    private static readonly TimeSpan s_buildTimeout = TimeSpan.FromMinutes(5);

    private static readonly object s_lock = new();
    private static List<HousingArea> s_areas;
    private static List<Decor> s_decor;
    private static Dictionary<uint, ItemTemplate> s_packs;
    private static uint s_designId = uint.MaxValue;
    private static uint s_houseDesignId = uint.MaxValue;
    private static int s_trips;
    private static int s_claimed;
    private static int s_refused;
    private static int s_noRoom;
    private static int s_noArea;
    private static int s_tooPoor;
    private static int s_slopes;
    private static int s_taxPaid;
    private static int s_taxUnpaid;
    private static int s_packsUsed;
    private static int s_packsRefused;
    private static int s_housesBuilt;
    private static int s_decorPlaced;
    private static int s_decorRefused;
    private static long s_nextErrorLog;

    private readonly BotTraveller _traveller = new(bot);
    private Stage _stage;
    private JVector _spot;
    private DateTime _nextCheck;
    private DateTime _stageSince;
    private DateTime _nextAction;
    private DateTime _nextDecorAt;
    private int _packsThisVisit;
    private int _decorPlaced;
    private bool _castPending;
    private ulong _packItemId;
    private (int Step, int Action) _before;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{(Config.Land ? "on" : "off")}, {Describe(s_designId, "farm design")}, {Describe(s_houseDesignId, "house design")}, " +
        $"{(s_areas == null ? "housing areas not looked up yet" : $"{s_areas.Count} housing areas")}, {s_trips} trips to claim land, {s_claimed} plots claimed, " +
        $"{s_refused} refused by the server, {s_noRoom} times no free place, {s_noArea} times no housing area near, {s_tooPoor} times too poor, " +
        $"{s_slopes} places too steep, tax paid {s_taxPaid} times, {s_taxUnpaid} times not paid, {s_packsUsed} building packs used ({s_packsRefused} refused), " +
        $"{s_housesBuilt} houses finished, {s_decorPlaced} decorations placed ({s_decorRefused} refused" +
        $"{(s_decor == null ? "" : $", {s_decor.Count} kinds to choose from")})";

    /// <summary>The bot's own plot, when it has one</summary>
    public (JVector Center, float Radius, uint HouseId)? Plot { get; private set; }

    /// <summary>True when the plot is a farm, which is planted, and not a house</summary>
    public bool HasGarden { get; private set; }

    /// <summary>True while the bot is on its way to its land or at work on it</summary>
    public bool IsBusy => _stage != Stage.None;

    /// <summary>What the bot is doing about its land, in a word</summary>
    public string Status => _stage switch
    {
        Stage.ToClaim => "claiming land",
        Stage.ToBuild => "going to build",
        Stage.Building => "building",
        Stage.ToDecorate => "going to decorate",
        _ => ""
    };

    private static string Describe(uint designId, string what)
    {
        return designId == uint.MaxValue ? $"{what} not looked up yet" : designId == 0 ? $"no {what} in the game data" : $"{what} {designId}";
    }

    /// <summary>
    /// Forgets the trip, for when the bot leaves the world. The plot stays the bot's.
    /// </summary>
    public void Reset()
    {
        _traveller.Reset();
        _stage = Stage.None;
        _castPending = false;
    }

    /// <summary>
    /// Advances the land keeping by one tick
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time</param>
    /// <param name="mayStart">False when the bot has something better to do than setting out for land</param>
    /// <returns>True while the bot is busy with it and should do nothing else</returns>
    public bool Update(Character character, DateTime now, bool mayStart)
    {
        if (!Config.Land)
        {
            if (_stage != Stage.None)
                Reset();
            return false;
        }

        try
        {
            switch (_stage)
            {
                case Stage.ToClaim:
                case Stage.ToBuild:
                case Stage.ToDecorate:
                    if (_traveller.Update(character, now))
                        return true;

                    var arrivedFor = _stage;
                    _stage = Stage.None;
                    if (!_traveller.Arrived)
                        return false;

                    if (arrivedFor == Stage.ToClaim)
                        Build(character);
                    else if (arrivedFor == Stage.ToDecorate)
                        Decorate(character, now);
                    else
                        return StartBuilding(now);
                    return false;
                case Stage.Building:
                    return UpdateBuilding(character, now);
            }

            if (now < _nextCheck)
                return false;

            var minutes = Math.Max(1, Config.LandCheckMinutes);
            _nextCheck = now + TimeSpan.FromMinutes(minutes * (0.75 + Random.Shared.NextDouble() * 0.5));
            if (character.ParentWorld == null || character.ParentWorld.Id != WorldManager.DefaultInstanceId)
                return false;

            var houses = HousingManager.Instance.GetHouses();
            var own = houses.FirstOrDefault(house => house.OwnerId == character.Id);
            if (own == null)
            {
                Plot = null;
                HasGarden = false;
                return mayStart && StartClaim(character, now, houses);
            }

            Plot = (own.Transform.World.Position, own.Template.GardenRadius, own.Id);
            HasGarden = own.Template.BuildSteps.Count == 0;
            if (Config.LandPayTax)
                PayTax(character, own);
            if (!mayStart)
                return false;

            if (own.CurrentStep != -1)
                return Config.LandHouses && StartVisit(character, now, own, Stage.ToBuild);

            if (Config.LandDecorate && now >= _nextDecorAt && DecorCount(character, own) < Config.LandMaxDecor)
                return StartVisit(character, now, own, Stage.ToDecorate);

            return false;
        }
        catch (Exception e)
        {
            var ticks = DateTime.UtcNow.Ticks;
            var next = Interlocked.Read(ref s_nextErrorLog);
            if (ticks >= next && Interlocked.CompareExchange(ref s_nextErrorLog, ticks + TimeSpan.TicksPerMinute, next) == next)
                Logger.Warn(e, $"Bot {bot.Name} had trouble with its land");

            _traveller.Cancel(false);
            _stage = Stage.None;
            _castPending = false;
            return false;
        }
    }

    #region Claiming

    /// <summary>
    /// Picks a free place in the nearest housing area and sets out for it
    /// </summary>
    private bool StartClaim(Character character, DateTime now, List<House> houses)
    {
        var template = Design();
        var areas = Areas();
        if (template == null || areas == null)
            return false;

        var botPlots = houses.Count(house => BotManager.IsBotAccount(house.AccountId));
        var spendable = Config.Budget
            ? BotPopulationRules.ForWhims(character.Money, BotPopulationRules.Reserve(character.Level, Config.BudgetReservePerLevel))
            : character.Money;
        var cost = Cost(character, template);
        if (!BotLandRules.MayClaim(character.Level, Config.LandMinLevel, spendable, cost, botPlots, Config.LandMaxPlots))
        {
            if (character.Level >= Config.LandMinLevel && botPlots < Config.LandMaxPlots)
                Interlocked.Increment(ref s_tooPoor);
            return false;
        }

        var position = character.Transform.World.Position;
        var area = areas
            .Where(candidate => BotTravelRules.Distance(position, candidate.Center) <= Config.LandSearchRadius)
            .OrderBy(candidate => BotTravelRules.Distance(position, candidate.Center))
            .FirstOrDefault();
        if (area == null)
        {
            Interlocked.Increment(ref s_noArea);
            return false;
        }

        var radius = template.GardenRadius;
        var gap = Math.Max(1f, template.Alley);
        var spots = BotLandRules.PlotSpots(area.Outline, radius, gap);
        JVector? free = null;
        var start = spots.Count == 0 ? 0 : Random.Shared.Next(spots.Count);
        for (var i = 0; i < Math.Min(spots.Count, SpotsLookedAt) && free == null; i++)
        {
            var spot = spots[(start + i) % spots.Count];
            if (IsFree(spot, radius, gap, houses))
                free = spot;
        }

        if (free == null)
        {
            Interlocked.Increment(ref s_noRoom);
            return false;
        }

        _spot = free.Value;
        if (!_traveller.TravelTo(character, BotTravelRules.StandOff(position, _spot, radius + 2f), now))
            return false;

        _stage = Stage.ToClaim;
        Interlocked.Increment(ref s_trips);
        return true;
    }

    private static bool IsFree(JVector spot, float radius, float gap, List<House> houses)
    {
        foreach (var house in houses)
        {
            if (BotLandRules.Overlaps(spot, radius, house.Transform.World.Position, house.Template.GardenRadius, gap))
                return false;
        }

        return true;
    }

    /// <summary>
    /// What claiming costs a bot: the design, the deposit and the first tax, in copper
    /// </summary>
    private static long Cost(Character character, HousingTemplate template)
    {
        HousingManager.Instance.CalculateBuildingTaxInfo(character.AccountId, template, true, out var tax, out _, out _, out _, out _);
        var itemId = HousingGameData.Instance.GetItemIdByDesign(template.Id);
        long cost = character.Inventory.GetItemsCount(itemId) > 0 ? 0 : DesignPrice(itemId);
        if (FeaturesManager.Fsets.Check(Feature.taxItem))
            cost += (long)MissingCertificates(character, tax) * Math.Max(0, Config.LandCertificatePrice);
        else
            cost += tax;

        return cost;
    }

    private static int DesignPrice(uint itemId)
    {
        return Config.LandDesignPrice > 0 ? Config.LandDesignPrice : Math.Max(0, ItemManager.Instance.GetTemplate(itemId)?.Price ?? 0);
    }

    private static int MissingCertificates(Character character, long tax)
    {
        var have = character.Inventory.GetItemsCount(SlotType.Inventory, Item.TaxCertificate)
                   + character.Inventory.GetItemsCount(SlotType.Inventory, Item.BoundTaxCertificate);
        return Math.Max(0, BotLandRules.CertificatesFor(tax) - have);
    }

    /// <summary>
    /// Gives a bot something it has no way to get by itself yet, for a price
    /// </summary>
    private static bool Give(Character character, uint itemId, int count, long price)
    {
        if (count <= 0)
            return true;
        if (itemId == 0 || character.Money < price || character.Inventory.Bag.FreeSlotCount < 1)
            return false;

        var item = ItemManager.Instance.Create(itemId, count, 0);
        if (item == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
            return false;

        if (price > 0)
            character.SubtractMoney(SlotType.Inventory, (int)price);
        return true;
    }

    /// <summary>
    /// Puts the design down the way a client does when its owner clicks the ground with it
    /// </summary>
    private void Build(Character character)
    {
        var template = Design();
        if (template == null)
            return;

        var radius = template.GardenRadius;
        var position = character.Transform.World.Position;
        var heights = new List<float>();
        foreach (var (dx, dy) in new[] { (0f, 0f), (-radius, -radius), (radius, -radius), (-radius, radius), (radius, radius) })
        {
            var height = WorldManager.Instance.GetHeight(character.Transform.ZoneId, _spot.X + dx, _spot.Y + dy, position.Z);
            heights.Add(height == 0f ? position.Z : height);
        }

        if (!BotLandRules.LevelEnough(heights, MaxSlope))
        {
            Interlocked.Increment(ref s_slopes);
            return;
        }

        // One bot at a time, so that two do not take the same place
        lock (s_lock)
        {
            var houses = HousingManager.Instance.GetHouses();
            if (houses.Any(house => house.OwnerId == character.Id) || !IsFree(_spot, radius, Math.Max(1f, template.Alley), houses))
            {
                Interlocked.Increment(ref s_noRoom);
                return;
            }

            var designItemId = HousingGameData.Instance.GetItemIdByDesign(template.Id);
            if (character.Inventory.GetItemsCount(designItemId) <= 0 && !Give(character, designItemId, 1, DesignPrice(designItemId)))
            {
                Interlocked.Increment(ref s_tooPoor);
                return;
            }

            HousingManager.Instance.CalculateBuildingTaxInfo(character.AccountId, template, true, out var tax, out _, out _, out _, out _);
            if (FeaturesManager.Fsets.Check(Feature.taxItem))
            {
                var missing = MissingCertificates(character, tax);
                if (!Give(character, Item.BoundTaxCertificate, missing, (long)missing * Math.Max(0, Config.LandCertificatePrice)))
                {
                    Interlocked.Increment(ref s_tooPoor);
                    return;
                }
            }

            var design = character.Inventory.Bag.Items.FirstOrDefault(item => item != null && item.TemplateId == designItemId);
            if (design == null)
                return;

            var designId = template.Id;
            var itemId = design.Id;
            var spot = new JVector(_spot.X, _spot.Y, heights[0]);
            var zRot = Random.Shared.Next(4) * MathF.PI / 2f;
            // Field order of CSCreateHousePacket
            bot.Send<CSCreateHousePacket>(stream =>
            {
                stream.Write(designId);
                stream.Write(Helpers.ConvertLongX(spot.X));
                stream.Write(Helpers.ConvertLongY(spot.Y));
                stream.Write(spot.Z);
                stream.Write(zRot);
                stream.Write(itemId);
                stream.Write(0); // money
                stream.Write(0);
                stream.Write(false); // no credits
            });

            var own = HousingManager.Instance.GetHouses().FirstOrDefault(house => house.OwnerId == character.Id);
            if (own == null)
            {
                Interlocked.Increment(ref s_refused);
                return;
            }

            Plot = (own.Transform.World.Position, own.Template.GardenRadius, own.Id);
            HasGarden = own.Template.BuildSteps.Count == 0;
            Interlocked.Increment(ref s_claimed);
            Logger.Info($"Bot {bot.Name} claimed land with design {designId} \"{own.Name}\" at {spot.X:F0} {spot.Y:F0} {spot.Z:F0}");
        }
    }

    #endregion

    #region Building and decorating

    /// <summary>
    /// Sets out for the bot's own plot, to build on it or to decorate it
    /// </summary>
    private bool StartVisit(Character character, DateTime now, House house, Stage purpose)
    {
        var position = character.Transform.World.Position;
        var center = house.Transform.World.Position;
        var distance = BotTravelRules.Distance(position, center);
        if (distance > Config.LandSearchRadius)
            return false;

        if (distance <= WorkDistance + 2f)
        {
            if (purpose == Stage.ToDecorate)
            {
                Decorate(character, now);
                return false;
            }

            return StartBuilding(now);
        }

        if (!_traveller.TravelTo(character, BotTravelRules.StandOff(position, center, WorkDistance), now))
            return false;

        _stage = purpose;
        return true;
    }

    private bool StartBuilding(DateTime now)
    {
        _stage = Stage.Building;
        _stageSince = now;
        _nextAction = now + TimeSpan.FromSeconds(1 + Random.Shared.NextDouble() * 2);
        _packsThisVisit = 0;
        _castPending = false;
        return true;
    }

    /// <summary>
    /// Brings one building pack after the other to the house, the way a player carries them up from the workbench
    /// </summary>
    private bool UpdateBuilding(Character character, DateTime now)
    {
        // The cast runs by itself, and the bot must not walk off while it does
        if (character.SkillTask != null)
            return true;

        var house = Plot.HasValue ? HousingManager.Instance.GetHouseById(Plot.Value.HouseId) : null;
        if (house == null || now - _stageSince > s_buildTimeout)
        {
            DropPack(character);
            _stage = Stage.None;
            return false;
        }

        if (_castPending)
        {
            _castPending = false;
            DropPack(character);
            if ((house.CurrentStep, house.NumAction) == _before)
            {
                Interlocked.Increment(ref s_packsRefused);
                _stage = Stage.None;
                return false;
            }

            Interlocked.Increment(ref s_packsUsed);
            _packsThisVisit++;
            _nextAction = now + TimeSpan.FromSeconds(3 + Random.Shared.NextDouble() * 4);
        }

        if (house.CurrentStep == -1)
        {
            Interlocked.Increment(ref s_housesBuilt);
            Logger.Info($"Bot {bot.Name} finished building its house \"{house.Name}\"");
            _stage = Stage.None;
            return false;
        }

        if (_packsThisVisit >= Math.Max(1, Config.LandBuildPacksPerVisit))
        {
            _stage = Stage.None;
            return false;
        }

        if (now < _nextAction)
            return true;

        if (!bot.Mover.IsIdle)
            bot.Mover.Stop();
        if (character.IsRiding)
            return true;

        if (!house.Template.BuildSteps.TryGetValue(house.CurrentStep, out var step) || !Packs().TryGetValue(step.SkillId, out var packTemplate))
        {
            _stage = Stage.None;
            return false;
        }

        var skillTemplate = SkillManager.Instance.GetSkillTemplate(step.SkillId);
        var pack = skillTemplate == null || !BotGatherer.EnsureLabor(character, step.SkillId) ? null : GivePack(character, packTemplate);
        if (pack == null)
        {
            Interlocked.Increment(ref s_tooPoor);
            _stage = Stage.None;
            return false;
        }

        _packItemId = pack.Id;
        _before = (house.CurrentStep, house.NumAction);
        var caster = new SkillItem { ObjId = character.ObjId, ItemId = pack.Id };
        var result = new Skill(skillTemplate, character).Use(character, caster, new SkillCastUnitTarget(house.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result != SkillResult.Success)
        {
            if (Interlocked.Increment(ref s_packsRefused) <= 10)
                Logger.Warn($"Bot {bot.Name} could not use building pack {packTemplate.Id} with skill {step.SkillId} on its house: {result}");
            DropPack(character);
            _stage = Stage.None;
            return false;
        }

        _castPending = true;
        return true;
    }

    /// <summary>
    /// Hands the bot a building pack for its price. A pack that is carried goes on its back, like a trade pack.
    /// </summary>
    private static Item GivePack(Character character, ItemTemplate template)
    {
        var price = Config.LandPackPrice > 0 ? Config.LandPackPrice : Math.Max(0, template.Price);
        if (character.Money < price)
            return null;

        Item pack;
        if (template is BackpackTemplate)
        {
            if (!character.Inventory.CanReplaceGliderInBackpackSlot()
                || !character.Inventory.TryEquipNewBackPack(ItemTaskType.CraftPickupProduct, template.Id, 1, -1, character.Id))
                return null;

            pack = character.Inventory.GetEquippedBySlot(EquipmentItemSlot.Backpack);
        }
        else
        {
            if (character.Inventory.Bag.FreeSlotCount < 1)
                return null;

            var item = ItemManager.Instance.Create(template.Id, 1, 0);
            if (item == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
                return null;

            pack = character.Inventory.Bag.Items.FirstOrDefault(bagItem => bagItem != null && bagItem.TemplateId == template.Id);
        }

        if (pack == null || pack.TemplateId != template.Id)
            return null;

        if (price > 0)
            character.SubtractMoney(SlotType.Inventory, price);
        return pack;
    }

    /// <summary>
    /// Takes away a building pack the skill did not use up, so that the bot's back is free again
    /// </summary>
    private void DropPack(Character character)
    {
        var itemId = _packItemId;
        _packItemId = 0;
        if (itemId == 0)
            return;

        var pack = ItemManager.Instance.GetItemByItemId(itemId);
        if (pack?._holdingContainer != null && pack._holdingContainer.OwnerId == character.Id)
            pack._holdingContainer.ConsumeItem(ItemTaskType.HouseBuilding, pack.TemplateId, 1, pack);
    }

    /// <summary>
    /// How many decorations stand on the bot's land. Those of earlier sessions are in the server's list, those of this one are counted here.
    /// </summary>
    private int DecorCount(Character character, House house)
    {
        var listed = 0;
        try
        {
            listed = character.ParentWorld.SpawnManager?.GetPlayerDoodads(character.Id)
                .Count(doodad => doodad != null && doodad.OwnerType == DoodadOwnerType.Housing && doodad.OwnerDbId == house.Id
                                 && (doodad.Template?.TotalDoodadGrowthTime ?? 0) <= 0) ?? 0;
        }
        catch (InvalidOperationException)
        {
            // The list changed under the count, the bot's own count will do
        }

        return Math.Max(listed, _decorPlaced);
    }

    /// <summary>
    /// Sets one decoration in the garden, the way a client does in decoration mode
    /// </summary>
    private void Decorate(Character character, DateTime now)
    {
        var minutes = Math.Max(1, Config.LandDecorMinutes);
        _nextDecorAt = now + TimeSpan.FromMinutes(minutes * (0.5 + Random.Shared.NextDouble()));

        var house = Plot.HasValue ? HousingManager.Instance.GetHouseById(Plot.Value.HouseId) : null;
        var choices = DecorChoices();
        if (house == null || house.OwnerId != character.Id || choices.Count == 0)
            return;

        var choice = choices[Random.Shared.Next(choices.Count)];
        if (!Give(character, choice.ItemId, 1, choice.Price))
        {
            Interlocked.Increment(ref s_tooPoor);
            return;
        }

        var item = character.Inventory.Bag.Items.FirstOrDefault(bagItem => bagItem != null && bagItem.TemplateId == choice.ItemId);
        if (item == null)
            return;

        // A house takes up the middle of its plot, a farm only has a scarecrow there
        var radius = house.Template.GardenRadius;
        var inner = house.Template.BuildSteps.Count > 0 ? radius * 0.7f : 2f;
        var spot = BotLandRules.DecorSpot(Random.Shared.NextSingle() * MathF.Tau, Random.Shared.NextSingle(), radius, inner);
        var yaw = Random.Shared.NextSingle() * MathF.Tau;
        var before = character.Inventory.GetItemsCount(choice.ItemId);
        var tlId = house.TlId;
        var houseObjId = house.ObjId;
        var itemId = item.Id;
        // Field order of CSDecorateHousePacket
        bot.Send<CSDecorateHousePacket>(stream =>
        {
            stream.Write(tlId);
            stream.Write(choice.DesignId);
            stream.Write(spot.X);
            stream.Write(spot.Y);
            stream.Write(spot.Z);
            stream.Write(0f);
            stream.Write(0f);
            stream.Write(MathF.Sin(yaw / 2f));
            stream.Write(MathF.Cos(yaw / 2f));
            stream.WriteBc(houseObjId);
            stream.Write(itemId);
        });

        if (character.Inventory.GetItemsCount(choice.ItemId) < before)
        {
            _decorPlaced++;
            Interlocked.Increment(ref s_decorPlaced);
            var name = LocalizationManager.Instance.Get("items", "name", choice.ItemId, "");
            Logger.Info($"Bot {bot.Name} put decoration {choice.DesignId} \"{name}\" on its land \"{house.Name}\"");
        }
        else
        {
            Interlocked.Increment(ref s_decorRefused);
        }
    }

    #endregion

    /// <summary>
    /// Pays the tax bills that came by mail for the bot's plot
    /// </summary>
    private void PayTax(Character character, House house)
    {
        var bills = MailManager.Instance.GetMyHouseMails(house.Id);
        foreach (var bill in bills)
        {
            if (bill.Header.ReceiverId != character.Id)
                continue;

            long amount = bill.Body.BillingAmount;
            if (FeaturesManager.Fsets.Check(Feature.taxItem))
            {
                var missing = MissingCertificates(character, amount);
                if (!Give(character, Item.BoundTaxCertificate, missing, (long)missing * Math.Max(0, Config.LandCertificatePrice)))
                {
                    Interlocked.Increment(ref s_taxUnpaid);
                    continue;
                }
            }
            else if (character.Money < amount)
            {
                Interlocked.Increment(ref s_taxUnpaid);
                continue;
            }

            var mailId = bill.Id;
            // Field order of CSPayChargeMoneyPacket
            bot.Send<CSPayChargeMoneyPacket>(stream =>
            {
                stream.Write(mailId);
                stream.Write(false); // no credits
            });

            if (MailManager.Instance.GetMailById(mailId) == null)
            {
                Interlocked.Increment(ref s_taxPaid);
                Logger.Info($"Bot {bot.Name} paid {amount} tax for its land \"{house.Name}\"");
            }
            else
            {
                Interlocked.Increment(ref s_taxUnpaid);
            }
        }
    }

    #region Game data

    /// <summary>
    /// The design this bot builds with: a house for some bots, a farm for the others
    /// </summary>
    private HousingTemplate Design()
    {
        LookUpDesigns();
        var wantsHouse = Config.LandHouses && s_houseDesignId != 0 && BotLandRules.WantsHouse(bot.Name, Config.LandHousePercent);
        var designId = wantsHouse ? s_houseDesignId : s_designId;
        return designId == 0 ? null : HousingGameData.Instance.GetTemplate(designId);
    }

    private static void LookUpDesigns()
    {
        if (s_designId != uint.MaxValue)
            return;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have looked them up while this one waited for the lock
            if (s_designId != uint.MaxValue)
                return;
#pragma warning restore CA1508

            var templates = HousingGameData.Instance.GetTemplates();
            var packs = Packs();
            var farm = Config.LandDesignId > 0
                ? Config.LandDesignId
                : BotLandRules.PickDesign(templates.Select(template => (template.Id, template.BuildSteps.Count, template.GardenRadius,
                    (long)(template.Taxation?.Tax ?? 0), HousingGameData.Instance.GetItemIdByDesign(template.Id) != 0)));
            var house = Config.LandHouseDesignId > 0
                ? Config.LandHouseDesignId
                : BotLandRules.PickHouseDesign(templates.Select(template => (template.Id, template.BuildSteps.Values.Sum(step => step.NumActions),
                    template.GardenRadius, (long)(template.Taxation?.Tax ?? 0),
                    HousingGameData.Instance.GetItemIdByDesign(template.Id) != 0 && template.BuildSteps.Values.All(step => packs.ContainsKey(step.SkillId)))));

            s_houseDesignId = Usable(house, "house", templates.Count);
            s_designId = Usable(farm, "farm", templates.Count);
        }
    }

    private static uint Usable(uint designId, string what, int designs)
    {
        var chosen = HousingGameData.Instance.GetTemplate(designId);
        if (chosen == null || chosen.Taxation == null)
        {
            Logger.Info($"Bot land: none of the {designs} designs in the game data will do for a {what}");
            return 0;
        }

        var packs = chosen.BuildSteps.Values.Sum(step => step.NumActions);
        Logger.Info($"Bot land: bots build design {designId} \"{chosen.Name}\" as their {what}, a plot of {chosen.GardenRadius * 2f:F0} m with {chosen.Taxation.Tax} tax and {packs} building packs");
        return designId;
    }

    /// <summary>
    /// The building packs by the skill that uses them on a house, found once
    /// </summary>
    private static Dictionary<uint, ItemTemplate> Packs()
    {
        if (s_packs != null)
            return s_packs;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_packs != null)
                return s_packs;
#pragma warning restore CA1508

            var skills = HousingGameData.Instance.GetTemplates()
                .SelectMany(template => template.BuildSteps.Values)
                .Select(step => step.SkillId)
                .Where(skillId => skillId != 0)
                .ToHashSet();
            var packs = new Dictionary<uint, ItemTemplate>();
            foreach (var item in ItemManager.Instance.GetAllItems())
            {
                // Among several items with the skill the cheapest will do
                if (item == null || !skills.Contains(item.UseSkillId))
                    continue;
                if (!packs.TryGetValue(item.UseSkillId, out var known) || item.Price < known.Price)
                    packs[item.UseSkillId] = item;
            }

            Logger.Info($"Bot land: {skills.Count} building skills in the game data, items found for {packs.Count} of them");
            s_packs = packs;
            return packs;
        }
    }

    /// <summary>
    /// The decorations that go in a garden and that a bot can pay for, found once
    /// </summary>
    private static List<Decor> DecorChoices()
    {
        if (s_decor != null)
            return s_decor;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_decor != null)
                return s_decor;
#pragma warning restore CA1508

            var choices = new List<Decor>();
            foreach (var design in HousingGameData.Instance.GetDecorationDesigns())
            {
                if (!design.AllowMeshOnGarden && !design.AllowPivotOnGarden)
                    continue;

                var itemId = HousingGameData.Instance.GetItemHousingDecorations(design.Id)?.ItemId ?? 0;
                var template = itemId == 0 ? null : ItemManager.Instance.GetTemplate(itemId);
                if (template == null || template.Price <= 0 || template.Price > Config.LandDecorMaxPrice)
                    continue;

                choices.Add(new Decor(design.Id, itemId, template.Price));
            }

            Logger.Info($"Bot land: {choices.Count} decorations for a garden that cost at most {Config.LandDecorMaxPrice} copper");
            s_decor = choices;
            return choices;
        }
    }

    /// <summary>
    /// The housing areas of the main world, found once
    /// </summary>
    /// <returns>Null while the world is not loaded</returns>
    private static List<HousingArea> Areas()
    {
        if (s_areas != null)
            return s_areas;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_areas != null)
                return s_areas;
#pragma warning restore CA1508

            var zones = WorldManager.Instance.GetWorld(WorldManager.DefaultInstanceId)?.Template?.HousingZones;
            if (zones == null)
                return null;

            var areas = new List<HousingArea>();
            foreach (var area in zones.Values.SelectMany(list => list).Distinct())
            {
                if (area?.Points == null || area.Points.Count < 3)
                    continue;

                var outline = area.Points.ToList();
                areas.Add(new HousingArea(area.Id, area.Name, outline, BotFarmerRules.Centroid(outline)));
            }

            Logger.Info($"Bot land: {areas.Count} housing areas on the map");
            s_areas = areas;
            return areas;
        }
    }

    #endregion
}
