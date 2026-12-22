namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots carry specialty packs to a trader in another zone and sell them there, see <see cref="BotPackRunner"/>
        /// </summary>
        public bool PackRuns { get; set; } = true;

        /// <summary>
        /// Bots below this level do not carry packs
        /// </summary>
        public int PackRunMinLevel { get; set; } = 10;

        /// <summary>
        /// How often a bot that could start a pack run thinks about it, in minutes
        /// </summary>
        public int PackRunCheckMinutes { get; set; } = 5;

        /// <summary>
        /// The chance, in percent, that a bot starts a pack run each time it thinks about it
        /// </summary>
        public int PackRunChancePercent { get; set; } = 10;

        /// <summary>
        /// A bot on a quest only starts a pack run when this is set. Off by default: the quest comes first.
        /// </summary>
        public bool PackRunWhileQuesting { get; set; }

        /// <summary>
        /// The most bots that carry a pack at the same time, 0 for no limit
        /// </summary>
        public int PackRunMaxActive { get; set; } = 50;

        /// <summary>
        /// A bot that starts a pack run is handed a pack of the zone it is in, instead of having to craft one from
        /// materials it does not have. With this off only bots that already carry a pack make a run.
        /// </summary>
        public bool PackHandOut { get; set; } = true;

        /// <summary>
        /// What a bot pays for the pack it is handed, in copper. Stands in for the materials a player buys.
        /// </summary>
        public int PackCost { get; set; } = 5000;

        /// <summary>
        /// When set, a bot that cannot pay <see cref="PackCost"/> gets no pack. Otherwise a poor bot gets it for free.
        /// </summary>
        public bool PackCostRequired { get; set; }

        /// <summary>
        /// A trader closer than this is not worth a run, in meters
        /// </summary>
        public float PackMinDistance { get; set; } = 300f;

        /// <summary>
        /// The farthest trader a bot carries a pack to, in meters as the crow flies
        /// </summary>
        public float PackMaxDistance { get; set; } = 3000f;

        /// <summary>
        /// Whether a bot may sell to a trader in the zone the pack is from when no other zone's trader is in reach
        /// </summary>
        public bool PackSameZone { get; set; }

        /// <summary>
        /// Bots only sell to traders that pay in coins, not to those that pay in an item such as a resource
        /// </summary>
        public bool PackCoinTradersOnly { get; set; } = true;

        /// <summary>
        /// A pack run that takes longer than this is given up, in minutes
        /// </summary>
        public int PackRunTimeoutMinutes { get; set; } = 40;

        /// <summary>
        /// A carrying bot that gets no closer to its trader for this long gives the run up, in minutes
        /// </summary>
        public int PackRunStallMinutes { get; set; } = 4;

        /// <summary>
        /// How long a bot waits after a pack run before it thinks about the next one, in minutes
        /// </summary>
        public int PackRunCooldownMinutes { get; set; } = 30;

        /// <summary>
        /// A bot that gives a run up throws its pack away. With this off it keeps the pack on its back and tries
        /// again later, and cannot craft or pick up another pack until then.
        /// </summary>
        public bool PackDestroyOnFailure { get; set; } = true;

        /// <summary>
        /// The pack a bot drops when it dies is taken out of the world. With this off it stays on the ground for
        /// anyone to pick up, as a doodad that is saved to the database.
        /// </summary>
        public bool PackDeleteDropped { get; set; } = true;

        /// <summary>
        /// Whether a bot may ride while it carries a pack. The server does not forbid it and does not slow the
        /// mount down, so by default a carrying bot walks.
        /// </summary>
        public bool PackRideWhileCarrying { get; set; }

        /// <summary>
        /// Bots take the payment for their packs out of their mail. Only needed while <see cref="Auction"/> is off,
        /// a bot that uses the auction house empties its mailbox anyway.
        /// </summary>
        public bool PackCollectPayment { get; set; } = true;
    }
}
