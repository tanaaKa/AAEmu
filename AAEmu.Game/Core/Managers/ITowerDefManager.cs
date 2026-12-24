using AAEmu.Game.Models.Game.TowerDefs;

namespace AAEmu.Game.Core.Managers;

public interface ITowerDefManager : IInitializable
{
    /// <summary>Every rift this server can open</summary>
    IReadOnlyList<TowerDefSite> Sites { get; }

    /// <summary>The rifts that are open</summary>
    IReadOnlyList<TowerDefEvent> Running { get; }

    /// <summary>
    /// Opens a rift now
    /// </summary>
    /// <returns>Null when it is open already or there is no such rift</returns>
    TowerDefEvent Start(uint id);

    /// <summary>
    /// Closes a rift
    /// </summary>
    /// <returns>False when it is not open</returns>
    bool Stop(uint id);
}
