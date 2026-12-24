using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.World.Navigation;

public class PointTreeTests
{
    [Test]
    public async Task Nearest_RandomPoints_MatchesLookingAtAllOfThem()
    {
        var random = new Random(3);
        for (var count = 1; count < 700; count += 63)
        {
            // Every tenth point lies on top of another one, as corners in the navigation files do
            var points = new List<JVector>();
            for (var i = 0; i < count; i++)
                points.Add(i % 10 == 9 ? points[random.Next(i)] : RandomPlace(random));
            var tree = new PointTree(points);

            for (var i = 0; i < 200; i++)
            {
                var place = RandomPlace(random);
                var (first, end) = (random.Next(count), random.Next(count + 1));
                var maxDistance = random.NextSingle() * 60f;

                await Assert.That(Distance(points, tree.Nearest(place), place))
                    .IsEqualTo(points.Min(point => (point - place).Length()));

                var candidates = points.Where((point, id) => id >= first && id < end && (point - place).Length() < maxDistance).ToList();
                await Assert.That(Distance(points, tree.Nearest(place, maxDistance, first, end), place))
                    .IsEqualTo(candidates.Count > 0 ? candidates.Min(point => (point - place).Length()) : -1f);
            }
        }
    }

    [Test]
    public async Task Nearest_NoPoints_ReturnsNothing()
    {
        var tree = new PointTree([]);

        await Assert.That(tree.Nearest(JVector.Zero)).IsEqualTo(-1);
    }

    private static float Distance(List<JVector> points, int id, JVector place)
    {
        return id < 0 ? -1f : (points[id] - place).Length();
    }

    private static JVector RandomPlace(Random random)
    {
        return new JVector(random.NextSingle() * 256f, random.NextSingle() * 256f, random.NextSingle() * 40f);
    }
}
