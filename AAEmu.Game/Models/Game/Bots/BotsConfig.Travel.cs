namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots plan longer trips over a map of the world's towns, quest hubs and transport stops instead of
        /// walking in a straight line. When false a trip is one straight walk.
        /// </summary>
        public bool Travel { get; set; } = true;

        /// <summary>
        /// NPCs, mailboxes and stops this close together count as one place on the travel map, in meters.
        /// Keep it below <see cref="MerchantRadius"/> so a bot standing in a place can reach its merchant.
        /// </summary>
        public float TravelClusterRadius { get; set; } = 30f;

        /// <summary>
        /// Two places up to this far apart are connected by walking, in meters. Longer trips go from place to place.
        /// </summary>
        public float TravelWalkLinkDistance { get; set; } = 1200f;

        /// <summary>
        /// When the travel map knows no way, a bot still walks straight to a goal that is no further than this, in meters
        /// </summary>
        public float TravelMaxDirectDistance { get; set; } = 2500f;

        /// <summary>
        /// Bots ride on carriages and airships. They wait at the stop, take a seat in the carriage or climb the
        /// tower and walk onto the deck, and get off where they want to go.
        /// </summary>
        public bool TravelRides { get; set; } = true;

        /// <summary>
        /// On this many of its trips a bot is in the mood for a ride, in percent. It then takes one even where walking
        /// would be a bit quicker, and does not open a portal. On all other trips it rides only when that saves time.
        /// </summary>
        public int TravelRidePercent { get; set; } = 35;

        /// <summary>
        /// A bot does not wait longer than this for a carriage or an airship, in seconds
        /// </summary>
        public int TravelRideMaxWaitSeconds { get; set; } = 300;

        /// <summary>
        /// How often a bot says something while it waits for a ride or gets on, in percent. Needs Chatter and ChatEvents.
        /// </summary>
        public int TravelRideChatPercent { get; set; } = 15;

        /// <summary>
        /// What a bot does with the routes of carriages and airships when <see cref="TravelRides"/> is off. With false
        /// it walks along the road of a carriage and does not use airships. With true it walks to the stop, waits
        /// there for as long as the ride would take and is then moved to the other stop.
        /// </summary>
        public bool TravelTransferTeleport { get; set; }

        /// <summary>
        /// How long a bot counts on waiting for a carriage or an airship to come, in seconds.
        /// Only used with <see cref="TravelTransferTeleport"/>.
        /// </summary>
        public int TravelTransferWaitSeconds { get; set; } = 60;

        /// <summary>
        /// Bots use recall to get to their return point when that is the quickest way
        /// </summary>
        public bool TravelRecall { get; set; } = true;

        /// <summary>
        /// Bots cast the recall spell for real, so players see the cast. With false the bot only stands for
        /// the cast time and is then moved.
        /// </summary>
        public bool TravelRecallCast { get; set; } = true;

        /// <summary>
        /// The recall spell, by skill id
        /// </summary>
        public uint TravelRecallSkillId { get; set; } = 10594;

        /// <summary>
        /// How long a recall takes, in seconds
        /// </summary>
        public int TravelRecallCastSeconds { get; set; } = 10;

        /// <summary>
        /// Bots open a portal to a return point of their faction on long trips and step through it.
        /// The portal stays open for a moment, so players near the bot can use it too.
        /// </summary>
        public bool TravelPortals { get; set; } = true;

        /// <summary>
        /// Lowest level a bot opens portals at
        /// </summary>
        public int TravelPortalMinLevel { get; set; } = 10;

        /// <summary>
        /// The spell that opens a portal, by skill id
        /// </summary>
        public uint TravelPortalSkillId { get; set; } = 11216;

        /// <summary>
        /// The item a portal burns, by item id. The default is the Hereafter Stone.
        /// </summary>
        public uint TravelPortalStoneItemId { get; set; } = 4052;

        /// <summary>
        /// A bot without Hereafter Stones is given them. With false only bots that own stones open portals.
        /// </summary>
        public bool TravelPortalGiveStones { get; set; } = true;

        /// <summary>
        /// A portal has to save a bot at least this much time on the road before it opens one, in seconds.
        /// Lower values make bots teleport for shorter trips.
        /// </summary>
        public int TravelPortalMinSavedSeconds { get; set; } = 240;

        /// <summary>
        /// How long a bot waits between two portals, in minutes
        /// </summary>
        public int TravelPortalCooldownMinutes { get; set; } = 20;

        /// <summary>
        /// How long a bot waits between two recalls, in minutes
        /// </summary>
        public int TravelRecallCooldownMinutes { get; set; } = 30;

        /// <summary>
        /// A travelling bot that got no closer to its next point for this long gives the trip up, in seconds
        /// </summary>
        public int TravelStuckSeconds { get; set; } = 90;

        /// <summary>
        /// Bots walk to a merchant to sell, to an auctioneer to trade and to a mailbox for their mail,
        /// instead of doing all of it from wherever they stand
        /// </summary>
        public bool Errands { get; set; } = true;

        /// <summary>
        /// How far a bot goes for an errand, in meters. With nothing closer than this it does without.
        /// </summary>
        public float ErrandMaxDistance { get; set; } = 1500f;

        /// <summary>
        /// When no merchant, auctioneer or mailbox is in reach: with false (the default) the bot trades and reads
        /// mail from where it stands, as it did before errands. With true it does not until it comes near one.
        /// </summary>
        public bool ErrandsStrict { get; set; }

        /// <summary>
        /// Longest time a bot stands at a merchant, an auctioneer or a mailbox to get its business done, in seconds
        /// </summary>
        public int ErrandStaySeconds { get; set; } = 45;

        /// <summary>
        /// After an errand that could not be done a bot leaves that kind of errand alone for this long, in minutes
        /// </summary>
        public int ErrandRetryMinutes { get; set; } = 10;

        /// <summary>
        /// A bot that knows of no new mail still looks into a mailbox this often, in minutes.
        /// Auction sales arrive as mail.
        /// </summary>
        public int ErrandMailMinutes { get; set; } = 30;

        /// <summary>
        /// After an errand a bot may hang around in town for a moment before it goes back to work
        /// </summary>
        public bool TownIdle { get; set; } = true;

        /// <summary>
        /// How often a bot hangs around after an errand, in percent
        /// </summary>
        public int TownIdlePercent { get; set; } = 50;

        /// <summary>
        /// Shortest time a bot hangs around in town, in seconds
        /// </summary>
        public int TownIdleSecondsMin { get; set; } = 5;

        /// <summary>
        /// Longest time a bot hangs around in town, in seconds
        /// </summary>
        public int TownIdleSecondsMax { get; set; } = 25;

        /// <summary>
        /// How often a bot that hangs around uses an emote instead of just standing, in percent
        /// </summary>
        public int TownIdleEmotePercent { get; set; } = 50;

        /// <summary>
        /// The emotes bots use in town, by their id in express_texts. Empty for any emote that has an animation.
        /// </summary>
        public List<uint> TownIdleEmoteIds { get; set; } = [];

        /// <summary>
        /// A bot that hangs around in town may sit down on a free chair or bench
        /// </summary>
        public bool TownSit { get; set; } = true;

        /// <summary>
        /// How often a bot that hangs around near a free chair sits down, in percent
        /// </summary>
        public int TownSitPercent { get; set; } = 60;

        /// <summary>
        /// How far a bot goes for a chair, in meters
        /// </summary>
        public float TownSitRadius { get; set; } = 25f;

        /// <summary>
        /// The longest a bot stays on its chair, in seconds. The shortest is a third of it.
        /// </summary>
        public int TownSitSeconds { get; set; } = 90;
    }
}
