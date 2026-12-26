using System.Numerics;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.World;

public enum AreaSphereTriggerCondition
{
    None = 0,
    TriggerOnceAtAll = 1,
    TriggerOnceInRuntime = 2,
    TriggerEveryNTimeAfter = 3
}

/// <summary>
/// Sphere location data
/// </summary>
public class SphereQuest
{
    private Spheres.Spheres _dbSphere;

    public Spheres.Spheres DbSphere
    {
        get
        {
            if (_dbSphere == null)
            {
                var sphereId = SphereGameData.Instance.GetSphereIdFromQuest(QuestId);
                _dbSphere = SphereGameData.Instance.GetSphere(sphereId);
            }
            return _dbSphere;
        }
        // set => _dbSphere = value;
    }

    public uint ZoneId { get; set; }
    public string WorldId { get; set; }
    public uint QuestId { get; set; }
    public uint ComponentId { get; set; }
    public float Radius { get; set; }
    public JVector Xyz { get; set; } = JVector.Zero;

    public bool Contains(JVector pos)
    {
        return MathUtil.CalculateDistance(Xyz, pos, true) <= Radius;
    }
}

/// <summary>
/// Per user sphere trigger data
/// </summary>
public class SphereQuestTrigger
{
    /// <summary>
    /// Sphere data to check against
    /// </summary>
    public SphereQuest Sphere { get; set; }

    /// <summary>
    /// Owner of this SphereQuestTrigger
    /// </summary>
    public ICharacter Owner { get; set; }

    /// <summary>
    /// Related Quest object
    /// </summary>
    public Quest Quest { get; set; }

    /// <summary>
    /// If set, the player has to be in the sphere together with an NPC of this template Id
    /// </summary>
    public uint NpcTemplate { get; set; }

    /// <summary>
    /// Last location of the Owner
    /// </summary>
    public JVector LastCheckLocation { get; set; } = JVector.Zero;

    /// <summary>
    /// Minimum time needed between checks
    /// </summary>
    public int TickRate { get; set; }

    /// <summary>
    /// Last check time
    /// </summary>
    private DateTime LastTick { get; set; } = DateTime.MinValue;

    /// <summary>
    /// Whether the player and the NPC were both there at the last check
    /// </summary>
    private bool WasThereWithNpc { get; set; }

    /// <summary>
    /// Handle the tick for this SphereQuestTrigger
    /// </summary>
    /// <param name="delta"></param>
    public void Tick(TimeSpan delta)
    {
        if (TickRate > 0 && (DateTime.UtcNow - LastTick).TotalMilliseconds > TickRate)
        {
            var triggerActive = Sphere.DbSphere == null || UnitRequirementsGameData.Instance.CanTriggerSphere(Sphere.DbSphere, (BaseUnit)Owner);

            if (triggerActive)
            {
                var oldInside = false;
                var newInside = false;
                if (NpcTemplate <= 0)
                {
                    // Normal distance check
                    oldInside = Sphere.Contains(LastCheckLocation);
                    newInside = Sphere.Contains(Owner?.Transform?.World?.Position ?? JVector.Zero);
                }
                else
                {
                    // The NPC has to arrive as well, it is no use to be there alone or with somebody else
                    oldInside = WasThereWithNpc;
                    newInside = IsThereWithNpc();
                }

                WasThereWithNpc = NpcTemplate > 0 && newInside;
                if (!oldInside && newInside)
                {
                    QuestManager.Instance.DoOnEnterSphereEvents(Owner, Sphere, LastCheckLocation);
                }
                else if (oldInside && !newInside)
                {
                    QuestManager.Instance.DoOnExitSphereEvents(Owner, Sphere, LastCheckLocation);
                }
            }

            // Somebody who meets the condition while already inside enters at that moment
            if (!triggerActive)
                WasThereWithNpc = false;
            LastCheckLocation = triggerActive ? Owner?.Transform?.World?.Position ?? JVector.Zero : JVector.Zero;
            LastTick = DateTime.UtcNow;
        }
    }

    private bool IsThereWithNpc()
    {
        if (Owner is not Character character || !Sphere.Contains(character.Transform.World.Position))
            return false;

        foreach (var npc in WorldManager.GetAround<Npc>(character, Sphere.Radius * 2f, false))
        {
            if (npc.TemplateId == NpcTemplate && !npc.IsDead && Sphere.Contains(npc.Transform.World.Position))
                return true;
        }

        return false;
    }
}

/// <summary>
/// Global quest starter triggers
/// </summary>
public class SphereQuestStarter
{
    public SphereQuest Sphere { get; set; }
    public uint QuestTemplateId { get; set; }
    public uint SphereId { get; set; }
    public Region Region { get; set; }
}
