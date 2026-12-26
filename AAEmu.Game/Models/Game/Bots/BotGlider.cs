using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Where a bot is in a glide
/// </summary>
public enum BotGlidePhase
{
    /// <summary>On the ground, the mover walks the bot</summary>
    None,

    /// <summary>Jumped, the glider is not open yet</summary>
    Jump,

    /// <summary>In the air under an open glider</summary>
    Glide,

    /// <summary>In the air without a glider: it did not open, was knocked shut, or the bot closed it</summary>
    Fall
}

/// <summary>
/// One movement update of a bot in the air: everything a movement packet needs
/// </summary>
/// <param name="X">New X</param>
/// <param name="Y">New Y</param>
/// <param name="Z">New height, in the air. The floor's height on the landing step.</param>
/// <param name="HeadingDeg">Direction of flight in degrees, 0 is +X, counter-clockwise</param>
/// <param name="VelX">Velocity along X in millimeters per second</param>
/// <param name="VelY">Velocity along Y in millimeters per second</param>
/// <param name="VelZ">Velocity upwards in millimeters per second, negative while sinking</param>
/// <param name="Flags">Movement flags</param>
/// <param name="ActorFlags">Actor flags. Without the standing-on-solid bit while in the air.</param>
/// <param name="Stance">Stance</param>
/// <param name="Alertness">Alertness</param>
/// <param name="Forward">Forward input, 127 while flying forward</param>
/// <param name="Phase">What the bot was doing this tick</param>
/// <param name="Landed">True on the one step that puts the bot back on the ground</param>
public readonly record struct GlideStep(float X, float Y, float Z, float HeadingDeg, short VelX, short VelY, short VelZ,
    MoveTypeFlags Flags, MoveTypeActorFlags ActorFlags, GameStanceType Stance, MoveTypeAlertness Alertness, sbyte Forward,
    BotGlidePhase Phase, bool Landed);

/// <summary>
/// Has a bot glide. A glider is an item worn in the backpack slot; using it in the air puts a gliding buff on the
/// character, and from there on the client flies by itself and only reports positions. The bot does the same:
/// it jumps, uses its glider's skill, and then this class works out each position of the flight for the mover to send.
/// It glides when its way drops off ahead, and now and then for fun from high ground near a player.
/// The decisions are made on the decision tick, the flying is done on the movement tick.
/// </summary>
public class BotGlider(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The edge a bot jumps off is looked for this far ahead, in meters</summary>
    private const float NearProbe = 6f;

    /// <summary>The drop of the way ahead is measured this far ahead, in meters</summary>
    private const float FarProbe = 40f;

    /// <summary>The ground must be at least this far below the bot at the near probe, in meters</summary>
    private const float MinLaunchHeight = 1.5f;

    /// <summary>A glide shorter than this is not worth opening the glider for, in meters</summary>
    private const float MinFlightLength = 25f;

    /// <summary>Speed upwards at the start of the jump, in meters per second: about a meter high</summary>
    private const float JumpSpeed = 4.5f;

    /// <summary>Height of the jump, where the forecast lets the glide start, in meters</summary>
    private const float JumpHeight = 0.8f;

    /// <summary>How fast a gliding bot turns, in degrees per second</summary>
    private const float TurnRate = 60f;

    /// <summary>A bot comes down once its goal is this close, in meters</summary>
    private const float DiveRange = 10f;

    /// <summary>Share of the forward speed a bot keeps when it comes down steeply</summary>
    private const float DiveSpeedShare = 0.3f;

    /// <summary>Meters forward for each meter down when a bot comes down steeply</summary>
    private const float DiveRatio = 0.5f;

    /// <summary>A bot found this far from where its last step put it was moved by something else, in meters</summary>
    private const float MovedAwayRange = 15f;

    /// <summary>How far a glide for fun aims, in meters. It ends where the ground is, long before.</summary>
    private const float FunGlideAim = 400f;

    /// <summary>The bot opens its glider this long after it jumped, as a player does at the top of the jump</summary>
    private static readonly TimeSpan s_openDelay = TimeSpan.FromSeconds(0.3);

    /// <summary>A glider that is not open this long after the jump is not going to open</summary>
    private static readonly TimeSpan s_openTimeout = TimeSpan.FromSeconds(1.5);

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_gearInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_retryAfterFailure = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_goalFresh = TimeSpan.FromSeconds(1);

    private static List<GliderCandidate> s_gliders;
    private static int s_launches;
    private static int s_funLaunches;
    private static int s_opened;
    private static int s_landings;
    private static int s_hops;
    private static int s_refusals;
    private static int s_openFailures;
    private static int s_cutShort;
    private static int s_given;
    private static long s_nextErrorLogTicks;

    /// <summary>Guards the fields below. Never held while calling into the server.</summary>
    private readonly object _sync = new();
    private BotGlidePhase _phase;
    private int _flight;
    private float _heading;
    private float _vertical;
    private float _launchSpeed;
    private JVector _last;
    private DateTime _startedAt;
    private bool _fun;
    private JVector _funGoal;
    private bool _openTried;
    private bool _closePending;
    private JVector _goal;
    private DateTime _goalAt;
    private DateTime _cooldownUntil;

    // Only touched on the decision tick
    private DateTime _nextCheck;
    private DateTime _nextFunRoll;
    private DateTime _nextGearCheck;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: what the gliders did since the server started</summary>
    public static string Diagnostics
    {
        get
        {
            var gliders = s_gliders;
            var known = gliders == null ? "glider items not looked up yet" : $"{gliders.Count} glider items known";
            return $"{s_launches} jumps ({s_funLaunches} for fun), {s_opened} gliders opened, {s_landings} landed, {s_hops} hops without a glide, " +
                   $"{s_openFailures} would not open, {s_cutShort} cut short, {s_refusals} places refused, {s_given} gliders given, {known}";
        }
    }

    /// <summary>
    /// True from the jump until the bot stands on the ground again. The mover must not walk the bot meanwhile.
    /// </summary>
    public bool IsAirborne
    {
        get
        {
            lock (_sync)
                return _phase != BotGlidePhase.None;
        }
    }

    /// <summary>
    /// What the bot is doing in the air right now
    /// </summary>
    public BotGlidePhase Phase
    {
        get
        {
            lock (_sync)
                return _phase;
        }
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        lock (_sync)
        {
            _phase = BotGlidePhase.None;
            _flight++;
            _closePending = false;
            _openTried = false;
            _goalAt = default;
            _cooldownUntil = default;
        }

        _nextCheck = default;
        _nextFunRoll = default;
        _nextGearCheck = default;
    }

    #region Glider item

    /// <summary>
    /// The glider a character wears, null when its backpack slot is empty or holds something else
    /// </summary>
    public static Item WornGlider(Character character)
    {
        var worn = character?.Inventory?.Equipment?.GetItemBySlot((int)EquipmentItemSlot.Backpack);
        return worn != null && BotGliderRules.IsGlider(worn.Template) ? worn : null;
    }

    /// <summary>
    /// Makes sure a bot wears a glider: puts the one from its bag back on, or gives it the plainest one the game
    /// data has. Something else in the backpack slot, a trade pack, stays where it is.
    /// Works before the character is in the world and while it is.
    /// </summary>
    /// <returns>True when the character wears a glider afterwards</returns>
    public static bool GiveGlider(Character character)
    {
        try
        {
            var inventory = character?.Inventory;
            var equipment = inventory?.Equipment;
            if (equipment == null)
                return false;

            var worn = equipment.GetItemBySlot((int)EquipmentItemSlot.Backpack);
            if (worn != null)
                return BotGliderRules.IsGlider(worn.Template);

            if (!Config.Gliders)
                return false;

            // One in the bag was taken off for a trade pack, it goes back on. Same call as dragging it there.
            var spare = inventory.Bag?.Items.ToList().FirstOrDefault(item => BotGliderRules.IsGlider(item.Template));
            if (spare != null)
            {
                return inventory.SplitOrMoveItem(ItemTaskType.SwapItems, spare.Id, SlotType.Inventory, (byte)spare.Slot,
                    0, SlotType.Equipment, (byte)EquipmentItemSlot.Backpack);
            }

            if (!Config.GiveGliders || character.Level < Config.GliderMinLevel)
                return false;

            var templateId = Config.GliderItemId != 0 ? Config.GliderItemId : BotGliderRules.PickGlider(Gliders(), character.Level);
            if (templateId == 0 || !BotGliderRules.IsGlider(ItemManager.Instance.GetTemplate(templateId)))
                return false;

            var item = ItemManager.Instance.Create(templateId, 1, 0);
            if (item == null)
                return false;

            item.SlotType = SlotType.Equipment;
            item.Slot = (int)EquipmentItemSlot.Backpack;
            if (!equipment.AddOrMoveExistingItem(ItemTaskType.Invalid, item, (int)EquipmentItemSlot.Backpack))
            {
                Logger.Warn($"Bot {character.Name} could not put on glider item {templateId}");
                return false;
            }

            Interlocked.Increment(ref s_given);
            Logger.Info($"Bot {character.Name} got a glider: item {templateId} \"{LocalizationManager.Instance.Get("items", "name", templateId)}\"");
            return true;
        }
        catch (Exception e)
        {
            LogError(e, $"Could not give bot {character?.Name} a glider");
            return false;
        }
    }

    /// <summary>
    /// The glider items of the game data, the plainest first. Found once, by what they are: backpack items of the
    /// glider kind that have a skill to use.
    /// </summary>
    internal static List<GliderCandidate> Gliders()
    {
        var known = s_gliders;
        if (known != null)
            return known;

        var candidates = new List<GliderCandidate>();
        foreach (var template in ItemManager.Instance.GetAllItems())
        {
            if (!BotGliderRules.IsGlider(template) || template.UseSkillId == 0)
                continue;
            if (SkillManager.Instance.GetSkillTemplate(template.UseSkillId) == null)
                continue;

            var name = LocalizationManager.Instance.Get("items", "name", template.Id, template.Name ?? "");
            candidates.Add(new GliderCandidate(template.Id, name, template.Level, template.LevelRequirement, template.FixedGrade, template.Price));
        }

        var ranked = BotGliderRules.RankGliders(candidates);

        // Two threads may both get here, the first one's list is kept and logged
        if (Interlocked.CompareExchange(ref s_gliders, ranked, null) != null)
            return s_gliders;

        if (ranked.Count == 0)
        {
            Logger.Warn("Bot gliders: the game data has no glider item with a skill, bots will not glide");
        }
        else
        {
            var first = ranked[0];
            var skillId = ItemManager.Instance.GetTemplate(first.Id)?.UseSkillId ?? 0;
            Logger.Info($"Bot gliders: {ranked.Count} glider items, the plainest is item {first.Id} \"{first.Name}\" " +
                        $"(level {first.LevelRequirement}, opens with skill {skillId})");
        }

        return ranked;
    }

    #endregion

    #region Decisions, on the decision tick

    /// <summary>
    /// Called on every decision tick while the bot is alive. Looks after the glider item, decides when to jump,
    /// opens the glider once the bot is in the air and closes it after the landing.
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time</param>
    /// <param name="mayGlide">False when the bot is busy with something it would not jump away from: a fight, a duel, gathering, resting</param>
    public void Update(Character character, DateTime now, bool mayGlide)
    {
        try
        {
            BotGlidePhase phase;
            int flight;
            DateTime startedAt;
            bool openTried;
            bool closePending;
            DateTime cooldownUntil;
            lock (_sync)
            {
                phase = _phase;
                flight = _flight;
                startedAt = _startedAt;
                openTried = _openTried;
                closePending = _closePending && _phase is BotGlidePhase.None or BotGlidePhase.Fall;
                if (closePending)
                    _closePending = false;
                cooldownUntil = _cooldownUntil;
            }

            if (closePending)
                CloseGlider(character);

            switch (phase)
            {
                case BotGlidePhase.Jump:
                    UpdateJump(character, now, flight, startedAt, openTried);
                    return;
                case BotGlidePhase.Glide:
                    // A stun, a sleep or a snare breaks the gliding buff, and the bot drops like anyone else
                    if (!HasGlidingBuff(character))
                    {
                        if (ChangePhase(flight, BotGlidePhase.Glide, BotGlidePhase.Fall))
                            Interlocked.Increment(ref s_cutShort);
                    }

                    return;
                case BotGlidePhase.Fall:
                    return;
            }

            if (!Config.Gliders)
                return;

            if (now >= _nextGearCheck)
            {
                _nextGearCheck = now + s_gearInterval;
                GiveGlider(character);
            }

            if (!mayGlide || now < _nextCheck || now < cooldownUntil)
                return;
            _nextCheck = now + s_checkInterval;

            if (Config.GlideOnlyNearPlayers && !bot.NearPlayer)
                return;
            if (character.Level < Config.GliderMinLevel || character.SkillTask != null || character.IsUnderWater)
                return;
            if (character.DisabledSetPosition || character.Transform.Parent != null)
                return;

            var backpack = character.Inventory?.Equipment?.GetItemBySlot((int)EquipmentItemSlot.Backpack);
            var hasGlider = backpack != null && BotGliderRules.IsGlider(backpack.Template) && backpack.Template.UseSkillId != 0;
            var carryingPack = backpack != null && !BotGliderRules.IsGlider(backpack.Template);
            if (!hasGlider && !carryingPack)
                return;

            var position = character.Transform.World.Position;
            var remaining = bot.Mover.RemainingDistance(character);
            if (remaining > 0f)
            {
                // On its way somewhere: straight at the goal when the mover told us where that is, else the way it faces
                JVector goal;
                bool goalKnown;
                lock (_sync)
                {
                    goal = _goal;
                    goalKnown = now - _goalAt <= s_goalFresh;
                }

                var heading = goalKnown && MathUtil.CalculateDistance(position, goal) > 1f
                    ? MathF.Atan2(goal.Y - position.Y, goal.X - position.X) * 180f / MathF.PI
                    : FacingHeading(character);
                TryLaunch(character, now, heading, remaining, Config.GlideMinDrop, Config.GlideMinDistance, hasGlider, carryingPack, false);
                return;
            }

            if (now < _nextFunRoll)
                return;
            _nextFunRoll = now + TimeSpan.FromSeconds(Math.Max(1, Config.FunGlideCheckSeconds));
            if (!BotGliderRules.WantsFunGlide(Random.Shared.NextDouble() * 100d, Config.FunGlideChancePercent, bot.NearPlayer, bot.Mover.IsIdle))
                return;

            // Standing around: is any side of this place a drop worth jumping off?
            var floor = FloorLookup(character.Transform.ZoneId, position.Z);
            var bestHeading = 0f;
            var bestDrop = float.MinValue;
            var offset = Random.Shared.Next(0, 45);
            for (var direction = 0; direction < 8; direction++)
            {
                var heading = offset + direction * 45f;
                var (near, far) = Probe(position, heading, FarProbe, floor);
                if (!BotGliderRules.ShouldGlide(near, far, FunGlideAim, hasGlider, character.IsInBattle, character.IsRiding,
                        carryingPack, MinLaunchHeight, Config.FunGlideMinDrop, 0f))
                    continue;

                if (far > bestDrop)
                {
                    bestDrop = far;
                    bestHeading = heading;
                }
            }

            if (bestDrop > float.MinValue)
                TryLaunch(character, now, bestHeading, FunGlideAim, Config.FunGlideMinDrop, 0f, hasGlider, carryingPack, true);
        }
        catch (Exception e)
        {
            Abort();
            _nextCheck = now + s_retryAfterFailure;
            LogError(e, $"Bot {bot.Name} had trouble with its glider");
        }
    }

    /// <summary>
    /// Checks one direction and, when it is good for a glide, has the bot jump
    /// </summary>
    private bool TryLaunch(Character character, DateTime now, float heading, float distanceToGoal, float minDrop,
        float minDistance, bool hasGlider, bool carryingPack, bool fun)
    {
        var position = character.Transform.World.Position;
        var floor = FloorLookup(character.Transform.ZoneId, position.Z);
        var (near, far) = Probe(position, heading, MathF.Min(FarProbe, MathF.Max(NearProbe, distanceToGoal)), floor);
        if (!BotGliderRules.ShouldGlide(near, far, distanceToGoal, hasGlider, character.IsInBattle, character.IsRiding,
                carryingPack, MinLaunchHeight, minDrop, minDistance))
            return false;

        // The place looks right. Fly it ahead of time: it must carry far enough and end on dry ground.
        var speed = MathF.Max(1f, Config.GlideSpeed);
        var start = new JVector(position.X, position.Y, position.Z + JumpHeight);
        var forecast = BotGliderRules.Forecast(start, heading, floor, Config.GlideRatio, speed, 0.4f, Math.Max(5, Config.GlideMaxSeconds));
        if (!forecast.Landed || forecast.Length < MinFlightLength || character.ParentWorld?.IsWater(forecast.Landing) == true)
        {
            Interlocked.Increment(ref s_refusals);
            return false;
        }

        var headingRad = heading * MathF.PI / 180f;
        lock (_sync)
        {
            if (_phase != BotGlidePhase.None)
                return false;

            _flight++;
            _phase = BotGlidePhase.Jump;
            _heading = heading;
            _vertical = JumpSpeed;
            _launchSpeed = Config.RunSpeed * character.MoveSpeedMul;
            _last = position;
            _startedAt = now;
            _openTried = false;
            _closePending = false;
            _fun = fun;
            _funGoal = new JVector(position.X + MathF.Cos(headingRad) * FunGlideAim, position.Y + MathF.Sin(headingRad) * FunGlideAim, position.Z);
        }

        Interlocked.Increment(ref s_launches);
        if (fun)
            Interlocked.Increment(ref s_funLaunches);
        return true;
    }

    /// <summary>
    /// In the air after the jump: opens the glider at the top of the jump and waits for the gliding buff
    /// </summary>
    private void UpdateJump(Character character, DateTime now, int flight, DateTime startedAt, bool openTried)
    {
        if (!openTried)
        {
            if (now - startedAt < s_openDelay)
                return;

            lock (_sync)
            {
                if (_flight != flight || _phase != BotGlidePhase.Jump)
                    return;
                _openTried = true;
            }

            var result = OpenGlider(character, out var itemId, out var skillId);
            if (result != SkillResult.Success)
            {
                ChangePhase(flight, BotGlidePhase.Jump, BotGlidePhase.Fall);
                _nextCheck = now + s_retryAfterFailure;
                if (Interlocked.Increment(ref s_openFailures) <= 10)
                    Logger.Warn($"Bot {bot.Name} could not open its glider, item {itemId}, skill {skillId}: {result}");
                return;
            }
        }

        if (HasGlidingBuff(character))
        {
            if (ChangePhase(flight, BotGlidePhase.Jump, BotGlidePhase.Glide) && Interlocked.Increment(ref s_opened) == 1)
                Logger.Info($"Bot gliders: {bot.Name} opened the first glider, the gliding buff is on");
            return;
        }

        if (now - startedAt >= s_openTimeout)
        {
            // The skill ran and no gliding buff came of it. The mover lets the bot drop by itself after the same time.
            _nextCheck = now + s_retryAfterFailure;
            if (Interlocked.Increment(ref s_openFailures) <= 10)
                Logger.Warn($"Bot {bot.Name} used its glider and got no gliding buff");
        }
    }

    /// <summary>
    /// Uses the worn glider's skill the way a client does when the jump key is pressed in the air
    /// </summary>
    private static SkillResult OpenGlider(Character character, out uint itemTemplateId, out uint skillId)
    {
        itemTemplateId = 0;
        skillId = 0;
        var item = WornGlider(character);
        if (item == null)
            return SkillResult.Failure;

        itemTemplateId = item.TemplateId;
        skillId = item.Template.UseSkillId;
        var skillTemplate = SkillManager.Instance.GetSkillTemplate(skillId);
        if (skillTemplate == null)
            return SkillResult.Failure;

        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id };
        var skill = new Skill(skillTemplate, character);
        return skill.Use(character, caster, new SkillCastUnitTarget(character.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
    }

    /// <summary>
    /// Takes the gliding buff off after a landing, as a client does: with the packet that cancels a buff
    /// </summary>
    private void CloseGlider(Character character)
    {
        foreach (var buff in GlidingBuffs(character))
        {
            if (buff.Template.Kind != BuffKind.Good)
                continue;

            var objId = character.ObjId;
            var index = buff.Index;
            // Field order of CSRemoveBuffPacket
            bot.Send<CSRemoveBuffPacket>(stream =>
            {
                stream.WriteBc(objId);
                stream.Write(index);
                stream.Write((byte)0);
            });
        }

        // Whatever the packet did not take off
        foreach (var buff in GlidingBuffs(character))
        {
            if (buff.Template.Kind == BuffKind.Good)
                buff.Exit();
        }
    }

    private static bool HasGlidingBuff(Character character)
    {
        return character.Buffs.HasEffectsMatchingCondition(buff => buff.Template is { Gliding: true });
    }

    private static List<Buff> GlidingBuffs(Character character)
    {
        var good = new List<Buff>();
        var bad = new List<Buff>();
        var hidden = new List<Buff>();
        character.Buffs.GetAllBuffs(good, bad, hidden, true);
        return good.Where(buff => buff.Template is { Gliding: true }).ToList();
    }

    /// <summary>
    /// How far the ground is below a point's height at the near probe and at a far one, NaN where the floor is not known
    /// </summary>
    private static (float Near, float Far) Probe(JVector position, float heading, float farDistance, Func<float, float, float> floor)
    {
        var headingRad = heading * MathF.PI / 180f;
        var cos = MathF.Cos(headingRad);
        var sin = MathF.Sin(headingRad);
        var near = position.Z - floor(position.X + cos * NearProbe, position.Y + sin * NearProbe);
        if (float.IsNaN(near) || near < MinLaunchHeight)
            return (near, float.NaN);

        var far = position.Z - floor(position.X + cos * farDistance, position.Y + sin * farDistance);
        return (near, far);
    }

    /// <summary>
    /// The direction a character faces, as a direction of travel. A unit with yaw 0 faces +Y.
    /// </summary>
    private static float FacingHeading(Character character)
    {
        return character.Transform.World.Rotation.Z * 180f / MathF.PI + 90f;
    }

    private static Func<float, float, float> FloorLookup(uint zoneId, float referenceZ)
    {
        // The floor lookup answers 0 where it knows nothing
        return (x, y) =>
        {
            var height = WorldManager.Instance.GetHeight(zoneId, x, y, referenceZ);
            return height == 0f ? float.NaN : height;
        };
    }

    #endregion

    #region Flying, on the movement tick

    /// <summary>
    /// Works out the next position of a bot that is in the air. Called by the mover on every movement tick, before
    /// anything else it does; when this returns true the mover sends the step and does nothing more that tick.
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="deltaSeconds">Time since the previous movement tick</param>
    /// <param name="goal">Where the mover is taking the bot. The glide steers towards it.</param>
    /// <param name="step">The movement to send</param>
    /// <returns>False when the bot is on the ground and the mover should walk it as usual</returns>
    public bool TryStep(Character character, float deltaSeconds, JVector goal, out GlideStep step)
    {
        step = default;
        BotGlidePhase phase;
        int flight;
        float heading;
        float vertical;
        float launchSpeed;
        JVector last;
        JVector target;
        DateTime startedAt;
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            _goal = goal;
            _goalAt = now;
            phase = _phase;
            if (phase == BotGlidePhase.None)
                return false;

            flight = _flight;
            heading = _heading;
            vertical = _vertical;
            launchSpeed = _launchSpeed;
            last = _last;
            startedAt = _startedAt;
            target = _fun ? _funGoal : goal;
        }

        try
        {
            if (character == null)
            {
                Abort();
                return false;
            }

            var position = character.Transform.World.Position;
            if (character.DisabledSetPosition || character.Transform.Parent != null || character.IsRiding
                || MathUtil.CalculateDistance(position, last, true) > MovedAwayRange)
            {
                // Teleported, summoned or put on something: the flight is over wherever the bot is now
                Abort();
                Interlocked.Increment(ref s_cutShort);
                return false;
            }

            var startPhase = phase;
            var inBattle = character.IsInBattle;
            var tick = MathF.Max(0.01f, MathF.Min(deltaSeconds, 0.5f));
            var floor = FloorLookup(character.Transform.ZoneId, position.Z);

            if (character.IsDead)
                phase = BotGlidePhase.Fall;
            else if (phase == BotGlidePhase.Jump && now - startedAt > s_openTimeout)
                phase = BotGlidePhase.Fall;
            else if (phase == BotGlidePhase.Glide && (now - startedAt).TotalSeconds > Math.Max(5, Config.GlideMaxSeconds))
                phase = BotGlidePhase.Fall;

            float x, y, z;
            bool landed;
            var forward = 0f;
            switch (phase)
            {
                case BotGlidePhase.Jump:
                    {
                        var jump = BotGliderRules.Fall(position, heading, launchSpeed, vertical, floor, tick);
                        (x, y, z, vertical, landed) = (jump.X, jump.Y, jump.Z, jump.VerticalSpeed, jump.Landed);
                        forward = launchSpeed;
                        break;
                    }
                case BotGlidePhase.Glide:
                    {
                        var dx = target.X - position.X;
                        var dy = target.Y - position.Y;
                        var distance = MathF.Sqrt(dx * dx + dy * dy);
                        var wanted = distance > 0.5f ? MathF.Atan2(dy, dx) * 180f / MathF.PI : heading;
                        var dive = BotGliderRules.ShouldDive(distance, BotGliderRules.HeadingDifference(heading, wanted), inBattle, DiveRange);
                        if (!dive)
                            heading = BotGliderRules.Turn(heading, wanted, TurnRate * tick);

                        var speed = MathF.Max(1f, Config.GlideSpeed) * (dive ? DiveSpeedShare : 1f);
                        var glide = BotGliderRules.Advance(position, heading, floor, dive ? DiveRatio : Config.GlideRatio, speed, tick);
                        (x, y, z, landed) = (glide.X, glide.Y, glide.Z, glide.Landed);
                        vertical = -glide.SinkSpeed;
                        forward = glide.Blocked ? 0f : speed;
                        break;
                    }
                default:
                    {
                        if (startPhase != BotGlidePhase.Fall)
                            vertical = MathF.Min(vertical, 0f);
                        var fall = BotGliderRules.Fall(position, heading, 0f, vertical, floor, tick);
                        (x, y, z, vertical, landed) = (fall.X, fall.Y, fall.Z, fall.VerticalSpeed, fall.Landed);
                        break;
                    }
            }

            if (!BotMover.InsideWorld(character, x, y))
            {
                // No flying past the edge of the map
                Abort();
                BotMover.CountEdgeStop();
                return false;
            }

            lock (_sync)
            {
                if (_flight != flight)
                    return false;

                // The decision tick may have opened the glider meanwhile, its word counts
                if (_phase == startPhase)
                    _phase = landed ? BotGlidePhase.None : phase;
                else if (landed)
                    _phase = BotGlidePhase.None;

                _heading = heading;
                _vertical = vertical;
                _last = new JVector(x, y, z);
                if (landed)
                {
                    _closePending = true;
                    _cooldownUntil = now + TimeSpan.FromSeconds(Math.Max(0, Config.GlideCooldownSeconds));
                }
                else if (phase == BotGlidePhase.Fall && startPhase == BotGlidePhase.Glide)
                {
                    // The glide ran out of time: the glider closes on the next decision tick
                    _closePending = true;
                }
            }

            if (landed)
                Interlocked.Increment(ref startPhase == BotGlidePhase.Jump ? ref s_hops : ref s_landings);

            step = BuildStep(x, y, z, heading, forward, vertical, phase, landed, inBattle);
            return true;
        }
        catch (Exception e)
        {
            Abort();
            LogError(e, $"Bot {bot.Name} had trouble flying its glider");
            return false;
        }
    }

    /// <summary>
    /// Fills in what a client reports for a character in the air.
    /// The flags are what the packet definition offers, see the notes on each line.
    /// </summary>
    private static GlideStep BuildStep(float x, float y, float z, float heading, float forward, float vertical,
        BotGlidePhase phase, bool landed, bool inBattle)
    {
        var combat = inBattle ? MoveTypeFlags.InCombat : MoveTypeFlags.None;
        var stance = inBattle ? GameStanceType.Combat : GameStanceType.Relaxed;
        var alertness = inBattle ? MoveTypeAlertness.Combat : MoveTypeAlertness.Idle;

        if (landed)
        {
            // Back on the ground: the same packet the mover sends for a stop. No fall velocity is reported
            // (actor flag 0x80), so the server works out no fall damage.
            return new GlideStep(x, y, z, heading, 0, 0, 0, MoveTypeFlags.Stopping | combat, MoveTypeActorFlags.StandingOnSolid,
                stance, alertness, 0, phase, true);
        }

        var (velX, velY, velZ) = BotGliderRules.PacketVelocity(heading, forward, vertical);
        return phase switch
        {
            // Jumping is moving and stopping at once in the movement flags, and has its own actor flag
            BotGlidePhase.Jump => new GlideStep(x, y, z, heading, velX, velY, velZ, MoveTypeFlags.Jumping | combat,
                MoveTypeActorFlags.Jumping, stance, alertness, 127, phase, false),

            // Gliding: moving, not standing on anything, forward input held, sinking
            BotGlidePhase.Glide => new GlideStep(x, y, z, heading, velX, velY, velZ, MoveTypeFlags.Moving | combat,
                MoveTypeActorFlags.None, stance, alertness, forward > 0f ? (sbyte)127 : (sbyte)0, phase, false),

            // Falling: moving, not standing on anything, no input
            _ => new GlideStep(x, y, z, heading, velX, velY, velZ, MoveTypeFlags.Moving | combat,
                MoveTypeActorFlags.None, stance, alertness, 0, phase, false)
        };
    }

    /// <summary>
    /// The movement a client would send for a step, ready for the body of the movement packet
    /// </summary>
    public static UnitMoveType ToMoveType(GlideStep step)
    {
        var moveType = (UnitMoveType)MoveType.GetType(MoveTypeEnum.Unit);
        moveType.X = step.X;
        moveType.Y = step.Y;
        moveType.Z = step.Z;
        moveType.VelX = step.VelX;
        moveType.VelY = step.VelY;
        moveType.VelZ = step.VelZ;
        moveType.RotationZ = MathUtil.ConvertDegreeToSByteDirection(BotSteering.HeadingToYawDeg(step.HeadingDeg));
        moveType.DeltaMovement = new sbyte[3];
        moveType.DeltaMovement[1] = step.Forward;
        moveType.Flags = step.Flags;
        moveType.ActorFlags = (byte)step.ActorFlags;
        moveType.Stance = step.Stance;
        moveType.Alertness = step.Alertness;
        moveType.Time = (uint)(DateTime.UtcNow - DateTime.UtcNow.Date).TotalMilliseconds;
        return moveType;
    }

    #endregion

    /// <summary>
    /// Ends a flight where the bot is. The glider is closed on the next decision tick.
    /// </summary>
    private void Abort()
    {
        lock (_sync)
        {
            if (_phase == BotGlidePhase.None)
                return;

            _phase = BotGlidePhase.None;
            _flight++;
            _closePending = true;
            _cooldownUntil = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(0, Config.GlideCooldownSeconds));
        }
    }

    private bool ChangePhase(int flight, BotGlidePhase from, BotGlidePhase to)
    {
        lock (_sync)
        {
            if (_flight != flight || _phase != from)
                return false;

            _phase = to;
            if (to == BotGlidePhase.Fall)
                _closePending = true;
            return true;
        }
    }

    /// <summary>
    /// Logs a failure, but not more than one a minute for all bots together
    /// </summary>
    private static void LogError(Exception e, string message)
    {
        var now = DateTime.UtcNow.Ticks;
        var next = Interlocked.Read(ref s_nextErrorLogTicks);
        if (now < next || Interlocked.CompareExchange(ref s_nextErrorLogTicks, now + TimeSpan.TicksPerMinute, next) != next)
            return;

        Logger.Warn(e, message);
    }
}
