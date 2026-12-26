using System.Collections.Concurrent;
using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Duels;
using AAEmu.Game.Models.Game.Team;
using AAEmu.Game.Models.Game.Units;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// How a bot deals with players. It joins a party when invited, sticks to the party leader
/// and obeys short chat commands from every player in the party.
/// </summary>
public class BotSocial(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Packets waiting to be looked at. Capped so a chatty zone cannot pile them up.</summary>
    private const int MaxInbox = 64;

    private readonly ConcurrentQueue<GamePacket> _inbox = new();
    private Character _leader;
    // A player in the party who told the bot to follow, null while it goes with the party leader
    private Character _guide;
    private bool _assist = true;
    private bool _inBotGroup;
    private bool _isFollowing;
    private DateTime _rollsDueAt;
    // A player who called for a group and whom the bot walks to
    private Character _caller;
    private DateTime _callUntil;
    private bool _callSaid;
    private bool _grindBeforeCall;
    private Jitter2.LinearMath.JVector _callGoal;
    private bool _callFollowing;

    /// <summary>From this distance on the bot follows the caller, further away it walks to where the caller was, in meters</summary>
    private const float CallFollowReach = 50f;

    /// <summary>How close to a calling player the bot stops and asks for an invite, in meters</summary>
    private const float CallReach = 8f;
    private bool _grindBeforeParty;
    private int _ticksUntilLeaderCheck;
    private Character _duelOpponent;
    private DateTime _duelFightAt;
    private Character _tradePartner;
    private DateTime _tradeDeadline;
    private static readonly TimeSpan s_tradeTimeout = TimeSpan.FromSeconds(90);

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// What the bot says of its own accord and in answer to players
    /// </summary>
    public BotChatter Chatter => field ??= new BotChatter(bot);

    /// <summary>
    /// Whom the bot goes with, null when it is on its own.
    /// That is the party leader until another player in the party tells the bot to follow.
    /// </summary>
    public Character Leader => _leader == null ? null : _guide ?? _leader;

    /// <summary>
    /// The leader the bot walks after, null when it is on its own or was told to stay behind
    /// </summary>
    public Character FollowedLeader => _isFollowing ? Leader : null;

    /// <summary>
    /// Called by the connection for every packet the server sends to this bot, on whatever thread sends it.
    /// Only the few kinds the bot reacts to are kept, and they are handled later on the bot's own tick.
    /// </summary>
    public void Receive(GamePacket packet)
    {
        if (packet is SCNotifyResurrectionPacket)
        {
            // Not kept with the others, a dead bot does not look through them
            bot.Brain.OfferRevive();
            return;
        }

        if (packet is not (SCAskToJoinTeamPacket or SCChatMessagePacket or SCDuelChallengedPacket or SCDuelEndedPacket or SCCanStartTradePacket
            or SCTradeLockUpdatePacket or SCTradeOkUpdatePacket or SCTradeMadePacket or SCTradeCanceledPacket
            or SCExpeditionInvitationPacket or SCFamilyInvitationPacket or SCLootDicePacket or SCInviteToInstantGamePacket
            or SCTradeStartedPacket))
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
        _guide = null;
        _assist = true;
        _inBotGroup = false;
        _isFollowing = false;
        _rollsDueAt = default;
        _caller = null;
        bot.Party.Reset();
        bot.Orders.Reset();
        _duelOpponent = null;
        _tradePartner = null;
        Chatter.Reset();
        bot.Expeditions.Reset();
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

        UpdateDuel(character);
        UpdateTrade(character);
        UpdateGroupCall(character);

        // A moment after the roll window opened, the way a player needs a second to look at the item
        if (_rollsDueAt != default && DateTime.UtcNow >= _rollsDueAt)
        {
            _rollsDueAt = default;
            BotTactics.AnswerRolls(bot, character);
        }

        while (_inbox.TryDequeue(out var packet))
        {
            switch (packet)
            {
                case SCAskToJoinTeamPacket:
                    AnswerInvite(character);
                    break;
                case SCDuelChallengedPacket challenge:
                    AnswerDuel(character, challenge);
                    break;
                case SCDuelEndedPacket ended:
                    DuelEnded(character, ended);
                    break;
                case SCCanStartTradePacket trade:
                    AnswerTrade(character, trade);
                    break;
                case SCTradeLockUpdatePacket or SCTradeOkUpdatePacket:
                    FollowTrade(packet);
                    break;
                case SCTradeMadePacket:
                    EndTrade(character, true);
                    break;
                case SCTradeCanceledPacket:
                    EndTrade(character, false);
                    break;
                case SCChatMessagePacket chat:
                    HandleChat(character, chat);
                    break;
                case SCExpeditionInvitationPacket expeditionInvite:
                    bot.Expeditions.AnswerExpeditionInvite(character, expeditionInvite);
                    break;
                case SCLootDicePacket:
                    if (_rollsDueAt == default)
                        _rollsDueAt = DateTime.UtcNow + TimeSpan.FromSeconds(2);
                    break;
                case SCTradeStartedPacket started:
                    OfferInTrade(character, started);
                    break;
                case SCInviteToInstantGamePacket:
                    bot.Arena.Invited(DateTime.UtcNow);
                    break;
                case SCFamilyInvitationPacket familyInvite:
                    bot.Expeditions.AnswerFamilyInvite(character, familyInvite);
                    break;
            }
        }

        Chatter.Update(character, DateTime.UtcNow);
        bot.Expeditions.Update(character, DateTime.UtcNow);
    }

    /// <summary>
    /// The leader's target, when the leader is fighting it. A bot in a party helps with that before anything else.
    /// </summary>
    public Unit GetAssistTarget()
    {
        var leader = Leader;
        var character = bot.Character;
        if (leader == null || !_assist || character == null || bot.Orders.Stance != BotStance.Assist)
            return null;

        return bot.Party.AssistTarget(character, leader);
    }

    private void UpdateLeader(Character character)
    {
        Character leader = null;
        var now = DateTime.UtcNow;
        var team = TeamManager.Instance.GetActiveTeamByUnit(character.Id);
        if (team != null && team.OwnerId != character.Id)
        {
            var owner = WorldManager.Instance.GetCharacterById(team.OwnerId);
            if (owner is { IsOnline: true })
            {
                // A bot is only followed while it leads a party of bots, not in a party made for founding an expedition
                if (!BotManager.IsBot(owner) || BotManager.Instance.GetBot(owner.Name)?.Party.LeadsGroup(now) == true)
                    leader = owner;
            }
        }
        else if (team != null && bot.Party.LeadsGroupUntil != default && now >= bot.Party.LeadsGroupUntil)
        {
            bot.Party.LeadsGroupUntil = default;
            LeaveTeam(character);
            team = null;
        }

        // The party leader went offline or is a bot, so the bot goes with a player who is still there
        if (leader == null && team != null && !bot.Party.LeadsGroup(now))
            leader = FirstPlayer(team);

        // The bot that led this party of bots is done leading, so everyone goes their own way again.
        // A raid that lost its leader has made one of the others its owner.
        if (team != null && leader == null && _inBotGroup)
            LeaveTeam(character);

        if (!ReferenceEquals(leader, _leader))
        {
            _guide = null;
        }
        else if (_guide != null && (!_guide.IsOnline || team == null || team.GetIndex(_guide.Id) < 0))
        {
            _guide = null;
            if (_isFollowing)
                FollowLeader();
        }

        if (leader != null)
        {
            var (right, back) = bot.Party.Slot(character, _guide ?? leader);
            bot.Mover.SetFollowSlot(right, back);
        }

        if (ReferenceEquals(leader, _leader))
        {
            ResumeFollow(character);
            return;
        }

        var hadLeader = _leader != null;
        var wasBotGroup = _inBotGroup;
        _leader = leader;

        // What one leader ordered does not hold for the next one, or for a bot on its own
        bot.Orders.Reset();
        if (leader != null)
        {
            // Joined a party, or the party got a new leader
            if (!hadLeader)
                _grindBeforeParty = _caller != null ? _grindBeforeCall : bot.Brain.Grind;
            if (_caller != null)
            {
                BotTactics.CountGroupCallJoined();
                _caller = null;
            }

            _inBotGroup = BotManager.IsBot(leader);
            _assist = true;
            bot.Brain.Grind = false;
            FollowLeader();
            Logger.Info($"Bot {bot.Name} now follows party leader {leader.Name}");
            if (!_inBotGroup)
                Chatter.React(character, BotChatEvent.PartyJoined, leader.Name, 80);
        }
        else
        {
            _inBotGroup = false;
            _isFollowing = false;
            bot.Mover.SetFollowSlot(0f, 0f);
            bot.Mover.Stop();
            // Back to what it did before it joined
            bot.Brain.Grind = _grindBeforeParty;
            Logger.Info($"Bot {bot.Name} is no longer in a party it follows");
            if (!wasBotGroup)
                Chatter.React(character, BotChatEvent.PartyLeft, null, 60);
        }
    }

    private static Character FirstPlayer(Team.Team team)
    {
        foreach (var member in team.Members)
        {
            if (member?.Character is { IsOnline: true } player && !BotManager.IsBot(player))
                return player;
        }

        return null;
    }

    /// <summary>
    /// The member of the bot's party with this id, null for everybody else
    /// </summary>
    private static Character FindMember(Character character, uint id)
    {
        var team = TeamManager.Instance.GetActiveTeamByUnit(character.Id);
        var index = team?.GetIndex(id) ?? -1;
        return index < 0 ? null : team.Members[index]?.Character;
    }

    /// <summary>
    /// Has the bot walk after its leader until it is told otherwise
    /// </summary>
    public void FollowLeader()
    {
        _isFollowing = true;
        if (Leader is { } leader)
            bot.Mover.Follow(leader);
    }

    /// <summary>
    /// The mover lets go of a leader that went to another world, and a duel or a step out of a boss's reach ends in a stop
    /// </summary>
    private void ResumeFollow(Character character)
    {
        var leader = Leader;
        if (leader == null || !_isFollowing || leader.ObjId == 0 || bot.Mover.Mode != BotMoveMode.None || character.IsInDuel || bot.Arena.InGame
            || bot.Brain.IsFallingBack)
            return;
        if (leader.Transform.InstanceId == character.Transform.InstanceId)
            bot.Mover.Follow(leader);
    }

    /// <summary>
    /// How far away a challenger may stand for a bot to take the duel, in meters
    /// </summary>
    public const float DuelRange = 30f;

    /// <summary>
    /// Whether a bot takes a duel. It turns down a challenge when it is busy fighting, hurt, or the challenger is not nearby.
    /// </summary>
    public static bool ShouldAcceptDuel(bool enabled, bool fighting, bool inDuel, int healthPercent, int minHealthPercent, float distance)
    {
        return enabled && !fighting && !inDuel && healthPercent >= minHealthPercent && distance <= DuelRange;
    }

    private void AnswerDuel(Character character, SCDuelChallengedPacket challenge)
    {
        uint challengerId;
        try
        {
            // The packet keeps who challenged to itself, so it is written out and read back the way a client would
            challengerId = new PacketStream(challenge.Write(new PacketStream()).GetBytes()).ReadUInt32();
        }
        catch (Exception e)
        {
            Logger.Debug(e, $"Bot {bot.Name} could not read a duel challenge");
            return;
        }

        var challenger = WorldManager.Instance.GetCharacterById(challengerId);
        var distance = challenger != null && challenger.Transform.InstanceId == character.Transform.InstanceId
            ? character.GetDistanceTo(challenger)
            : float.MaxValue;
        var fighting = bot.Brain.Target != null || character.IsInBattle;
        var accept = ShouldAcceptDuel(Config.AcceptDuels, fighting, character.IsInDuel || _duelOpponent != null,
            character.Hpp, Config.DuelMinHealthPercent, distance);

        // The answer a client gives: no error to accept, "target rejected duel" to turn it down
        var answer = accept ? (short)0 : (short)ErrorMessageType.TargetRejectedDuel;
        bot.Send<CSStartDuelPacket>(stream =>
        {
            stream.Write(challengerId);
            stream.Write(answer);
        });

        Logger.Info($"Bot {bot.Name} {(accept ? "accepted" : "turned down")} a duel with {challenger?.Name ?? challengerId.ToString()}");
        Chatter.React(character, accept ? BotChatEvent.DuelAccepted : BotChatEvent.DuelDeclined, challenger?.Name, 75);
        if (!accept || !character.IsInDuel)
            return;

        // The server counts down three seconds before the fight is on
        _duelOpponent = challenger;
        _duelFightAt = DateTime.UtcNow.AddSeconds(3.5);
        bot.Mover.Stop();
    }

    /// <summary>
    /// How near someone has to stand to trade with a bot, in meters
    /// </summary>
    public const float TradeRange = 12f;

    /// <summary>
    /// Whether a bot opens a trade window with someone who asks. It only ever receives, so the worst a stranger
    /// can do is give it something.
    /// </summary>
    public static bool ShouldAcceptTrade(bool enabled, bool fighting, bool inDuel, bool alreadyTrading, bool fromBot, float distance)
    {
        return enabled && !fighting && !inDuel && !alreadyTrading && !fromBot && distance <= TradeRange;
    }

    /// <summary>
    /// Someone asked the bot to trade. It opens the window when it has time, and otherwise says no out loud:
    /// the server has no way to refuse a trade, an unanswered request just runs out.
    /// </summary>
    private void AnswerTrade(Character character, SCCanStartTradePacket trade)
    {
        Character other = null;
        uint otherObjId = 0;
        try
        {
            otherObjId = new PacketStream(trade.Write(new PacketStream()).GetBytes()).ReadBc();
            other = WorldManager.Instance.GetCharacterByObjId(otherObjId);
        }
        catch (Exception e)
        {
            Logger.Debug(e, $"Bot {bot.Name} could not read a trade request");
        }

        var distance = other != null && other.Transform.InstanceId == character.Transform.InstanceId
            ? character.GetDistanceTo(other)
            : float.MaxValue;
        var fighting = bot.Brain.Target != null || character.IsInBattle;
        var accept = other != null && ShouldAcceptTrade(Config.AcceptTrades, fighting, character.IsInDuel, _tradePartner != null,
            BotManager.IsBot(other), distance);

        Logger.Info($"Bot {bot.Name} {(accept ? "opened" : "turned down")} a trade with {other?.Name ?? "someone"}");
        if (!accept)
        {
            Chatter.React(character, BotChatEvent.TradeDeclined, other?.Name, 100);
            return;
        }

        // Field order of CSStartTradePacket: who asked
        bot.Send<CSStartTradePacket>(stream => stream.WriteBc(otherObjId));
        _tradePartner = other;
        _tradeDeadline = DateTime.UtcNow + s_tradeTimeout;
        bot.Mover.PauseUntil(_tradeDeadline);
        Chatter.React(character, BotChatEvent.TradeAccepted, other.Name, 60);
    }

    /// <summary>
    /// The bot puts nothing up itself and agrees to whatever the other side offers: it locks once they have
    /// locked and confirms once they have confirmed
    /// </summary>
    private void FollowTrade(GamePacket packet)
    {
        if (_tradePartner == null)
            return;

        try
        {
            // Both packets are two flags: mine, then the other side's
            var stream = new PacketStream(packet.Write(new PacketStream()).GetBytes());
            var mine = stream.ReadBoolean();
            var theirs = stream.ReadBoolean();
            if (!theirs || mine)
                return;

            if (packet is SCTradeLockUpdatePacket)
                bot.Send<CSTradeLockPacket>(body => body.Write(true));
            else
                bot.Send<CSTradeOkPacket>();
        }
        catch (Exception e)
        {
            Logger.Debug(e, $"Bot {bot.Name} could not read a trade update");
        }
    }

    /// <summary>
    /// A trade the bot asked for itself has opened, so it puts up what its leader asked it to hand over
    /// </summary>
    private void OfferInTrade(Character character, SCTradeStartedPacket started)
    {
        try
        {
            var otherObjId = new PacketStream(started.Write(new PacketStream()).GetBytes()).ReadBc();
            var partner = bot.Orders.TradeStarted(character, otherObjId);
            if (partner == null)
                return;

            _tradePartner = partner;
            _tradeDeadline = DateTime.UtcNow + s_tradeTimeout;
            bot.Mover.PauseUntil(_tradeDeadline);
        }
        catch (Exception e)
        {
            Logger.Debug(e, $"Bot {bot.Name} could not read the start of a trade");
        }
    }

    private void EndTrade(Character character, bool made)
    {
        var partner = _tradePartner;
        if (partner == null)
            return;

        _tradePartner = null;
        bot.Mover.PauseUntil(default);
        Logger.Info($"Bot {bot.Name}'s trade with {partner.Name} {(made ? "went through" : "was called off")}");
        if (made)
            Chatter.React(character, BotChatEvent.TradeDone, partner.Name, 100);
    }

    /// <summary>
    /// A trade window nobody finishes is closed after a while, the bot would otherwise stand there for good
    /// </summary>
    private void UpdateTrade(Character character)
    {
        if (_tradePartner == null || DateTime.UtcNow < _tradeDeadline)
            return;

        // Field order of CSCancelTradePacket
        bot.Send<CSCancelTradePacket>(stream => stream.Write(0));
        EndTrade(character, false);
    }

    /// <summary>
    /// How a duel ended for one of the two fighters. The server names the winner first and the loser second,
    /// except for a draw.
    /// </summary>
    public static BotChatEvent DuelOutcome(uint ownId, uint firstId, uint secondId, DuelDetType result)
    {
        if (result == DuelDetType.Draw || (firstId != ownId && secondId != ownId))
            return BotChatEvent.DuelDraw;

        return firstId == ownId ? BotChatEvent.DuelWon : BotChatEvent.DuelLost;
    }

    /// <summary>
    /// A duel is over: a word for the opponent, the way players say "gf" or gloat a little
    /// </summary>
    private void DuelEnded(Character character, SCDuelEndedPacket ended)
    {
        try
        {
            // Field order of SCDuelEndedPacket
            var stream = new PacketStream(ended.Write(new PacketStream()).GetBytes());
            var firstId = stream.ReadUInt32();
            var secondId = stream.ReadUInt32();
            stream.ReadBc();
            stream.ReadBc();
            var result = (DuelDetType)stream.ReadByte();

            var outcome = DuelOutcome(character.Id, firstId, secondId, result);
            var opponent = WorldManager.Instance.GetCharacterById(firstId == character.Id ? secondId : firstId);
            Logger.Info($"Bot {bot.Name} finished a duel with {opponent?.Name ?? "someone"}: {outcome}");
            Chatter.React(character, outcome, opponent?.Name, 90);
        }
        catch (Exception e)
        {
            Logger.Debug(e, $"Bot {bot.Name} could not read how a duel ended");
        }
    }

    /// <summary>
    /// Fights the duel the bot accepted, and lets go of it when it is over
    /// </summary>
    private void UpdateDuel(Character character)
    {
        var opponent = _duelOpponent;
        if (opponent == null)
            return;

        if (!character.IsInDuel || opponent.ObjId == 0)
        {
            // Won, lost, or the other side walked away. The brain drops the target by itself once it is no longer hostile.
            _duelOpponent = null;
            return;
        }

        if (DateTime.UtcNow >= _duelFightAt && !ReferenceEquals(bot.Brain.Target, opponent))
            bot.Brain.Attack(opponent);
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
        if (type is ChatType.Clan or ChatType.Family)
        {
            bot.Expeditions.Heard(character, type, senderId, message);
            return;
        }

        if (type is not (ChatType.Whisper or ChatType.Party or ChatType.Raid or ChatType.RaidLeader))
        {
            Chatter.Heard(character, type, senderId, message);
            return;
        }

        // Every player in the party gives orders, somebody outside of it cannot walk off with its bots
        var argument = "";
        var speaker = _leader == null ? null : FindMember(character, senderId);
        var command = BotChatCommand.None;
        var isPicked = type == ChatType.Whisper;
        var isAnswering = true;
        if (speaker != null && BotPartyCallRules.MayOrder(speaker.Id == _leader.Id, BotManager.IsBot(speaker)))
        {
            if (isPicked)
            {
                command = BotChatCommands.Parse(message, out argument);
            }
            else
            {
                var call = BotPartyCallRules.Read(message, BotParty.Listeners(character, speaker, type != ChatType.Party));
                if (call.Unclear.Length > 0)
                {
                    if (call.IsSpeaker(character.Name))
                        Say(speaker, $"There is more than one {call.Unclear} here, who do you mean?");
                    return;
                }

                command = BotChatCommands.Parse(call.Order, out argument);
                if (command == BotChatCommand.None || !call.IsFor(character.Name))
                    return;

                isAnswering = call.IsSpeaker(character.Name) || call.IsAddressed && BotPartyCallRules.EveryoneAnswers(command);
                if (BotPartyCallRules.NeedsAddress(command) && !call.IsAddressed)
                {
                    // "tank is low" is conversation and no order
                    if (isAnswering && (BotChatCommands.RoleOf(command) == null || argument.Length == 0))
                        Say(speaker, $"Start with whom you mean, like {character.Name} {message.Trim()}, or with all");
                    return;
                }

                if (command == BotChatCommand.Give && call.Called.Count > 1)
                {
                    if (isAnswering)
                        Say(speaker, "We can only trade with you one at a time, name one of us");
                    return;
                }

                isPicked = call.IsAddressed;
            }
        }

        if (command == BotChatCommand.None)
        {
            // Not an order: a whisper is small talk, party and raid chat is left alone
            if (type == ChatType.Whisper)
                Chatter.Heard(character, type, senderId, message);
            return;
        }

        // An order to several bots is confirmed by one of them
        void Answer(string text)
        {
            if (isAnswering)
                Say(speaker, text);
        }

        switch (command)
        {
            case BotChatCommand.Follow:
                _assist = true;
                bot.Brain.Grind = false;
                _guide = speaker.Id == _leader.Id ? null : speaker;
                FollowLeader();
                Answer("Following you");
                break;
            case BotChatCommand.Stay:
                _assist = false;
                _isFollowing = false;
                bot.Brain.StopCombat();
                bot.Mover.Stop();
                Answer("Staying here");
                break;
            case BotChatCommand.Attack:
                _assist = true;
                if (speaker.CurrentTarget is Unit target && bot.Brain.Attack(target))
                    Answer("Attacking your target");
                else
                    Answer("I cannot attack that");
                break;
            case BotChatCommand.Grind:
                _assist = false;
                _isFollowing = false;
                bot.Mover.Stop();
                bot.Brain.Grind = true;
                Answer("Hunting around here");
                break;
            case BotChatCommand.Leave:
                Answer("Leaving the party");
                LeaveTeam(character);
                break;
            case BotChatCommand.Help:
                Answer(BotChatCommands.HelpText);
                Answer(BotChatCommands.AddressHelpText);
                break;
            case BotChatCommand.Role:
                Answer($"I am the {RoleName(bot.Party.Role(character))}");
                break;
            case BotChatCommand.RoleTank or BotChatCommand.RoleHealer or BotChatCommand.RoleDamage:
                bot.Party.SetRole(BotChatCommands.RoleOf(command) ?? BotRole.Damage);
                Answer($"I am the {RoleName(bot.Party.Role(character))} now");
                break;
            default:
                if (bot.Orders.Handle(character, speaker, command, argument, isPicked, Answer))
                    break;

                if (BotChatCommands.FormationOf(command) is { } formation)
                {
                    bot.Party.Formation = formation;
                    _assist = true;
                    bot.Brain.Grind = false;
                    FollowLeader();
                    if (isPicked)
                        Answer($"Formation: {formation.ToString().ToLowerInvariant()}");
                }

                break;
        }
    }

    /// <summary>
    /// Reads what was typed. The mark a game master gets in front of it is not part of an order.
    /// </summary>
    private static bool TryReadChat(SCChatMessagePacket chat, out ChatType type, out uint senderId, out string message)
    {
        type = chat.Type;
        senderId = chat.Sender?.Id ?? 0;
        message = chat.Message;
        return senderId != 0 && message != null;
    }

    /// <summary>
    /// Whispers something to a player
    /// </summary>
    public void Tell(Character to, string message) => Say(to, message);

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

    /// <summary>True when the bot is free to walk to a player who calls for a group</summary>
    public bool CanAnswerGroupCall(Character character)
    {
        return _leader == null && _caller == null && bot.Brain.Grind && !bot.Brain.Outing.IsBusy && !character.IsDead && !character.IsInDuel
               && !bot.Brain.PackRunner.IsBusy && TeamManager.Instance.GetActiveTeamByUnit(character.Id) == null;
    }

    /// <summary>
    /// A player called for a group and this bot goes. It walks to the player and asks for an invite there.
    /// </summary>
    public void AnswerGroupCall(Character caller, DateTime now)
    {
        _caller = caller;
        _callSaid = false;
        _callUntil = now + TimeSpan.FromSeconds(Math.Max(30, Config.GroupFinderWaitSeconds) + 120);
        _grindBeforeCall = bot.Brain.Grind;
        bot.Brain.Grind = false;
        _callFollowing = false;
        _callGoal = caller.Transform.World.Position;
        bot.Mover.Goto(_callGoal);
        BotTactics.CountGroupCall();
        Logger.Info($"Bot {bot.Name} goes to {caller.Name}, who called for a group");
    }

    private void UpdateGroupCall(Character character)
    {
        var caller = _caller;
        if (caller == null)
            return;

        var now = DateTime.UtcNow;
        var gone = !caller.IsOnline || caller.ObjId == 0 || caller.Transform.InstanceId != character.Transform.InstanceId;
        if (gone || now >= _callUntil)
        {
            // No invite came, back to what it did before
            _caller = null;
            bot.Mover.Stop();
            bot.Brain.Grind = _grindBeforeCall;
            return;
        }

        // A follower that is far behind gets moved to its target at once, so the long way is walked as a plain trip
        var distance = character.GetDistanceTo(caller);
        var callerAt = caller.Transform.World.Position;
        if (!_callFollowing && distance <= CallFollowReach)
        {
            _callFollowing = true;
            bot.Mover.Follow(caller);
        }
        else if (!_callFollowing && (callerAt - _callGoal).Length() > 15f)
        {
            _callGoal = callerAt;
            bot.Mover.Goto(_callGoal);
        }

        if (_callSaid || distance > CallReach)
            return;

        _callSaid = true;
        _callUntil = now + TimeSpan.FromSeconds(Math.Max(30, Config.GroupFinderWaitSeconds));
        Say(caller, $"I can join, invite me. I am the {RoleName(bot.Party.Role(character))}");
    }

    private static string RoleName(BotRole role)
    {
        return role switch
        {
            BotRole.Tank => "tank",
            BotRole.Healer => "healer",
            _ => "damage dealer"
        };
    }

    /// <summary>Has the bot leave the party or raid it is in</summary>
    public void LeaveGroup(Character character) => LeaveTeam(character);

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
