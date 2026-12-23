using AAEmu.Commons.Utils;
using AAEmu.Game.Models.Game.AI.v2.Framework;

using NLog;

namespace AAEmu.Game.Core.Managers;

public class AIManager : Singleton<AIManager>, IAIManager
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private bool _initialized = false;

    private List<NpcAi> _npcAis;
    private object _aiLock;

    public void Initialize()
    {
        if (_initialized)
            return;

        _npcAis = [];
        _aiLock = new object();
        TickManager.Instance.OnTick.Subscribe(Tick, TimeSpan.FromMilliseconds(100), true);

        _initialized = true;
    }

    private static readonly TimeSpan s_listRefresh = TimeSpan.FromMilliseconds(500);
    private NpcAi[] _ticked = [];
    private bool _listChanged;
    private DateTime _listBuiltAt;

    /// <summary>How long one pass over all NPCs took lately, in milliseconds. It is due every 100.</summary>
    public static double TickMs { get; private set; }

    /// <summary>How many NPCs the last pass went over</summary>
    public static int TickedCount { get; private set; }

    /// <summary>How many of them had characters near and ran their behaviour</summary>
    public static int AwakeCount { get; private set; }

    /// <summary>How many NPCs the last pass left for a later one, as no player can see them</summary>
    public static int PutOffCount { get; private set; }

    private static readonly TimeSpan s_watchedRefresh = TimeSpan.FromSeconds(1);
    private HashSet<Models.Game.World.Region> _watched = [];
    private DateTime _watchedBuiltAt;
    private uint _pass;

    /// <summary>
    /// Collects the regions a player can see into, which is two regions out from where the player stands.
    /// </summary>
    private void FindWatchedRegions(DateTime now)
    {
        if (now - _watchedBuiltAt < s_watchedRefresh)
            return;

        _watchedBuiltAt = now;
        var watched = new HashSet<Models.Game.World.Region>();
        foreach (var character in World.WorldManager.Instance.GetAllCharacters())
        {
            if (BotManager.IsBot(character) || character.Region == null)
                continue;

            foreach (var near in character.Region.GetNeighbors())
            {
                if (near == null || !watched.Add(near))
                    continue;

                foreach (var further in near.GetNeighbors())
                    if (further != null)
                        watched.Add(further);
            }
        }

        _watched = watched;
    }

    /// <summary>How many NPCs that left the world were taken off the list since the server started</summary>
    public static long Forgotten { get; private set; }

    public void AddAi(NpcAi ai)
    {
        lock (_aiLock)
        {
            _npcAis.Add(ai);
            _listChanged = true;
        }
    }

    public void Tick(TimeSpan delta)
    {
        // Ticked outside the lock: an NPC that despawns in its tick takes its spawner's lock, and a spawner that is
        // making an NPC holds that one while it waits for this lock in AddAi. Holding both ways round deadlocks.
        // The list is copied only when it changed, and at most twice a second. It used to be copied on every pass,
        // and an NPC that left the world was never taken off it, so it grew with every respawn for as long as the server ran.
        NpcAi[] npcAis;
        var now = DateTime.UtcNow;
        lock (_aiLock)
        {
            if (_listChanged && now - _listBuiltAt >= s_listRefresh)
            {
                Forgotten += _npcAis.RemoveAll(ai => ai.Owner == null);
                _ticked = _npcAis.ToArray();
                _listChanged = false;
                _listBuiltAt = now;
            }

            npcAis = _ticked;
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var gone = 0;
        var awakeBefore = NpcAi.Awake;
        var putOff = 0;
        var divider = (uint)Math.Max(1, Models.AppConfiguration.Instance.World.NpcUnwatchedPassDivider);
        if (divider > 1)
            FindWatchedRegions(now);
        _pass++;
        foreach (var npcai in npcAis)
        {
            try
            {
                var owner = npcai.Owner;
                if (owner == null)
                {
                    gone++;
                    continue;
                }

                if (divider > 1 && owner.AggroTable.IsEmpty && !owner.IsInBattle && !_watched.Contains(owner.Region))
                {
                    if ((owner.ObjId + _pass) % divider != 0)
                    {
                        putOff++;
                        continue;
                    }

                    npcai.Tick(delta * divider);
                    continue;
                }

                npcai.Tick(delta);
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
        }

        // Enough of them left the world to make a new list worth it
        if (gone > 0 && gone * 20 >= npcAis.Length)
        {
            lock (_aiLock)
                _listChanged = true;
        }

        TickedCount = npcAis.Length - gone;
        AwakeCount = (int)(NpcAi.Awake - awakeBefore);
        PutOffCount = putOff;
        TickMs = TickMs * 0.9 + System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds * 0.1;
    }

    public void Stop()
    {
        Logger.Debug($"Stopping AIManager");
        TickManager.Instance.OnTick.UnSubscribe(Tick);
    }
}
