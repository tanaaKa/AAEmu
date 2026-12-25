namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Every now and then a bot logs out and comes back further along, the way the bots of cmangos are rolled anew.
        /// It gets a new level from the range new bots are made in when that level is above its own, with the skill
        /// trees, gear and place that go with it. Does nothing while SeedMaxLevel is 1 and RefreshGear is off.
        /// </summary>
        public bool Refresh { get; set; } = true;

        /// <summary>
        /// Shortest time between two refreshes of the same bot, in hours of server uptime
        /// </summary>
        public double RefreshHoursMin { get; set; } = 6;

        /// <summary>
        /// Longest time between two refreshes of the same bot, in hours of server uptime
        /// </summary>
        public double RefreshHoursMax { get; set; } = 24;

        /// <summary>
        /// A refresh that does not raise the bot's level still gives it gear of its level for free.
        /// Off by default, so that bots have to find or buy their gear.
        /// </summary>
        public bool RefreshGear { get; set; } = false;

        /// <summary>
        /// A bot that has outgrown the mobs around it travels to the nearest place with quests for its level
        /// </summary>
        public bool LevelMove { get; set; } = true;

        /// <summary>
        /// A bot has outgrown its surroundings once it is this many levels above the mobs it fights there
        /// </summary>
        public int LevelMoveGap { get; set; } = 4;

        /// <summary>
        /// How many mobs a bot has to have fought in a place before it judges the place
        /// </summary>
        public int LevelMoveKills { get; set; } = 6;

        /// <summary>
        /// A bot that achieves nothing and does not leave its surroundings for this many minutes drops what it is doing
        /// and goes to a place of its level. 0 turns this off.
        /// </summary>
        public int StandstillMinutes { get; set; } = 20;

        /// <summary>
        /// A bot gives up on an enemy whose health has not reached a new low for this many seconds and leaves it alone
        /// for ten minutes. 0 turns this off.
        /// </summary>
        public int GiveUpFightSeconds { get; set; } = 60;

        /// <summary>
        /// Bots keep savings and only spend a share of their money on gear, see <see cref="BotPopulationRules"/>
        /// </summary>
        public bool Budget { get; set; } = true;

        /// <summary>
        /// Copper per character level a bot keeps back. Only what it has beyond that goes to things at the auction
        /// house it does not need.
        /// </summary>
        public int BudgetReservePerLevel { get; set; } = 2000;

        /// <summary>
        /// The share of its money a bot pays at most for one piece of gear, in percent
        /// </summary>
        public int BudgetGearPercent { get; set; } = 50;

        /// <summary>
        /// Bots buy armor and weapons that are better than what they wear, of the same armor type and kind of weapon
        /// </summary>
        public bool BuyGear { get; set; } = true;

        /// <summary>
        /// Bots also look for better gear among the buyouts at the auction house when it is their turn there
        /// </summary>
        public bool BuyGearAuction { get; set; } = true;

        /// <summary>
        /// How often a bot looks at what the merchants around it sell, in minutes
        /// </summary>
        public int BuyGearMinutes { get; set; } = 10;
    }
}
