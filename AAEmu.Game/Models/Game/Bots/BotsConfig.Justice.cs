namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots take part in the justice system: they stand trial, serve on juries and sit out jail time
        /// </summary>
        public bool Justice { get; set; } = true;

        /// <summary>
        /// How many of every hundred arrested bots ask for a trial, the others plead guilty
        /// </summary>
        public int TrialPercent { get; set; } = 60;

        /// <summary>
        /// How many of every hundred bots may be called for jury duty
        /// </summary>
        public int JurorPercent { get; set; } = 30;

        /// <summary>
        /// The lowest level a bot serves on a jury at
        /// </summary>
        public int JurorMinLevel { get; set; } = 30;

        /// <summary>
        /// The most bots on one jury, so players find a seat as well
        /// </summary>
        public int JuryMaxBots { get; set; } = 3;

        /// <summary>
        /// How many of every hundred verdicts of a bot are "not guilty"
        /// </summary>
        public int JuryMercyPercent { get; set; } = 25;

        /// <summary>
        /// Bots report footprints and bloodstains they come across
        /// </summary>
        public bool ReportCrimes { get; set; } = true;

        /// <summary>
        /// How many of every hundred pieces of evidence a bot walks past it reports
        /// </summary>
        public int ReportCrimePercent { get; set; } = 30;

        /// <summary>
        /// How close a bot has to be to evidence to report it, in meters
        /// </summary>
        public float ReportCrimeRadius { get; set; } = 12f;

        /// <summary>
        /// How many of every hundred bots steal crops that others planted on open ground
        /// </summary>
        public int ThiefPercent { get; set; } = 5;

        /// <summary>
        /// Bots steal from players as well, not only from other bots
        /// </summary>
        public bool ThievesRobPlayers { get; set; }

        /// <summary>
        /// Bots talk about arrests, trials and jail time in faction chat
        /// </summary>
        public bool TrialChat { get; set; } = true;

        /// <summary>
        /// How many of every hundred bots of the faction shout something at each stage of a trial
        /// </summary>
        public int TrialChatPercent { get; set; } = 4;

        /// <summary>
        /// The most lines bots add to faction chat at one stage of one trial
        /// </summary>
        public int TrialChatMaxLines { get; set; } = 10;

        /// <summary>
        /// How many of every hundred times a bot says something about its own arrest, sentence or release
        /// </summary>
        public int TrialChatOwnPercent { get; set; } = 70;

        /// <summary>
        /// Minutes between two complaints of a bot that sits in jail, 0 for a quiet prisoner
        /// </summary>
        public int JailChatMinutes { get; set; } = 4;

        /// <summary>
        /// Bots react when the zone they are in goes to war
        /// </summary>
        public bool WarZones { get; set; } = true;

        /// <summary>
        /// How many of every hundred bots that do not fight players leave a zone at war
        /// </summary>
        public int WarZoneLeavePercent { get; set; } = 60;

        /// <summary>
        /// Bots above this level stay in a zone at war whatever their nature
        /// </summary>
        public int WarZoneStayAboveLevel { get; set; } = 45;
    }
}
