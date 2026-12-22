namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots that act on their own plant seeds and saplings, leave, and come back to harvest them
        /// </summary>
        public bool Farm { get; set; } = true;

        /// <summary>
        /// Bots below this level do not farm
        /// </summary>
        public int FarmMinLevel { get; set; } = 10;

        /// <summary>
        /// How far a bot walks to a public farm to plant, and back to its plants to harvest, in meters
        /// </summary>
        public float FarmSearchRadius { get; set; } = 600f;

        /// <summary>
        /// A bot with no public farm within FarmSearchRadius plants where it stands, on open ground.
        /// That costs labor and the plants are not protected. When false such a bot does not plant.
        /// </summary>
        public bool FarmOpenGround { get; set; } = false;

        /// <summary>
        /// Most plants one bot has in the ground at a time
        /// </summary>
        public int FarmMaxPlants { get; set; } = 6;

        /// <summary>
        /// Most plants a bot puts in the ground in one visit
        /// </summary>
        public int FarmPlantsPerVisit { get; set; } = 4;

        /// <summary>
        /// Distance between two plants of one bot, in meters. Spots closer than this to something already
        /// standing there are skipped.
        /// </summary>
        public float FarmSpacing { get; set; } = 1.5f;

        /// <summary>
        /// Shortest time between two plantings of one bot in minutes, the actual time is up to twice as long
        /// </summary>
        public int FarmIntervalMinutes { get; set; } = 45;

        /// <summary>
        /// Bots only plant what is grown within this many hours, so they are still around to harvest it.
        /// 0 allows everything.
        /// </summary>
        public float FarmMaxGrowthHours { get; set; } = 12f;

        /// <summary>
        /// A bot without seeds is given some, for the price in FarmSeedPrice. Bots cannot buy from merchants yet,
        /// so without this only bots that found seeds some other way plant.
        /// </summary>
        public bool FarmGiveSeeds { get; set; } = true;

        /// <summary>
        /// What a bot pays for each seed it is given, in copper. 0 takes the price from the item, the one a
        /// merchant would ask. A bot that cannot pay gets no seeds.
        /// </summary>
        public int FarmSeedPrice { get; set; }

        /// <summary>
        /// Bots do not start farm work that would take their labor below this. Not used while FreeLabor is on,
        /// as bots are then given the labor they lack.
        /// </summary>
        public int LaborReserve { get; set; } = 100;
    }
}
