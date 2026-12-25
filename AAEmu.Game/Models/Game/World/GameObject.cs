using AAEmu.Commons.Exceptions;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.Id;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;
using NLog;

namespace AAEmu.Game.Models.Game.World;

public class GameObject : IGameObject
{
    protected static Logger Logger = LogManager.GetCurrentClassLogger();
    private bool _disabledSetPosition;

    public Guid Guid { get; set; } = Guid.NewGuid();
    public uint ObjId
    {
        get => _objId;
        set
        {
            _objId = value;
            _objIdReleased = 0;
        }
    }
    private uint _objId;
    private int _objIdReleased;

    /// <summary>
    /// Frees the id of an object that is gone. Only the first call does anything.
    /// A second release would take the id from the object that was given it in the meantime, and two living objects would share one id.
    /// </summary>
    public void ReleaseObjId()
    {
        if (_objId == 0 || Interlocked.Exchange(ref _objIdReleased, 1) != 0)
            return;

        ObjectIdManager.Instance.ReleaseId(_objId);
    }

    public bool DisabledSetPosition
    {
        get => _disabledSetPosition;
        set
        {
            if (_disabledSetPosition == value)
                return;
            _disabledSetPosition = value;
            if (value)
            {
                if (this is Character character)
                    SusManager.Instance.ResetAnalyzePlayerDeltaMovement(character.Id);
                if (this is Units.Mate pet)
                    SusManager.Instance.ResetAnalyzeMountDeltaMovement(pet.Id);
            }
        }
    }

    /// <summary>
    /// Contains position, rotation, zone and instance information
    /// </summary>
    public Transform.Transform Transform { get; set; }
    //public Point Position { get; set; }
    /// <summary>
    /// When not null, this is the location where the character last entered a instance from
    /// </summary>
    public Transform.Transform MainWorldPosition { get; set; }
    /// <summary>
    /// The region this object is listed in, null when it is in none
    /// </summary>
    public Region Region { get => _region; set => _region = value; }
    private volatile Region _region;

    /// <summary>
    /// True once the object was deleted, until it is shown again. A deleted object is never put back into a region.
    /// </summary>
    public bool IsDeleted => _isDeleted;
    private volatile bool _isDeleted;

    /// <summary>
    /// Moves the object to another region, unless another thread moved it first
    /// </summary>
    /// <returns>False when the object was not in the expected region any more</returns>
    internal bool TryChangeRegion(Region from, Region to)
    {
#pragma warning disable CS0420 // Interlocked treats the field as volatile
        return Interlocked.CompareExchange(ref _region, to, from) == from;
#pragma warning restore CS0420
    }

    public DateTime Respawn { get; set; }
    public DateTime Despawn { get; set; }
    public virtual bool IsVisible { get; set; }
    public GameObject ParentObj { get; set; }
    public virtual float ModelSize { get; set; } = 0f;

    /// <summary>
    /// Cache of whatever World Instance this object is in. It's only set using the Transform property
    /// </summary>
    public WorldInstance ParentWorld
    {
        get => _parentWorld;
        set
        {
            if (_parentWorld != value)
            {
                _parentWorld = value;
                Transform.InstanceId = value.Id; // should not loop on itself
            }
        }
    }
    private WorldInstance _parentWorld;

    public GameObject()
    {
        Transform = new Transform.Transform(this, null);
    }

    public virtual void SetPosition(float x, float y, float z, float rotationX, float rotationY, float rotationZ)
    {
        if (DisabledSetPosition)
            return;

        //var rX = MathUtil.ConvertDirectionToRadian((sbyte)MathF.Round(rotationX));
        //var rY = MathUtil.ConvertDirectionToRadian((sbyte)MathF.Round(rotationY));
        //var rZ = MathUtil.ConvertDirectionToRadian((sbyte)MathF.Round(rotationZ));

        /*
        if (this is Character c)
        {
            c.SendMessage("SetPositionRaw(x{0:0.##} y{1:0.##} z{2:0.##} rx{3:0.##} ry{4:0.##} rz{5:0.##})", x, y, z,
                rotationX.RadToDeg(), rotationY.RadToDeg(), rotationZ.RadToDeg());
            c.SendMessage("SetPosition(x{0:0.##} y{1:0.##} z{2:0.##} rx{3:0.##} ry{4:0.##} rz{5:0.##})", x, y, z, rX, rY, rZ);
        }
        */

        Transform.Local.SetPosition(x, y, z, rotationX, rotationY, rotationZ);
        //Transform.Local.SetPosition(x, y, z, (float)rX, (float)rY , (float)rZ);
        WorldManager.Instance.AddVisibleObject(this);
    }

    public virtual void Spawn()
    {
        if (ParentWorld == null)
        {
            throw new GameException("Tried to spawn a object without a owning parent world");
        }
        ParentWorld.AddObject(this);
        Show();
    }

    public virtual void Delete()
    {
        _isDeleted = true;
        Hide();
        Transform?.DetachAll();
        ParentWorld?.RemoveObject(this);
    }

    public virtual void Show()
    {
        _isDeleted = false;
        IsVisible = true;
        WorldManager.Instance.AddVisibleObject(this);
    }

    public virtual void Hide()
    {
        IsVisible = false;
        WorldManager.RemoveVisibleObject(this);
    }

    /// <summary>
    /// Broadcasts packet to all players near this GameObject
    /// </summary>
    /// <param name="packet"></param>
    /// <param name="self">Include sending to self (only for if called from Character)</param>
    public virtual void BroadcastPacket(GamePacket packet, bool self)
    {
        if (Region is { } region)
            foreach (var neighbor in region.GetNeighbors())
                foreach (var character in neighbor.Characters)
                    if (character.ObjId != ObjId)
                        character.SendPacket(packet);
        if (self && this is Character chr)
            chr.SendPacket(packet);
    }

    /// <summary>
    /// Broadcasts packet to all players in the list of targets, non-players get ignored
    /// </summary>
    /// <param name="targets">List of units that might need to be sent to</param>
    /// <param name="packet"></param>
    public virtual void SendPacketToPlayers(IBaseUnit[] targets, GamePacket packet)
    {
        Dictionary<uint, Character> sendToObjects = [];
        foreach (var unit in targets)
        {
            if (unit is Character chr)
                sendToObjects.TryAdd(chr.ObjId, chr);
        }
        foreach (var (_, chr) in sendToObjects)
        {
            chr.SendPacket(packet);
        }
    }

    /// <summary>
    /// Make GameObject visible to player, by itself this base function own only propagates children, needs to be inherited and calling base at the end of it
    /// </summary>
    /// <param name="character"></param>
    public virtual void AddVisibleObject(Character character)
    {
        if (Transform != null && Transform.Children.Count > 0)
            foreach (var child in Transform.Children.ToArray())
                //if (child?.GameObject != character) // Never send to self, or the client crashes
                child?.GameObject?.AddVisibleObject(character);
    }

    public virtual void RemoveVisibleObject(Character character)
    {
        if (character.CurrentTarget != null && character.CurrentTarget == this)
        {
            character.CurrentTarget = null;
            character.SendPacket(new SCTargetChangedPacket(character.ObjId, 0));
        }
        if (Transform != null && Transform.Children.Count > 0)
            foreach (var child in Transform.Children.ToArray())
                //if (child?.GameObject != character) // Never send to self, or the client crashes
                child?.GameObject?.RemoveVisibleObject(character);
    }

    public virtual string DebugName()
    {
        return "(" + ObjId.ToString() + ") - " + ToString();
    }

    /// <summary>
    /// Returns if this GameObject is allowed to be removed, override this in inherited classes if needed
    /// </summary>
    /// <returns>Returns false if it cannot be removed due to dependencies</returns>
    public virtual bool AllowRemoval()
    {
        return true;
    }

    /// <summary>
    /// Returns if character is allowed to interact with this object, override this in inherited classes to implement permissions
    /// </summary>
    /// <param name="character"></param>
    /// <returns>Returns false if it cannot be used based on permissions</returns>
    public virtual bool AllowedToInteract(Character character)
    {
        return true;
    }

    /// <summary>
    /// Called when an object switched zones
    /// </summary>
    /// <param name="lastZoneKey"></param>
    /// <param name="newZoneKey"></param>
    public virtual void OnZoneChange(uint lastZoneKey, uint newZoneKey)
    {
        // No special handling by default
    }
}
