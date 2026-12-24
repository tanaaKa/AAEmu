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

    /// <summary>How many of the last subjects are left out when a conversation is not about the game</summary>
    private const int RecentSubjects = 4;

    /// <summary>How often a remark near a player starts a conversation with the bots around, in percent</summary>
    private const int LocalTalkPercent = 35;

    /// <summary>How often a remark near a player is about the war or the rift around them, in percent</summary>
    private const int EventMutterPercent = 40;

    /// <summary>How often a bot that has nothing to do with a conversation throws a line in, in percent</summary>
    private const int BystanderPercent = 15;

    /// <summary>How often the bot that started a conversation has the last word, in percent</summary>
    private const int ClosingPercent = 30;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_minGap = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_playerCountInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_greetAgainAfter = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_sameLineWindow = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan s_replyGap = TimeSpan.FromSeconds(3);

    private static readonly object s_lock = new();
    private static readonly BotChatMemory s_memory = new();
    private static readonly Queue<IReadOnlyList<BotChatThread>> s_recentSubjects = new();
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
    public static string Diagnostics => $"{s_saidLocal} said nearby, {s_saidWorld} in channels, {s_saidReplies} answers to players, {BotWorldNews.Diagnostics}";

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
        if (bot.Brain.Target != null)
            return;

        var random = Random.Shared;
        if (random.Next(100) < EventMutterPercent && BotWorldNews.MutterAt(character.Transform.ZoneId) is { } mutter)
        {
            Speak(now, ChatType.White, mutter, slots, 0, 3);
            return;
        }

        if (random.Next(100) < LocalTalkPercent)
        {
            var online = OnlineBots();
            if (online.Any(other => other != bot && CanHear(other.Character, character, ChatType.White)))
            {
                StartTalk(now, ChatType.White, character, online, PickSubject(BotChatLines.Zone));
                return;
            }
        }

        Speak(now, ChatType.White, random.Next(100) < Config.ChatOffTopicPercent ? BotChatTopicLines.Mutter : BotChatLines.Ambient, slots, 0, 3);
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
        speaker.Social.Chatter.StartTalk(now, inZone ? ChatType.Shout : ChatType.Ally, speakerCharacter, online,
            PickSubject(inZone ? BotChatLines.Zone : BotChatLines.World));
    }

    /// <summary>
    /// Picks what the next conversation is about, the game or something else that was not talked about lately
    /// </summary>
    private static IReadOnlyList<BotChatThread> PickSubject(IReadOnlyList<BotChatThread> aboutTheGame)
    {
        lock (s_lock)
        {
            var subject = BotChatTopicLines.PickSubject(aboutTheGame, Config.ChatOffTopicPercent, DateTime.Now, Random.Shared, s_recentSubjects.Contains);
            if (subject != aboutTheGame)
            {
                s_recentSubjects.Enqueue(subject);
                while (s_recentSubjects.Count > RecentSubjects)
                    s_recentSubjects.Dequeue();
            }

            return BotWorldEventLines.OrTalk(subject, aboutTheGame, Config.ChatEventTalkPercent, Random.Shared);
        }
    }

    /// <summary>
    /// Has the bot start a conversation, and others that can hear it answer
    /// </summary>
    /// <param name="now">When the first line is said</param>
    /// <param name="facts">Values the lines can mention on top of what the bot knows by itself, such as where a rift is</param>
    /// <returns>False when no conversation fits</returns>
    public bool StartTalk(DateTime now, ChatType type, Character character, List<Bot> online, IReadOnlyList<BotChatThread> threads,
        IReadOnlyDictionary<string, string> facts = null)
    {
        var random = Random.Shared;
        var slots = Slots(character, null);
        foreach (var (key, value) in facts ?? new Dictionary<string, string>())
            slots[key] = value;

        var thread = BotChatLines.PickThread(threads, slots, random, s_memory, out var opener);
        if (thread == null)
            return false;

        Schedule(now, type, null, opener);
        CountLine(type);

        if (random.Next(100) >= Config.ChatBanterPercent)
            return true;

        // The answers are about the same zone and monster as the first line
        slots["name"] = character.Name;
        var others = online.Where(other => other != bot && CanHear(other.Character, character, type)).ToList();
        var answers = BotChatLines.PickAnswers(thread, slots, random);
        if (random.Next(100) < BystanderPercent && BotChatLines.PickFresh(BotChatTopicLines.Bystander, slots, random, s_memory) is { } remark)
            answers.Add(remark);

        var delay = 0;
        string answeredBy = null;
        foreach (var answer in answers)
        {
            if (others.Count == 0)
                break;

            var other = others[random.Next(others.Count)];
            others.Remove(other);
            answeredBy = other.Name;
            delay += random.Next(3, 12);
            other.Social.Chatter.Schedule(now + TimeSpan.FromSeconds(delay), type, null, answer);
            CountLine(type);
        }

        if (answeredBy == null || random.Next(100) >= ClosingPercent)
            return true;

        slots["name"] = answeredBy;
        var closing = BotChatLines.PickFresh(BotChatTopicLines.Closing, slots, random, s_memory);
        Schedule(now + TimeSpan.FromSeconds(delay + random.Next(4, 12)), type, null, closing);
        CountLine(type);
        return true;
    }

    private static void CountLine(ChatType type)
    {
        if (type == ChatType.White)
            Interlocked.Increment(ref s_saidLocal);
        else
            Interlocked.Increment(ref s_saidWorld);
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
            // An answer to a call for a group, that comes before small talk
            var facts = Slots(character, sender.Name);
            if (bot.Brain.Outing.Ask(character, sender, message, now, facts) is { } join)
            {
                Schedule(now + TimeSpan.FromSeconds(random.Next(2, 5)), ChatType.Whisper, sender.Name, BotChatLines.Pick(BotChatLines.JoinAnswers[join], facts, random));
                Interlocked.Increment(ref s_saidReplies);
                return;
            }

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
        var text = BotChatLines.PickFresh(lines, slots, Random.Shared, s_memory);
        if (text == null)
            return;

        Schedule(now + TimeSpan.FromSeconds(Random.Shared.Next(minDelay, maxDelay + 1)), type, null, text);
        CountLine(type);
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
        var slots = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["level"] = character.Level.ToString(),
            ["day"] = BotChatLines.DayName(DateTime.Now)
        };

        try
        {
            var zoneId = character.Transform.ZoneId;
            var zone = ZoneManager.Instance.GetZoneByKey(zoneId) ?? ZoneManager.Instance.GetZoneById(zoneId);
            if (zone != null)
                slots["zone"] = ZoneName(zone.GroupId);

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

    /// <summary>
    /// The name of a zone as the map shows it. The game data keeps it in another column than all other names.
    /// </summary>
    internal static string ZoneName(uint zoneGroupId) => LocalizationManager.Instance.Get("zone_groups", "display_text", zoneGroupId);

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
}
