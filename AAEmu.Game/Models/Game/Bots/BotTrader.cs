using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Auction;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Mails;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Has a bot use the auction house: now and then it puts something from its bag up for sale or buys or bids on
/// a lot, and it empties its mailbox, which is where the auction house sends items and money.
/// The server does not ask for an auctioneer NPC to be near, so a bot trades from wherever it is.
/// </summary>
public class BotTrader(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How many lots a bot looks at before it decides there is nothing it wants</summary>
    private const int LotsLookedAt = 12;

    /// <summary>How many mails a bot empties in one go</summary>
    private const int MailsPerPass = 5;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_mailInterval = TimeSpan.FromMinutes(5);
    private static readonly string[] s_adverts =
    [
        "wts {0}, its on the auction house", "selling {0} on ah", "{0} up on the auction house, cheap", "put some {0} on the ah if anyone needs it",
        "wts {0}", "{0} on ah, go go go", "who needs {0}? check the auction house"
    ];

    private static volatile Dictionary<uint, long> s_market = [];
    private static long s_marketAt;
    private static int s_listed;
    private static int s_bought;
    private static int s_bids;
    private static int s_mails;

    private DateTime _nextCheck;
    private DateTime _nextTradeAt;
    private DateTime _nextMailAt;
    private DateTime _nextGearBuyAt;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: what bots did at the auction house since the server started</summary>
    public static string Diagnostics => $"{s_listed} lots put up, {s_bought} bought, {s_bids} bids, {s_mails} mails emptied";

    /// <summary>
    /// What one piece of each thing costs at the auction house right now, by the lowest buyout. Looked up once a minute.
    /// </summary>
    public static Dictionary<uint, long> MarketPrices()
    {
        var ticks = DateTime.UtcNow.Ticks;
        var last = Interlocked.Read(ref s_marketAt);
        if (ticks - last < TimeSpan.TicksPerMinute || Interlocked.CompareExchange(ref s_marketAt, ticks, last) != last)
            return s_market;

        var prices = new Dictionary<uint, long>();
        foreach (var lot in AuctionManager.Instance.AuctionLots.Values)
        {
            var template = lot.Item?.Template;
            if (template == null || lot.DirectMoney <= 0)
                continue;

            var unit = Math.Max(1L, lot.DirectMoney / Math.Max(1, lot.Item.Count));
            if (!prices.TryGetValue(template.Id, out var known) || unit < known)
                prices[template.Id] = unit;
        }

        s_market = prices;
        return prices;
    }

    public void Reset()
    {
        _nextTradeAt = default;
        _nextMailAt = default;
        _nextGearBuyAt = default;
    }

    /// <summary>
    /// Whether the bot's next turn at the auction house and its next look into the mailbox are due. Plans both
    /// the way <see cref="Update"/> does on its first call and does neither, for <see cref="BotErrands"/>.
    /// </summary>
    public (bool Trade, bool Mail) Due(DateTime now)
    {
        if (_nextMailAt == default)
            _nextMailAt = now + TimeSpan.FromSeconds(Random.Shared.Next(30, 300));
        if (_nextTradeAt == default)
            _nextTradeAt = NextTradeTime(now);

        return (now >= _nextTradeAt, now >= _nextMailAt);
    }

    #region Rules

    /// <summary>
    /// What one piece of an item is worth to a bot, in copper. A merchant pays about a quarter of what something is worth.
    /// </summary>
    public static long FairValue(int refund, int price)
    {
        return refund > 0 ? refund * 4L : Math.Max(0, price);
    }

    /// <summary>
    /// The prices a bot asks for a stack: a buyout somewhere around the fair value and a lower starting bid
    /// </summary>
    public static (int Start, int Buyout) AskingPrice(long fairUnitValue, int count, Random random)
    {
        var total = Math.Max(1L, fairUnitValue) * Math.Max(1, count);
        var buyout = Math.Clamp((long)(total * (0.6 + random.NextDouble())), 2L, int.MaxValue);
        var start = Math.Clamp((long)(buyout * (0.5 + random.NextDouble() * 0.4)), 1L, buyout - 1);
        return ((int)start, (int)buyout);
    }

    /// <summary>
    /// How likely a bot is to pay a price, from 0 to 1. A bargain is nearly always taken, an overpriced lot rarely,
    /// and a bot never spends more than half of what it has.
    /// </summary>
    /// <param name="price">What the lot costs</param>
    /// <param name="fairTotal">What the bot thinks the lot is worth, 0 when it has no idea</param>
    /// <param name="money">What the bot has</param>
    public static double BuyChance(long price, long fairTotal, long money)
    {
        if (price <= 0 || price > money / 2)
            return 0;

        // Something without a known value is only bought when it costs next to nothing
        if (fairTotal <= 0)
            return price <= money / 10 ? 0.2 : 0;

        var ratio = (double)price / fairTotal;
        return ratio switch
        {
            <= 1.0 => 0.9,
            <= 2.0 => 0.5,
            <= 4.0 => 0.15,
            _ => 0
        };
    }

    /// <summary>
    /// The lowest bid that beats what is on a lot: the starting price, or five percent over the highest bid
    /// </summary>
    public static int NextBid(int startMoney, int bidMoney)
    {
        if (bidMoney <= 0)
            return Math.Max(1, startMoney);

        return (int)Math.Min(int.MaxValue, bidMoney + Math.Max(1L, bidMoney / 20));
    }

    /// <summary>
    /// Whether an item may go to the auction house: a merchant would take it, it is not bound and not for a quest
    /// </summary>
    public static bool CanSell(ItemTemplate template, bool soulBound, bool questItem)
    {
        // Its mount is not for sale
        if (template == null || soulBound || questItem || template is SummonMateTemplate || BotGliderRules.IsGlider(template))
            return false;
        if (!template.Sellable || template.LootQuestId != 0)
            return false;
        if (template.BindType is ItemBindType.BindOnPickup or ItemBindType.BindOnPickupPack)
            return false;

        return FairValue(template.Refund, template.Price) > 0;
    }

    #endregion

    /// <summary>
    /// Called while the bot is not fighting
    /// </summary>
    public void Update(Character character, DateTime now)
    {
        if (!Config.Auction || now < _nextCheck)
            return;
        _nextCheck = now + s_checkInterval;

        try
        {
            if (_nextMailAt == default)
                _nextMailAt = now + TimeSpan.FromSeconds(Random.Shared.Next(30, 300));
            if (_nextTradeAt == default)
                _nextTradeAt = NextTradeTime(now);

            if (now >= _nextMailAt)
            {
                _nextMailAt = now + s_mailInterval;
                CollectMail(character);
            }

            if (now < _nextTradeAt)
                return;
            _nextTradeAt = NextTradeTime(now);

            // Selling first when the bag is filling up, otherwise a coin toss
            var sell = character.Inventory.Bag.FreeSlotCount < Config.BagMinFreeSlots * 2 || Random.Shared.Next(2) == 0;
            if (sell ? !Sell(character) : !Buy(character))
            {
                if (sell)
                    Buy(character);
                else
                    Sell(character);
            }
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} could not use the auction house");
        }
    }

    private static DateTime NextTradeTime(DateTime now)
    {
        var low = Math.Max(1, Math.Min(Config.AuctionMinutesMin, Config.AuctionMinutesMax));
        var high = Math.Max(low, Math.Max(Config.AuctionMinutesMin, Config.AuctionMinutesMax));
        return now + TimeSpan.FromSeconds(Random.Shared.Next(low * 60, high * 60 + 1));
    }

    private bool Sell(Character character)
    {
        var lots = AuctionManager.Instance.AuctionLots.Values;
        var ownLots = 0;
        var botLots = 0;
        foreach (var lot in lots)
        {
            if (lot.ClientId == character.Id)
                ownLots++;
            if (BotManager.IsBotAccount(NameManager.Instance.GetCharacterAccount(lot.ClientId)))
                botLots++;
        }

        if (ownLots >= Config.AuctionMaxLotsPerBot || botLots >= Config.AuctionMaxBotLots)
            return false;

        // What is kept for a recipe stays in the bag, and what the bot made to sell goes up first
        var crafter = bot.Brain.Crafter;
        var questItems = BotOutfitter.QuestItems(character);
        var candidates = character.Inventory.Bag.Items
            .Where(item => CanSell(item.Template, item.HasFlag(ItemFlag.SoulBound), questItems.Contains(item.TemplateId))
                           && !crafter.Reserved.Contains(item.TemplateId))
            .ToList();
        if (candidates.Count == 0)
            return false;

        var random = Random.Shared;
        var crafted = candidates.Where(item => crafter.ForSale.Contains(item.TemplateId)).ToList();
        var chosen = crafted.Count > 0 ? crafted[random.Next(crafted.Count)] : candidates[random.Next(candidates.Count)];
        var template = chosen.Template;
        var unitValue = FairValue(template.Refund, template.Price);
        if (crafted.Count > 0 && MarketPrices().TryGetValue(template.Id, out var marketPrice))
            unitValue = Math.Max(unitValue, marketPrice);
        var (start, buyout) = AskingPrice(unitValue, chosen.Count, random);
        var duration = (AuctionDuration)random.Next(0, 4);

        // The listing fee is a percentage of the buyout, a bot that cannot pay it keeps the item
        var fee = buyout * 0.01 * ((int)duration + 1);
        if (character.Money < fee + 1)
            return false;

        var itemId = chosen.Id;
        // Field order of CSAuctionPostPacket
        bot.Send<CSAuctionPostPacket>(stream =>
        {
            stream.WriteBc(0); // auctioneer
            stream.WriteBc(0);
            stream.Write(itemId);
            stream.Write(start);
            stream.Write(buyout);
            stream.Write((byte)duration);
        });

        if (!AuctionManager.Instance.AuctionLots.Values.Any(lot => lot.Item?.Id == itemId))
            return false;

        Interlocked.Increment(ref s_listed);
        var name = LocalizationManager.Instance.Get("items", "name", template.Id, template.Name);
        Logger.Info($"Bot {bot.Name} put {chosen.Count} x {name} ({template.Id}) on the auction house, buyout {buyout}, start {start}");

        if (Config.Chatter && !string.IsNullOrWhiteSpace(name) && random.Next(100) < Config.AuctionAdvertPercent)
        {
            var advert = string.Format(s_adverts[random.Next(s_adverts.Length)], name);
            bot.Social.Chatter.Schedule(DateTime.UtcNow + TimeSpan.FromSeconds(random.Next(5, 30)), ChatType.Trade, null, advert);
        }

        return true;
    }

    private bool Buy(Character character)
    {
        var random = Random.Shared;
        var now = DateTime.UtcNow;
        if (character.Money <= 0)
            return false;
        if (BuyGoal(character, now) || BuyGear(character, now))
            return true;
        if (BuyMaterials(character, now))
            return true;

        // Savings are not for things the bot does not need
        var money = Config.Budget
            ? BotPopulationRules.ForWhims(character.Money, bot.Brain.Savings.Reserve(character))
            : character.Money;
        if (money <= 0)
            return false;

        // Players' lots are looked at before those of other bots, a sale is what a player hopes for
        var lots = AuctionManager.Instance.AuctionLots.Values
            .Where(lot => lot.ClientId != character.Id && lot.BidderId != character.Id && lot.Item?.Template != null
                          && lot.EndTime > now.AddMinutes(1))
            .Select(lot => (Lot: lot, FromBot: BotManager.IsBotAccount(NameManager.Instance.GetCharacterAccount(lot.ClientId))))
            .Where(entry => Config.AuctionBuyFromBots || !entry.FromBot)
            .OrderBy(entry => entry.FromBot)
            .ThenBy(_ => random.Next())
            .Take(LotsLookedAt)
            .ToList();

        foreach (var (lot, _) in lots)
        {
            var template = lot.Item.Template;
            var fair = FairValue(template.Refund, template.Price) * Math.Max(1, lot.Item.Count);

            if (lot.DirectMoney > 0 && random.NextDouble() < BuyChance(lot.DirectMoney, fair, money))
            {
                Bid(character, lot, lot.DirectMoney);
                Interlocked.Increment(ref s_bought);
                Logger.Info($"Bot {bot.Name} bought lot {lot.Id} ({lot.Item.Count} x item {template.Id}) from {lot.ClientName} for {lot.DirectMoney}");
                return true;
            }

            // A bid is cheaper than the buyout, so a bot that passed on the buyout may still bid
            var bid = NextBid(lot.StartMoney, lot.BidMoney);
            if ((lot.DirectMoney == 0 || bid < lot.DirectMoney) && random.NextDouble() < BuyChance(bid, fair, money) * 0.5)
            {
                Bid(character, lot, bid);
                Interlocked.Increment(ref s_bids);
                Logger.Info($"Bot {bot.Name} bid {bid} on lot {lot.Id} ({lot.Item.Count} x item {template.Id}) of {lot.ClientName}");
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Buys what the bot saves for when somebody sells it for less than it has to pay elsewhere
    /// </summary>
    private bool BuyGoal(Character character, DateTime now)
    {
        if (bot.Brain.Savings.FindLot(character, now) is not { } lot)
            return false;

        Bid(character, lot, lot.DirectMoney);
        Interlocked.Increment(ref s_bought);
        bot.Brain.Savings.Ordered(character, now);
        Logger.Info($"Bot {bot.Name} bought what it saved for at the auction house, lot {lot.Id} (item {lot.Item.Template.Id}) from {lot.ClientName} for {lot.DirectMoney}");
        return true;
    }

    /// <summary>
    /// Buys the best piece of gear on offer that is better than what the bot wears and that it can pay for
    /// </summary>
    private bool BuyGear(Character character, DateTime now)
    {
        if (!Config.BuyGear || !Config.BuyGearAuction || now < _nextGearBuyAt)
            return false;

        var budget = Config.Budget ? BotPopulationRules.ForGear(character.Money, Config.BudgetGearPercent) : character.Money;
        AuctionLot best = null;
        foreach (var lot in AuctionManager.Instance.AuctionLots.Values)
        {
            var template = lot.Item?.Template;
            if (template == null || lot.ClientId == character.Id || lot.DirectMoney <= 0 || lot.DirectMoney > budget
                || lot.EndTime <= now.AddMinutes(1))
                continue;

            // Nobody pays many times what a thing is worth, however much it is wanted
            var fair = FairValue(template.Refund, template.Price) * Math.Max(1, lot.Item.Count);
            if (fair > 0 && lot.DirectMoney > fair * 4)
                continue;
            if (!BotOutfitter.WantsGear(character, template, lot.Item.Grade))
                continue;
            if (!Config.AuctionBuyFromBots && BotManager.IsBotAccount(NameManager.Instance.GetCharacterAccount(lot.ClientId)))
                continue;

            if (best == null || template.Level > best.Item.Template.Level
                || (template.Level == best.Item.Template.Level && lot.DirectMoney < best.DirectMoney))
                best = lot;
        }

        if (best == null)
            return false;

        // The piece comes by mail, so the bot does not buy a second one in the meantime
        _nextGearBuyAt = now + TimeSpan.FromMinutes(30);
        Bid(character, best, best.DirectMoney);
        Interlocked.Increment(ref s_bought);
        BotPopulationRules.CountGearFromAuction();
        Logger.Info($"Bot {bot.Name} bought gear at the auction house, lot {best.Id} (item {best.Item.Template.Id}) from {best.ClientName} for {best.DirectMoney}");
        return true;
    }

    /// <summary>
    /// Buys the cheapest lot of a material the bot lacks for the recipe it has in mind
    /// </summary>
    private bool BuyMaterials(Character character, DateTime now)
    {
        var crafter = bot.Brain.Crafter;
        if (!Config.CraftBuyMaterials || crafter.Wanted.Count == 0)
            return false;

        var budget = Config.Budget
            ? BotPopulationRules.ForWhims(character.Money, bot.Brain.Savings.Reserve(character))
            : character.Money;
        AuctionLot best = null;
        var bestUnit = double.MaxValue;
        foreach (var lot in AuctionManager.Instance.AuctionLots.Values)
        {
            var template = lot.Item?.Template;
            if (template == null || lot.ClientId == character.Id || lot.DirectMoney <= 0 || lot.DirectMoney > budget
                || lot.EndTime <= now.AddMinutes(1) || !crafter.Wanted.TryGetValue(template.Id, out var need))
                continue;

            // A whole stack is too much for a recipe that lacks a handful
            var count = Math.Max(1, lot.Item.Count);
            if (count > need * 3)
                continue;
            if (!BotCraftRules.FairMaterialPrice(lot.DirectMoney, count, FairValue(template.Refund, template.Price), Config.CraftMaterialMaxMarkupPercent))
                continue;
            if (!Config.AuctionBuyFromBots && BotManager.IsBotAccount(NameManager.Instance.GetCharacterAccount(lot.ClientId)))
                continue;

            var unit = lot.DirectMoney / (double)count;
            if (unit < bestUnit)
            {
                best = lot;
                bestUnit = unit;
            }
        }

        if (best == null)
            return false;

        var bought = Math.Max(1, best.Item.Count);
        var templateId = best.Item.Template.Id;
        Bid(character, best, best.DirectMoney);
        Interlocked.Increment(ref s_bought);
        crafter.Bought(templateId, bought);
        Logger.Info($"Bot {bot.Name} bought materials at the auction house, lot {best.Id} ({bought} x item {templateId}) from {best.ClientName} for {best.DirectMoney}");
        return true;
    }

    /// <summary>
    /// Bids on a lot, a bid of the buyout price buys it. Goes straight to the auction manager: the packet for it
    /// carries a full copy of the lot, which only a client has.
    /// </summary>
    private static void Bid(Character character, AuctionLot lot, int money)
    {
        var bid = new AuctionBid
        {
            LotId = lot.Id,
            WorldId = (byte)character.Transform.WorldId,
            BidderId = character.Id,
            BidderName = character.Name,
            Money = money
        };
        AuctionManager.Instance.BidOnAuctionLot(character, 0, 0, lot, bid);
    }

    /// <summary>
    /// Takes what is attached to the bot's mail and throws the mail away. Sold lots arrive as money, bought and
    /// unsold lots as items, and nobody else empties a bot's mailbox.
    /// </summary>
    private void CollectMail(Character character)
    {
        var mails = MailManager.Instance.GetCurrentMailList(character.Id).Values
            .Where(mail => mail.Header.ReceiverId == character.Id && mail.MailType != MailType.Billing)
            .OrderBy(mail => mail.Id)
            .Take(MailsPerPass)
            .ToList();

        foreach (var mail in mails)
        {
            var mailId = mail.Id;
            if (mail.Header.Attachments > 0)
            {
                // Taking the money for a sale costs a point of labor
                if (character.LaborPower < 1 && Config.FreeLabor)
                    character.ChangeLabor(200, 0);

                bot.Send<CSTakeAllAttachmentItemPacket>(stream => stream.Write(mailId));
            }
            else
            {
                bot.Send<CSDeleteMailPacket>(stream =>
                {
                    stream.Write(mailId);
                    stream.Write(false); // not a sent mail
                });
            }

            if (MailManager.Instance.GetMailById(mailId) == null)
                Interlocked.Increment(ref s_mails);
        }
    }
}
