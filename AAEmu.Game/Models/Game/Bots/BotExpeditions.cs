using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// One bot's side of expeditions and families: it answers a player's invite to either, invites players
/// standing near it when it may and that is switched on, and takes part when a player talks in expedition
/// or family chat. What all bots do together, such as founding expeditions and filling them, is in
/// <see cref="BotExpeditionsKeeper"/>.
/// </summary>
public class BotExpeditions(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private static readonly TimeSpan s_declineMemory = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_sameLineWindow = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan s_replyGap = TimeSpan.FromSeconds(2);

    private static readonly object s_lock = new();
    private static readonly Dictionary<(uint Sender, ChatType Type, string Message), DateTime> s_heard = [];
    private static readonly Dictionary<uint, DateTime> s_recruited = [];
    private static DateTime s_nextReplyAt;
    private static int s_invitesAccepted;
    private static int s_invitesDeclined;
    private static int s_familyAccepted;
    private static int s_familyDeclined;
    private static int s_playersInvited;
    private static int s_replies;

    private readonly Dictionary<uint, DateTime> _declinedUntil = [];
    private DateTime _nextRecruitCheck;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: expeditions and families since the server started</summary>
    public static string Diagnostics =>
        $"{BotExpeditionsKeeper.Diagnostics}. Players' expedition invites: {s_invitesAccepted} accepted, {s_invitesDeclined} turned down; " +
        $"family invites: {s_familyAccepted} accepted, {s_familyDeclined} turned down; {s_playersInvited} players invited; {s_replies} chat answers";

    /// <summary>
    /// Keeps the bot expeditions and families of all bots going. Called by the bot manager about once a second.
    /// </summary>
    public static void Upkeep(DateTime now) => BotExpeditionsKeeper.Upkeep(now);

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        _declinedUntil.Clear();
        _nextRecruitCheck = default;
    }

    /// <summary>
    /// Runs inside the brain's tick. Now and then a bot that may invite looks for a player to ask.
    /// </summary>
    public void Update(Character character, DateTime now)
    {
        if (now < _nextRecruitCheck)
            return;
        _nextRecruitCheck = now + TimeSpan.FromSeconds(20 + Random.Shared.Next(20));

        try
        {
            var config = Config;
            if (config.Expeditions && config.ExpeditionRecruitPlayers && !character.IsDead)
                Recruit(character, now);
        }
        catch (Exception e)
        {
            BotExpeditionsKeeper.LogError(e, $"{bot.Name} could not look for players to invite");
        }
    }

    #region Invites

    /// <summary>
    /// A player invited the bot to an expedition
    /// </summary>
    public void AnswerExpeditionInvite(Character character, SCExpeditionInvitationPacket invitation)
    {
        try
        {
            // The packet keeps its contents private, so it is written out the way it would go to a client and read back
            var stream = new PacketStream(invitation.Write(new PacketStream()).GetBytes());
            var inviterId = stream.ReadUInt32();
            stream.ReadString(); // inviter name
            var expeditionId = stream.ReadUInt32();

            // Invites between bots are answered by the keeper the moment it has them sent
            var inviter = WorldManager.Instance.GetCharacterById(inviterId);
            if (inviter == null || BotManager.IsBot(inviter))
                return;

            var expedition = ExpeditionManager.Instance.GetExpedition((FactionsEnum)expeditionId);
            if (expedition == null || expedition.isDisbanded)
                return;

            var config = Config;
            var now = DateTime.UtcNow;
            // The server only passes an invite on to someone without an expedition, the check here is for safety:
            // it adds whoever answers yes without looking
            var accept = !DeclinedLately(inviterId, now) && BotExpeditionsRules.ShouldAcceptExpeditionInvite(
                config.Expeditions && config.ExpeditionAcceptInvites, false,
                BotExpeditionsKeeper.FactionKey(character) == BotExpeditionsKeeper.FactionKey(inviter),
                character.Expedition != null, config.ExpeditionAcceptPercent, Random.Shared.Next(100));

            // Field order of CSReplyExpeditionInvitationPacket
            bot.Send<CSReplyExpeditionInvitationPacket>(body =>
            {
                body.Write(expeditionId);
                body.Write(inviterId);
                body.Write(accept);
            });

            Logger.Info($"Bot {bot.Name} {(accept ? "accepted" : "turned down")} {inviter.Name}'s invite to expedition {expedition.Name}");
            if (accept)
            {
                Interlocked.Increment(ref s_invitesAccepted);
                Say(now, ChatType.Clan, null, BotExpeditionsLines.Pick(BotExpeditionEvent.JoinedThanks, inviter.Name, character.Level, expedition.Name, Random.Shared), 70);
                return;
            }

            // The server has no "no" for an invite, so the bot says it, and keeps to it for a while
            Interlocked.Increment(ref s_invitesDeclined);
            _declinedUntil[inviterId] = now + s_declineMemory;
            Say(now, ChatType.Whisper, inviter.Name, BotExpeditionsLines.Pick(BotExpeditionEvent.InviteDeclined, inviter.Name, character.Level, null, Random.Shared), 80);
        }
        catch (Exception e)
        {
            BotExpeditionsKeeper.LogError(e, $"{bot.Name} could not answer an expedition invite");
        }
    }

    /// <summary>
    /// A player invited the bot to a family
    /// </summary>
    public void AnswerFamilyInvite(Character character, SCFamilyInvitationPacket invitation)
    {
        try
        {
            // Field order of SCFamilyInvitationPacket
            var stream = new PacketStream(invitation.Write(new PacketStream()).GetBytes());
            var inviterId = stream.ReadUInt32();
            stream.ReadString(); // inviter name
            stream.ReadUInt32(); // family id, the server always sends 1
            var title = stream.ReadString();

            // Invites between bots are answered by the keeper the moment it has them sent
            var inviter = WorldManager.Instance.GetCharacterById(inviterId);
            if (inviter == null || BotManager.IsBot(inviter))
                return;

            var config = Config;
            var now = DateTime.UtcNow;
            var known = (character.Expedition != null && ReferenceEquals(character.Expedition, inviter.Expedition))
                        || ReferenceEquals(bot.Social.Leader, inviter);
            var accept = !DeclinedLately(inviterId, now) && BotExpeditionsRules.ShouldAcceptFamilyInvite(
                config.Families && config.FamilyAcceptInvites, false,
                BotExpeditionsKeeper.FactionKey(character) == BotExpeditionsKeeper.FactionKey(inviter),
                character.Family != 0, known, FamilySize(inviter),
                config.FamilyAcceptPercent, config.FamilyAcceptKnownPercent, Random.Shared.Next(100));

            // The server would add a second record for a character it still has in a family
            if (accept && FamilyManager.Instance.GetFamilyOfCharacter(character.Id) != 0)
                accept = false;

            // Field order of CSFamilyReplyInvitationPacket
            bot.Send<CSFamilyReplyInvitationPacket>(body =>
            {
                body.Write(inviterId);
                body.Write(accept);
                body.Write(title ?? "");
            });

            Logger.Info($"Bot {bot.Name} {(accept ? "accepted" : "turned down")} {inviter.Name}'s invite to a family");
            if (accept)
            {
                Interlocked.Increment(ref s_familyAccepted);
                Say(now, ChatType.Family, null, BotExpeditionsLines.Pick(BotExpeditionEvent.FamilyJoined, inviter.Name, character.Level, null, Random.Shared), 70);
                return;
            }

            Interlocked.Increment(ref s_familyDeclined);
            _declinedUntil[inviterId] = now + s_declineMemory;
            Say(now, ChatType.Whisper, inviter.Name, BotExpeditionsLines.Pick(BotExpeditionEvent.FamilyDeclined, inviter.Name, character.Level, null, Random.Shared), 80);
        }
        catch (Exception e)
        {
            BotExpeditionsKeeper.LogError(e, $"{bot.Name} could not answer a family invite");
        }
    }

    /// <summary>
    /// A bot that said no to someone keeps saying no for a while, or asking again and again would always work in the end
    /// </summary>
    private bool DeclinedLately(uint inviterId, DateTime now)
    {
        if (!_declinedUntil.TryGetValue(inviterId, out var until))
            return false;
        if (now < until)
            return true;

        _declinedUntil.Remove(inviterId);
        return false;
    }

    private static int FamilySize(Character inviter)
    {
        if (inviter.Family == 0)
            return 1;

        try
        {
            return FamilyManager.Instance.GetFamily(inviter.Family).Members.Count;
        }
        catch (KeyNotFoundException)
        {
            return 1;
        }
    }

    /// <summary>
    /// Invites one player near the bot who has no expedition, when the bot's role allows it
    /// </summary>
    private void Recruit(Character character, DateTime now)
    {
        var expedition = character.Expedition;
        if (expedition == null || expedition.isDisbanded)
            return;

        var member = expedition.GetMember(character);
        var canInvite = member != null && expedition.GetPolicyByRole(member.Role) is { Invite: true };
        if (!canInvite)
            return;

        var config = Config;
        var roll = Random.Shared.Next(100);
        var own = BotExpeditionsKeeper.FactionKey(character);
        foreach (var player in WorldManager.GetAround<Character>(character, config.ExpeditionRecruitRadius))
        {
            if (player == character || player.IsDead || !player.IsOnline)
                continue;

            var isBot = BotManager.IsBot(player);
            var sameFaction = own == BotExpeditionsKeeper.FactionKey(player);
            var distance = character.GetDistanceTo(player);
            lock (s_lock)
            {
                var minutes = s_recruited.TryGetValue(player.Id, out var askedAt) ? (now - askedAt).TotalMinutes : double.MaxValue;
                if (!BotExpeditionsRules.ShouldRecruit(true, canInvite, isBot, player.Expedition != null, sameFaction, distance,
                        config.ExpeditionRecruitRadius, minutes, config.ExpeditionRecruitCooldownMinutes, config.ExpeditionRecruitChancePercent, roll))
                    continue;

                // Claimed before the invite goes out, so two bots next to the same player do not both ask
                s_recruited[player.Id] = now;
            }

            // Field order of CSInviteToExpeditionPacket
            bot.Send<CSInviteToExpeditionPacket>(stream => stream.Write(player.Name));
            Interlocked.Increment(ref s_playersInvited);
            Logger.Info($"Bot {bot.Name} invited {player.Name} to expedition {expedition.Name}");
            Say(now, ChatType.White, null, BotExpeditionsLines.Pick(BotExpeditionEvent.RecruitPitch, player.Name, character.Level, expedition.Name, Random.Shared), 100);
            return;
        }
    }

    #endregion

    #region Chat

    /// <summary>
    /// Called for every line in expedition or family chat that reaches this bot. A player's line is looked at
    /// once, by the first bot that receives it, and that bot decides which bots of the channel answer, if any.
    /// </summary>
    public void Heard(Character character, ChatType type, uint senderId, string message)
    {
        try
        {
            var config = Config;
            if (!config.Chatter || !config.ExpeditionChat || !BotExpeditionsRules.IsGroupChat(type))
                return;

            var sender = WorldManager.Instance.GetCharacterById(senderId);
            if (sender == null || BotManager.IsBot(sender))
                return;

            var now = DateTime.UtcNow;
            lock (s_lock)
            {
                foreach (var old in s_heard.Where(entry => now - entry.Value > s_sameLineWindow).Select(entry => entry.Key).ToList())
                    s_heard.Remove(old);

                // Every bot in the channel receives the same line, only the first one deals with it
                if (!s_heard.TryAdd((senderId, type, message), now))
                    return;
            }

            var listeners = Listeners(sender, type);
            if (listeners.Count == 0)
                return;

            var random = Random.Shared;
            var guild = type == ChatType.Clan ? sender.Expedition?.Name : null;

            // A question the game data has an answer to is always answered, that is what a guild is for
            if (config.ChatAnswerQuestions && BotKnowledge.TryAnswer(sender, message, out var answer))
            {
                listeners[random.Next(listeners.Count)].Social.Chatter.Schedule(now + TimeSpan.FromSeconds(random.Next(3, 8)), type, null, answer);
                Interlocked.Increment(ref s_replies);
                BotExpeditionsKeeper.CountLine();
                return;
            }

            var topic = BotChatLines.Classify(message);
            var count = BotExpeditionsRules.ReplyCount(topic, config.ExpeditionChatReplyPercent, listeners.Count, random.Next(100), random.Next(100));
            if (count == 0 || !BotExpeditionsLines.Replies.TryGetValue(topic, out var replies))
                return;

            lock (s_lock)
            {
                if (now < s_nextReplyAt)
                    return;
                s_nextReplyAt = now + s_replyGap;
            }

            var delay = 0;
            string previous = null;
            for (var i = 0; i < count && listeners.Count > 0; i++)
            {
                var other = listeners[random.Next(listeners.Count)];
                listeners.Remove(other);

                var said = previous;
                var text = BotChatLines.Pick(replies, BotExpeditionsLines.Slots(sender.Name, other.Character?.Level ?? 0, guild), random, line => line == said);
                if (text == null)
                    continue;

                previous = text;
                delay += random.Next(2, 6);
                other.Social.Chatter.Schedule(now + TimeSpan.FromSeconds(delay), type, null, text);
                Interlocked.Increment(ref s_replies);
                BotExpeditionsKeeper.CountLine();
            }
        }
        catch (Exception e)
        {
            BotExpeditionsKeeper.LogError(e, $"{bot.Name} could not deal with a line in {type} chat");
        }
    }

    /// <summary>
    /// The bots that are in the channel a player spoke in
    /// </summary>
    private static List<Bot> Listeners(Character sender, ChatType type)
    {
        var expedition = sender.Expedition;
        var family = sender.Family;
        return BotManager.Instance.GetBots().Where(other =>
        {
            if (!other.IsOnline || other.IsLeaving)
                return false;

            var listener = other.Character;
            if (listener == null || listener.IsDead)
                return false;

            return type == ChatType.Clan
                ? expedition != null && ReferenceEquals(listener.Expedition, expedition)
                : family != 0 && listener.Family == family;
        }).ToList();
    }

    private void Say(DateTime now, ChatType type, string target, string text, int chancePercent)
    {
        if (text == null || !Config.Chatter || !Config.ExpeditionChat || Random.Shared.Next(100) >= chancePercent)
            return;

        // The bot's chatter types it out a few seconds later, in the bot's own style
        bot.Social.Chatter.Schedule(now + TimeSpan.FromSeconds(2 + Random.Shared.NextDouble() * 4), type, target, text);
        BotExpeditionsKeeper.CountLine();
    }

    #endregion
}
