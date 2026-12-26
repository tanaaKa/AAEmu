using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Units;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>How a bot in a party deals with enemies</summary>
public enum BotStance
{
    /// <summary>Helps with the leader's fights, the usual way</summary>
    Assist,

    /// <summary>Only fights what attacks it</summary>
    Defensive,

    /// <summary>Does not fight at all</summary>
    Passive
}

/// <summary>
/// The parts of a leader's orders that need no game state, so they can be tested on their own
/// </summary>
public static class BotOrderRules
{
    private const long CopperPerSilver = 100;
    private const long CopperPerGold = 10000;

    /// <summary>
    /// Finds the thing a player means by a name. A name that fits exactly wins over one that only contains the words.
    /// </summary>
    /// <returns>Index of the match, -1 when nothing fits</returns>
    public static int FindByName(IReadOnlyList<string> names, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return -1;

        var wanted = query.Trim();
        var contains = -1;
        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i];
            if (string.IsNullOrEmpty(name))
                continue;
            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                return i;
            if (contains < 0 && name.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                contains = i;
        }

        return contains;
    }

    /// <summary>
    /// Reads an amount of money such as "money 2g 50s", "gold 3" or "money 40c". A number without a letter is gold.
    /// </summary>
    /// <returns>False when the text does not ask for money</returns>
    public static bool TryParseMoney(string text, out long copper)
    {
        copper = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] is not ("money" or "gold" or "coin" or "coins"))
            return false;

        for (var i = 1; i < parts.Length; i++)
        {
            var part = parts[i];
            var unit = CopperPerGold;
            if (part.EndsWith('g'))
                part = part[..^1];
            else if (part.EndsWith('s'))
                (part, unit) = (part[..^1], CopperPerSilver);
            else if (part.EndsWith('c'))
                (part, unit) = (part[..^1], 1);

            if (!long.TryParse(part, out var amount) || amount < 0 || amount > 1_000_000)
                return false;
            copper += amount * unit;
        }

        return copper > 0;
    }

    /// <summary>An amount of copper the way players write it</summary>
    public static string FormatMoney(long copper)
    {
        copper = Math.Max(0, copper);
        var gold = copper / CopperPerGold;
        var silver = copper % CopperPerGold / CopperPerSilver;
        var rest = copper % CopperPerSilver;
        return gold > 0 ? $"{gold}g {silver}s {rest}c" : silver > 0 ? $"{silver}s {rest}c" : $"{rest}c";
    }

    /// <summary>
    /// What a bot answers when asked what it carries, cut into chat lines of a readable length
    /// </summary>
    public static List<string> DescribeBag(IEnumerable<(string Name, int Count)> stacks, long money, int maxLines)
    {
        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, count) in stacks)
        {
            if (!string.IsNullOrWhiteSpace(name))
                totals[name] = totals.GetValueOrDefault(name) + Math.Max(1, count);
        }

        var lines = new List<string>();
        var line = $"I have {FormatMoney(money)}";
        foreach (var (name, count) in totals.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var entry = count > 1 ? $"{name} x{count}" : name;
            if (line.Length + entry.Length + 2 > 180)
            {
                lines.Add(line);
                line = entry;
                if (lines.Count >= maxLines)
                    break;
            }
            else
            {
                line += ", " + entry;
            }
        }

        if (lines.Count < maxLines)
            lines.Add(line);
        else
            lines[^1] += ", and more";
        return lines;
    }

    /// <summary>Whether a bot in a party may look for something to fight</summary>
    /// <param name="hasLeader">The bot is in a party</param>
    /// <param name="stance">How it was told to deal with enemies</param>
    /// <param name="stayClose">It was told to stay near the leader</param>
    /// <param name="leaderDistance">How far the leader is, in meters</param>
    /// <param name="closeRange">How far from the leader it may fight when told to stay near</param>
    public static bool MayFight(bool hasLeader, BotStance stance, bool stayClose, float leaderDistance, float closeRange)
    {
        if (!hasLeader)
            return true;
        if (stance == BotStance.Passive)
            return false;

        return !stayClose || leaderDistance <= closeRange;
    }
}

/// <summary>
/// The orders of a player in the party that go beyond follow, stay and attack. The bot shows what it carries, hands
/// things over in a trade, sells its junk, puts on a named item, casts a named skill and changes how it behaves.
/// </summary>
public class BotOrders(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How far from the leader a bot that was told to stay near still fights, in meters</summary>
    public const float CloseRange = 20f;

    private static readonly TimeSpan s_offerTimeout = TimeSpan.FromSeconds(60);

    private static int s_orders;
    private static int s_offers;

    private Character _offerTo;
    private ulong _offerItemId;
    private long _offerMoney;
    private DateTime _offerUntil;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_orders} orders followed, {s_offers} trades offered";

    public BotStance Stance { get; private set; }

    /// <summary>False when the leader told the bot to leave corpses alone</summary>
    public bool Loot { get; private set; } = true;

    /// <summary>True when the leader told the bot to stay near</summary>
    public bool StayClose { get; private set; }

    /// <summary>
    /// Back to the usual behaviour, for when the bot leaves its party or the world
    /// </summary>
    public void Reset()
    {
        Stance = BotStance.Assist;
        Loot = true;
        StayClose = false;
        _offerTo = null;
        _offerItemId = 0;
        _offerMoney = 0;
    }

    /// <summary>
    /// Whether the bot may look for a fight or stay in the one it has
    /// </summary>
    public bool MayFight(Character character)
    {
        var leader = bot.Social.Leader;
        if (leader == null || character.IsInDuel)
            return true;

        return BotOrderRules.MayFight(true, Stance, StayClose, character.GetDistanceTo(leader), CloseRange);
    }

    /// <summary>
    /// Follows one of the orders this class knows
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="leader">Who gave the order</param>
    /// <param name="command">The order</param>
    /// <param name="argument">What came after the first word</param>
    /// <param name="whispered">The order was whispered to this bot or named it in party chat, and was not simply said to all</param>
    /// <param name="say">Whispers an answer to the leader, stays silent when another bot answers for it</param>
    /// <returns>False when the order is not one of these</returns>
    public bool Handle(Character character, Character leader, BotChatCommand command, string argument, bool whispered, Action<string> say)
    {
        switch (command)
        {
            case BotChatCommand.Passive:
                SetStance(BotStance.Passive, whispered, say, "I will not fight");
                bot.Brain.StopCombat();
                bot.Social.FollowLeader();
                return true;
            case BotChatCommand.Defensive:
                SetStance(BotStance.Defensive, whispered, say, "I will only fight what attacks me");
                return true;
            case BotChatCommand.Aggressive:
                SetStance(BotStance.Assist, whispered, say, "I will help in fights");
                return true;
            case BotChatCommand.Loot or BotChatCommand.NoLoot:
                if (!Config.Strategies)
                    return true;
                Loot = command == BotChatCommand.Loot;
                Count(whispered, say, Loot ? "I will loot what I kill" : "I will leave the loot alone");
                return true;
            case BotChatCommand.Tight or BotChatCommand.Loose:
                if (!Config.Strategies)
                    return true;
                StayClose = command == BotChatCommand.Tight;
                Count(whispered, say, StayClose ? $"Staying near {NameFor(leader)}" : "I will go where the fight is");
                return true;
            case BotChatCommand.Strategy:
                say($"I am {Stance.ToString().ToLowerInvariant()}, {(Loot ? "looting" : "not looting")}, {(StayClose ? $"staying near {NameFor(leader)}" : "free to roam")}");
                return true;
            case BotChatCommand.Bags or BotChatCommand.Give or BotChatCommand.Sell or BotChatCommand.Equip or BotChatCommand.Use:
                break;
            default:
                return false;
        }

        if (!Config.Orders)
            return true;

        // Said to nobody in particular, it could just as well be conversation
        if (!whispered)
            return true;

        Interlocked.Increment(ref s_orders);
        try
        {
            switch (command)
            {
                case BotChatCommand.Bags:
                    var stacks = character.Inventory.Bag.Items.ToList().Select(item => (ItemName(item), item.Count));
                    foreach (var line in BotOrderRules.DescribeBag(stacks, character.Money, 3))
                        say(line);
                    break;
                case BotChatCommand.Give:
                    Give(character, leader, argument, say);
                    break;
                case BotChatCommand.Sell:
                    say(bot.Brain.Outfitter.SellNow(character));
                    break;
                case BotChatCommand.Equip:
                    say(bot.Brain.Outfitter.EquipNamed(character, argument, ItemName));
                    break;
                case BotChatCommand.Use:
                    say(bot.Brain.CastNamed(argument, leader.CurrentTarget as Unit));
                    break;
            }
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} could not follow the order {command}");
            say("That did not work");
        }

        return true;
    }

    /// <summary>How to speak of whom the bot goes with to the player who gave an order</summary>
    private string NameFor(Character speaker)
    {
        return bot.Social.Leader is { } leader && leader.Id != speaker.Id ? leader.Name : "you";
    }

    private void SetStance(BotStance stance, bool whispered, Action<string> say, string answer)
    {
        if (!Config.Strategies)
            return;

        Stance = stance;
        Count(whispered, say, answer);
    }

    private static void Count(bool whispered, Action<string> say, string answer)
    {
        Interlocked.Increment(ref s_orders);
        // An order to the whole party is not answered by every bot in it
        if (whispered)
            say(answer);
    }

    /// <summary>
    /// Asks the leader for a trade in which the bot will put up what was asked for
    /// </summary>
    private void Give(Character character, Character leader, string argument, Action<string> say)
    {
        if (!Config.OrderGive)
        {
            say("I keep my things");
            return;
        }

        if (string.IsNullOrWhiteSpace(argument))
        {
            say("Give what? Name an item from my bags, or say money and an amount");
            return;
        }

        if (character.GetDistanceTo(leader) > 8f)
        {
            say("Come closer first");
            return;
        }

        ulong itemId = 0;
        long money = 0;
        string what;
        if (BotOrderRules.TryParseMoney(argument, out money))
        {
            if (!Config.OrderGiveMoney)
            {
                say("I keep my money");
                return;
            }

            if (money > character.Money || money > int.MaxValue)
            {
                say($"I only have {BotOrderRules.FormatMoney(character.Money)}");
                return;
            }

            what = BotOrderRules.FormatMoney(money);
        }
        else
        {
            var items = character.Inventory.Bag.Items.ToList();
            var index = BotOrderRules.FindByName(items.Select(ItemName).ToList(), argument);
            if (index < 0)
            {
                say($"I have nothing called {argument.Trim()}");
                return;
            }

            if (items[index].HasFlag(ItemFlag.SoulBound))
            {
                say("That one is bound to me");
                return;
            }

            itemId = items[index].Id;
            what = ItemName(items[index]);
        }

        _offerTo = leader;
        _offerItemId = itemId;
        _offerMoney = money;
        _offerUntil = DateTime.UtcNow + s_offerTimeout;
        var leaderObjId = leader.ObjId;
        // Field order of CSCanStartTradePacket
        bot.Send<CSCanStartTradePacket>(stream => stream.WriteBc(leaderObjId));
        Interlocked.Increment(ref s_offers);
        say($"Accept my trade for {what}");
    }

    /// <summary>
    /// A trade opened. When it is the one the bot asked for, it puts up what it promised and locks its side.
    /// </summary>
    /// <returns>Who the bot is trading with, null when the trade is not one it asked for</returns>
    public Character TradeStarted(Character character, uint otherObjId)
    {
        var partner = _offerTo;
        if (partner == null || partner.ObjId != otherObjId || DateTime.UtcNow > _offerUntil)
            return null;

        _offerTo = null;
        if (_offerMoney > 0)
        {
            var money = (int)_offerMoney;
            bot.Send<CSPutupTradeMoneyPacket>(stream => stream.Write(money));
        }

        var item = _offerItemId == 0 ? null : character.Inventory.Bag.Items.ToList().FirstOrDefault(i => i.Id == _offerItemId);
        if (item != null)
        {
            var slot = (byte)item.Slot;
            var count = item.Count;
            // Field order of CSPutupTradeItemPacket
            bot.Send<CSPutupTradeItemPacket>(stream =>
            {
                stream.Write((byte)SlotType.Inventory);
                stream.Write(slot);
                stream.Write(count);
            });
        }

        bot.Send<CSTradeLockPacket>(stream => stream.Write(true));
        Logger.Info($"Bot {bot.Name} offers {partner.Name} {(item != null ? ItemName(item) : BotOrderRules.FormatMoney(_offerMoney))} in a trade");
        _offerItemId = 0;
        _offerMoney = 0;
        return partner;
    }

    private static string ItemName(Item item)
    {
        return LocalizationManager.Instance.Get("items", "name", item.TemplateId, item.Template?.Name ?? "");
    }
}
