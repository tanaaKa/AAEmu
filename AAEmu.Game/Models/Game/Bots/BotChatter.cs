using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.NPChar;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Makes a bot talk: out loud when a player is near, in the faction and zone channels now and then, and back to
/// players who say something. What is said comes from <see cref="BotChatLines"/>. Bots stay quiet while no
/// player is online, there would be nobody to read it.
/// </summary>
public class BotChatter(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How far a bot's say reaches for our purposes, and how near a player has to be for a bot to talk, in meters</summary>
    private const float LocalRadius = 35f;

    /// <summary>How many of the last lines are remembered so the same one is not said twice in a row</summary>
    private const int RecentLines = 40;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_minGap = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_playerCountInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_greetAgainAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_sameLineWindow = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan s_replyGap = TimeSpan.FromSeconds(3);

    private static readonly object s_lock = new();
    private static readonly Queue<string> s_recent = new();
    private static readonly HashSet<string> s_recentSet = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<(uint Sender, string Message), DateTime> s_heard = [];
    private static DateTime s_nextWorldAt;
    private static DateTime s_nextReplyAt;
    private static DateTime s_playersCountedAt;
    private static int s_playersOnline;
    private static int s_saidLocal;
    private static int s_saidWorld;
    private static int s_saidReplies;

    private readonly object _lock = new();
    private readonly List<(DateTime At, ChatType Type, string Target, string Text)> _pending = [];
    private readonly Dictionary<uint, DateTime> _greeted = [];
    private DateTime _nextCheck;
    private DateTime _nextLocalAt;
    private DateTime _lastSaidAt;
    private int _lastLevel = -1;
    private int _lastQuestsDone;
    private bool _wasDead;
    private string _lastMob;
    private Npc _lastTarget;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Lines said since the server started, for the bot list</summary>
    public static string Diagnostics => $"{s_saidLocal} said nearby, {s_saidWorld} in channels, {s_saidReplies} answers to players";

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        lock (_lock)
            _pending.Clear();
        _greeted.Clear();
        _lastLevel = -1;
        _lastQuestsDone = 0;
        _wasDead = false;
        _lastMob = null;
        _lastTarget = null;
        _nextLocalAt = default;
    }

    /// <summary>
    /// Has the bot say something out loud about what just happened to it
    /// </summary>
    /// <param name="what">What happened</param>
    /// <param name="otherName">The player it happened with, for lines that address someone</param>
    /// <param name="chancePercent">How often the bot bothers to say something</param>
    /// <param name="type">Where it says it, out loud when nothing else is asked for</param>
    public void React(Character character, BotChatEvent what, string otherName, int chancePercent, ChatType type = ChatType.White)
    {
        if (!Config.Chatter || !Config.ChatEvents || Random.Shared.Next(100) >= chancePercent)
            return;
        if (!BotChatLines.Events.TryGetValue(what, out var lines))
            return;

        // Not checked against what was said lately: "gg" after every duel is exactly what players do
        var text = BotChatLines.Pick(lines, Slots(character, otherName), Random.Shared);
        if (text == null)
            return;

        Schedule(DateTime.UtcNow + TimeSpan.FromSeconds(1 + Random.Shared.NextDouble() * 2.5), type, null, text);
        Interlocked.Increment(ref s_saidLocal);
    }

    /// <summary>
    /// Has the bot say something in faction chat about an arrest, a trial or a jail sentence
    /// </summary>
    /// <param name="defendant">Who the trial is about</param>
    /// <param name="minutes">The jail time, 0 when there is none to speak of</param>
    public void SayAboutTrial(Character character, BotTrialChat what, string defendant, int minutes, int minDelay, int maxDelay)
    {
        if (!Config.Chatter || !Config.TrialChat || !BotJusticeLines.Lines.TryGetValue(what, out var lines))
            return;

        var slots = Slots(character, defendant);
        if (!string.IsNullOrWhiteSpace(defendant))
            slots["name"] = defendant;
        if (minutes > 0)
            slots["minutes"] = minutes.ToString();

        // Not checked against what was said lately: a faction chat full of "GUILTY" is what a trial sounds like
        var text = BotChatLines.Pick(lines, slots, Random.Shared);
        if (text == null)
            return;

        Schedule(DateTime.UtcNow + TimeSpan.FromSeconds(Random.Shared.Next(minDelay, maxDelay + 1)), ChatType.Ally, null, text);
        Interlocked.Increment(ref s_saidWorld);
    }

    /// <summary>
    /// Has the bot say a line at a later moment, the way a person needs a few seconds to type
    /// </summary>
    public void Schedule(DateTime at, ChatType type, string target, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        lock (_lock)
        {
            if (_pending.Count < 4)
                _pending.Add((at, type, target, text));
        }
    }

    /// <summary>
    /// Runs inside the brain's tick: says what is due and now and then thinks of something new to say
    /// </summary>
    public void Update(Character character, DateTime now)
    {
        SayDueLine(now);

        if (now < _nextCheck)
            return;
        _nextCheck = now + s_checkInterval;

        if (!Config.Chatter || character.IsDead)
        {
            _wasDead = character.IsDead;
            return;
        }

        // The mob the bot was on two seconds ago and that is dead now was most likely its kill
        var killed = _lastTarget is { IsDead: true };
        _lastTarget = bot.Brain.Target as Npc ?? (killed ? null : _lastTarget);
        if (_lastTarget is { IsDead: false })
            _lastMob = LocalizationManager.Instance.Get("npcs", "name", _lastTarget.TemplateId);
        else if (!killed)
            _lastTarget = null;

        var anyPlayers = PlayersOnline(now) > 0;
        var random = Random.Shared;

        // What just happened to the bot is noted even when nobody is around, so it is not brought up an hour later
        var leveledUp = _lastLevel >= 0 && character.Level > _lastLevel;
        var questDone = bot.Brain.QuestsCompleted > _lastQuestsDone;
        var revived = _wasDead;
        _lastLevel = character.Level;
        _lastQuestsDone = bot.Brain.QuestsCompleted;
        _wasDead = false;

        if (!anyPlayers)
            return;

        var slots = Slots(character, null);
        if (leveledUp)
        {
            if (random.Next(100) < 20)
                Speak(now, ChatType.Ally, BotChatLines.LevelUpWorld, slots, 2, 6);
            SpeakNearPlayer(character, now, BotChatLines.LevelUpLocal, slots, 60);
        }
        else if (questDone)
        {
            SpeakNearPlayer(character, now, BotChatLines.QuestDone, slots, 30);
        }
        else if (revived)
        {
            SpeakNearPlayer(character, now, BotChatLines.Died, slots, 50);
        }
        else if (killed && character.Hpp < 25 && Config.ChatEvents)
        {
            SpeakNearPlayer(character, now, BotChatLines.Events[BotChatEvent.CloseCall], slots, 50);
        }
        else if (killed)
        {
            SpeakNearPlayer(character, now, BotChatLines.KillTaunt, slots, Config.ChatTauntPercent);
        }

        UpdateLocal(character, now, slots);
        UpdateWorld(now);
    }

    private void SayDueLine(DateTime now)
    {
        (DateTime At, ChatType Type, string Target, string Text) due = default;
        lock (_lock)
        {
            if (_pending.Count == 0 || now - _lastSaidAt < s_minGap)
                return;

            var index = _pending.FindIndex(line => line.At <= now);
            if (index < 0)
                return;

            due = _pending[index];
            _pending.RemoveAt(index);
        }

        _lastSaidAt = now;
        Send(due.Type, due.Target, due.Text);
    }

    /// <summary>
    /// Now and then a bot with a player near it greets that player or mutters something about what it is doing
    /// </summary>
    private void UpdateLocal(Character character, DateTime now, Dictionary<string, string> slots)
    {
        var interval = Math.Max(20, Config.ChatLocalIntervalSeconds);
        if (_nextLocalAt == default)
        {
            _nextLocalAt = now + TimeSpan.FromSeconds(Random.Shared.Next(10, interval));
            return;
        }

        if (now < _nextLocalAt)
            return;
        _nextLocalAt = now + TimeSpan.FromSeconds(interval * (0.3 + Random.Shared.NextDouble() * 1.7));

        var player = NearestPlayer(character);
        if (player == null)
            return;

        if (!_greeted.TryGetValue(player.Id, out var greetedAt) || now - greetedAt > s_greetAgainAfter)
        {
            _greeted[player.Id] = now;
            Speak(now, ChatType.White, BotChatLines.Greet, Slots(character, player.Name), 1, 4);
            return;
        }

        // Someone in the middle of a fight does not chat about the view
        if (bot.Brain.Target == null)
            Speak(now, ChatType.White, BotChatLines.Ambient, slots, 0, 3);
    }

    /// <summary>
    /// All bots together start a conversation in a channel every so often. Whichever bot's turn it is when the
    /// time comes picks a random bot to speak, so it is not always the same one, and some others to answer.
    /// </summary>
    private static void UpdateWorld(DateTime now)
    {
        var interval = Math.Max(10, Config.ChatWorldIntervalSeconds);
        lock (s_lock)
        {
            if (s_nextWorldAt == default)
            {
                s_nextWorldAt = now + TimeSpan.FromSeconds(Random.Shared.Next(10, interval));
                return;
            }

            if (now < s_nextWorldAt)
                return;
            s_nextWorldAt = now + TimeSpan.FromSeconds(interval * (0.3 + Random.Shared.NextDouble() * 1.7));
        }

        var random = Random.Shared;
        var online = OnlineBots();
        if (online.Count == 0)
            return;

        var speaker = online[random.Next(online.Count)];
        var speakerCharacter = speaker.Character;
        if (speakerCharacter == null)
            return;

        // One in four conversations is a shout in the speaker's zone, the rest go to the whole faction
        var inZone = random.Next(4) == 0;
        var threads = inZone ? BotChatLines.Zone : BotChatLines.World;
        var type = inZone ? ChatType.Shout : ChatType.Ally;
        var slots = speaker.Social.Chatter.Slots(speakerCharacter, null);

        var first = random.Next(threads.Count);
        for (var i = 0; i < threads.Count; i++)
        {
            var thread = threads[(first + i) % threads.Count];
            if (!BotChatLines.TryFill(thread.Opener, slots, out var opener) || SaidRecently(opener))
                continue;

            Remember(opener);
            speaker.Social.Chatter.Schedule(now, type, null, opener);
            Interlocked.Increment(ref s_saidWorld);

            if (random.Next(100) < Config.ChatBanterPercent)
                ScheduleAnswers(now, type, speaker, speakerCharacter, online, thread);
            return;
        }
    }

    private static void ScheduleAnswers(DateTime now, ChatType type, Bot speaker, Character speakerCharacter, List<Bot> online, BotChatThread thread)
    {
        var random = Random.Shared;
        var others = online.Where(other => other != speaker && CanHear(other.Character, speakerCharacter, type)).ToList();
        var answers = thread.Answers.OrderBy(_ => random.Next()).Take(random.Next(1, 3)).ToList();
        var delay = 0;

        foreach (var answer in answers)
        {
            if (others.Count == 0)
                return;

            var other = others[random.Next(others.Count)];
            others.Remove(other);
            delay += random.Next(4, 10);
            other.Social.Chatter.Schedule(now + TimeSpan.FromSeconds(delay), type, null, answer);
            Interlocked.Increment(ref s_saidWorld);
        }
    }

    /// <summary>
    /// Whether a bot would see a line that someone said in a channel
    /// </summary>
    private static bool CanHear(Character listener, Character speaker, ChatType type)
    {
        if (listener == null || speaker == null || listener.IsDead)
            return false;

        return type switch
        {
            ChatType.Ally => listener.Faction?.MotherId == speaker.Faction?.MotherId,
            ChatType.Region => listener.Race == speaker.Race,
            ChatType.Shout => listener.Transform.ZoneId == speaker.Transform.ZoneId,
            ChatType.White => listener.Transform.InstanceId == speaker.Transform.InstanceId
                              && Distance(listener, speaker) <= LocalRadius,
            _ => false
        };
    }

    /// <summary>
    /// Called for every chat line that reaches this bot. A line from a player is looked at once, by the first bot
    /// that receives it, and that bot decides which bots answer, if any.
    /// </summary>
    public void Heard(Character character, ChatType type, uint senderId, string message)
    {
        if (!Config.Chatter)
            return;
        if (type is not (ChatType.White or ChatType.Shout or ChatType.Ally or ChatType.Region or ChatType.Whisper))
            return;

        var sender = WorldManager.Instance.GetCharacterById(senderId);
        if (sender == null || BotManager.IsBot(sender))
            return;

        var now = DateTime.UtcNow;
        var random = Random.Shared;
        var topic = BotChatLines.Classify(message);

        if (type == ChatType.Whisper)
        {
            if (Config.ChatAnswerQuestions && BotKnowledge.TryAnswer(sender, message, out var known))
            {
                Schedule(now + TimeSpan.FromSeconds(random.Next(3, 8)), ChatType.Whisper, sender.Name, known);
                Interlocked.Increment(ref s_saidReplies);
                return;
            }

            // A whisper is meant for this bot alone, so it always gets an answer
            var lines = topic != BotChatTopic.None && BotChatLines.Replies.TryGetValue(topic, out var forTopic)
                ? forTopic
                : BotChatLines.WhisperFallback;
            var text = BotChatLines.Pick(lines, Slots(character, sender.Name), random);
            Schedule(now + TimeSpan.FromSeconds(random.Next(2, 6)), ChatType.Whisper, sender.Name, text);
            if (text != null)
                Interlocked.Increment(ref s_saidReplies);
            return;
        }

        lock (s_lock)
        {
            foreach (var old in s_heard.Where(entry => now - entry.Value > s_sameLineWindow).Select(entry => entry.Key).ToList())
                s_heard.Remove(old);

            // Every bot in the channel receives the same line, only the first one deals with it
            if (!s_heard.TryAdd((senderId, message), now))
                return;
        }

        // A call for a group gets a bot that walks over, on top of whatever is said in the channel
        if (topic == BotChatTopic.Group && Config.GroupFinder && TeamManager.Instance.GetActiveTeamByUnit(sender.Id) is not { Members.Length: >= 5, IsParty: true })
        {
            var faction = sender.Faction?.MotherId ?? 0;
            var joiner = OnlineBots()
                .Where(other => other.Character is { } candidate
                                && candidate.Transform.InstanceId == sender.Transform.InstanceId
                                && other.Social.CanAnswerGroupCall(candidate)
                                && BotPartyRules.FitsGroup(sender.Level, candidate.Level, Config.GroupFinderLevelGap,
                                    candidate.GetDistanceTo(sender), Config.GroupFinderRadius, (candidate.Faction?.MotherId ?? 0) == faction))
                .OrderBy(other => other.Character.GetDistanceTo(sender))
                .FirstOrDefault();
            joiner?.Social.AnswerGroupCall(sender, now);
        }

        // A question the game data has an answer to is always answered, that is what a helpful player would do
        if (Config.ChatAnswerQuestions && BotKnowledge.TryAnswer(sender, message, out var answer))
        {
            var helpers = OnlineBots().Where(other => CanHear(other.Character, sender, type)).ToList();
            if (helpers.Count > 0)
            {
                // In a channel many people talk at once, so the answer says who it is for
                if (type != ChatType.White)
                    answer = $"{sender.Name}: {answer}";
                helpers[random.Next(helpers.Count)].Social.Chatter.Schedule(now + TimeSpan.FromSeconds(random.Next(3, 8)), type, null, answer);
                Interlocked.Increment(ref s_saidReplies);
            }

            return;
        }

        lock (s_lock)
        {
            if (topic == BotChatTopic.None || now < s_nextReplyAt)
                return;

            // Bots standing next to the player answer more readily than a whole channel does
            var chance = type == ChatType.White ? Config.ChatReplyChancePercent * 2 : Config.ChatReplyChancePercent;
            if (random.Next(100) >= chance)
                return;

            s_nextReplyAt = now + s_replyGap;
        }

        if (!BotChatLines.Replies.TryGetValue(topic, out var replies))
            return;

        var listeners = OnlineBots().Where(other => CanHear(other.Character, sender, type)).ToList();
        var count = topic == BotChatTopic.Greeting && random.Next(3) == 0 ? 2 : 1;
        var delay = 0;
        string previous = null;

        for (var i = 0; i < count && listeners.Count > 0; i++)
        {
            var other = listeners[random.Next(listeners.Count)];
            listeners.Remove(other);

            var said = previous;
            var text = BotChatLines.Pick(replies, other.Social.Chatter.Slots(other.Character, sender.Name), random, line => line == said);
            if (text == null)
                continue;

            previous = text;
            delay += random.Next(2, 6);
            other.Social.Chatter.Schedule(now + TimeSpan.FromSeconds(delay), type, null, text);
            Interlocked.Increment(ref s_saidReplies);
        }
    }

    private void SpeakNearPlayer(Character character, DateTime now, IReadOnlyList<string> lines, Dictionary<string, string> slots, int chancePercent)
    {
        if (Random.Shared.Next(100) >= chancePercent || NearestPlayer(character) == null)
            return;

        Speak(now, ChatType.White, lines, slots, 1, 4);
    }

    private void Speak(DateTime now, ChatType type, IReadOnlyList<string> lines, Dictionary<string, string> slots, int minDelay, int maxDelay)
    {
        var text = BotChatLines.Pick(lines, slots, Random.Shared, SaidRecently);
        if (text == null)
            return;

        Remember(text);
        Schedule(now + TimeSpan.FromSeconds(Random.Shared.Next(minDelay, maxDelay + 1)), type, null, text);
        if (type == ChatType.White)
            Interlocked.Increment(ref s_saidLocal);
        else
            Interlocked.Increment(ref s_saidWorld);
    }

    private void Send(ChatType type, string target, string text)
    {
        text = BotChatLines.ApplyStyle(text, BotChatLines.StyleOf(bot.Name), Random.Shared);

        // Field order of CSSendChatMessagePacket
        bot.Send<CSSendChatMessagePacket>(stream =>
        {
            stream.Write((short)type);
            stream.Write((short)0);
            stream.Write(0);
            stream.Write(target ?? "");
            stream.Write(text);
            stream.Write((byte)0); // language
            stream.Write(0); // ability
        });
    }

    /// <summary>
    /// The values a line can mention. Anything the game data has no name for is left out, lines that need it are then skipped.
    /// </summary>
    private Dictionary<string, string> Slots(Character character, string addressee)
    {
        var slots = new Dictionary<string, string>(StringComparer.Ordinal) { ["level"] = character.Level.ToString() };

        try
        {
            var zoneId = character.Transform.ZoneId;
            var zone = ZoneManager.Instance.GetZoneByKey(zoneId) ?? ZoneManager.Instance.GetZoneById(zoneId);
            if (zone != null)
                slots["zone"] = LocalizationManager.Instance.Get("zone_groups", "name", zone.GroupId);

            var questId = bot.Brain.CurrentQuestId;
            if (questId != 0)
                slots["quest"] = LocalizationManager.Instance.Get("quest_contexts", "name", questId);
        }
        catch (Exception e)
        {
            Logger.Debug(e, "Could not look up names for a chat line");
        }

        try
        {
            var tree = BotChatLines.TreeName(character.Ability1);
            if (tree != null)
                slots["class"] = tree;

            // Something from its own bags to offer or ask for
            var questItems = BotOutfitter.QuestItems(character);
            var wares = character.Inventory.Bag.Items
                .Where(item => BotTrader.CanSell(item.Template, item.HasFlag(Items.ItemFlag.SoulBound), questItems.Contains(item.TemplateId)))
                .ToList();
            if (wares.Count > 0)
            {
                var ware = wares[Random.Shared.Next(wares.Count)].Template;
                var wareName = LocalizationManager.Instance.Get("items", "name", ware.Id, ware.Name);
                if (!string.IsNullOrWhiteSpace(wareName))
                {
                    slots["item"] = wareName;
                    slots["price"] = BotChatLines.FormatPrice(BotTrader.FairValue(ware.Refund, ware.Price));
                }
            }
        }
        catch (Exception e)
        {
            Logger.Debug(e, "Could not look up the class or wares for a chat line");
        }

        if (!string.IsNullOrWhiteSpace(_lastMob))
            slots["mob"] = _lastMob;
        if (!string.IsNullOrWhiteSpace(addressee))
            slots["name"] = addressee;
        return slots;
    }

    private static Character NearestPlayer(Character character)
    {
        Character nearest = null;
        var nearestDistance = float.MaxValue;
        foreach (var other in WorldManager.GetAround<Character>(character, LocalRadius))
        {
            if (other == character || other.IsDead || BotManager.IsBot(other))
                continue;

            var distance = Distance(character, other);
            if (distance < nearestDistance)
            {
                nearest = other;
                nearestDistance = distance;
            }
        }

        return nearest;
    }

    private static float Distance(Character a, Character b)
    {
        var from = a.Transform.World.Position;
        var to = b.Transform.World.Position;
        return MathF.Sqrt(MathF.Pow(to.X - from.X, 2) + MathF.Pow(to.Y - from.Y, 2));
    }

    private static List<Bot> OnlineBots()
    {
        return BotManager.Instance.GetBots().Where(other => other.IsOnline && !other.IsLeaving).ToList();
    }

    private static int PlayersOnline(DateTime now)
    {
        lock (s_lock)
        {
            if (now - s_playersCountedAt < s_playerCountInterval)
                return s_playersOnline;

            s_playersCountedAt = now;
            s_playersOnline = WorldManager.Instance.GetAllCharacters().Count(player => !BotManager.IsBot(player));
            return s_playersOnline;
        }
    }

    private static bool SaidRecently(string text)
    {
        lock (s_lock)
            return s_recentSet.Contains(text);
    }

    private static void Remember(string text)
    {
        lock (s_lock)
        {
            if (!s_recentSet.Add(text))
                return;

            s_recent.Enqueue(text);
            while (s_recent.Count > RecentLines)
                s_recentSet.Remove(s_recent.Dequeue());
        }
    }
}
