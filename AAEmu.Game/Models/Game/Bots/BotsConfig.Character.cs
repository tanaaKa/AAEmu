namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Some bots keep a battle pet that follows them and bites what they fight
        /// </summary>
        public bool Pets { get; set; } = true;

        /// <summary>
        /// How many of every hundred bots keep a battle pet
        /// </summary>
        public int PetPercent { get; set; } = 25;

        /// <summary>
        /// The lowest level a bot has a battle pet at
        /// </summary>
        public int PetMinLevel { get; set; } = 10;

        /// <summary>
        /// A bot without a pet item is handed one
        /// </summary>
        public bool GivePets { get; set; } = true;

        /// <summary>
        /// The pet item every bot gets, 0 to pick one by name from the game data
        /// </summary>
        public uint PetItemId { get; set; }

        /// <summary>
        /// Words in the English item name that mark an item as a battle pet
        /// </summary>
        public List<string> PetNameWords { get; set; } = ["wolfhound", "wolf"];

        /// <summary>
        /// Seconds between two attacks of a battle pet
        /// </summary>
        public float PetAttackSeconds { get; set; } = 2.5f;

        /// <summary>
        /// Minutes before a bot calls its pet again after the pet died
        /// </summary>
        public int PetDeadMinutes { get; set; } = 5;

        /// <summary>
        /// Bots give a hurt pet a potion, bring a dead one back with it after the fight and feed a young one
        /// </summary>
        public bool PetCare { get; set; } = true;

        /// <summary>
        /// A pet gets a potion once its health is below this percentage
        /// </summary>
        public int PetPotionBelowPercent { get; set; } = 40;

        /// <summary>
        /// How often a pet that has a lower level than its owner gets something to eat, in minutes
        /// </summary>
        public int PetFeedMinutes { get; set; } = 60;

        /// <summary>
        /// A bot without a potion or food for its pet buys it on the spot
        /// </summary>
        public bool GivePetCare { get; set; } = true;

        /// <summary>
        /// What a bot pays for a pet potion, in copper
        /// </summary>
        public int PetPotionPrice { get; set; } = 500;

        /// <summary>
        /// What a bot pays for pet food, in copper
        /// </summary>
        public int PetFoodPrice { get; set; } = 100;

        /// <summary>
        /// How often a bot looks at its title, its skill trees and its gear, in minutes
        /// </summary>
        public int GrowthCheckMinutes { get; set; } = 10;

        /// <summary>
        /// Bots show a title they earned
        /// </summary>
        public bool Titles { get; set; } = true;

        /// <summary>
        /// How many of every hundred bots that have a title show one
        /// </summary>
        public int TitleShowPercent { get; set; } = 70;

        /// <summary>
        /// How many of every hundred bots without any title are handed a random one
        /// </summary>
        public int TitleGivePercent { get; set; } = 15;

        /// <summary>
        /// Bots sometimes swap one of their three skill trees for another. With <see cref="RoleBuilds"/> only for one that suits the others.
        /// </summary>
        public bool TreeSwaps { get; set; } = true;

        /// <summary>
        /// How many of every hundred bots swap a tree on one day
        /// </summary>
        public float TreeSwapPercentPerDay { get; set; } = 5f;

        /// <summary>
        /// The lowest level a bot swaps a tree at
        /// </summary>
        public int TreeSwapMinLevel { get; set; } = 15;

        /// <summary>
        /// What a swap costs the bot, in copper
        /// </summary>
        public int TreeSwapPrice { get; set; } = 50000;

        /// <summary>
        /// A bot only swaps a tree with a skill manager NPC this close, 0 to swap anywhere
        /// </summary>
        public float TreeSwapNpcRadius { get; set; } = 40f;

        /// <summary>
        /// Bots regrade the gear they wear
        /// </summary>
        public bool Regrade { get; set; } = true;

        /// <summary>
        /// Bots put lunagems in the gear they wear
        /// </summary>
        public bool Lunagems { get; set; } = true;

        /// <summary>
        /// Minutes between two tries of a bot to improve a piece of gear
        /// </summary>
        public int GearUpgradeMinutes { get; set; } = 120;

        /// <summary>
        /// Gear of this grade and above is left alone
        /// </summary>
        public int RegradeMaxGrade { get; set; } = 4;

        /// <summary>
        /// Bots also regrade at grades where the item can break
        /// </summary>
        public bool RegradeRiskBreaking { get; set; }

        /// <summary>
        /// What a regrade scroll costs the bot in copper, 0 for the item's own price
        /// </summary>
        public int RegradeScrollPrice { get; set; }

        /// <summary>
        /// The most lunagems a bot puts in one item, a failed try empties the item
        /// </summary>
        public int LunagemsPerItem { get; set; } = 1;

        /// <summary>
        /// The most a bot pays for a lunagem, in copper
        /// </summary>
        public int LunagemMaxPrice { get; set; } = 200000;

        /// <summary>
        /// A bot with an instrument plays it while it idles in town
        /// </summary>
        public bool TownMusic { get; set; } = true;

        /// <summary>
        /// How many of every hundred town idles of a bot with an instrument are spent playing it
        /// </summary>
        public int TownMusicPercent { get; set; } = 40;

        /// <summary>
        /// Players nearby hear what a bot plays. Without it they only see the bot play.
        /// </summary>
        public bool TownMusicSound { get; set; } = true;

        /// <summary>
        /// Songs of your own for the bots, each title with its notes in MML. With any of them the built-in tunes are not played.
        /// </summary>
        public Dictionary<string, string> TownSongs { get; set; } = [];
    }
}
