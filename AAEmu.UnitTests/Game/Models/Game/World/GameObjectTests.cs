using System.Reflection;
using AAEmu.Game.Core.Managers.Id;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Utils;

namespace AAEmu.UnitTests.Game.Models.Game.World;

public class GameObjectTests
{
    private static bool IsFree(uint objId)
    {
        const uint firstId = 0x00000100;
        var freeIds = typeof(IdManager).GetField("_freeIds", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ObjectIdManager.Instance);
        return !(bool)freeIds.GetType().GetMethod("Get", [typeof(int)]).Invoke(freeIds, [(int)(objId - firstId)]);
    }

    [Test]
    public async Task ReleaseObjId_CalledTwice_LeavesTheIdToItsNextOwner()
    {
        var npc = new Npc { ObjId = ObjectIdManager.Instance.GetNextId(), Transform = null };

        npc.ReleaseObjId();
        var freeAfterFirst = IsFree(npc.ObjId);
        // The next owner takes the id
        var freeIds = typeof(IdManager).GetField("_freeIds", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ObjectIdManager.Instance);
        freeIds.GetType().GetMethod("Set", [typeof(int)]).Invoke(freeIds, [(int)(npc.ObjId - 0x00000100)]);
        npc.ReleaseObjId();

        await Assert.That(freeAfterFirst).IsTrue();
        await Assert.That(IsFree(npc.ObjId)).IsFalse();
    }

    [Test]
    public async Task ReleaseObjId_AfterANewId_FreesTheNewOne()
    {
        var npc = new Npc { ObjId = ObjectIdManager.Instance.GetNextId(), Transform = null };
        npc.ReleaseObjId();
        npc.ObjId = ObjectIdManager.Instance.GetNextId();

        npc.ReleaseObjId();

        await Assert.That(IsFree(npc.ObjId)).IsTrue();
    }

    [Test]
    public async Task Show_DeletedDoodad_StaysHidden()
    {
        var doodad = new Doodad();
        doodad.Delete();

        doodad.Show();
        doodad.Spawn();

        await Assert.That(doodad.IsVisible).IsFalse();
        await Assert.That(doodad.IsDeleted).IsTrue();
        await Assert.That(doodad.Region).IsNull();
    }
}
