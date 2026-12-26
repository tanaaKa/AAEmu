using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.TowerDefs;

/// <summary>
/// Monsters that come down together
/// </summary>
/// <param name="Message">What everybody in the zone reads when it begins</param>
/// <param name="MaxSeconds">It ends by itself after this long, 0 for never</param>
/// <param name="NeedsAll">True when every kind of monster has to be killed as often as asked, false when one kind is enough</param>
/// <param name="Places">Where the monsters come down, on the ground</param>
/// <param name="Targets">How many of each monster have to be killed, by npc id</param>
public sealed record TowerDefWave(string Message, double MaxSeconds, bool NeedsAll, IReadOnlyList<JVector> Places, IReadOnlyDictionary<uint, int> Targets)
{
    /// <summary>The hidden npcs that call the monsters in the original</summary>
    public IReadOnlyList<uint> Callers { get; init; } = [];
}

/// <summary>
/// A rift or another event with waves of monsters, as the game data has it and with its places in the world
/// </summary>
/// <param name="Id">Id in the game data</param>
/// <param name="Title">What players call it</param>
/// <param name="StartHour">Hour of the game day it begins</param>
/// <param name="FirstWaveAfter">Seconds until the first wave</param>
/// <param name="MaxSeconds">It ends after this long at the latest</param>
/// <param name="CentreNpcId">The portal the monsters come through</param>
/// <param name="Centres">Where the portal is, mostly high up in the sky</param>
/// <param name="Level">Highest level of its monsters</param>
public sealed record TowerDefSite(uint Id, string Title, string StartMessage, string EndMessage, float StartHour, double FirstWaveAfter, double MaxSeconds,
    uint CentreNpcId, IReadOnlyList<JVector> Centres, uint ZoneKey, uint ZoneGroupId, int Level, IReadOnlyList<TowerDefWave> Waves)
{
    /// <summary>All places where its monsters come down</summary>
    public IReadOnlyList<JVector> Places { get; } = Waves.SelectMany(wave => wave.Places).Distinct().ToList();

    /// <summary>Everything that only belongs there while it is open, by npc id</summary>
    public IReadOnlySet<uint> Npcs { get; } = Waves.SelectMany(wave => wave.Targets.Keys.Concat(wave.Callers)).Append(CentreNpcId).ToHashSet();

    /// <summary>Monsters that belong to it although no wave asks for them, they come along with the others</summary>
    public IReadOnlyList<uint> Companions { get; set; } = [];
}
