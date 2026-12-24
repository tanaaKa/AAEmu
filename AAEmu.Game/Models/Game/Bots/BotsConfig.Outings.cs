namespace AAEmu.Game.Models.Game.Bots
{
    public partial class BotsConfig
    {
        /// <summary>
        /// A bot in a party goes into dungeons and other instances after its leader and leaves them when the leader does,
        /// see <see cref="BotDungeon"/>
        /// </summary>
        public bool Dungeons { get; set; } = true;

        /// <summary>
        /// How many parties of bots run a dungeon of their own at a time, 0 for none. <see cref="BotDungeonPlaces"/> lists the dungeons.
        /// </summary>
        public int DungeonRuns { get; set; } = 1;

        /// <summary>
        /// Shortest time between the start of two dungeon runs, in minutes
        /// </summary>
        public int DungeonRunMinutes { get; set; } = 15;

        /// <summary>
        /// A party of bots leaves a dungeon after this long, in minutes
        /// </summary>
        public int DungeonMaxMinutes { get; set; } = 45;

        /// <summary>
        /// A party of bots gives a dungeon up once its leader has died this often
        /// </summary>
        public int DungeonMaxDeaths { get; set; } = 4;

        /// <summary>
        /// Only bots this near to the entrance of a dungeon are asked to come along, in meters
        /// </summary>
        public float DungeonRadius { get; set; } = 4000f;

        /// <summary>
        /// How many groups of bots hunt a world boss at a time, 0 for none. The boss stays away for hours after that, like for players.
        /// </summary>
        public int BossHunts { get; set; } = 1;

        /// <summary>
        /// Shortest time between the start of two boss hunts, in minutes
        /// </summary>
        public int BossHuntMinutes { get; set; } = 30;

        /// <summary>
        /// A group of bots leaves a boss alone after this long, in minutes
        /// </summary>
        public int BossMaxMinutes { get; set; } = 20;

        /// <summary>
        /// A group of bots gives a boss up once its leader has died this often
        /// </summary>
        public int BossMaxDeaths { get; set; } = 2;

        /// <summary>
        /// Only bots this near to a boss are asked to come along, in meters
        /// </summary>
        public float BossRadius { get; set; } = 4000f;

        /// <summary>
        /// How many groups of bots go to rifts at a time, 0 for none. The Crimson Rift opens in two zones at once. With more groups than
        /// open rifts the other side sends one as well. The rifts themselves open with TowerDefEvents in the world settings.
        /// </summary>
        public int RiftGroups { get; set; } = 2;

        /// <summary>
        /// A group of bots gives a rift up once its leader has died this often
        /// </summary>
        public int RiftMaxDeaths { get; set; } = 4;

        /// <summary>
        /// Only bots this near to a rift are asked to come along, in meters
        /// </summary>
        public float RiftRadius { get; set; } = 5000f;

        /// <summary>
        /// How many battles between a raid of each side go on at a time, 0 for none, see <see cref="BotBattle"/>.
        /// Players outside of the two raids are only attacked first with <see cref="Pvp"/> on.
        /// </summary>
        public int WarRaids { get; set; } = 1;

        /// <summary>
        /// Shortest time between the start of two battles, in minutes. While a zone is in conflict or at war it is half as long.
        /// </summary>
        public int WarRaidMinutes { get; set; } = 30;

        /// <summary>
        /// Bots in each raid of a battle
        /// </summary>
        public int WarRaidSize { get; set; } = 10;

        /// <summary>
        /// With fewer bots than this on one side there is no battle
        /// </summary>
        public int WarRaidMinSize { get; set; } = 5;

        /// <summary>
        /// A battle nobody has won ends after this long, in minutes
        /// </summary>
        public int WarRaidMaxMinutes { get; set; } = 10;

        /// <summary>
        /// Bots that go somewhere together have this long to get to the place where they meet, in minutes
        /// </summary>
        public int OutingGatherMinutes { get; set; } = 12;

        /// <summary>
        /// A dead bot with a healer of its party nearby waits this long to be revived, in seconds.
        /// After that it goes to the next return point like a bot on its own.
        /// </summary>
        public int PartyReviveWaitSeconds { get; set; } = 45;
    }
}
