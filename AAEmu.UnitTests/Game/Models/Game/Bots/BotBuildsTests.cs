using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Skills;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotBuildsTests
{
    private static BotHealState Person(int health, float distance = 5f, BotRole role = BotRole.Damage, bool dead = false, bool hasBuff = false) => new(health, distance, dead, role, hasBuff);

    private static List<BotLesson> Lessons(params AbilityType[] trees)
    {
        var lessons = new List<BotLesson>();
        foreach (var tree in trees)
        {
            for (var i = 0; i < 11; i++)
                lessons.Add(new BotLesson((uint)((int)tree * 100 + i), tree, false, 1 + i * 5));
            foreach (var needs in new[] { 2, 4, 6, 7, 8, 9, 10 })
                lessons.Add(new BotLesson((uint)((int)tree * 100 + 50 + needs), tree, true, needs));
        }

        return lessons;
    }

    private static Dictionary<AbilityType, int> Levels(int level, params AbilityType[] trees) => trees.ToDictionary(tree => tree, _ => level);

    [Test]
    public async Task Builds_EveryBuild_HasTheRoleItsTreesGive()
    {
        foreach (var build in BotBuildRules.Builds)
        {
            await Assert.That(BotPartyRules.PickRole([build.Main, build.Second, build.Third])).IsEqualTo(build.Role);
            await Assert.That(new[] { build.Main, build.Second, build.Third }.Distinct().Count()).IsEqualTo(3);
        }
    }

    [Test]
    public async Task PickMain_AHundredBots_HaveAllThreeRoles()
    {
        var roles = new Dictionary<BotRole, int>();
        for (var lot = 0; lot < 100; lot++)
        {
            for (var second = 0; second < 100; second++)
            {
                var role = BotBuildRules.PickBuild([BotBuildRules.PickMain(lot)], second).Role;
                roles[role] = roles.GetValueOrDefault(role) + 1;
            }
        }

        await Assert.That(roles[BotRole.Healer]).IsBetween(1500, 2700);
        await Assert.That(roles[BotRole.Tank]).IsBetween(1500, 2700);
        await Assert.That(roles[BotRole.Damage]).IsGreaterThan(5000);
    }

    [Test]
    public async Task PickBuild_BotHasATreeAlready_KeepsIt()
    {
        for (var lot = 0; lot < 100; lot += 10)
        {
            var build = BotBuildRules.PickBuild([AbilityType.Fight, AbilityType.Vocation], lot);
            await Assert.That(new[] { build.Second, build.Third }).Contains(AbilityType.Vocation);
        }
    }

    [Test]
    public async Task IsSound_TreesThatDoNotFit_AreNot()
    {
        await Assert.That(BotBuildRules.IsSound([AbilityType.Adamant, AbilityType.Fight, AbilityType.Will], 3)).IsTrue();
        await Assert.That(BotBuildRules.IsSound([AbilityType.Adamant, AbilityType.Will, AbilityType.Fight], 3)).IsTrue();
        await Assert.That(BotBuildRules.IsSound([AbilityType.Wild, AbilityType.Love, AbilityType.Adamant], 3)).IsFalse();
        await Assert.That(BotBuildRules.IsSound([AbilityType.Fight, AbilityType.Vocation], 3)).IsFalse();
        await Assert.That(BotBuildRules.IsSound([AbilityType.Love], 1)).IsTrue();
    }

    [Test]
    public async Task Changes_OneTreeWrong_SwapsOnlyThatOne()
    {
        var build = new BotBuild(BotRole.Tank, AbilityType.Adamant, AbilityType.Fight, AbilityType.Will, 1);

        var changes = BotBuildRules.Changes([AbilityType.Adamant, AbilityType.Will, AbilityType.Wild], build, 3);

        await Assert.That(changes).IsEquivalentTo([(AbilityType.Wild, AbilityType.Fight)]);
    }

    [Test]
    public async Task Changes_NewTreeDue_TakesAFreePlace()
    {
        var build = new BotBuild(BotRole.Healer, AbilityType.Love, AbilityType.Will, AbilityType.Romance, 1);

        await Assert.That(BotBuildRules.Changes([AbilityType.Love], build, 2)).IsEquivalentTo([(AbilityType.None, AbilityType.Will)]);
    }

    [Test]
    public async Task PickSwap_SoundBuild_StaysSound()
    {
        List<AbilityType> trees = [AbilityType.Adamant, AbilityType.Fight, AbilityType.Will];

        await Assert.That(BotBuildRules.PickSwap(trees, 7, out var leaving, out var coming)).IsTrue();

        trees[trees.IndexOf(leaving)] = coming;
        await Assert.That(BotBuildRules.IsSound(trees, 3)).IsTrue();
    }

    [Test]
    public async Task Plan_HealerWithVitalismLast_LearnsItsHealsFirst()
    {
        AbilityType[] trees = [AbilityType.Magic, AbilityType.Will, AbilityType.Love];

        var plan = BotBuildRules.Plan(BotRole.Healer, trees, Lessons(trees), Levels(50, trees), 12);

        await Assert.That(plan.Count).IsEqualTo(12);
        await Assert.That(plan.Count(lesson => lesson.Tree == AbilityType.Love && !lesson.Passive)).IsEqualTo(10);
    }

    [Test]
    public async Task Plan_HighLevel_AlsoHasOtherTreesAndPassives()
    {
        AbilityType[] trees = [AbilityType.Adamant, AbilityType.Fight, AbilityType.Will];

        var plan = BotBuildRules.Plan(BotRole.Tank, trees, Lessons(trees), Levels(55, trees), 28);

        await Assert.That(plan.Count).IsEqualTo(28);
        await Assert.That(plan.Count(lesson => lesson.Passive && lesson.Tree == AbilityType.Adamant)).IsGreaterThan(4);
        await Assert.That(plan.Any(lesson => lesson.Tree == AbilityType.Fight)).IsTrue();
        await Assert.That(plan.Any(lesson => lesson.Tree == AbilityType.Will)).IsTrue();
    }

    [Test]
    public async Task Plan_Tank_LearnsWhatHoldsAggroBeforeOtherTrees()
    {
        AbilityType[] trees = [AbilityType.Fight, AbilityType.Adamant, AbilityType.Will];
        var lessons = Lessons(trees);
        lessons.Add(new BotLesson(9999, AbilityType.Adamant, true, 7, HoldsAggro: true));

        var plan = BotBuildRules.Plan(BotRole.Tank, trees, lessons, Levels(34, trees), 9);

        await Assert.That(plan.Any(lesson => lesson.Id == 9999)).IsTrue();
        await Assert.That(plan.FindIndex(lesson => lesson.Id == 9999)).IsGreaterThanOrEqualTo(7);
    }

    [Test]
    public async Task Plan_UselessOrTooHighSkills_AreLeftOut()
    {
        BotLesson[] lessons = [new(1, AbilityType.Fight, false, 1), new(2, AbilityType.Fight, false, 1, false), new(3, AbilityType.Fight, false, 30)];

        var plan = BotBuildRules.Plan(BotRole.Damage, [AbilityType.Fight], lessons, Levels(10, AbilityType.Fight), 7);

        await Assert.That(plan.Select(lesson => lesson.Id)).IsEquivalentTo([1u]);
    }

    [Test]
    public async Task Plan_Passive_ComesOnlyAfterEnoughPointsInItsTree()
    {
        AbilityType[] trees = [AbilityType.Fight, AbilityType.Vocation, AbilityType.Will];
        var spent = new Dictionary<AbilityType, int>();

        foreach (var lesson in BotBuildRules.Plan(BotRole.Damage, trees, Lessons(trees), Levels(55, trees), 28))
        {
            if (lesson.Passive)
                await Assert.That(spent.GetValueOrDefault(lesson.Tree)).IsGreaterThanOrEqualTo(lesson.Needs);
            spent[lesson.Tree] = spent.GetValueOrDefault(lesson.Tree) + 1;
        }
    }

    [Test]
    public async Task PickHeal_SeveralHurt_PicksTheLowestInReach()
    {
        BotHealState[] people = [Person(100, 0f), Person(60), Person(30), Person(10, 80f), Person(0, 3f, dead: true)];

        await Assert.That(BotBuildRules.PickHeal(BotHealKind.Direct, people, 60, 65, 25f)).IsEqualTo(2);
    }

    [Test]
    public async Task PickHeal_TankAlmostAsHurt_GoesFirst()
    {
        BotHealState[] people = [Person(100, 0f), Person(50), Person(55, role: BotRole.Tank)];

        await Assert.That(BotBuildRules.PickHeal(BotHealKind.Direct, people, 60, 65, 25f)).IsEqualTo(2);
    }

    [Test]
    public async Task PickHeal_EveryoneHealthy_PicksNobody()
    {
        BotHealState[] people = [Person(100, 0f), Person(90), Person(100, role: BotRole.Tank)];

        await Assert.That(BotBuildRules.PickHeal(BotHealKind.Direct, people, 60, 65, 25f)).IsEqualTo(-1);
    }

    [Test]
    public async Task PickHeal_HealOverTimeStillOn_GoesToSomebodyElse()
    {
        BotHealState[] people = [Person(100, 0f), Person(40, hasBuff: true), Person(60)];

        await Assert.That(BotBuildRules.PickHeal(BotHealKind.OverTime, people, 60, 65, 25f)).IsEqualTo(2);
    }

    [Test]
    [Arguments(50, -1)]
    [Arguments(30, 1)]
    public async Task PickHeal_EmergencyHeal_IsKeptForTheDying(int health, int expected)
    {
        await Assert.That(BotBuildRules.PickHeal(BotHealKind.Emergency, [Person(100, 0f), Person(health)], 60, 65, 25f)).IsEqualTo(expected);
    }

    [Test]
    public async Task PickHeal_AreaHeal_NeedsTwoHurt()
    {
        await Assert.That(BotBuildRules.PickHeal(BotHealKind.Area, [Person(100, 0f), Person(40), Person(100)], 60, 65, 15f)).IsEqualTo(-1);
        await Assert.That(BotBuildRules.PickHeal(BotHealKind.Area, [Person(100, 0f), Person(40), Person(50)], 60, 65, 15f)).IsEqualTo(0);
        await Assert.That(BotBuildRules.PickHeal(BotHealKind.Area, [Person(40, 0f)], 60, 65, 15f)).IsEqualTo(0);
    }

    [Test]
    [Arguments(BotRole.Damage, 20f, true)]
    [Arguments(BotRole.Damage, 5f, false)]
    [Arguments(BotRole.Damage, 60f, false)]
    [Arguments(BotRole.Damage, -1f, false)]
    [Arguments(BotRole.Tank, 20f, false)]
    [Arguments(BotRole.Healer, 20f, false)]
    public async Task ShouldFallBack_OnlyDamageDealers_GoToAHealerInReach(BotRole role, float distance, bool expected)
    {
        await Assert.That(BotBuildRules.ShouldFallBack(role, distance, 8f, 45f)).IsEqualTo(expected);
    }

    [Test]
    public async Task BehindHealer_EnemiesToTheWest_IsEastOfTheHealer()
    {
        var place = BotBuildRules.BehindHealer(new JVector(10f, 0f, 1f), [new JVector(0f, 0f, 1f)], 2f);

        await Assert.That(MathF.Abs(place.X - 12f)).IsLessThan(0.001f);
        await Assert.That(MathF.Abs(place.Y)).IsLessThan(0.001f);
    }

    [Test]
    [Arguments(20f, 0f, true)]
    [Arguments(20f, 15f, false)]
    [Arguments(-3f, 0f, false)]
    public async Task LeadsToDanger_MobNearTheWay_IsSeen(float x, float y, bool expected)
    {
        await Assert.That(BotBuildRules.LeadsToDanger(new JVector(0f, 0f, 0f), new JVector(30f, 0f, 0f), [new JVector(x, y, 0f)], 12f)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(BotRole.Damage, 90, 3, false)]
    [Arguments(BotRole.Damage, 60, 1, true)]
    [Arguments(BotRole.Tank, 90, 3, true)]
    [Arguments(BotRole.Tank, 90, 1, false)]
    public async Task NeedsDefence_HurtOrATankWithSeveral_ProtectsItself(BotRole role, int health, int enemies, bool expected)
    {
        await Assert.That(BotCombatRules.NeedsDefence(role, health, enemies)).IsEqualTo(expected);
    }
}
