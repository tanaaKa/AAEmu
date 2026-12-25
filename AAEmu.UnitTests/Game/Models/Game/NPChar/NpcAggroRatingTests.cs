using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.UnitTests.Game.Models.Game.NPChar;

public class NpcAggroRatingTests
{
    [Test]
    public async Task GetAggroRatingInPercent_FourFighters_RanksTheHardestHitterFirst()
    {
        // Arrange
        var npc = new Npc();
        for (var i = 1u; i <= 4; i++)
        {
            var aggro = new Aggro(new Unit { ObjId = i });
            aggro.AddAggro(AggroKind.Damage, (int)i * 100);
            npc.AggroTable[i] = aggro;
        }

        // Act & Assert
        await Assert.That(npc.GetAggroRatingInPercent(4)).IsEqualTo(0f);
        await Assert.That(npc.GetAggroRatingInPercent(3)).IsEqualTo(25f);
        await Assert.That(npc.GetAggroRatingInPercent(1)).IsEqualTo(75f);
        await Assert.That(npc.GetAggroRatingInPercent(9)).IsEqualTo(100f);
    }
}
