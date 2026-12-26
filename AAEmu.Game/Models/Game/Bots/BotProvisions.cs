using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What bots take before a hard fight, one of each kind at a time</summary>
public enum BotProvisionKind
{
    /// <summary>Food that makes stronger for half an hour</summary>
    Meal,

    /// <summary>A potion that works for the whole fight</summary>
    Potion,

    /// <summary>A scroll or a spellbook</summary>
    Scroll
}

/// <summary>An item that makes its user better at fighting for a long time</summary>
/// <param name="Level">Character level the item is meant for</param>
/// <param name="CanBeMade">There is a recipe for it</param>
/// <param name="Gains">What it raises and by how much</param>
public sealed record BotProvision(uint ItemId, BotProvisionKind Kind, uint BuffId, int Level, int Price, bool CanBeMade, IReadOnlyDictionary<UnitAttribute, int> Gains);

/// <summary>
/// The choice of food, potions and scrolls, kept apart from the game so it can be tested
/// </summary>
public static class BotProvisionRules
{
    private const uint FoodCategory = 13;
    private const uint PotionCategory = 12;
    private const uint DefensePotionCategory = 114;
    private const uint ScrollCategory = 120;
    private const int LevelCap = 55;

    private static readonly UnitAttribute[] s_protection =
        [UnitAttribute.IncomingMeleeDamageAdd, UnitAttribute.Armor, UnitAttribute.MaxHealth, UnitAttribute.MagicResist];

    private static readonly UnitAttribute[] s_melee =
        [UnitAttribute.Str, UnitAttribute.MeleeDpsInc, UnitAttribute.MainhandDps, UnitAttribute.MeleeDamageMul];

    private static readonly UnitAttribute[] s_archery =
        [UnitAttribute.Dex, UnitAttribute.RangedDpsInc, UnitAttribute.RangedDps, UnitAttribute.RangedDamageMul];

    private static readonly UnitAttribute[] s_magic = [UnitAttribute.Int, UnitAttribute.SpellDps, UnitAttribute.SpellDamageMul];

    private static readonly UnitAttribute[] s_healing = [UnitAttribute.Spi, UnitAttribute.HealDps];

    /// <summary>Whether something helps in a fight at all, other scrolls make a better cook or miner</summary>
    public static bool HelpsInFight(IEnumerable<UnitAttribute> gains)
    {
        return gains.Any(gain => s_protection.Contains(gain) || s_melee.Contains(gain) || s_archery.Contains(gain) || s_magic.Contains(gain) || s_healing.Contains(gain));
    }

    /// <summary>The kind of an item by its category, null for anything bots do not take before a fight</summary>
    public static BotProvisionKind? KindOf(int categoryId)
    {
        return (uint)categoryId switch
        {
            FoodCategory => BotProvisionKind.Meal,
            PotionCategory or DefensePotionCategory => BotProvisionKind.Potion,
            ScrollCategory => BotProvisionKind.Scroll,
            _ => null
        };
    }

    /// <summary>What a bot wants more of, the most important first</summary>
    /// <param name="tree">The skill tree its role is built on</param>
    public static IReadOnlyList<UnitAttribute> Wishes(BotRole role, AbilityType tree)
    {
        if (role == BotRole.Tank)
            return [.. s_protection, .. s_melee];

        UnitAttribute[] own = role == BotRole.Healer
            ? s_healing
            : tree switch
            {
                AbilityType.Wild => s_archery,
                AbilityType.Magic or AbilityType.Death or AbilityType.Illusion => s_magic,
                _ => s_melee
            };
        return [.. own, .. s_protection];
    }

    /// <summary>
    /// Picks the item of one kind that helps most
    /// </summary>
    /// <param name="maxPrice">Dearer ones are left out</param>
    /// <returns>Null when none of them helps</returns>
    public static BotProvision Pick(IEnumerable<BotProvision> provisions, BotProvisionKind kind, IReadOnlyList<UnitAttribute> wishes, int level, int maxPrice)
    {
        var fitting = provisions.Where(provision => provision.Kind == kind && provision.Level <= level && provision.Price <= maxPrice).ToList();
        foreach (var wish in wishes)
        {
            var helping = fitting.Where(provision => provision.Gains.ContainsKey(wish))
                .OrderBy(provision => Math.Abs(provision.Gains[wish])).ThenBy(provision => provision.ItemId).ToList();
            if (helping.Count == 0)
                continue;

            // The game asks no level for food, so a beginner starts with the plain dishes
            var best = kind == BotProvisionKind.Meal ? Math.Clamp((level - 1) * helping.Count / LevelCap, 0, helping.Count - 1) : helping.Count - 1;
            return helping[best];
        }

        return null;
    }
}

/// <summary>
/// Has a bot eat, drink and read what makes it stronger before it goes into a dungeon, to a world boss, to a rift or into a battle
/// </summary>
public class BotProvisions(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private const int ShortestMs = 10 * 60 * 1000;

    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_retry = TimeSpan.FromMinutes(2);
    private static volatile IReadOnlyList<BotProvision> s_known;
    private static readonly int[] s_used = new int[3];
    private static int s_paid;
    private static int s_refused;

    private readonly DateTime[] _retryAt = new DateTime[3];
    private DateTime _nextCheck;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"before hard fights {s_used[(int)BotProvisionKind.Meal]} meals, {s_used[(int)BotProvisionKind.Potion]} potions and "
        + $"{s_used[(int)BotProvisionKind.Scroll]} scrolls, {s_paid} of them bought, {s_refused} refused";

    public void Reset()
    {
        _nextCheck = default;
        Array.Clear(_retryAt);
    }

    /// <summary>
    /// Takes the next thing the bot is missing, one at a time
    /// </summary>
    /// <param name="isHardFightAhead">The bot is with a group that goes for something strong</param>
    /// <returns>True when it took something just now</returns>
    public bool Update(Character character, DateTime now, bool isHardFightAhead)
    {
        if (!Config.BattleFood || !isHardFightAhead || now < _nextCheck)
            return false;
        _nextCheck = now + s_interval;
        if (character.IsInBattle || character.SkillTask != null || character.IsRiding)
            return false;

        var role = bot.Party.Role(character);
        var wishes = BotProvisionRules.Wishes(role, BotBuildRules.RoleTree(role, BotBuilds.TreesOf(character)));
        foreach (var kind in Enum.GetValues<BotProvisionKind>())
        {
            if (now < _retryAt[(int)kind] || Known().Any(provision => provision.Kind == kind && character.Buffs.CheckBuff(provision.BuffId)))
                continue;

            _retryAt[(int)kind] = now + s_retry;
            if (Find(character, kind, wishes) is { } item)
                return Take(character, item, kind, now);
        }

        return false;
    }

    private static Item Find(Character character, BotProvisionKind kind, IReadOnlyList<UnitAttribute> wishes)
    {
        var bag = character.Inventory.Bag;
        var carried = Known().Where(provision => bag.Items.Any(item => item?.TemplateId == provision.ItemId));
        if (BotProvisionRules.Pick(carried, kind, wishes, character.Level, int.MaxValue) is { } own)
            return bag.Items.FirstOrDefault(item => item?.TemplateId == own.ItemId);

        // The cook next door is not part of the game, so the bot pays what the dish is worth
        var maxPrice = (int)Math.Min(Config.BattleFoodMaxPrice, character.Money / 10);
        if (!Config.GiveBattleFood || bag.FreeSlotCount < 2
            || BotProvisionRules.Pick(Known().Where(provision => provision.CanBeMade), kind, wishes, character.Level, maxPrice) is not { } offered
            || !bag.AcquireDefaultItem(ItemTaskType.StoreBuy, offered.ItemId, 1))
            return null;

        if (offered.Price > 0)
            character.SubtractMoney(SlotType.Inventory, offered.Price, ItemTaskType.StoreBuy);
        Interlocked.Increment(ref s_paid);
        return bag.Items.FirstOrDefault(item => item?.TemplateId == offered.ItemId);
    }

    private bool Take(Character character, Item item, BotProvisionKind kind, DateTime now)
    {
        if (SkillManager.Instance.GetSkillTemplate(item.Template.UseSkillId) is not { } template)
            return false;

        if (template.CastingTime > 0)
            bot.Mover.PauseUntil(now + TimeSpan.FromMilliseconds(template.CastingTime + 500));
        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id };
        var result = new Skill(template, character).Use(character, caster, new SkillCastUnitTarget(character.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result != SkillResult.Success)
        {
            bot.Mover.PauseUntil(default);
            if (Interlocked.Increment(ref s_refused) <= 10)
                Logger.Info($"Bot {bot.Name} could not use item {item.TemplateId} before a fight, {result}");
            return false;
        }

        Interlocked.Increment(ref s_used[(int)kind]);
        return true;
    }

    /// <summary>
    /// Everything in the game data that helps in a fight for ten minutes or more, looked up once
    /// </summary>
    internal static IReadOnlyList<BotProvision> Known()
    {
        if (s_known is { } known)
            return known;

        var crafted = CraftManager.Instance.GetCrafts().SelectMany(craft => craft.CraftProducts).Select(product => product.ItemId).ToHashSet();
        var found = new List<BotProvision>();
        foreach (var template in ItemManager.Instance.GetAllItems())
        {
            if (template.UseSkillId == 0 || BotProvisionRules.KindOf(template.CategoryId) is not { } kind || BuffOf(template) is not { } buff)
                continue;

            var gains = new Dictionary<UnitAttribute, int>();
            foreach (var bonus in buff.Bonuses)
                gains[bonus.Attribute] = bonus.Value;
            if (!BotProvisionRules.HelpsInFight(gains.Keys))
                continue;

            // Stronger ones are of a higher level, the game does not ask for it
            found.Add(new BotProvision(template.Id, kind, buff.Id, Math.Max(template.Level, template.LevelRequirement), Math.Max(0, template.Price), crafted.Contains(template.Id), gains));
        }

        Logger.Info($"Bot battle food: {found.Count(entry => entry.Kind == BotProvisionKind.Meal)} meals, "
                    + $"{found.Count(entry => entry.Kind == BotProvisionKind.Potion)} potions and {found.Count(entry => entry.Kind == BotProvisionKind.Scroll)} scrolls");
        s_known = found;
        return found;
    }

    private static Skills.Templates.BuffTemplate BuffOf(ItemTemplate template)
    {
        var effects = SkillManager.Instance.GetSkillTemplate(template.UseSkillId)?.Effects;
        return effects?.Select(effect => (effect?.Template as BuffEffect)?.Buff)
            .FirstOrDefault(buff => buff is { Kind: BuffKind.Good, Duration: >= ShortestMs } && buff.Bonuses.Count > 0);
    }
}
