namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots spend their honor at the honor shop, on gear better than what they wear and on experience potions
        /// </summary>
        public bool HonorShop { get; set; } = true;

        /// <summary>
        /// Bots spend their vocation badges on scrolls that speed up the vocation they are best at, and read them before they gather
        /// </summary>
        public bool BadgeShop { get; set; } = true;

        /// <summary>
        /// How often a bot looks whether its honor and badges are worth a trip, in minutes
        /// </summary>
        public int PointShopCheckMinutes { get; set; } = 30;

        /// <summary>
        /// The longest trip a bot makes to one of these shops, in minutes. A bot further away keeps its points.
        /// </summary>
        public int PointShopMaxTripMinutes { get; set; } = 10;

        /// <summary>
        /// A bot that wants gear from the honor shop and cannot pay for it yet saves up and buys nothing else there
        /// </summary>
        public bool HonorSaveForGear { get; set; } = true;

        /// <summary>
        /// The most experience potions a bot buys on one trip
        /// </summary>
        public int HonorPotionsPerTrip { get; set; } = 5;

        /// <summary>
        /// How many of its vocation scrolls a bot keeps in its bag
        /// </summary>
        public int BadgeScrollStock { get; set; } = 2;
    }
}
