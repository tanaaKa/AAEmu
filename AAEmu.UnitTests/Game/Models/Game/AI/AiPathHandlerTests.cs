using AAEmu.Game.Models.Game.AI.v2.Controls;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.AI;

public class AiPathHandlerTests
{
    private static readonly List<AiPathPoint> s_route =
    [
        new AiPathPoint { Position = JVector.Zero, Action = AiPathPointAction.Speed, Param = "2" },
        new AiPathPoint { Position = new JVector(100f, 100f, 10f) },
        new AiPathPoint { Position = new JVector(140f, 100f, 10f) },
        new AiPathPoint { Position = new JVector(140f, 160f, 10f) }
    ];

    [Test]
    [Arguments(80f, 100f, 1)]
    [Arguments(100f, 100f, 1)]
    [Arguments(105f, 104f, 2)]
    [Arguments(139f, 98f, 2)]
    [Arguments(143f, 130f, 3)]
    [Arguments(140f, 200f, 3)]
    public async Task GetFirstPoint_WalkerBesideRoute_ReturnsNextPointAhead(float x, float y, int expected)
    {
        await Assert.That(AiPathHandler.GetFirstPoint(s_route, new JVector(x, y, 10f))).IsEqualTo(expected);
    }

    [Test]
    public async Task GetFirstPoint_WalkerAtEndOfRoute_ReturnsLastPoint()
    {
        await Assert.That(AiPathHandler.GetFirstPoint(s_route, new JVector(140f, 160f, 10f))).IsEqualTo(3);
    }

    [Test]
    public async Task GetFirstPoint_NoPoints_ReturnsZero()
    {
        await Assert.That(AiPathHandler.GetFirstPoint([], new JVector(1f, 1f, 1f))).IsEqualTo(0);
    }

    [Test]
    [Arguments(0.9f, 0f, true)]
    [Arguments(0.9f, 2f, true)]
    [Arguments(0.9f, 5f, false)]
    [Arguments(1.5f, 0f, false)]
    public async Task HasArrived_GroundDiffersFromPoint_IgnoresSmallHeightDifference(float aside, float above, bool expected)
    {
        var point = new JVector(100f, 100f, 10f);

        await Assert.That(AiPathHandler.HasArrived(new JVector(100f + aside, 100f, 10f + above), point, 1.05f)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("AIPath_140_wish_47")]
    [Arguments("AIPath_140_wish_48")]
    [Arguments("AIPath_140_wish_49")]
    [Arguments("AIPath_140_wish_172")]
    public async Task PathFiles_LazyGuardRoutes_AreShipped(string name)
    {
        await Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "Data", "Path", name + ".path"))).IsTrue();
    }
}
