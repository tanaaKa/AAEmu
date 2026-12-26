using System.Collections.Concurrent;
using AAEmu.Commons.Utils;
using AAEmu.Game.Utils;

using Microsoft.Extensions.DependencyInjection;

namespace AAEmu.Game.Core.Managers.Id;

public class QuestIdManager() : IdManager("QuestIdManager", FirstId, LastId, ObjTables, Exclude), IQuestIdManager
{
    private static QuestIdManager _instance;
    private const uint FirstId = 0x00000001;
    private const uint LastId = 0x00FFFFFF;
    private static readonly uint[] Exclude = [];
    private static readonly string[,] ObjTables = { { "quests", "id" } };

    public static QuestIdManager Instance =>
        _instance ??= SingletonContainer.ServiceProvider?.GetService<QuestIdManager>() ?? new QuestIdManager();

    private readonly ConcurrentDictionary<uint, uint> _owners = new();

    /// <summary>
    /// Gets an unused id for a quest of this character
    /// </summary>
    public uint Take(uint ownerId)
    {
        var id = GetNextId();
        _owners[id] = ownerId;
        return id;
    }

    /// <summary>
    /// Keeps an id that was loaded from the database for this character
    /// </summary>
    /// <returns>False when a quest of another character has the same id</returns>
    public bool Claim(uint id, uint ownerId)
    {
        if (_owners.GetOrAdd(id, ownerId) != ownerId)
            return false;

        MarkUsed(id);
        return true;
    }

    /// <summary>
    /// Gives back the id of a quest that ended
    /// </summary>
    public void Release(uint id)
    {
        _owners.TryRemove(id, out _);
        ReleaseId(id);
    }
}
