using System.Diagnostics;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Plots;
using AAEmu.Game.Models.Game.Skills.Plots.Tree;
using AAEmu.Game.Models.Game.Skills.Plots.Type;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

public class PlotTreeTests
{
    private sealed class PlotTestUnit : Unit
    {
        public Action<GamePacket> OnBroadcast { get; set; }

        public override void BroadcastPacket(GamePacket packet, bool self) => OnBroadcast?.Invoke(packet);
    }

    private static PlotNode CreateNode(uint id) => new()
    {
        Event = new PlotEventTemplate
        {
            Id = id,
            SourceUpdateMethodId = (uint)PlotSourceUpdateMethodType.OriginalSource,
            TargetUpdateMethodId = (uint)PlotTargetUpdateMethodType.OriginalSource
        }
    };

    private static PlotNode Connect(PlotNode parent, uint id, PlotNextEvent edge)
    {
        var child = CreateNode(id);
        child.Parent = parent;
        child.ParentNextEvent = edge;
        edge.Event = child.Event;
        parent.Children.Add(child);
        parent.Event.NextEvents.AddLast(edge);
        return child;
    }

    [Test]
    public async Task ExecuteAsync_NextEventComesMuchLater_ShowsTheFirstAtOnce()
    {
        var caster = new PlotTestUnit { ObjId = 1, Hp = 100 };
        var skill = new Skill(new SkillTemplate { Id = 1 });
        var state = new PlotState(caster, new SkillCasterUnit(caster.ObjId), caster, new SkillCastUnitTarget(caster.ObjId), null, skill);
        var watch = Stopwatch.StartNew();
        var shownAfter = new List<long>();
        caster.OnBroadcast = packet =>
        {
            if (packet is CompressedGamePackets)
                shownAfter.Add(watch.ElapsedMilliseconds);
        };
        var root = CreateNode(1);
        Connect(root, 2, new PlotNextEvent { Casting = true, Delay = 1500 });

        await new PlotTree(1) { RootNode = root }.ExecuteAsync(state).WaitAsync(TimeSpan.FromSeconds(20));

        await Assert.That(watch.ElapsedMilliseconds).IsGreaterThanOrEqualTo(1400);
        await Assert.That(shownAfter).IsNotEmpty();
        await Assert.That(shownAfter[0]).IsLessThan(700);
    }
}
