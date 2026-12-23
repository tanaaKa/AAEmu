using AAEmu.Game.Scripts.Commands;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotCmdTests
{
    [Test]
    public async Task WithoutZeros_CountersThatCountNothing_AreLeftOut()
    {
        var text = "93 heals on others, 0 revives, 0 taunts, 278 mobs taken off a party member";

        await Assert.That(BotCmd.WithoutZeros(text)).IsEqualTo("93 heals on others, 278 mobs taken off a party member");
    }

    [Test]
    public async Task WithoutZeros_BracketsWithCommas_StayInOnePiece()
    {
        var text = "258 planted of 258 tries (0 refused), 0 feed given, held back: 252 no place";

        await Assert.That(BotCmd.WithoutZeros(text)).IsEqualTo("258 planted of 258 tries (0 refused), held back: 252 no place");
    }

    [Test]
    public async Task WithoutZeros_NumbersWithADecimalPoint_AreNotCut()
    {
        await Assert.That(BotCmd.WithoutZeros("movement 23.0 ms of 100. PvP: off")).IsEqualTo("movement 23.0 ms of 100, PvP: off");
    }

    [Test]
    public async Task WithoutZeros_NothingCounted_SaysSo()
    {
        await Assert.That(BotCmd.WithoutZeros("0 queued, 0 joined, stacks thrown out: 0")).IsEqualTo("nothing yet");
    }
}
