using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.UnitTests.Game.Models.Game.World;

public class WorldInstanceObjectsTests
{
    [Test]
    public async Task RemoveObject_IdBelongsToANewerObject_KeepsTheNewerOne()
    {
        // Arrange two objects, the id of a removed object was given out again before the old object is cleaned up
        var world = new WorldInstance(new WorldTemplate { Name = "test_world" }, 0, true, 0);
        var old = new Npc { ObjId = 500 };
        var newer = new Npc { ObjId = 500 };
        world.AddObject(old);
        world.AddObject(newer);

        // Act
        world.RemoveObject(old);

        // Assert
        await Assert.That(world.GetBaseUnit(500)).IsSameReferenceAs(newer);
        world.RemoveObject(newer);
        await Assert.That(world.GetBaseUnit(500)).IsNull();
    }
}
