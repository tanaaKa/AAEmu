using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Three skill trees that work together, and what they make of a bot
/// </summary>
/// <param name="Role">What the bot does in a party</param>
/// <param name="Main">The tree it starts with, which decides about its armor</param>
/// <param name="Second">The tree it takes at level 5, the one its role needs most</param>
/// <param name="Third">The tree it takes at level 10</param>
/// <param name="Weight">How common it is among the bots with the same main tree</param>
public sealed record BotBuild(BotRole Role, AbilityType Main, AbilityType Second, AbilityType Third, int Weight);

/// <summary>What a heal is good for</summary>
public enum BotHealKind
{
    /// <summary>For whoever needs it most</summary>
    Direct,

    /// <summary>Works over some seconds, so it is not cast on somebody who still has it</summary>
    OverTime,

    /// <summary>Reaches everybody around the caster, for when several are hurt</summary>
    Area,

    /// <summary>Instant and with a long cooldown, kept for somebody who is about to die</summary>
    Emergency,

    /// <summary>Only ever heals the caster</summary>
    Own
}

/// <summary>Somebody a healer looks at</summary>
/// <param name="Health">Health in percent</param>
/// <param name="Distance">Meters to the healer, 0 for the healer itself</param>
/// <param name="HasBuff">The heal over time that is about to be cast is still on them</param>
public readonly record struct BotHealState(int Health, float Distance, bool Dead, BotRole Role, bool HasBuff);

/// <summary>A skill or a passive that a bot could spend a point on</summary>
/// <param name="Needs">Level of the tree for a skill, points spent in the tree for a passive</param>
/// <param name="Useful">False for a skill the bot never casts</param>
/// <param name="HoldsAggro">A passive that keeps mobs on its owner, a tank learns it as early as it can</param>
public readonly record struct BotLesson(uint Id, AbilityType Tree, bool Passive, int Needs, bool Useful = true, bool HoldsAggro = false);

/// <summary>
/// Which skill trees go together, what a bot learns first and whom it heals. No game state is needed, so all of it can be tested.
/// </summary>
public static class BotBuildRules
{
    /// <summary>Below this health in percent somebody gets the heal that is kept for emergencies</summary>
    public const int EmergencyHealth = 45;

    /// <summary>A tank counts as this much more hurt than it is, because the next hit goes to it as well</summary>
    public const int TankFirst = 10;

    /// <summary>So many skills of the other two trees come before the passives of the main one</summary>
    private const int EarlySkills = 4;

    private static readonly BotBuild[] s_builds =
    [
        new(BotRole.Tank, AbilityType.Adamant, AbilityType.Fight, AbilityType.Will, 70),
        new(BotRole.Tank, AbilityType.Adamant, AbilityType.Fight, AbilityType.Love, 30),
        new(BotRole.Tank, AbilityType.Fight, AbilityType.Adamant, AbilityType.Will, 30),
        new(BotRole.Damage, AbilityType.Fight, AbilityType.Vocation, AbilityType.Will, 45),
        new(BotRole.Damage, AbilityType.Fight, AbilityType.Will, AbilityType.Illusion, 25),
        new(BotRole.Healer, AbilityType.Illusion, AbilityType.Love, AbilityType.Will, 50),
        new(BotRole.Damage, AbilityType.Illusion, AbilityType.Magic, AbilityType.Death, 50),
        new(BotRole.Healer, AbilityType.Will, AbilityType.Love, AbilityType.Magic, 40),
        new(BotRole.Healer, AbilityType.Will, AbilityType.Love, AbilityType.Romance, 40),
        new(BotRole.Damage, AbilityType.Will, AbilityType.Magic, AbilityType.Death, 20),
        new(BotRole.Damage, AbilityType.Death, AbilityType.Magic, AbilityType.Will, 60),
        new(BotRole.Damage, AbilityType.Death, AbilityType.Magic, AbilityType.Illusion, 40),
        new(BotRole.Damage, AbilityType.Wild, AbilityType.Vocation, AbilityType.Will, 60),
        new(BotRole.Damage, AbilityType.Wild, AbilityType.Will, AbilityType.Illusion, 40),
        new(BotRole.Damage, AbilityType.Magic, AbilityType.Death, AbilityType.Will, 40),
        new(BotRole.Damage, AbilityType.Magic, AbilityType.Illusion, AbilityType.Death, 30),
        new(BotRole.Damage, AbilityType.Magic, AbilityType.Illusion, AbilityType.Will, 30),
        new(BotRole.Damage, AbilityType.Vocation, AbilityType.Fight, AbilityType.Will, 60),
        new(BotRole.Damage, AbilityType.Vocation, AbilityType.Wild, AbilityType.Will, 40),
        new(BotRole.Healer, AbilityType.Romance, AbilityType.Love, AbilityType.Will, 50),
        new(BotRole.Healer, AbilityType.Romance, AbilityType.Love, AbilityType.Magic, 50),
        new(BotRole.Healer, AbilityType.Love, AbilityType.Magic, AbilityType.Will, 60),
        new(BotRole.Healer, AbilityType.Love, AbilityType.Will, AbilityType.Romance, 20),
        new(BotRole.Healer, AbilityType.Love, AbilityType.Will, AbilityType.Illusion, 20)
    ];

    // How many of a hundred new bots start with a tree. With the builds above about one in five is a tank and one in five a healer.
    private static readonly (AbilityType Tree, int Weight)[] s_mains =
    [
        (AbilityType.Fight, 17), (AbilityType.Adamant, 15), (AbilityType.Love, 18), (AbilityType.Illusion, 5), (AbilityType.Wild, 14),
        (AbilityType.Magic, 13), (AbilityType.Vocation, 9), (AbilityType.Death, 9)
    ];

    public static IReadOnlyList<BotBuild> Builds => s_builds;

    /// <summary>What a role is called in the log</summary>
    public static string NameOf(BotRole role) => role == BotRole.Damage ? "damage dealer" : role.ToString().ToLowerInvariant();

    /// <summary>The first tree of a new bot</summary>
    /// <param name="lot">A number from 0 to 99</param>
    public static AbilityType PickMain(int lot)
    {
        foreach (var (tree, weight) in s_mains)
        {
            if (lot < weight)
                return tree;
            lot -= weight;
        }

        return s_mains[0].Tree;
    }

    /// <summary>
    /// The build for a bot. One that has most of its trees already comes first, among equals the lot decides.
    /// </summary>
    /// <param name="trees">The trees the bot has, the main one first</param>
    /// <param name="lot">A number from 0 to 99, always the same for one bot</param>
    /// <returns>Null for a main tree without a build</returns>
    public static BotBuild PickBuild(IReadOnlyList<AbilityType> trees, int lot)
    {
        if (trees.Count == 0)
            return null;

        var fitting = s_builds.Where(build => build.Main == trees[0])
            .GroupBy(build => trees.Skip(1).Count(tree => tree == build.Second || tree == build.Third))
            .OrderByDescending(group => group.Key).FirstOrDefault()?.ToList();
        if (fitting == null)
            return null;

        var left = Math.Clamp(lot, 0, 99) * fitting.Sum(build => build.Weight) / 100;
        foreach (var build in fitting)
        {
            if (left < build.Weight)
                return build;
            left -= build.Weight;
        }

        return fitting[^1];
    }

    /// <summary>
    /// Whether the trees of a bot work together as they are
    /// </summary>
    /// <param name="trees">The trees the bot has, the main one first</param>
    /// <param name="wanted">How many trees a character of its level has</param>
    public static bool IsSound(IReadOnlyList<AbilityType> trees, int wanted)
    {
        if (trees.Count < wanted)
            return false;
        if (trees.Count < 2)
            return true;

        // Any robe with a staff can heal, whatever else it knows
        if (BotPartyRules.PickRole(trees) == BotRole.Healer && trees.All(IsForCasters))
            return true;
        return s_builds.Any(build => build.Main == trees[0] && trees.Skip(1).All(tree => tree == build.Second || tree == build.Third));
    }

    private static bool IsForCasters(AbilityType tree)
    {
        return tree is AbilityType.Love or AbilityType.Will or AbilityType.Romance or AbilityType.Illusion or AbilityType.Magic or AbilityType.Death;
    }

    /// <summary>
    /// The trees that go and the ones that come to make a build out of what a bot has
    /// </summary>
    /// <returns>One pair for each change, the old tree is None where a place is still free</returns>
    public static List<(AbilityType Old, AbilityType New)> Changes(IReadOnlyList<AbilityType> trees, BotBuild build, int wanted)
    {
        var target = new[] { build.Second, build.Third }.Take(Math.Max(0, wanted - 1)).ToList();
        var leaving = new Queue<AbilityType>(trees.Skip(1).Where(tree => !target.Contains(tree)));
        return target.Where(tree => !trees.Contains(tree)).Select(tree => (leaving.TryDequeue(out var old) ? old : AbilityType.None, tree)).ToList();
    }

    /// <summary>
    /// A swap of one tree that leaves the bot with another build that works
    /// </summary>
    /// <returns>False when no build is only one tree away</returns>
    public static bool PickSwap(IReadOnlyList<AbilityType> trees, int roll, out AbilityType leaving, out AbilityType coming)
    {
        leaving = coming = AbilityType.None;
        if (trees.Count < 3)
            return false;

        var changes = s_builds.Where(build => build.Main == trees[0]).Select(build => Changes(trees, build, 3)).Where(change => change.Count == 1).ToList();
        if (changes.Count == 0)
            return false;

        (leaving, coming) = changes[(int)((uint)roll % (uint)changes.Count)][0];
        return true;
    }

    /// <summary>The tree a bot of a role puts its points in first</summary>
    public static AbilityType RoleTree(BotRole role, IReadOnlyList<AbilityType> trees)
    {
        var wanted = role switch
        {
            BotRole.Healer => AbilityType.Love,
            BotRole.Tank => AbilityType.Adamant,
            _ => AbilityType.None
        };
        return trees.Contains(wanted) ? wanted : trees.Count > 0 ? trees[0] : AbilityType.None;
    }

    /// <summary>
    /// What a bot knows once it has spent its points. The skills of its role come first, then the basics of the other trees,
    /// the passives of its role and what is left. Skills the bot never casts are not learned.
    /// </summary>
    /// <param name="lessons">Everything its trees offer</param>
    /// <param name="treeLevels">The level of each tree</param>
    /// <param name="points">How many points it has in all</param>
    /// <returns>In the order they are learned</returns>
    public static List<BotLesson> Plan(BotRole role, IReadOnlyList<AbilityType> trees, IReadOnlyCollection<BotLesson> lessons,
        IReadOnlyDictionary<AbilityType, int> treeLevels, int points)
    {
        var first = RoleTree(role, trees);
        var skills = lessons.Where(lesson => !lesson.Passive && lesson.Useful && trees.Contains(lesson.Tree)
                && treeLevels.GetValueOrDefault(lesson.Tree) >= lesson.Needs)
            .OrderBy(lesson => lesson.Needs).ThenBy(lesson => lesson.Id).ToList();
        var others = trees.Where(tree => tree != first).ToList();
        var early = others.SelectMany(tree => skills.Where(lesson => lesson.Tree == tree).Take(EarlySkills));
        var passives = lessons.Where(lesson => lesson.Passive).OrderBy(lesson => lesson.Needs).ThenBy(lesson => lesson.Id).ToList();
        var order = skills.Where(lesson => lesson.Tree == first)
            .Concat(passives.Where(lesson => lesson.Tree == first && lesson.HoldsAggro && role == BotRole.Tank))
            .Concat(early)
            .Concat(passives.Where(lesson => lesson.Tree == first))
            .Concat(others.SelectMany(tree => skills.Where(lesson => lesson.Tree == tree)))
            .Concat(others.SelectMany(tree => passives.Where(lesson => lesson.Tree == tree)))
            .Distinct();

        var plan = new List<BotLesson>();
        var spent = new Dictionary<AbilityType, int>();
        foreach (var lesson in order)
        {
            if (plan.Count >= points)
                break;
            if (lesson.Passive && spent.GetValueOrDefault(lesson.Tree) < lesson.Needs)
                continue;

            plan.Add(lesson);
            spent[lesson.Tree] = spent.GetValueOrDefault(lesson.Tree) + 1;
        }

        return plan;
    }

    /// <summary>
    /// Whom a heal goes to
    /// </summary>
    /// <param name="people">The healer itself first, then the others in its party</param>
    /// <param name="selfBelow">Health in percent below which the healer heals itself</param>
    /// <param name="othersBelow">Health in percent below which it heals somebody else</param>
    /// <param name="range">How far the heal reaches, in meters</param>
    /// <returns>Index into <paramref name="people"/>, -1 when nobody needs this heal</returns>
    public static int PickHeal(BotHealKind kind, IReadOnlyList<BotHealState> people, int selfBelow, int othersBelow, float range)
    {
        var best = -1;
        var bestHealth = int.MaxValue;
        var hurt = 0;
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            if (person.Dead || (i > 0 && (kind == BotHealKind.Own || person.Distance > range)))
                continue;

            var health = person.Health - (person.Role == BotRole.Tank && person.Health < 100 ? TankFirst : 0);
            if (health >= (i == 0 ? selfBelow : othersBelow))
                continue;

            hurt++;
            if (kind == BotHealKind.Emergency && person.Health >= EmergencyHealth)
                continue;
            if (kind == BotHealKind.OverTime && person.HasBuff)
                continue;
            if (health >= bestHealth)
                continue;

            best = i;
            bestHealth = health;
        }

        if (kind != BotHealKind.Area)
            return best;

        // Cast on the healer itself and reaches everybody around it. On its own it needs nobody else to be hurt.
        return hurt >= Math.Min(2, people.Count) ? 0 : -1;
    }

    /// <summary>
    /// Whether a hurt bot in a party goes to its healer. Tanks and healers stay where they are, the mobs would only come along.
    /// </summary>
    /// <param name="healerDistance">Meters to the nearest healer, less than 0 when there is none</param>
    public static bool ShouldFallBack(BotRole role, float healerDistance, float near, float far)
    {
        return role == BotRole.Damage && healerDistance >= near && healerDistance <= far;
    }

    /// <summary>
    /// The place next to a healer on the side away from the enemies
    /// </summary>
    public static JVector BehindHealer(JVector healer, IReadOnlyList<JVector> threats, float distance)
    {
        if (threats is not { Count: > 0 })
            return healer;

        var x = healer.X - threats.Average(threat => threat.X);
        var y = healer.Y - threats.Average(threat => threat.Y);
        var length = MathF.Sqrt(x * x + y * y);
        return length < 0.01f ? healer : new JVector(healer.X + x / length * distance, healer.Y + y / length * distance, healer.Z);
    }

    /// <summary>
    /// Whether a way leads close to a mob that has not noticed the bot yet. Walking away from one the bot stands next to is fine.
    /// </summary>
    public static bool LeadsToDanger(JVector from, JVector to, IReadOnlyList<JVector> dangers, float radius)
    {
        if (dangers == null)
            return false;

        var wayX = to.X - from.X;
        var wayY = to.Y - from.Y;
        var lengthSquared = wayX * wayX + wayY * wayY;
        foreach (var danger in dangers)
        {
            var x = danger.X - from.X;
            var y = danger.Y - from.Y;
            var part = lengthSquared > 0f ? Math.Clamp((x * wayX + y * wayY) / lengthSquared, 0f, 1f) : 0f;
            var nearest = MathF.Sqrt((x - part * wayX) * (x - part * wayX) + (y - part * wayY) * (y - part * wayY));
            if (nearest < radius && nearest < MathF.Sqrt(x * x + y * y) - 1f)
                return true;
        }

        return false;
    }
}

/// <summary>
/// Gives bots skill trees that make a tank, a healer or a damage dealer out of them, see <see cref="BotBuildRules"/>
/// </summary>
public static class BotBuilds
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>What the lot that picks a build is for, see <see cref="BotGrowthRules.Lot"/></summary>
    private const int BuildLot = 11;

    private static int s_aligned;
    private static int s_relearned;
    private static List<BotLesson> s_passives;

    /// <summary>For /bot info</summary>
    public static string Diagnostics
    {
        get
        {
            var roles = BotManager.Instance.GetBots().Where(bot => bot.IsOnline && bot.Character != null)
                .GroupBy(bot => bot.Party.Role(bot.Character)).ToDictionary(group => group.Key, group => group.Count());
            return $"{roles.GetValueOrDefault(BotRole.Tank)} tanks, {roles.GetValueOrDefault(BotRole.Healer)} healers and "
                + $"{roles.GetValueOrDefault(BotRole.Damage)} damage dealers online, {s_aligned} bots got other skill trees, {s_relearned} spent their points anew";
        }
    }

    public static void CountRelearned() => Interlocked.Increment(ref s_relearned);

    /// <summary>The trees of a character, the main one first</summary>
    public static List<AbilityType> TreesOf(Character character)
    {
        return new[] { character.Ability1, character.Ability2, character.Ability3 }.Where(tree => tree is not (AbilityType.None or AbilityType.General)).ToList();
    }

    /// <summary>True when the trees of a bot do not add up to a role, or it is due another one</summary>
    public static bool IsDue(Character character)
    {
        return Config.RoleBuilds && character.Ability1 is not (AbilityType.None or AbilityType.General)
            && !BotBuildRules.IsSound(TreesOf(character), BotLeveler.TreeCount(character.Level));
    }

    /// <summary>
    /// Gives a bot the trees of a build with its main tree. New trees get the level of the main one.
    /// </summary>
    /// <param name="level">The level that decides how many trees it has</param>
    /// <returns>How many trees changed</returns>
    public static int Align(Character character, int level)
    {
        var trees = TreesOf(character);
        var wanted = BotLeveler.TreeCount(level);
        if (!Config.RoleBuilds || BotBuildRules.IsSound(trees, wanted) || BotBuildRules.PickBuild(trees, BotGrowthRules.Lot(character.Name, BuildLot)) is not { } build)
            return 0;

        var changes = BotBuildRules.Changes(trees, build, wanted);
        foreach (var (old, tree) in changes)
        {
            character.Abilities.Swap(old, tree);
            var learned = character.Abilities.Abilities[tree];
            learned.Exp = Math.Max(learned.Exp, character.Abilities.Abilities[character.Ability1].Exp);
        }

        if (changes.Count == 0)
            return 0;

        Interlocked.Increment(ref s_aligned);
        Logger.Info($"Bot {character.Name} is now a {BotBuildRules.NameOf(build.Role)} with {character.Ability1}/{character.Ability2}/{character.Ability3}");
        return changes.Count;
    }

    /// <summary>The passives of all trees</summary>
    public static IReadOnlyList<BotLesson> Passives => s_passives ??= SkillManager.Instance.GetPassiveBuffTemplates()
        
        .Select(template => new BotLesson(template.Id, template.AbilityId, true, template.ReqPoints, HoldsAggro: RaisesAggro(template.BuffId))).ToList();

    private static bool RaisesAggro(uint buffId)
    {
        return SkillManager.Instance.GetBuffTemplate(buffId)?.Bonuses.Exists(bonus => bonus.Attribute == UnitAttribute.AggroMul && bonus.Value > 0) == true;
    }

    /// <summary>Whether something a skill puts on its target is on it now</summary>
    public static bool HasBuffOf(BaseUnit unit, SkillTemplate template)
    {
        foreach (var effect in template.Effects)
        {
            if (effect.Template is BuffEffect { Buff: not null } buff && unit.Buffs.CheckBuff(buff.Buff.Id))
                return true;
        }

        return false;
    }
}
