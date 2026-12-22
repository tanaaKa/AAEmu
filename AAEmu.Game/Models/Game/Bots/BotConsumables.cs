using System.Collections.Concurrent;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Skills.Templates;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What an item does for the one who uses it</summary>
public enum BotConsumableKind
{
    None,

    /// <summary>Gives health at once</summary>
    HealthPotion,

    /// <summary>Gives mana at once</summary>
    ManaPotion,

    /// <summary>Gives health over time</summary>
    Food,

    /// <summary>Gives mana over time</summary>
    Drink
}

/// <summary>
/// Potions in a fight, food and drink after it, and a small stock of them bought from merchants.
/// What an item is good for is read from the effects of the skill it casts, so no item ids are written down here.
/// </summary>
public class BotConsumables(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_backoff = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_shopInterval = TimeSpan.FromSeconds(30);
    private static readonly ConcurrentDictionary<uint, (BotConsumableKind Kind, uint BuffId)> s_kinds = new();

    /// <summary>How close a bot has to stand to a merchant to buy, in meters</summary>
    private const float ShopReach = 2.5f;

    private static int s_potions;
    private static int s_meals;
    private static int s_bought;
    private static int s_refused;

    private DateTime _nextCheck;
    private DateTime _nextShop;
    private DateTime _shopDeadline;
    private bool _shopping;
    private bool _busy;
    private readonly DateTime[] _retryAt = new DateTime[5];

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_potions} potions used, {s_meals} times eaten or drunk, {s_bought} bought, {s_refused} uses refused, {s_kinds.Count} kinds of item looked at";

    #region Rules

    /// <summary>A potion is for a fight that goes badly</summary>
    public static bool WantsPotion(bool enabled, bool fighting, int percent, int belowPercent)
    {
        return enabled && fighting && percent < belowPercent;
    }

    /// <summary>Food and drink are for after the fight, and only while the last helping is not still working</summary>
    public static bool WantsMeal(bool enabled, bool fighting, int percent, int belowPercent, bool alreadyWorking)
    {
        return enabled && !fighting && !alreadyWorking && percent < belowPercent;
    }

    /// <summary>How many of an item to buy to get back to the wanted stock without spending more than a share of the purse</summary>
    public static int BuyCount(int have, int wanted, long money, int price, int maxSharePercent)
    {
        if (have >= wanted || price <= 0 || money <= 0)
            return 0;

        var affordable = money * Math.Clamp(maxSharePercent, 0, 100) / 100 / price;
        return (int)Math.Min(wanted - have, affordable);
    }

    /// <summary>What a skill does for its user, going by its effects</summary>
    public static BotConsumableKind KindOf(bool healsNow, bool manaNow, bool healsOverTime, bool manaOverTime)
    {
        if (healsNow)
            return BotConsumableKind.HealthPotion;
        if (manaNow)
            return BotConsumableKind.ManaPotion;
        if (healsOverTime)
            return BotConsumableKind.Food;
        return manaOverTime ? BotConsumableKind.Drink : BotConsumableKind.None;
    }

    #endregion

    /// <summary>What an item is good for, and the buff it leaves when it works over time</summary>
    public static (BotConsumableKind Kind, uint BuffId) Classify(ItemTemplate template)
    {
        if (template == null || template.UseSkillId == 0)
            return (BotConsumableKind.None, 0);

        return s_kinds.GetOrAdd(template.Id, _ =>
        {
            try
            {
                var skill = SkillManager.Instance.GetSkillTemplate(template.UseSkillId);
                if (skill?.Effects == null || skill.Category != SkillCategory.Item)
                    return (BotConsumableKind.None, 0u);

                bool healsNow = false, manaNow = false, healsOverTime = false, manaOverTime = false;
                var buffId = 0u;
                foreach (var effect in skill.Effects)
                {
                    switch (effect?.Template)
                    {
                        case HealEffect:
                            healsNow = true;
                            break;
                        case RestoreManaEffect:
                            manaNow = true;
                            break;
                        case BuffEffect { Buff: { Kind: BuffKind.Good } buff }:
                            foreach (var tick in buff.TickEffects)
                            {
                                var ticked = SkillManager.Instance.GetEffectTemplate(tick.EffectId);
                                if (ticked is HealEffect)
                                    healsOverTime = true;
                                else if (ticked is RestoreManaEffect)
                                    manaOverTime = true;
                            }

                            if (healsOverTime || manaOverTime)
                                buffId = buff.Id;
                            break;
                    }
                }

                return (KindOf(healsNow, manaNow, healsOverTime, manaOverTime), buffId);
            }
            catch (Exception)
            {
                return (BotConsumableKind.None, 0u);
            }
        });
    }

    /// <summary>True for an item a bot keeps to use, so it is not sold or thrown out</summary>
    public static bool IsConsumable(ItemTemplate template)
    {
        return Classify(template).Kind != BotConsumableKind.None;
    }

    /// <summary>
    /// Uses what the bot needs right now and keeps its stock up
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">The time</param>
    /// <param name="fighting">The bot has an enemy</param>
    /// <returns>True when the bot is busy eating or walking to a merchant and should do nothing else</returns>
    public bool Update(Character character, DateTime now, bool fighting)
    {
        if (!Config.Consumables)
            return false;
        if (now < _nextCheck)
            return _busy && !fighting;
        _nextCheck = now + s_interval;
        _busy = false;

        try
        {
            var health = character.Hpp;
            var mana = character.MaxMp > 0 ? (int)(character.Mp * 100L / character.MaxMp) : 100;

            if (WantsPotion(true, fighting, health, Config.PotionBelowPercent) && Use(character, now, BotConsumableKind.HealthPotion))
                return false;
            if (WantsPotion(true, fighting, mana, Config.ManaPotionBelowPercent) && Use(character, now, BotConsumableKind.ManaPotion))
                return false;
            if (fighting || character.IsInBattle)
                return false;

            if (WantsMeal(true, false, health, Config.FoodBelowPercent, false) && Use(character, now, BotConsumableKind.Food))
                return true;
            if (WantsMeal(true, false, mana, Config.FoodBelowPercent, false) && Use(character, now, BotConsumableKind.Drink))
                return true;

            _busy = Config.BuyConsumables && Shop(character, now);
            return _busy;
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name}: consumables failed");
            return false;
        }
    }

    private bool Use(Character character, DateTime now, BotConsumableKind kind)
    {
        if (now < _retryAt[(int)kind])
            return false;

        Item best = null;
        var bestBuff = 0u;
        foreach (var item in character.Inventory.Bag.Items.ToList())
        {
            var template = item.Template;
            if (template == null || template.LevelRequirement > character.Level)
                continue;

            var (itemKind, buffId) = Classify(template);
            if (itemKind != kind)
                continue;

            // The best the bot may use, going by the level the item asks for
            if (best == null || template.LevelRequirement > best.Template.LevelRequirement)
            {
                best = item;
                bestBuff = buffId;
            }
        }

        if (best == null)
            return false;
        if (bestBuff != 0 && character.Buffs.CheckBuff(bestBuff))
            return false;

        var skillTemplate = SkillManager.Instance.GetSkillTemplate(best.Template.UseSkillId);
        if (skillTemplate == null || (skillTemplate.CooldownTime > 0 && character.Cooldowns.CheckCooldown(skillTemplate.Id)))
            return false;

        var caster = new SkillItem { ObjId = character.ObjId, ItemId = best.Id };
        var result = new Skill(skillTemplate, character).Use(character, caster, new SkillCastUnitTarget(character.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result != SkillResult.Success)
        {
            _retryAt[(int)kind] = now + s_backoff;
            if (Interlocked.Increment(ref s_refused) <= 10)
                Logger.Info($"Bot {bot.Name} could not use item {best.TemplateId} ({kind}): {result}");
            return false;
        }

        if (kind is BotConsumableKind.Food or BotConsumableKind.Drink)
        {
            // A meal is eaten standing still
            bot.Mover.PauseUntil(now + TimeSpan.FromSeconds(Math.Max(1, Config.MealSeconds)));
            Interlocked.Increment(ref s_meals);
        }
        else
        {
            Interlocked.Increment(ref s_potions);
        }

        return true;
    }

    private static int Stock(Character character, BotConsumableKind kind)
    {
        var count = 0;
        foreach (var item in character.Inventory.Bag.Items.ToList())
        {
            if (item.Template != null && item.Template.LevelRequirement <= character.Level && Classify(item.Template).Kind == kind)
                count += item.Count;
        }

        return count;
    }

    /// <summary>
    /// With a merchant near that sells what the bot is short of, the bot walks up to it and buys
    /// </summary>
    private bool Shop(Character character, DateTime now)
    {
        if (now < _nextShop || character.Inventory.Bag.FreeSlotCount < 2)
            return false;

        Npc merchant = null;
        uint buyId = 0;
        var buyCount = 0;
        foreach (var npc in WorldManager.GetAround<Npc>(character, Config.MerchantRadius))
        {
            if (npc.Template is not { Merchant: true, MerchantPackId: > 0 } || npc.IsDead || character.CanAttack(npc))
                continue;

            var goods = NpcManager.Instance.GetGoods(npc.Template.MerchantPackId);
            if (goods?.Items == null)
                continue;

            foreach (var kind in new[] { BotConsumableKind.Food, BotConsumableKind.HealthPotion, BotConsumableKind.Drink })
            {
                var have = Stock(character, kind);
                ItemTemplate pick = null;
                foreach (var entry in goods.Items)
                {
                    var template = ItemManager.Instance.GetTemplate(entry.ItemTemplateId);
                    if (template == null || template.Price <= 0 || template.LevelRequirement > character.Level || Classify(template).Kind != kind)
                        continue;
                    if (pick == null || template.LevelRequirement > pick.LevelRequirement)
                        pick = template;
                }

                if (pick == null)
                    continue;

                var count = BuyCount(have, Config.ConsumableStock, character.Money, pick.Price, Config.ConsumableMoneyPercent);
                if (count <= 0)
                    continue;

                merchant = npc;
                buyId = pick.Id;
                buyCount = count;
                break;
            }

            if (merchant != null)
                break;
        }

        if (merchant == null)
        {
            _nextShop = now + s_shopInterval;
            return false;
        }

        if (character.GetDistanceTo(merchant) > ShopReach)
        {
            if (!_shopping)
            {
                // A bot that is following someone or on its way somewhere does not turn off for a merchant
                if (!bot.Mover.IsIdle)
                {
                    _nextShop = now + s_shopInterval;
                    return false;
                }

                _shopping = true;
                _shopDeadline = now + TimeSpan.FromSeconds(40);
                bot.Mover.Goto(merchant.Transform.World.Position);
            }
            else if (now >= _shopDeadline)
            {
                _shopping = false;
                _nextShop = now + TimeSpan.FromMinutes(5);
                return false;
            }

            return true;
        }

        _shopping = false;
        _nextShop = now + s_shopInterval;
        var merchantObjId = merchant.ObjId;
        var before = Stock(character, Classify(ItemManager.Instance.GetTemplate(buyId)).Kind);
        // Field order of CSBuyItemsPacket, with one item to buy and nothing from the buy back list
        bot.Send<CSBuyItemsPacket>(stream =>
        {
            stream.WriteBc(merchantObjId);
            stream.WriteBc(0);
            stream.Write(0u);
            stream.Write((byte)1);
            stream.Write((byte)0);
            stream.Write(buyId);
            stream.Write((byte)0);
            stream.Write(buyCount);
            stream.Write((byte)ShopCurrencyType.Money);
        });

        var got = Stock(character, Classify(ItemManager.Instance.GetTemplate(buyId)).Kind) - before;
        if (got > 0)
            Interlocked.Add(ref s_bought, got);
        return false;
    }

    public void Reset()
    {
        _nextCheck = default;
        _nextShop = default;
        _shopping = false;
        _busy = false;
        Array.Clear(_retryAt);
    }
}
