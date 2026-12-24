using AAEmu.Game.Models.Game.DoodadObj;

namespace AAEmu.Game.Models.Tasks.Doodads;

/// <summary>
/// Shows a doodad that was made some time before
/// </summary>
public class DelayedDoodadSpawnTask(Doodad doodad) : Task
{
    public override void Execute()
    {
        doodad.Spawn();
    }
}
