using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotSailorTests
{
    private static BotSeaGrid Sea(int size)
    {
        var grid = new BotSeaGrid(size, size);
        for (var x = 0; x < size; x++)
        for (var y = 0; y < size; y++)
            grid[x, y] = 50;
        return grid;
    }

    private static JVector At(int x, int y)
    {
        var (middleX, middleY) = BotSeaGrid.MiddleOf(x, y);
        return new JVector(middleX, middleY, 100f);
    }

    [Test]
    public async Task FindRoute_OpenSea_LeadsStraightToTheExactPlace()
    {
        var goal = new JVector(1000f, 700f, 100f);

        var route = Sea(40).FindRoute(At(5, 5), goal);

        await Assert.That(route.Count).IsEqualTo(1);
        await Assert.That(route[0]).IsEqualTo(goal);
    }

    [Test]
    public async Task FindRoute_IslandBetween_GoesAroundIt()
    {
        var grid = Sea(40);
        for (var y = 0; y < 30; y++)
            grid[20, y] = 0;

        var start = At(5, 10);
        var route = grid.FindRoute(start, At(35, 10));

        await Assert.That(route).IsNotNull();
        await Assert.That(route.Count).IsGreaterThan(1);
        var from = start;
        foreach (var corner in route)
        {
            await Assert.That(grid.IsOpen(from, corner)).IsTrue();
            from = corner;
        }
    }

    [Test]
    public async Task FindRoute_SeaCutInTwo_FindsNone()
    {
        var grid = Sea(40);
        for (var y = 0; y < 40; y++)
            grid[20, y] = 0;

        await Assert.That(grid.FindRoute(At(5, 10), At(35, 10))).IsNull();
    }

    [Test]
    public async Task FindRoute_BerthInAShallowSquareNextToDeepWater_EndsAtTheBerth()
    {
        var grid = Sea(40);
        for (var y = 0; y < 40; y++)
            grid[35, y] = 3;

        var berth = At(35, 10);
        var route = grid.FindRoute(At(5, 10), berth);

        await Assert.That(route).IsNotNull();
        await Assert.That(route[^1]).IsEqualTo(berth);
    }

    [Test]
    public async Task Block_SquareOnTheWay_IsNoLongerOpen()
    {
        var grid = Sea(40);
        await Assert.That(grid.IsOpen(At(5, 10), At(35, 10))).IsTrue();

        var place = At(20, 10);
        grid.Block(place.X, place.Y);

        await Assert.That(grid.IsSafe(20, 10)).IsFalse();
        await Assert.That(grid.IsOpen(At(5, 10), At(35, 10))).IsFalse();
    }

    [Test]
    public async Task WantedSpeed_BendAndBerth_IsSlower()
    {
        var straight = BotSailorRules.WantedSpeed(0f, 500f, false, 12f);

        await Assert.That(straight).IsEqualTo(12f);
        await Assert.That(BotSailorRules.WantedSpeed(-50f, 500f, false, 12f)).IsLessThan(straight / 2f);
        await Assert.That(BotSailorRules.WantedSpeed(0f, 9f, true, 12f)).IsLessThan(2f);
    }

    [Test]
    public async Task Throttle_FastSlowAndAlmostRight_PushesBrakesAndWaits()
    {
        await Assert.That((int)BotSailorRules.Throttle(0f, 12f)).IsEqualTo(127);
        await Assert.That((int)BotSailorRules.Throttle(10f, 1f)).IsEqualTo(-127);
        await Assert.That((int)BotSailorRules.Throttle(5f, 4.8f)).IsEqualTo(0);
    }

    [Test]
    public async Task Rudder_GoalOnEitherSide_TurnsTowardsIt()
    {
        // The game turns a ship to the right with a positive rudder
        await Assert.That((int)BotSailorRules.Rudder(40f, 0f)).IsEqualTo(-127);
        await Assert.That((int)BotSailorRules.Rudder(-40f, 0f)).IsEqualTo(127);
        await Assert.That((int)BotSailorRules.Rudder(320f, 0f)).IsEqualTo(127);
        await Assert.That((int)BotSailorRules.Rudder(0f, 0f)).IsEqualTo(0);
    }

    [Test]
    public async Task Rudder_AlreadyTurningFast_LetsGoEarly()
    {
        await Assert.That((int)BotSailorRules.Rudder(5f, 6f)).IsGreaterThan(0);
    }

    [Test]
    [Arguments(95f, 0f, true)]
    [Arguments(50f, 0f, false)]
    [Arguments(115f, 10f, true)]
    [Arguments(200f, 0f, false)]
    public async Task IsPassed_NearOrJustBehindTheCorner_IsTrue(float x, float y, bool expected)
    {
        var isPassed = BotSailorRules.IsPassed(new JVector(x, y, 0f), new JVector(100f, 0f, 0f), new JVector(0f, 0f, 0f), 10f);

        await Assert.That(isPassed).IsEqualTo(expected);
    }
}
