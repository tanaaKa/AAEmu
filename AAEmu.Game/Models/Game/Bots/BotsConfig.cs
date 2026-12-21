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
    public class BotsConfig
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
        /// How far around itself a grinding bot looks for NPCs to attack, in meters
        /// </summary>
        public float GrindRadius { get; set; } = 50f;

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
        /// Bots whisper a short answer to the party leader after a chat command
        /// </summary>
        public bool ChatReplies { get; set; } = true;

        /// <summary>
        /// Bots take the loot of what they kill
        /// </summary>
        public bool Loot { get; set; } = true;

        /// <summary>
        /// Bots spend their skill points when they level up
        /// </summary>
        public bool LearnSkills { get; set; } = true;

        /// <summary>
        /// A grinding bot stops picking new fights when its health drops below this percentage
        /// </summary>
        public int RestBelowPercent { get; set; } = 40;

        /// <summary>
        /// A resting bot picks fights again once health and mana are back to this percentage
        /// </summary>
        public int RestUntilPercent { get; set; } = 80;
    }
}
