using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using AAEmu.Commons.Network.Core;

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

    public void SendPacket(byte[] packet)
    {
        Interlocked.Increment(ref _packetsDropped);
        PacketSink?.Invoke(packet);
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
