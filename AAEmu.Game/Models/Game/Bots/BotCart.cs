using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about farm wagons that need no game state, so they can be tested on their own
/// </summary>
public static class BotCartRules
{
    /// <summary>One in a rotation packet is this many steps</summary>
    private const float RotationSteps = 32767f;

    /// <summary>
    /// Whether a bot is one of those that drive. The same bot always gives the same answer.
    /// </summary>
    public static bool IsDriver(string name, int percent)
    {
        var hash = 23u;
        foreach (var letter in name ?? "")
            hash = unchecked(hash * 31 + char.ToLowerInvariant(letter));
        return hash % 100 < percent;
    }

    /// <summary>
    /// Turns towards a heading without going past it
    /// </summary>
    /// <param name="most">Largest turn in degrees</param>
    /// <returns>The new heading in degrees</returns>
    public static float TurnTowards(float current, float wanted, float most)
    {
        var turn = MathF.IEEERemainder(wanted - current, 360f);
        return current + Math.Clamp(turn, -most, most);
    }

    /// <summary>
    /// The turn of a vehicle that stands level, the way its movement packet holds it
    /// </summary>
    /// <param name="yawDeg">Yaw in degrees, 0 faces +Y</param>
    public static short RotationZ(float yawDeg)
    {
        // Half a turn more gives the same direction with the sign the packet can hold
        var half = MathF.IEEERemainder(yawDeg, 360f) * MathF.PI / 360f;
        return (short)(MathF.Sin(half) * RotationSteps);
    }
}

/// <summary>
/// Has a bot with a pack on its back drive a farm wagon to the trader. It reads the scroll of the wagon, sits down on the
/// driver's seat and is moved by <see cref="BotMover"/> with the packets of a client that drives.
/// </summary>
public class BotCart(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Scroll of the farm wagon</summary>
    internal const uint WagonItemId = 18660;

    /// <summary>Puts the pack on the back into a free slot of a wagon</summary>
    private const uint StorePackSkillId = 15307;

    /// <summary>Takes a pack out of a slot onto the back</summary>
    private const uint TakePackSkillId = 15309;

    /// <summary>A bot stands this close to its wagon to load it, in meters</summary>
    private const float LoadRange = 6f;

    /// <summary>A bot gets off this close to where it is going, in meters</summary>
    private const float GetOffRange = 22f;

    /// <summary>A wagon left standing for a fight is used again from this close, in meters</summary>
    private const float GetOnRange = 15f;

    /// <summary>One with packs on it waits for a bot that went on to the trader on foot, in meters</summary>
    private const float GetOnRangeLoaded = 40f;

    private static readonly TimeSpan s_callLimit = TimeSpan.FromSeconds(14);
    private static readonly TimeSpan s_retry = TimeSpan.FromMinutes(2);

    /// <summary>The game wants this long between two uses of the scroll</summary>
    private static readonly TimeSpan s_cooldown = TimeSpan.FromSeconds(20);

    /// <summary>Moving a pack takes a second, and the next one is not started in the same moment</summary>
    private static readonly TimeSpan s_packTime = TimeSpan.FromSeconds(2.5);

    private static int s_calls;
    private static int s_trips;
    private static int s_failures;
    private static int s_bought;
    private static int s_loaded;

    private volatile Slave _wagon;
    private volatile bool _isDriving;
    private volatile Task _leaving;
    private bool _isCalling;
    private DateTime _callUntil;
    private DateTime _nextTry;
    private DateTime _nextPackAt;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_calls} wagons called, {s_trips} times driven, {s_loaded} packs loaded, {s_bought} bought, {s_failures} failed calls";

    /// <summary>True while the bot waits for its wagon</summary>
    public bool IsCalling => _isCalling;

    /// <summary>Set while packs are put on the wagon or taken off, it is called for that and stays where it is</summary>
    public bool IsHeld { get; set; }

    /// <summary>True while the wagon of the bot stands in the world</summary>
    public bool IsOut => _wagon is { IsDead: false, ObjId: not 0 };

    /// <summary>Packs on the wagon</summary>
    public int Cargo => IsOut ? Slots(TakePackSkillId).Count : 0;

    /// <summary>Whether another pack fits on the wagon</summary>
    public bool HasRoom => IsOut && Slots(StorePackSkillId).Count > 0;

    /// <summary>Whether a bot is one of those that drive</summary>
    public static bool IsDriver(Bot bot, Character character)
    {
        return Config.PackCarts && character.Level >= Config.PackCartMinLevel && BotCartRules.IsDriver(bot.Name, Config.PackCartPercent);
    }

    public static bool HasWagon(Character character) => character.Inventory.Bag.Items.Any(item => item?.TemplateId == WagonItemId);

    /// <summary>Whether the bot has a wagon to call or buys one when it needs it</summary>
    public bool CanCall(Character character)
    {
        return IsDriver(bot, character)
            && (HasWagon(character) || (Config.GiveCarts && character.Money >= Config.PackCartPrice && character.Inventory.Bag.FreeSlotCount >= 1));
    }

    /// <summary>The wagon the bot drives, null when it is on foot</summary>
    public Slave Driven => _isDriving && _wagon is { IsDead: false, ObjId: not 0 } wagon ? wagon : null;

    /// <summary>
    /// Called on every decision tick outside of fights
    /// </summary>
    /// <param name="remaining">How far the bot still has to go, 0 when it stands</param>
    /// <param name="mayDrive">True while the bot carries a pack and does nothing else</param>
    public void Update(Character character, DateTime now, float remaining, bool mayDrive)
    {
        if (!_isCalling && _wagon == null && !IsHeld && (!mayDrive || !Config.PackCarts))
            return;

        try
        {
            Step(character, now, remaining, mayDrive && Config.PackCarts);
        }
        catch (Exception e)
        {
            _nextTry = now + s_retry;
            Interlocked.Increment(ref s_failures);
            Logger.Warn(e, $"Bot {bot.Name} had trouble with its wagon");
            PutAway(character);
        }
    }

    private void Step(Character character, DateTime now, float remaining, bool mayDrive)
    {
        if (_leaving is { IsCompleted: false })
            return;

        if (_isCalling)
        {
            var wagon = character.ParentWorld.SlaveManager.GetActiveSlaveByOwnerObjId(character.ObjId);
            if (wagon is { IsVisible: true })
            {
                _wagon = wagon;
                _isCalling = false;
                Interlocked.Increment(ref s_calls);
                bot.Mover.PauseUntil(default);
            }
            else if (now >= _callUntil)
            {
                _isCalling = false;
                _nextTry = now + s_retry;
                Interlocked.Increment(ref s_failures);
                bot.Mover.PauseUntil(default);
            }

            return;
        }

        if (_wagon != null)
        {
            if (!mayDrive && character.IsInBattle)
            {
                // The wagon waits for the end of the fight
                GetOff(character);
                return;
            }

            var hasLoad = bot.Brain.PackRunner.HasLoad;
            var isNear = BotDungeonRules.Flat(character.Transform.World.Position, _wagon.Transform.World.Position) <= (hasLoad ? GetOnRangeLoaded : GetOnRange);
            if (IsOut && (IsHeld || (isNear && hasLoad)))
            {
                // A wagon with packs on it is not sent away at the end of the road
                if (IsHeld || !mayDrive || remaining < GetOffRange)
                    GetOff(character);
                else if (!_isDriving)
                    GetOn(character);
                return;
            }

            if (!mayDrive || remaining < GetOffRange || _wagon.IsDead || _wagon.ObjId == 0 || !isNear)
            {
                _nextTry = now + s_cooldown;
                PutAway(character);
            }
            else if (!_isDriving)
            {
                GetOn(character);
            }

            return;
        }

        if (!IsHeld && (!mayDrive || remaining < Config.PackCartMinDistance))
            return;
        if (now < _nextTry || character.SkillTask != null || character.IsRiding || !IsDriver(bot, character))
            return;

        Call(character, now);
    }

    /// <summary>
    /// Puts the pack on the bot's back on the wagon. It takes a moment, the back is empty afterwards.
    /// </summary>
    public void Store(Character character, DateTime now) => MovePack(character, now, StorePackSkillId);

    /// <summary>
    /// Takes a pack off the wagon. It takes a moment, the pack is on the back afterwards.
    /// </summary>
    public void Take(Character character, DateTime now) => MovePack(character, now, TakePackSkillId);

    private void MovePack(Character character, DateTime now, uint skillId)
    {
        if (!IsOut || _wagon is not { } wagon || character.SkillTask != null || now < _nextPackAt)
            return;

        GetOff(character);
        var position = character.Transform.World.Position;
        var place = wagon.Transform.World.Position;
        if (BotDungeonRules.Flat(position, place) > LoadRange)
        {
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(BotSteering.ApproachPoint(position, place, LoadRange - 2f));
            return;
        }

        if (Slots(skillId).FirstOrDefault() is not { } slot)
            return;

        _nextPackAt = now + s_packTime;
        bot.Mover.Stop();
        bot.Mover.Look(place);
        if (BotGatherer.UseDoodad(character, slot, skillId) != SkillResult.Success)
            Interlocked.Increment(ref s_failures);
        else if (skillId == StorePackSkillId)
            Interlocked.Increment(ref s_loaded);
    }

    /// <summary>
    /// The pack slots of the wagon that can be used with a skill right now
    /// </summary>
    private List<Doodad> Slots(uint skillId)
    {
        return _wagon?.AttachedDoodads.ToArray()
            .Where(doodad => DoodadManager.Instance.GetDoodadFuncs(doodad.FuncGroupId)?.Any(func => BotGatherer.UseSkillOf(func) == skillId) == true)
            .ToList() ?? [];
    }

    private void Call(Character character, DateTime now)
    {
        _nextTry = now + s_retry;
        var item = character.Inventory.Bag.Items.FirstOrDefault(item => item?.TemplateId == WagonItemId) ?? Buy(character);
        if (item == null || SkillManager.Instance.GetSkillTemplate(item.Template.UseSkillId) is not { } template)
            return;

        var place = character.Transform.World.Position;
        bot.Mover.PauseUntil(now + s_callLimit);
        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id };
        var target = new SkillCastPositionTarget { PosX = place.X, PosY = place.Y, PosZ = place.Z };
        var result = new Skill(template, character).Use(character, caster, target, SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result != SkillResult.Success)
        {
            bot.Mover.PauseUntil(default);
            if (Interlocked.Increment(ref s_failures) <= 10)
                Logger.Warn($"Bot {bot.Name} could not call its wagon: {result}");
            return;
        }

        _isCalling = true;
        _callUntil = now + s_callLimit;
    }

    /// <summary>
    /// The game has no merchant for wagons, so the bot pays what one is worth
    /// </summary>
    private Item Buy(Character character)
    {
        if (!Config.GiveCarts || character.Money < Config.PackCartPrice || character.Inventory.Bag.FreeSlotCount < 1)
            return null;

        var item = ItemManager.Instance.Create(WagonItemId, 1, 0);
        if (item?.Template is not SummonSlaveTemplate || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
            return null;

        if (Config.PackCartPrice > 0)
            character.SubtractMoney(SlotType.Inventory, Config.PackCartPrice, ItemTaskType.StoreBuy);
        Interlocked.Increment(ref s_bought);
        return item;
    }

    private void GetOn(Character character)
    {
        var wagon = _wagon;
        var tlId = wagon.TlId;
        bot.Send<CSBindSlavePacket>(stream => stream.Write(tlId));
        if (!wagon.AttachedCharacters.TryGetValue(AttachPointKind.Driver, out var driver) || driver != character)
        {
            Interlocked.Increment(ref s_failures);
            PutAway(character);
            return;
        }

        bot.Mover.ClearPath();
        _isDriving = true;
        Interlocked.Increment(ref s_trips);
    }

    /// <summary>
    /// Gets off for a fight and leaves the wagon standing
    /// </summary>
    public void GetOff(Character character)
    {
        if (!_isDriving)
            return;

        // The mover may be in the middle of a step with the wagon, which would put the bot back on it
        bot.Mover.Exclusively(() =>
        {
            _isDriving = false;
            if (_wagon is not { } wagon)
                return;
            var tlId = wagon.TlId;
            bot.Send<CSDiscardSlavePacket>(stream => stream.Write(tlId));
        });
        bot.Mover.ClearPath();
    }

    /// <summary>
    /// Gets off and sends the wagon away. It is saved to the database, which is done on another thread.
    /// </summary>
    public void PutAway(Character character)
    {
        if (_isCalling)
            bot.Mover.PauseUntil(default);
        _isCalling = false;
        GetOff(character);
        if (_wagon is not { } wagon)
            return;

        _wagon = null;
        var manager = wagon.ParentWorld?.SlaveManager;
        _leaving = Task.Run(() =>
        {
            try
            {
                manager?.Delete(character, wagon.ObjId, true);
            }
            catch (Exception e)
            {
                Logger.Warn(e, $"The wagon of bot {bot.Name} could not be sent away");
            }
        });
    }

    /// <summary>
    /// Leaves the wagon behind where the water gets deep
    /// </summary>
    public void LeaveAtShore(Character character)
    {
        _nextTry = DateTime.UtcNow + s_retry;
        PutAway(character);
    }

    /// <summary>
    /// Forgets the wagon when the bot leaves the world, the game itself removes it
    /// </summary>
    public void Reset()
    {
        _isDriving = false;
        _isCalling = false;
        _wagon = null;
        _nextTry = default;
        IsHeld = false;
    }

    /// <summary>
    /// The movement a client sends for the vehicle it drives
    /// </summary>
    internal static VehicleMoveType CreateMoveType(float x, float y, float z, float headingDeg, float speed)
    {
        var heading = headingDeg * MathF.PI / 180f;
        var velocity = MathF.Min(speed * 1000f, short.MaxValue);
        var moveType = (VehicleMoveType)MoveType.GetType(MoveTypeEnum.Vehicle);
        moveType.Time = (uint)(DateTime.UtcNow - DateTime.UtcNow.Date).TotalMilliseconds;
        moveType.X = x;
        moveType.Y = y;
        moveType.Z = z;
        moveType.VelX = (short)(MathF.Cos(heading) * velocity);
        moveType.VelY = (short)(MathF.Sin(heading) * velocity);
        moveType.RotationZ = BotCartRules.RotationZ(BotSteering.HeadingToYawDeg(headingDeg));
        return moveType;
    }
}
