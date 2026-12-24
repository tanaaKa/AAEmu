using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;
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
    [Arguments(0)]
    [Arguments(100)]
    public async Task ManaPercent_NoManaAtAll_IsTheGivenAnswer(int whenNone)
    {
        await Assert.That(BotBrain.ManaPercent(new CharacterWithMana(0), whenNone)).IsEqualTo(whenNone);
    }
}
