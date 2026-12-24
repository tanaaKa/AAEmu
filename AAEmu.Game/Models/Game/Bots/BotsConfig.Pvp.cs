namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// A bot comes back from a death with full health and mana. When false it has what the game gives a revived character.
        /// </summary>
        public bool ReviveFullHealth { get; set; } = true;

        /// <summary>
        /// A bot that died this many times within <see cref="DeathLoopMinutes"/> stops running back to where it died,
        /// see <see cref="BotDeaths"/>. 0 turns it off.
        /// </summary>
        public int DeathLoopCount { get; set; } = 3;

        /// <summary>
        /// The time in which <see cref="DeathLoopCount"/> deaths count as dying over and over, in minutes
        /// </summary>
        public int DeathLoopMinutes { get; set; } = 10;

        /// <summary>
        /// How long a bot that kept dying stays around its revive point (or its starting place) and leaves its quests alone, in minutes
        /// </summary>
        public int DeathLoopRestMinutes { get; set; } = 5;

        /// <summary>
        /// A mob that is fighting next to a bot that just died, far from where the mob belongs, is sent back home
        /// </summary>
        public bool SendStrayMobsHome { get; set; } = true;

        /// <summary>
        /// How far from its own place a mob has to be to count as a stray, in meters
        /// </summary>
        public float StrayMobDistance { get; set; } = 60f;

        /// <summary>
        /// A bot that is losing a fight badly runs away instead of dying, see <see cref="BotFlee"/>. Never in a duel.
        /// </summary>
        public bool Flee { get; set; } = true;

        /// <summary>
        /// A bot runs once its health is below this percentage and what it fights is in better shape than itself.
        /// Halved for a bot in a player's party, which is expected to stand its ground.
        /// </summary>
        public int FleeHealthPercent { get; set; } = 25;

        /// <summary>
        /// With more attackers than this on it a bot runs as soon as it is hurt, without waiting for its health to get low.
        /// Two more are allowed in a player's party.
        /// </summary>
        public int FleeMaxAttackers { get; set; } = 3;

        /// <summary>
        /// Against something this many levels above the bot, the bot runs 15 health percent earlier
        /// </summary>
        public int FleeLevelGap { get; set; } = 4;

        /// <summary>
        /// How far a bot runs in one go when it flees, in meters
        /// </summary>
        public float FleeDistance { get; set; } = 35f;

        /// <summary>
        /// A bot that is still being attacked after running for this many seconds turns around and fights
        /// </summary>
        public int FleeMaxSeconds { get; set; } = 20;

        /// <summary>
        /// A bot does not flee to a place that is more than this many meters above or below it, so it stays off cliffs
        /// </summary>
        public float FleeMaxClimb { get; set; } = 6f;

        /// <summary>
        /// Bots whose attack skills are mostly ranged fight from a distance. They come closer when nothing they have can be cast from there.
        /// </summary>
        public bool StandBack { get; set; } = true;

        /// <summary>
        /// Bots that fight from a distance also step back from an NPC that got next to them
        /// </summary>
        public bool Kite { get; set; } = false;

        /// <summary>
        /// A skill that reaches at least this far counts as ranged, in meters
        /// </summary>
        public float KiteMinSkillRange { get; set; } = 15f;

        /// <summary>
        /// Shortest time between two steps back, in seconds. Without a pause a bot would only run and never cast.
        /// </summary>
        public int KiteIntervalSeconds { get; set; } = 6;

        /// <summary>
        /// Bots attack players of a hostile faction on their own, see <see cref="BotPvp"/>. Off by default.
        /// </summary>
        public bool Pvp { get; set; }

        /// <summary>
        /// A bot that a player attacks fights back. Separate from <see cref="Pvp"/>, a bot defends itself even when it
        /// never starts a fight with a player.
        /// </summary>
        public bool PvpDefend { get; set; } = true;

        /// <summary>
        /// Bots also start fights with bots of a hostile faction. When false they only hunt real players.
        /// Needs <see cref="Pvp"/>.
        /// </summary>
        public bool PvpBotsFightBots { get; set; }

        /// <summary>
        /// How many of the bots start fights with players, in percent. Which ones is decided by the bot's name,
        /// so a bot is either a killer or it is not.
        /// </summary>
        public int PvpAggressionPercent { get; set; } = 30;

        /// <summary>
        /// How far around itself a bot looks for players to attack, in meters
        /// </summary>
        public float PvpRadius { get; set; } = 40f;

        /// <summary>
        /// A bot does not start a fight with a player more than this many levels above it
        /// </summary>
        public int PvpMaxLevelsAbove { get; set; } = 3;

        /// <summary>
        /// A bot does not start a fight with a player more than this many levels below it
        /// </summary>
        public int PvpMaxLevelsBelow { get; set; } = 5;

        /// <summary>
        /// Bots also start fights while a zone is still building up to a conflict (tension up to crisis).
        /// When false they only do so while the zone is in conflict or at war. Never during peace.
        /// </summary>
        public bool PvpInTensionZones { get; set; }

        /// <summary>
        /// Bots also attack players of a hostile faction who walk into a zone of the bot's own side, whatever
        /// the conflict state of that zone. Needs <see cref="Pvp"/>.
        /// </summary>
        public bool PvpHomeZones { get; set; }

        /// <summary>
        /// A bot with less health than this percentage does not start a fight with a player
        /// </summary>
        public int PvpMinHealthPercent { get; set; } = 60;

        /// <summary>
        /// How often a bot says something after a fight with a player, in percent. Needs Chatter and ChatEvents.
        /// </summary>
        public int PvpChatPercent { get; set; } = 35;

        /// <summary>
        /// A bot helps a character of its own side nearby who is attacked by a player of a hostile faction.
        /// All bots that help go for the same attacker. Separate from <see cref="Pvp"/>, helping is not starting a fight.
        /// </summary>
        public bool PvpAssist { get; set; } = true;

        /// <summary>
        /// How far around itself a bot notices such an attack, in meters
        /// </summary>
        public float PvpAssistRadius { get; set; } = 40f;

        /// <summary>
        /// A bot does not come to help against an attacker more than this many levels above it
        /// </summary>
        public int PvpAssistMaxLevelsAbove { get; set; } = 5;

        /// <summary>
        /// Bots join the arena queues, see <see cref="BotArena"/>
        /// </summary>
        public bool Arena { get; set; } = true;

        /// <summary>
        /// Bots also fill matches when no player is waiting in the queue. When false they only join a queue a player is in.
        /// </summary>
        public bool ArenaBotsAlone { get; set; }

        /// <summary>
        /// Most bots waiting in one arena queue at the same time
        /// </summary>
        public int ArenaMaxBots { get; set; } = 9;

        /// <summary>
        /// Lowest level of a bot that goes to the arena
        /// </summary>
        public int ArenaMinLevel { get; set; } = 10;

        /// <summary>
        /// A bot only joins the queue of a player within this many levels of its own, 0 for any level
        /// </summary>
        public int ArenaLevelGap { get; set; } = 10;

        /// <summary>
        /// A bot leaves the queue after waiting this many minutes without a match
        /// </summary>
        public int ArenaQueueMinutes { get; set; } = 5;

        /// <summary>
        /// A bot leaves a match that has gone on for this many minutes, so one that never starts or ends does not keep it
        /// </summary>
        public int ArenaMaxMinutes { get; set; } = 20;
    }
}
