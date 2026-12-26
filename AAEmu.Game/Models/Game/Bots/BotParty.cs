using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What a bot does for its party</summary>
public enum BotRole
{
    /// <summary>Fights the leader's target</summary>
    Damage,

    /// <summary>Keeps the mobs on itself</summary>
    Tank,

    /// <summary>Keeps the party alive, fights when nobody needs a heal</summary>
    Healer
}

/// <summary>How bots stand around the leader they follow</summary>
public enum BotFormation
{
    /// <summary>All on the leader's heels</summary>
    Close,

    /// <summary>Side by side behind the leader</summary>
    Line,

    /// <summary>A V behind the leader</summary>
    Wedge,

    /// <summary>A ring around the leader</summary>
    Circle,

    /// <summary>A wide V, out of each other's area attacks</summary>
    Spread
}

/// <summary>
/// The decisions of group play that need no game state, so they can be tested on their own
/// </summary>
public static class BotPartyRules
{
    /// <summary>Health in percent up to which a healer heals its party between fights</summary>
    private const int HealthAfterFight = 90;

    /// <summary>
    /// The role a bot's skill trees make it good at, healer for vitalism and tank for defense.
    /// The first tree decides about its gear, and a heal cast with a bow or a greatsword is worth little.
    /// </summary>
    /// <param name="trees">The skill trees, the main one first</param>
    public static BotRole PickRole(IReadOnlyList<AbilityType> trees)
    {
        var main = trees.Count > 0 ? trees[0] : AbilityType.None;
        if (trees.Contains(AbilityType.Love) && main is not (AbilityType.Fight or AbilityType.Adamant or AbilityType.Wild or AbilityType.Vocation))
            return BotRole.Healer;
        if (trees.Contains(AbilityType.Adamant) && main is AbilityType.Fight or AbilityType.Adamant)
            return BotRole.Tank;
        return BotRole.Damage;
    }

    /// <summary>Reads a formation name, case does not matter</summary>
    public static bool TryParseFormation(string text, out BotFormation formation)
    {
        formation = BotFormation.Close;
        if (string.IsNullOrWhiteSpace(text) || char.IsDigit(text.Trim()[0]))
            return false;
        return Enum.TryParse(text.Trim(), true, out formation) && Enum.IsDefined(formation);
    }

    /// <summary>
    /// Where a bot stands relative to its leader
    /// </summary>
    /// <param name="formation">The formation</param>
    /// <param name="index">The bot's place among the followers, from 0. Tanks come first, healers last.</param>
    /// <param name="count">How many followers there are</param>
    /// <param name="spacing">Distance between two bots, in meters</param>
    /// <returns>Meters to the leader's right and meters behind the leader</returns>
    public static (float Right, float Back) FormationOffset(BotFormation formation, int index, int count, float spacing)
    {
        if (index < 0 || count <= 0 || spacing <= 0f)
            return (0f, 0f);

        switch (formation)
        {
            case BotFormation.Line:
                return ((index - (count - 1) / 2f) * spacing, spacing);
            case BotFormation.Wedge:
            case BotFormation.Spread:
            {
                var step = formation == BotFormation.Spread ? spacing * 3f : spacing;
                var row = index / 2 + 1;
                var side = index % 2 == 0 ? -1f : 1f;
                return (side * row * step * 0.8f, row * step);
            }
            case BotFormation.Circle:
            {
                var radius = MathF.Max(spacing * 1.5f, spacing * count / MathF.Tau);
                var angle = MathF.Tau * index / count;
                return (MathF.Cos(angle) * radius, MathF.Sin(angle) * radius);
            }
            default:
                return (0f, 0f);
        }
    }

    /// <summary>
    /// The health a party member has to drop below before a bot of this role heals it. After a fight a healer gets everybody
    /// back on their feet, the others leave that to it.
    /// </summary>
    public static int HealThreshold(BotRole role, int healerBelowPercent, bool isFighting = true)
    {
        if (role != BotRole.Healer)
            return Math.Max(10, healerBelowPercent - 20);
        return isFighting ? healerBelowPercent : Math.Max(healerBelowPercent, HealthAfterFight);
    }

    /// <summary>
    /// Picks who joins the leader of a small party. A tank and a healer come first when the party has none yet,
    /// the other places go to whoever is nearest.
    /// </summary>
    /// <param name="candidates">The bots that could join, the nearest first</param>
    /// <returns>Indexes into <paramref name="candidates"/></returns>
    public static List<int> PickMembers(BotRole leader, IReadOnlyList<BotRole> candidates, int count)
    {
        var all = Enumerable.Range(0, candidates.Count).ToList();
        var healer = leader == BotRole.Healer ? [] : all.Where(index => candidates[index] == BotRole.Healer).Take(1);
        var tank = leader == BotRole.Tank ? [] : all.Where(index => candidates[index] == BotRole.Tank).Take(1);
        return healer.Concat(tank).Concat(all.Where(index => candidates[index] == BotRole.Damage)).Concat(all).Distinct().Take(count).ToList();
    }

    /// <summary>With a tank in the party the others do not open on a mob that nobody is fighting yet</summary>
    public static bool ShouldWaitForTank(bool enabled, BotRole role, bool tankInParty, bool mobFighting)
    {
        return enabled && role != BotRole.Tank && tankInParty && !mobFighting;
    }

    /// <summary>Below this health in percent another tank takes over</summary>
    public const int RelieveTankHealth = 35;

    /// <summary>
    /// A tank taunts a mob that is on somebody else in its party. It leaves the mob to another tank that is well,
    /// and to one whose taunt still works, so that somebody always has a taunt ready.
    /// </summary>
    /// <param name="victim">Role of whoever the mob is on</param>
    /// <param name="victimHealth">Health in percent of whoever the mob is on</param>
    /// <param name="isTaunted">Somebody else's taunt holds the mob right now</param>
    public static bool NeedsTaunt(bool enabled, BotRole role, bool mobOnSelf, bool mobOnPartyMember, BotRole victim = BotRole.Damage, int victimHealth = 100,
        bool isTaunted = false)
    {
        return enabled && role == BotRole.Tank && !mobOnSelf && mobOnPartyMember && !isTaunted
            && (victim != BotRole.Tank || victimHealth < RelieveTankHealth);
    }

    /// <summary>
    /// Whether a damage dealer waits with its next attack, because the mob would turn from the tank to it
    /// </summary>
    /// <param name="aggro">Its own aggro on the mob</param>
    /// <param name="tankAggro">The highest aggro of a tank in its party, 0 when no tank fights the mob</param>
    /// <param name="mobHealth">Health in percent, a mob that is nearly dead is finished off</param>
    public static bool HoldsBack(BotRole role, int aggro, int tankAggro, int mobHealth)
    {
        return role == BotRole.Damage && tankAggro > 0 && mobHealth > 10 && aggro > tankAggro * 0.9f;
    }

    /// <summary>
    /// A healer in a party stops attacking while its mana is low, so that enough is left for heals
    /// </summary>
    public static bool SavesMana(BotRole role, int manaPercent, int reservePercent)
    {
        return role == BotRole.Healer && manaPercent < reservePercent;
    }

    /// <summary>How many parties of bots there should be</summary>
    public static int WantedGroups(int onlineBots, int percent, int size)
    {
        if (onlineBots <= 0 || percent <= 0 || size < 2)
            return 0;
        return onlineBots * Math.Min(100, percent) / 100 / size;
    }

    /// <summary>Whether a bot fits into another bot's party</summary>
    public static bool FitsGroup(int leaderLevel, int level, int levelGap, float distance, float radius, bool sameFaction)
    {
        return sameFaction && Math.Abs(leaderLevel - level) <= levelGap && distance <= radius;
    }

    /// <summary>Tanks stand at the front of the row, healers at its end</summary>
    public static int FormationOrder(BotRole role)
    {
        return role switch
        {
            BotRole.Tank => 0,
            BotRole.Damage => 1,
            _ => 2
        };
    }
}

/// <summary>
/// A bot's part in a party, which covers its role, whom it heals and revives, which mob it takes and where it stands.
/// Used by <see cref="BotSocial"/> and <see cref="BotBrain"/>, inside the brain's tick.
/// </summary>
public class BotParty(Bot bot)
{
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>A tank looks for mobs on its party this far around itself, in meters</summary>
    private const float GuardRadius = 25f;

    /// <summary>How often a tank in a fight looks at what the others have on them</summary>
    private static readonly TimeSpan s_lookInterval = TimeSpan.FromSeconds(1.5);

    private static int s_heals;
    private static int s_revives;
    private static int s_revived;
    private static int s_taunts;
    private static int s_tankPickups;
    private static int s_waits;
    private static int s_heldBack;

    /// <summary>A mob with this many times the health of a bot is worth holding back for</summary>
    private const int LongFight = 5;

    private DateTime _nextLook;
    private BotRole? _roleOverride;
    private BotFormation? _formation;

    /// <summary>Until when this bot leads a party of bots, see <see cref="BotGroups"/></summary>
    public DateTime LeadsGroupUntil { get; set; }

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_heals} heals on others, {s_revives} revives, {s_revived} times revived, {s_taunts} taunts, {s_tankPickups} mobs taken off a party member, " +
        $"{s_waits} times waited for the tank, {s_heldBack} times held back so that the tank keeps a mob. {BotGroups.Diagnostics}";

    public static void CountHeal() => Interlocked.Increment(ref s_heals);
    public static void CountRevive() => Interlocked.Increment(ref s_revives);
    public static void CountRevived() => Interlocked.Increment(ref s_revived);
    public static void CountTaunt() => Interlocked.Increment(ref s_taunts);

    public bool LeadsGroup(DateTime now) => now < LeadsGroupUntil;

    /// <summary>True when the bot has others to look after, as a follower or as the leader of a party of bots</summary>
    public bool IsTogether(DateTime now) => bot.Social.Leader != null || LeadsGroup(now);

    /// <summary>The role the leader gave the bot, or the one its skill trees make it good at</summary>
    public BotRole Role(Character character)
    {
        if (_roleOverride.HasValue)
            return _roleOverride.Value;
        if (!Config.PartyRoles)
            return BotRole.Damage;
        return BotPartyRules.PickRole([character.Ability1, character.Ability2, character.Ability3]);
    }

    public void SetRole(BotRole role) => _roleOverride = role;

    public BotFormation Formation
    {
        get => _formation ?? (BotPartyRules.TryParseFormation(Config.PartyFormation, out var formation) ? formation : BotFormation.Wedge);
        set => _formation = value;
    }

    /// <summary>The other members of the bot's party that are in the world with it</summary>
    public List<Character> Members(Character character)
    {
        var result = new List<Character>();
        var team = TeamManager.Instance.GetActiveTeamByUnit(character.Id);
        if (team?.Members == null)
            return result;

        foreach (var member in team.Members)
        {
            var other = member?.Character;
            if (other == null || other.Id == character.Id || !other.IsOnline || other.ObjId == 0)
                continue;
            if (other.Transform.InstanceId != character.Transform.InstanceId)
                continue;
            result.Add(other);
        }

        return result;
    }

    /// <summary>
    /// Everybody who hears the leader in party or raid chat, in the same order for every bot
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="leader">Who speaks</param>
    /// <param name="wholeRaid">False when only the speaker's own party of a raid hears it</param>
    public static List<BotPartyMember> Listeners(Character character, Character leader, bool wholeRaid)
    {
        var result = new List<BotPartyMember>();
        var team = TeamManager.Instance.GetActiveTeamByUnit(character.Id);
        if (team?.Members == null)
            return result;

        var party = Team.Team.GetParty(team.GetIndex(leader.Id));
        for (var i = 0; i < team.Members.Length; i++)
        {
            var member = team.Members[i]?.Character;
            if (member == null || member.Id == leader.Id || !member.IsOnline || !wholeRaid && Team.Team.GetParty(i) != party)
                continue;

            result.Add(new BotPartyMember(member.Name, BotManager.IsBot(member), RoleOf(member)));
        }

        return result;
    }

    /// <summary>What somebody in a party does for it, for a player their skill trees tell</summary>
    public static BotRole RoleOf(Character member)
    {
        if (!BotManager.IsBot(member))
            return BotPartyRules.PickRole([member.Ability1, member.Ability2, member.Ability3]);
        return BotManager.Instance.GetBot(member.Name)?.Party.Role(member) ?? BotRole.Damage;
    }

    /// <summary>
    /// The health a bot in a party has to drop below before it heals itself
    /// </summary>
    public int SelfHealThreshold(Character character, bool isFighting)
    {
        var ownBelow = Config.HealBelowPercent;
        return Config.PartyHeal ? Math.Max(ownBelow, BotPartyRules.HealThreshold(Role(character), Config.PartyHealBelowPercent, isFighting)) : ownBelow;
    }

    /// <summary>Everybody the bot could heal, itself first</summary>
    public List<(Character Character, BotHealState State)> Patients(Character character, bool inParty)
    {
        var patients = new List<(Character, BotHealState)> { (character, new BotHealState(character.Hpp, 0f, false, Role(character), false)) };
        if (!inParty || !Config.PartyHeal)
            return patients;

        foreach (var member in Members(character))
            patients.Add((member, new BotHealState(member.Hpp, character.GetDistanceTo(member), member.IsDead, RoleOf(member), false)));
        return patients;
    }

    /// <summary>
    /// Whether a tank has to get the bot's target off somebody in the party
    /// </summary>
    public bool NeedsTaunt(Character character, Unit target)
    {
        var victim = target.CurrentTarget as Character;
        return BotPartyRules.NeedsTaunt(Config.PartyTaunt, Role(character), victim?.ObjId == character.ObjId, IsMember(character, target.CurrentTarget),
            victim == null ? BotRole.Damage : RoleOf(victim), victim?.Hpp ?? 100, target is Npc { Taunter: not null });
    }

    /// <summary>
    /// Whether the bot lets the tank get ahead before it goes on. Only against mobs that take a while, the others are dead before it matters.
    /// </summary>
    public bool HoldsBack(Character character, Unit target)
    {
        if (!Config.PartyWatchAggro || target is not Npc npc || npc.MaxHp < character.MaxHp * LongFight || !npc.AggroTable.TryGetValue(character.ObjId, out var own))
            return false;

        var tankAggro = 0;
        foreach (var member in Members(character))
        {
            if (!member.IsDead && RoleOf(member) == BotRole.Tank && npc.AggroTable.TryGetValue(member.ObjId, out var aggro))
                tankAggro = Math.Max(tankAggro, aggro.TotalAggro);
        }

        if (!BotPartyRules.HoldsBack(Role(character), own.TotalAggro, tankAggro, npc.Hpp))
            return false;

        Interlocked.Increment(ref s_heldBack);
        return true;
    }

    /// <summary>The nearest living healer among the others in the party</summary>
    public Character NearestHealer(Character character)
    {
        return Members(character).Where(member => !member.IsDead && RoleOf(member) == BotRole.Healer).MinBy(member => character.GetDistanceTo(member));
    }

    /// <summary>True when somebody else in the party is alive and near enough to help</summary>
    public bool HasCompany(Character character, float range)
    {
        return Members(character).Exists(member => !member.IsDead && character.GetDistanceTo(member) <= range);
    }

    /// <summary>A dead party member in reach of a revive</summary>
    public Character ReviveTarget(Character character, float range)
    {
        if (!Config.PartyRevive)
            return null;

        foreach (var member in Members(character))
        {
            if (member.IsDead && character.GetDistanceTo(member) <= range)
                return member;
        }

        return null;
    }

    /// <summary>True when a living member of the party nearby could revive the bot</summary>
    public bool HasReviver(Character character, float range)
    {
        return Members(character).Exists(member => !member.IsDead && character.GetDistanceTo(member) <= range
            && (BotManager.IsBot(member)
                ? BotManager.Instance.GetBot(member.Name)?.Brain.CanRevive == true
                : BotPartyRules.PickRole([member.Ability1, member.Ability2, member.Ability3]) == BotRole.Healer));
    }

    /// <summary>True when the unit is somebody else in the bot's party</summary>
    public bool IsMember(Character character, BaseUnit unit)
    {
        if (unit is not Character other || other.Id == character.Id)
            return false;
        return TeamManager.Instance.GetActiveTeamByUnit(character.Id)?.Members?.Any(member => member?.Character?.Id == other.Id) == true;
    }

    /// <summary>
    /// What the bot fights for its party. A tank takes the mob that is on somebody else, everyone else takes the
    /// leader's target once the tank has had its chance at it. Without one they help whoever is under attack.
    /// </summary>
    public Unit AssistTarget(Character character, Character leader)
    {
        var role = Role(character);
        var members = Members(character);

        if (role == BotRole.Tank && Config.PartyTaunt && LooseMob(character, members) is { } loose)
        {
            if (!ReferenceEquals(loose, character.CurrentTarget))
                Interlocked.Increment(ref s_tankPickups);
            return loose;
        }

        // While the leader does not fight, or lies dead, somebody else in the party may still have a mob on them
        if (leader.IsDead || !leader.IsInBattle || leader.CurrentTarget is not Unit target)
            return LooseMob(character, members);

        if (target is Npc mob && BotPartyRules.ShouldWaitForTank(Config.PartyWaitForTank, role,
                members.Exists(member => RoleOf(member) == BotRole.Tank), mob.IsInBattle))
        {
            Interlocked.Increment(ref s_waits);
            return null;
        }

        return target;
    }

    /// <summary>
    /// The mob a tank turns to in the middle of a fight. The one it fights is on the tank already and another one is on
    /// somebody else in the party.
    /// </summary>
    /// <returns>Null when the tank stays with the one it has</returns>
    public Npc TankTarget(Character character, Unit target, DateTime now)
    {
        if (now < _nextLook || !Config.PartyTaunt || !IsTogether(now) || target.CurrentTarget?.ObjId != character.ObjId)
            return null;

        _nextLook = now + s_lookInterval;
        if (Role(character) != BotRole.Tank)
            return null;

        var loose = LooseMob(character, Members(character));
        if (loose != null)
            Interlocked.Increment(ref s_tankPickups);
        return loose;
    }

    /// <summary>The nearest mob that is on somebody else in the party</summary>
    private static Npc LooseMob(Character character, List<Character> members)
    {
        Npc loose = null;
        var looseDistance = float.MaxValue;
        foreach (var npc in WorldManager.GetAround<Npc>(character, GuardRadius))
        {
            if (npc.IsDead || npc.CurrentTarget is not Character victim || victim.Id == character.Id || !character.CanAttack(npc))
                continue;
            if (!members.Exists(member => member.Id == victim.Id))
                continue;

            var distance = character.GetDistanceTo(npc);
            if (distance < looseDistance)
            {
                loose = npc;
                looseDistance = distance;
            }
        }

        return loose;
    }

    /// <summary>Where the bot stands relative to the leader it follows, as meters to the right and meters behind</summary>
    public (float Right, float Back) Slot(Character character, Character leader)
    {
        // Bots that go with somebody else in the party leave no gap
        var followers = Members(character).Where(member => member.Id != leader.Id && BotManager.IsBot(member) &&
            ReferenceEquals(BotManager.Instance.GetBot(member.Name)?.Social.Leader, leader)).ToList();
        followers.Add(character);
        followers.Sort((a, b) =>
        {
            var byRole = BotPartyRules.FormationOrder(RoleOf(a)).CompareTo(BotPartyRules.FormationOrder(RoleOf(b)));
            return byRole != 0 ? byRole : a.Id.CompareTo(b.Id);
        });

        return BotPartyRules.FormationOffset(Formation, followers.FindIndex(member => member.Id == character.Id), followers.Count,
            Config.PartyFormationSpacing);
    }

    public void Reset()
    {
        _roleOverride = null;
        _formation = null;
        LeadsGroupUntil = default;
    }
}

/// <summary>
/// Makes small parties out of bots that hunt near each other. One bot leads and keeps hunting or questing,
/// the others follow it and fight what it fights. A party breaks up again after a while.
/// </summary>
public static class BotGroups
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Most characters in a party, with more it is a raid</summary>
    public const int PartySize = 5;

    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(20);
    private static DateTime s_nextUpkeep;
    private static int s_formed;
    private static int s_current;

    public static string Diagnostics => $"Parties of bots: {s_current} now, {s_formed} formed";

    /// <summary>Called from the bot manager's upkeep tick</summary>
    public static void Upkeep(DateTime now)
    {
        if (!Config.BotGroups || now < s_nextUpkeep)
            return;
        s_nextUpkeep = now + s_interval;

        try
        {
            var online = new List<(Bot Bot, Character Character)>();
            foreach (var bot in BotManager.Instance.GetBots())
            {
                if (!bot.IsOnline || bot.IsLeaving)
                    continue;
                var character = bot.Character;
                if (character != null)
                    online.Add((bot, character));
            }

            var leading = online.Count(entry => entry.Bot.Party.LeadsGroup(now)
                                                && TeamManager.Instance.GetActiveTeamByUnit(entry.Character.Id)?.OwnerId == entry.Character.Id);
            s_current = leading;
            var size = Math.Clamp(Config.BotGroupSize, 2, PartySize);
            if (leading >= BotPartyRules.WantedGroups(online.Count, Config.BotGroupPercent, size))
                return;

            // Bots that hunt on their own and are free to join
            var free = online.Where(entry => IsFree(entry.Bot, entry.Character)).ToList();
            if (free.Count < 2)
                return;

            // A few tries at a leader, most bots have nobody suitable near them
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var leader = free[Random.Shared.Next(free.Count)];
                var faction = leader.Character.Faction?.MotherId ?? 0;
                var members = free
                    .Where(entry => entry.Bot != leader.Bot
                                    && entry.Character.Transform.InstanceId == leader.Character.Transform.InstanceId
                                    && BotPartyRules.FitsGroup(leader.Character.Level, entry.Character.Level, Config.BotGroupLevelGap,
                                        leader.Character.GetDistanceTo(entry.Character), Config.BotGroupRadius,
                                        (entry.Character.Faction?.MotherId ?? 0) == faction))
                    .OrderBy(entry => leader.Character.GetDistanceTo(entry.Character))
                    .ToList();
                if (members.Count == 0)
                    continue;

                members = BotPartyRules.PickMembers(leader.Bot.Party.Role(leader.Character),
                    members.ConvertAll(entry => entry.Bot.Party.Role(entry.Character)), size - 1).ConvertAll(index => members[index]);

                Form(now, leader, members);
                return;
            }
        }
        catch (Exception e)
        {
            Logger.Warn(e, "Bot groups: upkeep failed");
        }
    }

    private static bool IsFree(Bot bot, Character character)
    {
        return bot.Brain.Grind && !character.IsDead && !character.IsInDuel && character.Level >= Config.BotGroupMinLevel
               && bot.Social.Leader == null && !bot.Brain.PackRunner.IsBusy && !bot.Brain.Outing.IsBusy
               && TeamManager.Instance.GetActiveTeamByUnit(character.Id) == null;
    }

    private static void Form(DateTime now, (Bot Bot, Character Character) leader, List<(Bot Bot, Character Character)> members)
    {
        var minutes = Math.Max(1, Config.BotGroupMinutesMin);
        minutes = Random.Shared.Next(minutes, Math.Max(minutes, Config.BotGroupMinutesMax) + 1);
        leader.Bot.Party.LeadsGroupUntil = now + TimeSpan.FromMinutes(minutes);

        foreach (var member in members)
            Join(leader.Bot, member.Bot);

        if (TeamManager.Instance.GetActiveTeamByUnit(leader.Character.Id) == null)
        {
            leader.Bot.Party.LeadsGroupUntil = default;
            return;
        }

        Interlocked.Increment(ref s_formed);
        Logger.Info($"Bot groups: {leader.Bot.Name} leads {string.Join(", ", members.Select(member => member.Bot.Name))} for {minutes} minutes");
    }

    /// <summary>
    /// Takes a bot into the party of another one. The leader invites and the member accepts in one step.
    /// A full party becomes a raid first.
    /// </summary>
    public static void Join(Bot leader, Bot member)
    {
        var owner = leader.Character;
        var guest = member.Character;
        if (owner == null || guest == null)
            return;

        var teamId = Invite(leader, guest);
        member.Send<CSReplyToJoinTeamPacket>(stream =>
        {
            stream.Write(teamId);
            stream.Write(true); // is party
            stream.Write(owner.Id);
            stream.Write(false); // is reject
            stream.Write(guest.Name);
            stream.Write(false); // is area invite
        });
    }

    /// <summary>
    /// Invites somebody into the party of a bot. A player gets the usual window to accept it.
    /// </summary>
    /// <returns>The team they are invited to, 0 while there is none yet</returns>
    public static uint Invite(Bot leader, Character guest)
    {
        var owner = leader.Character;

        // Each stream is written in the field order of its packet
        var team = TeamManager.Instance.GetActiveTeamByUnit(owner.Id);
        var teamId = team?.Id ?? 0u;
        if (team is { IsParty: true } && team.MembersCount() >= PartySize)
            leader.Send<CSConvertToRaidTeamPacket>(stream => stream.Write(teamId));

        leader.Send<CSInviteToTeamPacket>(stream =>
        {
            stream.Write(teamId);
            stream.Write(true); // is party
            stream.Write(guest.Name);
        });
        return teamId;
    }
}
