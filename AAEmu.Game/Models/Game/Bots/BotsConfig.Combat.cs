namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots use potions in a fight and eat and drink after it, see <see cref="BotConsumables"/>
        /// </summary>
        public bool Consumables { get; set; } = true;

        /// <summary>
        /// A bot drinks a health potion in a fight once its health is below this percentage
        /// </summary>
        public int PotionBelowPercent { get; set; } = 35;

        /// <summary>
        /// A bot drinks a mana potion in a fight once its mana is below this percentage
        /// </summary>
        public int ManaPotionBelowPercent { get; set; } = 20;

        /// <summary>
        /// After a fight a bot eats or drinks when its health or mana is below this percentage
        /// </summary>
        public int FoodBelowPercent { get; set; } = 60;

        /// <summary>
        /// How long a bot stands still to eat or drink, in seconds
        /// </summary>
        public int MealSeconds { get; set; } = 4;

        /// <summary>
        /// With a merchant near, a bot walks up to it and buys food, potions and drink it is short of
        /// </summary>
        public bool BuyConsumables { get; set; } = true;

        /// <summary>
        /// How many of each kind of consumable a bot tries to carry
        /// </summary>
        public int ConsumableStock { get; set; } = 10;

        /// <summary>
        /// The most a bot spends on one purchase of consumables, as a percentage of its money
        /// </summary>
        public int ConsumableMoneyPercent { get; set; } = 20;

        /// <summary>
        /// Before a dungeon, a world boss, a rift or a battle a bot takes food, a potion and a scroll that make it stronger,
        /// see <see cref="BotProvisions"/>
        /// </summary>
        public bool BattleFood { get; set; } = true;

        /// <summary>
        /// A bot that has none of these with it buys them on the spot
        /// </summary>
        public bool GiveBattleFood { get; set; } = true;

        /// <summary>
        /// The most a bot pays for one of them, in copper. The strongest scrolls cost 37000.
        /// </summary>
        public int BattleFoodMaxPrice { get; set; } = 2000;

        /// <summary>
        /// With a second enemy on it, a bot uses a stun, trip or silence on that one while it fights the first
        /// </summary>
        public bool CrowdControl { get; set; } = true;

        /// <summary>
        /// Shortest time between two uses of crowd control on a second enemy, in seconds
        /// </summary>
        public int CrowdControlSeconds { get; set; } = 10;

        /// <summary>
        /// A bot that is rooted, stunned, put to sleep or silenced uses a skill that frees it
        /// </summary>
        public bool BreakFree { get; set; } = true;

        /// <summary>
        /// With at least this many enemies next to it, a bot uses its area attacks before its single target attacks
        /// </summary>
        public int AreaMinEnemies { get; set; } = 2;

        /// <summary>
        /// A bot holds back its area attacks while a mob that is not in the fight stands in their reach
        /// </summary>
        public bool AreaSpareBystanders { get; set; } = true;

        /// <summary>
        /// A bot looks at how many mobs stand next to a target before it attacks, prefers the ones standing alone,
        /// and lets a mob with neighbours come to it after the first hit from range
        /// </summary>
        public bool CarefulPulls { get; set; } = true;

        /// <summary>
        /// Mobs this close to a target come along when it is attacked, in meters
        /// </summary>
        public float PullAddRadius { get; set; } = 9f;

        /// <summary>
        /// A bot on its own leaves a target with more neighbours than this alone
        /// </summary>
        public int PullMaxAdds { get; set; } = 2;

        /// <summary>
        /// Each neighbour makes a target look this many meters further away when a bot picks what to attack
        /// </summary>
        public float PullAddPenalty { get; set; } = 20f;
    }
}
