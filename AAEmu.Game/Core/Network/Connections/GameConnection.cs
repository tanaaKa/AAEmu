using System.Net;
using AAEmu.Commons.Network;
using AAEmu.Commons.Network.Core;
using AAEmu.Commons.Utils.DB;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Housing;

using NLog;

namespace AAEmu.Game.Core.Network.Connections;

public class GameConnection
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private readonly ISession _session;

    public uint Id => _session.SessionId;
    public uint AccountId { get; set; }
    public IPAddress Ip => _session.Ip;
    public PacketStream LastPacket { get; set; }
    public AccountPayment Payment { get; set; }
    public int PacketCount { get; set; }
    private List<IDisposable> Subscribers { get; set; }
    public GameState State { get; set; }
    public Character ActiveChar { get; set; }
    public Dictionary<uint, Character> Characters { get; set; }
    public Dictionary<uint, House> Houses { get; set; }
    public Task LeaveTask { get; set; }
    public CancellationTokenSource CancelTokenSource { get; set; }
    public DateTime LastPing { get; set; }

    private const int SentHistorySize = 64;
    private readonly (Type Type, int Count)[] _sentHistory = new (Type, int)[SentHistorySize];
    private int _sentHistoryNext;
    private readonly Dictionary<Type, (int Count, DateTime Last)> _sentKinds = [];
    private readonly Queue<(string Subject, DateTime At)> _sentUnitStates = new();

    public GameConnection(ISession session)
    {
        _session = session;
        Subscribers = [];

        Characters = [];
        Houses = [];
        Payment = new AccountPayment(this);
        // AddAttribute("gmFlag", true);
    }

    /// <summary>
    /// Encodes and sends a single game packet to the active connection
    /// </summary>
    /// <param name="packet"></param>
    public void SendPacket(GamePacket packet)
    {
        if (packet.TypeId == 0xFFF)
        {
            Logger.Error("Dropping invalid game packet with opcode 0xFFF.");
            return;
        }

        // A player bot has no client to read the packet, skip the work of encoding it
        if (_session is BotSession botSession && botSession.Receive(packet))
            return;

        RememberSent(packet);
        packet.Connection = this;
        SendPacket(packet.Encode());
    }

    /// <summary>
    /// Keeps the kinds of packets a client was sent last, a client that drops with a packet error got one of them
    /// </summary>
    private void RememberSent(GamePacket packet)
    {
        var type = packet.GetType();
        lock (_sentHistory)
        {
            _sentKinds[type] = (_sentKinds.TryGetValue(type, out var kind) ? kind.Count + 1 : 1, DateTime.UtcNow);
            if (packet is Core.Packets.G2C.SCUnitStatePacket unitState)
            {
                _sentUnitStates.Enqueue((unitState.Subject, DateTime.UtcNow));
                if (_sentUnitStates.Count > 12)
                    _sentUnitStates.Dequeue();
            }
            var last = (_sentHistoryNext + SentHistorySize - 1) % SentHistorySize;
            if (_sentHistory[last].Type == type)
            {
                _sentHistory[last].Count++;
                return;
            }

            _sentHistory[_sentHistoryNext] = (type, 1);
            _sentHistoryNext = (_sentHistoryNext + 1) % SentHistorySize;
        }
    }

    /// <summary>
    /// The packets sent last, oldest first
    /// </summary>
    private string DescribeSent()
    {
        var names = new List<string>();
        lock (_sentHistory)
        {
            for (var i = 0; i < SentHistorySize; i++)
            {
                var (type, count) = _sentHistory[(_sentHistoryNext + i) % SentHistorySize];
                if (type != null)
                    names.Add(count > 1 ? $"{type.Name} x{count}" : type.Name);
            }
        }

        return string.Join(", ", names);
    }

    /// <summary>
    /// The units whose state was sent last, oldest first
    /// </summary>
    private string DescribeSentUnitStates()
    {
        var now = DateTime.UtcNow;
        lock (_sentHistory)
            return string.Join(", ", _sentUnitStates.Select(sent => $"{sent.Subject} {(now - sent.At).TotalSeconds:0.0}s ago"));
    }

    /// <summary>
    /// Every kind of packet sent in the last minutes, the rare ones first, with how long ago the last one went out
    /// </summary>
    private string DescribeSentKinds()
    {
        var now = DateTime.UtcNow;
        lock (_sentHistory)
        {
            return string.Join(", ", _sentKinds
                .Where(kind => now - kind.Value.Last < TimeSpan.FromMinutes(5))
                .OrderBy(kind => kind.Value.Count)
                .Select(kind => $"{kind.Key.Name} x{kind.Value.Count} ({(now - kind.Value.Last).TotalSeconds:0}s ago)"));
        }
    }

    /// <summary>
    /// Sends RAW packet data to the active connection
    /// </summary>
    /// <param name="packet"></param>
    private void SendPacket(byte[] packet)
    {
        _session?.SendPacket(packet);
    }

    /// <summary>
    /// On connect event
    /// </summary>
    public void OnConnect()
    {
        //
    }

    /// <summary>
    /// On Disconnect event
    /// </summary>
    public void OnDisconnect()
    {
        AccountManager.Instance.Remove(AccountId);

        if (ActiveChar != null && _session is not BotSession)
        {
            Logger.Warn($"Client of {ActiveChar.Name} disconnected, packets sent last, oldest first: {DescribeSent()}");
            Logger.Warn($"Client of {ActiveChar.Name} disconnected, kinds of packets sent in its last 5 minutes, rarest first: {DescribeSentKinds()}");
            Logger.Warn($"Client of {ActiveChar.Name} disconnected, unit states sent last, oldest first: {DescribeSentUnitStates()}");
        }

        if (ActiveChar != null)
        {
            // Hard DC / crash path: LeaveWorldTask never runs here, so nothing else
            // would set IsOnline = false and team-mates would keep seeing the player
            // as online with a frozen HP bar. Toggling the setter fires
            // TeamManager.SetOffline + FriendMananger status broadcast for us.
            if (ActiveChar.IsOnline)
                ActiveChar.IsOnline = false;

            foreach (var subscriber in ActiveChar.Subscribers)
                subscriber.Dispose();

            ActiveChar.Events?.OnDisconnect(this, new OnDisconnectArgs { Player = ActiveChar });
            ActiveChar.RemoveAndDespawnActiveOwnedMatesSlaves();
            DoodadManager.Instance.CloseCoffersOpenedBy(ActiveChar);
        }

        foreach (var subscriber in Subscribers)
            subscriber.Dispose();

        SaveAndRemoveFromWorld(ActiveChar);
        AccountManager.Instance.UpdateLoginTime(AccountId, DateTime.UtcNow);
    }

    /// <summary>
    /// Closes the active connection session
    /// </summary>
    public void Shutdown()
    {
        _session?.Close();
    }

    /// <summary>
    /// Adds a named attribute object to the connection 
    /// </summary>
    /// <param name="name"></param>
    /// <param name="value"></param>
    public void AddAttribute(string name, object value)
    {
        _session.AddAttribute(name, value);
    }

    /// <summary>
    /// Gets a named attribute of the connection
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public object GetAttribute(string name)
    {
        return _session.GetAttribute(name);
    }

    /// <summary>
    /// Adds a subscriber object
    /// </summary>
    /// <param name="disposable"></param>
    public void PushSubscriber(IDisposable disposable)
    {
        Subscribers.Add(disposable);
    }

    /// <summary>
    /// Loads Account data for the connection like characters and houses
    /// </summary>
    public void LoadAccount()
    {
        // TODO: Load payment and account tier information

        // Load character info for this account
        Characters.Clear();
        using (var connection = MySQL.CreateConnection())
        {
            var characterIds = new List<uint>();
            using (var command = connection.CreateCommand())
            {
                command.Connection = connection;
                command.CommandText = "SELECT id FROM characters WHERE `account_id` = @account_id and `deleted`=0";
                command.Parameters.AddWithValue("@account_id", AccountId);
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                        characterIds.Add(reader.GetUInt32("id"));
                }
            }

            foreach (var id in characterIds)
            {
                var character = Character.Load(connection, id, AccountId);
                if (character == null)
                    continue; // TODO ...
                if (!CharacterManager.Instance.CheckForDeletedCharactersDeletion(character, this, connection))
                {
                    Characters.Add(character.Id, character);
                }
            }

            /*
            foreach (var character in Characters.Values)
                character.Inventory.Load(connection, SlotType.Equipment);
            */
        }

        // Load housing info for this account
        Houses.Clear();
        HousingManager.Instance.GetByAccountId(Houses, AccountId);
    }

    /// <summary>
    /// Called when closing a connection
    /// </summary>
    public static void SaveAndRemoveFromWorld(Character activeChar)
    {
        // TODO: this needs a rewrite
        if (activeChar == null)
            return;

        // Remove Radars
        RadarManager.Instance.UnRegister(activeChar);

        // Cancel all running buff effect tasks before removing the character.
        // The buffs themselves are saved to DB inside SaveDirectlyToDatabase() → Character.Save().
        activeChar.Buffs?.CancelAllEffectTasks();

        // Hide/Despawn the player
        activeChar.Delete();
        // Removed ReleaseId here to try and fix party/raid disconnect and reconnect issues. Replaced with saving the data
        //ObjectIdManager.Instance.ReleaseId(ActiveChar.ObjId);

        // Also drop the entry from WorldManager._characters. Without this, hard-DC
        // / crash paths leak a ghost reference at that ObjId (LeaveWorldTask does
        // the same TryRemoveCharacter explicitly on graceful logout — we have to
        // mirror it here or the next reconnect will TryAddCharacter on a stale slot
        // and end up with a divergent _characters[id] = OLD vs _baseUnits[id] = NEW,
        // so any later operation on the ghost reference Deletes the live character.
        //
        // Guard with an identity check so the cleanup stays safe if ObjId recycling
        // is ever re-enabled: only remove the slot if _characters still maps this
        // ObjId to OUR character — never evict a freshly-spawned entity that
        // happened to inherit the recycled ObjId.
        if (WorldManager.Instance.GetCharacterByObjId(activeChar.ObjId) == activeChar)
            WorldManager.Instance.TryRemoveCharacter(activeChar.ObjId);

        // Do a manual save here as it's no longer in _characters at this point
        // TODO: might need a better option like saving this transaction for later to be used by the SaveManager
        activeChar.SaveDirectlyToDatabase();
    }
}
