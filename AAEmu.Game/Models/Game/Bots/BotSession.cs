using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using AAEmu.Commons.Network.Core;
using AAEmu.Game.Core.Network.Game;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// A network session with no socket behind it. A bot owns a normal GameConnection over one of these,
/// so every packet the server sends to the bot is dropped here.
/// </summary>
public sealed class BotSession : ISession
{
    /// <summary>
    /// Session ids of real clients are hashes of their remote endpoint, so any value can collide.
    /// The caller checks GameConnectionTable before using the id.
    /// </summary>
    private static int s_nextSessionId = unchecked((int)0xB0700000);

    private readonly ConcurrentDictionary<string, object> _attributes = new();
    private long _packetsDropped;
    private int _closed;

    public IPAddress Ip => IPAddress.Loopback;
    public uint SessionId { get; } = unchecked((uint)Interlocked.Increment(ref s_nextSessionId));
    public Socket Socket => null;

    /// <summary>
    /// Number of server packets this session has dropped
    /// </summary>
    public long PacketsDropped => Interlocked.Read(ref _packetsDropped);

    public bool IsClosed => _closed != 0;

    /// <summary>
    /// Optional observer for the encoded packets the server sends to this bot
    /// </summary>
    public Action<byte[]> PacketSink { get; set; }

    /// <summary>
    /// Raised once when the server closes the session (kick, shutdown of the connection, ...)
    /// </summary>
    public event Action<BotSession> Closed;

    /// <summary>
    /// When set, the connection does not even encode packets for this session, see <see cref="DropWithoutEncoding"/>
    /// </summary>
    public bool SkipEncoding { get; set; }

    public void SendPacket(byte[] packet)
    {
        Interlocked.Increment(ref _packetsDropped);
        PacketSink?.Invoke(packet);
    }

    /// <summary>
    /// Sees every packet the server sends to this bot before it is encoded or dropped.
    /// Runs on the sending thread, so it has to be quick and must not call back into the game.
    /// </summary>
    public Action<GamePacket> PacketObserver { get; set; }

    /// <summary>
    /// Called by the connection for each outgoing packet
    /// </summary>
    /// <returns>True if the packet is dealt with and needs no encoding</returns>
    public bool Receive(GamePacket packet)
    {
        PacketObserver?.Invoke(packet);
        return DropWithoutEncoding();
    }

    /// <summary>
    /// Called by the connection before it encodes a packet. Encoding is most of the cost of sending,
    /// and with many bots near each other nearly all packets go to bots.
    /// </summary>
    /// <returns>True if the packet was counted as dropped and needs no encoding</returns>
    public bool DropWithoutEncoding()
    {
        if (!SkipEncoding || PacketSink != null)
            return false;

        Interlocked.Increment(ref _packetsDropped);
        return true;
    }

    public void AddAttribute(string name, object attribute)
    {
        _attributes[name] = attribute;
    }

    public object GetAttribute(string name)
    {
        _attributes.TryGetValue(name, out var attribute);
        return attribute;
    }

    public void ClearAttribute(string name)
    {
        _attributes.TryRemove(name, out _);
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
            return;
        Closed?.Invoke(this);
    }
}
