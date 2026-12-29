using AAEmu.Commons.Network;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Models.Game.Char;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// One server-side player bot: a character on its own bot account, plus the socket-less connection it uses while online
/// </summary>
public class Bot(string name, uint characterId, uint accountId)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    public string Name { get; } = name;
    public uint CharacterId { get; } = characterId;
    public uint AccountId { get; } = accountId;

    /// <summary>Known while the bot is offline as well, new bots are spread over the races by it</summary>
    public Race Race { get; init; }

    public BotSession Session { get; private set; }
    public GameConnection Connection { get; private set; }

    /// <summary>
    /// The live character while the bot is in the world, otherwise null
    /// </summary>
    public Character Character => Connection?.ActiveChar;

    public bool IsOnline => Connection is { State: GameState.World } && Character != null;

    /// <summary>
    /// Set while the manager is taking this bot out of the world, to stop a second leave from starting
    /// </summary>
    public bool IsLeaving { get; set; }

    /// <summary>
    /// Whether a player is close enough to watch this bot. Looked up about once a second by the manager;
    /// bots nobody watches think less often.
    /// </summary>
    public bool NearPlayer { get; set; } = true;

    /// <summary>
    /// Time this bot has not been moved for because nobody is watching it, in seconds. It is made up in one larger step.
    /// </summary>
    public float MoveDebt { get; set; }

    /// <summary>
    /// Set when the bot was put at a place whose map is still being read
    /// </summary>
    public DateTime MapDeadline { get; set; }

    /// <summary>
    /// True while the map around a bot that was just moved is still being read. The bot stands still until then,
    /// its first step would hold up all other bots for as long as reading the files takes.
    /// </summary>
    public bool IsWaitingForMap(DateTime now)
    {
        if (MapDeadline == default)
            return false;

        var character = Character;
        if (now < MapDeadline && character?.ParentWorld?.Template is { } template
            && !template.LoadAhead(character.Transform.World.Position, MapRange))
            return true;

        MapDeadline = default;
        return false;
    }

    /// <summary>How much of the map around it a bot needs to get going, in meters</summary>
    public const float MapRange = 160f;

    /// <summary>
    /// Walks the bot around, see <see cref="BotMover"/>
    /// </summary>
    public BotMover Mover => field ??= new BotMover(this);

    /// <summary>
    /// Picks fights and revives the bot, see <see cref="BotBrain"/>
    /// </summary>
    public BotBrain Brain => field ??= new BotBrain(this);

    /// <summary>
    /// Party invites and chat commands, see <see cref="BotSocial"/>
    /// </summary>
    public BotSocial Social => field ??= new BotSocial(this);

    /// <summary>Expedition and family invites and chat, see <see cref="BotExpeditions"/></summary>
    public BotExpeditions Expeditions => field ??= new BotExpeditions(this);

    /// <summary>The bot's part in a party, see <see cref="BotParty"/></summary>
    public BotParty Party => field ??= new BotParty(this);

    /// <summary>What a party leader told the bot to do and how to behave, see <see cref="BotOrders"/></summary>
    public BotOrders Orders => field ??= new BotOrders(this);

    /// <summary>The bot's way through arena matches, see <see cref="BotArena"/></summary>
    public BotArena Arena => field ??= new BotArena(this);

    /// <summary>The bot's way in and out of dungeons, see <see cref="BotDungeon"/></summary>
    public BotDungeon Dungeon => field ??= new BotDungeon(this);

    /// <summary>
    /// Creates a fresh session and connection for this bot's account
    /// </summary>
    public GameConnection OpenConnection()
    {
        Session = new BotSession { PacketObserver = Social.Receive };
        Connection = new GameConnection(Session)
        {
            AccountId = AccountId,
            State = GameState.Lobby,
            LastPing = DateTime.UtcNow
        };
        return Connection;
    }

    public void ClearConnection()
    {
        Session = null;
        Connection = null;
    }

    /// <summary>
    /// Runs a client-to-server packet handler as if this bot's client had sent it.
    /// Using the real handlers keeps bots on the same code path as players.
    /// </summary>
    /// <param name="writeBody">Writes the packet body the handler will read, in the client's wire layout</param>
    /// <returns>False if the handler threw</returns>
    public bool Send<T>(Action<PacketStream> writeBody = null) where T : GamePacket, new()
    {
        if (Connection == null)
            return false;

        var body = new PacketStream();
        writeBody?.Invoke(body);

        try
        {
            var packet = new T { Connection = Connection };
            packet.Decode(new PacketStream(body.GetBytes()));
            return true;
        }
        catch (Exception e)
        {
            Logger.Error(e, $"Bot {Name}: {typeof(T).Name} failed");
            return false;
        }
    }

    public override string ToString() => $"{Name} (character {CharacterId}, account {AccountId})";
}
