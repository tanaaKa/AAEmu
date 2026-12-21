using System.Collections.Concurrent;
using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Team;
using AAEmu.Game.Models.Game.Units;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// How a bot deals with players: it joins a party when invited, sticks to the party leader,
/// and obeys short chat commands from that leader.
/// </summary>
public class BotSocial(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Packets waiting to be looked at. Capped so a chatty zone cannot pile them up.</summary>
    private const int MaxInbox = 64;

    private readonly ConcurrentQueue<GamePacket> _inbox = new();
    private Character _leader;
    private bool _assist = true;
    private int _ticksUntilLeaderCheck;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// The player leading the party this bot is in, null when it is on its own
    /// </summary>
    public Character Leader => _leader;

    /// <summary>
    /// Called by the connection for every packet the server sends to this bot, on whatever thread sends it.
    /// Only the few kinds the bot reacts to are kept, and they are handled later on the bot's own tick.
    /// </summary>
    public void Receive(GamePacket packet)
    {
        if (packet is not (SCAskToJoinTeamPacket or SCChatMessagePacket))
            return;
        if (_inbox.Count < MaxInbox)
            _inbox.Enqueue(packet);
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        _inbox.Clear();
        _leader = null;
        _assist = true;
    }

    /// <summary>
    /// Handles what arrived since the last tick and keeps track of the party leader.
    /// Runs inside the brain's tick.
    /// </summary>
    public void Update(Character character)
    {
        // The party is looked up about once a second, chat and invites are handled every tick
        if (--_ticksUntilLeaderCheck <= 0)
        {
            _ticksUntilLeaderCheck = 4;
            UpdateLeader(character);
        }

        while (_inbox.TryDequeue(out var packet))
        {
            switch (packet)
            {
                case SCAskToJoinTeamPacket:
                    AnswerInvite(character);
                    break;
                case SCChatMessagePacket chat:
                    HandleChat(character, chat);
                    break;
            }
        }
    }

    /// <summary>
    /// The leader's target, when the leader is fighting it. A bot in a party helps with that before anything else.
    /// </summary>
    public Unit GetAssistTarget()
    {
        var leader = _leader;
        if (leader == null || !_assist || !leader.IsInBattle)
            return null;

        return leader.CurrentTarget as Unit;
    }

    private void UpdateLeader(Character character)
    {
        Character leader = null;
        var team = TeamManager.Instance.GetActiveTeamByUnit(character.Id);
        if (team != null && team.OwnerId != character.Id)
        {
            var owner = WorldManager.Instance.GetCharacterById(team.OwnerId);
            if (owner is { IsOnline: true } && !BotManager.IsBot(owner))
                leader = owner;
        }

        if (ReferenceEquals(leader, _leader))
            return;

        _leader = leader;
        if (leader != null)
        {
            // Joined a party, or the party got a new leader
            _assist = true;
            bot.Brain.Grind = false;
            bot.Mover.Follow(leader);
            Logger.Info($"Bot {bot.Name} now follows party leader {leader.Name}");
        }
        else
        {
            bot.Mover.Stop();
            Logger.Info($"Bot {bot.Name} is no longer in a player's party");
        }
    }

    private void AnswerInvite(Character character)
    {
        var accept = Config.AcceptPartyInvites;

        // Field order of CSReplyToJoinTeamPacket. The server finds the invitation by who answers, the ids are not used.
        bot.Send<CSReplyToJoinTeamPacket>(stream =>
        {
            stream.Write(0u); // team id
            stream.Write(true); // is party
            stream.Write(0u); // owner id
            stream.Write(!accept); // is reject
            stream.Write(character.Name);
            stream.Write(false); // is area invite
        });
    }

    private void HandleChat(Character character, SCChatMessagePacket chat)
    {
        if (!TryReadChat(chat, out var type, out var senderId, out var message))
            return;
        if (type is not (ChatType.Whisper or ChatType.Party or ChatType.Raid or ChatType.RaidLeader))
            return;

        // Only the party leader gives orders, otherwise any player could walk off with someone's bots
        var leader = _leader;
        if (leader == null || leader.Id != senderId)
            return;

        var command = BotChatCommands.Parse(message);
        if (command == BotChatCommand.None)
            return;

        switch (command)
        {
            case BotChatCommand.Follow:
                _assist = true;
                bot.Brain.Grind = false;
                bot.Mover.Follow(leader);
                Say(leader, "Following you");
                break;
            case BotChatCommand.Stay:
                _assist = false;
                bot.Brain.StopCombat();
                bot.Mover.Stop();
                Say(leader, "Staying here");
                break;
            case BotChatCommand.Attack:
                _assist = true;
                if (leader.CurrentTarget is Unit target && bot.Brain.Attack(target))
                    Say(leader, "Attacking your target");
                else
                    Say(leader, "I cannot attack that");
                break;
            case BotChatCommand.Grind:
                _assist = false;
                bot.Mover.Stop();
                bot.Brain.Grind = true;
                Say(leader, "Hunting around here");
                break;
            case BotChatCommand.Leave:
                Say(leader, "Leaving the party");
                LeaveTeam(character);
                break;
            case BotChatCommand.Help:
                Say(leader, BotChatCommands.HelpText);
                break;
        }
    }

    /// <summary>
    /// The packet keeps its contents private, so it is written out the way it would go to a client and read back
    /// </summary>
    private static bool TryReadChat(SCChatMessagePacket chat, out ChatType type, out uint senderId, out string message)
    {
        type = default;
        senderId = 0;
        message = null;

        try
        {
            var stream = new PacketStream(chat.Write(new PacketStream()).GetBytes());
            type = (ChatType)stream.ReadInt16();
            stream.ReadInt16(); // faction
            stream.ReadUInt32(); // faction
            stream.ReadBc(); // sender object id
            senderId = stream.ReadUInt32();
            stream.ReadByte();
            stream.ReadByte(); // race
            stream.ReadUInt32(); // faction
            stream.ReadString(); // sender name, can carry a GM prefix
            message = stream.ReadString();
            return senderId != 0;
        }
        catch (Exception e)
        {
            Logger.Debug(e, "Could not read a chat packet");
            return false;
        }
    }

    private void Say(Character to, string message)
    {
        if (!Config.ChatReplies)
            return;

        // Field order of CSSendChatMessagePacket
        bot.Send<CSSendChatMessagePacket>(stream =>
        {
            stream.Write((short)ChatType.Whisper);
            stream.Write((short)0);
            stream.Write(0);
            stream.Write(to.Name);
            stream.Write(message);
            stream.Write((byte)0); // language
            stream.Write(0); // ability
        });
    }

    private void LeaveTeam(Character character)
    {
        var team = TeamManager.Instance.GetActiveTeamByUnit(character.Id);
        if (team == null)
            return;

        // Field order of CSAskRiskyTeamActionPacket
        bot.Send<CSAskRiskyTeamActionPacket>(stream =>
        {
            stream.Write(team.Id);
            stream.Write(character.Id);
            stream.Write((byte)RiskyAction.Leave);
        });
    }
}
