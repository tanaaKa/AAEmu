using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotGathererTests
{
    [Test]
    public async Task IsGatherVocation_LoggingGatheringMining_True()
    {
        await Assert.That(BotGatherer.IsGatherVocation((int)ActabilityType.Logging)).IsTrue();
        await Assert.That(BotGatherer.IsGatherVocation((int)ActabilityType.Gathering)).IsTrue();
        await Assert.That(BotGatherer.IsGatherVocation((int)ActabilityType.Mining)).IsTrue();
    }

    [Test]
    public async Task IsGatherVocation_OtherVocations_False()
    {
        await Assert.That(BotGatherer.IsGatherVocation(0)).IsFalse();
        await Assert.That(BotGatherer.IsGatherVocation((int)ActabilityType.Quest)).IsFalse();
        await Assert.That(BotGatherer.IsGatherVocation((int)ActabilityType.Commerce)).IsFalse();
    }

    [Test]
    public async Task IsGatherUse_PlainUseWithAMiningSkill_True()
    {
        await Assert.That(BotGatherer.IsGatherUse("DoodadFuncFakeUse", 13850, (int)ActabilityType.Mining)).IsTrue();
    }

    [Test]
    public async Task IsGatherUse_NamedAsGathering_TrueWhateverTheVocation()
    {
        await Assert.That(BotGatherer.IsGatherUse("DoodadFuncOreMine", 13850, 0)).IsTrue();
    }

    [Test]
    public async Task IsGatherUse_NoSkillOrAnotherVocation_False()
    {
        await Assert.That(BotGatherer.IsGatherUse("DoodadFuncOreMine", 0, (int)ActabilityType.Mining)).IsFalse();
        await Assert.That(BotGatherer.IsGatherUse("DoodadFuncFakeUse", 500, (int)ActabilityType.Quest)).IsFalse();
        await Assert.That(BotGatherer.IsGatherUse("DoodadFuncUse", 500, 0)).IsFalse();
    }
}
