using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Utils;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The choices behind a bot's battle pet, kept apart from the game so they can be tested
/// </summary>
public static class BotPetRules
{
    /// <summary>
    /// Whether a bot is one of those that keep a battle pet
    /// </summary>
    public static bool KeepsPet(bool enabled, string botName, int percent, int level, int minLevel)
    {
        return enabled && level >= minLevel && BotGrowthRules.Lot(botName, 5) < percent;
    }

    /// <summary>
    /// Whether an item name is that of a battle pet
    /// </summary>
    public static bool IsPetName(string itemName, IEnumerable<string> words)
    {
        if (string.IsNullOrWhiteSpace(itemName) || words == null)
            return false;

        foreach (var word in words)
        {
            if (!string.IsNullOrWhiteSpace(word) && itemName.Contains(word.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Where the pet goes next on its way to a place
    /// </summary>
    /// <param name="stopRange">How close to the place it stops</param>
    /// <returns>Null when it is close enough already</returns>
    public static (float X, float Y)? Step(float x, float y, float goalX, float goalY, float maxStep, float stopRange)
    {
        var dx = goalX - x;
        var dy = goalY - y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance <= stopRange || maxStep <= 0f)
            return null;

        var travel = MathF.Min(maxStep, distance - stopRange);
        return (x + dx / distance * travel, y + dy / distance * travel);
    }

    /// <summary>
    /// Whether a pet gets a potion now
    /// </summary>
    /// <param name="health">Its health in percent</param>
    public static bool NeedsPotion(int health, int belowPercent) => health > 0 && health < belowPercent;

    /// <summary>
    /// Whether a pet gets something to eat, which makes it learn faster. One as experienced as its owner is not fed.
    /// </summary>
    public static bool NeedsFood(int petLevel, int ownerLevel, bool isAtMaxLevel) => !isAtMaxLevel && petLevel < ownerLevel;
}

/// <summary>
/// Keeps a battle pet for a bot: it calls the pet with the pet's item, has it walk along, and has it attack what
/// the bot fights. The game leaves all of that to the client, so the bot does for its pet what a client would.
/// </summary>
public class BotPet(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private const float FollowDistance = 3f;
    private const float AttackRange = 3.5f;
    private const float LostDistance = 80f;
    private const float Speed = 7f;

    /// <summary>The potion works from this close, in meters</summary>
    private const float PotionRange = 2.5f;

    /// <summary>Pet Dual-Recovery Potion, which also brings back a dead pet</summary>
    private const uint PotionItemId = 18649;

    /// <summary>Companion Crust, food that gives a pet experience</summary>
    private const uint FoodItemId = 29040;

    private static readonly TimeSpan s_potionInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_reviveLimit = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan s_potionRetry = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan s_afterRevival = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan s_summonTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan s_retryAfterFailure = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_callCooldown = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_afterMount = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_retryWithoutItem = TimeSpan.FromMinutes(60);
    private static readonly object s_lock = new();
    private static List<uint> s_petItems;
    private static int s_calls;
    private static int s_failures;
    private static int s_attacks;
    private static int s_deaths;
    private static int s_potions;
    private static int s_revived;
    private static int s_fed;
    private static int s_refused;

    private uint _petTlId;
    private DateTime _diedAt;
    private DateTime _nextPotion;
    private DateTime _nextMeal;
    private DateTime _nextTry;
    private DateTime _summonDeadline;
    private DateTime _nextAttack;
    private DateTime _lastStep;
    private bool _summoning;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => s_petItems == null
        ? $"{s_calls} pets called"
        : $"{s_calls} pets called, {s_failures} failed calls, {s_attacks} pet attacks, {s_deaths} pets died, {s_revived} brought back, {s_potions} potions given to pets, {s_fed} pets fed, {s_petItems.Count} pet items known";

    /// <summary>Whether the bot is waiting for its pet to appear</summary>
    public bool IsCalling => _summoning;

    /// <summary>True while the bot looks after its dead pet and does nothing else</summary>
    public bool IsReviving { get; private set; }

    /// <summary>
    /// Whether a companion is this bot's battle pet and not a mount it called
    /// </summary>
    public bool Owns(Units.Mate mate)
    {
        return mate != null && _petTlId != 0 && mate.TlId == _petTlId;
    }

    public void Reset()
    {
        _petTlId = 0;
        _summoning = false;
        _nextTry = default;
        _diedAt = default;
        _nextPotion = default;
        _nextMeal = default;
        IsReviving = false;
    }

    /// <summary>
    /// Sends the pet away, for when the bot wants to ride
    /// </summary>
    public void Dismiss(Character character)
    {
        IsReviving = false;
        _diedAt = default;
        if (_petTlId == 0)
            return;

        character.Mates.DespawnMate(_petTlId);
        _petTlId = 0;
    }

    /// <summary>
    /// Called on every decision tick
    /// </summary>
    /// <param name="target">What the bot fights, null between fights</param>
    /// <param name="mayCall">False while the bot travels far, rests or does something a pet would be in the way of</param>
    public void Update(Character character, DateTime now, Unit target, bool mayCall)
    {
        try
        {
            if (!BotPetRules.KeepsPet(Config.Pets, bot.Name, Config.PetPercent, character.Level, Config.PetMinLevel))
            {
                Dismiss(character);
                return;
            }

            var mate = character.ParentWorld?.MateManager?.GetActiveMates(character.Id)?.FirstOrDefault();
            if (_summoning)
            {
                // It is listed a moment before it stands in the world
                if (mate is { IsVisible: true })
                {
                    _summoning = false;
                    _petTlId = mate.TlId;
                    _lastStep = now;
                    bot.Mover.PauseUntil(default);
                    Interlocked.Increment(ref s_calls);
                }
                else if (now >= _summonDeadline)
                {
                    _summoning = false;
                    _nextTry = now + s_retryAfterFailure;
                    bot.Mover.PauseUntil(default);
                    Interlocked.Increment(ref s_failures);
                }

                return;
            }

            if (!Owns(mate))
            {
                // A mount is out, or the pet is gone
                _petTlId = 0;
                _diedAt = default;
                IsReviving = false;
                if (mate != null)
                    _nextTry = now + s_afterMount;
                if (mate == null && mayCall && !character.IsRiding && !character.IsInBattle && character.SkillTask == null && now >= _nextTry)
                    Call(character, now);
                return;
            }

            if (mate.IsDead || mate.Hp <= 0)
            {
                Revive(character, mate, target, now);
                return;
            }

            if (_diedAt != default)
            {
                // A client may still show the pet lying there, one that is called again stands
                Interlocked.Increment(ref s_revived);
                Dismiss(character);
                _nextTry = now + s_afterRevival;
                return;
            }

            if (character.ParentWorld?.GetBaseUnit(mate.ObjId) == null)
            {
                // The world lost the pet, the game refuses every step for it
                Dismiss(character);
                _nextTry = now + s_retryAfterFailure;
                Interlocked.Increment(ref s_failures);
                return;
            }

            var own = character.Transform.World.Position;
            var at = mate.Transform.World.Position;
            if (MathUtil.CalculateDistance(own, at) > LostDistance)
            {
                // The bot teleported or rode a carriage, the pet is called again where it is now
                Dismiss(character);
                return;
            }

            var fights = target != null && !target.IsDead && character.IsInBattle;
            var goal = fights ? target.Transform.World.Position : own;
            var stopRange = fights ? AttackRange - 1f : FollowDistance;
            var seconds = MathF.Min(0.5f, (float)(now - _lastStep).TotalSeconds);
            _lastStep = now;

            var step = BotPetRules.Step(at.X, at.Y, goal.X, goal.Y, Speed * seconds, stopRange);
            if (step.HasValue)
                Move(character, mate, step.Value.X, step.Value.Y, at.Z, goal.Z);

            if (Config.PetCare)
                Care(character, mate, now);

            if (fights && now >= _nextAttack && MathUtil.CalculateDistance(mate.Transform.World.Position, goal) <= AttackRange)
            {
                _nextAttack = now + TimeSpan.FromSeconds(Math.Max(0.5f, Config.PetAttackSeconds));
                Attack(mate, target);
            }
        }
        catch (Exception e)
        {
            _summoning = false;
            _nextTry = now + s_retryAfterFailure;
            bot.Mover.PauseUntil(default);
            Logger.Warn(e, $"Bot {bot.Name} had trouble with its pet");
        }
    }

    /// <summary>
    /// Brings a dead pet back with a potion once the fight is over. Without one the pet stays away for a while.
    /// </summary>
    private void Revive(Character character, Units.Mate mate, Unit target, DateTime now)
    {
        if (_diedAt == default)
        {
            _diedAt = now;
            _nextPotion = default;
            Interlocked.Increment(ref s_deaths);
        }

        IsReviving = false;
        var isFighting = target != null || character.IsInBattle;
        if (isFighting)
        {
            // The time to look after the pet starts after the fight
            _diedAt = now;
            return;
        }

        if (!Config.PetCare || character.IsDead || now - _diedAt > s_reviveLimit || (now >= _nextPotion && FindOrBuy(character, PotionItemId, Config.PetPotionPrice) == null))
        {
            Dismiss(character);
            _nextTry = now + TimeSpan.FromMinutes(Math.Max(1, Config.PetDeadMinutes));
            return;
        }

        IsReviving = true;
        if (character.SkillTask != null)
            return;

        var place = mate.Transform.World.Position;
        if (MathUtil.CalculateDistance(character.Transform.World.Position, place) > PotionRange)
        {
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(BotSteering.ApproachPoint(character.Transform.World.Position, place, PotionRange - 1f));
            return;
        }

        if (now < _nextPotion)
            return;
        _nextPotion = now + s_potionRetry;
        bot.Mover.Stop();
        if (GiveItem(character, mate, PotionItemId, Config.PetPotionPrice))
            Interlocked.Increment(ref s_potions);
    }

    /// <summary>
    /// Gives a hurt pet a potion and a young one something to eat
    /// </summary>
    private void Care(Character character, Units.Mate mate, DateTime now)
    {
        if (character.SkillTask != null || character.IsRiding)
            return;

        if (now >= _nextPotion && BotPetRules.NeedsPotion(mate.Hpp, Config.PetPotionBelowPercent)
            && MathUtil.CalculateDistance(character.Transform.World.Position, mate.Transform.World.Position) <= PotionRange)
        {
            _nextPotion = now + s_potionInterval;
            if (GiveItem(character, mate, PotionItemId, Config.PetPotionPrice))
                Interlocked.Increment(ref s_potions);
            return;
        }

        if (character.IsInBattle || now < _nextMeal)
            return;

        // Bots that came online together do not all feed their pets in the same minute
        var isFirst = _nextMeal == default;
        _nextMeal = now + TimeSpan.FromMinutes(Math.Max(1, isFirst ? Random.Shared.Next(1, Math.Max(2, Config.PetFeedMinutes)) : Config.PetFeedMinutes));
        if (!isFirst && BotPetRules.NeedsFood(mate.Level, character.Level, mate.IsMaxLevel) && GiveItem(character, mate, FoodItemId, Config.PetFoodPrice))
            Interlocked.Increment(ref s_fed);
    }

    /// <summary>
    /// Uses an item on the pet
    /// </summary>
    private bool GiveItem(Character character, Units.Mate mate, uint itemId, int price)
    {
        var item = FindOrBuy(character, itemId, price);
        if (item == null || SkillManager.Instance.GetSkillTemplate(item.Template.UseSkillId) is not { } template)
            return false;

        if (template.CastingTime > 0)
            bot.Mover.PauseUntil(DateTime.UtcNow + TimeSpan.FromMilliseconds(template.CastingTime + 300));
        // The game checks what the player has selected, not what the item is used on
        var selected = character.CurrentTarget;
        character.CurrentTarget = mate;
        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id };
        var result = new Skill(template, character).Use(character, caster, new SkillCastUnitTarget(mate.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        character.CurrentTarget = selected;
        if (result == SkillResult.Success)
            return true;

        if (Interlocked.Increment(ref s_refused) <= 10)
            Logger.Info($"Bot {bot.Name} could not give item {itemId} to its pet, {result}");

        bot.Mover.PauseUntil(default);
        return false;
    }

    /// <summary>
    /// No merchant sells what a pet needs, so the bot pays for it on the spot
    /// </summary>
    private static Item FindOrBuy(Character character, uint itemId, int price)
    {
        var bag = character.Inventory.Bag;
        if (bag.Items.FirstOrDefault(item => item?.TemplateId == itemId) is { } own)
            return own;
        if (!Config.GivePetCare || character.Money < price || bag.FreeSlotCount < 1 || !bag.AcquireDefaultItem(ItemTaskType.StoreBuy, itemId, 1))
            return null;

        if (price > 0)
            character.SubtractMoney(SlotType.Inventory, price, ItemTaskType.StoreBuy);
        return bag.Items.FirstOrDefault(item => item?.TemplateId == itemId);
    }

    private void Call(Character character, DateTime now)
    {
        var item = FindPetItem(character) ?? GivePetItem(character);
        var skillTemplate = item == null ? null : SkillManager.Instance.GetSkillTemplate(item.Template.UseSkillId);
        if (skillTemplate == null)
        {
            _nextTry = now + s_retryWithoutItem;
            return;
        }

        // The game wants a minute between two calls
        if (character.Cooldowns.CheckCooldown(skillTemplate.Id))
        {
            _nextTry = now + s_callCooldown;
            return;
        }

        // Calling a pet takes a moment of standing still
        bot.Mover.PauseUntil(now + s_summonTimeout);
        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id };
        var skill = new Skill(skillTemplate, character);
        var result = skill.Use(character, caster, new SkillCastUnitTarget(character.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result != SkillResult.Success)
        {
            bot.Mover.PauseUntil(default);
            _nextTry = now + s_retryAfterFailure;
            if (Interlocked.Increment(ref s_failures) <= 10)
                Logger.Warn($"Bot {bot.Name} could not call its pet with item {item.TemplateId}, skill {skillTemplate.Id}: {result}");
            return;
        }

        _summoning = true;
        _summonDeadline = now + s_summonTimeout;
    }

    /// <summary>
    /// Walks the pet one step, the way a client reports where a pet went
    /// </summary>
    private void Move(Character character, Units.Mate mate, float x, float y, float z, float goalZ)
    {
        if (!BotMover.InsideWorld(character, x, y))
            return;

        var floor = WorldManager.Instance.GetHeight(character.Transform.ZoneId, x, y, z);
        var height = floor == 0f ? goalZ : floor;
        var heading = (float)MathUtil.CalculateAngleFrom(mate.Transform.World.Position, new Jitter2.LinearMath.JVector(x, y, height));
        var headingRad = heading * MathF.PI / 180f;

        var moveType = BotMover.CreateMoveType(character, x, y, height);
        moveType.VelX = (short)(MathF.Cos(headingRad) * Speed * 1000f);
        moveType.VelY = (short)(MathF.Sin(headingRad) * Speed * 1000f);
        moveType.RotationZ = MathUtil.ConvertDegreeToSByteDirection(BotSteering.HeadingToYawDeg(heading));
        moveType.DeltaMovement[1] = 127;
        moveType.Flags = MoveTypeFlags.Moving | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);

        var petObjId = mate.ObjId;
        // Field order of CSMoveUnitPacket
        bot.Send<CSMoveUnitPacket>(stream =>
        {
            stream.WriteBc(petObjId);
            stream.Write((byte)MoveTypeEnum.Unit);
            stream.Write(moveType);
        });
    }

    private static void Attack(Units.Mate mate, Unit target)
    {
        var skillTemplate = AttackSkill(mate);
        if (skillTemplate == null)
            return;

        var skill = new Skill(skillTemplate, mate);
        var result = skill.Use(mate, new SkillCasterUnit(mate.ObjId), new SkillCastUnitTarget(target.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result == SkillResult.Success)
            Interlocked.Increment(ref s_attacks);
    }

    /// <summary>
    /// A skill of the pet that hurts, otherwise the plain attack of the kind of animal it is
    /// </summary>
    private static SkillTemplate AttackSkill(Units.Mate mate)
    {
        var candidates = new List<uint>(mate.Skills ?? []);
        candidates.AddRange(MateGameData.Instance.GetMateSkills(mate.TemplateId) ?? []);
        foreach (var skillId in candidates)
        {
            var template = SkillManager.Instance.GetSkillTemplate(skillId);
            if (template?.Effects != null && template.Effects.Any(effect => effect.Template is DamageEffect))
                return template;
        }

        var baseSkill = mate.Template?.BaseSkillId ?? 0;
        return baseSkill > 0 ? SkillManager.Instance.GetSkillTemplate((uint)baseSkill) : null;
    }

    private static Item FindPetItem(Character character)
    {
        var known = PetItems();
        return character.Inventory.Bag.Items.FirstOrDefault(item => item != null && known.Contains(item.TemplateId) && CanCall(character, item.TemplateId));
    }

    /// <summary>
    /// Some pets need a higher level than others before they come when called
    /// </summary>
    internal static bool CanCall(Character character, uint itemId)
    {
        var skill = SkillManager.Instance.GetSkillTemplate(ItemManager.Instance.GetTemplate(itemId)?.UseSkillId ?? 0);
        return skill != null
            && UnitRequirementsGameData.Instance.CanUseSkill(skill, character, new SkillItem { ObjId = character.ObjId }).ResultKey == SkillResultKeys.ok;
    }

    private Item GivePetItem(Character character)
    {
        if (!Config.GivePets || character.Inventory.Bag.FreeSlotCount < 1)
            return null;

        var known = PetItems().Where(itemId => CanCall(character, itemId)).ToList();
        var templateId = Config.PetItemId != 0 ? Config.PetItemId : BotRider.PickMountItem(known, bot.Name);
        if (templateId == 0 || !CanCall(character, templateId))
            return null;

        var item = ItemManager.Instance.Create(templateId, 1, 0);
        if (item == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
            return null;

        Logger.Info($"Bot {bot.Name} got a battle pet: item {templateId} \"{LocalizationManager.Instance.Get("items", "name", templateId)}\"");
        return character.Inventory.Bag.Items.FirstOrDefault(bagItem => bagItem != null && bagItem.TemplateId == templateId);
    }

    /// <summary>
    /// Pet items, found once by their English names. The game data does not say which pets fight.
    /// </summary>
    private static List<uint> PetItems()
    {
        if (s_petItems != null)
            return s_petItems;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_petItems != null)
                return s_petItems;
#pragma warning restore CA1508

            var found = new List<(int Level, uint Id)>();
            if (Config.PetItemId != 0)
                found.Add((0, Config.PetItemId));

            foreach (var template in ItemManager.Instance.GetAllItems())
            {
                if (template is not SummonMateTemplate { UseSkillId: > 0 } petTemplate || petTemplate.NpcId == 0)
                    continue;

                var name = LocalizationManager.Instance.Get("items", "name", template.Id, template.Name ?? "");
                if (BotPetRules.IsPetName(name, Config.PetNameWords))
                    found.Add((template.Level, template.Id));
            }

            // The plainest few, the rest are rare or bought ones
            var items = found.OrderBy(item => item.Level).ThenBy(item => item.Id).Select(item => item.Id).Distinct().Take(8).ToList();
            Logger.Info($"Bot battle pets: {items.Count} pet items ({string.Join(", ", items)})");
            s_petItems = items;
            return items;
        }
    }
}
