using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>How far bots that go somewhere together have come</summary>
public enum BotOutingStage
{
    /// <summary>Everybody is on the way to the meeting point</summary>
    Gathering,

    /// <summary>The party is made and its leader takes it along</summary>
    Underway,

    /// <summary>Finished or called off</summary>
    Over
}

/// <summary>What a leading bot does with its party once everybody is there</summary>
/// <param name="bot">The leader</param>
/// <param name="partySize">Bots in the party, the leader included</param>
public abstract class BotOutingTask(Bot bot, int partySize)
{
    /// <summary>The members of the party have to be this near before the leader goes on, in meters</summary>
    private const float PartyRange = 25f;

    /// <summary>What stands further above or below is on another floor, in meters</summary>
    protected const float FloorHeight = 5f;

    /// <summary>From further away than this the leader travels to the fight again, in meters</summary>
    private const float TravelRange = 120f;

    /// <summary>The leader does not wait longer than this for the others</summary>
    protected static readonly TimeSpan s_waitLimit = TimeSpan.FromSeconds(90);

    /// <summary>Without a healer that can heal, the party waits this long</summary>
    private static readonly TimeSpan s_restLimit = TimeSpan.FromMinutes(4);

    private static readonly TimeSpan s_tripInterval = TimeSpan.FromSeconds(15);

    private readonly BotTraveller _traveller = new(bot);
    private DateTime _nextTrip;
    private DateTime _waitSince;

    /// <summary>What the leader is doing, in a few words</summary>
    public abstract string Status { get; }

    /// <summary>How it ended, null while it goes on</summary>
    public string Result { get; protected set; }

    /// <summary>True when the party did what it came for</summary>
    public bool IsSuccess { get; protected set; }

    /// <summary>What the leader says at the end</summary>
    public virtual BotChatEvent LastWords => IsSuccess ? BotChatEvent.OutingDone : BotChatEvent.OutingFailed;

    /// <summary>
    /// Advances the task by one tick, called while the leader is not fighting
    /// </summary>
    /// <returns>False once it is over</returns>
    public abstract bool Update(Character character, DateTime now);

    /// <summary>
    /// What the leader attacks next
    /// </summary>
    /// <param name="nearby">Everything around the leader it may attack</param>
    /// <returns>Null while it does not want to fight</returns>
    public abstract Unit FindPrey(Character character, IReadOnlyList<Npc> nearby);

    /// <summary>Has the leader bring the task to its end</summary>
    public abstract void Stop(string reason);

    /// <summary>The leader died</summary>
    public virtual void Died()
    {
        _traveller.Reset();
    }

    /// <summary>
    /// After a lost fight the leader comes back from the return point, the others are brought along
    /// </summary>
    /// <returns>True while it is on its way</returns>
    protected bool IsComingBack(Character character, BotHuntPlace goal, DateTime now)
    {
        if (_traveller.IsTravelling && _traveller.Update(character, now))
            return true;
        if (BotDungeonRules.Flat(character.Transform.World.Position, goal.Place) <= TravelRange)
            return false;

        if (now >= _nextTrip)
        {
            _nextTrip = now + s_tripInterval;
            _traveller.TravelTo(character, goal.Meeting ?? goal.Place, now);
        }

        return true;
    }

    protected void StopTravel() => _traveller.Cancel();

    /// <summary>
    /// The leader goes on once everybody is there, alive and well, or when that takes too long
    /// </summary>
    /// <param name="joinBy">Until then somebody who is missing may still be on the way into the party</param>
    protected bool IsPartyReady(Character character, DateTime now, DateTime joinBy)
    {
        var place = character.Transform.World.Position;
        var members = bot.Party.Members(character);
        var isReady = IsRested(character) && members.TrueForAll(member => !member.IsDead && IsRested(member)
            && BotDungeonRules.IsNear(member.Transform.World.Position, place, PartyRange, FloorHeight));
        if (members.Count < partySize - 1 && now < joinBy)
            isReady = false;

        if (isReady)
        {
            _waitSince = default;
            return true;
        }

        if (_waitSince == default)
            _waitSince = now;
        var limit = members.Append(character).Any(IsSpent) ? s_restLimit : s_waitLimit;
        return now - _waitSince >= limit;
    }

    private static bool IsSpent(Character character)
    {
        return !character.IsDead && BotOutingRules.IsSpent(BotParty.RoleOf(character), BotBrain.ManaPercent(character));
    }

    private static bool IsRested(Character character)
    {
        return BotOutingRules.IsRested(BotParty.RoleOf(character), character.Hpp, BotBrain.ManaPercent(character));
    }
}

/// <summary>
/// The decisions about outings that need no game state, so they can be tested on their own
/// </summary>
public static class BotOutingRules
{
    /// <summary>
    /// Whether somebody in the party is ready for the next fight. The healer needs the most mana.
    /// </summary>
    /// <param name="health">Health in percent</param>
    /// <param name="mana">Mana in percent</param>
    public static bool IsRested(BotRole role, int health, int mana)
    {
        return health >= 90 && mana >= (role == BotRole.Healer ? 70 : 40);
    }

    /// <summary>Whether somebody has too little mana left for the party to go on at all</summary>
    public static bool IsSpent(BotRole role, int mana)
    {
        return role == BotRole.Healer && mana < 40;
    }

    /// <summary>
    /// Picks a party out of the bots that could come. A tank leads and one healer comes along for every five bots when there
    /// are any, the other places go to whoever is nearest.
    /// </summary>
    /// <param name="candidates">The bots that could come</param>
    /// <param name="size">Places in the party</param>
    /// <returns>Indexes into <paramref name="candidates"/>, the leader first</returns>
    public static List<int> PickParty(IReadOnlyList<(BotRole Role, int Level, float Distance)> candidates, int size)
    {
        var byDistance = Enumerable.Range(0, candidates.Count).OrderBy(index => candidates[index].Distance).ToList();
        var healers = byDistance.Where(index => candidates[index].Role == BotRole.Healer).ToList();
        var others = byDistance.Except(healers).ToList();

        // More healers only come when nobody else is left
        var party = others.Where(index => candidates[index].Role == BotRole.Tank).Take(1)
            .Concat(healers.Take((size + BotGroups.PartySize - 1) / BotGroups.PartySize))
            .Concat(others)
            .Concat(healers)
            .Distinct()
            .Take(size)
            .ToList();
        if (party.Count == 0 || candidates[party[0]].Role == BotRole.Tank)
            return party;

        // Without a tank the strongest one who does not heal goes first
        var leader = party.OrderBy(index => candidates[index].Role == BotRole.Healer).ThenByDescending(index => candidates[index].Level).First();
        party.Remove(leader);
        party.Insert(0, leader);
        return party;
    }

    /// <summary>
    /// Whether the party goes: with everybody there, or with enough of them once the time to gather is up
    /// </summary>
    /// <returns>Null while it still waits</returns>
    public static bool? IsGo(int there, int coming, int minSize, bool isTimeUp)
    {
        if (there >= coming && there >= minSize)
            return true;
        if (coming < minSize)
            return false;
        return isTimeUp ? there >= minSize : null;
    }
}

/// <summary>
/// Bots that agreed to go somewhere together. The first one leads.
/// </summary>
/// <param name="name">Where it goes, the way players call it</param>
/// <param name="meeting">Where everybody meets</param>
/// <param name="members">Who comes, the leader first</param>
/// <param name="minSize">With fewer bots it is called off</param>
/// <param name="gatherUntil">How long the others are waited for</param>
/// <param name="length">How long it may take from then on</param>
/// <param name="createTask">Makes what the leader does once everybody is there, given the leader and the size of the party</param>
public sealed class BotOuting(string name, JVector meeting, IEnumerable<Bot> members, int minSize, DateTime gatherUntil, TimeSpan length,
    Func<Bot, int, BotOutingTask> createTask)
{
    private readonly object _lock = new();
    private readonly List<Bot> _members = [.. members];
    private readonly HashSet<Bot> _there = [];

    public string Name => name;
    public JVector Meeting => meeting;
    public DateTime GatherUntil => gatherUntil;
    public BotOutingStage Stage { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime EndsAt { get; private set; } = gatherUntil + length;

    /// <summary>How it ended</summary>
    public string Result { get; private set; }

    public Bot Leader
    {
        get
        {
            lock (_lock)
                return _members.Count > 0 ? _members[0] : null;
        }
    }

    public string MemberNames
    {
        get
        {
            lock (_lock)
                return string.Join(", ", _members.Select(member => member.Name));
        }
    }

    /// <summary>A bot has come to the meeting point</summary>
    public void Arrived(Bot bot)
    {
        lock (_lock)
        {
            if (_members.Contains(bot))
                _there.Add(bot);
        }
    }

    /// <summary>A bot does not come along any more</summary>
    public void Left(Bot bot)
    {
        lock (_lock)
        {
            var wasLeader = _members.Count > 0 && ReferenceEquals(_members[0], bot);
            _members.Remove(bot);
            _there.Remove(bot);
            if (Stage == BotOutingStage.Underway && wasLeader)
                End("the leader is gone");
        }
    }

    /// <summary>
    /// Looks whether the party can go. When the leader does not make it in time somebody else leads.
    /// </summary>
    /// <returns>Null while it still waits, false when it was called off</returns>
    public bool? IsGo(DateTime now)
    {
        lock (_lock)
        {
            if (Stage != BotOutingStage.Gathering)
                return Stage == BotOutingStage.Underway;

            var isGo = BotOutingRules.IsGo(_there.Count, _members.Count, minSize, now >= gatherUntil);
            if (isGo == false)
                End("not enough came");
            else if (isGo == true && !_there.Contains(_members[0]))
                _members.Sort((a, b) => _there.Contains(b).CompareTo(_there.Contains(a)));
            return isGo;
        }
    }

    /// <summary>
    /// The party sets off with those who are there
    /// </summary>
    /// <returns>Everybody but the leader, and what the leader does</returns>
    public (List<Bot> Others, BotOutingTask Task) Start(DateTime now)
    {
        lock (_lock)
        {
            _members.RemoveAll(member => !_there.Contains(member));
            Stage = BotOutingStage.Underway;
            StartedAt = now;
            EndsAt = now + length;
            return (_members.Skip(1).ToList(), createTask(_members[0], _members.Count));
        }
    }

    public void End(string result)
    {
        lock (_lock)
        {
            if (Stage == BotOutingStage.Over)
                return;

            Stage = BotOutingStage.Over;
            Result = result;
        }
    }

    public bool Includes(Bot bot)
    {
        lock (_lock)
            return _members.Contains(bot);
    }
}

/// <summary>
/// One bot's part in an outing. It travels to the meeting point and waits there for the others. The leader then makes the
/// party and does its task, the others follow it like any party leader.
/// </summary>
public class BotOutingPart(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>A bot this close to the meeting point has arrived, in meters</summary>
    private const float MeetingRange = 12f;

    private const int MaxTries = 3;
    private static readonly TimeSpan s_retry = TimeSpan.FromSeconds(10);

    /// <summary>A bot that did not end up in the party after this long goes its own way</summary>
    private static readonly TimeSpan s_joinLimit = TimeSpan.FromSeconds(30);

    private readonly BotTraveller _traveller = new(bot);
    private volatile BotOuting _outing;
    private volatile BotOutingTask _task;
    private JVector _spot;
    private bool _isThere;
    private int _tries;
    private DateTime _nextTry;

    /// <summary>True from the moment the bot agreed to come until it is over</summary>
    public bool IsBusy => _outing != null;

    /// <summary>True while the bot takes its party along</summary>
    public bool IsLeading => _task != null;

    /// <summary>What the bot does with its party when it leads one</summary>
    public BotOutingTask Task => _task;

    /// <summary>What the bot is doing for it, in a few words</summary>
    public string Status
    {
        get
        {
            if (_task is { } task)
                return task.Status;
            var name = _outing?.Name;
            return _isThere ? $"waiting for others to go to {name}" : $"on the way to {name}";
        }
    }

    /// <summary>
    /// Has the bot come along
    /// </summary>
    public void Join(BotOuting outing)
    {
        _task = null;
        _isThere = false;
        _tries = 0;
        _nextTry = default;
        var angle = Random.Shared.NextSingle() * MathF.Tau;
        var distance = 2f + Random.Shared.NextSingle() * 4f;
        _spot = new JVector(outing.Meeting.X + MathF.Cos(angle) * distance, outing.Meeting.Y + MathF.Sin(angle) * distance, outing.Meeting.Z);
        _outing = outing;
    }

    /// <summary>
    /// Called between fights while the bot is on its own or leads
    /// </summary>
    /// <returns>True while the bot does nothing else</returns>
    public bool Update(Character character, DateTime now)
    {
        var outing = _outing;
        if (outing == null)
            return false;

        switch (outing.Stage)
        {
            case BotOutingStage.Gathering:
                Gather(character, outing, now);
                break;
            case BotOutingStage.Underway when _task != null:
                Lead(character, outing, now);
                break;
            case BotOutingStage.Underway:
                if (!outing.Includes(bot) || (bot.Social.Leader == null && now - outing.StartedAt > s_joinLimit))
                    Quit();
                break;
            default:
                Forget();
                break;
        }

        return _outing != null;
    }

    /// <summary>
    /// Called while somebody else leads the bot
    /// </summary>
    public void WhileLed()
    {
        var outing = _outing;
        if (outing == null)
            return;

        var leader = bot.Social.Leader;
        if (outing.Stage == BotOutingStage.Over || (leader != null && !ReferenceEquals(leader, outing.Leader?.Character)))
            Quit();
    }

    private void Gather(Character character, BotOuting outing, DateTime now)
    {
        if (!_isThere)
        {
            if (_traveller.IsTravelling && _traveller.Update(character, now))
                return;

            if (_traveller.Arrived || BotDungeonRules.Flat(character.Transform.World.Position, outing.Meeting) <= MeetingRange)
            {
                _isThere = true;
                outing.Arrived(bot);
                bot.Mover.Goto(_spot);
                return;
            }

            if (now < _nextTry)
                return;
            _nextTry = now + s_retry;
            if (++_tries > MaxTries || !_traveller.TravelTo(character, _spot, now) && _tries == MaxTries)
                Quit();
            return;
        }

        if (bot.Mover.IsIdle)
            bot.Mover.Look(outing.Meeting);
        if (outing.IsGo(now) != true || !ReferenceEquals(outing.Leader, bot))
            return;

        var (others, task) = outing.Start(now);
        bot.Party.LeadsGroupUntil = outing.EndsAt + TimeSpan.FromMinutes(5);
        foreach (var other in others)
            BotGroups.Join(bot, other);
        _task = task;
        Logger.Info($"Outing to {outing.Name}: {outing.MemberNames} set off");
    }

    private void Lead(Character character, BotOuting outing, DateTime now)
    {
        if (now >= outing.EndsAt)
            _task.Stop("ran out of time");
        if (_task.Update(character, now))
            return;

        var result = _task.Result ?? "done";
        BotOutings.Count(result);
        Logger.Info($"Outing to {outing.Name}: {outing.MemberNames} are back after {(now - outing.StartedAt).TotalMinutes:0} minutes, {result}");
        bot.Social.Chatter.React(character, _task.LastWords, outing.Name, 80);
        outing.End(result);
        bot.Party.LeadsGroupUntil = now;
        Forget();
    }

    private void Quit()
    {
        _outing?.Left(bot);
        Forget();
    }

    private void Forget()
    {
        _outing = null;
        _task = null;
        _isThere = false;
        _traveller.Reset();
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        Quit();
    }
}

/// <summary>
/// Somewhere bots could go together
/// </summary>
/// <param name="Name">What players call it</param>
/// <param name="Meeting">Where everybody meets</param>
/// <param name="MinLevel">Lowest level of a bot that is asked to come</param>
/// <param name="MaxLevel">Highest level of a bot that is asked to come</param>
/// <param name="Size">Bots in a full party</param>
/// <param name="MinSize">With fewer bots nobody goes</param>
/// <param name="Radius">Only bots this near to the meeting point are asked, in meters</param>
/// <param name="Length">How long it may take from the moment the party sets off</param>
/// <param name="Call">What the leader says in faction chat to announce it</param>
public sealed record BotOutingPlan(string Name, JVector Meeting, int MinLevel, int MaxLevel, int Size, int MinSize, float Radius, TimeSpan Length,
    BotChatEvent Call, Func<Bot, int, BotOutingTask> CreateTask)
{
    /// <summary>What else a bot needs to come along</summary>
    public Predicate<Character> MayCome { get; init; } = _ => true;
}

/// <summary>
/// Has bots go somewhere together now and then
/// </summary>
public static class BotOutings
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(10);

    /// <summary>When nobody could go anywhere the next look around comes after this long</summary>
    private static readonly TimeSpan s_lookAgain = TimeSpan.FromMinutes(1);

    /// <summary>A group that went to a rift too early has this long until it opens</summary>
    private static readonly TimeSpan s_riftSpare = TimeSpan.FromMinutes(15);

    /// <summary>The same rift is not called for again before it has closed</summary>
    private static readonly TimeSpan s_riftAgain = TimeSpan.FromMinutes(60);

    private static readonly List<BotOuting> s_dungeons = [];
    private static readonly List<BotOuting> s_bosses = [];
    private static readonly List<BotOuting> s_rifts = [];
    private static readonly Dictionary<uint, DateTime> s_riftCalled = [];
    private static DateTime s_nextPass;
    private static DateTime s_nextDungeon;
    private static DateTime s_nextBoss;
    private static int s_planned;
    private static int s_calledOff;
    private static readonly Dictionary<string, int> s_results = [];

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics
    {
        get
        {
            string results;
            lock (s_results)
                results = string.Concat(s_results.Select(entry => $", {entry.Value} {entry.Key}"));
            return $"{s_planned} planned, {s_calledOff} called off{results}. {BotDungeonRun.Diagnostics}. {BotBossHunt.Diagnostics}. {BotRiftFight.Diagnostics}";
        }
    }

    public static void Count(string result)
    {
        lock (s_results)
            s_results[result] = s_results.GetValueOrDefault(result) + 1;
    }

    /// <summary>
    /// Called from the bot manager's upkeep loop
    /// </summary>
    public static void Upkeep(DateTime now)
    {
        if (now < s_nextPass)
            return;
        s_nextPass = now + s_interval;

        try
        {
            Check(s_dungeons, now);
            Check(s_bosses, now);
            Check(s_rifts, now);
            if (Config.Dungeons && s_dungeons.Count < Config.DungeonRuns && now >= s_nextDungeon)
                s_nextDungeon = now + (PlanDungeon(now) ? TimeSpan.FromMinutes(Math.Max(1, Config.DungeonRunMinutes)) : s_lookAgain);
            if (s_bosses.Count < Config.BossHunts && now >= s_nextBoss)
                s_nextBoss = now + (PlanBossHunt(now) ? TimeSpan.FromMinutes(Math.Max(1, Config.BossHuntMinutes)) : s_lookAgain);
            if (s_rifts.Count < Config.RiftGroups)
                PlanRift(now);
        }
        catch (Exception e)
        {
            Logger.Warn(e, "Bot outings: upkeep failed");
        }
    }

    /// <summary>
    /// Calls off what took too long and forgets what is over
    /// </summary>
    private static void Check(List<BotOuting> outings, DateTime now)
    {
        foreach (var outing in outings)
        {
            if (outing.Stage == BotOutingStage.Gathering && outing.IsGo(now) == false)
            {
                s_calledOff++;
                Logger.Info($"Outing to {outing.Name}: called off, {outing.Result}");
            }
            else if (now > outing.EndsAt + TimeSpan.FromMinutes(5))
            {
                outing.End("took too long");
            }
        }

        outings.RemoveAll(outing => outing.Stage == BotOutingStage.Over);
    }

    private static List<(Bot Bot, Character Character)> FreeBots()
    {
        var free = new List<(Bot, Character)>();
        foreach (var bot in BotManager.Instance.GetBots())
        {
            if (bot.IsOnline && bot.Character is { } character && bot.Brain.IsFreeToGo(character))
                free.Add((bot, character));
        }

        return free;
    }

    /// <summary>
    /// False for a place in the land of the other side, where the guards attack
    /// </summary>
    internal static bool IsWelcome(Character character, JVector place)
    {
        var zone = ZoneManager.Instance.GetZoneByKey(WorldManager.Instance.GetZoneId(WorldManager.Instance.MainWorld?.Template, place.X, place.Y));
        var owner = zone == null ? null : FactionManager.Instance.GetFaction(zone.FactionId);
        return owner == null || character.Faction?.GetRelationState(owner) != RelationState.Hostile;
    }

    /// <summary>
    /// Asks bots of a fitting level near the entrance of a dungeon to come along
    /// </summary>
    /// <returns>True when a party is on its way</returns>
    private static bool PlanDungeon(DateTime now)
    {
        var free = FreeBots();
        foreach (var dungeon in BotDungeonPlaces.All.OrderBy(_ => Random.Shared.Next()))
        {
            var zone = IndunGameData.Instance.GetDungeonZone(dungeon.ZoneGroupId);
            if (zone == null)
                continue;

            var plan = new BotOutingPlan(dungeon.Name, dungeon.Entrance, dungeon.MinLevel, dungeon.MaxLevel, dungeon.Size, dungeon.MinSize,
                Config.DungeonRadius, TimeSpan.FromMinutes(Math.Max(5, Config.DungeonMaxMinutes)), BotChatEvent.OutingCall,
                (leader, size) => new BotDungeonRun(leader, dungeon, size))
            {
                MayCome = character => IndunManager.Instance.CheckEntryAttemptCount(character.Id, dungeon.ZoneGroupId, zone, false)
            };
            if (Call(plan, FittingBots(plan, free), s_dungeons, now))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Asks bots near a world boss to come and kill it
    /// </summary>
    /// <returns>True when a group is on its way</returns>
    private static bool PlanBossHunt(DateTime now)
    {
        var free = FreeBots();
        foreach (var boss in BotBosses.Get(WorldManager.Instance.MainWorld).OrderBy(_ => Random.Shared.Next()))
        {
            if (now < boss.AbsentUntil || boss.IsOutOfReach)
                continue;

            var (size, minSize) = BotBossRules.GroupSize(boss.Grade, boss.Level);
            var plan = new BotOutingPlan(boss.Name, boss.Meeting ?? boss.Place, BotBossRules.MinLevel(boss.Level), BotBossRules.MaxLevel(boss.Level), size, minSize,
                Config.BossRadius, TimeSpan.FromMinutes(Math.Max(5, Config.BossMaxMinutes)), BotChatEvent.BossCall,
                (leader, count) => new BotBossHunt(leader, boss, count));
            var fitting = FittingBots(plan, free);
            if (fitting.Count < minSize)
                continue;

            // The way there is looked up on another thread, the hunt is called on one of the next looks
            if (boss.Meeting == null)
                boss.FindWay(WorldManager.Instance.MainWorld);
            else if (Call(plan, fitting, s_bosses, now))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Asks bots near a rift that opens soon to come and fight what comes out of it
    /// </summary>
    private static void PlanRift(DateTime now)
    {
        var hour = TimeManager.Instance.GetTime;
        var running = TowerDefManager.Instance.Running;
        foreach (var site in TowerDefManager.Instance.Sites)
        {
            var openFor = running.FirstOrDefault(rift => rift.Site.Id == site.Id) is { } open ? now - open.StartedAt : (TimeSpan?)null;
            if (!BotRiftRules.IsTime(TowerDefRules.HoursUntil(hour, site.StartHour), openFor) || now < s_riftCalled.GetValueOrDefault(site.Id))
                continue;

            var places = BotRifts.Places(site).Where(place => !place.IsOutOfReach).ToList();
            foreach (var place in places)
                place.FindWay(WorldManager.Instance.MainWorld);
            var reachable = places.Where(place => place.Meeting.HasValue).ToList();
            if (reachable.Count == 0)
                continue;

            var goal = reachable[Random.Shared.Next(reachable.Count)];
            var (size, minSize) = BotRiftRules.GroupSize(site.Level);
            var plan = new BotOutingPlan(site.Title, goal.Meeting.Value, BotRiftRules.MinLevel(site.Level), BotRiftRules.MaxLevel(site.Level), size, minSize,
                Config.RiftRadius, TimeSpan.FromSeconds(site.MaxSeconds) + s_riftSpare, BotChatEvent.RiftCall,
                (leader, count) => new BotRiftFight(leader, site, goal, count));
            if (!Call(plan, FittingBots(plan, FreeBots()), s_rifts, now))
                continue;

            s_riftCalled[site.Id] = now + s_riftAgain;
            return;
        }
    }

    /// <summary>
    /// The bots that could go somewhere. All of them are from one side, the one with more of them.
    /// </summary>
    private static List<(Bot Bot, Character Character)> FittingBots(BotOutingPlan plan, List<(Bot Bot, Character Character)> free)
    {
        return free.Where(entry => entry.Character.Level >= plan.MinLevel && entry.Character.Level <= plan.MaxLevel
                && entry.Bot.Brain.IsFreeToGo(entry.Character)
                && BotDungeonRules.Flat(entry.Character.Transform.World.Position, plan.Meeting) <= plan.Radius
                && IsWelcome(entry.Character, plan.Meeting) && plan.MayCome(entry.Character))
            .GroupBy(entry => entry.Character.Faction?.MotherId ?? 0)
            .MaxBy(group => group.Count())?.ToList() ?? [];
    }

    /// <summary>
    /// Has a party of the bots that could go meet for it
    /// </summary>
    /// <returns>False when there are not enough</returns>
    private static bool Call(BotOutingPlan plan, List<(Bot Bot, Character Character)> fitting, List<BotOuting> outings, DateTime now)
    {
        if (fitting.Count < plan.MinSize)
            return false;

        var candidates = fitting.Select(entry => (entry.Bot.Party.Role(entry.Character), (int)entry.Character.Level,
            BotDungeonRules.Flat(entry.Character.Transform.World.Position, plan.Meeting))).ToList();
        var party = BotOutingRules.PickParty(candidates, plan.Size).Select(index => fitting[index]).ToList();
        var outing = new BotOuting(plan.Name, plan.Meeting, party.Select(entry => entry.Bot), plan.MinSize,
            now + TimeSpan.FromMinutes(Math.Max(1, Config.OutingGatherMinutes)), plan.Length, plan.CreateTask);
        foreach (var entry in party)
            entry.Bot.Brain.Outing.Join(outing);

        outings.Add(outing);
        s_planned++;
        var (leaderBot, leaderCharacter) = party[0];
        leaderBot.Social.Chatter.React(leaderCharacter, plan.Call, plan.Name, 100, ChatType.Ally);
        Logger.Info($"Outing to {plan.Name}: {outing.MemberNames} are asked to come, {fitting.Count} could");
        return true;
    }
}
