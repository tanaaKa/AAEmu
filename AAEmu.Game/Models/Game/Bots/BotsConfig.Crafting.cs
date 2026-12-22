namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots make things at workbenches from what they carry: ingots from ore, lumber from logs, gear, potions and food
        /// </summary>
        public bool Crafting { get; set; } = true;

        /// <summary>
        /// How often a bot looks through its bag for something to make, in minutes
        /// </summary>
        public int CraftCheckMinutes { get; set; } = 10;

        /// <summary>
        /// The farthest a bot travels to a workbench, in meters
        /// </summary>
        public float CraftMaxDistance { get; set; } = 1500f;

        /// <summary>
        /// How many times a bot makes a recipe in one visit to a workbench
        /// </summary>
        public int CraftMaxBatch { get; set; } = 5;

        /// <summary>
        /// Bots also make things they do not need themselves, to sell them at the auction house
        /// </summary>
        public bool CraftForSale { get; set; } = true;

        /// <summary>
        /// A bot makes something for sale only when it sells for this much more than its materials, in percent.
        /// Prices are the lowest buyouts at the auction house, and the usual value of a thing nobody sells there.
        /// </summary>
        public int CraftMinProfitPercent { get; set; } = 10;

        /// <summary>
        /// Bots buy the materials they lack for a recipe at the auction house
        /// </summary>
        public bool CraftBuyMaterials { get; set; } = true;

        /// <summary>
        /// A bot buys the rest for a recipe only when what it lacks is at most this share of all materials, by value, in percent
        /// </summary>
        public int CraftMaxMissingPercent { get; set; } = 50;

        /// <summary>
        /// The most a bot pays for materials, in percent of what they are usually worth
        /// </summary>
        public int CraftMaterialMaxMarkupPercent { get; set; } = 200;

        /// <summary>
        /// Bots take a plot in a housing area, put a small farm on it and plant there
        /// </summary>
        public bool Land { get; set; } = true;

        /// <summary>
        /// The level from which bots claim land
        /// </summary>
        public int LandMinLevel { get; set; } = 15;

        /// <summary>
        /// How many plots all bots together may hold, so that players still find room
        /// </summary>
        public int LandMaxPlots { get; set; } = 25;

        /// <summary>
        /// The farthest housing area a bot goes to for land, in meters
        /// </summary>
        public float LandSearchRadius { get; set; } = 3000f;

        /// <summary>
        /// How often a bot looks after its land or looks for some, in minutes
        /// </summary>
        public int LandCheckMinutes { get; set; } = 15;

        /// <summary>
        /// The design bots build with. 0 picks the one with the lowest tax that stands without building materials.
        /// </summary>
        public uint LandDesignId { get; set; }

        /// <summary>
        /// What a bot pays for the design it is given, in copper. 0 takes the price from the item.
        /// </summary>
        public int LandDesignPrice { get; set; }

        /// <summary>
        /// What a bot pays for each tax certificate it is given, in copper. Only used when the server takes house tax in certificates.
        /// </summary>
        public int LandCertificatePrice { get; set; } = 10000;

        /// <summary>
        /// Bots pay the tax for their land. When false their plots fall to ruin like those of players who stopped paying.
        /// </summary>
        public bool LandPayTax { get; set; } = true;

        /// <summary>
        /// Some bots build a house that is raised with building packs, in place of a farm
        /// </summary>
        public bool LandHouses { get; set; } = true;

        /// <summary>
        /// The share of bots that build a house and not a farm, in percent. Which ones is fixed by their names.
        /// </summary>
        public int LandHousePercent { get; set; } = 30;

        /// <summary>
        /// The design of the houses bots build. 0 picks the one with the lowest tax among those that need building packs.
        /// </summary>
        public uint LandHouseDesignId { get; set; }

        /// <summary>
        /// How many building packs a bot brings to its house in one visit. It comes back for more every LandCheckMinutes.
        /// </summary>
        public int LandBuildPacksPerVisit { get; set; } = 3;

        /// <summary>
        /// What a bot pays for each building pack it is given, in copper. 0 takes the price from the item.
        /// </summary>
        public int LandPackPrice { get; set; }

        /// <summary>
        /// Bots put a few decorations in the garden of their finished building
        /// </summary>
        public bool LandDecorate { get; set; } = true;

        /// <summary>
        /// How many decorations a bot puts on its land
        /// </summary>
        public int LandMaxDecor { get; set; } = 4;

        /// <summary>
        /// The most a bot pays for one decoration, in copper. The price is that of the item.
        /// </summary>
        public int LandDecorMaxPrice { get; set; } = 500000;

        /// <summary>
        /// The time between two decorations a bot puts down, in minutes
        /// </summary>
        public int LandDecorMinutes { get; set; } = 60;

        /// <summary>
        /// A bot is given the feed and other things that tending its animals and plants takes, for the price of the item
        /// </summary>
        public bool FarmGiveFeed { get; set; } = true;

        /// <summary>
        /// Bots plant on their own land before they look for a public farm
        /// </summary>
        public bool LandGarden { get; set; } = true;

        /// <summary>
        /// Bots also put saplings on their own land
        /// </summary>
        public bool LandTrees { get; set; } = true;

        /// <summary>
        /// Bots also keep livestock on their own land
        /// </summary>
        public bool LandLivestock { get; set; } = true;

        /// <summary>
        /// How many plants and animals a bot keeps on its own land
        /// </summary>
        public int LandMaxPlants { get; set; } = 12;
    }
}
