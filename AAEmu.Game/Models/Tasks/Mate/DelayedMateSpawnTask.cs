using AAEmu.Game.Core.Managers;

namespace AAEmu.Game.Models.Tasks.Mate;

/// <summary>
/// Shows a pet that was called a moment before
/// </summary>
public class DelayedMateSpawnTask(MateManager mateManager, Game.Units.Mate mate) : Task
{
    public override void Execute()
    {
        mateManager.SpawnCalledMate(mate);
    }
}
