using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Plots;
using AAEmu.Game.Models.Game.Skills.Plots.Tree;
using AAEmu.Game.Models.Game.Skills.Plots.Type;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

public class PlotConditionTests
{
    private static PlotState CreateState(int value)
    {
        var state = new PlotState(null, null, null, null, null, null);
        state.Variables[2] = value;
        return state;
    }

    [Test]
    [Arguments(null, null, false)]
    [Arguments(5, null, true)]
    [Arguments(null, 5, true)]
    [Arguments(5, 1, true)]
    [Arguments(1, 5, false)]
    public async Task Check_Variable_UsesThePlotOfTheSkillFirst(int? ofSkill, int? ofCaster, bool expected)
    {
        var condition = new PlotCondition { Kind = PlotConditionType.Variable, Param1 = 2, Param2 = 1, Param3 = 5 };
        var caster = new Unit { ActivePlotState = ofCaster is { } a ? CreateState(a) : null };
        var skill = new Skill { ActivePlotState = ofSkill is { } b ? CreateState(b) : null };

        var result = condition.Check(caster, null, caster, null, null, skill);

        await Assert.That(result).IsEqualTo(expected);
    }
}
