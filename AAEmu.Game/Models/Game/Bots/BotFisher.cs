using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Containers;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The rules of bot fishing that need no game objects
/// </summary>
public static class BotFishingRules
{
    /// <summary>The fishing rods of the game, by item id</summary>
    private static readonly HashSet<uint> s_rods = [27308, 27309, 27310, 27311, 27312];

    /// <summary>
    /// Whether an item is a fishing rod
    /// </summary>
    /// <param name="configuredRod">The rod bots are given, which counts as one whatever its id</param>
    public static bool IsRod(uint templateId, uint configuredRod)
    {
        return templateId != 0 && (templateId == configuredRod || s_rods.Contains(templateId));
    }

    /// <summary>
    /// Whether a bot is one of those that fish. Always the same answer for one bot.
    /// </summary>
    public static bool Fishes(bool enabled, int level, int minLevel, string botName, int percent)
    {
        return enabled && level >= minLevel && BotGrowthRules.Lot(botName, 9) < percent;
    }

    /// <summary>
    /// Finds where to stand and where to cast along one line of ground samples that leads away from the bot
    /// </summary>
    /// <param name="deep">For each sample, whether the water there is deep enough to fish in</param>
    /// <param name="spacing">Distance between two samples, in meters</param>
    /// <param name="minCast">Shortest cast the skill allows, in meters</param>
    /// <param name="maxCast">Longest cast the skill allows, in meters</param>
    /// <param name="standIndex">The last dry sample before the water</param>
    /// <param name="castIndex">A sample in the water that is in casting range of it</param>
    public static bool PickAlongLine(IReadOnlyList<bool> deep, float spacing, float minCast, float maxCast, out int standIndex, out int castIndex)
    {
        standIndex = -1;
        castIndex = -1;
        if (spacing <= 0f)
            return false;

        for (var i = 1; i < deep.Count; i++)
        {
            if (!deep[i] || deep[i - 1])
                continue;

            // The cast has to land in water, and a little past the shortest range so a small step does not spoil it
            for (var j = i; j < deep.Count; j++)
            {
                var range = (j - (i - 1)) * spacing;
                if (range > maxCast - 2f)
                    break;
                if (range < minCast + 2f || !deep[j])
                    continue;

                standIndex = i - 1;
                castIndex = j;
                return true;
            }

            return false;
        }

        return false;
    }
}

/// <summary>
/// Has a bot go fishing now and then: it walks to the nearest shore, takes out a rod, casts into the water
/// for a while and then puts its weapon back
/// </summary>
public class BotFisher(Bot bot)
{
    private enum Stage
    {
        Idle,
        Walking,
        Fishing
    }

    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private const float SampleSpacing = 4f;
    private const float MinWaterDepth = 1.5f;
    private const float MinCastRange = 8f;
    private const float MaxCastRange = 30f;
    private const int Directions = 12;

    /// <summary>The bot gives up on a spot it cannot reach in this time</summary>
    private static readonly TimeSpan s_walkTimeout = TimeSpan.FromMinutes(2);

    /// <summary>How often a bot that is not fishing thinks about it</summary>
    private static readonly TimeSpan s_idleCheck = TimeSpan.FromSeconds(30);

    /// <summary>A cast and the wait for a bite take about this long</summary>
    private static readonly TimeSpan s_castTime = TimeSpan.FromSeconds(10);

    private static int s_sessions;
    private static int s_casts;
    private static int s_catches;
    private static int s_refused;
    private static int s_noWater;

    private Stage _stage;
    private DateTime _nextTry;
    private DateTime _walkUntil;
    private DateTime _sessionUntil;
    private DateTime _nextCast;
    private JVector _stand;
    private JVector _cast;
    private int _refusedInARow;
    private int _bagBefore = -1;
    private ulong _weaponId;
    private ulong _offhandId;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_sessions} fishing trips, {s_casts} casts, {s_catches} catches, {s_refused} casts refused, {s_noWater} times no water near";

    /// <summary>True while the bot is on its way to the water or fishing</summary>
    public bool IsBusy => _stage != Stage.Idle;

    /// <summary>What the bot is doing, for the bot list</summary>
    public string Status => _stage == Stage.Walking ? "walking to a fishing spot" : "fishing";

    /// <summary>
    /// Forgets the trip, for when the bot leaves the world. Which weapon the bot put away is kept, so that it
    /// can take it out again when it is back.
    /// </summary>
    public void Reset()
    {
        _stage = Stage.Idle;
        _nextTry = default;
        _nextCast = default;
        _refusedInARow = 0;
        _bagBefore = -1;
    }

    /// <summary>
    /// Ends the trip at once, for when a fight starts
    /// </summary>
    public void Stop(Character character, DateTime now)
    {
        if (_stage == Stage.Idle)
            return;

        End(character, now);
    }

    /// <summary>
    /// Called between fights
    /// </summary>
    /// <param name="free">Whether the bot has nothing more pressing to do</param>
    /// <returns>True while the bot is busy fishing</returns>
    public bool Update(Character character, DateTime now, bool free)
    {
        try
        {
            switch (_stage)
            {
                case Stage.Walking:
                    return Walk(character, now);
                case Stage.Fishing:
                    return Fish(character, now);
                default:
                    return free && Begin(character, now);
            }
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} could not go on fishing");
            _stage = Stage.Idle;
            _nextTry = now + TimeSpan.FromMinutes(30);
            return false;
        }
    }

    private bool Begin(Character character, DateTime now)
    {
        if (now < _nextTry)
            return false;
        _nextTry = now + s_idleCheck;

        // A rod still in hand is left over from a trip that ended when the bot left the world
        PutRodAway(character);

        if (!BotFishingRules.Fishes(Config.Fishing, character.Level, Config.FishingMinLevel, bot.Name, Config.FishingPercent))
        {
            _nextTry = now + TimeSpan.FromMinutes(10);
            return false;
        }

        if (character.IsInBattle || bot.Mover.IsSwimming)
            return false;

        if (!FindSpot(character, out _stand, out _cast))
        {
            Interlocked.Increment(ref s_noWater);
            _nextTry = now + TimeSpan.FromMinutes(5);
            return false;
        }

        _stage = Stage.Walking;
        _walkUntil = now + s_walkTimeout;
        bot.Mover.Goto(_stand);
        return true;
    }

    private bool Walk(Character character, DateTime now)
    {
        var position = character.Transform.World.Position;
        if (BotTravelRules.Distance(position, _stand) > 2.5f)
        {
            if (now > _walkUntil || bot.Mover.IsSwimming)
            {
                bot.Mover.Stop();
                _stage = Stage.Idle;
                _nextTry = now + TimeSpan.FromMinutes(10);
                return false;
            }

            if (bot.Mover.IsIdle)
                bot.Mover.Goto(_stand);
            return true;
        }

        bot.Mover.Stop();
        if (character.IsRiding)
        {
            bot.Brain.DismountLostMount(character);
            return true;
        }

        if (!Prepare(character))
        {
            _stage = Stage.Idle;
            _nextTry = now + TimeSpan.FromMinutes(30);
            return false;
        }

        var minutes = Random.Shared.Next(Math.Max(1, Config.FishingSessionMinutesMin),
            Math.Max(Config.FishingSessionMinutesMin, Config.FishingSessionMinutesMax) + 1);
        _stage = Stage.Fishing;
        _sessionUntil = now + TimeSpan.FromMinutes(minutes);
        _nextCast = now + TimeSpan.FromSeconds(2 + Random.Shared.NextDouble() * 2);
        _refusedInARow = 0;
        _bagBefore = -1;
        Interlocked.Increment(ref s_sessions);
        return true;
    }

    private bool Fish(Character character, DateTime now)
    {
        if (now < _nextCast || character.SkillTask != null || character.ActivePlotState != null)
            return true;

        // Whatever came into the bag since the last cast is counted as the catch of it
        var bagNow = CountBag(character);
        if (_bagBefore >= 0 && bagNow > _bagBefore)
            Interlocked.Increment(ref s_catches);
        _bagBefore = -1;

        var moved = BotTravelRules.Distance(character.Transform.World.Position, _stand) > 4f;
        if (now > _sessionUntil || moved || _refusedInARow >= 3 || character.Inventory.Bag.FreeSlotCount < 2)
        {
            End(character, now);
            return false;
        }

        if (!HasBait(character) || !BotGatherer.EnsureLabor(character, Config.FishingSkillId))
        {
            End(character, now);
            return false;
        }

        var template = SkillManager.Instance.GetSkillTemplate(Config.FishingSkillId);
        if (template == null)
        {
            End(character, now);
            return false;
        }

        bot.Mover.Look(_cast);
        var target = new SkillCastPositionTarget { PosX = _cast.X, PosY = _cast.Y, PosZ = _cast.Z };
        var result = new Skill(template, character).Use(character, new SkillCasterUnit(character.ObjId), target,
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result == SkillResult.Success)
        {
            _refusedInARow = 0;
            _bagBefore = bagNow;
            Interlocked.Increment(ref s_casts);
            _nextCast = now + s_castTime + TimeSpan.FromSeconds(Random.Shared.NextDouble() * 4);
        }
        else
        {
            _refusedInARow++;
            if (Interlocked.Increment(ref s_refused) <= 10)
                Logger.Warn($"Bot {bot.Name} could not cast its fishing line: {result}");
            _nextCast = now + TimeSpan.FromSeconds(5);
        }

        return true;
    }

    private void End(Character character, DateTime now)
    {
        _stage = Stage.Idle;
        _bagBefore = -1;
        PutRodAway(character);

        var minutes = Random.Shared.Next(Math.Max(1, Config.FishingBreakMinutesMin),
            Math.Max(Config.FishingBreakMinutesMin, Config.FishingBreakMinutesMax) + 1);
        _nextTry = now + TimeSpan.FromMinutes(minutes);
    }

    /// <summary>
    /// Looks along lines in every direction for the nearest shore with water deep enough in casting range
    /// </summary>
    private static bool FindSpot(Character character, out JVector stand, out JVector cast)
    {
        stand = default;
        cast = default;

        var position = character.Transform.World.Position;
        var zoneId = character.Transform.ZoneId;
        var samples = Math.Max(4, (int)(Config.FishingSearchRadius / SampleSpacing));
        var firstAngle = Random.Shared.NextSingle() * MathF.Tau;
        var best = int.MaxValue;
        var points = new JVector[samples];
        var deep = new bool[samples];

        for (var direction = 0; direction < Directions; direction++)
        {
            var angle = firstAngle + direction * MathF.Tau / Directions;
            var dirX = MathF.Cos(angle);
            var dirY = MathF.Sin(angle);
            var previousZ = position.Z;

            for (var i = 0; i < samples; i++)
            {
                var x = position.X + dirX * i * SampleSpacing;
                var y = position.Y + dirY * i * SampleSpacing;
                points[i] = default;
                deep[i] = false;
                if (!BotMover.InsideWorld(character, x, y))
                    continue;

                var floor = WorldManager.Instance.GetHeight(zoneId, x, y, previousZ);
                if (floor == 0f)
                    continue;

                var surface = BotMover.WaterSurface(character, x, y, floor, previousZ);
                deep[i] = surface.HasValue && surface.Value - floor >= MinWaterDepth;
                points[i] = new JVector(x, y, deep[i] ? surface.Value : floor);
                previousZ = floor;
            }

            if (!BotFishingRules.PickAlongLine(deep, SampleSpacing, MinCastRange, MaxCastRange, out var standIndex, out var castIndex))
                continue;

            // No ground data where the bot would stand, or a shore that is a cliff
            var spot = points[standIndex];
            if (standIndex >= best || spot.Z == 0f || MathF.Abs(spot.Z - position.Z) > 20f)
                continue;

            best = standIndex;
            stand = spot;
            cast = points[castIndex];
        }

        return best != int.MaxValue;
    }

    /// <summary>
    /// Takes out the rod and makes sure there is bait
    /// </summary>
    private bool Prepare(Character character)
    {
        if (!HasBait(character))
        {
            if (!Config.FishingGiveGear || !Give(character, Config.FishingBaitItemId, 30))
                return false;
        }

        return TakeRod(character);
    }

    /// <summary>
    /// Puts a rod in the bot's hand and remembers what it held before
    /// </summary>
    internal bool TakeRod(Character character)
    {
        var equipment = character.Inventory.Equipment;
        var worn = equipment.GetItemBySlot((int)EquipmentItemSlot.Mainhand);
        if (worn != null && IsRod(worn))
            return true;

        var rod = character.Inventory.Bag.Items.FirstOrDefault(IsRod);
        if (rod == null)
        {
            if (!Config.FishingGiveGear || !Give(character, Config.FishingRodItemId, 1))
                return false;

            rod = character.Inventory.Bag.Items.FirstOrDefault(IsRod);
            if (rod == null)
                return false;
        }

        _weaponId = worn?.Id ?? 0;
        _offhandId = equipment.GetItemBySlot((int)EquipmentItemSlot.Offhand)?.Id ?? 0;
        Swap(character, rod, EquipmentItemSlot.Mainhand);

        // Without the rod in hand the bot would stand at the water swinging its sword
        return equipment.GetItemBySlot((int)EquipmentItemSlot.Mainhand)?.Id == rod.Id;
    }

    /// <summary>
    /// Puts the weapons back that the bot held before it took out the rod
    /// </summary>
    internal void PutRodAway(Character character)
    {
        var equipment = character.Inventory.Equipment;
        var worn = equipment.GetItemBySlot((int)EquipmentItemSlot.Mainhand);
        if (worn == null || !IsRod(worn))
            return;

        var bag = character.Inventory.Bag.Items;
        var weapon = _weaponId != 0 ? bag.FirstOrDefault(item => item.Id == _weaponId) : null;

        // After a server restart the bot no longer knows what it held, the best weapon in the bag will do
        weapon ??= bag
            .Where(item => item.Template is WeaponTemplate template && !IsRod(item) && item.Template.LevelRequirement <= character.Level
                && EquipmentContainer.GetAllowedGearSlots((EquipmentItemSlotType)template.HoldableTemplate.SlotTypeId).Contains(EquipmentItemSlot.Mainhand))
            .OrderByDescending(item => item.Template.Level)
            .FirstOrDefault();
        if (weapon != null)
            Swap(character, weapon, EquipmentItemSlot.Mainhand);

        var offhand = _offhandId != 0 ? bag.FirstOrDefault(item => item.Id == _offhandId) : null;
        if (offhand != null && equipment.GetItemBySlot((int)EquipmentItemSlot.Offhand) == null)
            Swap(character, offhand, EquipmentItemSlot.Offhand);

        _weaponId = 0;
        _offhandId = 0;
    }

    /// <summary>
    /// Moves an item from the bag into a gear slot, the way a client does it
    /// </summary>
    private void Swap(Character character, Item item, EquipmentItemSlot slot)
    {
        var itemId = item.Id;
        var wornId = character.Inventory.Equipment.GetItemBySlot((int)slot)?.Id ?? 0;
        var fromSlot = (byte)item.Slot;
        var toSlot = (byte)slot;
        bot.Send<CSSwapItemsPacket>(stream =>
        {
            stream.Write(itemId);
            stream.Write(wornId);
            stream.Write((byte)SlotType.Inventory);
            stream.Write(fromSlot);
            stream.Write((byte)SlotType.Equipment);
            stream.Write(toSlot);
        });
    }

    private static bool IsRod(Item item)
    {
        return BotFishingRules.IsRod(item.TemplateId, Config.FishingRodItemId);
    }

    private static bool HasBait(Character character)
    {
        return character.Inventory.Bag.Items.Any(item => item.TemplateId == Config.FishingBaitItemId && item.Count > 0);
    }

    private static bool Give(Character character, uint templateId, int count)
    {
        var item = ItemManager.Instance.Create(templateId, count, 0);
        return item != null && character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item);
    }

    /// <summary>
    /// How many things the bag holds, not counting bait
    /// </summary>
    private static int CountBag(Character character)
    {
        var total = 0;
        foreach (var item in character.Inventory.Bag.Items)
        {
            if (item.TemplateId != Config.FishingBaitItemId)
                total += item.Count;
        }

        return total;
    }
}
