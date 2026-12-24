using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>Business a bot has in town</summary>
public enum BotErrandKind
{
    None,

    /// <summary>Selling to a merchant because the bag is filling up</summary>
    Sell,

    /// <summary>Emptying the mailbox</summary>
    Mail,

    /// <summary>A turn at the auction house</summary>
    Auction
}

public enum BotErrandState
{
    None,

    /// <summary>On the way to the place</summary>
    Travelling,

    /// <summary>Standing at the merchant, the auctioneer or the mailbox, the business may be done now</summary>
    AtPlace,

    /// <summary>Done, hanging around for a moment</summary>
    Idling
}

/// <summary>What a bot does while it hangs around in town</summary>
public enum BotTownIdle
{
    None,
    Stand,
    Emote
}

/// <summary>
/// Sends a bot to town when it has business there, the way a player walks to the merchant, the auctioneer or the
/// mailbox, and reports when it stands next to one. The business itself stays with <see cref="BotOutfitter"/> and
/// <see cref="BotTrader"/>, which the brain lets work only then. After an errand the bot may hang around a little.
/// </summary>
public class BotErrands(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How far from an NPC or a mailbox the bot stops, in meters</summary>
    private const float StandOffDistance = 2.5f;

    /// <summary>Shortest time at a place, so the bot does not turn on its heel</summary>
    private const int MinStaySeconds = 3;

    /// <summary>A bot does not start to play this close to somebody who does, in meters</summary>
    private const float MusicDistance = 40f;

    /// <summary>How often a bot says something about the song it plays</summary>
    private const int MusicChatPercent = 30;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(20);
    private static readonly object s_emoteLock = new();
    private static List<uint> s_emotes;

    private static int s_started;
    private static int s_done;
    private static int s_notDone;
    private static int s_noPlace;
    private static int s_travelFailed;
    private static int s_idles;
    private static int s_emotesUsed;
    private static readonly int[] s_startedByKind = new int[4];
    private static long s_nextErrorLog;

    private readonly DateTime[] _retryAt = new DateTime[4];
    private DateTime _nextCheck;
    private DateTime _arrivedAt;
    private DateTime _idleUntil;
    private uint _musicBuff;
    private static int s_songs;
    private readonly BotChair _chair = new(bot);
    private DateTime _anywhereUntil;
    private DateTime _lastMailVisit;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: the errands of all bots since the server started</summary>
    public static string Diagnostics =>
        $"{s_started} started ({s_startedByKind[(int)BotErrandKind.Sell]} sell, {s_startedByKind[(int)BotErrandKind.Mail]} mail, "
        + $"{s_startedByKind[(int)BotErrandKind.Auction]} auction), {s_done} done, {s_notDone} got there and could not do it, "
        + $"{s_travelFailed} did not get there, {s_noPlace} had no place in reach, {s_idles} town idles, {s_emotesUsed} emotes"
        + (s_emotes == null ? "" : $" of {s_emotes.Count} known");

    /// <summary>Takes the bot to the place of its errand. Free for other trips while <see cref="State"/> is None.</summary>
    public BotTraveller Traveller { get; } = new(bot);

    public BotErrandKind Kind { get; private set; }

    public BotErrandState State { get; private set; }

    /// <summary>True while the bot is on an errand or hanging around after one</summary>
    public bool IsBusy => State != BotErrandState.None;

    /// <summary>True while the bot sits on a chair</summary>
    public bool IsSitting => _chair.IsSitting;

    /// <summary>
    /// Whether <see cref="BotTrader"/> may work now: the bot stands at an auctioneer or a mailbox, errands are off,
    /// or there is neither in reach and the bot does it from where it stands for a while
    /// </summary>
    public bool MayTrade => !Config.Errands
                            || (State == BotErrandState.AtPlace && Kind is BotErrandKind.Auction or BotErrandKind.Mail)
                            || DateTime.UtcNow < _anywhereUntil;

    /// <summary>
    /// True while the bot is on its way to a merchant or stands at one, when nothing in its bag should be thrown out
    /// </summary>
    public bool IsSelling => Kind == BotErrandKind.Sell && State is BotErrandState.Travelling or BotErrandState.AtPlace;

    /// <summary>What the bot is doing, in a few words, for the bot list. Empty when it is not on an errand.</summary>
    public string Status => State switch
    {
        BotErrandState.Travelling => $"going to {PlaceName(Kind)}",
        BotErrandState.AtPlace => $"at {PlaceName(Kind)}",
        BotErrandState.Idling when _musicBuff != 0 => "playing music in town",
        BotErrandState.Idling when _chair.IsSitting => "sitting in town",
        BotErrandState.Idling => "hanging around in town",
        _ => ""
    };

    #region Rules

    /// <summary>
    /// The errand a bot should run now, the most pressing first: a full bag, then mail, then the auction house
    /// </summary>
    /// <param name="sellEnabled">Whether bots sell to merchants at all</param>
    /// <param name="freeSlots">Free bag slots</param>
    /// <param name="sellBelowFreeSlots">The bag counts as filling up with fewer free slots than this</param>
    /// <param name="tradeEnabled">Whether bots use the auction house and mail at all</param>
    /// <param name="mailDue">Whether the bot's next look into the mailbox is due</param>
    /// <param name="unreadMail">New mails the bot knows of</param>
    /// <param name="minutesSinceMailVisit">How long ago the bot was at a mailbox</param>
    /// <param name="mailVisitMinutes">How often a bot goes to a mailbox without knowing of new mail</param>
    /// <param name="tradeDue">Whether the bot's next turn at the auction house is due</param>
    public static BotErrandKind Due(bool sellEnabled, int freeSlots, int sellBelowFreeSlots, bool tradeEnabled, bool mailDue,
        int unreadMail, double minutesSinceMailVisit, int mailVisitMinutes, bool tradeDue)
    {
        if (sellEnabled && freeSlots < sellBelowFreeSlots)
            return BotErrandKind.Sell;
        if (!tradeEnabled)
            return BotErrandKind.None;
        if (mailDue && (unreadMail > 0 || minutesSinceMailVisit >= mailVisitMinutes))
            return BotErrandKind.Mail;

        return tradeDue ? BotErrandKind.Auction : BotErrandKind.None;
    }

    /// <summary>
    /// The number of free bag slots below which a bot wants to sell. The same as <see cref="BotOutfitter"/> uses.
    /// </summary>
    public static int SellBelowFreeSlots(int bagMinFreeSlots)
    {
        return Math.Max(0, bagMinFreeSlots) * 2;
    }

    /// <summary>
    /// What kind of place an errand is run at
    /// </summary>
    public static BotTravelPurpose PlaceOf(BotErrandKind kind)
    {
        return kind switch
        {
            BotErrandKind.Sell => BotTravelPurpose.Merchant,
            BotErrandKind.Mail => BotTravelPurpose.Mail,
            BotErrandKind.Auction => BotTravelPurpose.Auction,
            _ => BotTravelPurpose.None
        };
    }

    /// <summary>
    /// Whether a bot standing at the place of its errand may leave
    /// </summary>
    /// <param name="stillDue">Whether the business is still waiting to be done</param>
    /// <param name="secondsThere">How long the bot has stood there</param>
    /// <param name="minSeconds">Shortest stay</param>
    /// <param name="maxSeconds">Longest stay, after which the bot gives up</param>
    /// <returns>Leave: whether to go. Done: whether the business got done.</returns>
    public static (bool Leave, bool Done) Finished(bool stillDue, double secondsThere, int minSeconds, int maxSeconds)
    {
        if (!stillDue)
            return (secondsThere >= minSeconds, true);

        return (secondsThere >= Math.Max(minSeconds, maxSeconds), false);
    }

    /// <summary>
    /// What a bot does after an errand
    /// </summary>
    /// <param name="enabled">Whether bots hang around at all</param>
    /// <param name="idlePercent">How often they do</param>
    /// <param name="emotePercent">How often one that does uses an emote</param>
    /// <param name="hasEmotes">Whether the game data offers any emote</param>
    /// <param name="idleRoll">A roll from 0 to 99</param>
    /// <param name="emoteRoll">A second roll from 0 to 99</param>
    public static BotTownIdle PickIdle(bool enabled, int idlePercent, int emotePercent, bool hasEmotes, int idleRoll, int emoteRoll)
    {
        if (!enabled || idleRoll >= idlePercent)
            return BotTownIdle.None;

        return hasEmotes && emoteRoll < emotePercent ? BotTownIdle.Emote : BotTownIdle.Stand;
    }

    /// <summary>
    /// How long a bot hangs around, between the two settings whichever way round they were given
    /// </summary>
    public static int IdleSeconds(int min, int max, Random random)
    {
        var low = Math.Max(1, Math.Min(min, max));
        var high = Math.Max(low, Math.Max(min, max));
        return random.Next(low, high + 1);
    }

    #endregion

    /// <summary>
    /// Forgets everything, for when the bot leaves the world or a player takes it over. Does not touch the mover.
    /// </summary>
    public void Reset()
    {
        StopMusic(bot.Character);
        _chair.GetUp(bot.Character);
        Kind = BotErrandKind.None;
        State = BotErrandState.None;
        _anywhereUntil = default;
        _nextCheck = default;
        Traveller.Reset();
    }

    /// <summary>
    /// Called on every decision tick on which the bot is on its own and not fighting
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time</param>
    /// <param name="trader">The bot's auction house helper, asked whether a turn or the mail is due</param>
    /// <returns>True while the bot is busy with an errand and should not start anything else</returns>
    public bool Update(Character character, DateTime now, BotTrader trader)
    {
        if (!Config.Errands)
        {
            if (State != BotErrandState.None)
                Reset();
            return false;
        }

        try
        {
            switch (State)
            {
                case BotErrandState.Travelling:
                    if (Traveller.Update(character, now))
                        return true;

                    if (!Traveller.Arrived)
                    {
                        Interlocked.Increment(ref s_travelFailed);
                        GiveUp(now);
                        return false;
                    }

                    State = BotErrandState.AtPlace;
                    _arrivedAt = now;
                    if (Kind == BotErrandKind.Mail)
                        _lastMailVisit = now;
                    return true;

                case BotErrandState.AtPlace:
                    var (leave, done) = Finished(StillDue(character, now, trader), (now - _arrivedAt).TotalSeconds, MinStaySeconds, Config.ErrandStaySeconds);
                    if (!leave)
                        return true;

                    if (done)
                        Interlocked.Increment(ref s_done);
                    else
                        Interlocked.Increment(ref s_notDone);
                    if (!done)
                        _retryAt[(int)Kind] = now + RetryTime;

                    return StartIdle(character, now);

                case BotErrandState.Idling:
                    if (_chair.IsBusy && _chair.Update(character, now))
                        _idleUntil = now + TimeSpan.FromSeconds(IdleSeconds(Config.TownSitSeconds / 3, Config.TownSitSeconds, Random.Shared));
                    if (now < _idleUntil)
                        return true;

                    EndIdle(character);
                    return false;

                default:
                    return Start(character, now, trader);
            }
        }
        catch (Exception e)
        {
            var ticks = DateTime.UtcNow.Ticks;
            var next = Interlocked.Read(ref s_nextErrorLog);
            if (ticks >= next && Interlocked.CompareExchange(ref s_nextErrorLog, ticks + TimeSpan.TicksPerMinute, next) == next)
                Logger.Warn(e, $"Bot {bot.Name} had trouble with an errand");

            Traveller.Cancel(false);
            Kind = BotErrandKind.None;
            State = BotErrandState.None;
            _nextCheck = now + RetryTime;
            return false;
        }
    }

    /// <summary>
    /// Ends the hanging around at once, for when the bot is attacked or called away
    /// </summary>
    public void EndIdle(Character character)
    {
        if (State != BotErrandState.Idling)
            return;

        StopMusic(character);
        _chair.GetUp(character);
        Kind = BotErrandKind.None;
        State = BotErrandState.None;
    }

    private static TimeSpan RetryTime => TimeSpan.FromMinutes(Math.Max(1, Config.ErrandRetryMinutes));

    private static string PlaceName(BotErrandKind kind)
    {
        return kind switch
        {
            BotErrandKind.Sell => "a merchant",
            BotErrandKind.Mail => "a mailbox",
            BotErrandKind.Auction => "an auctioneer",
            _ => "town"
        };
    }

    /// <summary>
    /// Looks whether an errand is due and sets out on it
    /// </summary>
    private bool Start(Character character, DateTime now, BotTrader trader)
    {
        if (now < _nextCheck)
            return false;
        _nextCheck = now + s_checkInterval;

        // Spread out, or every bot would walk to a mailbox within minutes of the server start
        if (_lastMailVisit == default)
            _lastMailVisit = now - TimeSpan.FromMinutes(Random.Shared.NextDouble() * Math.Max(1, Config.ErrandMailMinutes));

        var kind = WhatIsDue(character, now, trader);
        if (kind == BotErrandKind.None)
            return false;

        var position = character.Transform.World.Position;
        var purpose = PlaceOf(kind);
        var map = BotTravelGraph.Get(character.ParentWorld);

        // Not to an NPC of a faction that is at war with the bot's
        var relations = new Dictionary<uint, bool>();
        bool Usable(BotTravelPoint point)
        {
            if (point.FactionId == 0 || character.Faction == null)
                return true;
            if (relations.TryGetValue(point.FactionId, out var known))
                return known;

            var faction = FactionManager.Instance.GetFaction((FactionsEnum)point.FactionId);
            var usable = faction == null || character.Faction.GetRelationState(faction) != RelationState.Hostile;
            relations[point.FactionId] = usable;
            return usable;
        }

        var node = map?.Nearest(position, purpose, 0, 0, Config.ErrandMaxDistance, Usable);
        var place = node == null ? null : BotTravelRules.NearestPoint(node, position, purpose, Usable);
        if (place == null)
        {
            Interlocked.Increment(ref s_noPlace);
            NoPlace(kind, now);
            return false;
        }

        if (!Traveller.TravelTo(character, BotTravelRules.StandOff(position, place.Value.Position, StandOffDistance), now))
        {
            Interlocked.Increment(ref s_travelFailed);
            NoPlace(kind, now);
            return false;
        }

        Kind = kind;
        State = BotErrandState.Travelling;
        Interlocked.Increment(ref s_started);
        Interlocked.Increment(ref s_startedByKind[(int)kind]);
        return true;
    }

    private BotErrandKind WhatIsDue(Character character, DateTime now, BotTrader trader)
    {
        var (tradeDue, mailDue) = Config.Auction && trader != null ? trader.Due(now) : (false, false);

        // An errand that could not be run a moment ago does not stand in the way of the others
        var maySell = Config.SellToMerchants && now >= _retryAt[(int)BotErrandKind.Sell];
        mailDue = mailDue && now >= _retryAt[(int)BotErrandKind.Mail];
        tradeDue = tradeDue && now >= _retryAt[(int)BotErrandKind.Auction];

        return Due(maySell, character.Inventory.Bag.FreeSlotCount, SellBelowFreeSlots(Config.BagMinFreeSlots),
            Config.Auction && trader != null, mailDue, character.Mails?.UnreadMailCount?.Received ?? 0,
            (now - _lastMailVisit).TotalMinutes, Config.ErrandMailMinutes, tradeDue);
    }

    /// <summary>
    /// Whether the business the bot came for is still waiting. The helpers that do it run on their own timers.
    /// </summary>
    private bool StillDue(Character character, DateTime now, BotTrader trader)
    {
        switch (Kind)
        {
            case BotErrandKind.Sell:
                return character.Inventory.Bag.FreeSlotCount < SellBelowFreeSlots(Config.BagMinFreeSlots);
            case BotErrandKind.Mail:
                return trader != null && trader.Due(now).Mail;
            case BotErrandKind.Auction:
                return trader != null && trader.Due(now).Trade;
            default:
                return false;
        }
    }

    /// <summary>
    /// Nothing of the kind in reach: the errand is left alone for a while. Unless errands are strict the bot
    /// meanwhile trades and reads its mail from where it stands, as bots did before there were errands.
    /// </summary>
    private void NoPlace(BotErrandKind kind, DateTime now)
    {
        _retryAt[(int)kind] = now + RetryTime;
        if (kind != BotErrandKind.Sell && !Config.ErrandsStrict)
            _anywhereUntil = now + RetryTime;
    }

    private void GiveUp(DateTime now)
    {
        NoPlace(Kind, now);
        Kind = BotErrandKind.None;
        State = BotErrandState.None;
    }

    /// <summary>
    /// After the errand: hang around for a moment, or go straight back to work
    /// </summary>
    /// <returns>True when the bot hangs around</returns>
    private bool StartIdle(Character character, DateTime now)
    {
        var random = Random.Shared;
        var emotes = Config.TownIdle ? Emotes() : [];
        var idle = PickIdle(Config.TownIdle, Config.TownIdlePercent, Config.TownIdleEmotePercent, emotes.Count > 0, random.Next(100), random.Next(100));
        if (idle == BotTownIdle.None)
        {
            Kind = BotErrandKind.None;
            State = BotErrandState.None;
            return false;
        }

        State = BotErrandState.Idling;
        _idleUntil = now + TimeSpan.FromSeconds(IdleSeconds(Config.TownIdleSecondsMin, Config.TownIdleSecondsMax, random));
        Interlocked.Increment(ref s_idles);

        if (bot.NearPlayer && StartMusic(character, now, random.Next(100)))
            return true;

        if (bot.NearPlayer && Config.TownSit && random.Next(100) < Config.TownSitPercent && _chair.Look(character, now))
            return true;

        // An emote nobody is there to see is not sent
        if (idle == BotTownIdle.Emote && bot.NearPlayer)
        {
            // What CSExpressEmotionPacket does for a client, without the warning it logs on every use
            var emotionId = emotes[random.Next(emotes.Count)];
            character.BroadcastPacket(new SCEmotionExpressedPacket(character.ObjId, 0, emotionId), true);
            Interlocked.Increment(ref s_emotesUsed);
        }

        return true;
    }

    /// <summary>
    /// Which playing animation goes with an instrument
    /// </summary>
    /// <returns>0 for an item that is not played</returns>
    public static uint MusicBuffOf(ItemCategory category)
    {
        return category switch
        {
            ItemCategory.Lute => (uint)BuffConstants.LutePlay,
            ItemCategory.Flute => (uint)BuffConstants.FlutePlay,
            _ => 0
        };
    }

    /// <summary>
    /// A bot with a lute or a flute plays it for as long as it hangs around
    /// </summary>
    private bool StartMusic(Character character, DateTime now, int roll)
    {
        if (!Config.TownMusic || roll >= Config.TownMusicPercent)
            return false;

        var instrument = character.Inventory.Equipment.GetItemBySlot((int)EquipmentItemSlot.Musical);
        var category = (ItemCategory)(instrument?.Template.CategoryId ?? 0);
        var buffId = MusicBuffOf(category);
        if (buffId == 0)
            return false;

        // Two songs at once are no fun to listen to
        if (WorldManager.GetAround<Character>(character, MusicDistance).Any(IsPlaying))
            return false;

        if (Config.TownMusicSound)
        {
            var song = BotSongs.Pick(Config.TownSongs, Random.Shared);
            var (program, octaves) = BotSongs.SoundOf(category);
            if (BotSongs.ToMidi(song.Score, program, octaves) is { } midi)
            {
                character.BroadcastPacket(new SCSendUserMusicPacket(character.ObjId, character.Name, midi), true);
                _idleUntil = now + TimeSpan.FromSeconds(BotSongs.Seconds(song.Score) + 1f);
                bot.Social.Chatter.React(character, BotChatEvent.SongStarted, song.Title, MusicChatPercent);
            }
        }

        character.Buffs.AddBuff(buffId, character);
        _musicBuff = buffId;
        Interlocked.Increment(ref s_songs);
        return true;
    }

    private static bool IsPlaying(Character character)
    {
        return character.Buffs.CheckBuff((uint)BuffConstants.LutePlay) || character.Buffs.CheckBuff((uint)BuffConstants.FlutePlay);
    }

    private void StopMusic(Character character)
    {
        if (_musicBuff == 0)
            return;

        character?.Buffs.RemoveBuff(_musicBuff);
        character?.BroadcastPacket(new SCPauseUserMusicPacket(character.ObjId), true);
        _musicBuff = 0;
    }

    /// <summary>How often a bot played its instrument in town, for /bot info</summary>
    public static int Songs => s_songs;

    /// <summary>
    /// The emotes bots may use: the ones from the settings, otherwise every emote the game data has an animation for
    /// </summary>
    private static List<uint> Emotes()
    {
        if (s_emotes != null)
            return s_emotes;

        var found = Config.TownIdleEmoteIds is { Count: > 0 } chosen
            ? chosen.ToList()
            : ExpressTextManager.Instance.GetAnimatedExpressIds();

        lock (s_emoteLock)
        {
            if (s_emotes != null)
                return s_emotes;

            s_emotes = found;
        }

        Logger.Info($"Bot town idling: {found.Count} emotes to choose from"
                    + (Config.TownIdleEmoteIds is { Count: > 0 } ? " (from Bots.TownIdleEmoteIds)" : " (every emote with an animation)"));
        return found;
    }
}
