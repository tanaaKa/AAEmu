namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Some bots sail to a trader on another coast with their pack
        /// </summary>
        public bool SeaRuns { get; set; } = true;

        /// <summary>
        /// How many of the bots are sailors, in percent
        /// </summary>
        public int SeaRunPercent { get; set; } = 25;

        /// <summary>
        /// The level bots start to sail at
        /// </summary>
        public int SeaRunMinLevel { get; set; } = 30;

        /// <summary>
        /// Bots at sea at the same time. The game works out the movement of every ship 25 times a second.
        /// </summary>
        public int SeaRunMaxActive { get; set; } = 8;

        /// <summary>
        /// Shorter ways are left to those who walk, in meters over the sea
        /// </summary>
        public float SeaRunMinDistance { get; set; } = 1200f;

        /// <summary>
        /// Longer ways are not sailed, in meters over the sea
        /// </summary>
        public float SeaRunMaxDistance { get; set; } = 12000f;

        /// <summary>
        /// A bot without a ship gets a clipper for <see cref="ShipPrice"/>
        /// </summary>
        public bool GiveShips { get; set; } = true;

        /// <summary>
        /// What a bot pays for its clipper, in copper
        /// </summary>
        public int ShipPrice { get; set; } = 50000;
    }
}
