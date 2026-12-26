using System.Collections.Concurrent;
using AAEmu.Game.Models.Game.NPChar;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.TowerDefs;

/// <summary>
/// A rift that is open. It counts what is killed and says which monster comes down next, <see cref="Core.Managers.TowerDefManager"/> does the rest.
/// </summary>
public sealed class TowerDefEvent(TowerDefSite site, DateTime startedAt)
{
    private readonly object _lock = new();
    private readonly ConcurrentDictionary<uint, (Npc Npc, JVector Place)> _monsters = new();
    private readonly Dictionary<uint, int> _left = [];
    private readonly Dictionary<JVector, DateTime> _nextCall = [];
    private DateTime _waveAt = startedAt;

    public TowerDefSite Site => site;
    public DateTime StartedAt => startedAt;

    /// <summary>The npcs that show the portal</summary>
    public List<Npc> Centres { get; } = [];

    /// <summary>Index of the wave that is going on, -1 before the first one</summary>
    public int WaveIndex { get; private set; } = -1;

    public TowerDefWave Wave => WaveIndex >= 0 && WaveIndex < site.Waves.Count ? site.Waves[WaveIndex] : null;

    public bool IsOver { get; private set; }

    /// <summary>True when the last wave was beaten</summary>
    public bool IsWon { get; private set; }

    /// <summary>The living monsters it has called</summary>
    public IEnumerable<Npc> Monsters => _monsters.Values.Select(entry => entry.Npc);

    /// <summary>True for a living monster it has called</summary>
    public bool IsMonster(Npc npc) => _monsters.ContainsKey(npc.ObjId);

    /// <summary>What still has to be killed in this wave, by npc id</summary>
    public List<(uint NpcId, int Left)> Goals
    {
        get
        {
            lock (_lock)
                return _left.Select(entry => (entry.Key, entry.Value)).ToList();
        }
    }

    /// <summary>
    /// Goes on to the next wave when it is time
    /// </summary>
    /// <returns>True when a new wave has begun or the event has ended</returns>
    public bool Advance(DateTime now)
    {
        lock (_lock)
        {
            if (IsOver)
                return false;
            if ((now - startedAt).TotalSeconds >= site.MaxSeconds)
            {
                IsOver = true;
                return true;
            }

            var seconds = (now - _waveAt).TotalSeconds;
            var isDone = Wave is { } wave
                ? TowerDefRules.IsWaveOver(_left.Values, wave.NeedsAll, seconds, wave.MaxSeconds)
                : seconds >= site.FirstWaveAfter;
            if (!isDone)
                return false;

            _waveAt = now;
            WaveIndex++;
            _left.Clear();
            if (Wave == null)
            {
                IsOver = true;
                IsWon = true;
                return true;
            }

            foreach (var (npcId, count) in Wave.Targets)
                _left[npcId] = count;
            return true;
        }
    }

    /// <summary>
    /// Ends it before its time
    /// </summary>
    public void Stop()
    {
        lock (_lock)
            IsOver = true;
    }

    /// <summary>
    /// The monster that comes down at a place now
    /// </summary>
    /// <param name="most">Monsters at one place at a time</param>
    /// <param name="pause">Shortest time between two of them</param>
    public uint? NextMonster(JVector place, int most, TimeSpan pause, DateTime now)
    {
        lock (_lock)
        {
            if (IsOver || Wave == null || now < _nextCall.GetValueOrDefault(place))
                return null;

            // Dead ones are taken out as they die, the rest is for those that vanished some other way
            foreach (var (objId, entry) in _monsters)
            {
                if (entry.Npc.IsDead || entry.Npc.ObjId != objId)
                    _monsters.TryRemove(objId, out _);
            }

            if (_monsters.Values.Count(entry => entry.Place.Equals(place)) >= most)
                return null;

            _nextCall[place] = now + pause;
            var next = TowerDefRules.PickNext(_left.Select(entry => (entry.Key, entry.Value, _monsters.Values.Count(monster => monster.Npc.TemplateId == entry.Key))));
            if (next == null && _left.Count > 0 && site.Companions.Count > 0)
                next = site.Companions[Random.Shared.Next(site.Companions.Count)];
            return next;
        }
    }

    public void Add(Npc npc, JVector place)
    {
        _monsters[npc.ObjId] = (npc, place);
    }

    /// <summary>
    /// Counts a monster that was killed
    /// </summary>
    /// <returns>False when it is not one of this event</returns>
    public bool Killed(Npc npc)
    {
        if (!_monsters.TryRemove(npc.ObjId, out _))
            return false;

        lock (_lock)
        {
            if (_left.TryGetValue(npc.TemplateId, out var left) && left > 0)
                _left[npc.TemplateId] = left - 1;
        }

        return true;
    }
}
