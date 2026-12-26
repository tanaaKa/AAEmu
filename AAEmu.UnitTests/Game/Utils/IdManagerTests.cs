using AAEmu.Game.Core.Managers.Id;
using AAEmu.Game.Utils;

namespace AAEmu.UnitTests.Game.Utils;

public class IdManagerTests
{
    private class FilledIdManager(params uint[] used) : IdManager("Test", 1, 1000, new[,] { { "", "" } }, [])
    {
        protected override uint[] ExtractUsedObjectIdTable() => used;

        public void Mark(uint id) => MarkUsed(id);
    }

    [Test]
    public async Task GetNextId_DatabaseHasAnIdTwice_UsedIdsStayTaken()
    {
        var ids = new FilledIdManager(1, 2, 2, 4);
        ids.Initialize();

        await Assert.That(ids.GetNextId()).IsEqualTo(3u);
        await Assert.That(ids.GetNextId()).IsEqualTo(5u);
    }

    [Test]
    [Arguments(1u, 2u, 3u)]
    [Arguments(2u, 1u, 3u)]
    [Arguments(9u, 1u, 2u)]
    public async Task MarkUsed_FreeId_IsNotHandedOut(uint marked, uint first, uint second)
    {
        var ids = new FilledIdManager();
        ids.Initialize();

        ids.Mark(marked);
        ids.Mark(marked);

        await Assert.That(ids.GetNextId()).IsEqualTo(first);
        await Assert.That(ids.GetNextId()).IsEqualTo(second);
    }

    [Test]
    public async Task Claim_IdOfAnotherCharacter_IsRefusedUntilReleased()
    {
        var ids = new QuestIdManager();
        var id = ids.Take(1);

        await Assert.That(ids.Claim(id, 1)).IsTrue();
        await Assert.That(ids.Claim(id, 2)).IsFalse();

        ids.Release(id);

        await Assert.That(ids.Claim(id, 2)).IsTrue();
        await Assert.That(ids.Take(1)).IsNotEqualTo(id);
    }
}
