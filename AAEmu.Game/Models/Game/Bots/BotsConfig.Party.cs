namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// Bots have skill trees that make a tank, a healer or a damage dealer out of them, and spend their points on that role first.
        /// Bots with trees that do not go together get others with their main tree. See <see cref="BotBuildRules"/>.
        /// </summary>
        public bool RoleBuilds { get; set; } = true;

        /// <summary>
        /// Bots in a party take a role from their skill trees. Vitalism heals, defense tanks, everything else deals damage.
        /// See <see cref="BotParty"/>. The party leader can change it by whispering tank, heal or dps.
        /// </summary>
        public bool PartyRoles { get; set; } = true;

        /// <summary>
        /// A bot with a heal that can be cast on others uses it on party members
        /// </summary>
        public bool PartyHeal { get; set; } = true;

        /// <summary>
        /// A healer heals a party member whose health is below this percentage. Bots of other roles wait until it is 20 lower.
        /// </summary>
        public int PartyHealBelowPercent { get; set; } = 80;

        /// <summary>
        /// A healer in a party uses its attack skills only while its mana is above this percentage and saves the rest for heals
        /// </summary>
        public int PartyHealerManaReserve { get; set; } = 70;

        /// <summary>
        /// A bot with a revive skill uses it on a dead party member once the fight is over
        /// </summary>
        public bool PartyRevive { get; set; } = true;

        /// <summary>
        /// A tank taunts a mob that is hitting somebody else in the party, and goes for such a mob before the leader's target
        /// </summary>
        public bool PartyTaunt { get; set; } = true;

        /// <summary>
        /// A damage dealer in a party stops attacking a strong mob for a moment when it is about to draw it from the tank
        /// </summary>
        public bool PartyWatchAggro { get; set; } = true;

        /// <summary>
        /// With a tank bot in the party, the other bots leave a mob alone until someone is fighting it
        /// </summary>
        public bool PartyWaitForTank { get; set; } = true;

        /// <summary>
        /// How bots stand around the party leader they follow, one of Close, Line, Wedge, Circle or Spread.
        /// The leader can change it by chat with the same words.
        /// </summary>
        public string PartyFormation { get; set; } = "Wedge";

        /// <summary>
        /// Distance between two bots in a formation, in meters
        /// </summary>
        public float PartyFormationSpacing { get; set; } = 2.5f;

        /// <summary>
        /// In a player's party a bot waits this many seconds before it loots a corpse, so the players pick first.
        /// Below zero the bot does not loot at all while in a player's party.
        /// </summary>
        public int PartyLootDelaySeconds { get; set; } = 15;

        /// <summary>
        /// A bot rolls for every item, also against players. When false it only rolls against a player for gear
        /// that is better than what it wears, and passes on the rest.
        /// </summary>
        public bool PartyRollGreed { get; set; }

        /// <summary>
        /// A bot that hears a player call for a group nearby walks over and asks for an invite
        /// </summary>
        public bool GroupFinder { get; set; } = true;

        /// <summary>
        /// How far from the calling player a bot may be to answer the call, in meters
        /// </summary>
        public float GroupFinderRadius { get; set; } = 200f;

        /// <summary>
        /// Largest level difference between the calling player and the bot that answers
        /// </summary>
        public int GroupFinderLevelGap { get; set; } = 5;

        /// <summary>
        /// How long a bot waits next to the player for an invite before it goes back to what it did, in seconds
        /// </summary>
        public int GroupFinderWaitSeconds { get; set; } = 120;

        /// <summary>
        /// A bot uses a stun, trip or silence on an enemy that is casting something long
        /// </summary>
        public bool InterruptCasts { get; set; } = true;

        /// <summary>
        /// In a party every bot but the tank steps away from an enemy that is casting a skill which hits around itself
        /// </summary>
        public bool DodgeCasts { get; set; } = true;

        /// <summary>
        /// Casts shorter than this are neither interrupted nor dodged, in milliseconds
        /// </summary>
        public int TacticMinCastMs { get; set; } = 1500;

        /// <summary>
        /// How far from the enemy a bot goes to dodge a cast, in meters
        /// </summary>
        public float DodgeDistance { get; set; } = 14f;

        /// <summary>
        /// Rules for single bosses, see <see cref="BotBossRule"/>. Each names an NPC and the skills to run from or interrupt.
        /// </summary>
        public List<BotBossRule> BossRules { get; set; } = [];

        /// <summary>
        /// Bots that hunt near each other form small parties of their own for a while, see <see cref="BotGroups"/>
        /// </summary>
        public bool BotGroups { get; set; } = true;

        /// <summary>
        /// Share of the online bots that are in a party of bots at a time, in percent
        /// </summary>
        public int BotGroupPercent { get; set; } = 15;

        /// <summary>
        /// Bots in a party of bots, the leader included. 2 to 5.
        /// </summary>
        public int BotGroupSize { get; set; } = 3;

        /// <summary>
        /// Bots below this level stay on their own
        /// </summary>
        public int BotGroupMinLevel { get; set; } = 5;

        /// <summary>
        /// Largest level difference between the leader and a member of a party of bots
        /// </summary>
        public int BotGroupLevelGap { get; set; } = 3;

        /// <summary>
        /// How near to the leader a bot has to be to be asked into its party, in meters
        /// </summary>
        public float BotGroupRadius { get; set; } = 100f;

        /// <summary>
        /// A party of bots stays together for at least this long, in minutes
        /// </summary>
        public int BotGroupMinutesMin { get; set; } = 20;

        /// <summary>
        /// A party of bots breaks up after at most this long, in minutes
        /// </summary>
        public int BotGroupMinutesMax { get; set; } = 45;

        /// <summary>
        /// A party leader can whisper a bot the orders bags, give, sell, equip and use, see <see cref="BotOrders"/>
        /// </summary>
        public bool Orders { get; set; } = true;

        /// <summary>
        /// A bot hands an item from its bag to its party leader in a trade when told to. When false it keeps its things.
        /// </summary>
        public bool OrderGive { get; set; } = true;

        /// <summary>
        /// A bot also hands over money when its party leader tells it to. Off by default, it would let any player
        /// who invites a bot empty its purse.
        /// </summary>
        public bool OrderGiveMoney { get; set; } = false;

        /// <summary>
        /// A party leader can change how the bots behave with the words passive, defensive, aggressive, loot, noloot,
        /// tight and loose
        /// </summary>
        public bool Strategies { get; set; } = true;
    }
}
