using System.Collections.Concurrent;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Merchant;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Static;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What a bot wants from a shop that takes honor or vocation badges</summary>
public enum BotPointWish
{
    None,

    /// <summary>Armor or a weapon better than what it wears</summary>
    Gear,

    /// <summary>Something that gives experience</summary>
    Experience,

    /// <summary>A scroll that speeds up a vocation</summary>
    Scroll
}

/// <summary>
/// How a bot spends honor and vocation badges, kept apart from the game so it can be tested
/// </summary>
public static class BotPointShopRules
{
    /// <summary>
    /// Whether a merchant takes points and not coins, which is when everything it sells has a price in them
    /// </summary>
    /// <param name="pointPrices">What each thing the merchant sells costs in points, 0 for things without such a price</param>
    public static bool TakesPoints(IReadOnlyCollection<int> pointPrices)
    {
        return pointPrices.Count > 0 && pointPrices.All(price => price > 0);
    }

    /// <summary>
    /// What a bot buys next with its honor. Gear comes first, and a bot that cannot pay for it yet may save up.
    /// </summary>
    /// <param name="honor">The honor the bot has</param>
    /// <param name="gearPrice">Price of the gear it wants, 0 when it wants none</param>
    /// <param name="savesForGear">Whether it buys nothing else while it wants gear</param>
    /// <param name="experiencePrice">Price of an experience potion, 0 when there is none for it</param>
    /// <param name="canLevel">Whether experience is still of use to the bot</param>
    public static BotPointWish NextHonorWish(int honor, int gearPrice, bool savesForGear, int experiencePrice, bool canLevel)
    {
        if (gearPrice > 0 && honor >= gearPrice)
            return BotPointWish.Gear;
        if (gearPrice > 0 && savesForGear)
            return BotPointWish.None;

        return canLevel && experiencePrice > 0 && honor >= experiencePrice ? BotPointWish.Experience : BotPointWish.None;
    }

    /// <summary>
    /// How many of a thing a bot buys, going by its points and by how many it has already
    /// </summary>
    public static int Count(int points, int price, int have, int wanted)
    {
        if (price <= 0 || points < price || have >= wanted)
            return 0;

        return Math.Min(points / price, wanted - have);
    }

    /// <summary>
    /// The better of two things that give experience, which is the one with more experience for each point
    /// </summary>
    public static bool IsBetterDeal(int experience, int price, int otherExperience, int otherPrice)
    {
        if (experience <= 0 || price <= 0)
            return false;

        return otherExperience <= 0 || otherPrice <= 0 || (long)experience * otherPrice > (long)otherExperience * price;
    }
}

/// <summary>
/// Sends a bot to the merchants that take honor or vocation badges when it has earned enough of them for something
/// it wants, and back to where it was afterwards. What it bought is used up here as well.
/// </summary>
public class BotPointShopper(Bot bot)
{
    private enum ShopState
    {
        None,
        Going,
        Shopping,
        Returning
    }

    private sealed record Shop(JVector Position, uint NpcId, uint FactionId, MerchantGoods Goods, ShopCurrencyType Currency);

    private sealed record Wish(BotPointWish Kind, ItemTemplate Item, byte Grade, int Count);

    /// <summary>A scroll that speeds up the skills of a vocation</summary>
    private sealed record Boost(uint BuffId, uint TagId, uint Vocation);

    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>A bot this close to where it came from does not travel back, in meters</summary>
    private const float ReturnDistance = 150f;

    /// <summary>Most purchases in one visit, so that a mistake cannot keep a bot at a shop</summary>
    private const int MaxPurchases = 6;

    private static readonly TimeSpan s_useInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_step = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_mapWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_visitTime = TimeSpan.FromSeconds(60);

    /// <summary>The server brings a merchant into the world up to this long after somebody comes near</summary>
    private static readonly TimeSpan s_merchantWait = TimeSpan.FromSeconds(30);

    private static readonly ConcurrentDictionary<uint, int> s_experience = new();
    private static readonly ConcurrentDictionary<uint, Boost> s_boosts = new();
    private static List<Shop> s_shops;

    private static int s_trips;
    private static int s_gear;
    private static int s_potions;
    private static int s_scrolls;
    private static int s_refused;
    private static int s_notReached;
    private static int s_saving;
    private static int s_experienceUsed;
    private static int s_scrollsUsed;
    private static long s_honorSpent;
    private static long s_badgesSpent;
    private static long s_nextErrorLog;

    private readonly BotTraveller _traveller = new(bot);
    private ShopState _state;
    private Shop _shop;
    private JVector _from;
    private int _purchases;
    private DateTime _nextCheck;
    private DateTime _nextStep;
    private DateTime _nextUse;
    private DateTime _nextScroll;
    private DateTime _leaveAt;
    private DateTime _merchantBy;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_trips} trips, {s_gear} pieces of gear, {s_potions} experience potions and {s_scrolls} vocation scrolls bought "
        + $"for {s_honorSpent} honor and {s_badgesSpent} badges, {s_refused} purchases refused, {s_notReached} shops not reached, "
        + $"{s_saving} times saving for gear, {s_experienceUsed} potions and {s_scrollsUsed} scrolls used"
        + (s_shops == null ? "" : $", {s_shops.Count} shops known");

    /// <summary>True from setting out to a shop until the bot is back</summary>
    public bool IsBusy => _state != ShopState.None;

    /// <summary>What the bot is doing, in a few words, for the bot list</summary>
    public string Status
    {
        get
        {
            var name = _shop?.Currency == ShopCurrencyType.VocationBadges ? "the vocation badge shop" : "the honor shop";
            return _state switch
            {
                ShopState.Going => $"going to {name}",
                ShopState.Shopping => $"at {name}",
                ShopState.Returning => $"coming back from {name}",
                _ => ""
            };
        }
    }

    /// <summary>
    /// Forgets the trip, for when the bot leaves the world or a player takes it over. Does not touch the mover.
    /// </summary>
    public void Reset()
    {
        _state = ShopState.None;
        _shop = null;
        _traveller.Reset();
        _nextCheck = default;
        _nextStep = default;
    }

    /// <summary>
    /// Called on every decision tick on which the bot is on its own and not fighting
    /// </summary>
    /// <returns>True while the bot is on a trip to a shop and should not start anything else</returns>
    public bool Update(Character character, DateTime now)
    {
        if (!Config.HonorShop && !Config.BadgeShop)
        {
            if (_state != ShopState.None)
                Reset();
            return false;
        }

        try
        {
            switch (_state)
            {
                case ShopState.Going:
                    if (_traveller.Update(character, now))
                        return true;
                    if (!_traveller.Arrived)
                    {
                        Interlocked.Increment(ref s_notReached);
                        End(now);
                        return false;
                    }

                    _state = ShopState.Shopping;
                    _purchases = 0;
                    _nextStep = now;
                    _leaveAt = now + s_visitTime;
                    _merchantBy = now + s_merchantWait;
                    return true;

                case ShopState.Shopping:
                    return Buy(character, now) || GoBack(character, now);

                case ShopState.Returning:
                    if (_traveller.Update(character, now))
                        return true;
                    End(now);
                    return false;

                default:
                    UseExperience(character, now);
                    return SetOut(character, now);
            }
        }
        catch (Exception e)
        {
            var ticks = DateTime.UtcNow.Ticks;
            var next = Interlocked.Read(ref s_nextErrorLog);
            if (ticks >= next && Interlocked.CompareExchange(ref s_nextErrorLog, ticks + TimeSpan.TicksPerMinute, next) == next)
                Logger.Warn(e, $"Bot {bot.Name} had trouble at a shop for honor or badges");

            _traveller.Cancel(false);
            End(now);
            return false;
        }
    }

    private void End(DateTime now)
    {
        _state = ShopState.None;
        _shop = null;
        _nextCheck = now + TimeSpan.FromMinutes(Math.Max(1, Config.PointShopCheckMinutes));
    }

    /// <summary>
    /// Looks whether the bot's points are worth a trip and starts it
    /// </summary>
    private bool SetOut(Character character, DateTime now)
    {
        if (now < _nextCheck)
            return false;

        var minutes = Math.Max(1, Config.PointShopCheckMinutes);
        if (_nextCheck == default)
        {
            // Bots that log in together do not all set out together
            _nextCheck = now + TimeSpan.FromSeconds(Random.Shared.Next(30, minutes * 60 + 31));
            return false;
        }

        _nextCheck = now + TimeSpan.FromMinutes(minutes);
        if (character.Transform.InstanceId != WorldManager.DefaultInstanceId || character.Inventory.Bag.FreeSlotCount < 2)
            return false;

        var shops = Shops(character);
        if (shops == null)
        {
            _nextCheck = now + s_mapWait;
            return false;
        }

        var position = character.Transform.World.Position;
        foreach (var currency in new[] { ShopCurrencyType.Honor, ShopCurrencyType.VocationBadges })
        {
            var enabled = currency == ShopCurrencyType.Honor ? Config.HonorShop : Config.BadgeShop;
            if (!enabled || Points(character, currency) <= 0)
                continue;

            // Most of these merchants sell the same goods
            var wanted = shops.Where(entry => entry.Currency == currency).Select(entry => entry.Goods).Distinct()
                .Where(goods => FindWish(character, goods, currency) != null).ToHashSet();
            var shop = shops
                .Where(entry => entry.Currency == currency && wanted.Contains(entry.Goods) && BotMerchant.DealsWith(character, entry.FactionId))
                .MinBy(entry => BotTravelRules.Distance(position, entry.Position));
            if (shop == null || !_traveller.TravelTo(character, BotTravelRules.StandOff(position, shop.Position, BotMerchant.Reach), now))
                continue;

            if (_traveller.PlannedSeconds > Config.PointShopMaxTripMinutes * 60f)
            {
                _traveller.Cancel(false);
                continue;
            }

            _shop = shop;
            _from = position;
            _state = ShopState.Going;
            Interlocked.Increment(ref s_trips);
            return true;
        }

        return false;
    }

    /// <summary>
    /// One look at the merchant, a purchase or a step closer
    /// </summary>
    /// <returns>False once the bot is done here</returns>
    private bool Buy(Character character, DateTime now)
    {
        if (now < _nextStep)
            return true;
        _nextStep = now + s_step;

        if (now >= _leaveAt || _purchases >= MaxPurchases)
            return false;

        var wish = FindWish(character, _shop.Goods, _shop.Currency);
        if (wish == null)
            return false;

        var merchant = WorldManager.GetAround<Npc>(character, 25f).FirstOrDefault(npc => npc.TemplateId == _shop.NpcId && !npc.IsDead);
        if (merchant == null)
        {
            if (now < _merchantBy)
                return true;

            Interlocked.Increment(ref s_notReached);
            return false;
        }

        if (character.GetDistanceTo(merchant) > BotMerchant.Reach)
        {
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(merchant.Transform.World.Position);
            return true;
        }

        bot.Mover.Stop();
        _purchases++;
        var before = Points(character, _shop.Currency);
        BotMerchant.Buy(bot, merchant, wish.Item.Id, wish.Grade, wish.Count, _shop.Currency);
        var paid = before - Points(character, _shop.Currency);
        if (paid <= 0)
        {
            Interlocked.Increment(ref s_refused);
            return false;
        }

        switch (wish.Kind)
        {
            case BotPointWish.Gear:
                Interlocked.Increment(ref s_gear);
                break;
            case BotPointWish.Experience:
                Interlocked.Add(ref s_potions, wish.Count);
                break;
            case BotPointWish.Scroll:
                Interlocked.Add(ref s_scrolls, wish.Count);
                break;
        }

        var honor = _shop.Currency == ShopCurrencyType.Honor;
        if (honor)
            Interlocked.Add(ref s_honorSpent, paid);
        else
            Interlocked.Add(ref s_badgesSpent, paid);
        Logger.Info($"Bot {bot.Name} bought {wish.Count} of item {wish.Item.Id} for {paid} {(honor ? "honor" : "vocation badges")}");
        return true;
    }

    /// <summary>
    /// Starts the way back to where the bot was before
    /// </summary>
    /// <returns>True when there is a way to go</returns>
    private bool GoBack(Character character, DateTime now)
    {
        if (BotTravelRules.Distance(character.Transform.World.Position, _from) > ReturnDistance && _traveller.TravelTo(character, _from, now))
        {
            _state = ShopState.Returning;
            return true;
        }

        End(now);
        return false;
    }

    private static int Points(Character character, ShopCurrencyType currency)
    {
        return currency == ShopCurrencyType.Honor ? character.HonorPoint : character.VocationPoint;
    }

    private static int PriceOf(ItemTemplate template, ShopCurrencyType currency)
    {
        return currency == ShopCurrencyType.Honor ? template.HonorPrice : template.LivingPointPrice;
    }

    private static int CountInBag(Character character, uint itemId)
    {
        var count = 0;
        foreach (var item in character.Inventory.Bag.Items.ToList())
        {
            if (item != null && item.TemplateId == itemId)
                count += item.Count;
        }

        return count;
    }

    /// <summary>
    /// What a character would buy at a shop right now
    /// </summary>
    /// <returns>Null for nothing</returns>
    private static Wish FindWish(Character character, MerchantGoods goods, ShopCurrencyType currency)
    {
        return currency == ShopCurrencyType.Honor ? FindHonorWish(character, goods) : FindBadgeWish(character, goods);
    }

    private static Wish FindHonorWish(Character character, MerchantGoods goods)
    {
        ItemTemplate gear = null;
        ItemTemplate potion = null;
        byte gearGrade = 0;
        byte potionGrade = 0;
        foreach (var entry in goods.Items)
        {
            var template = ItemManager.Instance.GetTemplate(entry.ItemTemplateId);
            if (template == null || template.HonorPrice <= 0)
                continue;

            if (BotOutfitter.WantsGear(character, template, entry.Grade) && !BotOutfitter.HasAsGood(character, template, entry.Grade))
            {
                if (gear != null && (template.Level < gear.Level || (template.Level == gear.Level && template.HonorPrice >= gear.HonorPrice)))
                    continue;

                gear = template;
                gearGrade = entry.Grade;
            }
            else if (template.LevelRequirement <= character.Level && template.HonorPrice <= character.HonorPoint
                     && BotPointShopRules.IsBetterDeal(ExperienceOf(template), template.HonorPrice,
                         potion == null ? 0 : ExperienceOf(potion), potion?.HonorPrice ?? 0))
            {
                potion = template;
                potionGrade = entry.Grade;
            }
        }

        var canLevel = character.Level < ExperienceManager.Instance.MaxPlayerLevel;
        switch (BotPointShopRules.NextHonorWish(character.HonorPoint, gear?.HonorPrice ?? 0, Config.HonorSaveForGear, potion?.HonorPrice ?? 0, canLevel))
        {
            case BotPointWish.Gear:
                return new Wish(BotPointWish.Gear, gear, gearGrade, 1);
            case BotPointWish.Experience:
                var count = BotPointShopRules.Count(character.HonorPoint, potion.HonorPrice, CountInBag(character, potion.Id), Config.HonorPotionsPerTrip);
                return count > 0 ? new Wish(BotPointWish.Experience, potion, potionGrade, count) : null;
            default:
                if (gear != null)
                    Interlocked.Increment(ref s_saving);
                return null;
        }
    }

    /// <summary>
    /// A scroll for the vocation the character has the most points in
    /// </summary>
    private static Wish FindBadgeWish(Character character, MerchantGoods goods)
    {
        ItemTemplate pick = null;
        byte grade = 0;
        var best = 0;
        foreach (var entry in goods.Items)
        {
            var template = ItemManager.Instance.GetTemplate(entry.ItemTemplateId);
            var boost = BoostOf(template);
            if (boost == null || !character.Actability.Actabilities.TryGetValue(boost.Vocation, out var vocation) || vocation.Point <= best)
                continue;

            best = vocation.Point;
            pick = template;
            grade = entry.Grade;
        }

        if (pick == null || pick.LevelRequirement > character.Level)
            return null;

        var count = BotPointShopRules.Count(character.VocationPoint, pick.LivingPointPrice, CountInBag(character, pick.Id), Config.BadgeScrollStock);
        return count > 0 ? new Wish(BotPointWish.Scroll, pick, grade, count) : null;
    }

    /// <summary>
    /// The merchants of the main world that take honor or vocation badges
    /// </summary>
    /// <returns>Null while the travel map is not there yet</returns>
    private static List<Shop> Shops(Character character)
    {
        if (s_shops != null)
            return s_shops;

        var map = BotTravelGraph.Get(character.ParentWorld);
        if (map == null)
            return null;

        var currencies = new Dictionary<uint, ShopCurrencyType>();
        var shops = new List<Shop>();
        foreach (var point in map.Nodes.SelectMany(node => node.Points))
        {
            if (point.Purpose != BotTravelPurpose.Merchant)
                continue;

            var packId = NpcManager.Instance.GetTemplate(point.TemplateId)?.MerchantPackId ?? 0;
            var goods = packId == 0 ? null : NpcManager.Instance.GetGoods(packId);
            if (goods?.Items == null)
                continue;

            if (!currencies.TryGetValue(packId, out var currency))
                currencies[packId] = currency = CurrencyOf(goods);
            if (currency == ShopCurrencyType.Money)
                continue;

            var zoneKey = WorldManager.Instance.GetZoneId(character.ParentWorld.Template, point.Position.X, point.Position.Y);
            if (ZoneManager.Instance.GetZoneByKey(zoneKey) is { Closed: false })
                shops.Add(new Shop(point.Position, point.TemplateId, point.FactionId, goods, currency));
        }

        Logger.Info($"Bot point shops: {shops.Count(shop => shop.Currency == ShopCurrencyType.Honor)} merchants take honor and "
                    + $"{shops.Count(shop => shop.Currency == ShopCurrencyType.VocationBadges)} take vocation badges");
        s_shops = shops;
        return shops;
    }

    private static ShopCurrencyType CurrencyOf(MerchantGoods goods)
    {
        var known = goods.Items.Select(entry => ItemManager.Instance.GetTemplate(entry.ItemTemplateId)).Where(template => template != null).ToList();
        foreach (var currency in new[] { ShopCurrencyType.Honor, ShopCurrencyType.VocationBadges })
        {
            if (BotPointShopRules.TakesPoints(known.Select(template => PriceOf(template, currency)).ToList()))
                return currency;
        }

        return ShopCurrencyType.Money;
    }

    /// <summary>
    /// How much experience an item gives to the character that uses it, 0 for none
    /// </summary>
    private static int ExperienceOf(ItemTemplate template)
    {
        if (template == null || template.UseSkillId == 0)
            return 0;

        return s_experience.GetOrAdd(template.Id, _ =>
        {
            var skill = SkillManager.Instance.GetSkillTemplate(template.UseSkillId);
            if (skill?.Effects == null || skill.TargetType != SkillTargetType.Self)
                return 0;

            return skill.Effects.Select(effect => effect.Template).OfType<SpecialEffect>()
                .Where(effect => effect.SpecialEffectTypeId == SpecialType.AddExp).Sum(effect => Math.Max(0, effect.Value1));
        });
    }

    /// <summary>
    /// What a scroll speeds up, read from the buff it gives
    /// </summary>
    /// <returns>Null for anything that is not such a scroll</returns>
    private static Boost BoostOf(ItemTemplate template)
    {
        if (template == null || template.UseSkillId == 0)
            return null;

        return s_boosts.GetOrAdd(template.Id, _ =>
        {
            var skill = SkillManager.Instance.GetSkillTemplate(template.UseSkillId);
            if (skill?.Effects == null || skill.TargetType != SkillTargetType.Self)
                return null;

            foreach (var effect in skill.Effects.Select(entry => entry.Template).OfType<BuffEffect>())
            {
                if (effect.Buff == null)
                    continue;

                foreach (var modifier in SkillManager.Instance.GetModifiersByOwnerId(effect.Buff.Id))
                {
                    if (modifier.SkillAttribute != SkillAttribute.CastTime || modifier.Value >= 0 || modifier.TagId == 0)
                        continue;

                    var vocation = SkillManager.Instance.GetSkillsByTag(modifier.TagId)
                        .Select(id => SkillManager.Instance.GetSkillTemplate(id)?.ActabilityGroupId ?? 0).FirstOrDefault(id => id > 0);
                    if (vocation > 0)
                        return new Boost(effect.Buff.Id, modifier.TagId, (uint)vocation);
                }
            }

            return null;
        });
    }

    /// <summary>
    /// True for the things from these shops that a bot keeps until it uses them
    /// </summary>
    public static bool IsKept(ItemTemplate template)
    {
        return BoostOf(template) != null || ExperienceOf(template) > 0;
    }

    /// <summary>
    /// Uses one of the experience potions in the bag, wherever the bot got it from
    /// </summary>
    private void UseExperience(Character character, DateTime now)
    {
        if (now < _nextUse || character.SkillTask != null || character.IsInBattle)
            return;
        _nextUse = now + s_useInterval;

        if (character.Level >= ExperienceManager.Instance.MaxPlayerLevel)
            return;

        var potion = character.Inventory.Bag.Items.ToList()
            .FirstOrDefault(item => item?.Template != null && item.Template.LevelRequirement <= character.Level && ExperienceOf(item.Template) > 0);
        if (potion != null && Use(character, potion))
            Interlocked.Increment(ref s_experienceUsed);
    }

    /// <summary>
    /// Reads a scroll that speeds up a skill the bot is about to use, unless one is still working
    /// </summary>
    /// <returns>True when the bot started to read</returns>
    public bool ReadScrollFor(Character character, uint skillId, DateTime now)
    {
        if (!Config.BadgeShop || now < _nextScroll || character.SkillTask != null)
            return false;
        _nextScroll = now + s_useInterval;

        List<uint> tags = null;
        foreach (var item in character.Inventory.Bag.Items.ToList())
        {
            var boost = BoostOf(item?.Template);
            if (boost == null || item.Template.LevelRequirement > character.Level)
                continue;

            tags ??= SkillManager.Instance.GetSkillTags(skillId);
            if (!tags.Contains(boost.TagId) || character.Buffs.CheckBuff(boost.BuffId))
                continue;
            if (!Use(character, item))
                return false;

            Interlocked.Increment(ref s_scrollsUsed);
            return true;
        }

        return false;
    }

    private static bool Use(Character character, Item item)
    {
        var template = SkillManager.Instance.GetSkillTemplate(item.Template.UseSkillId);
        if (template == null || (template.CooldownTime > 0 && character.Cooldowns.CheckCooldown(template.Id)))
            return false;

        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id, ItemTemplateId = item.TemplateId };
        return new Skill(template, character).Use(character, caster, new SkillCastUnitTarget(character.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _) == SkillResult.Success;
    }
}
