namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots swim at the top of deep water instead of walking over the ground below it
        /// </summary>
        public bool Swim { get; set; } = true;

        /// <summary>
        /// How fast a bot swims, in meters a second
        /// </summary>
        public float SwimSpeed { get; set; } = 3f;

        /// <summary>
        /// Water shallower than this is walked through, in meters
        /// </summary>
        public float SwimMinDepth { get; set; } = 1.4f;

        /// <summary>
        /// A bot under water goes up for air once its breath is below this, in percent
        /// </summary>
        public int SwimSurfaceBreathPercent { get; set; } = 40;

        /// <summary>
        /// Some bots go fishing at a shore near them now and then
        /// </summary>
        public bool Fishing { get; set; } = true;

        /// <summary>
        /// How many of the bots fish, in percent
        /// </summary>
        public int FishingPercent { get; set; } = 15;

        /// <summary>
        /// Lowest level a bot fishes at
        /// </summary>
        public int FishingMinLevel { get; set; } = 5;

        /// <summary>
        /// How far from where it stands a bot looks for water to fish in, in meters
        /// </summary>
        public float FishingSearchRadius { get; set; } = 120f;

        /// <summary>
        /// Shortest time a bot fishes at one spot, in minutes
        /// </summary>
        public int FishingSessionMinutesMin { get; set; } = 3;

        /// <summary>
        /// Longest time a bot fishes at one spot, in minutes
        /// </summary>
        public int FishingSessionMinutesMax { get; set; } = 10;

        /// <summary>
        /// Shortest time between two fishing trips of one bot, in minutes
        /// </summary>
        public int FishingBreakMinutesMin { get; set; } = 30;

        /// <summary>
        /// Longest time between two fishing trips of one bot, in minutes
        /// </summary>
        public int FishingBreakMinutesMax { get; set; } = 90;

        /// <summary>
        /// A bot without a rod or bait is given them. With false only bots that own both go fishing.
        /// </summary>
        public bool FishingGiveGear { get; set; } = true;

        /// <summary>
        /// The rod bots are given, by item id. The default is the Bamboo Fishing Rod.
        /// </summary>
        public uint FishingRodItemId { get; set; } = 27308;

        /// <summary>
        /// The bait bots use, by item id. The default is the Bait Worm.
        /// </summary>
        public uint FishingBaitItemId { get; set; } = 27142;

        /// <summary>
        /// The skill bots fish with
        /// </summary>
        public uint FishingSkillId { get; set; } = 21571;

        /// <summary>
        /// Some bots go after the big fish in the lakes and sell them at a Fish Stand. They pay for bait and lures.
        /// </summary>
        public bool SportFishing { get; set; } = true;

        /// <summary>
        /// How many of the bots go after big fish, in percent
        /// </summary>
        public int SportFishingPercent { get; set; } = 10;

        /// <summary>
        /// Lowest level a bot goes after big fish at
        /// </summary>
        public int SportFishingMinLevel { get; set; } = 30;

        /// <summary>
        /// A bot goes to lakes this near to it, in meters
        /// </summary>
        public float SportFishingRadius { get; set; } = 2500f;

        /// <summary>
        /// Most big fish a bot catches on one trip
        /// </summary>
        public int SportFishingMaxFish { get; set; } = 3;
    }
}
