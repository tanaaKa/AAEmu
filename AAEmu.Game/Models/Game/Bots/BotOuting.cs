using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.StaticValues;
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

    private readonly BotTraveller _traveller = new(bot) { IsInHurry = true };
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
    /// The leader goes on once everybody is there, alive and well, or when that takes too long. Players who came along are not waited for.
    /// </summary>
    /// <param name="joinBy">Until then somebody who is missing may still be on the way into the party</param>
    protected bool IsPartyReady(Character character, DateTime now, DateTime joinBy)
    {
        var place = character.Transform.World.Position;
        var members = bot.Party.Members(character).FindAll(BotManager.IsBot);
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

    private static readonly HashSet<string> s_joinWords = new(StringComparer.Ordinal)
        { "inv", "invite", "lfg", "group", "raid", "party", "join", "in", "me", "coming", "omw", "sure", "yes", "yep", "ok", "dps", "healer", "tank", "rift", "boss", "war" };

    /// <summary>
    /// Whether a whisper to a bot that is looking for more people answers its call
    /// </summary>
    /// <param name="message">What the player wrote</param>
    public static bool WantsToJoin(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;
        return message.Contains("+1", StringComparison.Ordinal) || BotChatLines.Words(message).Overlaps(s_joinWords);
    }

    /// <summary>
    /// What a player who wants to come along is told
    /// </summary>
    /// <param name="takesPlayers">The group has room for players</param>
    /// <param name="level">Level of the player</param>
    /// <param name="minLevel">Lowest level that is of use there</param>
    /// <param name="hasTeam">The player is in a party already</param>
    /// <param name="isGathering">The group has not set off yet</param>
    public static BotJoinAnswer AnswerJoin(bool takesPlayers, int level, int minLevel, bool hasTeam, bool isGathering)
    {
        if (!takesPlayers)
            return BotJoinAnswer.Full;
        if (level < minLevel)
            return BotJoinAnswer.TooLow;
        if (hasTeam)
            return BotJoinAnswer.HasTeam;
        return isGathering ? BotJoinAnswer.Later : BotJoinAnswer.Now;
    }
}

/// <summary>What a player hears who wants to come along with a group of bots</summary>
public enum BotJoinAnswer
{
    /// <summary>The invite comes as soon as the group sets off</summary>
    Later,

    /// <summary>The invite is on its way</summary>
    Now,
    TooLow,
    HasTeam,
    Full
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
    private readonly List<Character> _guests = [];

    /// <summary>Lowest level of a player who comes along</summary>
    public int MinLevel { get; init; }

    /// <summary>Whether players can come along</summary>
    public bool TakesPlayers { get; init; }

    /// <summary>The bots go home once it is over</summary>
    public bool ReturnsHome { get; init; }

    /// <summary>The raid this is in a battle, null for anything else</summary>
    public BotBattleSide Side { get; init; }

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

    public int Count(Func<Bot, bool> predicate)
    {
        lock (_lock)
            return _members.Count(predicate);
    }

    /// <summary>Where the living members are</summary>
    public List<JVector> Places()
    {
        lock (_lock)
            return _members.Select(member => member.Character).Where(character => character is { IsDead: false })
                .Select(character => character.Transform.World.Position).ToList();
    }

    /// <summary>
    /// A player wants to come along
    /// </summary>
    public BotJoinAnswer Ask(Character player)
    {
        lock (_lock)
        {
            var answer = BotOutingRules.AnswerJoin(TakesPlayers && Stage != BotOutingStage.Over, player.Level, MinLevel,
                TeamManager.Instance.GetActiveTeamByUnit(player.Id) != null, Stage == BotOutingStage.Gathering);
            if (answer is BotJoinAnswer.Later or BotJoinAnswer.Now && !_guests.Contains(player))
                _guests.Add(player);
            return answer;
        }
    }

    /// <summary>
    /// The players who asked and wait for an invite now
    /// </summary>
    public List<Character> TakeGuests()
    {
        lock (_lock)
        {
            if (_guests.Count == 0)
                return [];

            var guests = _guests.ToList();
            _guests.Clear();
            return guests;
        }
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

    /// <summary>The leader of a raid that still fights waits this long for somebody to revive it</summary>
    private static readonly TimeSpan s_reviveLimit = TimeSpan.FromMinutes(3);

    /// <summary>A bot that ended up nearer to home than this stays where it is, in meters</summary>
    private const float NearHome = 2500f;

    private static int s_playersInvited;

    private readonly BotTraveller _traveller = new(bot) { IsInHurry = true };
    private volatile BotOuting _outing;
    private volatile BotOutingTask _task;
    private JVector _spot;
    private JVector? _cameFrom;
    private JVector? _homeward;
    private bool _isThere;
    private int _tries;
    private DateTime _nextTry;

    /// <summary>True from the moment the bot agreed to come until it is over and the bot is home again</summary>
    public bool IsBusy => _outing != null || _homeward.HasValue;

    /// <summary>True while the group is on its way to what it came for or fights it</summary>
    public bool IsUnderway => _outing is { Stage: BotOutingStage.Underway };

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_playersInvited} players invited";

    /// <summary>The raid the bot fights for in a battle, null outside of one</summary>
    public BotBattleSide Side => _outing?.Side;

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
            if (name == null)
                return "on the way back home";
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
        _cameFrom = outing.ReturnsHome ? bot.Character?.Transform.World.Position : null;
        _homeward = null;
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
            return GoHome(character, now);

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
    /// Takes the bot back to where it was before it went far away
    /// </summary>
    /// <returns>True while it is on its way</returns>
    private bool GoHome(Character character, DateTime now)
    {
        if (_homeward is not { } home)
            return false;

        if (_traveller.IsTravelling)
        {
            if (_traveller.Update(character, now))
                return true;
        }
        else if (BotDungeonRules.Flat(character.Transform.World.Position, home) > NearHome && _traveller.TravelTo(character, home, now))
        {
            return true;
        }

        // There, or there is no way back and it settles here
        _homeward = null;
        return false;
    }

    /// <summary>
    /// A player asks the bot whether they can come along to where it goes
    /// </summary>
    /// <param name="facts">What the answer can mention</param>
    /// <returns>Null when the bot goes nowhere or the player wants something else</returns>
    public BotJoinAnswer? Ask(Character character, Character player, string message, DateTime now, Dictionary<string, string> facts)
    {
        var outing = _outing;
        if (outing is not { Stage: not BotOutingStage.Over } || !BotOutingRules.WantsToJoin(message)
            || character.GetRelationStateTo(player) == RelationState.Hostile)
            return null;

        facts["event"] = outing.Name;
        facts["level"] = outing.MinLevel.ToString();
        facts["minutes"] = Math.Max(1, (int)Math.Ceiling((outing.GatherUntil - now).TotalMinutes)).ToString();
        var zone = ZoneManager.Instance.GetZoneByKey(WorldManager.Instance.GetZoneId(character.ParentWorld?.Template, outing.Meeting.X, outing.Meeting.Y));
        if (zone != null)
            facts["zone"] = BotChatter.ZoneName(zone.GroupId);
        return outing.Ask(player);
    }

    /// <summary>
    /// Whether the bot stays down after it died. The leader of a raid waits for a healer as long as the battle goes on.
    /// </summary>
    public bool StaysDown(DateTime diedAt, DateTime now)
    {
        return IsLeading && now - diedAt < s_reviveLimit && Side is { IsBeaten: false, Battle.Stage: BotBattleStage.Fighting };
    }

    /// <summary>
    /// The bot came back at a return point. In a battle that means that it is out of it.
    /// </summary>
    public void Released(Character character, DateTime now)
    {
        var outing = _outing;
        if (outing is not { Side: not null, Stage: BotOutingStage.Underway })
            return;

        BotBattle.CountFallen();
        if (_task != null)
        {
            _task.Stop("lost its leader");
            Finish(character, outing, now);
            return;
        }

        Quit();
        bot.Social.LeaveGroup(character);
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
        foreach (var guest in outing.TakeGuests())
        {
            if (!guest.IsOnline || TeamManager.Instance.GetActiveTeamByUnit(guest.Id) != null)
                continue;
            BotGroups.Invite(bot, guest);
            Interlocked.Increment(ref s_playersInvited);
            Logger.Info($"Outing to {outing.Name}: {bot.Name} invites {guest.Name}");
        }

        if (now >= outing.EndsAt)
            _task.Stop("ran out of time");
        if (!_task.Update(character, now))
            Finish(character, outing, now);
    }

    private void Finish(Character character, BotOuting outing, DateTime now)
    {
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
        _homeward = _cameFrom;
        _cameFrom = null;
        _traveller.Reset();
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        Quit();
        _homeward = null;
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

    /// <summary>Players who answer the call are taken along</summary>
    public bool TakesPlayers { get; init; } = true;

    /// <summary>The raid the bots are in a battle</summary>
    public BotBattleSide Side { get; init; }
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
    private static readonly List<BotOuting> s_raids = [];
    private static readonly List<BotBattle> s_battles = [];
    private static readonly Dictionary<(uint Rift, FactionsEnum Side), DateTime> s_riftCalled = [];
    private static DateTime s_nextPass;
    private static DateTime s_nextDungeon;
    private static DateTime s_nextBoss;
    private static DateTime s_nextBattle;
    private static uint s_wantedZone;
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
            return $"{s_planned} planned, {s_calledOff} called off{results}. {BotDungeonRun.Diagnostics}. {BotBossHunt.Diagnostics}. {BotRiftFight.Diagnostics}. {BotOutingPart.Diagnostics}";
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
        try
        {
            // A battle is over within minutes, so it is looked at more often
            foreach (var battle in s_battles)
                battle.Update(now);

            if (now < s_nextPass)
                return;
            s_nextPass = now + s_interval;

            Check(s_dungeons, now);
            Check(s_bosses, now);
            Check(s_rifts, now);
            Check(s_raids, now);
            lock (s_battles)
                s_battles.RemoveAll(battle => battle.Stage == BotBattleStage.Over);
            if (Config.Dungeons && s_dungeons.Count < Config.DungeonRuns && now >= s_nextDungeon)
                s_nextDungeon = now + (PlanDungeon(now) ? TimeSpan.FromMinutes(Math.Max(1, Config.DungeonRunMinutes)) : s_lookAgain);
            if (s_bosses.Count < Config.BossHunts && now >= s_nextBoss)
                s_nextBoss = now + (PlanBossHunt(now) ? TimeSpan.FromMinutes(Math.Max(1, Config.BossHuntMinutes)) : s_lookAgain);
            if (s_rifts.Count < Config.RiftGroups)
                PlanRift(now);
            if (s_battles.Count < Config.WarRaids && now >= s_nextBattle)
                s_nextBattle = now + PlanBattle(now);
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
                TakesPlayers = false,
                MayCome = character => IndunManager.Instance.CheckEntryAttemptCount(character.Id, dungeon.ZoneGroupId, zone, false)
            };
            if (Call(plan, FittingBots(plan, free), s_dungeons, now) != null)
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
            else if (Call(plan, fitting, s_bosses, now) != null)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Asks bots near a rift that opens soon to come and fight what comes out of it. A rift nobody goes to yet comes first,
    /// the other side sends a group of its own when there is one to spare.
    /// </summary>
    private static void PlanRift(DateTime now)
    {
        var hour = TimeManager.Instance.GetTime;
        var running = TowerDefManager.Instance.Running;
        foreach (var site in TowerDefManager.Instance.Sites.OrderBy(site => s_riftCalled.Count(call => call.Key.Rift == site.Id && now < call.Value)))
        {
            var openFor = running.FirstOrDefault(rift => rift.Site.Id == site.Id) is { } open ? now - open.StartedAt : (TimeSpan?)null;
            if (!BotRiftRules.IsTime(TowerDefRules.HoursUntil(hour, site.StartHour), openFor))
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
            foreach (var side in Sides(plan, FreeBots()))
            {
                var key = (site.Id, side[0].Character.Faction?.MotherId ?? 0);
                if (now < s_riftCalled.GetValueOrDefault(key) || Call(plan, side, s_rifts, now) == null)
                    continue;

                s_riftCalled[key] = now + s_riftAgain;
                return;
            }
        }
    }

    /// <summary>
    /// Has a game master see a battle in the zone they are in, as soon as there are enough bots for one
    /// </summary>
    /// <returns>What comes of it</returns>
    public static string CallBattle(Character character)
    {
        if (Config.WarRaids <= 0)
            return "Battles are off (Bots.WarRaids in the config)";

        var state = BotWarZone.StateAt(character.Transform.ZoneId, out var zoneGroupId);
        if (!BotBattleRules.MayMeet(state))
            return $"There are no battles in a zone that is {(state == null ? "not contested" : "at peace")}";

        if (BotBattleGrounds.Get(WorldManager.Instance.MainWorld, zoneGroupId) is { } grounds)
        {
            if (grounds.Count == 0)
                return $"The bots know no place for a battle in {BotChatter.ZoneName(zoneGroupId)}";
            var (_, _, _, fighters) = Muster(grounds[0], FreeBots());
            if (fighters < WarRaidMinSize)
                return $"Not enough bots are free for a battle here. It takes {WarRaidMinSize} on each side, from level {grounds[0].MinLevel} and of about the same level";
        }

        s_wantedZone = zoneGroupId;
        s_nextBattle = default;
        return $"The next battle is in {BotChatter.ZoneName(zoneGroupId)}, the raids need a few minutes to get there";
    }

    private static int WarRaidSize => Math.Clamp(Config.WarRaidSize, 2, 25);
    private static int WarRaidMinSize => Math.Clamp(Config.WarRaidMinSize, 2, WarRaidSize);

    /// <summary>
    /// Looks who could fight whom at a place
    /// </summary>
    /// <returns>The bots of two hostile sides, the lowest level that takes part and how many each side brings, 0 when there is nobody to fight</returns>
    private static (List<(Bot Bot, Character Character)> First, List<(Bot Bot, Character Character)> Second, int Level, int Fighters) Muster(
        BotBattleGround ground, List<(Bot Bot, Character Character)> free)
    {
        var sides = free.GroupBy(entry => entry.Character.Faction?.MotherId ?? 0).OrderByDescending(side => side.Count()).Select(side => side.ToList()).ToList();
        var first = sides.FirstOrDefault();
        var second = first == null ? null : sides.Find(side => side[0].Character.GetRelationStateTo(first[0].Character) == RelationState.Hostile);
        if (second == null)
            return (null, null, 0, 0);

        var (level, fighters) = BotBattleRules.PickBand(first.ConvertAll(entry => (int)entry.Character.Level),
            second.ConvertAll(entry => (int)entry.Character.Level), ground.MinLevel, WarRaidSize);
        return (first, second, level, fighters);
    }

    /// <summary>What battles are going on, for /bot info</summary>
    public static string Battles
    {
        get
        {
            List<BotBattle> current;
            lock (s_battles)
                current = [.. s_battles];
            var battles = current.Select(battle => $", {battle.Stage.ToString().ToLowerInvariant()} in {BotChatter.ZoneName(battle.Ground.ZoneGroupId)} "
                + $"at x{battle.Ground.Place.X:0} y{battle.Ground.Place.Y:0} with {battle.First.Standing} against {battle.Second.Standing}");
            return BotBattle.Diagnostics + string.Concat(battles);
        }
    }

    /// <summary>
    /// Has a raid of each side meet in a contested zone. Zones in open war come first. After them comes the one with the most kills,
    /// so that one zone heats up until there is war in it.
    /// </summary>
    /// <returns>When to look again</returns>
    private static TimeSpan PlanBattle(DateTime now)
    {
        var world = WorldManager.Instance.MainWorld;

        // The zones out at sea never get peace and have no roads
        var zones = ZoneManager.Instance.GetConflicts()
            .Where(zone => !zone.Closed && zone.PeaceMin > 0 && BotBattleRules.MayMeet(zone.CurrentZoneState))
            .OrderByDescending(zone => zone.ZoneGroupId == s_wantedZone)
            .ThenByDescending(zone => BotBattleRules.IsOpenWar(zone.CurrentZoneState))
            .ThenByDescending(zone => zone.KillCount)
            .ThenBy(_ => Random.Shared.Next()).ToList();
        var free = FreeBots();
        foreach (var zone in zones)
        {
            // Nobody knows the zone yet, it is looked at on another thread
            if (BotBattleGrounds.Get(world, zone.ZoneGroupId) is not { } grounds)
                return s_interval;
            if (grounds.Count == 0)
                continue;

            var ground = grounds[Random.Shared.Next(grounds.Count)];
            var (first, second, level, fighters) = Muster(ground, free);
            if (fighters < WarRaidMinSize)
                continue;

            // Nobody should have to walk through the camp of the others
            if (Nearest(first, ground.First) + Nearest(second, ground.Second) > Nearest(first, ground.Second) + Nearest(second, ground.First))
                ground = ground with { First = ground.Second, Second = ground.First };

            var battle = new BotBattle(ground);
            CallRaid(battle.First, first, level, fighters, now);
            CallRaid(battle.Second, second, level, fighters, now);
            lock (s_battles)
                s_battles.Add(battle);
            s_wantedZone = 0;
            return BotBattleRules.Pause(Config.WarRaidMinutes, zones.Exists(other => BotBattleRules.IsOpenWar(other.CurrentZoneState)));
        }

        return s_lookAgain;
    }

    private static float Nearest(List<(Bot Bot, Character Character)> side, JVector place)
    {
        return side.Min(entry => BotDungeonRules.Flat(entry.Character.Transform.World.Position, place));
    }

    private static void CallRaid(BotBattleSide side, List<(Bot Bot, Character Character)> free, int level, int size, DateTime now)
    {
        var length = TimeSpan.FromMinutes(Math.Max(1, Config.WarRaidMaxMinutes) + Math.Max(1, Config.OutingGatherMinutes) + 2);
        var plan = new BotOutingPlan(BotChatter.ZoneName(side.Battle.Ground.ZoneGroupId), side.Meeting, level, level + BotBattleRules.LevelBand, size, WarRaidMinSize,
            float.MaxValue, length, BotChatEvent.WarCall, (leader, count) => new BotWarRaid(leader, side, count)) { Side = side };
        side.Outing = Call(plan, FittingBots(plan, free), s_raids, now);
    }

    /// <summary>
    /// The bots that could go somewhere. All of them are from one side, the one with more of them.
    /// </summary>
    private static List<(Bot Bot, Character Character)> FittingBots(BotOutingPlan plan, List<(Bot Bot, Character Character)> free)
    {
        return Sides(plan, free).FirstOrDefault() ?? [];
    }

    /// <summary>
    /// The bots that could go somewhere, those of each side on their own and the larger side first
    /// </summary>
    private static List<List<(Bot Bot, Character Character)>> Sides(BotOutingPlan plan, List<(Bot Bot, Character Character)> free)
    {
        return free.Where(entry => entry.Character.Level >= plan.MinLevel && entry.Character.Level <= plan.MaxLevel
                && entry.Bot.Brain.IsFreeToGo(entry.Character)
                && BotDungeonRules.Flat(entry.Character.Transform.World.Position, plan.Meeting) <= plan.Radius
                && IsWelcome(entry.Character, plan.Meeting) && plan.MayCome(entry.Character))
            .GroupBy(entry => entry.Character.Faction?.MotherId ?? 0)
            .Select(side => side.ToList()).OrderByDescending(side => side.Count).ToList();
    }

    /// <summary>
    /// Has a party of the bots that could go meet for it
    /// </summary>
    /// <returns>Null when there are not enough</returns>
    private static BotOuting Call(BotOutingPlan plan, List<(Bot Bot, Character Character)> fitting, List<BotOuting> outings, DateTime now)
    {
        if (fitting.Count < plan.MinSize)
            return null;

        var candidates = fitting.Select(entry => (entry.Bot.Party.Role(entry.Character), (int)entry.Character.Level,
            BotDungeonRules.Flat(entry.Character.Transform.World.Position, plan.Meeting))).ToList();
        var party = BotOutingRules.PickParty(candidates, plan.Size).Select(index => fitting[index]).ToList();
        var outing = new BotOuting(plan.Name, plan.Meeting, party.Select(entry => entry.Bot), plan.MinSize,
            now + TimeSpan.FromMinutes(Math.Max(1, Config.OutingGatherMinutes)), plan.Length, plan.CreateTask)
        {
            MinLevel = plan.MinLevel,
            TakesPlayers = plan.TakesPlayers,
            ReturnsHome = plan.Side != null,
            Side = plan.Side
        };
        foreach (var entry in party)
            entry.Bot.Brain.Outing.Join(outing);

        outings.Add(outing);
        s_planned++;
        var (leaderBot, leaderCharacter) = party[0];
        leaderBot.Social.Chatter.React(leaderCharacter, plan.Call, plan.Name, 100, ChatType.Ally);
        Logger.Info($"Outing to {plan.Name}: {outing.MemberNames} are asked to come, {fitting.Count} could");
        return outing;
    }
}
