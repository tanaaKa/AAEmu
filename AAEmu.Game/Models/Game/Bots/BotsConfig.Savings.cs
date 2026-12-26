namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots save money for a wagon, a ship, a better glider or a special mount, see <see cref="BotSavings"/>
        /// </summary>
        public bool Savings { get; set; } = true;

        /// <summary>
        /// The share of its money beyond its reserve a bot puts away for its goal, in percent
        /// </summary>
        public int SavingsPercent { get; set; } = 60;

        /// <summary>
        /// How many of the bots want a special mount, in percent
        /// </summary>
        public int SavingsMountPercent { get; set; } = 40;

        /// <summary>
        /// The level bots start to save for a special mount at
        /// </summary>
        public int SavingsMountMinLevel { get; set; } = 30;

        /// <summary>
        /// A mount has to be worth this much to be special, in copper
        /// </summary>
        public int SavingsMountMinPrice { get; set; } = 50000;

        /// <summary>
        /// Special mounts have one of these words in their English item name
        /// </summary>
        public List<string> SavingsMountWords { get; set; } = ["lilyut horse", "bjorne", "ursun", "boar"];

        /// <summary>
        /// How often a bot tells the people around it that it got what it saved for, in percent
        /// </summary>
        public int SavingsChatPercent { get; set; } = 50;
    }
}
