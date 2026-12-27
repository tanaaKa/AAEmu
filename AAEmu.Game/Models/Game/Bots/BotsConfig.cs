using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.Game.Models
{
    public partial class AppConfiguration
    {
        /// <summary>
        /// Settings for server-side player bots. Set them under "Bots" in Config.Local.json
        /// </summary>
        public BotsConfig Bots { get; set; } = new();
    }
}

namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Master switch. When false no bot can be created or logged in
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Bot accounts use ids from this value upwards, one account per bot.
        /// Must stay above every real account id and below int.MaxValue (accounts.account_id is a signed INT)
        /// </summary>
        public uint AccountIdBase { get; set; } = 1_900_000_000;

        /// <summary>
        /// Highest number of bots that may exist, online or offline
        /// </summary>
        public int MaxBots { get; set; } = 50;

        /// <summary>
        /// Bots made with populate each get a random gender and face of the reference character's race.
        /// When false they are all copies of the reference character.
        /// </summary>
        public bool VaryLooks { get; set; } = true;

        /// <summary>
        /// Log every known bot in again after a server start
        /// </summary>
        public bool AutoLogin { get; set; } = true;

        /// <summary>
        /// Seconds to wait after the first server tick before the automatic login starts
        /// </summary>
        public int AutoLoginDelaySeconds { get; set; } = 20;

        /// <summary>
        /// Bots that are logged in automatically after a server start begin hunting right away
        /// </summary>
        public bool AutoGrind { get; set; }

        /// <summary>
        /// The server makes bots by itself after a start until this many exist, spread over the playable races
        /// at their starting places. 0 leaves creating bots to the bot commands. Never more than MaxBots.
        /// </summary>
        public int TargetPopulation { get; set; }

        /// <summary>
        /// How many bots are online at the same time. The others wait offline and take turns, so players see
        /// different characters over a day. 0 keeps every bot online.
        /// </summary>
        public int OnlineTarget { get; set; }

        /// <summary>
        /// Shortest time a bot stays online before it makes room for another one, in minutes. Only with OnlineTarget.
        /// </summary>
        public int SessionMinutesMin { get; set; } = 60;

        /// <summary>
        /// Longest time a bot stays online before it makes room for another one, in minutes. Only with OnlineTarget.
        /// </summary>
        public int SessionMinutesMax { get; set; } = 240;

        /// <summary>
        /// How many queued bots log in each second. Every login loads a character from the database.
        /// </summary>
        public int LoginsPerSecond { get; set; } = 2;

        /// <summary>
        /// Do not encode packets the server sends to bots. Saves most of the cost of bots standing near each other.
        /// Turn it off if a bot misbehaves in a way that depends on a packet being built.
        /// </summary>
        public bool SkipPacketEncoding { get; set; } = true;

        /// <summary>
        /// Running speed of a bot in meters per second, before speed buffs
        /// </summary>
        public float RunSpeed { get; set; } = 5.4f;

        /// <summary>
        /// How close a following bot gets to its target, in meters
        /// </summary>
        public float FollowDistance { get; set; } = 3f;

        /// <summary>
        /// A following bot further away than this is moved straight to its target instead of walking, in meters
        /// </summary>
        public float FollowTeleportDistance { get; set; } = 100f;

        /// <summary>
        /// Bots walk around obstacles on the navigation data the NPCs use. When false, or where there is no data, they walk straight.
        /// </summary>
        public bool UsePathfinding { get; set; } = true;

        /// <summary>
        /// Goals closer than this are walked to in a straight line without a route search, in meters
        /// </summary>
        public float PathMinDistance { get; set; } = 4f;

        /// <summary>
        /// How many bots may search a route in the same movement tick. A search takes well under a millisecond as a rule.
        /// </summary>
        public int PathSearchesPerTick { get; set; } = 20;

        /// <summary>
        /// A long walk is searched in legs of this length in meters, one after the other.
        /// Shorter legs cost less per search and give worse routes around large obstacles.
        /// </summary>
        public float PathLegLength { get; set; } = 150f;

        /// <summary>
        /// How far around itself a grinding bot looks for NPCs to attack, in meters
        /// </summary>
        public float GrindRadius { get; set; } = 50f;

        /// <summary>
        /// A grinding bot with nothing to fight wanders around the place where it started, and walks back there after a death
        /// </summary>
        public bool Roam { get; set; } = true;

        /// <summary>
        /// How far from its starting place a grinding bot wanders, in meters
        /// </summary>
        public float RoamRadius { get; set; } = 60f;

        /// <summary>
        /// A grinding bot leaves NPCs alone that are more than this many levels above it
        /// </summary>
        public int GrindMaxLevelAbove { get; set; } = 2;

        /// <summary>
        /// A bot gives up on a target that gets further away than this, in meters
        /// </summary>
        public float LeashDistance { get; set; } = 80f;

        /// <summary>
        /// Seconds a dead bot waits before it revives at the nearest return point
        /// </summary>
        public int ReviveDelaySeconds { get; set; } = 10;

        /// <summary>
        /// Bots join a party when a player invites them. When false they decline.
        /// </summary>
        public bool AcceptPartyInvites { get; set; } = true;

        /// <summary>
        /// Bots open a trade window when a player next to them asks, and accept what they are given. They never
        /// put anything up themselves. When false they turn every trade down.
        /// </summary>
        public bool AcceptTrades { get; set; } = true;

        /// <summary>
        /// Bots whisper a short answer to the party leader after a chat command
        /// </summary>
        public bool ChatReplies { get; set; } = true;

        /// <summary>
        /// Bots talk: out loud near players, in the faction and zone channels, and back to players who say something.
        /// They stay quiet while no player is online.
        /// </summary>
        public bool Chatter { get; set; } = true;

        /// <summary>
        /// About how many seconds pass between two conversations the bots start in a channel, all bots together
        /// </summary>
        public int ChatWorldIntervalSeconds { get; set; } = 120;

        /// <summary>
        /// About how many seconds pass between two things a bot says out loud while a player is near it
        /// </summary>
        public int ChatLocalIntervalSeconds { get; set; } = 240;

        /// <summary>
        /// Chance in percent that a bot answers a player's greeting or question in a channel. Doubled for a player standing next to it.
        /// </summary>
        public int ChatReplyChancePercent { get; set; } = 40;

        /// <summary>
        /// Bots say something when a duel starts or ends, when they join or leave a party, and after a narrow escape
        /// </summary>
        public bool ChatEvents { get; set; } = true;

        /// <summary>
        /// Chance in percent that a bot gloats out loud after a kill while a player is near
        /// </summary>
        public int ChatTauntPercent { get; set; } = 8;

        /// <summary>
        /// Bots answer players who ask where an NPC or a mob is, what drops an item or who gives a quest,
        /// from the server's own game data
        /// </summary>
        public bool ChatAnswerQuestions { get; set; } = true;

        /// <summary>
        /// Chance in percent that other bots answer when a bot starts a conversation
        /// </summary>
        public int ChatBanterPercent { get; set; } = 60;

        /// <summary>
        /// Chance in percent that bots talk about something other than the game, such as memes, food, work or other
        /// games. With 0 they stay with the game.
        /// </summary>
        public int ChatOffTopicPercent { get; set; } = 50;

        /// <summary>
        /// Bots tell their faction about rifts, zones at war, world bosses and fights between players while they happen
        /// </summary>
        public bool ChatWorldEvents { get; set; } = true;

        /// <summary>
        /// Chance in percent that a conversation about the game is about such events in general, as in who would win against
        /// the Kraken. Also held while nothing goes on.
        /// </summary>
        public int ChatEventTalkPercent { get; set; } = 30;

        /// <summary>
        /// Bots take a duel when challenged, unless they are fighting, hurt, or the challenger is far away.
        /// When false every challenge is turned down.
        /// </summary>
        public bool AcceptDuels { get; set; } = true;

        /// <summary>
        /// A bot below this health percentage turns a duel down
        /// </summary>
        public int DuelMinHealthPercent { get; set; } = 50;

        /// <summary>
        /// Bots take the loot of what they kill
        /// </summary>
        public bool Loot { get; set; } = true;

        /// <summary>
        /// Bots spend their skill points when they level up
        /// </summary>
        public bool LearnSkills { get; set; } = true;

        /// <summary>
        /// Bots use their skills by the hand-written table in BotRotations: heals when hurt, buffs, attacks in a set order,
        /// and some skills never. When false they use any plain single-target attack that is ready, as before.
        /// </summary>
        public bool UseRotations { get; set; } = true;

        /// <summary>
        /// Bots ride a mount on long trips and get off when they arrive or a fight starts
        /// </summary>
        public bool Mounts { get; set; } = true;

        /// <summary>
        /// A bot without a mount item in its bag is given the one its race starts with
        /// </summary>
        public bool GiveMounts { get; set; } = true;

        /// <summary>
        /// The mount item every bot is given, when the automatic choice by race does not work on this server. 0 = by race.
        /// </summary>
        public uint MountItemId { get; set; }

        /// <summary>
        /// Bots below this level stay on foot
        /// </summary>
        public int MountMinLevel { get; set; } = 5;

        /// <summary>
        /// A bot gets on its mount when it has at least this far to go, in meters
        /// </summary>
        public float MountMinDistance { get; set; } = 150f;

        /// <summary>
        /// How fast a mounted bot moves, in meters per second, before the mount's own speed bonuses
        /// </summary>
        public float MountSpeed { get; set; } = 9.5f;

        /// <summary>
        /// Bots sprint when they have a long way to walk. Sprinting drains mana, as it does for players.
        /// </summary>
        public bool Sprint { get; set; } = true;

        /// <summary>
        /// A bot starts to sprint when it has at least this far to go, in meters
        /// </summary>
        public float SprintMinDistance { get; set; } = 60f;

        /// <summary>
        /// A bot starts to sprint only with at least this percentage of its mana
        /// </summary>
        public int SprintStartManaPercent { get; set; } = 70;

        /// <summary>
        /// A sprinting bot goes back to running below this percentage of its mana, so it arrives able to fight
        /// </summary>
        public int SprintStopManaPercent { get; set; } = 40;

        /// <summary>
        /// Bots switch on the songs and other toggle skills the rotation table lists while they fight, and off afterwards
        /// </summary>
        public bool UseToggles { get; set; } = true;

        /// <summary>
        /// A bot switches a toggle on only with at least this percentage of its mana
        /// </summary>
        public int ToggleStartManaPercent { get; set; } = 40;

        /// <summary>
        /// A bot switches its toggles off below this percentage of its mana
        /// </summary>
        public int ToggleStopManaPercent { get; set; } = 15;

        /// <summary>
        /// Bots use the channeled skills the rotation table lists. A bot stands still while it channels.
        /// </summary>
        public bool UseChannels { get; set; } = true;

        /// <summary>
        /// Bots with no player within IdleDistance think only every this many decision passes, which saves
        /// server time with a large population. 1 has every bot think every pass.
        /// </summary>
        public int IdleThinkDivider { get; set; } = 2;

        /// <summary>
        /// A bot with a player within this many meters always thinks at the full rate
        /// </summary>
        public float IdleDistance { get; set; } = 250f;

        /// <summary>
        /// A bot below this health percentage uses its self heals
        /// </summary>
        public int HealBelowPercent { get; set; } = 50;

        /// <summary>
        /// A grinding bot stops picking new fights when its health drops below this percentage
        /// </summary>
        public int RestBelowPercent { get; set; } = 40;

        /// <summary>
        /// A resting bot picks fights again once health and mana are back to this percentage
        /// </summary>
        public int RestUntilPercent { get; set; } = 80;

        /// <summary>
        /// Bots that act on their own take quests from NPCs, do them and hand them in
        /// </summary>
        public bool Quest { get; set; } = true;

        /// <summary>
        /// How far a bot without a quest looks for an NPC that has one for it, in meters
        /// </summary>
        public float QuestSearchRadius { get; set; } = 300f;

        /// <summary>
        /// How far a bot that has run out of quests nearby travels to an NPC that still has one for its level, in meters.
        /// This is how bots leave the starting area as they level. 0 keeps them where they are.
        /// </summary>
        public float QuestMoveOnRadius { get; set; } = 5000f;

        /// <summary>
        /// How far a bot travels to the NPCs to kill or the objects to use for a quest it has, in meters.
        /// It goes as far as QuestMoveOnRadius to somebody it has to talk to and does not take a quest that asks for more.
        /// </summary>
        public float QuestTravelRadius { get; set; } = 1500f;

        /// <summary>
        /// Bots skip quests more than this many levels below their own
        /// </summary>
        public int QuestMaxLevelsBelow { get; set; } = 8;

        /// <summary>
        /// A quest that made no progress for this many minutes is given up and not taken again for two hours
        /// </summary>
        public int QuestStallMinutes { get; set; } = 8;

        /// <summary>
        /// Bots that act on their own chop, mine and pick the wild resources they come across
        /// </summary>
        public bool Gather { get; set; } = true;

        /// <summary>
        /// How far around itself a bot looks for something to gather, in meters
        /// </summary>
        public float GatherRadius { get; set; } = 40f;

        /// <summary>
        /// Shortest break between two gathers in seconds, the actual break is up to twice as long.
        /// Bots hunt and quest in between.
        /// </summary>
        public int GatherPauseSeconds { get; set; } = 25;

        /// <summary>
        /// A bot that is out of labor is given some instead of having to wait for it.
        /// Without this bots only gather with the labor their account regenerates.
        /// </summary>
        public bool FreeLabor { get; set; } = true;

        /// <summary>
        /// Bots use the auction house: they put things from their bag up for sale, buy and bid on lots,
        /// and empty their mail, which is where the auction house sends items and money
        /// </summary>
        public bool Auction { get; set; } = true;

        /// <summary>
        /// Shortest time between two visits of one bot to the auction house, in minutes
        /// </summary>
        public int AuctionMinutesMin { get; set; } = 30;

        /// <summary>
        /// Longest time between two visits of one bot to the auction house, in minutes
        /// </summary>
        public int AuctionMinutesMax { get; set; } = 120;

        /// <summary>
        /// A bot has at most this many lots up for sale at once
        /// </summary>
        public int AuctionMaxLotsPerBot { get; set; } = 3;

        /// <summary>
        /// All bots together have at most this many lots up for sale, so players' lots do not drown in theirs
        /// </summary>
        public int AuctionMaxBotLots { get; set; } = 150;

        /// <summary>
        /// Bots also buy what other bots put up. When false they only buy from players.
        /// </summary>
        public bool AuctionBuyFromBots { get; set; } = true;

        /// <summary>
        /// Chance in percent that a bot advertises a new lot in trade chat
        /// </summary>
        public int AuctionAdvertPercent { get; set; } = 20;

        /// <summary>
        /// Bots put on armor and weapons from their bag that are better than what they wear.
        /// Armor only of the type already worn in that slot, weapons only of the kind already in hand.
        /// </summary>
        public bool ManageGear { get; set; } = true;

        /// <summary>
        /// Bots mend their worn gear before it breaks. Fights and deaths wear gear down, and a broken weapon is no
        /// weapon at all. A bot pays the repair price when it has the money and is not held up when it has not.
        /// </summary>
        public bool RepairGear { get; set; } = true;

        /// <summary>
        /// Gear is mended once its durability is below this, in percent
        /// </summary>
        public int RepairGearBelowPercent { get; set; } = 30;

        /// <summary>
        /// A bot whose bag is filling up sells its cheapest things to a merchant that is in sight, for money
        /// </summary>
        public bool SellToMerchants { get; set; } = true;

        /// <summary>
        /// How near a merchant has to be for a bot to sell to it, in meters
        /// </summary>
        public float MerchantRadius { get; set; } = 40f;

        /// <summary>
        /// Bots throw out the cheapest sellable things in their bag when it is nearly full
        /// </summary>
        public bool CleanBags { get; set; } = true;

        /// <summary>
        /// A bag with fewer free slots than this is cleaned, up to twice this many free slots
        /// </summary>
        public int BagMinFreeSlots { get; set; } = 5;
    }
}
