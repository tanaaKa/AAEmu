using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Housing;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;
namespace AAEmu.Game.Core.Packets.C2G;

public class CSChangeTargetPacket() : GamePacket(CSOffsets.CSChangeTargetPacket, 1)
{
    private static int s_leftovers;

    public override void Read(PacketStream stream)
    {
        var targetId = stream.ReadBc();
        Connection
                .ActiveChar
                .CurrentTarget = targetId > 0 ? Connection.ActiveChar.ParentWorld.GetUnit(targetId) : null;

        Connection
            .ActiveChar
            .BroadcastPacket(
                new SCTargetChangedPacket(Connection.ActiveChar.ObjId,
                    Connection.ActiveChar.CurrentTarget?.ObjId ?? 0), true);

        // The rest tells the client about the target, and a bot has none
        if (BotManager.IsBot(Connection.ActiveChar))
            return;

        if (targetId == 0)
        {
            Connection.ActiveChar.SendDebugMessage("Selected nothing");
            return;
        }
        if (Connection.ActiveChar.CurrentTarget == null)
        {
            Connection.ActiveChar.SendDebugMessage($"ObjId: {targetId}, selection not found!");
            // Connection.ActiveChar.ParentWorld.RemoveObject(targetId); // trying to delete the missing object

            // The client still shows something the world no longer holds, most likely a unit whose removal never
            // reached it. It is told again, so the leftover goes away instead of standing there for good.
            if (Connection.ActiveChar.ParentWorld.GetGameObject(targetId) == null)
            {
                Connection.ActiveChar.SendPacket(new SCUnitsRemovedPacket([targetId]));
                if (Interlocked.Increment(ref s_leftovers) <= 50)
                {
                    Logger.Warn($"{Connection.ActiveChar.Name} selected object {targetId} that the world no longer holds, " +
                                $"at {Connection.ActiveChar.Transform.World.Position}, the client was told to remove it");
                }
            }

            return;
        }
        if (Connection.ActiveChar.CurrentTarget is Portal portal)
            Connection.ActiveChar.SendDebugMessage($"ObjId: {targetId}, TemplateId: {portal.TemplateId}\nPos: {portal.Transform}");
        else if (Connection.ActiveChar.CurrentTarget is Npc npc)
        {
            var spawnerId = npc.Spawner != null && npc.Spawner.NpcSpawnerIds.Count > 0
                ? npc.Spawner.NpcSpawnerIds[0]
                : 0u;

            Connection.ActiveChar.SendDebugMessage(string.Format("ObjId: {0}, TemplateId: {1}, Ai: {2}, @{3} SpawnerId: {4} Stance: {6}, Speed: {7:F1}\nPos: {5}",
                targetId,
                npc.TemplateId,
                npc.Ai?.GetType().Name.Replace("AiCharacter", ""),
                npc.Ai?.GetCurrentBehavior()?.GetType().Name.Replace("Behavior", ""), spawnerId,
                npc.Transform,
                npc.CurrentGameStance, npc.BaseMoveSpeed));
        }
        else if (Connection.ActiveChar.CurrentTarget is House house)
            Connection.ActiveChar.SendDebugMessage($"ObjId: {targetId}, HouseId: {house.Id}, Pos: {house.Transform}");
        else if (Connection.ActiveChar.CurrentTarget is Transfer transfer)
            Connection.ActiveChar.SendDebugMessage($"ObjId: {targetId}, Transfer TemplateId: {transfer.TemplateId}\nPos: {transfer.Transform}");
        else if (Connection.ActiveChar.CurrentTarget is Slave slave)
            Connection.ActiveChar.SendDebugMessage($"ObjId: {slave.ObjId}, Slave TemplateId: {slave.TemplateId}, Id: {slave.Id}, Owner: {slave.Summoner?.Name}\nPos: {slave.Transform}");
        else if (Connection.ActiveChar.CurrentTarget is Character character)
            Connection.ActiveChar.SendDebugMessage($"ObjId: {targetId}, CharacterId: {character.Id}, \nPos: {character.Transform.ToFullString(true, true)}");
        else
            Connection.ActiveChar.SendDebugMessage($"ObjId: {targetId}, Pos: {Connection.ActiveChar.CurrentTarget.Transform}, {Connection.ActiveChar.CurrentTarget.Name}");
    }
}
