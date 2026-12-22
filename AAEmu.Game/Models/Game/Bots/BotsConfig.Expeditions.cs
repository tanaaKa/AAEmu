namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots found expeditions among themselves, join them and answer expedition invites.
        /// When false bots leave expeditions alone; the ones they are already in stay as they are.
        /// </summary>
        public bool Expeditions { get; set; } = true;

        /// <summary>
        /// How many bot expeditions the server keeps in existence for each faction that has bots online.
        /// Fewer are made while there are too few bots to fill them. 0 makes none.
        /// </summary>
        public int ExpeditionsPerFaction { get; set; } = 3;

        /// <summary>
        /// The smallest size a bot expedition is filled up to. Each expedition gets its own size between the minimum and the maximum.
        /// </summary>
        public int ExpeditionSizeMin { get; set; } = 8;

        /// <summary>
        /// The largest size a bot expedition is filled up to
        /// </summary>
        public int ExpeditionSizeMax { get; set; } = 40;

        /// <summary>
        /// Share of the bots, in percent, that never join a bot expedition by themselves. They can still take an invite from a player.
        /// </summary>
        public int ExpeditionUnguildedPercent { get; set; } = 30;

        /// <summary>
        /// Share of the bots in a bot expedition, in percent, that its owner promotes to the lowest role that may invite
        /// </summary>
        public int ExpeditionOfficerPercent { get; set; } = 15;

        /// <summary>
        /// Seconds between two looks at the bot expeditions and families
        /// </summary>
        public int ExpeditionUpkeepSeconds { get; set; } = 5;

        /// <summary>
        /// How many bots at most join an expedition per look. Every join writes the whole expedition to the database, so keep it low.
        /// </summary>
        public int ExpeditionJoinsPerPass { get; set; } = 2;

        /// <summary>
        /// A founding bot that cannot pay the expedition fee is given what it is short of. When false such a bot founds nothing.
        /// </summary>
        public bool ExpeditionFundFounders { get; set; } = true;

        /// <summary>
        /// Bots answer expedition invites from players. When false they turn every invite down.
        /// </summary>
        public bool ExpeditionAcceptInvites { get; set; } = true;

        /// <summary>
        /// Chance in percent that a bot without an expedition accepts a player's invite
        /// </summary>
        public int ExpeditionAcceptPercent { get; set; } = 80;

        /// <summary>
        /// Bots that may invite ask nearby players without an expedition to join theirs
        /// </summary>
        public bool ExpeditionRecruitPlayers { get; set; }

        /// <summary>
        /// Chance in percent that a bot that may invite and stands near such a player sends the invite, rolled about twice a minute
        /// </summary>
        public int ExpeditionRecruitChancePercent { get; set; } = 10;

        /// <summary>
        /// Minutes before any bot invites the same player again
        /// </summary>
        public int ExpeditionRecruitCooldownMinutes { get; set; } = 120;

        /// <summary>
        /// How near a player has to stand for a bot to invite them, in meters
        /// </summary>
        public float ExpeditionRecruitRadius { get; set; } = 30f;

        /// <summary>
        /// Bots talk in expedition and family chat: greetings, congratulations, small talk and answers.
        /// Only where a player is online to read it. Also needs Chatter.
        /// </summary>
        public bool ExpeditionChat { get; set; } = true;

        /// <summary>
        /// Average seconds between two bits of small talk in one expedition or family
        /// </summary>
        public int ExpeditionChatIntervalSeconds { get; set; } = 300;

        /// <summary>
        /// Chance in percent that a bot answers a player's line in expedition or family chat
        /// </summary>
        public int ExpeditionChatReplyPercent { get; set; } = 70;

        /// <summary>
        /// Bots form families among themselves and answer family invites
        /// </summary>
        public bool Families { get; set; } = true;

        /// <summary>
        /// Share of the bots, in percent, that look for a family among the other bots
        /// </summary>
        public int FamilyPercent { get; set; } = 10;

        /// <summary>
        /// The smallest size a bot family is filled up to, at least 2
        /// </summary>
        public int FamilySizeMin { get; set; } = 2;

        /// <summary>
        /// The largest size a bot family is filled up to, at most 8, which is all the client can show
        /// </summary>
        public int FamilySizeMax { get; set; } = 6;

        /// <summary>
        /// Bots answer family invites from players. When false they turn every invite down.
        /// </summary>
        public bool FamilyAcceptInvites { get; set; } = true;

        /// <summary>
        /// Chance in percent that a bot accepts a family invite from a player it has nothing to do with
        /// </summary>
        public int FamilyAcceptPercent { get; set; } = 20;

        /// <summary>
        /// Chance in percent that a bot accepts a family invite from a player in its expedition or from its party leader
        /// </summary>
        public int FamilyAcceptKnownPercent { get; set; } = 85;
    }
}
