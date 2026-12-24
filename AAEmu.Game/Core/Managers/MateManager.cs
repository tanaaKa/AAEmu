using System.Text.RegularExpressions;
using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers.Id;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Skills.Buffs;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Static;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Tasks.Mate;

using NLog;

namespace AAEmu.Game.Core.Managers;

public class MateManager(WorldInstance parentWorldInstance)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private Regex _nameRegex;

    private Dictionary<uint, List<Mate>> _activeMates = []; // ownerId, Mount
    private readonly object _activeMatesLock = new();

    private static readonly TimeSpan s_idReuseDelay = TimeSpan.FromSeconds(30);

    /// <summary>How long the owner's client gets to learn about its pet before the pet appears</summary>
    private static readonly TimeSpan s_spawnDelay = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Frees the ids of a pet that is gone after a while. Freed at once, the next pet called gets the same object id,
    /// and a client told about a new unit with the id of one it was only just told to forget drops out with a packet error.
    /// </summary>
    private static void ReleaseIdsLater(uint objId, uint tlId)
    {
        Task.Delay(s_idReuseDelay).ContinueWith(_ =>
        {
            ObjectIdManager.Instance.ReleaseId(objId);
            if (tlId > 0)
                TlIdManager.Instance.ReleaseId(tlId);
        });
    }

    /// <summary>
    /// A copy of every active pet, the list itself changes on other threads
    /// </summary>
    private List<Mate> AllActiveMates()
    {
        lock (_activeMatesLock)
            return [.. _activeMates.Values.SelectMany(mateList => mateList)];
    }

    private WorldInstance World { get; init; } = parentWorldInstance;

    /// <summary>
    /// Gets active pets
    /// </summary>
    /// <param name="ownerId"></param>
    /// <returns></returns>
    public List<Mate> GetActiveMates(uint ownerId)
    {
        lock (_activeMatesLock)
            return _activeMates.TryGetValue(ownerId, out var mates) ? [.. mates] : [];
    }

    /// <summary>
    /// Gets an active pet by it's TlId
    /// </summary>
    /// <param name="tlId"></param>
    /// <returns></returns>
    public Mate GetActiveMateByTlId(uint tlId)
    {
        return AllActiveMates().FirstOrDefault(mate => mate.TlId == tlId);
    }

    /// <summary>
    /// Gets an active pet by it's ObjId
    /// </summary>
    /// <param name="mateObjId"></param>
    /// <returns></returns>
    public Mate GetActiveMateByMateObjId(uint mateObjId)
    {
        return AllActiveMates().FirstOrDefault(mate => mate.ObjId == mateObjId);
    }

    /// <summary>
    /// Checks if a ObjId is mounted on any of the pets and returns which seat
    /// </summary>
    /// <param name="objId"></param>
    /// <param name="attachPoint"></param>
    /// <returns></returns>
    public Mate GetIsMounted(uint objId, out AttachPointKind attachPoint)
    {
        attachPoint = AttachPointKind.System;
        foreach (var mate in AllActiveMates())
            foreach (var ati in mate.Passengers.Where(ati => ati.Value._objId == objId))
            {
                attachPoint = ati.Key;
                return mate;
            }

        return null;
    }

    /// <summary>
    /// Change the state of a pet
    /// </summary>
    /// <param name="connection"></param>
    /// <param name="tlId"></param>
    /// <param name="newState"></param>
    public void ChangeStateMate(GameConnection connection, uint tlId, byte newState)
    {
        var owner = connection.ActiveChar;
        var mateInfoList = GetActiveMates(owner.Id);
        foreach (var mateInfo in mateInfoList)
        {
            if (mateInfo?.TlId != tlId) continue;
            mateInfo.UserState = newState; // TODO - Maybe verify range
            // owner.BroadcastPacket(new SCMateStatePacket(mateInfo.ObjId), true);
        }
    }

    /// <summary>
    /// Changes the current target of a pet 
    /// </summary>
    /// <param name="connection"></param>
    /// <param name="tlId"></param>
    /// <param name="objId"></param>
    public void ChangeTargetMate(GameConnection connection, uint tlId, uint objId)
    {
        // var owner = connection.ActiveChar;
        var mateInfo = GetActiveMateByTlId(tlId);
        if (mateInfo == null) return;
        mateInfo.CurrentTarget = objId > 0 ? World.GetUnit(objId) : null;
        mateInfo.BroadcastPacket(new SCTargetChangedPacket(mateInfo.ObjId, mateInfo.CurrentTarget?.ObjId ?? 0), true);

        Logger.Debug($"ChangeTargetMate. tlId: {mateInfo.TlId}, objId: {mateInfo.ObjId}, targetObjId: {objId}");
    }

    /// <summary>
    /// Renames a pet
    /// </summary>
    /// <param name="connection"></param>
    /// <param name="tlId"></param>
    /// <param name="newName"></param>
    /// <returns></returns>
    public Mate RenameMount(GameConnection connection, uint tlId, string newName)
    {
        var mateInfo = GetActiveMateByTlId(tlId);
        if (mateInfo == null || mateInfo.OwnerObjId != connection.ActiveChar.ObjId)
            return null;
        if (string.IsNullOrWhiteSpace(newName) || newName.Length == 0 || !_nameRegex.IsMatch(newName)) return null;
        mateInfo.Name = newName.NormalizeName();
        mateInfo.BroadcastPacket(new SCUnitNameChangedPacket(mateInfo.ObjId, newName), false);
        return mateInfo;
    }

    /// <summary>
    /// Mounts the active character of a connection on target mount by its TlId
    /// </summary>
    /// <param name="connection"></param>
    /// <param name="tlId"></param>
    /// <param name="attachPoint"></param>
    /// <param name="reason"></param>
    public void MountMate(GameConnection connection, uint tlId, AttachPointKind attachPoint, AttachUnitReason reason)
    {
        var character = connection.ActiveChar;
        var mateInfo = GetActiveMateByTlId(tlId);
        if (mateInfo == null) return;

        // Request seat position
        if (mateInfo.Passengers.TryGetValue(attachPoint, out var seatInfo))
        {
            // If first seat, check if it's the owner
            if (attachPoint == AttachPointKind.Driver && mateInfo.OwnerObjId != character.ObjId)
            {
                Logger.Warn($"MountMate. Non-owner {character.Name} ({character.ObjId}) tried to take the first seat on mount {mateInfo.Name} ({mateInfo.ObjId})");
                return;
            }

            // Check if seat is empty
            if (seatInfo._objId == 0)
            {
                character.BroadcastPacket(new SCUnitAttachedPacket(character.ObjId, attachPoint, reason, mateInfo.ObjId), true);
                seatInfo._objId = character.ObjId;
                seatInfo._reason = reason;

                character.Transform.Parent = mateInfo.Transform;
                character.Transform.Local.SetPosition(0, 0, 0); // correct the position of the character
                character.IsRiding = true;
                character.AttachedPoint = attachPoint;

                character.IsVisible = true; // When we're on a horse, you can see us
            }
        }
        else
        {
            Logger.Warn($"MountMate. Player {character.Name} ({character.ObjId}) tried to take a invalid seat {attachPoint} on mount {mateInfo.Name} ({mateInfo.ObjId})");
            return;
        }

        character.Buffs.TriggerRemoveOn(BuffRemoveOn.Mount);
        Logger.Debug($"MountMate. mountTlId: {mateInfo.TlId}, attachPoint: {attachPoint}, reason: {reason}, seats: {string.Join(", ", mateInfo.Passengers.Values.ToList())}");
    }

    /// <summary>
    /// Unmounts a character from target mount using its TlId
    /// </summary>
    /// <param name="character"></param>
    /// <param name="tlId"></param>
    /// <param name="attachPoint"></param>
    /// <param name="reason"></param>
    public void UnMountMate(Character character, uint tlId, AttachPointKind attachPoint, AttachUnitReason reason)
    {
        var mateInfo = GetActiveMateByTlId(tlId);
        if (mateInfo == null) return;

        mateInfo.StopUpdateXp();

        // Request seat position
        Character targetObj = null;
        if (mateInfo.Passengers.TryGetValue(attachPoint, out var seatInfo))
        {
            // Check if seat is taken by player
            if (seatInfo._objId != 0)
            {
                targetObj = WorldManager.Instance.GetCharacterByObjId(seatInfo._objId);
                seatInfo._objId = 0;
                seatInfo._reason = reason;
            }
        }

        if (targetObj != null)
        {
            //targetObj.Transform.StickyParent = null;
            targetObj.Transform.Parent = null;
            targetObj.SetPosition(mateInfo.Transform.World.Position.X, mateInfo.Transform.World.Position.Y, mateInfo.Transform.World.Position.Z,
                mateInfo.Transform.World.Rotation.X, mateInfo.Transform.World.Rotation.Y, mateInfo.Transform.World.Rotation.Z);
            // character.Transform = mateInfo.Transform.CloneDetached(character);
            targetObj.IsRiding = false;
            targetObj.AttachedPoint = AttachPointKind.None;

            targetObj.BroadcastPacket(new SCUnitDetachedPacket(targetObj.ObjId, reason), true);

            targetObj.Events.OnUnmount(character, new OnUnmountArgs());

            mateInfo.Buffs.TriggerRemoveOn(BuffRemoveOn.Unmount);
            targetObj.Buffs.TriggerRemoveOn(BuffRemoveOn.Unmount);
            Logger.Debug($"UnMountMate. mountTlId: {mateInfo.TlId}, targetObjId: {targetObj.ObjId}, attachPoint: {attachPoint}, reason: {reason}");
        }
        else
        {
            Logger.Debug($"UnMountMate. No valid seat entry, mountTlId: {mateInfo.TlId}, characterObjId: {0}, attachPoint: {attachPoint}, reason: {reason}");
        }
    }

    /// <summary>
    /// Adds a new pet (or despawns the previous one)
    /// </summary>
    /// <param name="owner"></param>
    /// <param name="mate"></param>
    /// <param name="item"></param>
    public void AddActiveMateAndSpawn(Character owner, Mate mate, Item item)
    {
        // TODO: For later versions, allow multiple pets if they are different types (mount, battle, skill)
        foreach (var mateInfo in GetActiveMates(owner.Id))
        {
            owner.Mates.DespawnMate(mateInfo.TlId);
            return;
        }

        lock (_activeMatesLock)
        {
            if (!_activeMates.TryGetValue(owner.Id, out var activeMateList))
            {
                activeMateList = [];
                _activeMates.Add(owner.Id, activeMateList);
            }

            activeMateList.Add(mate);
        }

        owner.SendPacket(new SCItemTaskSuccessPacket(ItemTaskType.UpdateSummonMateItem, [new ItemUpdate(item)], [])); // TODO - maybe update details
        owner.SendPacket(new SCMateSpawnedPacket(mate));

        // A task shows the pet a moment later, waiting here held up everything else the calling thread had to do
        TaskManager.Instance.Schedule(new DelayedMateSpawnTask(this, mate), s_spawnDelay);
    }

    /// <summary>
    /// Shows a pet that was called a moment ago, unless it was sent away meanwhile
    /// </summary>
    /// <param name="mate"></param>
    public void SpawnCalledMate(Mate mate)
    {
        if (!IsActive(mate))
            return;

        mate.Spawn();
        mate.PostUpdateCurrentHp(mate, 0, mate.Hp, KillReason.Unknown);

        // Sent away at the very moment it appeared
        if (!IsActive(mate))
            mate.Delete();

        Logger.Debug($"Mount spawned. ownerObjId: {mate.OwnerObjId}, tlId: {mate.TlId}, mateObjId: {mate.ObjId}");
    }

    private bool IsActive(Mate mate)
    {
        lock (_activeMatesLock)
            return _activeMates.TryGetValue(mate.OwnerId, out var activeMateList) && activeMateList.Contains(mate);
    }

    /// <summary>
    /// Despawns and Removes a pet
    /// </summary>
    /// <param name="owner"></param>
    /// <param name="tlId"></param>
    public void RemoveActiveMateAndDespawn(Character owner, uint tlId)
    {
        // The owner's own pet first, a tlId alone can also name a pet of someone else
        var mateInfo = GetActiveMates(owner.Id).FirstOrDefault(mate => mate.TlId == tlId) ?? GetActiveMateByTlId(tlId);
        if (mateInfo == null)
            return; // skip if invalid tlId

        foreach (var ati in mateInfo.Passengers)
        {
            UnMountMate(WorldManager.Instance.GetCharacterByObjId(ati.Value._objId), mateInfo.TlId, ati.Key, AttachUnitReason.SlaveBinding);
        }

        lock (_activeMatesLock)
        {
            // Listed under whoever owns it, which is not always who asked
            var listedUnder = _activeMates.FirstOrDefault(entry => entry.Value.Contains(mateInfo));
            if (listedUnder.Value == null)
                return; // another thread already removed it, its ids are released once only

            listedUnder.Value.Remove(mateInfo);
            if (listedUnder.Value.Count == 0)
                _activeMates.Remove(listedUnder.Key);
        }
        
        mateInfo.Delete();

        ReleaseIdsLater(mateInfo.ObjId, mateInfo.TlId);

        Logger.Debug($"Mount removed. ownerObjId: {owner.ObjId}, tlId: {mateInfo.TlId}, mateObjId: {mateInfo.ObjId}");
    }

    /// <summary>
    /// Remove all mounts that are in the world and owned by character
    /// </summary>
    /// <param name="character"></param>
    public void RemoveAndDespawnAllActiveOwnedMates(Character character)
    {
        if (character == null) return;
        var markForDeleteObj = new List<uint>();
        foreach (var mate in GetActiveMates(character.Id))
        {
            foreach (var ati in mate.Passengers)
                UnMountMate(WorldManager.Instance.GetCharacterByObjId(ati.Value._objId), mate.TlId, ati.Key,
                    AttachUnitReason.SlaveBinding);

            if (mate.OwnerObjId > 0)
                markForDeleteObj.Add(mate.OwnerObjId);
            mate.Delete();
            ReleaseIdsLater(mate.ObjId, mate.TlId);
        }

        // The list is kept per character id, removing by object id left dead pets listed with ids that were already given out again
        lock (_activeMatesLock)
            _activeMates.Remove(character.Id);
    }

    /// <summary>
    /// Load pet related data from DB
    /// </summary>
    public void Load()
    {
        _nameRegex = new Regex(AppConfiguration.Instance.CharacterNameRegex, RegexOptions.Compiled);
        lock (_activeMatesLock)
            _activeMates = [];
    }
}
