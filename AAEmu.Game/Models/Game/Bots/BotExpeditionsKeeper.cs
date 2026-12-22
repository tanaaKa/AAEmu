using System.Text.RegularExpressions;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Expeditions;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Team;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Looks after the expeditions and families of all bots together: keeps a number of bot expeditions per faction
/// in existence, brings bots into them, makes officers, pairs bots up into families, and has members greet,
/// congratulate and chat where a player is online to read it. Everything a bot does here goes through the
/// packet handlers a client would use. Called from the manager's one-second upkeep tick, never from two threads at once.
/// </summary>
public static class BotExpeditionsKeeper
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private sealed record Online(Bot Bot, Character Character, uint Faction);

    private sealed class Group
    {
        public Expedition Expedition;
        public ExpeditionMember[] Members;
        public uint Faction;
        public bool IsBots;
    }

    private sealed class Watch
    {
        public readonly Dictionary<uint, (bool Online, byte Level)> Seen = [];
        public DateTime NextTalkAt;
        public DateTime NextBotCheerAt;
    }

    private static readonly TimeSpan s_foundRetry = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_botCheerGap = TimeSpan.FromSeconds(30);

    // Only touched from the upkeep tick
    private static readonly Dictionary<uint, Watch> s_watches = [];
    private static readonly Dictionary<uint, Watch> s_familyWatches = [];
    private static readonly Dictionary<uint, DateTime> s_foundRetryAt = [];
    private static readonly HashSet<uint> s_familySkip = [];
    private static readonly HashSet<uint> s_listedWithout = [];
    private static DateTime s_nextPass;
    private static bool s_announced;
    private static bool s_partyTooLargeLogged;
    private static Regex s_nameRegex;
    private static string s_namePattern;

    private static long s_nextErrorLogTicks;
    private static int s_founded;
    private static int s_foundFailed;
    private static int s_joined;
    private static int s_joinFailed;
    private static int s_promoted;
    private static int s_repaired;
    private static int s_familiesFormed;
    private static int s_familyJoins;
    private static int s_familyFailed;
    private static int s_lines;
    private static int s_botExpeditions;
    private static int s_botExpeditionMembers;
    private static int s_botFamilies;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: what the bots did about expeditions and families since the server started</summary>
    public static string Diagnostics =>
        $"{s_botExpeditions} bot expeditions with {s_botExpeditionMembers} members, {s_founded} founded ({s_foundFailed} failed), " +
        $"{s_joined} joins ({s_joinFailed} failed), {s_promoted} officers made, {s_repaired} memberships repaired, " +
        $"{s_botFamilies} families with bots, {s_familiesFormed} formed, {s_familyJoins} family joins ({s_familyFailed} failed), {s_lines} lines";

    /// <summary>
    /// Counts a line said in expedition or family chat, also for the per-bot side
    /// </summary>
    internal static void CountLine() => Interlocked.Increment(ref s_lines);

    /// <summary>
    /// Logs something that went wrong, at most once a minute for the whole feature
    /// </summary>
    internal static void LogError(Exception e, string what)
    {
        var now = DateTime.UtcNow.Ticks;
        var next = Interlocked.Read(ref s_nextErrorLogTicks);
        if (now < next || Interlocked.CompareExchange(ref s_nextErrorLogTicks, now + TimeSpan.TicksPerMinute, next) != next)
            return;

        Logger.Error(e, $"Bot expeditions: {what}");
    }

    /// <summary>
    /// The faction a character counts as for expeditions: its alliance. The server asks for one alliance when
    /// an expedition is founded.
    /// </summary>
    internal static uint FactionKey(Character character)
    {
        var faction = character?.Faction;
        if (faction == null)
            return 0;

        return (uint)(faction.MotherId != FactionsEnum.Invalid ? faction.MotherId : faction.Id);
    }

    private static uint FactionKey(Expedition expedition)
    {
        // An expedition's mother is the faction of the character that founded it
        var faction = FactionManager.Instance.GetFaction(expedition.MotherId);
        if (faction == null)
            return (uint)expedition.MotherId;

        return (uint)(faction.MotherId != FactionsEnum.Invalid ? faction.MotherId : faction.Id);
    }

    /// <summary>
    /// Called about once a second by the bot manager. Does its work every few seconds and a little at a time,
    /// because founding and joining write to the database.
    /// </summary>
    public static void Upkeep(DateTime now)
    {
        var config = Config;
        if (!config.Enabled || (!config.Expeditions && !config.Families))
            return;
        if (now < s_nextPass)
            return;
        s_nextPass = now + TimeSpan.FromSeconds(Math.Max(1, config.ExpeditionUpkeepSeconds));

        try
        {
            var roster = BotManager.Instance.GetBots();
            var botIds = new HashSet<uint>();
            var online = new List<Online>();
            foreach (var bot in roster)
            {
                botIds.Add(bot.CharacterId);
                if (!bot.IsOnline || bot.IsLeaving)
                    continue;

                var character = bot.Character;
                if (character != null)
                    online.Add(new Online(bot, character, FactionKey(character)));
            }

            if (online.Count == 0)
                return;

            if (config.Expeditions)
                KeepExpeditions(now, online, botIds);
            if (config.Families)
                KeepFamilies(now, online, botIds);
        }
        catch (Exception e)
        {
            // The lists of expeditions and members belong to the server and can change while they are read; the next pass tries again
            LogError(e, "the upkeep pass failed");
        }
    }

    #region Expeditions

    private static void KeepExpeditions(DateTime now, List<Online> online, HashSet<uint> botIds)
    {
        var rules = AppConfiguration.Instance.Expedition;
        if (rules?.Create == null)
            return;

        var config = Config;
        var partySize = Math.Max(2, (int)rules.Create.PartyMemberCount);
        if (!s_announced)
        {
            s_announced = true;
            Logger.Info($"Bot expeditions: founding takes a party of {partySize} bots of one faction at level {rules.Create.Level} or higher and " +
                        $"{rules.Create.Cost} copper, names have to match {rules.NameRegex}. Wanted: {config.ExpeditionsPerFaction} per faction " +
                        $"with {config.ExpeditionSizeMin} to {config.ExpeditionSizeMax} members, {config.ExpeditionUnguildedPercent}% of the bots stay without one.");
        }

        // What exists now. Expeditions with a bot in them are watched for chat, the ones bots run are also filled.
        var all = ExpeditionManager.Instance.Expeditions.Where(expedition => !expedition.isDisbanded).ToList();
        var groups = new List<Group>();
        var memberOf = new Dictionary<uint, Expedition>();
        foreach (var expedition in all)
        {
            var members = expedition.Members.ToArray();
            var botMembers = 0;
            var ownerIsMember = false;
            foreach (var member in members)
            {
                memberOf[member.CharacterId] = expedition;
                if (botIds.Contains(member.CharacterId))
                    botMembers++;
                if (member.CharacterId == expedition.OwnerId)
                    ownerIsMember = true;
            }

            if (botMembers == 0)
                continue;

            groups.Add(new Group
            {
                Expedition = expedition,
                Members = members,
                Faction = FactionKey(expedition),
                IsBots = BotExpeditionsRules.IsBotExpedition(botIds.Contains(expedition.OwnerId), ownerIsMember, botMembers, members.Length)
            });
        }

        s_botExpeditions = groups.Count(group => group.IsBots);
        s_botExpeditionMembers = groups.Where(group => group.IsBots).Sum(group => group.Members.Length);

        var unguilded = new List<Online>();
        var listedWithout = new List<uint>();
        foreach (var bot in online)
        {
            if (bot.Character.Expedition != null)
                continue;

            if (!memberOf.TryGetValue(bot.Character.Id, out var listedIn))
                unguilded.Add(bot);
            else if (s_listedWithout.Contains(bot.Character.Id))
                Repair(bot, listedIn);
            else
                listedWithout.Add(bot.Character.Id);
        }

        // Only a bot that was in this state at the last look too is put back: while the server takes an expedition
        // apart, its members are for a moment still listed after their characters have let go of it
        s_listedWithout.Clear();
        s_listedWithout.UnionWith(listedWithout);

        foreach (var group in groups)
            WatchMembers(now, group, online, botIds);
        foreach (var gone in s_watches.Keys.Where(id => groups.TrueForAll(group => (uint)group.Expedition.Id != id)).ToList())
            s_watches.Remove(gone);

        if (TryFound(now, online, unguilded, groups, all, partySize))
            return;

        var budget = Math.Max(1, config.ExpeditionJoinsPerPass);
        budget -= Fill(online, unguilded, groups, budget);
        if (budget > 0)
            Promote(online, groups, botIds);
    }

    /// <summary>
    /// A bot whose character has no expedition although an expedition lists it as a member: the server went down
    /// between saving the expedition and saving the character. The character is put back the way a login would.
    /// </summary>
    private static void Repair(Online bot, Expedition expedition)
    {
        var character = bot.Character;
        character.Expedition = expedition;
        expedition.OnCharacterLogin(character);
        ExpeditionManager.SendExpeditionInfo(character);
        character.BroadcastPacket(
            new SCUnitExpeditionChangedPacket(character.ObjId, character.Id, "", character.Name, 0, (uint)expedition.Id, false), true);
        Interlocked.Increment(ref s_repaired);
        Logger.Info($"Bot {bot.Bot.Name} was listed in expedition {expedition.Name} without belonging to it, put back");
    }

    /// <summary>
    /// Founds one expedition for a faction that has fewer than it should
    /// </summary>
    /// <returns>True when one was founded, the rest of the pass is then skipped so the next one sees it</returns>
    private static bool TryFound(DateTime now, List<Online> online, List<Online> unguilded, List<Group> groups, List<Expedition> all, int partySize)
    {
        var config = Config;
        if (config.ExpeditionsPerFaction <= 0)
            return false;

        foreach (var faction in online.Select(bot => bot.Faction).Where(faction => faction != 0).Distinct().ToList())
        {
            if (s_foundRetryAt.TryGetValue(faction, out var retryAt) && now < retryAt)
                continue;

            var wanting = unguilded
                .Where(bot => bot.Faction == faction && !BotExpeditionsRules.StaysUnguilded(bot.Character.Id, config.ExpeditionUnguildedPercent))
                .ToList();
            var existing = groups.Where(group => group.IsBots && group.Faction == faction).ToList();
            var wanted = BotExpeditionsRules.WantedExpeditions(config.ExpeditionsPerFaction, wanting.Count + existing.Sum(group => group.Members.Length),
                config.ExpeditionSizeMin, partySize);
            if (existing.Count >= wanted)
                continue;

            if (partySize > BotExpeditionsRules.MaxPartySize)
            {
                if (!s_partyTooLargeLogged)
                    Logger.Warn($"Bot expeditions: founding needs {partySize} party members and a party holds {BotExpeditionsRules.MaxPartySize}, bots cannot found any. Lower Expedition.Create.PartyMemberCount.");
                s_partyTooLargeLogged = true;
                return false;
            }

            var result = Found(faction, wanting, all, partySize);
            if (result == true)
                return true;

            // Not enough bots yet is nothing to wait for; a refusal is, or it would be tried again every few seconds
            if (result == false)
                s_foundRetryAt[faction] = now + s_foundRetry;
        }

        return false;
    }

    /// <returns>True when founded, false when the server refused, null when there are not enough bots for it yet</returns>
    private static bool? Found(uint faction, List<Online> wanting, List<Expedition> all, int partySize)
    {
        var rules = AppConfiguration.Instance.Expedition;
        var free = wanting
            .Where(bot => !bot.Character.IsDead && TeamManager.Instance.GetActiveTeamByUnit(bot.Character.Id) == null)
            .ToList();
        var picked = BotExpeditionsRules.PickFounders(
            free.Select(bot => new BotExpeditionCandidate(bot.Character.Id, bot.Character.Level, bot.Character.Money)).ToList(),
            partySize, rules.Create.Level);
        if (picked.Count == 0)
            return null;

        var party = picked.Select(id => free.First(bot => bot.Character.Id == id)).ToList();
        var founder = party[0];

        var name = BotExpeditionsRules.NextName(Random.Shared, all.Select(expedition => expedition.Name).ToList(), NameAllowed);
        if (name == null)
        {
            Interlocked.Increment(ref s_foundFailed);
            Logger.Warn($"Bot expeditions: no free name that matches {rules.NameRegex}");
            return false;
        }

        if (founder.Character.Money < rules.Create.Cost)
        {
            if (!Config.ExpeditionFundFounders)
            {
                Interlocked.Increment(ref s_foundFailed);
                Logger.Info($"Bot expeditions: {founder.Bot.Name} has {founder.Character.Money} of the {rules.Create.Cost} copper an expedition costs (ExpeditionFundFounders is off)");
                return false;
            }

            founder.Character.AddMoney(SlotType.Inventory, (int)(rules.Create.Cost - founder.Character.Money));
        }

        try
        {
            foreach (var other in party.Skip(1))
            {
                var teamId = TeamManager.Instance.GetActiveTeamByUnit(founder.Character.Id)?.Id ?? 0u;

                // Field order of CSInviteToTeamPacket
                founder.Bot.Send<CSInviteToTeamPacket>(stream =>
                {
                    stream.Write(teamId);
                    stream.Write(true); // is party
                    stream.Write(other.Character.Name);
                });

                // Field order of CSReplyToJoinTeamPacket. The bot's own answer to the invite comes later and finds nothing left to answer.
                other.Bot.Send<CSReplyToJoinTeamPacket>(stream =>
                {
                    stream.Write(teamId);
                    stream.Write(true); // is party
                    stream.Write(founder.Character.Id);
                    stream.Write(false); // is reject
                    stream.Write(other.Character.Name);
                    stream.Write(false); // is area invite
                });
            }

            var team = TeamManager.Instance.GetActiveTeamByUnit(founder.Character.Id);
            if (team != null && team.OwnerId == founder.Character.Id && team.MembersCount() >= partySize)
            {
                // Field order of CSCreateExpeditionPacket
                founder.Bot.Send<CSCreateExpeditionPacket>(stream =>
                {
                    stream.Write(name);
                    stream.Write(founder.Character.Id);
                });
            }
        }
        finally
        {
            // The party was only there for the founding
            foreach (var member in party.Skip(1).Append(founder))
                LeaveFoundingParty(member, founder);
        }

        var expedition = founder.Character.Expedition;
        if (expedition == null || expedition.OwnerId != founder.Character.Id)
        {
            Interlocked.Increment(ref s_foundFailed);
            Logger.Warn($"Bot expeditions: {founder.Bot.Name} could not found \"{name}\" with {string.Join(", ", party.Skip(1).Select(bot => bot.Bot.Name))}");
            return false;
        }

        Interlocked.Increment(ref s_founded);
        Logger.Info($"Bot expedition \"{expedition.Name}\" ({(uint)expedition.Id}) founded by {founder.Bot.Name} for faction {faction} with {expedition.Members.Count} members");
        return true;
    }

    private static void LeaveFoundingParty(Online member, Online founder)
    {
        var team = TeamManager.Instance.GetActiveTeamByUnit(member.Character.Id);

        // Not a party a player took the bot into in the meantime
        if (team == null || team.OwnerId != founder.Character.Id)
            return;

        // Field order of CSAskRiskyTeamActionPacket
        member.Bot.Send<CSAskRiskyTeamActionPacket>(stream =>
        {
            stream.Write(team.Id);
            stream.Write(member.Character.Id);
            stream.Write((byte)RiskyAction.Leave);
        });
    }

    private static bool NameAllowed(string name)
    {
        var pattern = AppConfiguration.Instance.Expedition?.NameRegex;
        if (string.IsNullOrEmpty(pattern))
            pattern = BotExpeditionsRules.DefaultNamePattern;
        if (s_nameRegex == null || s_namePattern != pattern)
        {
            s_nameRegex = new Regex(pattern, RegexOptions.Compiled);
            s_namePattern = pattern;
        }

        return name.Length <= 32 && s_nameRegex.IsMatch(name);
    }

    /// <summary>
    /// A bot of the expedition that is online and may invite
    /// </summary>
    private static Online Inviter(List<Online> online, Group group)
    {
        foreach (var bot in online)
        {
            if (!ReferenceEquals(bot.Character.Expedition, group.Expedition))
                continue;

            var member = Array.Find(group.Members, candidate => candidate.CharacterId == bot.Character.Id);
            if (member != null && group.Expedition.GetPolicyByRole(member.Role) is { Invite: true })
                return bot;
        }

        return null;
    }

    /// <summary>
    /// Brings bots without an expedition into the bot expeditions of their faction: a member that may invite
    /// sends the invite and the invited bot accepts it
    /// </summary>
    /// <returns>How many joins were tried</returns>
    private static int Fill(List<Online> online, List<Online> unguilded, List<Group> groups, int budget)
    {
        var config = Config;
        var own = groups.Where(group => group.IsBots).ToList();
        if (own.Count == 0 || unguilded.Count == 0)
            return 0;

        var inviters = own.ToDictionary(group => (uint)group.Expedition.Id, group => Inviter(online, group));
        var slots = own
            .Select(group => new BotExpeditionSlot((uint)group.Expedition.Id, group.Faction, group.Members.Length, inviters[(uint)group.Expedition.Id] != null))
            .ToList();
        var plan = BotExpeditionsRules.AssignMembers(unguilded.Select(bot => (bot.Character.Id, bot.Faction)).ToList(), slots,
            config.ExpeditionSizeMin, config.ExpeditionSizeMax, config.ExpeditionUnguildedPercent, budget);

        foreach (var (botId, expeditionId) in plan)
        {
            var invited = unguilded.First(bot => bot.Character.Id == botId);
            var inviter = inviters[expeditionId];
            var expedition = own.First(group => (uint)group.Expedition.Id == expeditionId).Expedition;

            // Field order of CSInviteToExpeditionPacket
            inviter.Bot.Send<CSInviteToExpeditionPacket>(stream => stream.Write(invited.Character.Name));

            // The server adds whoever answers without looking whether they already belong somewhere
            if (invited.Character.Expedition == null)
            {
                // Field order of CSReplyExpeditionInvitationPacket
                invited.Bot.Send<CSReplyExpeditionInvitationPacket>(stream =>
                {
                    stream.Write(expeditionId);
                    stream.Write(inviter.Character.Id);
                    stream.Write(true); // join
                });
            }

            if (ReferenceEquals(invited.Character.Expedition, expedition))
            {
                Interlocked.Increment(ref s_joined);
                Logger.Debug($"Bot {invited.Bot.Name} joined expedition {expedition.Name} on {inviter.Bot.Name}'s invite");
            }
            else
            {
                Interlocked.Increment(ref s_joinFailed);
            }
        }

        return plan.Count;
    }

    /// <summary>
    /// The owner of a bot expedition makes one of its bots an officer, so that someone can invite while the owner is away
    /// </summary>
    private static void Promote(List<Online> online, List<Group> groups, HashSet<uint> botIds)
    {
        var percent = Config.ExpeditionOfficerPercent;
        if (percent <= 0)
            return;

        foreach (var group in groups)
        {
            if (!group.IsBots)
                continue;

            var expedition = group.Expedition;
            var owner = online.Find(bot => bot.Character.Id == expedition.OwnerId && ReferenceEquals(bot.Character.Expedition, expedition));
            if (owner == null)
                continue;

            var role = BotExpeditionsRules.OfficerRole(expedition.Policies.Select(policy => (policy.Role, policy.Invite)).ToList());
            if (role == 0)
                continue;

            var member = Array.Find(group.Members, candidate => candidate.CharacterId != expedition.OwnerId && candidate.Role < role
                && botIds.Contains(candidate.CharacterId) && BotExpeditionsRules.IsOfficer(candidate.CharacterId, percent));
            if (member == null)
                continue;

            // Field order of CSChangeExpeditionMemberRolePacket
            owner.Bot.Send<CSChangeExpeditionMemberRolePacket>(stream =>
            {
                stream.Write(role);
                stream.Write(member.CharacterId);
            });

            if (member.Role == role)
            {
                Interlocked.Increment(ref s_promoted);
                Logger.Debug($"Bot {owner.Bot.Name} made {member.Name} an officer of {expedition.Name}");
            }

            // One per pass, each one writes the expedition to the database
            return;
        }
    }

    #endregion

    #region Chat

    /// <summary>
    /// Notes who came online, joined or gained a level since the last look, and has bots say something about it
    /// when a player is in the expedition and online to read it
    /// </summary>
    private static void WatchMembers(DateTime now, Group group, List<Online> online, HashSet<uint> botIds)
    {
        var id = (uint)group.Expedition.Id;
        var first = !s_watches.TryGetValue(id, out var watch);
        if (first)
            s_watches[id] = watch = new Watch();

        List<(BotExpeditionChange Change, ExpeditionMember Member)> changes = null;
        var present = new HashSet<uint>();
        var playerOnline = false;
        foreach (var member in group.Members)
        {
            present.Add(member.CharacterId);
            if (member.IsOnline && !botIds.Contains(member.CharacterId))
                playerOnline = true;

            var known = watch.Seen.TryGetValue(member.CharacterId, out var old);
            var change = first
                ? BotExpeditionChange.None
                : BotExpeditionsRules.Change(known, old.Online, old.Level, member.IsOnline, member.Level);
            watch.Seen[member.CharacterId] = (member.IsOnline, member.Level);
            if (change != BotExpeditionChange.None)
                (changes ??= []).Add((change, member));
        }

        foreach (var gone in watch.Seen.Keys.Where(key => !present.Contains(key)).ToList())
            watch.Seen.Remove(gone);

        var config = Config;
        if (!config.Chatter || !config.ExpeditionChat || !playerOnline)
        {
            // Small talk starts over when a player comes back, not the moment they log in
            watch.NextTalkAt = default;
            return;
        }

        var speakers = online.Where(bot => ReferenceEquals(bot.Character.Expedition, group.Expedition) && !bot.Character.IsDead).ToList();
        if (speakers.Count == 0)
            return;

        var guild = group.Expedition.Name;
        if (changes != null)
        {
            foreach (var (change, member) in changes.Take(3))
                React(now, watch, change, member, botIds.Contains(member.CharacterId), speakers, guild);
        }

        SmallTalk(now, watch, speakers, ChatType.Clan, BotExpeditionsLines.SmallTalk, guild);
    }

    private static void React(DateTime now, Watch watch, BotExpeditionChange change, ExpeditionMember member, bool isBot, List<Online> speakers, string guild)
    {
        var random = Random.Shared;
        var others = speakers.Where(bot => bot.Character.Id != member.CharacterId).ToList();

        switch (change)
        {
            case BotExpeditionChange.CameOnline when isBot:
                var self = speakers.Find(bot => bot.Character.Id == member.CharacterId);
                if (self != null && random.Next(100) < 50)
                    Say(self, now + TimeSpan.FromSeconds(random.Next(4, 12)), ChatType.Clan, BotExpeditionsLines.Pick(BotExpeditionEvent.Hello, null, member.Level, guild, random));
                if (random.Next(100) < 40)
                    SayFrom(others, 1, now + TimeSpan.FromSeconds(10), ChatType.Clan, BotExpeditionEvent.WelcomeBack, member.Name, member.Level, guild);
                break;
            case BotExpeditionChange.CameOnline:
                if (random.Next(100) < 85)
                    SayFrom(others, random.Next(1, 3), now, ChatType.Clan, BotExpeditionEvent.WelcomeBack, member.Name, member.Level, guild);
                break;
            case BotExpeditionChange.Joined:
                if (random.Next(100) < (isBot ? 30 : 90))
                    SayFrom(others, isBot ? 1 : random.Next(1, 3), now, ChatType.Clan, BotExpeditionEvent.Welcome, member.Name, member.Level, guild);
                break;
            case BotExpeditionChange.LeveledUp when isBot:
                // Bots level all the time, a guild that cheers every one of them is just noise
                if (now < watch.NextBotCheerAt || random.Next(100) >= 35)
                    break;
                watch.NextBotCheerAt = now + s_botCheerGap;
                SayFrom(others, 1, now, ChatType.Clan, BotExpeditionEvent.Grats, member.Name, member.Level, guild);
                break;
            case BotExpeditionChange.LeveledUp:
                if (random.Next(100) < 80)
                    SayFrom(others, random.Next(1, 3), now, ChatType.Clan, BotExpeditionEvent.Grats, member.Name, member.Level, guild);
                break;
        }
    }

    /// <summary>
    /// Every so often one bot of the group starts a bit of small talk and one or two others answer
    /// </summary>
    private static void SmallTalk(DateTime now, Watch watch, List<Online> speakers, ChatType type, IReadOnlyList<BotChatThread> threads, string guild)
    {
        var random = Random.Shared;
        var interval = Math.Max(30, Config.ExpeditionChatIntervalSeconds);
        if (watch.NextTalkAt == default)
        {
            watch.NextTalkAt = now + TimeSpan.FromSeconds(interval * (0.3 + random.NextDouble() * 0.7));
            return;
        }

        if (now < watch.NextTalkAt)
            return;
        watch.NextTalkAt = now + TimeSpan.FromSeconds(interval * (0.4 + random.NextDouble() * 1.2));

        var speaker = speakers[random.Next(speakers.Count)];
        var slots = BotExpeditionsLines.Slots(null, speaker.Character.Level, guild);
        var first = random.Next(threads.Count);
        for (var i = 0; i < threads.Count; i++)
        {
            var thread = threads[(first + i) % threads.Count];
            if (!BotChatLines.TryFill(thread.Opener, slots, out var opener))
                continue;

            Say(speaker, now, type, opener);
            if (random.Next(100) >= Config.ChatBanterPercent)
                return;

            var others = speakers.Where(bot => bot != speaker).ToList();
            var delay = 0;
            foreach (var answer in thread.Answers.OrderBy(_ => random.Next()).Take(random.Next(1, 3)))
            {
                if (others.Count == 0)
                    return;

                var other = others[random.Next(others.Count)];
                others.Remove(other);
                delay += random.Next(4, 10);
                if (BotChatLines.TryFill(answer, BotExpeditionsLines.Slots(null, other.Character.Level, guild), out var text))
                    Say(other, now + TimeSpan.FromSeconds(delay), type, text);
            }

            return;
        }
    }

    /// <summary>
    /// Has a few bots, each a different one and a few seconds apart, say a line about something that happened
    /// </summary>
    private static void SayFrom(List<Online> speakers, int count, DateTime from, ChatType type, BotExpeditionEvent what, string name, int level, string guild)
    {
        var random = Random.Shared;
        var left = speakers.ToList();
        var delay = 0;
        string previous = null;
        for (var i = 0; i < count && left.Count > 0; i++)
        {
            var speaker = left[random.Next(left.Count)];
            left.Remove(speaker);

            var text = BotExpeditionsLines.Pick(what, name, level, guild, random);
            if (text == null || text == previous)
                continue;

            previous = text;
            delay += random.Next(2, 7);
            Say(speaker, from + TimeSpan.FromSeconds(delay), type, text);
        }
    }

    private static void Say(Online speaker, DateTime at, ChatType type, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        // The bot's chatter types it out when the time comes, in the bot's own style
        speaker.Bot.Social.Chatter.Schedule(at, type, null, text);
        CountLine();
    }

    #endregion

    #region Families

    private static void KeepFamilies(DateTime now, List<Online> online, HashSet<uint> botIds)
    {
        var config = Config;
        var slots = new List<BotFamilySlot>();
        var seen = new HashSet<uint>();
        var withBots = 0;

        foreach (var familyId in online.Select(bot => bot.Character.Family).Where(id => id != 0).Distinct().ToList())
        {
            Family family;
            try
            {
                family = FamilyManager.Instance.GetFamily(familyId);
            }
            catch (KeyNotFoundException)
            {
                // Dissolved a moment ago
                continue;
            }

            var members = family.Members.ToArray();
            var head = Array.Find(members, member => member.Role == 1);
            var headBot = head == null ? null : online.Find(bot => bot.Character.Id == head.Id && bot.Character.Family == familyId);
            slots.Add(new BotFamilySlot(familyId, headBot?.Faction ?? 0, members.Length, headBot?.Character.Id ?? 0));
            seen.Add(familyId);
            withBots++;

            WatchFamily(now, familyId, members, online, botIds);
        }

        s_botFamilies = withBots;
        foreach (var gone in s_familyWatches.Keys.Where(id => !seen.Contains(id)).ToList())
            s_familyWatches.Remove(gone);

        if (config.FamilyPercent <= 0)
            return;

        var candidates = online
            .Where(bot => bot.Character.Family == 0 && !s_familySkip.Contains(bot.Character.Id)
                          && BotExpeditionsRules.WantsFamily(bot.Character.Id, config.FamilyPercent))
            // Bots of one expedition end up next to each other, so families mostly form inside an expedition
            .OrderBy(bot => (uint)(bot.Character.Expedition?.Id ?? 0))
            .Select(bot => (bot.Character.Id, bot.Faction))
            .ToList();
        var plan = BotExpeditionsRules.PlanFamily(slots, candidates, config.FamilySizeMin, config.FamilySizeMax);
        if (plan == null)
            return;

        var inviter = online.Find(bot => bot.Character.Id == plan.Value.Inviter);
        var invited = online.Find(bot => bot.Character.Id == plan.Value.Invited);
        if (inviter == null || invited == null)
            return;

        // A family the server still has on record for a bot whose character says it has none would make the join fail every time
        if (FamilyManager.Instance.GetFamilyOfCharacter(invited.Character.Id) != 0
            || (inviter.Character.Family == 0 && FamilyManager.Instance.GetFamilyOfCharacter(inviter.Character.Id) != 0))
        {
            s_familySkip.Add(invited.Character.Id);
            if (inviter.Character.Family == 0)
                s_familySkip.Add(inviter.Character.Id);
            Interlocked.Increment(ref s_familyFailed);
            return;
        }

        var starting = inviter.Character.Family == 0;
        var title = BotExpeditionsLines.Titles[Random.Shared.Next(BotExpeditionsLines.Titles.Count)];

        // Field order of CSFamilyInviteMemberPacket
        inviter.Bot.Send<CSFamilyInviteMemberPacket>(stream =>
        {
            stream.Write(invited.Character.Name);
            stream.Write(title);
        });

        if (invited.Character.Family == 0)
        {
            // Field order of CSFamilyReplyInvitationPacket
            invited.Bot.Send<CSFamilyReplyInvitationPacket>(stream =>
            {
                stream.Write(inviter.Character.Id);
                stream.Write(true); // join
                stream.Write(title);
            });
        }

        if (invited.Character.Family != 0 && invited.Character.Family == inviter.Character.Family)
        {
            Interlocked.Increment(ref starting ? ref s_familiesFormed : ref s_familyJoins);
            Logger.Debug($"Bot {invited.Bot.Name} is now {title} in the family of {inviter.Bot.Name} (family {invited.Character.Family})");
        }
        else
        {
            // Not tried again with these two, one of them is in a state the server does not like
            s_familySkip.Add(invited.Character.Id);
            Interlocked.Increment(ref s_familyFailed);
        }
    }

    /// <summary>
    /// A family with a player online in it gets a bit of small talk from its bots now and then
    /// </summary>
    private static void WatchFamily(DateTime now, uint familyId, FamilyMember[] members, List<Online> online, HashSet<uint> botIds)
    {
        if (!s_familyWatches.TryGetValue(familyId, out var watch))
            s_familyWatches[familyId] = watch = new Watch();

        var config = Config;
        var playerOnline = Array.Exists(members, member => member.Online && !botIds.Contains(member.Id));
        if (!config.Chatter || !config.ExpeditionChat || !playerOnline)
        {
            watch.NextTalkAt = default;
            return;
        }

        var speakers = online.Where(bot => bot.Character.Family == familyId && !bot.Character.IsDead).ToList();
        if (speakers.Count > 0)
            SmallTalk(now, watch, speakers, ChatType.Family, BotExpeditionsLines.FamilyTalk, null);
    }

    #endregion
}
