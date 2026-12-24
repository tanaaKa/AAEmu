using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What a bot with a ranged kit does about an enemy that is too close
/// </summary>
public enum BotKiteMove
{
    /// <summary>Stay where it is</summary>
    Hold,

    /// <summary>Put some distance between itself and the enemy</summary>
    StepBack
}

/// <summary>
/// When a bot gives up on a fight
/// </summary>
/// <param name="HealthPercent">Health below which a bot that is losing runs</param>
/// <param name="MaxAttackers">More attackers than this make a hurt bot run</param>
/// <param name="LevelGap">An enemy this many levels above the bot makes it run earlier</param>
public readonly record struct BotFleeLimits(int HealthPercent, int MaxAttackers, int LevelGap);

/// <summary>
/// Has a bot run from a fight it is losing instead of dying in it, and has bots with ranged skills keep their distance.
/// The rules are static functions without game objects; the instance keeps track of who is attacking the bot and
/// walks it away with the mover.
/// </summary>
public class BotFlee(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How far around itself a bot looks for what is attacking it, in meters</summary>
    public const float ThreatRadius = 30f;

    /// <summary>A bot that fights a much stronger enemy runs this many health percent earlier</summary>
    public const int LevelGapBonusPercent = 15;

    /// <summary>A bot without mana for its skills runs once it has less mana than this percentage and is hurt</summary>
    public const int EmptyManaPercent = 5;

    /// <summary>How much being on the way home counts against being straight away from the danger</summary>
    public const float HomeBias = 0.5f;

    /// <summary>A place to run to has to lead away from the danger at least this much, as the cosine of the angle</summary>
    public const float MinAwayCosine = 0.2f;

    /// <summary>A ranged bot steps back once the enemy is closer than this part of its preferred range</summary>
    public const float KiteTooCloseFraction = 0.5f;

    /// <summary>Furthest a ranged bot stands from what it fights, in meters. Further away the mob resets.</summary>
    public const float MaxKiteRange = 20f;

    /// <summary>Mobs that have not noticed the bot are kept this far away from, in meters</summary>
    public const float DangerRadius = 12f;

    /// <summary>How far from what it fights a healer in a party stands, in meters</summary>
    private const float HealerRange = 16f;

    /// <summary>A hurt bot this close to its healer has no need to go anywhere, in meters</summary>
    private const float NearHealer = 8f;

    /// <summary>Further than this is too far to walk to a healer in a fight, in meters</summary>
    private const float FarHealer = 45f;

    /// <summary>An attack with a cooldown up to this can be cast again and again, in milliseconds</summary>
    private const int FillerCooldownMs = 2000;

    /// <summary>With this much health a bot that went to its healer fights again</summary>
    private const int PatchedUpPercent = 55;

    /// <summary>Enough to walk all the way back to where a bot stands in a party</summary>
    private static readonly TimeSpan s_stepOutTime = TimeSpan.FromSeconds(4);

    /// <summary>Longest time a bot waits next to its healer</summary>
    private static readonly TimeSpan s_patchUpTime = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_scanInterval = TimeSpan.FromSeconds(1);

    /// <summary>A bot that had to give up running does not try again for this long, it fights instead</summary>
    private static readonly TimeSpan s_giveUpPause = TimeSpan.FromSeconds(30);

    /// <summary>A bot that found nowhere to run looks again after this long</summary>
    private static readonly TimeSpan s_noPointPause = TimeSpan.FromSeconds(5);

    /// <summary>Longest time one step back may take</summary>
    private static readonly TimeSpan s_kiteStepTime = TimeSpan.FromSeconds(3);

    private static int s_checks;
    private static int s_started;
    private static int s_escaped;
    private static int s_gaveUp;
    private static int s_noPoint;
    private static int s_kites;
    private static int s_rangedKits;
    private static int s_fallbacks;
    private static int s_firstLogged;
    private static long s_lastErrorTicks;

    private readonly List<JVector> _threats = [];
    private bool _fleeing;
    private DateTime _fleeUntil;
    private DateTime _noFleeUntil;
    private DateTime _nextCheck;
    private DateTime _nextScan;
    private int _attackers;
    private JVector? _home;
    private DateTime _kiteUntil;
    private DateTime _nextKiteAt;
    private int _kitSkillCount = -1;
    private float _preferredRange;
    private bool _toHealer;
    private DateTime _patchUpUntil;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Why bots do or do not run, in numbers, for the bot list</summary>
    public static string Diagnostics =>
        $"{s_checks} checks, {s_started} flights, {s_escaped} got away, {s_gaveUp} gave up, {s_noPoint} with nowhere to run, " +
        $"{s_fallbacks} times back to the healer, {s_kites} steps back, {s_rangedKits} ranged kits";

    /// <summary>True while the bot is running from a fight. The brain leaves it alone and lets it sprint.</summary>
    public bool IsFleeing => _fleeing;

    /// <summary>True while a hurt bot is with its healer or on the way there. It still heals itself and drinks potions.</summary>
    public bool IsFallingBack => _fleeing && _toHealer;

    /// <summary>How many units were attacking the bot when it last looked</summary>
    public int Attackers => _attackers;

    /// <summary>
    /// Whether a bot gives up on the fight it is in. It runs when it is low on health while what it fights is in
    /// better shape, when too many are on it, or when it has no mana left to turn the fight around.
    /// </summary>
    /// <param name="healthPercent">The bot's health, 0 to 100</param>
    /// <param name="manaPercent">The bot's mana, 0 to 100</param>
    /// <param name="attackerCount">How many units are attacking the bot</param>
    /// <param name="targetHealthPercent">Health of what the bot fights, 100 when it has no target</param>
    /// <param name="levelGap">Levels the enemy is above the bot, negative when it is below</param>
    /// <param name="isDuel">The bot is in a duel, which is fought to the end</param>
    /// <param name="limits">The server's settings</param>
    public static bool ShouldFlee(int healthPercent, int manaPercent, int attackerCount, int targetHealthPercent, int levelGap,
        bool isDuel, BotFleeLimits limits)
    {
        if (isDuel || healthPercent <= 0 || attackerCount <= 0)
            return false;

        var threshold = limits.HealthPercent;
        if (limits.LevelGap > 0 && levelGap >= limits.LevelGap)
            threshold += LevelGapBonusPercent;
        if (threshold <= 0)
            return false;

        // Outnumbered: no point in waiting until it is nearly dead
        var hurt = Math.Min(95, threshold * 3);
        if (attackerCount > limits.MaxAttackers && healthPercent < hurt)
            return true;

        if (healthPercent < threshold)
        {
            // With several on it the health of one of them says little. Alone against one enemy the bot stays
            // when that enemy is closer to death than itself.
            return attackerCount > 1 || targetHealthPercent >= healthPercent;
        }

        // Nothing left to cast and the enemy is far from dead
        return manaPercent < EmptyManaPercent && healthPercent < threshold * 2 && targetHealthPercent > 50;
    }

    /// <summary>
    /// Picks where to run to: a place on a ring around the bot, away from the middle of what threatens it and
    /// rather in the direction it came from, that it can walk to without a climb or a drop.
    /// </summary>
    /// <param name="position">Where the bot stands</param>
    /// <param name="threats">Where its attackers stand</param>
    /// <param name="home">Where the bot came from, such as its hunting ground, if it has one</param>
    /// <param name="distance">How far to run, in meters</param>
    /// <param name="floorAt">Height of the ground at an x and y, null where nobody can stand</param>
    /// <param name="maxClimb">Largest height difference to the bot's own height that is still walkable, in meters</param>
    /// <param name="samples">How many directions to look at</param>
    /// <param name="dangers">Mobs that have not noticed the bot, no way leads close to one</param>
    /// <returns>The place to run to, or null when every direction is blocked</returns>
    public static JVector? PickFleePoint(JVector position, IReadOnlyList<JVector> threats, JVector? home, float distance,
        Func<float, float, float?> floorAt, float maxClimb, int samples = 16, IReadOnlyList<JVector> dangers = null)
    {
        if (distance <= 0f || samples <= 0 || floorAt == null)
            return null;

        var awayX = 0f;
        var awayY = 0f;
        if (threats is { Count: > 0 })
        {
            var centerX = 0f;
            var centerY = 0f;
            foreach (var threat in threats)
            {
                centerX += threat.X;
                centerY += threat.Y;
            }

            Normalize(position.X - centerX / threats.Count, position.Y - centerY / threats.Count, 0.01f, out awayX, out awayY);
        }

        var homeX = 0f;
        var homeY = 0f;
        if (home.HasValue)
            Normalize(home.Value.X - position.X, home.Value.Y - position.Y, 5f, out homeX, out homeY);

        var hasAway = awayX != 0f || awayY != 0f;
        JVector? best = null;
        var bestScore = float.MinValue;

        for (var i = 0; i < samples; i++)
        {
            var angle = i * MathF.Tau / samples;
            var dirX = MathF.Cos(angle);
            var dirY = MathF.Sin(angle);

            var away = dirX * awayX + dirY * awayY;
            if (hasAway && away < MinAwayCosine)
                continue;

            var score = away + HomeBias * (dirX * homeX + dirY * homeY);
            if (score <= bestScore)
                continue;

            // Half way is looked at too, a ledge or a pit in between is as bad as one at the end
            var half = floorAt(position.X + dirX * distance * 0.5f, position.Y + dirY * distance * 0.5f);
            if (!half.HasValue || MathF.Abs(half.Value - position.Z) > maxClimb)
                continue;

            var x = position.X + dirX * distance;
            var y = position.Y + dirY * distance;
            if (BotBuildRules.LeadsToDanger(position, new JVector(x, y, position.Z), dangers, DangerRadius))
                continue;

            var floor = floorAt(x, y);
            if (!floor.HasValue || MathF.Abs(floor.Value - position.Z) > maxClimb)
                continue;

            best = new JVector(x, y, floor.Value);
            bestScore = score;
        }

        return best;
    }

    /// <summary>
    /// The distance a bot likes to fight from, going by how far its attack skills reach
    /// </summary>
    /// <param name="attackSkillRanges">Maximum range of each skill the bot casts on an enemy, in meters</param>
    /// <param name="rangedFrom">A skill that reaches at least this far counts as ranged</param>
    /// <param name="keepsCasting">One of the ranged skills has next to no cooldown, without it the bot would only stand around between casts</param>
    /// <returns>0 for a kit that fights in melee</returns>
    public static float PreferredRange(IReadOnlyCollection<float> attackSkillRanges, float rangedFrom, bool keepsCasting = true)
    {
        if (attackSkillRanges == null || attackSkillRanges.Count == 0 || rangedFrom <= 0f || !keepsCasting)
            return 0f;

        var ranged = 0;
        var shortest = float.MaxValue;
        foreach (var range in attackSkillRanges)
        {
            if (range < rangedFrom)
                continue;

            ranged++;
            shortest = MathF.Min(shortest, range);
        }

        // One ranged opener does not make a melee class an archer
        if (ranged < 2 || ranged * 2 < attackSkillRanges.Count)
            return 0f;

        // A little inside the shortest of them, so all of them reach
        return MathF.Min(MaxKiteRange, shortest * 0.8f);
    }

    /// <summary>
    /// Whether a bot that fights from a distance backs off from an enemy
    /// </summary>
    /// <param name="distance">Distance to the enemy, in meters</param>
    /// <param name="preferredRange">The distance the bot likes to fight from, 0 for a melee kit</param>
    public static BotKiteMove KiteStep(float distance, float preferredRange)
    {
        if (preferredRange <= 0f)
            return BotKiteMove.Hold;

        return distance < preferredRange * KiteTooCloseFraction ? BotKiteMove.StepBack : BotKiteMove.Hold;
    }

    /// <summary>
    /// Forgets the flight and the kit, for when the bot dies or leaves the world
    /// </summary>
    public void Reset()
    {
        _fleeing = false;
        _toHealer = false;
        _attackers = 0;
        _home = null;
        _noFleeUntil = default;
        _kiteUntil = default;
        _preferredRange = 0f;
        ForgetKit();
    }

    /// <summary>The bot knows other skills now</summary>
    public void ForgetKit() => _kitSkillCount = -1;

    /// <summary>
    /// Checks whether the bot should run and keeps it running until it is safe. Called every tick.
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time</param>
    /// <param name="target">What the bot is fighting, if anything</param>
    /// <param name="home">Where the bot came from, it rather runs that way</param>
    /// <param name="isInside">In a dungeon nobody runs away, but a hurt bot still goes to its healer</param>
    /// <returns>True while the bot is fleeing: the brain drops its target and starts nothing else</returns>
    public bool TryFlee(Character character, DateTime now, Unit target = null, JVector? home = null, bool isInside = false)
    {
        try
        {
            if (!Config.Flee || character.IsDead || character.IsInDuel)
            {
                _fleeing = false;
                return false;
            }

            if (_fleeing)
                return _toHealer ? KeepFallingBack(character, now) : KeepFleeing(character, now);
            return StartFleeing(character, now, target, home, isInside);
        }
        catch (Exception e)
        {
            _fleeing = false;
            LogError(e, "flee");
            return false;
        }
    }

    /// <summary>
    /// How close the mover brings the bot to what it fights. A bot with ranged skills stays back.
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="attackRange">Reach of the bot's weapon, in meters</param>
    /// <param name="now">Current time</param>
    /// <param name="closeIn">The bot could not cast anything from where it stands</param>
    public float FightRange(Character character, float attackRange, DateTime now, bool closeIn)
    {
        var melee = BotSteering.ChaseRange(attackRange);
        try
        {
            // A healer has no business in the middle of the enemies
            if (bot.Party.IsTogether(now) && bot.Party.Role(character) == BotRole.Healer)
                return MathF.Max(melee, HealerRange);
            if (!Config.StandBack || closeIn)
                return melee;

            RefreshKit(character);
            return MathF.Max(melee, _preferredRange);
        }
        catch (Exception e)
        {
            LogError(e, "fight range");
            return melee;
        }
    }

    /// <summary>
    /// Has a bot with ranged skills step back from an NPC that got next to it. Called every tick of a fight.
    /// </summary>
    /// <returns>True while the bot is stepping back: the brain must not send it after the target this tick, it may still cast</returns>
    public bool TryKite(Character character, Unit target, DateTime now)
    {
        try
        {
            // In a party the tank has the enemy. Whoever was pulled in or ran too far only has to walk out again.
            var stepsOut = Config.StandBack && target.CurrentTarget?.ObjId != character.ObjId && bot.Party.IsTogether(now);
            if ((!Config.Kite && !stepsOut) || target is not Npc || character.IsInDuel)
                return false;

            if (now < _kiteUntil)
            {
                if (bot.Mover.Mode == BotMoveMode.Goto)
                    return true;

                // Arrived
                _kiteUntil = default;
                return false;
            }

            if (now < _nextKiteAt)
                return false;

            RefreshKit(character);
            var distance = character.GetDistanceTo(target);
            var wanted = stepsOut && bot.Party.Role(character) == BotRole.Healer ? HealerRange : _preferredRange;
            if (KiteStep(distance, wanted) != BotKiteMove.StepBack)
                return false;

            // Only from something that is after the bot, and not from one that is nearly dead
            if (!stepsOut && (target.CurrentTarget?.ObjId != character.ObjId || target.Hpp < 20))
                return false;

            _nextKiteAt = now + TimeSpan.FromSeconds(Math.Max(1, Config.KiteIntervalSeconds));

            var position = character.Transform.World.Position;
            var point = PickFleePoint(position, [target.Transform.World.Position], null,
                MathF.Max(4f, wanted - distance), FloorLookup(character), Config.FleeMaxClimb, dangers: IdleMobs(character, ThreatRadius));
            if (!point.HasValue)
                return false;

            bot.Mover.StopChase();
            bot.Mover.Goto(point.Value);
            _kiteUntil = now + (stepsOut ? s_stepOutTime : s_kiteStepTime);
            Interlocked.Increment(ref s_kites);
            return true;
        }
        catch (Exception e)
        {
            LogError(e, "kite");
            return false;
        }
    }

    /// <summary>
    /// Counts what is attacking the bot right now: NPCs that have it as their target or on their aggro table,
    /// and players who hit it a moment ago
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="positions">Filled with where the attackers stand, may be null</param>
    /// <param name="worst">The attacker with the highest level</param>
    public static int CountAttackers(Character character, List<JVector> positions, out Unit worst)
    {
        worst = null;
        positions?.Clear();
        var count = 0;

        foreach (var npc in WorldManager.GetAround<Npc>(character, ThreatRadius))
        {
            if (npc == null || npc.IsDead || npc.ObjId == 0)
                continue;

            var onBot = npc.CurrentTarget?.ObjId == character.ObjId
                        || (npc.IsInBattle && npc.AggroTable.ContainsKey(character.ObjId));
            if (!onBot || !character.CanAttack(npc))
                continue;

            count++;
            positions?.Add(npc.Transform.World.Position);
            if (worst == null || npc.Level > worst.Level)
                worst = npc;
        }

        // A player counts for as long as the server remembers the hit, see Character.IsActivelyHostile
        if (!character.IsInBattle)
            return count;

        foreach (var player in WorldManager.GetAround<Character>(character, ThreatRadius))
        {
            if (player == null || player.IsDead || player.ObjId == character.ObjId || !character.IsActivelyHostile(player))
                continue;

            count++;
            positions?.Add(player.Transform.World.Position);
            if (worst == null || player.Level > worst.Level)
                worst = player;
        }

        return count;
    }

    /// <summary>Where the mobs stand that would attack the bot if it came closer and have not noticed it yet</summary>
    public static List<JVector> IdleMobs(Character character, float radius)
    {
        var places = new List<JVector>();
        foreach (var npc in WorldManager.GetAround<Npc>(character, radius))
        {
            if (npc is { IsDead: false, IsInBattle: false, Template.Aggression: true } && npc.ObjId != 0
                && npc.GetRelationStateTo(character) == RelationState.Hostile)
                places.Add(npc.Transform.World.Position);
        }

        return places;
    }

    /// <summary>
    /// Sends a hurt bot to the healer of its party, on the side away from the enemies
    /// </summary>
    /// <returns>False when it stays where it is and fights on</returns>
    private bool StartFallingBack(Character character, DateTime now)
    {
        var healer = bot.Party.NearestHealer(character);
        if (!BotBuildRules.ShouldFallBack(bot.Party.Role(character), healer == null ? -1f : character.GetDistanceTo(healer), NearHealer, FarHealer))
            return false;

        var place = BotBuildRules.BehindHealer(healer.Transform.World.Position, _threats, 2f);
        if (BotBuildRules.LeadsToDanger(character.Transform.World.Position, place, IdleMobs(character, FarHealer + DangerRadius), DangerRadius))
            return false;

        bot.Mover.StopChase();
        bot.Mover.Goto(place);
        _fleeing = _toHealer = true;
        _fleeUntil = now + TimeSpan.FromSeconds(Math.Max(1, Config.FleeMaxSeconds));
        _patchUpUntil = default;
        _nextScan = now + s_scanInterval;
        Interlocked.Increment(ref s_fallbacks);
        return true;
    }

    private bool KeepFallingBack(Character character, DateTime now)
    {
        if (now >= _nextScan)
        {
            _nextScan = now + s_scanInterval;
            _attackers = CountAttackers(character, _threats, out _);
        }

        if (character.Hpp >= PatchedUpPercent || now >= _fleeUntil)
            return EndFallback(now);
        if (bot.Mover.Mode == BotMoveMode.Goto)
            return true;

        // There now. With an enemy still on it the bot fights next to its healer, otherwise it waits to be healed.
        if (_patchUpUntil == default)
            _patchUpUntil = now + s_patchUpTime;
        return _attackers > 0 || now >= _patchUpUntil ? EndFallback(now) : true;
    }

    private bool EndFallback(DateTime now)
    {
        _fleeing = _toHealer = false;
        _noFleeUntil = now + s_patchUpTime;
        if (bot.Mover.Mode == BotMoveMode.Goto)
            bot.Mover.Stop();
        return false;
    }

    private bool StartFleeing(Character character, DateTime now, Unit target, JVector? home, bool isInside)
    {
        if (now < _nextCheck || now < _noFleeUntil)
            return false;
        _nextCheck = now + s_checkInterval;

        if (target == null && !character.IsInBattle)
            return false;

        // A bot that is not hurt never runs, which saves looking around for most of them
        var health = character.Hpp;
        if (health >= 95)
            return false;

        Interlocked.Increment(ref s_checks);
        _attackers = CountAttackers(character, _threats, out var worst);
        if (_attackers == 0)
            return false;

        var enemy = target is { IsDead: false } ? target : worst;
        var mana = BotBrain.ManaPercent(character);
        var limits = new BotFleeLimits(Config.FleeHealthPercent, Config.FleeMaxAttackers, Config.FleeLevelGap);
        if (!ShouldFlee(health, mana, _attackers, enemy?.Hpp ?? 100, (enemy?.Level ?? character.Level) - character.Level, character.IsInDuel, limits))
            return false;

        // The others count on the bot and can help it, somewhere on its own it only finds more enemies
        if (bot.Party.IsTogether(now) && bot.Party.HasCompany(character, FarHealer))
        {
            if (health < PatchedUpPercent && StartFallingBack(character, now))
                return true;
            _noFleeUntil = now + s_noPointPause;
            return false;
        }

        if (isInside)
            return false;

        _home = home;
        if (!RunFrom(character))
        {
            Interlocked.Increment(ref s_noPoint);
            _noFleeUntil = now + s_noPointPause;
            return false;
        }

        _fleeing = true;
        _toHealer = false;
        _fleeUntil = now + TimeSpan.FromSeconds(Math.Max(1, Config.FleeMaxSeconds));
        _nextScan = now + s_scanInterval;
        Interlocked.Increment(ref s_started);
        if (Interlocked.Exchange(ref s_firstLogged, 1) == 0)
            Logger.Info($"Bot flee: {bot.Name} is the first bot to run from a fight, at {health}% health with {_attackers} on it");
        return true;
    }

    private bool KeepFleeing(Character character, DateTime now)
    {
        if (now >= _nextScan)
        {
            _nextScan = now + s_scanInterval;
            _attackers = CountAttackers(character, _threats, out _);
            if (_attackers == 0)
            {
                // Nothing is after the bot any more
                _fleeing = false;
                bot.Mover.Stop();
                Interlocked.Increment(ref s_escaped);
                bot.Social.Chatter.React(character, BotChatEvent.CloseCall, null, 40);
                return false;
            }
        }

        if (now >= _fleeUntil)
        {
            // Could not shake them off: better to go down fighting than with its back turned
            GiveUp(now);
            return false;
        }

        // End of this stretch and still followed
        if (bot.Mover.Mode != BotMoveMode.Goto && !RunFrom(character))
        {
            GiveUp(now);
            return false;
        }

        return true;
    }

    private void GiveUp(DateTime now)
    {
        _fleeing = false;
        _noFleeUntil = now + s_giveUpPause;
        Interlocked.Increment(ref s_gaveUp);
    }

    /// <summary>
    /// Sends the bot off, away from what was attacking it at the last look
    /// </summary>
    /// <returns>False when there is nowhere to go</returns>
    private bool RunFrom(Character character)
    {
        var point = PickFleePoint(character.Transform.World.Position, _threats, _home, Config.FleeDistance,
            FloorLookup(character), Config.FleeMaxClimb, dangers: IdleMobs(character, Config.FleeDistance + DangerRadius));
        if (!point.HasValue)
            return false;

        bot.Mover.StopChase();
        bot.Mover.Goto(point.Value);
        return true;
    }

    /// <summary>
    /// Works out how far the bot's attack skills reach. Done again whenever it learns a skill.
    /// </summary>
    private void RefreshKit(Character character)
    {
        var learned = character.Skills.Skills;
        if (learned.Count == _kitSkillCount)
            return;

        _kitSkillCount = learned.Count;
        var ranges = new List<float>();
        var keepsCasting = false;
        foreach (var skill in learned.Values.ToList())
        {
            var template = skill.Template;
            if (template == null || template.Id <= 4 || template.ToggleBuffId != 0)
                continue;
            if (template.TargetType != SkillTargetType.Hostile || template.TargetSelection != SkillTargetSelection.Target)
                continue;

            ranges.Add(template.MaxRange);
            keepsCasting |= template.MaxRange >= Config.KiteMinSkillRange && template.CooldownTime <= FillerCooldownMs;
        }

        var before = _preferredRange;
        _preferredRange = PreferredRange(ranges, Config.KiteMinSkillRange, keepsCasting);
        if (before <= 0f && _preferredRange > 0f)
            Interlocked.Increment(ref s_rangedKits);
    }

    /// <summary>
    /// Ground height around the bot. Where the server has no height data the ground is taken to be level.
    /// </summary>
    private static Func<float, float, float?> FloorLookup(Character character)
    {
        var zoneId = character.Transform.ZoneId;
        var z = character.Transform.World.Position.Z;
        return (x, y) =>
        {
            var height = WorldManager.Instance.GetHeight(zoneId, x, y, z);
            return height == 0f ? z : height;
        };
    }

    private static void Normalize(float x, float y, float minLength, out float unitX, out float unitY)
    {
        var length = MathF.Sqrt(x * x + y * y);
        if (length < minLength)
        {
            unitX = 0f;
            unitY = 0f;
            return;
        }

        unitX = x / length;
        unitY = y / length;
    }

    private void LogError(Exception e, string what)
    {
        var now = DateTime.UtcNow.Ticks;
        var last = Interlocked.Read(ref s_lastErrorTicks);
        if (now - last < TimeSpan.TicksPerMinute || Interlocked.CompareExchange(ref s_lastErrorTicks, now, last) != last)
            return;

        Logger.Error(e, $"Bot {bot.Name}: {what} failed");
    }
}
