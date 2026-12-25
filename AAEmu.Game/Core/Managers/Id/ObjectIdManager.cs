using AAEmu.Commons.Utils;
using AAEmu.Game.Utils;

using Microsoft.Extensions.DependencyInjection;

namespace AAEmu.Game.Core.Managers.Id;

/// <summary>
/// Ids of everything in the world. A client or a running skill may still mean the old object for a moment, so a free id is reused as late as possible.
/// </summary>
public class ObjectIdManager() : IdManager("ObjectIdManager", FirstId, LastId, ObjTables, Exclude, reuseLate: true), IObjectIdManager
{
    private static ObjectIdManager _instance;
    private const uint FirstId = 0x00000100;
    private const uint LastId = 0x00FFFFFE;
    private static readonly uint[] Exclude = [];
    private static readonly string[,] ObjTables = { { } };

    public static ObjectIdManager Instance =>
        _instance ??= SingletonContainer.ServiceProvider?.GetService<ObjectIdManager>() ?? new ObjectIdManager();
}
