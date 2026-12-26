using System.Collections.Concurrent;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Mails;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>Where a bot is in its pack run</summary>
public enum BotPackRunState
{
    /// <summary>No run going on</summary>
    Idle,

    /// <summary>Decided on a pack and a trader, the pack is not on its back yet</summary>
    GetPack,

    /// <summary>Putting packs on its wagon</summary>
    Load,

    /// <summary>Walking to the trader with the pack on its back</summary>
    Carry,

    /// <summary>Standing at the trader, selling</summary>
    Sell,

    /// <summary>Getting the next pack from its wagon</summary>
    Unload
}

/// <summary>What a look at a run in progress says about it</summary>
public enum BotPackRunCheck
{
    Continue,

    /// <summary>The pack is gone: the bot died and dropped it, or something took it</summary>
    Lost,

    /// <summary>The run took too long</summary>
    TimedOut,

    /// <summary>The bot is not getting any closer to the trader</summary>
    Stalled
}

/// <summary>How a pack run ended</summary>
public enum BotPackRunOutcome
{
    None,
    Sold,
    Lost,
    TimedOut,
    Stalled,

    /// <summary>No trader the bot can get to takes the pack</summary>
    NoBuyer,

    /// <summary>The server would not put the pack on the bot's back, or the bot could not pay for it</summary>
    NoPack,

    /// <summary>Selling costs labor the bot does not have</summary>
    NoLabor,

    /// <summary>Pack runs were switched off, or something went wrong</summary>
    Stopped
}

/// <summary>
/// A trader a pack could go to, as the choice between traders sees it
/// </summary>
/// <param name="Distance">How far away it is, in meters</param>
/// <param name="ZoneGroupId">The zone group it stands in, 0 when unknown</param>
/// <param name="Payout">What it pays for the pack before the zone's going rate, in copper</param>
/// <param name="PaysCoins">False when it pays in an item instead of coins</param>
public readonly record struct BotPackTrader(float Distance, uint ZoneGroupId, int Payout, bool PaysCoins);

/// <summary>
/// Has a bot make trade runs: it gets a specialty pack of the zone it is in on its back, carries it on foot to a
/// trader in another zone and sells it there with the packet a client sends. The payment comes by mail, later.
/// It makes the pack at a workbench, see <see cref="BotPackMaker"/>, and is handed one for a price where that does not work.
/// </summary>
public class BotPackRunner(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The labor the server asks for a sale</summary>
    public const int SellLabor = 60;

    /// <summary>The server refuses a sale from farther away than this, in meters</summary>
    public const float SellRange = 2.5f;

    /// <summary>The interest the server adds to every payment, in percent</summary>
    public const int InterestPercent = 5;

    /// <summary>How close a bot stands to the trader, in meters</summary>
    private const float StandDistance = 1.5f;

    /// <summary>A bot this close to the trader sells, in meters. Inside the server's range with some room.</summary>
    private const float SellDistance = 2.2f;

    /// <summary>This close to where the trader spawns the bot starts looking for it, in meters</summary>
    private const float ArriveRadius = 30f;

    /// <summary>How far around itself the bot looks for the trader, in meters</summary>
    private const float LookRadius = 45f;

    /// <summary>Getting this much closer to the trader counts as progress, in meters</summary>
    private const float ProgressStep = 15f;

    /// <summary>The bot picks among this many of the best traders, so not every bot of a zone walks the same road</summary>
    private const int ChoicesConsidered = 3;

    /// <summary>How many of a zone's packs a bot looks at before it decides nobody in reach buys any</summary>
    private const int PacksTried = 8;

    /// <summary>How often a bot offers its pack to one trader before it gives up on that trader</summary>
    private const int SellAttempts = 3;

    /// <summary>How far around the place it died a bot looks for the pack it dropped, in meters</summary>
    private const float DroppedPackRadius = 15f;

    /// <summary>How many payment mails a bot empties in one go</summary>
    private const int MailsPerPass = 5;

    /// <summary>A bot that was not asked about its pack for this long was up on a ride</summary>
    private static readonly TimeSpan s_rideGap = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan s_loadLimit = TimeSpan.FromMinutes(6);
    private static readonly TimeSpan s_unloadLimit = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan s_packGone = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_wagonLimit = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan s_traderWait = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan s_approachTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan s_travelOrderInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_approachOrderInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_traderIgnoreTime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_mailInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan s_errorLogInterval = TimeSpan.FromMinutes(1);

    private static readonly ConcurrentDictionary<int, DateTime> s_ignoredTraders = new();
    private static volatile Catalog s_catalog;
    private static long s_nextErrorLogTicks;
    private static int s_active;
    private static int s_started;
    private static int s_sold;
    private static int s_lost;
    private static int s_timedOut;
    private static int s_stalled;
    private static int s_noBuyer;
    private static int s_noPack;
    private static int s_noLabor;
    private static int s_salesRefused;
    private static int s_droppedRemoved;
    private static int s_paymentsTaken;
    private static long s_expectedCopper;
    private static int s_loads;
    private static int s_loadedPacks;

    private readonly BotPackMaker _maker = new(bot);
    private TraderSpot _trader;
    private BotVoyage _voyage;
    private bool _isSailing;
    private Npc _npc;
    private uint _packTemplateId;
    private ulong _packItemId;
    private int _sellAttempts;
    private float _bestRemaining;
    private DateTime _nextCheck;
    private DateTime _nextMailAt;
    private DateTime _startedAt;
    private DateTime _progressAt;
    private DateTime _lastCarry;
    private DateTime _arrivedAt;
    private DateTime _nextTravelOrder;
    private DateTime _sellAt;
    private DateTime _loadUntil;
    private DateTime _wagonBy;
    private DateTime _cargoSeenAt;
    private int _loadWanted;
    private bool _isMadeByBot;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// Takes a carrying bot to a far place. Null means the bot's own mover walks there in a straight line or along
    /// what the path finder gives. A world travel graph plugs in here.
    /// </summary>
    public static Action<Bot, JVector> TravelTo { get; set; }

    /// <summary>
    /// Whether a bot is still on the trip it was sent on with <see cref="TravelTo"/>
    /// </summary>
    public static Func<Bot, bool> IsTravelling { get; set; }

    /// <summary>For the bot list: how the pack runs of all bots went since the server started</summary>
    public static string Diagnostics
    {
        get
        {
            var catalog = s_catalog;
            var known = catalog == null
                ? "game data not looked at yet"
                : $"{catalog.PackCount} packs of {catalog.PacksByZone.Count} zones, {catalog.Traders.Count} traders placed";
            return $"{s_started} started, {s_sold} sold for about {Interlocked.Read(ref s_expectedCopper)} copper, {s_lost} lost, "
                   + $"{s_timedOut} timed out, {s_stalled} stuck, {s_noBuyer} without a buyer, {s_noPack} without a pack, {s_noLabor} without labor, "
                   + $"{s_loads} wagons loaded with {s_loadedPacks} more packs, {s_salesRefused} sales refused, {s_droppedRemoved} dropped packs removed, {s_paymentsTaken} payments taken, "
                   + $"{ActiveRuns} on a run now ({known})";
        }
    }

    /// <summary>Bots that are on a pack run right now</summary>
    public static int ActiveRuns => Math.Max(0, s_active);

    public BotPackRunState State { get; private set; }

    /// <summary>True from the moment the bot decided on a run until the run is over</summary>
    public bool IsBusy => State != BotPackRunState.Idle;

    /// <summary>
    /// True while the bot has the pack on its back. A carrying bot only defends itself, does not gather and
    /// does not start anything else.
    /// </summary>
    public bool IsCarrying => State is BotPackRunState.Load or BotPackRunState.Carry or BotPackRunState.Sell or BotPackRunState.Unload;

    /// <summary>True while there are packs on the wagon for this run, the bot does not go anywhere without it then</summary>
    public bool HasLoad { get; private set; }

    /// <summary>Where the trader the bot is going to stands, null when there is no run</summary>
    public JVector? Destination => IsBusy ? _trader?.Position : null;

    /// <summary>The zone group of the trader the bot is going to, 0 when there is no run or it is unknown</summary>
    public uint DestinationZoneGroupId => IsBusy ? _trader?.ZoneGroupId ?? 0 : 0;

    /// <summary>Where the bot stood when it started its last run, for sending it back afterwards</summary>
    public JVector? StartedFrom { get; private set; }

    /// <summary>How the last run of this bot ended</summary>
    public BotPackRunOutcome LastOutcome { get; private set; }

    /// <summary>What the bot is doing, in a few words, for the bot list. Empty when there is no run.</summary>
    public string Status => State switch
    {
        BotPackRunState.GetPack => _maker.IsBusy ? _maker.Status : "getting a pack",
        BotPackRunState.Load => "loading its wagon",
        BotPackRunState.Unload => "unloading its wagon",
        BotPackRunState.Carry => HasLoad ? "taking a load of packs to a trader" : "carrying a pack",
        BotPackRunState.Sell => "selling a pack",
        _ => ""
    };

    #region Rules

    /// <summary>
    /// Whether a bot starts a pack run now
    /// </summary>
    /// <param name="enabled">Pack runs are switched on</param>
    /// <param name="level">The bot's level</param>
    /// <param name="minLevel">The level pack runs start at</param>
    /// <param name="inParty">The bot is in a party, it stays with it</param>
    /// <param name="questing">The bot is working on a quest</param>
    /// <param name="mayLeaveQuest">Whether a quest may wait for a pack run</param>
    /// <param name="canSell">The bot has the labor a sale costs, or gets it for free</param>
    /// <param name="activeRuns">Bots on a run right now</param>
    /// <param name="maxActiveRuns">The most bots that may be on a run, 0 for no limit</param>
    /// <param name="roll">A random number from 0 to 1</param>
    /// <param name="chancePercent">The chance of a run each time the bot thinks about it</param>
    public static bool ShouldStartRun(bool enabled, int level, int minLevel, bool inParty, bool questing, bool mayLeaveQuest,
        bool canSell, int activeRuns, int maxActiveRuns, double roll, int chancePercent)
    {
        if (!enabled || level < minLevel || inParty || !canSell)
            return false;
        if (questing && !mayLeaveQuest)
            return false;
        if (maxActiveRuns > 0 && activeRuns >= maxActiveRuns)
            return false;

        return roll * 100.0 < chancePercent;
    }

    /// <summary>
    /// Picks the trader a pack goes to. Traders in another zone than the one the pack is from come first, and of
    /// those the one that pays most for the walk. Among the few best the roll decides.
    /// </summary>
    /// <param name="candidates">The traders that take the pack</param>
    /// <param name="fromZoneGroupId">The zone group the pack is from</param>
    /// <param name="minDistance">Traders closer than this are left out</param>
    /// <param name="maxDistance">Traders farther than this are left out</param>
    /// <param name="allowSameZone">Whether a trader in the pack's own zone will do when there is no other</param>
    /// <param name="coinsOnly">Whether traders that pay in items are left out</param>
    /// <param name="roll">A random number from 0 to 1</param>
    /// <returns>The index of the chosen trader, -1 when none will do</returns>
    public static int ChooseTrader(IReadOnlyList<BotPackTrader> candidates, uint fromZoneGroupId, float minDistance, float maxDistance,
        bool allowSameZone, bool coinsOnly, double roll)
    {
        if (candidates == null || candidates.Count == 0)
            return -1;

        var elsewhere = new List<int>();
        var sameZone = new List<int>();
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (candidate.Payout <= 0 || candidate.Distance < minDistance || candidate.Distance > maxDistance)
                continue;
            if (coinsOnly && !candidate.PaysCoins)
                continue;

            if (candidate.ZoneGroupId != fromZoneGroupId)
                elsewhere.Add(i);
            else if (allowSameZone)
                sameZone.Add(i);
        }

        var pool = elsewhere.Count > 0 ? elsewhere : sameZone;
        if (pool.Count == 0)
            return -1;

        pool.Sort((a, b) =>
        {
            var byWorth = TraderWorth(candidates[b]).CompareTo(TraderWorth(candidates[a]));
            return byWorth != 0 ? byWorth : a.CompareTo(b);
        });

        var choices = Math.Min(ChoicesConsidered, pool.Count);
        var pick = Math.Clamp((int)(roll * choices), 0, choices - 1);
        return pool[pick];
    }

    /// <summary>
    /// What a trader is worth going to: its payment set against the walk. Half a kilometer is added to every walk
    /// for the bother of a run, otherwise the trader next door would always win.
    /// </summary>
    public static double TraderWorth(BotPackTrader trader)
    {
        return trader.Payout / (Math.Max(0f, trader.Distance) + 500.0);
    }

    /// <summary>
    /// What a trader pays for a pack before the zone's going rate, the way the server works it out
    /// </summary>
    /// <param name="profit">The profit the trader's bundle gives for the pack</param>
    /// <param name="ratio">The bundle's ratio, in thousandths</param>
    /// <param name="refund">What a merchant gives for the pack</param>
    public static int BasePrice(uint profit, uint ratio, int refund)
    {
        return (int)(Math.Floor(profit * (ratio / 1000f)) + Math.Max(0, refund));
    }

    /// <summary>
    /// What ends up in the mail for a pack, the way the server works it out: the base price at the going rate,
    /// plus interest
    /// </summary>
    public static int ExpectedPayout(int basePrice, int ratePercent)
    {
        var atRate = basePrice * (ratePercent / 100f);
        return (int)Math.Round(atRate + atRate * (InterestPercent / 100f));
    }

    /// <summary>
    /// What a bot pays for the pack it is handed
    /// </summary>
    /// <param name="money">What the bot has, in copper</param>
    /// <param name="cost">What a pack costs</param>
    /// <param name="required">Whether a bot that cannot pay goes without</param>
    /// <returns>The copper to take, 0 for a free pack, -1 when the bot gets no pack</returns>
    public static int PackCharge(long money, int cost, bool required)
    {
        if (cost <= 0)
            return 0;
        if (money >= cost)
            return cost;

        return required ? -1 : 0;
    }

    /// <summary>
    /// How many packs a bot puts on its wagon besides the one it carries
    /// </summary>
    /// <param name="wanted">Packs it takes along at most, the one on its back included</param>
    /// <param name="money">What the bot has, in copper</param>
    /// <param name="cost">What a pack costs</param>
    /// <param name="labor">Labor the bot has left after selling the first pack</param>
    /// <param name="laborPerPack">Labor to make and sell another one, 0 when labor is free</param>
    public static int LoadSize(int wanted, long money, int cost, int labor, int laborPerPack)
    {
        long size = Math.Max(0, wanted - 1);
        if (cost > 0)
            size = Math.Min(size, Math.Max(0, money) / cost);
        if (laborPerPack > 0)
            size = Math.Min(size, Math.Max(0, labor) / laborPerPack);
        return (int)size;
    }

    /// <summary>
    /// Looks at a run in progress
    /// </summary>
    /// <param name="hasPack">The pack is still on the bot's back</param>
    /// <param name="elapsed">How long the run has taken</param>
    /// <param name="timeout">How long a run may take</param>
    /// <param name="sinceProgress">How long ago the bot last got closer to the trader</param>
    /// <param name="stallTimeout">How long a bot may go without getting closer</param>
    /// <param name="arrived">The bot is at the trader, where it does not have to get any closer</param>
    public static BotPackRunCheck CheckRun(bool hasPack, TimeSpan elapsed, TimeSpan timeout, TimeSpan sinceProgress, TimeSpan stallTimeout,
        bool arrived)
    {
        if (!hasPack)
            return BotPackRunCheck.Lost;
        if (elapsed > timeout)
            return BotPackRunCheck.TimedOut;
        if (!arrived && sinceProgress > stallTimeout)
            return BotPackRunCheck.Stalled;

        return BotPackRunCheck.Continue;
    }

    /// <summary>
    /// Whether an item template is a pack that is carried to a trader, not a glider or a flag
    /// </summary>
    public static bool IsTradePack(ItemTemplate template)
    {
        return template is BackpackTemplate { BackpackType: BackpackType.TradePack };
    }

    #endregion

    /// <summary>
    /// Forgets the run, for when the bot leaves the world. The pack stays on its back and is picked up again the
    /// next time the bot thinks about a run.
    /// </summary>
    public void Reset()
    {
        if (State != BotPackRunState.Idle)
            Interlocked.Decrement(ref s_active);

        State = BotPackRunState.Idle;
        _maker.Reset();
        _trader = null;
        _npc = null;
        _packItemId = 0;
        _packTemplateId = 0;
        _nextCheck = default;
        _nextMailAt = default;
        StartedFrom = null;
        HasLoad = false;
    }

    /// <summary>
    /// Advances the pack run by one tick. Called while the bot is alive and not fighting.
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time, UTC</param>
    /// <param name="mayStart">False when the bot has something better to do than starting a run: resting, taken over by a player</param>
    /// <param name="questing">Whether the bot is working on a quest right now</param>
    /// <returns>True while the bot is on a run and should be left to it</returns>
    public bool Update(Character character, DateTime now, bool mayStart, bool questing)
    {
        try
        {
            if (!Config.PackRuns)
            {
                if (IsBusy)
                    End(character, now, BotPackRunOutcome.Stopped);
                return false;
            }

            return State switch
            {
                BotPackRunState.GetPack => GetPack(character, now),
                BotPackRunState.Carry => Carry(character, now),
                BotPackRunState.Sell => Sell(character, now),
                BotPackRunState.Load => Load(character, now),
                BotPackRunState.Unload => Unload(character, now),
                _ => Consider(character, now, mayStart, questing)
            };
        }
        catch (Exception e)
        {
            LogError(e, $"Bot {bot.Name} could not go on with its pack run");
            Abort(now);
            return false;
        }
    }

    /// <summary>
    /// Called once when the bot dies. The server drops the pack of a dead character on the ground, which ends the run.
    /// </summary>
    public void OnDeath(Character character, DateTime now)
    {
        if (!IsBusy)
            return;

        try
        {
            if (!IsCarrying)
            {
                // It had not got its pack yet
                End(character, now, BotPackRunOutcome.Stopped);
                return;
            }

            // A pack the server left on the dead bot's back is carried on after the revive
            if (TradePackOf(character) != null)
                return;

            if (Config.PackDeleteDropped)
                RemoveDroppedPack(character);

            End(character, now, BotPackRunOutcome.Lost);
        }
        catch (Exception e)
        {
            LogError(e, $"Bot {bot.Name} could not end its pack run after dying");
            Abort(now);
        }
    }

    /// <summary>
    /// The trade pack a character has on its back, null when it carries none
    /// </summary>
    public static Item TradePackOf(Character character)
    {
        var item = character?.Inventory?.GetEquippedBySlot(EquipmentItemSlot.Backpack);
        return item != null && IsTradePack(item.Template) ? item : null;
    }

    #region Idle

    private bool Consider(Character character, DateTime now, bool mayStart, bool questing)
    {
        if (_nextCheck == default)
        {
            // Not all bots that logged in together think about it in the same tick
            _nextCheck = now + TimeSpan.FromSeconds(Random.Shared.Next(15, Math.Max(16, CheckSeconds())));
            _nextMailAt = now + TimeSpan.FromSeconds(Random.Shared.Next(60, (int)s_mailInterval.TotalSeconds));
            return false;
        }

        if (Config.PackCollectPayment && !Config.Auction && now >= _nextMailAt)
        {
            _nextMailAt = now + s_mailInterval;
            CollectPayment(character);
        }

        if (now < _nextCheck)
            return false;
        _nextCheck = now + TimeSpan.FromSeconds(CheckSeconds());

        if (!mayStart || character.IsInDuel)
            return false;

        var carried = TradePackOf(character);
        List<(TraderSpot Spot, BotVoyage Voyage)> voyages = [];
        if (carried == null)
        {
            if (!Config.PackHandOut && !Config.PackCraft)
                return false;

            // Asked every time, so that the ways over the sea are known when the bot feels like a trip
            voyages = FindVoyages(character);
            var inParty = TeamManager.Instance.GetActiveTeamByUnit(character.Id) != null;
            var canSell = Config.FreeLabor || character.LaborPower >= SellLabor + (Config.PackCraft ? BotPackMaker.MakeLabor : 0);
            if (!ShouldStartRun(true, character.Level, Config.PackRunMinLevel, inParty, questing, Config.PackRunWhileQuesting, canSell,
                    ActiveRuns, Config.PackRunMaxActive, Random.Shared.NextDouble(), Config.PackRunChancePercent))
                return false;

            // The slot on its back has to be free, or hold a glider that fits in the bag
            if (!character.Inventory.CanReplaceGliderInBackpackSlot())
                return false;
        }

        var catalog = GetCatalog(character.ParentWorld);
        if (catalog == null || character.ParentWorld?.Id != catalog.WorldId)
            return false;

        var position = character.Transform.World.Position;
        var random = Random.Shared;

        if (carried != null)
        {
            // A pack from an earlier session, or one somebody gave it: it is carried to wherever it sells
            var spot = PlanTrader(catalog, carried.TemplateId, carried.Template.SpecialtyZoneId, position, 0f, true, now, random);
            if (spot == null)
            {
                Interlocked.Increment(ref s_noBuyer);
                if (Config.PackDestroyOnFailure)
                    DestroyPack(character, carried);
                return false;
            }

            Begin(spot, carried.TemplateId, position, now);
            _packItemId = carried.Id;
            StartCarrying(character, now);
            return true;
        }

        var zoneGroupId = ZoneManager.Instance.GetZoneByKey(character.Transform.ZoneId)?.GroupId ?? 0;
        if (zoneGroupId == 0 || !catalog.PacksByZone.TryGetValue(zoneGroupId, out var packs) || packs.Count == 0)
        {
            Interlocked.Increment(ref s_noPack);
            return false;
        }

        // Different bots make different packs, and not every pack has a buyer in reach
        var first = random.Next(packs.Count);
        if (PlanVoyage(character, voyages, packs, first, zoneGroupId, position, now, random))
            return true;

        for (var i = 0; Config.PackCraft && i < packs.Count; i++)
        {
            var packId = packs[(first + i) % packs.Count];
            if (!BotPackMaker.CanMake(character, packId))
                continue;

            var spot = PlanTrader(catalog, packId, zoneGroupId, position, Config.PackMinDistance, Config.PackSameZone, now, random);
            if (spot == null || !_maker.Start(character, packId, now))
                continue;

            Begin(spot, packId, position, now);
            return true;
        }

        for (var i = 0; Config.PackHandOut && i < Math.Min(PacksTried, packs.Count); i++)
        {
            var packId = packs[(first + i) % packs.Count];
            var spot = PlanTrader(catalog, packId, zoneGroupId, position, Config.PackMinDistance, Config.PackSameZone, now, random);
            if (spot == null)
                continue;

            Begin(spot, packId, position, now);
            return true;
        }

        Interlocked.Increment(ref s_noBuyer);
        return false;
    }

    /// <summary>
    /// The traders a sailor could sail to from where it is. The first bot that asks at a place has the ways looked for, the next
    /// ones find them.
    /// </summary>
    private List<(TraderSpot Spot, BotVoyage Voyage)> FindVoyages(Character character)
    {
        var voyages = new List<(TraderSpot Spot, BotVoyage Voyage)>();
        var world = character.ParentWorld;
        if (!bot.Brain.Sailor.MaySail(character) || GetCatalog(world) is not { } catalog || world.Id != catalog.WorldId)
            return voyages;

        var position = character.Transform.World.Position;
        if (BotSeaChart.HarborNear(world, position) is not { } harbor)
            return voyages;

        foreach (var spot in catalog.Traders)
        {
            if (s_ignoredTraders.ContainsKey(spot.Index) || MathUtil.CalculateDistance(position, spot.Position) > Config.SeaRunMaxDistance
                || !BotOutings.IsWelcome(character, spot.Position))
                continue;

            if (BotSeaChart.HarborNear(world, spot.Position) is not { } other || other == harbor)
                continue;
            if (BotSeaChart.VoyageBetween(harbor, other) is { } voyage && voyage.Length >= Config.SeaRunMinDistance && voyage.Length <= Config.SeaRunMaxDistance)
                voyages.Add((spot, voyage));
        }

        return voyages;
    }

    /// <summary>
    /// Has a sailor take a pack over the sea
    /// </summary>
    private bool PlanVoyage(Character character, List<(TraderSpot Spot, BotVoyage Voyage)> voyages, List<uint> packs, int first, uint fromZoneGroupId,
        JVector position, DateTime now, Random random)
    {
        for (var i = 0; voyages.Count > 0 && i < packs.Count; i++)
        {
            var packId = packs[(first + i) % packs.Count];
            var canMake = Config.PackCraft && BotPackMaker.CanMake(character, packId);
            if (!canMake && !Config.PackHandOut)
                continue;

            var refund = ItemManager.Instance.GetTemplate(packId)?.Refund ?? 0;
            var candidates = new List<BotPackTrader>();
            var choices = new List<(TraderSpot Spot, BotVoyage Voyage)>();
            foreach (var choice in voyages)
            {
                var bundleItem = SpecialtyManager.Instance.GetSpecialtyBundleItem(packId, choice.Spot.BundleId);
                if (bundleItem == null)
                    continue;
                candidates.Add(new BotPackTrader(choice.Voyage.Length, choice.Spot.ZoneGroupId, BasePrice(bundleItem.Profit, bundleItem.Ratio, refund),
                    choice.Spot.PaysCoins));
                choices.Add(choice);
            }

            var chosen = ChooseTrader(candidates, fromZoneGroupId, 0f, Config.SeaRunMaxDistance, false, Config.PackCoinTradersOnly, random.NextDouble());
            if (chosen < 0 || (canMake && !_maker.Start(character, packId, now) && !Config.PackHandOut))
                continue;

            Begin(choices[chosen].Spot, packId, position, now);
            _voyage = choices[chosen].Voyage;
            Logger.Info($"Bot {bot.Name} takes a pack over the sea, {_voyage.Length:F0} m to zone group {_trader.ZoneGroupId}");
            return true;
        }

        return false;
    }

    /// <summary>
    /// Where the bot walks to, which is the harbor while a voyage lies ahead
    /// </summary>
    private JVector WalkGoal => _voyage?.From.Stand ?? _trader.Position;

    private static int CheckSeconds()
    {
        return Math.Max(1, Config.PackRunCheckMinutes) * 60;
    }

    private void Begin(TraderSpot spot, uint packTemplateId, JVector position, DateTime now)
    {
        _trader = spot;
        _npc = null;
        _packTemplateId = packTemplateId;
        _packItemId = 0;
        _sellAttempts = 0;
        _startedAt = now;
        StartedFrom = position;
        LastOutcome = BotPackRunOutcome.None;
        State = BotPackRunState.GetPack;
        Interlocked.Increment(ref s_active);
        Interlocked.Increment(ref s_started);
    }

    /// <summary>
    /// The trader a pack goes to from where the bot stands, null when none in reach takes it
    /// </summary>
    private static TraderSpot PlanTrader(Catalog catalog, uint packTemplateId, uint fromZoneGroupId, JVector position, float minDistance,
        bool allowSameZone, DateTime now, Random random)
    {
        var refund = ItemManager.Instance.GetTemplate(packTemplateId)?.Refund ?? 0;
        var spots = new List<TraderSpot>();
        var candidates = new List<BotPackTrader>();

        foreach (var spot in catalog.Traders)
        {
            if (s_ignoredTraders.TryGetValue(spot.Index, out var until))
            {
                if (until > now)
                    continue;
                s_ignoredTraders.TryRemove(spot.Index, out _);
            }

            var distance = MathUtil.CalculateDistance(position, spot.Position);
            if (distance > Config.PackMaxDistance)
                continue;

            var bundleItem = SpecialtyManager.Instance.GetSpecialtyBundleItem(packTemplateId, spot.BundleId);
            if (bundleItem == null)
                continue;

            spots.Add(spot);
            candidates.Add(new BotPackTrader(distance, spot.ZoneGroupId, BasePrice(bundleItem.Profit, bundleItem.Ratio, refund), spot.PaysCoins));
        }

        var chosen = ChooseTrader(candidates, fromZoneGroupId, minDistance, Config.PackMaxDistance, allowSameZone, Config.PackCoinTradersOnly,
            random.NextDouble());
        return chosen < 0 ? null : spots[chosen];
    }

    #endregion

    #region GetPack

    private bool GetPack(Character character, DateTime now)
    {
        var making = _maker.Update(character, now);
        if (making == BotPackMaking.Busy)
            return true;

        // The time a run may take is for the way to the trader
        _startedAt = now;
        var pack = TradePackOf(character);
        if (making == BotPackMaking.Made && pack != null)
        {
            Logger.Info($"Bot {bot.Name} made pack {pack.TemplateId} \"{NameOf(pack)}\" at a workbench and carries it "
                        + $"{MathUtil.CalculateDistance(character.Transform.World.Position, _trader.Position):F0} m to NPC {_trader.NpcTemplateId} "
                        + $"in zone group {_trader.ZoneGroupId}");
        }

        _isMadeByBot = making == BotPackMaking.Made && pack != null;
        if (pack == null)
        {
            pack = HandOut(character, out var charge);
            if (pack == null)
            {
                End(character, now, BotPackRunOutcome.NoPack);
                return false;
            }

            Logger.Info($"Bot {bot.Name} got pack {pack.TemplateId} \"{NameOf(pack)}\" for {charge} copper and carries it "
                        + $"{MathUtil.CalculateDistance(character.Transform.World.Position, _trader.Position):F0} m to NPC {_trader.NpcTemplateId} "
                        + $"in zone group {_trader.ZoneGroupId}");
        }

        _packItemId = pack.Id;
        _packTemplateId = pack.TemplateId;
        if (!StartLoading(character, now))
            StartCarrying(character, now);
        return true;
    }

    /// <summary>
    /// Gives a bot a pack it did not make and takes the price for it
    /// </summary>
    /// <returns>Null when it gets none</returns>
    private Item HandOut(Character character, out int charge)
    {
        charge = PackCharge(character.Money, Config.PackCost, Config.PackCostRequired);
        if (charge < 0 || !Config.PackHandOut)
            return null;

        // The glider goes into the bag and the new pack onto the back, as with a pack from a workbench
        if (!character.Inventory.TryEquipNewBackPack(ItemTaskType.CraftPickupProduct, _packTemplateId, 1, -1, character.Id))
            return null;

        var pack = TradePackOf(character);
        if (pack != null && charge > 0)
            character.SubtractMoney(SlotType.Inventory, charge, ItemTaskType.StoreBuy);
        return pack;
    }

    private static string NameOf(Item pack)
    {
        return LocalizationManager.Instance.Get("items", "name", pack.TemplateId, pack.Template.Name);
    }

    private void StartCarrying(Character character, DateTime now)
    {
        State = BotPackRunState.Carry;
        bot.Brain.Cart.IsHeld = false;
        _npc = null;
        _sellAttempts = 0;
        _arrivedAt = default;
        _progressAt = now;
        _lastCarry = default;
        _bestRemaining = MathUtil.CalculateDistance(character.Transform.World.Position, WalkGoal);
        _nextTravelOrder = now + s_travelOrderInterval;
        Travel(WalkGoal);
    }

    private void Travel(JVector destination)
    {
        var travel = TravelTo;
        if (travel != null)
            travel(bot, destination);
        else
            bot.Mover.Goto(destination);
    }

    #endregion

    #region Wagon load

    /// <summary>
    /// A bot with a wagon takes more than one pack along when it can pay for them
    /// </summary>
    /// <returns>False when it goes with the one on its back</returns>
    private bool StartLoading(Character character, DateTime now)
    {
        if (Config.PackCartLoad <= 1 || _voyage != null || !bot.Brain.Cart.CanCall(character)
            || MathUtil.CalculateDistance(character.Transform.World.Position, WalkGoal) < Config.PackCartMinDistance)
            return false;

        // The wagon may have to be paid as well
        var money = character.Money - (BotCart.HasWagon(character) ? 0 : Config.PackCartPrice);
        var laborPerPack = Config.FreeLabor ? 0 : SellLabor + (_isMadeByBot ? BotPackMaker.MakeLabor : 0);
        _loadWanted = LoadSize(Config.PackCartLoad, money, Config.PackCost, character.LaborPower - SellLabor, laborPerPack);
        if (_loadWanted <= 0)
            return false;

        State = BotPackRunState.Load;
        bot.Mover.Stop();
        bot.Brain.Cart.IsHeld = true;
        _loadUntil = now + s_loadLimit;
        _wagonBy = now + s_wagonLimit;
        return true;
    }

    private bool Load(Character character, DateTime now)
    {
        var cart = bot.Brain.Cart;
        var making = _maker.IsBusy ? _maker.Update(character, now) : BotPackMaking.None;
        if (making == BotPackMaking.Busy && now < _loadUntil)
            return true;

        var pack = TradePackOf(character);
        if (cart.IsOut)
            _wagonBy = now + s_wagonLimit;
        if (pack != null)
        {
            _packItemId = pack.Id;
            _cargoSeenAt = now;
            if (now >= _loadUntil || now >= _wagonBy || (cart.IsOut && (cart.Cargo >= _loadWanted || !cart.HasRoom)))
                return SetOff(character, now);
            if (cart.IsOut)
                cart.Store(character, now);
            return true;
        }

        // The pack is on the wagon now
        _packItemId = 0;
        if (character.SkillTask != null)
            return true;
        // A pack that is just changing places is in neither of them for a moment
        if (!cart.IsOut || cart.Cargo > 0)
            _cargoSeenAt = now;
        if (now >= _loadUntil + s_unloadLimit || now >= _wagonBy || now - _cargoSeenAt > s_packGone)
        {
            End(character, now, BotPackRunOutcome.Lost);
            return false;
        }

        if (cart.IsOut && cart.Cargo > 0 && now < _loadUntil && _loadWanted > 0)
        {
            if (_isMadeByBot && making != BotPackMaking.Failed && _maker.Start(character, _packTemplateId, now))
                return true;
            if (HandOut(character, out _) != null)
                return true;
        }

        // There is no other pack to be had, so one of those on the wagon goes on the back again
        _loadWanted = 0;
        cart.Take(character, now);
        return true;
    }

    private bool SetOff(Character character, DateTime now)
    {
        var cargo = bot.Brain.Cart.Cargo;
        HasLoad = cargo > 0;
        if (HasLoad)
        {
            Interlocked.Increment(ref s_loads);
            Interlocked.Add(ref s_loadedPacks, cargo);
            Logger.Info($"Bot {bot.Name} loaded {cargo} packs on its wagon and carries one more");
        }

        _startedAt = now;
        StartCarrying(character, now);
        return true;
    }

    /// <summary>
    /// Gets the next pack from the wagon and brings it to the trader
    /// </summary>
    private bool Unload(Character character, DateTime now)
    {
        var cart = bot.Brain.Cart;
        cart.IsHeld = true;
        if (TradePackOf(character) is { } pack)
        {
            if (Config.PackDestroyOnFailure && SpecialtyManager.Instance.GetSpecialtyBundleItem(pack.TemplateId, _trader.BundleId) == null)
            {
                // Left over from an earlier run to somebody else
                DestroyPack(character, pack);
                return true;
            }

            _packItemId = pack.Id;
            _packTemplateId = pack.TemplateId;
            _npc = null;
            _sellAttempts = 0;
            _startedAt = now;
            _progressAt = now;
            _lastCarry = default;
            _arrivedAt = default;
            _nextTravelOrder = default;
            State = BotPackRunState.Carry;
            return true;
        }

        if (cart.IsOut)
            _wagonBy = now + s_wagonLimit;
        var isDone = cart.IsOut && cart.Cargo == 0 && character.SkillTask == null && TradePackOf(character) == null;
        if (isDone || now >= _loadUntil || now >= _wagonBy || (character.LaborPower < SellLabor && !Config.FreeLabor))
        {
            End(character, now, BotPackRunOutcome.Sold);
            return false;
        }

        cart.Take(character, now);
        return true;
    }

    #endregion

    #region Carry

    private bool Carry(Character character, DateTime now)
    {
        var pack = TradePackOf(character);
        var position = character.Transform.World.Position;
        if (_isSailing)
        {
            if (bot.Brain.Sailor.IsBusy)
            {
                bot.Brain.Sailor.Update(character, now);
                return true;
            }

            return Land(character, now);
        }

        var remaining = MathUtil.CalculateDistance(position, WalkGoal);
        if (remaining < _bestRemaining - ProgressStep)
        {
            _bestRemaining = remaining;
            _progressAt = now;
        }

        // Waiting for a carriage or an airship and riding on it is not standing around
        if (bot.Brain.Passenger.IsBusy)
            _progressAt = now;
        else if (_lastCarry != default && now - _lastCarry > s_rideGap)
            _progressAt += now - _lastCarry;
        _lastCarry = now;

        var arrived = remaining <= ArriveRadius;
        var check = CheckRun(pack != null && pack.Id == _packItemId, now - _startedAt, TimeSpan.FromMinutes(Math.Max(1, Config.PackRunTimeoutMinutes)),
            now - _progressAt, TimeSpan.FromMinutes(Math.Max(1, Config.PackRunStallMinutes)), arrived);
        if (check != BotPackRunCheck.Continue)
        {
            End(character, now, check switch
            {
                BotPackRunCheck.Lost => BotPackRunOutcome.Lost,
                BotPackRunCheck.TimedOut => BotPackRunOutcome.TimedOut,
                _ => BotPackRunOutcome.Stalled
            });
            return false;
        }

        if (!arrived)
        {
            _arrivedAt = default;

            // A trip that is still going on finds its own way back after a fight or a death
            var travelling = IsTravelling?.Invoke(bot) ?? false;
            if (!travelling && (bot.Mover.IsIdle || (now >= _nextTravelOrder && now - _progressAt >= s_travelOrderInterval)))
            {
                _nextTravelOrder = now + s_travelOrderInterval;
                Travel(WalkGoal);
            }

            return true;
        }

        if (_voyage != null)
        {
            // The wagon stays ashore
            if (!character.IsRiding && bot.Brain.Cart.Driven == null && !bot.Brain.Cart.IsCalling)
            {
                _isSailing = true;
                bot.Brain.Sailor.Start(_voyage, now);
            }

            return true;
        }

        // The wagon waits here until everything on it is sold
        if (HasLoad)
            bot.Brain.Cart.IsHeld = true;

        if (_arrivedAt == default)
        {
            _arrivedAt = now;
            _nextTravelOrder = default;
        }

        var npc = FindTrader(character, _trader.NpcTemplateId);
        if (npc == null)
        {
            // Not spawned, or killed: the bot waits where it should be for a while, then looks for another trader
            if (now - _arrivedAt > s_traderWait)
                return NextTrader(character, now);
            if (remaining > StandDistance * 2 && bot.Mover.IsIdle)
                bot.Mover.Goto(_trader.Position);
            return true;
        }

        var npcPosition = npc.Transform.World.Position;
        if (MathUtil.CalculateDistance(position, npcPosition) > SellDistance)
        {
            if (now - _arrivedAt > s_approachTimeout)
                return NextTrader(character, now);

            if (bot.Mover.IsIdle || now >= _nextTravelOrder)
            {
                _nextTravelOrder = now + s_approachOrderInterval;
                bot.Mover.Goto(BotSteering.ApproachPoint(position, npcPosition, StandDistance));
            }

            return true;
        }

        bot.Mover.Stop();
        _npc = npc;
        State = BotPackRunState.Sell;

        // A player needs a moment to open the trader's window
        if (now >= _sellAt)
            _sellAt = now + TimeSpan.FromSeconds(1 + Random.Shared.NextDouble() * 2);
        return true;
    }

    /// <summary>
    /// Goes on after a voyage, to the trader or to one the bot can walk to when it had to turn back
    /// </summary>
    private bool Land(Character character, DateTime now)
    {
        _isSailing = false;
        _voyage = null;
        _startedAt = now;
        if (!bot.Brain.Sailor.HasArrived)
        {
            var pack = TradePackOf(character);
            var spot = pack == null || s_catalog == null
                ? null
                : PlanTrader(s_catalog, pack.TemplateId, pack.Template.SpecialtyZoneId, character.Transform.World.Position, 0f, true, now, Random.Shared);
            if (spot == null)
            {
                End(character, now, BotPackRunOutcome.NoBuyer);
                return false;
            }

            _trader = spot;
        }

        StartCarrying(character, now);
        return true;
    }

    private static Npc FindTrader(Character character, uint npcTemplateId)
    {
        Npc best = null;
        var bestDistance = float.MaxValue;
        foreach (var npc in WorldManager.GetAround<Npc>(character, LookRadius))
        {
            if (npc == null || npc.TemplateId != npcTemplateId || npc.IsDead || npc.ObjId == 0)
                continue;

            var distance = character.GetDistanceTo(npc);
            if (distance >= bestDistance)
                continue;

            best = npc;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>
    /// Gives up on the trader the bot went to and carries the pack to another one, if there is one
    /// </summary>
    private bool NextTrader(Character character, DateTime now)
    {
        s_ignoredTraders[_trader.Index] = now + s_traderIgnoreTime;

        var catalog = s_catalog;
        var pack = TradePackOf(character);
        var spot = catalog == null || pack == null
            ? null
            : PlanTrader(catalog, pack.TemplateId, pack.Template.SpecialtyZoneId, character.Transform.World.Position, 0f, true, now, Random.Shared);
        if (spot == null)
        {
            End(character, now, BotPackRunOutcome.NoBuyer);
            return false;
        }

        Logger.Info($"Bot {bot.Name} could not sell its pack to NPC {_trader.NpcTemplateId}, it goes on to NPC {spot.NpcTemplateId}");
        _trader = spot;
        StartCarrying(character, now);
        return true;
    }

    #endregion

    #region Sell

    private bool Sell(Character character, DateTime now)
    {
        var pack = TradePackOf(character);
        if (pack == null || pack.Id != _packItemId)
        {
            End(character, now, BotPackRunOutcome.Lost);
            return false;
        }

        if (now - _startedAt > TimeSpan.FromMinutes(Math.Max(1, Config.PackRunTimeoutMinutes)))
        {
            End(character, now, BotPackRunOutcome.TimedOut);
            return false;
        }

        if (now < _sellAt)
            return true;

        var npc = _npc;
        if (npc == null || npc.ObjId == 0 || npc.IsDead
            || MathUtil.CalculateDistance(character.Transform.World.Position, npc.Transform.World.Position) > SellRange)
        {
            // The trader walked off or the bot was pushed away
            State = BotPackRunState.Carry;
            return true;
        }

        if (character.LaborPower < SellLabor)
        {
            if (!Config.FreeLabor)
            {
                End(character, now, BotPackRunOutcome.NoLabor);
                return false;
            }

            character.ChangeLabor(200, 0);
        }

        // A client asks for the going rate when the trader's window opens. Field order of CSSpecialtyRatioPacket.
        bot.Send<CSSpecialtyRatioPacket>(stream => stream.Write(0u));
        var rate = SpecialtyManager.Instance.GetRatioForSpecialty(character);
        var bundleItem = SpecialtyManager.Instance.GetSpecialtyBundleItem(pack.TemplateId, _trader.BundleId);
        var expected = bundleItem == null ? 0 : ExpectedPayout(BasePrice(bundleItem.Profit, bundleItem.Ratio, pack.Template.Refund), rate);

        var npcObjId = npc.ObjId;
        var packTemplateId = pack.TemplateId;
        // Field order of CSSellBackpackGoodsPacket
        bot.Send<CSSellBackpackGoodsPacket>(stream => stream.WriteBc(npcObjId));

        if (TradePackOf(character)?.Id == _packItemId)
        {
            // The server left the pack where it is: too far, no labor, or this trader does not take it
            Interlocked.Increment(ref s_salesRefused);
            if (++_sellAttempts >= SellAttempts)
                return NextTrader(character, now);

            _sellAt = now + TimeSpan.FromSeconds(3);
            State = BotPackRunState.Carry;
            return true;
        }

        if (_trader.PaysCoins)
            Interlocked.Add(ref s_expectedCopper, expected);
        var delay = AppConfiguration.Instance.Specialty.TradePackMailDelayInMinutes;
        Logger.Info($"Bot {bot.Name} sold pack {packTemplateId} to NPC {_trader.NpcTemplateId} in zone group {_trader.ZoneGroupId} at {rate}% "
                    + $"after {(now - _startedAt).TotalMinutes:F1} minutes, about {expected} {(_trader.PaysCoins ? "copper" : "in items")} "
                    + $"comes by mail in {delay:F0} minutes");
        Interlocked.Increment(ref s_sold);
        if (HasLoad)
        {
            State = BotPackRunState.Unload;
            _packItemId = 0;
            _loadUntil = now + s_unloadLimit;
            _wagonBy = now + s_wagonLimit;
            return true;
        }

        End(character, now, BotPackRunOutcome.Sold);
        return false;
    }

    #endregion

    #region Ending

    /// <summary>
    /// Ends the run: the bot is free again, and a pack it could not sell is thrown away
    /// </summary>
    private void End(Character character, DateTime now, BotPackRunOutcome outcome)
    {
        var wasBusy = IsBusy;
        var failed = outcome is BotPackRunOutcome.TimedOut or BotPackRunOutcome.Stalled or BotPackRunOutcome.NoBuyer or BotPackRunOutcome.NoLabor;

        switch (outcome)
        {
            case BotPackRunOutcome.Lost:
                Interlocked.Increment(ref s_lost);
                break;
            case BotPackRunOutcome.TimedOut:
                Interlocked.Increment(ref s_timedOut);
                break;
            case BotPackRunOutcome.Stalled:
                Interlocked.Increment(ref s_stalled);
                break;
            case BotPackRunOutcome.NoBuyer:
                Interlocked.Increment(ref s_noBuyer);
                break;
            case BotPackRunOutcome.NoPack:
                Interlocked.Increment(ref s_noPack);
                break;
            case BotPackRunOutcome.NoLabor:
                Interlocked.Increment(ref s_noLabor);
                break;
        }

        if (outcome != BotPackRunOutcome.Sold && wasBusy)
            Logger.Info($"Bot {bot.Name} ended its pack run with pack {_packTemplateId} for NPC {_trader?.NpcTemplateId}: {outcome}");

        var pack = TradePackOf(character);
        var ownPack = pack != null && pack.Id == _packItemId;
        Abort(now);
        LastOutcome = outcome;
        if (wasBusy)
            bot.Mover.Stop();

        if (ownPack && failed && Config.PackDestroyOnFailure)
            DestroyPack(character, pack);

        if (TradePackOf(character) == null)
            RestoreGlider(character);
    }

    /// <summary>
    /// Drops the run without touching the game: the state only
    /// </summary>
    private void Abort(DateTime now)
    {
        if (State != BotPackRunState.Idle)
            Interlocked.Decrement(ref s_active);

        State = BotPackRunState.Idle;
        HasLoad = false;
        bot.Brain.Cart.IsHeld = false;
        _maker.Reset();
        bot.Brain.Sailor.Reset();
        _voyage = null;
        _isSailing = false;
        LastOutcome = BotPackRunOutcome.Stopped;
        _trader = null;
        _npc = null;
        _packItemId = 0;
        _nextCheck = now + TimeSpan.FromMinutes(Math.Max(1, Config.PackRunCooldownMinutes));
    }

    private static void DestroyPack(Character character, Item pack)
    {
        // The call the server makes when a pack is sold, without the sale
        character.Inventory.Equipment.ConsumeItem(ItemTaskType.Destroy, pack.TemplateId, 1, pack);
    }

    /// <summary>
    /// Puts the glider the pack pushed into the bag back on, the way the server does when a pack is put down
    /// </summary>
    private static void RestoreGlider(Character character)
    {
        var inventory = character?.Inventory;
        if (inventory == null || inventory.PreviousBackPackItemId == 0)
            return;

        var glider = inventory.Bag.GetItemByItemId(inventory.PreviousBackPackItemId);
        inventory.PreviousBackPackItemId = 0;
        if (glider == null || glider.SlotType != SlotType.Inventory || inventory.GetEquippedBySlot(EquipmentItemSlot.Backpack) != null)
            return;

        inventory.SplitOrMoveItem(ItemTaskType.SwapItems, glider.Id, glider.SlotType, (byte)glider.Slot, 0, SlotType.Equipment,
            (int)EquipmentItemSlot.Backpack);
    }

    /// <summary>
    /// Takes the pack the bot dropped when it died out of the world. Left alone it would lie there for good:
    /// the server saves it, and nobody comes back for it.
    /// </summary>
    private void RemoveDroppedPack(Character character)
    {
        var packItemId = _packItemId;
        if (packItemId == 0)
            return;

        foreach (var doodad in WorldManager.GetAround<Doodad>(character, DroppedPackRadius))
        {
            if (doodad == null || doodad.ItemId != packItemId || doodad.ParentObjId != 0)
                continue;

            doodad.Delete();
            Interlocked.Increment(ref s_droppedRemoved);
            return;
        }
    }

    /// <summary>
    /// Takes the payments for sold packs out of the bot's mail. A payment arrives some hours after the sale.
    /// </summary>
    private void CollectPayment(Character character)
    {
        var mails = MailManager.Instance.GetCurrentMailList(character.Id).Values
            .Where(mail => mail.MailType == MailType.SysSellBackpack && mail.Header.ReceiverId == character.Id)
            .OrderBy(mail => mail.Id)
            .Take(MailsPerPass)
            .ToList();

        foreach (var mail in mails)
        {
            var mailId = mail.Id;
            // Field order of CSTakeAllAttachmentItemPacket
            bot.Send<CSTakeAllAttachmentItemPacket>(stream => stream.Write(mailId));
            if (MailManager.Instance.GetMailById(mailId) == null)
                Interlocked.Increment(ref s_paymentsTaken);
        }
    }

    private static void LogError(Exception e, string message)
    {
        var nowTicks = DateTime.UtcNow.Ticks;
        var next = Interlocked.Read(ref s_nextErrorLogTicks);
        if (nowTicks < next || Interlocked.CompareExchange(ref s_nextErrorLogTicks, nowTicks + s_errorLogInterval.Ticks, next) != next)
            return;

        Logger.Warn(e, message);
    }

    #endregion

    #region Catalog

    /// <summary>A place a trader that buys packs spawns</summary>
    private sealed record TraderSpot(int Index, uint NpcTemplateId, uint BundleId, uint ZoneGroupId, JVector Position, bool PaysCoins);

    /// <summary>What the game data says about packs and the traders that buy them, read once</summary>
    private sealed class Catalog
    {
        public uint WorldId { get; init; }
        public Dictionary<uint, List<uint>> PacksByZone { get; init; }
        public List<TraderSpot> Traders { get; init; }
        public int PackCount { get; init; }
    }

    private static Catalog GetCatalog(WorldInstance world)
    {
        var catalog = s_catalog;
        if (catalog != null || world?.SpawnManager == null)
            return catalog;

        // Built without a lock: only the brain loop comes here, and a second copy would do no harm
        catalog = BuildCatalog(world);
        s_catalog = catalog;
        return catalog;
    }

    private static Catalog BuildCatalog(WorldInstance world)
    {
        // Which bundle each trader takes, by the trader's NPC template
        var bundles = new Dictionary<uint, uint>();
        foreach (var specialtyNpc in SpecialtyManager.Instance.GetSpecialtyNpcs())
            bundles[specialtyNpc.NpcId] = specialtyNpc.SpecialtyBundleId;

        var traders = new List<TraderSpot>();
        var seen = new HashSet<(uint, int, int)>();
        foreach (var spawner in world.SpawnManager.GetAllSpawners().Values.SelectMany(list => list))
        {
            var where = spawner.Position;
            if (where == null)
                continue;

            // A spawner lists its NPC both as its unit and as a member
            var templateIds = new HashSet<uint> { spawner.UnitId };
            foreach (var member in spawner.SpawnableNpcs)
                templateIds.Add(member.MemberId);

            foreach (var templateId in templateIds)
            {
                if (templateId == 0 || !bundles.TryGetValue(templateId, out var bundleId))
                    continue;
                if (!seen.Add((templateId, (int)where.X, (int)where.Y)))
                    continue;

                var zoneKey = WorldManager.Instance.GetZoneId(world.Template, where.X, where.Y);
                var zoneGroupId = ZoneManager.Instance.GetZoneByKey(zoneKey)?.GroupId ?? 0;
                var paysCoins = (NpcManager.Instance.GetTemplate(templateId)?.SpecialtyCoinId ?? 0) == 0;
                traders.Add(new TraderSpot(traders.Count, templateId, bundleId, zoneGroupId, new JVector(where.X, where.Y, where.Z), paysCoins));
            }
        }

        // The packs of each zone that at least one placed trader takes
        var placedBundles = traders.Select(trader => trader.BundleId).ToHashSet();
        var packsByZone = new Dictionary<uint, List<uint>>();
        var packCount = 0;
        var unsold = 0;
        var zoneless = 0;
        foreach (var template in ItemManager.Instance.GetAllItems())
        {
            if (!IsTradePack(template))
                continue;

            if (!placedBundles.Any(bundleId => SpecialtyManager.Instance.GetSpecialtyBundleItem(template.Id, bundleId) != null))
            {
                unsold++;
                continue;
            }

            if (template.SpecialtyZoneId == 0)
            {
                zoneless++;
                continue;
            }

            if (!packsByZone.TryGetValue(template.SpecialtyZoneId, out var packs))
                packsByZone[template.SpecialtyZoneId] = packs = [];
            packs.Add(template.Id);
            packCount++;
        }

        foreach (var packs in packsByZone.Values)
            packs.Sort();

        Logger.Info($"Bot pack runs: {packCount} packs of {packsByZone.Count} zone groups have a buyer, {unsold} packs have none and {zoneless} "
                    + $"belong to no zone; {traders.Count} trader spawns of {traders.Select(trader => trader.NpcTemplateId).Distinct().Count()} NPCs "
                    + $"in {traders.Select(trader => trader.ZoneGroupId).Distinct().Count()} zone groups, {traders.Count(trader => trader.PaysCoins)} "
                    + $"of them pay in coins ({bundles.Count} trader NPCs in the game data)");

        return new Catalog { WorldId = world.Id, PacksByZone = packsByZone, Traders = traders, PackCount = packCount };
    }

    #endregion
}
