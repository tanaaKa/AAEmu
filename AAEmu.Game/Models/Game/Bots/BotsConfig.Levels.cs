namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots the server makes on its own are spread over a range of levels instead of all starting at level 1.
        /// Only does something once SeedMaxLevel is raised above 1.
        /// </summary>
        public bool SpreadLevels { get; set; } = true;

        /// <summary>
        /// Lowest level a newly made bot gets
        /// </summary>
        public int SeedMinLevel { get; set; } = 1;

        /// <summary>
        /// Highest level a newly made bot gets, never more than the server's own level cap.
        /// At 1 every bot starts at level 1 where its race starts, as before.
        /// </summary>
        public int SeedMaxLevel { get; set; } = 1;

        /// <summary>
        /// How strongly low levels are preferred. 1 spreads the bots evenly over the range, 2 makes about half of them
        /// fall in the lowest quarter, higher values crowd them further towards the lowest level.
        /// </summary>
        public double SeedLevelBias { get; set; } = 2.0;

        /// <summary>
        /// A bot made at a higher level gets a second and a third skill tree, picked at random, when it is of the
        /// level at which players choose them
        /// </summary>
        public bool SeedSkillTrees { get; set; } = true;

        /// <summary>
        /// A bot made at a higher level gets armor and weapons of its level: the armor type of its class and the same kind
        /// of weapon it started with, found in the server's item data
        /// </summary>
        public bool SeedGear { get; set; } = true;

        /// <summary>
        /// Bots wear the armor that suits their main skill tree. Battlerage and defense take plate, archery and shadowplay
        /// leather, the others cloth. A bot in armor of another type gets a set for its level when it enters the world.
        /// With false bots keep to the type they start in, which is cloth for every class.
        /// </summary>
        public bool ArmorByClass { get; set; } = true;

        /// <summary>
        /// Grade of the armor and weapons a bot made at a higher level gets, 0 for the plainest.
        /// Items that only exist in one grade keep theirs.
        /// </summary>
        public byte SeedGearGrade { get; set; } = 0;

        /// <summary>
        /// A bot made at a higher level is put next to an NPC that has a quest for its level and is not hostile to it,
        /// instead of where its race starts
        /// </summary>
        public bool SeedPlacement { get; set; } = true;

        /// <summary>
        /// A quest this many levels below a new bot still counts as a quest for its level when the bot is placed.
        /// When no quest is that close, the nearest lower level is used.
        /// </summary>
        public int SeedPlaceLevelsBelow { get; set; } = 3;

        /// <summary>
        /// How far from the quest NPC a new bot is placed at most, in meters, so that bots do not stand inside each other
        /// </summary>
        public float SeedPlaceSpread { get; set; } = 4f;
    }
}
