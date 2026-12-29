using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.NPChar;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about money, about outgrowing a place and about the periodic refresh that need no game state,
/// so they can be tested on their own
/// </summary>
public static class BotPopulationRules
{
    /// <summary>The level of a place is the average over this many of the last mobs fought there</summary>
    private const int AreaWindow = 10;

    private static int s_refreshed;
    private static int s_refreshSkipped;
    private static int s_levelMoves;
    private static int s_levelArrivals;
    private static int s_levelNowhere;
    private static int s_gearFromMerchants;
    private static int s_gearFromAuction;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_refreshed} bots refreshed, {s_refreshSkipped} refreshes with nothing to change, {s_levelMoves} moves to a place of the bot's level " +
        $"({s_levelArrivals} arrived, {s_levelNowhere} times nowhere to go), gear bought from merchants {s_gearFromMerchants} times " +
        $"and at the auction house {s_gearFromAuction} times";

    public static void CountRefreshed() => Interlocked.Increment(ref s_refreshed);
    public static void CountRefreshSkipped() => Interlocked.Increment(ref s_refreshSkipped);
    public static void CountLevelMove() => Interlocked.Increment(ref s_levelMoves);
    public static void CountLevelArrival() => Interlocked.Increment(ref s_levelArrivals);
    public static void CountLevelNowhere() => Interlocked.Increment(ref s_levelNowhere);
    public static void CountGearFromMerchant() => Interlocked.Increment(ref s_gearFromMerchants);
    public static void CountGearFromAuction() => Interlocked.Increment(ref s_gearFromAuction);

    /// <summary>
    /// Races for new bots. Each one goes to the race with the fewest bots, which also evens out a population that leans to one side.
    /// </summary>
    /// <param name="races">Races to choose from, the first one wins a tie</param>
    /// <param name="existing">Race of every bot there is</param>
    /// <param name="count">How many new bots there will be</param>
    public static List<Race> PickRaces(IReadOnlyList<Race> races, IEnumerable<Race> existing, int count)
    {
        var picked = new List<Race>();
        if (races.Count == 0)
            return picked;

        var bots = races.ToDictionary(race => race, _ => 0);
        foreach (var race in existing)
        {
            if (bots.TryGetValue(race, out var number))
                bots[race] = number + 1;
        }

        for (var i = 0; i < count; i++)
        {
            var rarest = races.MinBy(race => bots[race]);
            bots[rarest]++;
            picked.Add(rarest);
        }

        return picked;
    }

    /// <summary>The savings a bot of a level keeps back, in copper</summary>
    public static long Reserve(int level, int perLevel)
    {
        return (long)Math.Max(0, level) * Math.Max(0, perLevel);
    }

    /// <summary>What a bot may spend on things it does not need, which is whatever it has beyond its savings</summary>
    public static long ForWhims(long money, long reserve)
    {
        return Math.Max(0, money - Math.Max(0, reserve));
    }

    /// <summary>What a bot pays at most for one piece of gear</summary>
    public static long ForGear(long money, int sharePercent)
    {
        return Math.Max(0, money) * Math.Clamp(sharePercent, 0, 100) / 100;
    }

    /// <summary>The level of the mobs in a place, after one more of them was fought</summary>
    /// <param name="current">The level so far</param>
    /// <param name="samples">How many mobs went into it</param>
    /// <param name="mobLevel">Level of the new mob</param>
    public static float AreaLevel(float current, int samples, int mobLevel)
    {
        if (samples <= 0)
            return mobLevel;

        return current + (mobLevel - current) / Math.Min(samples + 1, AreaWindow);
    }

    /// <summary>A bot has outgrown a place once it has fought enough mobs there and they are well below its level</summary>
    public static bool Outleveled(int level, float areaLevel, int samples, int minSamples, int gap)
    {
        return gap > 0 && samples >= Math.Max(1, minSamples) && level - areaLevel >= gap;
    }

    /// <summary>How long until a bot is refreshed again</summary>
    /// <param name="roll">A random number from 0 up to but not including 1</param>
    public static TimeSpan RefreshDelay(double hoursMin, double hoursMax, double roll)
    {
        var low = Math.Max(0.05, Math.Min(hoursMin, hoursMax));
        var high = Math.Max(low, Math.Max(hoursMin, hoursMax));
        return TimeSpan.FromHours(low + (high - low) * Math.Clamp(roll, 0, 1));
    }

    /// <summary>A refresh is only worth a logout when it raises the bot's level or hands out gear</summary>
    public static bool RefreshChanges(int level, int rolledLevel, bool givesGear)
    {
        return rolledLevel > level || givesGear;
    }
}

/// <summary>
/// Buys armor and weapons from the merchants around a bot when they sell something better than what it wears
/// </summary>
public class BotGearShopper(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(2);

    private DateTime _nextCheck;
    private DateTime _nextShop;
    private DateTime _shopDeadline;
    private bool _shopping;
    private bool _busy;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// Called while the bot is not fighting
    /// </summary>
    /// <returns>True while the bot is walking up to a merchant and should do nothing else</returns>
    public bool Update(Character character, DateTime now)
    {
        if (!Config.BuyGear)
            return false;
        if (now < _nextCheck)
            return _busy;
        _nextCheck = now + s_interval;
        _busy = false;

        try
        {
            _busy = Shop(character, now);
        }
        catch (Exception e)
        {
            _shopping = false;
            _nextShop = now + TimeSpan.FromMinutes(5);
            Logger.Warn(e, $"Bot {bot.Name} could not shop for gear");
        }

        return _busy;
    }

    private bool Shop(Character character, DateTime now)
    {
        if (now < _nextShop)
            return false;

        var later = now + TimeSpan.FromMinutes(Math.Max(1, Config.BuyGearMinutes));
        var bag = character.Inventory.Bag;
        if (bag.FreeSlotCount < 2)
        {
            _nextShop = later;
            return false;
        }

        // Something better is in the bag already and only has to be put on
        foreach (var item in bag.Items.ToList())
        {
            if (BotOutfitter.WantsGear(character, item.Template, item.Grade))
            {
                _shopping = false;
                _nextShop = later;
                return false;
            }
        }

        var budget = Config.Budget ? BotPopulationRules.ForGear(character.Money, Config.BudgetGearPercent) : character.Money;
        Npc merchant = null;
        ItemTemplate pick = null;
        byte pickGrade = 0;
        foreach (var npc in WorldManager.GetAround<Npc>(character, Config.MerchantRadius))
        {
            if (npc.Template is not { Merchant: true, MerchantPackId: > 0 } || npc.IsDead || character.CanAttack(npc))
                continue;

            var goods = NpcManager.Instance.GetGoods(npc.Template.MerchantPackId);
            if (goods?.Items == null)
                continue;

            foreach (var entry in goods.Items)
            {
                var template = ItemManager.Instance.GetTemplate(entry.ItemTemplateId);
                if (template == null || template.Price <= 0 || template.Price > budget || !BotOutfitter.WantsGear(character, template, entry.Grade))
                    continue;
                if (pick != null && template.Level <= pick.Level)
                    continue;

                merchant = npc;
                pick = template;
                pickGrade = entry.Grade;
            }
        }

        if (merchant == null)
        {
            _shopping = false;
            _nextShop = later;
            return false;
        }

        if (character.GetDistanceTo(merchant) > BotMerchant.Reach)
        {
            if (!_shopping)
            {
                // A bot that is following someone or on its way somewhere does not turn off for a merchant
                if (!bot.Mover.IsIdle)
                {
                    _nextShop = now + TimeSpan.FromMinutes(1);
                    return false;
                }

                _shopping = true;
                _shopDeadline = now + TimeSpan.FromSeconds(40);
                bot.Mover.Goto(merchant.Transform.World.Position);
            }
            else if (now >= _shopDeadline)
            {
                _shopping = false;
                _nextShop = later;
                return false;
            }

            return true;
        }

        _shopping = false;
        _nextShop = now + TimeSpan.FromMinutes(1);
        var before = character.Money;
        BotMerchant.Buy(bot, merchant, pick.Id, pickGrade, 1);

        if (character.Money < before)
        {
            BotPopulationRules.CountGearFromMerchant();
            Logger.Info($"Bot {bot.Name} bought {pick.Name} ({pick.Id}) from merchant {merchant.TemplateId} for {before - character.Money} copper");
        }
        else
        {
            // Refused, so the same offer is not tried again right away
            _nextShop = later;
        }

        return false;
    }

    public void Reset()
    {
        _nextCheck = default;
        _nextShop = default;
        _shopping = false;
        _busy = false;
    }
}
