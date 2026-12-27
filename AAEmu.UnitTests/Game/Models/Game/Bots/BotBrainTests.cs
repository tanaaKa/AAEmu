using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills.Plots.Tree;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotBrainTests
{
    private sealed class CharacterWithMana(int maxMp) : Character(new UnitCustomModelParams())
    {
        public int Reads { get; private set; }

        public override int MaxMp
        {
            get
            {
                Reads++;
                return maxMp;
            }
        }
    }

    [Test]
    public async Task ManaPercent_ThreeQuartersLeft_Is75AndReadsTheMaximumOnce()
    {
        var character = new CharacterWithMana(2000) { Mp = 1500 };

        await Assert.That(BotBrain.ManaPercent(character)).IsEqualTo(75);
        await Assert.That(character.Reads).IsEqualTo(1);
    }

    [Test]
    public async Task IsCasting_SkillThatRunsAsAScript_CountsUntilItIsCastOrBroken()
    {
        var brain = new Bot("Casty", 1, 1).Brain;
        var state = new PlotState(null, null, null, null, null, null);
        var character = new CharacterWithMana(100);
        var now = DateTime.UtcNow;

        await Assert.That(brain.IsCasting(character, now)).IsFalse();

        character.ActivePlotState = state;
        await Assert.That(brain.IsCasting(character, now)).IsFalse();

        state.IsCasting = true;
        await Assert.That(brain.IsCasting(character, now)).IsTrue();
        await Assert.That(brain.IsCasting(character, now.AddSeconds(10))).IsTrue();
        await Assert.That(brain.IsCasting(character, now.AddSeconds(20))).IsFalse();

        // The next cast has its own time
        character.ActivePlotState = new PlotState(null, null, null, null, null, null) { IsCasting = true };
        await Assert.That(brain.IsCasting(character, now.AddSeconds(20))).IsTrue();
    }

    [Test]
    [Arguments(0)]
    [Arguments(100)]
    public async Task ManaPercent_NoManaAtAll_IsTheGivenAnswer(int whenNone)
    {
        await Assert.That(BotBrain.ManaPercent(new CharacterWithMana(0), whenNone)).IsEqualTo(whenNone);
    }
}
