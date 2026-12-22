namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots glide: off a height when the way ahead drops, and now and then for fun. When false no bot opens a glider.
        /// </summary>
        public bool Gliders { get; set; } = true;

        /// <summary>
        /// A bot with nothing in its backpack slot is given a basic glider
        /// </summary>
        public bool GiveGliders { get; set; } = true;

        /// <summary>
        /// The glider item every bot is given, when the automatic choice from the game data does not work on this server.
        /// 0 = the plainest glider the game data has.
        /// </summary>
        public uint GliderItemId { get; set; }

        /// <summary>
        /// Bots below this level are not given a glider and do not glide
        /// </summary>
        public int GliderMinLevel { get; set; } = 5;

        /// <summary>
        /// Only bots with a player near them glide. Gliding is mostly for show and looking for a place to jump from
        /// costs floor lookups, so with a large population this keeps the cost down.
        /// </summary>
        public bool GlideOnlyNearPlayers { get; set; } = true;

        /// <summary>
        /// A travelling bot glides when the ground on its way drops by at least this much, in meters
        /// </summary>
        public float GlideMinDrop { get; set; } = 8f;

        /// <summary>
        /// A travelling bot glides only when it still has at least this far to go, in meters
        /// </summary>
        public float GlideMinDistance { get; set; } = 60f;

        /// <summary>
        /// Forward speed of a gliding bot, in meters per second
        /// </summary>
        public float GlideSpeed { get; set; } = 10f;

        /// <summary>
        /// How many meters a gliding bot moves forward for each meter it sinks
        /// </summary>
        public float GlideRatio { get; set; } = 5f;

        /// <summary>
        /// Seconds a bot waits after a glide before it looks for the next one
        /// </summary>
        public int GlideCooldownSeconds { get; set; } = 20;

        /// <summary>
        /// Longest time one glide may last, in seconds. After that the bot closes its glider and drops.
        /// </summary>
        public int GlideMaxSeconds { get; set; } = 60;

        /// <summary>
        /// Chance in percent that a bot standing around on high ground near a player jumps off and glides for fun.
        /// Rolled once every FunGlideCheckSeconds. 0 = never.
        /// </summary>
        public float FunGlideChancePercent { get; set; } = 4f;

        /// <summary>
        /// Seconds between two rolls for a glide for fun
        /// </summary>
        public int FunGlideCheckSeconds { get; set; } = 10;

        /// <summary>
        /// A glide for fun needs the ground to drop by at least this much within sight, in meters
        /// </summary>
        public float FunGlideMinDrop { get; set; } = 12f;
    }
}
