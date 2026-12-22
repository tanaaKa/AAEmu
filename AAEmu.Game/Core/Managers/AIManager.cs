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

    public void AddAi(NpcAi ai)
    {
        lock (_aiLock)
        {
            _npcAis.Add(ai);
        }
    }

    public void Tick(TimeSpan delta)
    {
        // Ticked outside the lock: an NPC that despawns in its tick takes its spawner's lock, and a spawner that is
        // making an NPC holds that one while it waits for this lock in AddAi. Holding both ways round deadlocks.
        List<NpcAi> npcAis;
        lock (_aiLock)
        {
            npcAis = _npcAis.ToList();
        }

        foreach (var npcai in npcAis)
        {
            try
            {
                if (npcai.Owner != null)
                    npcai.Tick(delta);
            }
            catch (Exception e)
            {
                Logger.Error(e);
            }
        }
    }

    public void Stop()
    {
        Logger.Debug($"Stopping AIManager");
        TickManager.Instance.OnTick.UnSubscribe(Tick);
    }
}
