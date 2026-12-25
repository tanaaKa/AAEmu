using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Gimmicks;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.Game.Models.Game.World;

public class Region(WorldInstance worldInstance, int x, int y, uint zoneKey)
{
    private readonly WorldInstance _worldInstance = worldInstance;
    // ReSharper disable once ChangeFieldTypeToSystemThreadingLock
    private readonly object _objectsLock = new();
    // A change replaces these arrays, so that everybody can go over them without a lock or a copy of their own
    private volatile GameObject[] _objects = [];
    private volatile Unit[] _units = [];
    private volatile Character[] _characters = [];
    private Region[] _neighbors;
    private int _playerCount;

    private int X { get; } = x;
    private int Y { get; } = y;
    public int Id => Y + 1024 * X;
    public uint ZoneKey { get; init; } = zoneKey;

    /// <summary>
    /// Everybody with a client in this region
    /// </summary>
    public ReadOnlySpan<Character> Characters => _characters;

    /// <summary>
    /// Number of the last look for players that found one near enough to see this region
    /// </summary>
    public uint LastWatchedLook { get; set; }

    /// <summary>
    /// Lists an object here when this is its region and takes it off the list when it is not.
    /// Called for the old and the new region after every change, so the last call always leaves the right state,
    /// whichever order threads that move or delete the same object come in.
    /// </summary>
    public void Settle(GameObject obj)
    {
        lock (_objectsLock)
        {
            var belongs = obj.Region == this;
            if (belongs == _objects.Contains(obj))
                return;

            if (!belongs)
            {
                RemoveObject(obj);
                return;
            }

            Enlist(obj);
        }

        Arrived(obj);
    }

    public void AddObject(GameObject obj)
    {
        if (obj == null)
            return;
        lock (_objectsLock)
            Enlist(obj);

        Arrived(obj);
    }

    /// <summary>
    /// Puts an object on the lists. The player count changes under the same lock as in RemoveObject.
    /// </summary>
    private void Enlist(GameObject obj)
    {
        _objects = [.. _objects, obj];
        if (obj is Unit unit)
            _units = [.. _units, unit];
        if (obj is Character character)
        {
            _characters = [.. _characters, character];
            foreach (var region in GetNeighbors())
                if (region != null)
                    Interlocked.Increment(ref region._playerCount);
        }
    }

    private void Arrived(GameObject obj)
    {
        if (obj.Transform != null)
        {
            obj.Transform.InstanceId = _worldInstance.Id;
            var zoneId = WorldManager.Instance.GetZoneId(_worldInstance.Template, obj.Transform.World.Position.X, obj.Transform.World.Position.Y);
            if (zoneId > 0)
                obj.Transform.ZoneId = zoneId;
        }

        // Show debug info to subscribed players
        if (obj.Transform?._debugTrackers?.Count > 0)
            foreach (var chr in obj.Transform._debugTrackers)
                chr?.SendMessage($"[{DateTime.UtcNow:HH:mm:ss}] {obj.ObjId} entered region ({X} {Y})){(obj is BaseUnit bu ? " - " + bu.Name : "")}");
    }

    public void RemoveObject(GameObject obj) // TODO Нужно доделать =_+
    {
        if (obj == null)
            return;
        lock (_objectsLock)
        {
            if (!_objects.Contains(obj))
                return;

            _objects = Without(_objects, obj);
            if (obj is Unit unit)
                _units = Without(_units, unit);
            if (obj is Character character)
            {
                _characters = Without(_characters, character);
                foreach (var region in GetNeighbors())
                    if (region != null)
                        Interlocked.Decrement(ref region._playerCount);
            }
        }
        // Show debug info to subscribed players
        if (obj.Transform?._debugTrackers?.Count > 0)
            foreach (var chr in obj.Transform._debugTrackers)
                chr?.SendMessage($"[{DateTime.UtcNow:HH:mm:ss}] {obj.ObjId} left the region ({X} {Y})){(obj is BaseUnit bu ? " - " + bu.Name : "")}");
    }

    /// <summary>
    /// A copy of an array that leaves out the first place an item is found at
    /// </summary>
    private static T[] Without<T>(T[] items, T item)
    {
        var index = Array.IndexOf(items, item);
        return index < 0 ? items : [.. items.AsSpan(0, index), .. items.AsSpan(index + 1)];
    }

    /// <summary>
    /// The shortest list that holds every object of a type in this region
    /// </summary>
    private GameObject[] ObjectsOfType<T>() where T : class
    {
        return ListOf<T>.Kind switch
        {
            ObjectList.Characters => _characters,
            ObjectList.Units => _units,
            _ => _objects
        };
    }

    private enum ObjectList
    {
        Everything,
        Units,
        Characters
    }

    private static class ListOf<T>
    {
        public static readonly ObjectList Kind = typeof(Character).IsAssignableFrom(typeof(T)) ? ObjectList.Characters
            : typeof(Unit).IsAssignableFrom(typeof(T)) ? ObjectList.Units
            : ObjectList.Everything;
    }

    public void AddToCharacters(GameObject obj)
    {
        if (_objects.Length == 0)
            return;

        // Show the player all the facilities in the region when he/she is added
        if (obj is Character objectAsCharacter)
        {
            var objectsInRegion = GetList(new List<GameObject>(), obj.ObjId);
            foreach (var go in objectsInRegion)
            {
                // Ignore doodads here, as we have a special packet for those
                if (go is Doodad)
                    continue;

                if (go is Gimmick)
                    continue;

                // turn on the motion of the visible NPC
                if (go is Npc { Ai: not null } npc)
                    npc.Ai.ShouldTick = true;

                go.AddVisibleObject(objectAsCharacter);
            }

            // Handle Doodads separately with sets of SCDoodadsCreatedPacket
            var doodads = GetList(new List<Doodad>(), obj.ObjId).ToArray();
            for (var i = 0; i < doodads.Length; i += SCDoodadsCreatedPacket.MaxCountPerPacket)
            {
                var count = doodads.Length - i;
                var temp = new Doodad[count <= SCDoodadsCreatedPacket.MaxCountPerPacket
                    ? count
                    : SCDoodadsCreatedPacket.MaxCountPerPacket];
                Array.Copy(doodads, i, temp, 0, temp.Length);
                objectAsCharacter.SendPacket(new SCDoodadsCreatedPacket(temp));
            }

            // Handle Gimmicks separately with sets of SCGimmicksCreatedPacket
            var gimmicks = GetList(new List<Gimmick>(), obj.ObjId).ToArray();
            for (var i = 0; i < gimmicks.Length; i += SCGimmicksCreatedPacket.MaxCountPerPacket)
            {
                var count = gimmicks.Length - i;
                var temp = new Gimmick[count <= SCGimmicksCreatedPacket.MaxCountPerPacket
                    ? count
                    : SCGimmicksCreatedPacket.MaxCountPerPacket];
                Array.Copy(gimmicks, i, temp, 0, temp.Length);
                objectAsCharacter.SendPacket(new SCGimmicksCreatedPacket(temp));
            }
            // Not sure why or if this is needed, but it's always sent after the creation packets with no reference to any of them
            if (gimmicks.Length > 0)
                objectAsCharacter.SendPacket(new SCGimmickJointsBrokenPacket([]));
        }

        // show the object to all players in the region
        foreach (var characterInRegion in GetList(new List<Character>(), obj.ObjId))
            obj.AddVisibleObject(characterInRegion);
    }

    public void RemoveFromCharacters(GameObject obj)
    {
        if (_objects.Length == 0)
            return;

        // Special handling for characters (players)
        if (obj is Character character1)
        {
            // Existing logic for sending SCUnitsRemovedPacket, SCDoodadsRemovedPacket, etc. remains unchanged.
            var unitIds = GetListId<Unit>([], character1.ObjId).ToArray();
            var units = GetList(new List<Unit>(), character1.ObjId);
            foreach (var t in units)
            {
                if (t is Npc { Ai: not null } npc)
                {
                    npc.Ai.ShouldTick = false;
                }
            }
            for (var offset = 0; offset < unitIds.Length; offset += SCUnitsRemovedPacket.MaxCountPerPacket)
            {
                var length = unitIds.Length - offset;
                var temp = new uint[length > SCUnitsRemovedPacket.MaxCountPerPacket
                    ? SCUnitsRemovedPacket.MaxCountPerPacket
                    : length];
                Array.Copy(unitIds, offset, temp, 0, temp.Length);
                character1.SendPacket(new SCUnitsRemovedPacket(temp));
            }

            var doodadIds = GetListId<Doodad>([], character1.ObjId).ToArray();
            for (var offset = 0; offset < doodadIds.Length; offset += SCDoodadsRemovedPacket.MaxCountPerPacket)
            {
                var length = doodadIds.Length - offset;
                var last = length <= SCDoodadsRemovedPacket.MaxCountPerPacket;
                var temp = new uint[last ? length : SCDoodadsRemovedPacket.MaxCountPerPacket];
                Array.Copy(doodadIds, offset, temp, 0, temp.Length);
                character1.SendPacket(new SCDoodadsRemovedPacket(last, temp));
            }

            var gimmickIds = GetList<Gimmick>([], character1.ObjId).Select(g => g.ObjId).ToArray();
            for (var offset = 0; offset < gimmickIds.Length; offset += SCGimmicksRemovedPacket.MaxCountPerPacket)
            {
                var length = gimmickIds.Length - offset;
                var last = length <= SCGimmicksRemovedPacket.MaxCountPerPacket;
                var temp = new uint[last ? length : SCGimmicksRemovedPacket.MaxCountPerPacket];
                Array.Copy(gimmickIds, offset, temp, 0, temp.Length);
                character1.SendPacket(new SCGimmicksRemovedPacket(temp));
            }

            if (character1.CurrentTarget != null && unitIds.Contains(character1.CurrentTarget.ObjId))
            {
                character1.CurrentTarget = null;
                character1.SendPacket(new SCTargetChangedPacket(character1.ObjId, 0));
            }

            // Also remove this character from visibility of nearby players.
            // Without this, other players keep a stale local copy ("ghost target")
            // when the character disconnects or leaves the world.
            foreach (var characterInRegion in GetList(new List<Character>(), character1.ObjId))
                obj.RemoveVisibleObject(characterInRegion);

        }
        // Special handling for non-player objects (NPCs, vehicles, doodads, etc.)
        else
        {
            // Get all characters in this region that should receive a removal packet
            var charactersInRegion = GetList(new List<Character>(), obj.ObjId);

            // --- IMPORTANT FIX ---
            // Filter the list: keep only players who are NOT in the object's new region or its neighbors.
            // This prevents sending "false" removal packets to players who should still see the object.
            var charactersToRemoveFrom = new List<Character>();
            var objRegion = obj.IsVisible ? WorldManager.Instance.GetRegion(obj) : null; // Get the current region of the object
            foreach (var character in charactersInRegion)
            {
                // Check if the player is in the object's region or one of its neighboring regions.
                // If yes, the player should still see the object, so no packet is sent.
                if (objRegion != null)
                {
                    var objNeighbors = objRegion.GetNeighbors();
                    var characterRegion = WorldManager.Instance.GetRegion(character); // Get the region of the player

                    // If the player's region matches the object's region or one of its neighbors, skip this player.
                    if (characterRegion != null && (characterRegion.Equals(objRegion) || objNeighbors.Contains(characterRegion)))
                    {
                        continue; // Skip, do not send packet to this player
                    }
                }
                // If the player is outside the object's visibility range, add them to the removal list
                charactersToRemoveFrom.Add(character);
            }
            // --- END OF FIX ---

            // Send the removal packet ONLY to the filtered list of players
            foreach (var character in charactersToRemoveFrom)
            {
                obj.RemoveVisibleObject(character);
            }
        }
    }

    public Region[] GetNeighbors()
    {
        //Will neighbor regions ever change?
        if (_neighbors == null)
        {
            _neighbors = WorldManager.Instance.GetNeighbors(_worldInstance, X, Y);
            return _neighbors;
        }
        else
        {
            return _neighbors;
        }
    }

    public bool AreNeighborsEmpty()
    {
        if (!IsEmpty())
            return false;
        foreach (var neighbor in GetNeighbors())
            if (!neighbor.IsEmpty())
                return false;
        return true;
    }

    private bool IsEmpty()
    {
        return _characters.Length == 0;
    }

    public bool HasPlayerActivity()
    {
        return _playerCount > 0;
    }

    /// <summary>
    /// Whether an object in one of the two regions can be seen from the other
    /// </summary>
    public bool IsNeighborOf(Region other)
    {
        return other != null && other._worldInstance == _worldInstance
            && Math.Abs(other.X - X) <= WorldManager.REGION_NEIGHBORHOOD_SIZE
            && Math.Abs(other.Y - Y) <= WorldManager.REGION_NEIGHBORHOOD_SIZE;
    }

    public List<uint> GetObjectIdsList(List<uint> result, uint exclude)
    {
        foreach (var obj in _objects)
            if (obj.ObjId != exclude)
                result.Add(obj.ObjId);
        return result;
    }

    public List<GameObject> GetObjectsList(List<GameObject> result, uint exclude)
    {
        foreach (var obj in _objects)
            if (obj != null && obj.ObjId != exclude)
                result.Add(obj);
        return result;
    }

    private List<uint> GetListId<T>(List<uint> result, uint exclude) where T : class
    {
        foreach (var obj in ObjectsOfType<T>())
            if (obj is T && obj.ObjId != exclude)
                result.Add(obj.ObjId);

        return result;
    }

    public List<T> GetList<T>(List<T> result, uint exclude) where T : class
    {
        foreach (var obj in ObjectsOfType<T>())
        {
            if (obj is T item && obj.ObjId != exclude)
                result.Add(item);
        }

        return result;
    }

    public List<T> GetList<T>(List<T> result, uint exclude, float x, float y, float sqrad, bool useModelSize = false) where T : class
    {
        foreach (var obj in ObjectsOfType<T>())
        {
            var item = obj as T;
            if (item == null || obj.ObjId == exclude)
                continue;

            var finalRad = sqrad;
            if (useModelSize)
                finalRad += obj.ModelSize * obj.ModelSize;

            var position = obj.Transform.World.Position;
            var dx = position.X - x;
            dx *= dx;
            if (dx > finalRad)
                continue;
            var dy = position.Y - y;
            dy *= dy;
            if (dx + dy < finalRad)
                result.Add(item);
        }

        return result;
    }

    public override bool Equals(object obj)
    {
        if (obj == null)
            return false;
        if (obj.GetType() != typeof(Region))
            return false;
        var other = (Region)obj;
        return other._worldInstance == _worldInstance && other.X == X && other.Y == Y;
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(_worldInstance, X, Y);
    }

    public Region[] FindDifferenceBetweenRegions(Region other)
    {
        var oldNeighbors = this.GetNeighbors();
        var newNeighbors = other.GetNeighbors();

        var difference = oldNeighbors.Except(newNeighbors).ToArray();

        return difference;
    }
}
