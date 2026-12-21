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
    }
}
