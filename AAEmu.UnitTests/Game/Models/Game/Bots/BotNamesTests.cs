using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotNamesTests
{
    [Test]
    public async Task Generate_ManyNames_AreLettersOnlyCapitalisedAndWithinLength()
    {
        var random = new Random(12345);

        for (var i = 0; i < 2000; i++)
        {
            var name = BotNames.Generate(random);

            await Assert.That(name.Length).IsBetween(BotNames.MinLength, BotNames.MaxLength);
            await Assert.That(name.All(char.IsAsciiLetter)).IsTrue();
            await Assert.That(char.IsUpper(name[0])).IsTrue();
            await Assert.That(name[1..].All(char.IsLower)).IsTrue();
        }
    }

    [Test]
    public async Task Generate_ManyNames_GivesEnoughVarietyForALargeRoster()
    {
        var random = new Random(1);
        var names = new HashSet<string>();

        for (var i = 0; i < 5000; i++)
            names.Add(BotNames.Generate(random));

        await Assert.That(names.Count).IsGreaterThan(500);
    }
}
