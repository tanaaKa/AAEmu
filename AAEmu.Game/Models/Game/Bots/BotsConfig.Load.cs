namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Lets the server slow down bots nobody is watching when the bot loops get close to their time budget,
        /// and speed them up again when there is room. Bots near a player or in a player's party are never slowed.
        /// </summary>
        public bool LoadControl { get; set; } = true;

        /// <summary>
        /// Above this share of the time budget (movement 100 ms, decisions 250 ms) unwatched bots are slowed down, in percent
        /// </summary>
        public int LoadHighPercent { get; set; } = 60;

        /// <summary>
        /// Below this share of the time budget unwatched bots are sped up again, in percent
        /// </summary>
        public int LoadLowPercent { get; set; } = 35;

        /// <summary>
        /// Unwatched bots are never slowed below this share of their normal pace, in percent
        /// </summary>
        public int MinActivityPercent { get; set; } = 10;

        /// <summary>
        /// A bot nobody is watching moves once every this many movement passes (100 ms each), in one larger step.
        /// 1 moves every bot on every pass.
        /// </summary>
        public int IdleMoveStride { get; set; } = 5;

        /// <summary>
        /// Longest time an unwatched bot goes between two steps when the server is busy, in movement passes
        /// </summary>
        public int IdleMoveStrideMax { get; set; } = 25;

        /// <summary>
        /// Longest time an unwatched bot goes between two decisions when the server is busy, in decision passes (250 ms each)
        /// </summary>
        public int IdleThinkDividerMax { get; set; } = 20;
    }
}
