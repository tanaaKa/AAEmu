using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Containers;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Transform;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// An armor piece or weapon a new bot could be given
/// </summary>
/// <param name="TemplateId">Item template</param>
/// <param name="Slot">Equipment slot it goes in</param>
/// <param name="IsWeapon">True for weapons, shields and instruments, false for armor</param>
/// <param name="Kind">Armor type for armor, kind of weapon for weapons</param>
/// <param name="Level">Item level</param>
/// <param name="LevelRequirement">Level a character needs to wear it</param>
/// <param name="Gender">Gender that can wear it, 0 for both</param>
public readonly record struct BotGearCandidate(uint TemplateId, EquipmentItemSlot Slot, bool IsWeapon, uint Kind, int Level, int LevelRequirement, byte Gender);

/// <summary>
/// A place a new bot could be put: where an NPC stands that hands out a quest
/// </summary>
/// <param name="NpcId">Template of the NPC</param>
/// <param name="Level">Level of the quest it has for the bot</param>
/// <param name="X">Where the NPC stands</param>
/// <param name="Y">Where the NPC stands</param>
/// <param name="Z">Where the NPC stands</param>
public readonly record struct BotSpawnCandidate(uint NpcId, int Level, float X, float Y, float Z);

/// <summary>
/// Makes a newly created bot a character of a higher level, so that the world past the starting zones has people
/// in it: picks the level, raises the character to it the way the server's own level command does, gives it the
/// skill trees, armor and weapons of that level, and says where characters of that level are found.
/// Works on a character that is not in the world yet. Skills are not learned here, the bot spends its skill points
/// itself after it logs in.
/// </summary>
public static class BotLeveler
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Players choose their second skill tree at this level</summary>
    public const int SecondTreeLevel = 5;

    /// <summary>Players choose their third skill tree at this level</summary>
    public const int ThirdTreeLevel = 10;

    /// <summary>A new bot stands at least this far from the quest NPC it is put next to, in meters</summary>
    private const float MinPlaceDistance = 1.5f;

    /// <summary>The skill trees a bot can get as its second and third</summary>
    private static readonly AbilityType[] s_trees =
    [
        AbilityType.Fight, AbilityType.Illusion, AbilityType.Adamant, AbilityType.Will, AbilityType.Death,
        AbilityType.Wild, AbilityType.Magic, AbilityType.Vocation, AbilityType.Romance, AbilityType.Love
    ];

    /// <summary>The slots a new bot gets gear for</summary>
    private static readonly EquipmentItemSlot[] s_gearSlots =
    [
        EquipmentItemSlot.Head, EquipmentItemSlot.Chest, EquipmentItemSlot.Waist, EquipmentItemSlot.Legs,
        EquipmentItemSlot.Hands, EquipmentItemSlot.Feet, EquipmentItemSlot.Arms, EquipmentItemSlot.Back,
        EquipmentItemSlot.Mainhand, EquipmentItemSlot.Offhand, EquipmentItemSlot.Ranged, EquipmentItemSlot.Musical
    ];

    private static readonly EquipmentItemSlot[] s_armorSlots =
    [
        EquipmentItemSlot.Head, EquipmentItemSlot.Chest, EquipmentItemSlot.Waist, EquipmentItemSlot.Legs,
        EquipmentItemSlot.Hands, EquipmentItemSlot.Feet, EquipmentItemSlot.Arms
    ];

    private static readonly EquipmentItemSlot[] s_weaponSlots =
    [
        EquipmentItemSlot.Mainhand, EquipmentItemSlot.Offhand, EquipmentItemSlot.Ranged, EquipmentItemSlot.Musical
    ];

    private static readonly TimeSpan s_errorLogInterval = TimeSpan.FromMinutes(1);

    /// <summary>Gear by slot, weapon or armor, and kind. Built on first use.</summary>
    private static volatile Dictionary<(EquipmentItemSlot Slot, bool IsWeapon, uint Kind), List<BotGearCandidate>> s_gear;

    private static int s_prepared;
    private static int s_levelSum;
    private static int s_notRaised;
    private static int s_treesGiven;
    private static int s_gearGiven;
    private static int s_gearRefused;
    private static int s_armed;
    private static int s_dressed;
    private static int s_placed;
    private static int s_placedBelowLevel;
    private static int s_notPlaced;
    private static int s_errors;
    private static int s_gearKnown = -1;
    private static long s_nextErrorLog;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: how many bots were made at a higher level and what they were given</summary>
    public static string Diagnostics
    {
        get
        {
            var prepared = s_prepared;
            var average = prepared > 0 ? (double)s_levelSum / prepared : 0;
            var gearKnown = s_gearKnown < 0 ? "not looked up yet" : s_gearKnown.ToString();
            return $"{prepared} bots made above level 1 (average level {average:0.#}), {s_notRaised} not raised, "
                   + $"{s_treesGiven} skill trees given, {s_gearGiven} gear pieces given, {s_gearRefused} refused, {s_armed} bots without weapons armed, {s_dressed} bots got the armor of their class, gear items known: {gearKnown}, "
                   + $"{s_placed} placed at quest NPCs ({s_placedBelowLevel} of them at a lower level's), {s_notPlaced} left at the race start, {s_errors} errors";
        }
    }

    #region Rules

    /// <summary>
    /// The level a new bot gets
    /// </summary>
    /// <param name="minLevel">Lowest level</param>
    /// <param name="maxLevel">Highest level, whichever way round the two are given</param>
    /// <param name="levelCap">The server's level cap, 0 or less for none</param>
    /// <param name="bias">1 spreads evenly, higher values prefer low levels, below 1 counts as 1</param>
    /// <param name="roll">A random number from 0 up to but not including 1</param>
    public static int PickLevel(int minLevel, int maxLevel, int levelCap, double bias, double roll)
    {
        var cap = levelCap > 0 ? levelCap : int.MaxValue;
        var low = Math.Clamp(Math.Min(minLevel, maxLevel), 1, cap);
        var high = Math.Clamp(Math.Max(minLevel, maxLevel), low, cap);
        if (high == low)
            return low;

        if (double.IsNaN(bias) || bias < 1)
            bias = 1;
        if (double.IsNaN(roll))
            roll = 0;
        roll = Math.Clamp(roll, 0, 1);

        var span = high - low + 1;
        var step = (int)(span * Math.Pow(roll, bias));
        return low + Math.Min(step, span - 1);
    }

    /// <summary>
    /// How many skill trees a character of a level has
    /// </summary>
    public static int TreeCount(int level)
    {
        if (level >= ThirdTreeLevel)
            return 3;

        return level >= SecondTreeLevel ? 2 : 1;
    }

    /// <summary>
    /// One more skill tree for a character
    /// </summary>
    /// <param name="pool">The trees there are</param>
    /// <param name="taken">The trees the character already has</param>
    /// <param name="pick">Any number, decides which of the free trees it is</param>
    /// <returns>Null when every tree is taken</returns>
    public static AbilityType? PickTree(IEnumerable<AbilityType> pool, IReadOnlyCollection<AbilityType> taken, int pick)
    {
        var free = pool.Where(tree => tree != AbilityType.None && tree != AbilityType.General && !taken.Contains(tree)).Distinct().ToList();
        if (free.Count == 0)
            return null;

        return free[(int)((uint)pick % (uint)free.Count)];
    }

    /// <summary>
    /// Whether an item is ordinary gear a character would have bought, made or found: a merchant takes it back,
    /// it does not belong to a quest and it does not run out
    /// </summary>
    public static bool IsSeedGear(ItemTemplate template)
    {
        if (template == null || template.Level <= 0 || !template.Sellable || template.LootQuestId != 0)
            return false;

        return template.ExpAbsLifetime <= 0 && template.ExpOnlineLifetime <= 0 && template.ExpDate <= DateTime.MinValue;
    }

    /// <summary>
    /// The gear for one slot of a new bot: of the wanted kind, wearable at its level, better than what it wears,
    /// and of those the one with the highest item level
    /// </summary>
    /// <param name="candidates">The items there are</param>
    /// <param name="slot">Slot to fill</param>
    /// <param name="isWeapon">True for a weapon, shield or instrument, false for armor</param>
    /// <param name="kind">Armor type or kind of weapon the bot uses in that slot</param>
    /// <param name="level">Level of the bot</param>
    /// <param name="wornLevel">Item level of what it wears there now, 0 for nothing</param>
    /// <param name="gender">Gender of the bot</param>
    /// <param name="pick">Any number, decides between items of the same level</param>
    /// <returns>Null when nothing is better than what the bot wears</returns>
    public static BotGearCandidate? PickGear(IEnumerable<BotGearCandidate> candidates, EquipmentItemSlot slot, bool isWeapon, uint kind,
        int level, int wornLevel, byte gender, int pick)
    {
        var best = new List<BotGearCandidate>();
        var bestLevel = wornLevel;
        foreach (var candidate in candidates)
        {
            if (candidate.Slot != slot || candidate.IsWeapon != isWeapon || candidate.Kind != kind)
                continue;
            if (candidate.Level > level || candidate.LevelRequirement > level || candidate.Level <= wornLevel)
                continue;
            if (candidate.Gender != 0 && candidate.Gender != gender)
                continue;
            if (candidate.Level < bestLevel)
                continue;

            if (candidate.Level > bestLevel)
            {
                bestLevel = candidate.Level;
                best.Clear();
            }

            best.Add(candidate);
        }

        if (best.Count == 0)
            return null;

        best.Sort((a, b) => a.TemplateId.CompareTo(b.TemplateId));
        return best[(int)((uint)pick % (uint)best.Count)];
    }

    /// <summary>
    /// Where a new bot is put: at any of the NPCs with a quest of its level or a few levels below. When there is
    /// none, at one of those with the highest level below that. Never at a quest above its level.
    /// </summary>
    /// <param name="candidates">The places there are</param>
    /// <param name="level">Level of the bot</param>
    /// <param name="maxLevelsBelow">How many levels below the bot's a quest may be to count as one for its level</param>
    /// <param name="pick">Any number, decides between places that are equally good</param>
    /// <returns>Index of the chosen place, -1 when no place has a quest the bot is high enough for</returns>
    public static int PickSpawn(IReadOnlyList<BotSpawnCandidate> candidates, int level, int maxLevelsBelow, int pick)
    {
        var fitting = new List<int>();
        var below = new List<int>();
        var belowLevel = 0;
        var lowest = level - Math.Max(0, maxLevelsBelow);

        for (var i = 0; i < candidates.Count; i++)
        {
            var questLevel = candidates[i].Level;
            if (questLevel <= 0 || questLevel > level)
                continue;

            if (questLevel >= lowest)
            {
                fitting.Add(i);
                continue;
            }

            if (questLevel < belowLevel)
                continue;

            if (questLevel > belowLevel)
            {
                belowLevel = questLevel;
                below.Clear();
            }

            below.Add(i);
        }

        var choice = fitting.Count > 0 ? fitting : below;
        if (choice.Count == 0)
            return -1;

        return choice[(int)((uint)pick % (uint)choice.Count)];
    }

    /// <summary>
    /// Where a bot that has outgrown its surroundings goes, which is the nearest NPC with a quest of its level
    /// or a few levels below that is above the level of where it is now
    /// </summary>
    /// <param name="candidates">The places there are</param>
    /// <param name="level">Level of the bot</param>
    /// <param name="maxLevelsBelow">How many levels below the bot's a quest may be</param>
    /// <param name="aboveLevel">Level of the mobs where the bot is now</param>
    /// <param name="x">Where the bot is</param>
    /// <param name="y">Where the bot is</param>
    /// <returns>Index of the chosen place, -1 when there is none</returns>
    public static int PickNearestSpawn(IReadOnlyList<BotSpawnCandidate> candidates, int level, int maxLevelsBelow, int aboveLevel, float x, float y)
    {
        var lowest = Math.Max(level - Math.Max(0, maxLevelsBelow), aboveLevel + 1);
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (candidate.Level < lowest || candidate.Level > level)
                continue;

            var dx = candidate.X - x;
            var dy = candidate.Y - y;
            var distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                best = i;
                bestDistance = distance;
            }
        }

        return best;
    }

    #endregion

    /// <summary>
    /// The level a bot would get at a refresh, which is its own unless the roll comes out higher
    /// </summary>
    public static int RollRefreshLevel(Character character, Random random)
    {
        if (character == null || !Config.SpreadLevels)
            return character?.Level ?? 0;

        var rolled = PickLevel(Config.SeedMinLevel, Config.SeedMaxLevel, ExperienceManager.Instance.MaxPlayerLevel, Config.SeedLevelBias, random.NextDouble());
        return Math.Max(rolled, character.Level);
    }

    /// <summary>
    /// Brings a bot that is not in the world further along. A higher level comes with its skill trees, gear and place,
    /// the same level only with gear when the settings hand that out.
    /// </summary>
    /// <param name="character">A character that is loaded but not in the world</param>
    /// <param name="level">Level rolled for it</param>
    /// <param name="random">Source of the random choices</param>
    /// <param name="position">Where the bot belongs now, null to leave it where it is</param>
    /// <returns>True when the character was changed</returns>
    public static bool Refresh(Character character, int level, Random random, out WorldSpawnPosition position)
    {
        position = null;
        if (character == null || random == null)
            return false;

        try
        {
            if (level > character.Level)
                return Prepare(character, level, random, out position);
            if (!Config.RefreshGear)
                return false;

            var gear = GiveGear(character, random);
            character.Hp = character.MaxHp;
            character.Mp = character.MaxMp;
            if (gear > 0)
                Logger.Info($"Bot {character.Name} was refreshed with {gear} new gear pieces at level {character.Level}");
            return gear > 0;
        }
        catch (Exception e)
        {
            position = null;
            ReportError(e, $"Could not refresh bot {character.Name}");
            return false;
        }
    }

    /// <summary>
    /// The nearest place with quests for a character that has outgrown the mobs around it
    /// </summary>
    /// <param name="character">A character in the world</param>
    /// <param name="aboveLevel">Level of the mobs where it is now</param>
    /// <param name="where">The place in words, for the log</param>
    /// <param name="allowed">Says which places will do, null for all of them</param>
    /// <returns>Null when there is no such place</returns>
    public static JVector? FindPlaceNear(Character character, int aboveLevel, out string where, Func<JVector, bool> allowed = null)
    {
        where = "";
        var world = WorldManager.Instance.GetWorlds().FirstOrDefault(w => w.Id == WorldManager.DefaultInstanceId);
        if (world == null || character.Transform.WorldId != world.Id)
            return null;

        var level = (int)character.Level;
        var position = character.Transform.World.Position;
        var candidates = Candidates(character, world, level);
        if (allowed != null)
            candidates = candidates.Where(candidate => allowed(new JVector(candidate.X, candidate.Y, candidate.Z))).ToList();
        var index = PickNearestSpawn(candidates, level, Config.SeedPlaceLevelsBelow, aboveLevel, position.X, position.Y);
        if (index < 0)
            return null;

        var chosen = candidates[index];
        where = $"NPC {chosen.NpcId} with a level {chosen.Level} quest ({chosen.X:0}, {chosen.Y:0}, {chosen.Z:0})";
        return new JVector(chosen.X, chosen.Y, chosen.Z);
    }

    /// <summary>
    /// Every friendly NPC that has a quest the character is high enough for, with the highest such quest
    /// </summary>
    private static List<BotSpawnCandidate> Candidates(Character character, WorldInstance world, int level)
    {
        var start = character.Transform.World.Position;
        var candidates = new List<BotSpawnCandidate>();
        var friendly = new Dictionary<uint, bool>();

        foreach (var (npcId, quests) in BotQuestCatalog.GetGivers(world))
        {
            // The highest quest the bot is not too low for
            var questLevel = 0;
            foreach (var quest in quests)
            {
                if (quest.Level <= level && quest.Level > questLevel)
                    questLevel = quest.Level;
            }

            if (questLevel <= 0)
                continue;

            if (!friendly.TryGetValue(npcId, out var isFriendly))
                friendly[npcId] = isFriendly = IsFriendly(character, npcId);
            if (!isFriendly)
                continue;

            // An NPC that stands in several places counts where it is nearest to the character
            if (BotQuestCatalog.TryFindSpawn(world, [npcId], start, float.MaxValue, out var spawn))
                candidates.Add(new BotSpawnCandidate(npcId, questLevel, spawn.X, spawn.Y, spawn.Z));
        }

        return candidates;
    }

    /// <summary>
    /// Picks a level for a newly created bot from the configured range and makes it a character of that level
    /// </summary>
    /// <param name="character">A character that was just created and is not in the world</param>
    /// <param name="random">Source of the random choices</param>
    /// <param name="position">Where the bot belongs at its level, null to leave it where it is</param>
    /// <returns>True when the character was changed</returns>
    public static bool Prepare(Character character, Random random, out WorldSpawnPosition position)
    {
        position = null;
        if (character == null || random == null || !Config.SpreadLevels)
            return false;

        int level;
        try
        {
            level = PickLevel(Config.SeedMinLevel, Config.SeedMaxLevel, ExperienceManager.Instance.MaxPlayerLevel, Config.SeedLevelBias, random.NextDouble());
        }
        catch (Exception e)
        {
            ReportError(e, $"Could not pick a level for bot {character.Name}");
            return false;
        }

        return Prepare(character, level, random, out position);
    }

    /// <summary>
    /// Makes a newly created bot a character of the given level: level and skill tree levels, skill trees, gear,
    /// full health, and the place it belongs at. Every part that fails is skipped, the bot is then simply less far along.
    /// </summary>
    /// <param name="character">A character that was just created and is not in the world</param>
    /// <param name="level">Level to raise it to. Nothing happens when the character already has it.</param>
    /// <param name="random">Source of the random choices</param>
    /// <param name="position">Where the bot belongs at its level, null to leave it where it is</param>
    /// <returns>True when the character was changed</returns>
    public static bool Prepare(Character character, int level, Random random, out WorldSpawnPosition position)
    {
        position = null;
        if (character == null || random == null)
            return false;

        try
        {
            level = Math.Min(level, ExperienceManager.Instance.MaxPlayerLevel);
            if (level <= character.Level)
                return false;

            var trees = Config.SeedSkillTrees ? GiveTrees(character, level, random) : 0;
            if (!RaiseLevel(character, level))
            {
                Interlocked.Increment(ref s_notRaised);
                Logger.Warn($"Bot {character.Name} could not be raised to level {level}, it stays at level {character.Level}");
                if (character.Level <= 1)
                    return trees > 0;
            }

            if (trees > 0)
                ArmForRole(character, random, true);

            var gear = 0;
            if (Config.SeedGear)
            {
                try
                {
                    gear = GiveGear(character, random);
                }
                catch (Exception e)
                {
                    ReportError(e, $"Could not give bot {character.Name} gear for level {character.Level}");
                }
            }

            // Last, the gear changes how much health there is to fill
            character.Hp = character.MaxHp;
            character.Mp = character.MaxMp;

            var where = "the race start";
            if (Config.SeedPlacement)
            {
                try
                {
                    position = FindPlace(character, random, out where);
                }
                catch (Exception e)
                {
                    position = null;
                    ReportError(e, $"Could not find a place for bot {character.Name} at level {character.Level}");
                }

                if (position != null)
                    Interlocked.Increment(ref s_placed);
                else
                    Interlocked.Increment(ref s_notPlaced);
            }

            Interlocked.Increment(ref s_prepared);
            Interlocked.Add(ref s_levelSum, character.Level);
            Logger.Info($"Bot {character.Name} starts at level {character.Level} as {character.Ability1}/{character.Ability2}/{character.Ability3} with {gear} new gear pieces, at {where}");
            return true;
        }
        catch (Exception e)
        {
            position = null;
            ReportError(e, $"Could not make bot {character.Name} a level {level} character");
            return false;
        }
    }

    /// <summary>
    /// Gives the character the second and third skill tree a player of that level has chosen, through the same
    /// call the client's choice ends up in. They come from a build that suits its first tree, or at random without <c>RoleBuilds</c>.
    /// </summary>
    private static int GiveTrees(Character character, int level, Random random)
    {
        var given = BotBuilds.Align(character, level);
        try
        {
            var wanted = TreeCount(level);
            for (var guard = 0; guard < 2; guard++)
            {
                var taken = character.Abilities.GetActiveAbilities();
                if (taken.Count == 0 || taken.Count >= wanted)
                    break;

                var tree = PickTree(s_trees, taken, random.Next());
                if (tree == null)
                    break;

                character.Abilities.Swap(AbilityType.None, tree.Value);
                if (character.Abilities.GetActiveAbilities().Count <= taken.Count)
                    break;

                given++;
                Interlocked.Increment(ref s_treesGiven);
            }
        }
        catch (Exception e)
        {
            ReportError(e, $"Could not give bot {character.Name} its skill trees");
        }

        return given;
    }

    /// <summary>
    /// Adds the experience that is missing for the level, to the character and to its skill trees, like the level command
    /// </summary>
    private static bool RaiseLevel(Character character, int level)
    {
        var experience = ExperienceManager.Instance;
        var target = (byte)Math.Clamp(level, 1, byte.MaxValue);
        var rate = AppConfiguration.Instance.World.ExpRate;

        // Normally one pass. Rounding of the server's experience rate can leave a point missing.
        for (var pass = 0; pass < 4; pass++)
        {
            var needed = experience.GetExpNeededToGivenLevel(character.Experience, target);
            foreach (var tree in character.Abilities.GetActiveAbilities())
                needed = Math.Max(needed, experience.GetExpNeededToGivenLevel(character.Abilities.Abilities[tree].Exp, target));

            if (needed <= 0)
                break;

            // AddExp multiplies what it is given by the server's experience rate
            var delta = rate > 0 ? Math.Ceiling(needed / rate) : needed;
            character.AddExp((int)Math.Clamp(delta, 1, int.MaxValue), true);
        }

        return character.Level >= target;
    }

    /// <summary>
    /// The skill tree whose starting weapons suit a tree. The game data has none for Witchcraft, Defense, Auramancy
    /// and Songcraft, as no player starts with one of them.
    /// </summary>
    public static AbilityType WeaponsOf(AbilityType tree)
    {
        return tree switch
        {
            AbilityType.Illusion or AbilityType.Will => AbilityType.Magic,
            AbilityType.Adamant => AbilityType.Fight,
            AbilityType.Romance => AbilityType.Vocation,
            _ => tree
        };
    }

    /// <summary>
    /// Gives a bot weapons for the hands and slots that have none, as good as its level allows.
    /// Upgrades only ever replace a weapon of the same kind, so an empty hand would stay empty for good.
    /// </summary>
    /// <param name="character">A character that is not in the world yet</param>
    /// <param name="random">Source of the random choices</param>
    /// <returns>True when the bot got at least one weapon</returns>
    public static bool Arm(Character character, Random random)
    {
        try
        {
            var equipment = character.Inventory?.Equipment;
            if (equipment == null)
                return false;

            var items = StartingWeapons(character);
            if (items == null)
                return false;

            var bareHanded = equipment.GetItemBySlot((int)EquipmentItemSlot.Mainhand) == null;
            var given = 0;
            foreach (var slot in s_weaponSlots)
            {
                var templateId = slot switch
                {
                    EquipmentItemSlot.Mainhand => items.Mainhand,
                    // What is in the main hand may need both hands
                    EquipmentItemSlot.Offhand => bareHanded ? items.Offhand : 0,
                    EquipmentItemSlot.Ranged => items.Ranged,
                    _ => items.Musical
                };
                if (templateId != 0 && equipment.GetItemBySlot((int)slot) == null
                    && Equip(character, equipment, null, new BotGearCandidate(templateId, slot, true, 0, 1, 0, 0)))
                    given++;
            }

            if (given == 0)
                return false;

            GiveGear(character, random, s_weaponSlots);
            Interlocked.Increment(ref s_armed);
            if (bareHanded)
                Logger.Info($"Bot {character.Name} had empty hands and got weapons for level {character.Level}");
            return true;
        }
        catch (Exception e)
        {
            ReportError(e, $"Could not arm bot {character.Name}");
            return false;
        }
    }

    /// <summary>
    /// The weapons a new character with the trees of a bot gets
    /// </summary>
    private static EquipItemsTemplate StartingWeapons(Character character)
    {
        var trees = BotBuilds.TreesOf(character);
        var role = Config.RoleBuilds ? BotPartyRules.PickRole(trees) : BotRole.Damage;

        // A sword and a shield for tanks, a staff for healers
        if (role != BotRole.Damage)
            return CharacterManager.Instance.GetStartingItems(role == BotRole.Tank ? AbilityType.Fight : AbilityType.Love);

        // The first of its trees that comes with weapons decides, a mage with Defense keeps to its staff
        return trees.Select(tree => CharacterManager.Instance.GetStartingItems(tree)).FirstOrDefault(start => start is { Mainhand: > 0 })
            ?? CharacterManager.Instance.GetStartingItems(WeaponsOf(character.Ability1));
    }

    /// <summary>
    /// Gives a bot other weapons when the ones it holds do not suit its role. A tank without a shield cannot use half of its skills.
    /// </summary>
    /// <param name="character">A character that is not in the world yet</param>
    /// <param name="random">Source of the random choices</param>
    /// <param name="newTrees">Its skill trees have just changed</param>
    /// <returns>True when it got other weapons</returns>
    public static bool ArmForRole(Character character, Random random, bool newTrees)
    {
        try
        {
            if (!Config.RoleBuilds || character.Inventory?.Equipment is not { } equipment || StartingWeapons(character) is not { Mainhand: > 0, Offhand: > 0 } items)
                return false;

            var isTank = BotPartyRules.PickRole(BotBuilds.TreesOf(character)) == BotRole.Tank;
            var offhandKind = KindOf(equipment.GetItemBySlot((int)EquipmentItemSlot.Offhand)?.Template);
            var wrongOffhand = offhandKind != KindOf(ItemManager.Instance.GetTemplate(items.Offhand));
            var wrongMainhand = KindOf(equipment.GetItemBySlot((int)EquipmentItemSlot.Mainhand)?.Template) != KindOf(ItemManager.Instance.GetTemplate(items.Mainhand));
            if (!(isTank && wrongOffhand) && !(newTrees && wrongMainhand))
                return false;

            // The main hand first, a weapon for both hands has to go before there is room for a shield
            var given = 0;
            foreach (var (slot, templateId) in new[] { (EquipmentItemSlot.Mainhand, items.Mainhand), (EquipmentItemSlot.Offhand, items.Offhand) })
            {
                var worn = equipment.GetItemBySlot((int)slot);
                var kind = KindOf(ItemManager.Instance.GetTemplate(templateId));
                if (KindOf(worn?.Template) == kind)
                    continue;

                var choice = Gear().TryGetValue((slot, true, kind), out var candidates)
                    ? PickGear(candidates, slot, true, kind, character.Level, 0, (byte)character.Gender, random.Next())
                    : null;
                if (Equip(character, equipment, worn, choice ?? new BotGearCandidate(templateId, slot, true, 0, 1, 0, 0)))
                    given++;
            }

            if (given == 0)
                return false;

            Interlocked.Increment(ref s_armed);
            Logger.Info($"Bot {character.Name} got weapons for its role at level {character.Level}");
            return true;
        }
        catch (Exception e)
        {
            ReportError(e, $"Could not give bot {character.Name} weapons for its role");
            return false;
        }
    }

    /// <summary>The kind of a weapon, shield or instrument, 0 for anything else</summary>
    private static uint KindOf(ItemTemplate template) => (template as WeaponTemplate)?.HoldableTemplate?.Id ?? 0;

    /// <summary>
    /// Gives a bot that wears the wrong type of armor for its main skill tree a set of the right one for its level.
    /// Everybody starts in cloth, and there is no plate for the lowest levels.
    /// </summary>
    /// <param name="character">A character that is not in the world yet</param>
    /// <param name="random">Source of the random choices</param>
    /// <returns>True when the bot got at least one piece</returns>
    public static bool Dress(Character character, Random random)
    {
        try
        {
            if (!Config.ArmorByClass || character.Inventory?.Equipment is not { } equipment || BotOutfitter.ChestArmorType(character) == BotOutfitter.WantedArmorType(character))
                return false;

            var type = BotOutfitter.WantedArmorType(character);
            var given = 0;
            foreach (var slot in s_armorSlots)
            {
                var worn = equipment.GetItemBySlot((int)slot);
                if (PickArmor(character, slot, type, worn, random.Next()) is { } choice && Equip(character, equipment, worn, choice))
                    given++;
            }

            if (given == 0)
                return false;

            Interlocked.Increment(ref s_dressed);
            Logger.Info($"Bot {character.Name} got {given} pieces of the armor for {character.Ability1} at level {character.Level}");
            return true;
        }
        catch (Exception e)
        {
            ReportError(e, $"Could not dress bot {character.Name}");
            return false;
        }
    }

    /// <summary>
    /// The best armor piece of a type for a slot at the character's level
    /// </summary>
    /// <returns>Null when the one it wears is better</returns>
    private static BotGearCandidate? PickArmor(Character character, EquipmentItemSlot slot, uint type, Item worn, int pick)
    {
        if (!Gear().TryGetValue((slot, false, type), out var candidates))
            return null;

        var wornLevel = worn?.Template?.Level ?? 0;
        if (worn?.Template is ArmorTemplate { WearableTemplate: not null } armor && armor.WearableTemplate.TypeId != type)
        {
            // Only the right type takes the place of another one
            if (type != BotOutfitter.WantedArmorType(character))
                return null;
            wornLevel = Math.Max(0, wornLevel - BotOutfitter.ArmorTypeWorth - 1);
        }

        return PickGear(candidates, slot, false, type, character.Level, wornLevel, (byte)character.Gender, pick);
    }

    /// <summary>
    /// Replaces what the character wears with gear of its level: the armor type that suits it and the kinds of weapon it holds
    /// </summary>
    private static int GiveGear(Character character, Random random, EquipmentItemSlot[] slots = null)
    {
        var equipment = character.Inventory?.Equipment;
        if (equipment == null)
            return 0;

        var gear = Gear();
        var given = 0;
        var wantedType = BotOutfitter.WantedArmorType(character);

        foreach (var slot in slots ?? s_gearSlots)
        {
            var worn = equipment.GetItemBySlot((int)slot);
            var pick = random.Next();
            BotGearCandidate? choice = null;
            if (worn?.Template is WeaponTemplate { HoldableTemplate: not null } weapon)
            {
                var kind = weapon.HoldableTemplate.Id;
                if (gear.TryGetValue((slot, true, kind), out var candidates))
                    choice = PickGear(candidates, slot, true, kind, character.Level, worn.Template.Level, (byte)character.Gender, pick);
            }
            else if (BotOutfitter.ArmorSlot(SlotTypeOf(slot)) == slot)
            {
                // All cloaks are cloth, and at the lowest levels there is nothing else either
                choice = PickArmor(character, slot, wantedType, worn, pick) ?? PickArmor(character, slot, BotOutfitter.Cloth, worn, pick);
            }

            if (choice == null)
                continue;

            if (Equip(character, equipment, worn, choice.Value))
            {
                given++;
                Interlocked.Increment(ref s_gearGiven);
            }
            else
            {
                Interlocked.Increment(ref s_gearRefused);
            }
        }

        return given;
    }

    /// <summary>
    /// The slot type armor for an armor slot has, 0 for the other slots
    /// </summary>
    private static uint SlotTypeOf(EquipmentItemSlot slot)
    {
        return slot switch
        {
            EquipmentItemSlot.Head => (uint)EquipmentItemSlotType.Head,
            EquipmentItemSlot.Chest => (uint)EquipmentItemSlotType.Chest,
            EquipmentItemSlot.Waist => (uint)EquipmentItemSlotType.Waist,
            EquipmentItemSlot.Legs => (uint)EquipmentItemSlotType.Legs,
            EquipmentItemSlot.Hands => (uint)EquipmentItemSlotType.Hands,
            EquipmentItemSlot.Feet => (uint)EquipmentItemSlotType.Feet,
            EquipmentItemSlot.Arms => (uint)EquipmentItemSlotType.Arms,
            EquipmentItemSlot.Back => (uint)EquipmentItemSlotType.Back,
            _ => 0
        };
    }

    /// <summary>
    /// Puts a new item in an equipment slot and destroys what was there, the way a new character gets its first clothes
    /// </summary>
    private static bool Equip(Character character, ItemContainer equipment, Item worn, BotGearCandidate choice)
    {
        var item = ItemManager.Instance.Create(choice.TemplateId, 1, Config.SeedGearGrade);
        if (item == null)
            return false;

        var slot = (int)choice.Slot;

        // Asked before the old piece goes, so a refusal does not leave the slot empty
        if (!equipment.CanAccept(item, slot) || (worn != null && !equipment.RemoveItem(ItemTaskType.Invalid, worn, true)))
        {
            ItemManager.Instance.ReleaseId(item.Id);
            return false;
        }

        item.SlotType = SlotType.Equipment;
        item.Slot = slot;
        if (equipment.AddOrMoveExistingItem(ItemTaskType.Invalid, item, slot))
            return true;

        ItemManager.Instance.ReleaseId(item.Id);
        Logger.Warn($"Bot {character.Name} could not put on item {choice.TemplateId} in slot {choice.Slot}, the slot is empty now");
        return false;
    }

    /// <summary>
    /// All ordinary armor and weapons of the item data, found once
    /// </summary>
    private static Dictionary<(EquipmentItemSlot Slot, bool IsWeapon, uint Kind), List<BotGearCandidate>> Gear()
    {
        var known = s_gear;
        if (known != null)
            return known;

        // No lock: two threads building it at once both get the same result, and the item data is not called under a lock
        var gear = new Dictionary<(EquipmentItemSlot Slot, bool IsWeapon, uint Kind), List<BotGearCandidate>>();
        var armors = 0;
        var weapons = 0;
        var highest = 0;
        foreach (var template in ItemManager.Instance.GetAllItems())
        {
            if (!IsSeedGear(template))
                continue;

            if (template is ArmorTemplate { WearableTemplate: not null } armor)
            {
                var slot = BotOutfitter.ArmorSlot(armor.WearableTemplate.SlotTypeId);
                if (slot == null)
                    continue;

                Add(gear, new BotGearCandidate(template.Id, slot.Value, false, armor.WearableTemplate.TypeId, template.Level, template.LevelRequirement, template.CharGender));
                armors++;
            }
            else if (template is WeaponTemplate { HoldableTemplate: not null } weapon)
            {
                foreach (var slot in EquipmentContainer.GetAllowedGearSlots((EquipmentItemSlotType)weapon.HoldableTemplate.SlotTypeId))
                    Add(gear, new BotGearCandidate(template.Id, slot, true, weapon.HoldableTemplate.Id, template.Level, template.LevelRequirement, template.CharGender));
                weapons++;
            }
            else
            {
                continue;
            }

            highest = Math.Max(highest, template.Level);
        }

        if (Interlocked.CompareExchange(ref s_gear, gear, null) == null)
        {
            s_gearKnown = armors + weapons;
            Logger.Info($"Bot gear for new bots: {armors} armor pieces and {weapons} weapons in {gear.Count} kinds, item levels up to {highest}");
        }

        return s_gear;
    }

    private static void Add(Dictionary<(EquipmentItemSlot Slot, bool IsWeapon, uint Kind), List<BotGearCandidate>> gear, BotGearCandidate candidate)
    {
        var key = (candidate.Slot, candidate.IsWeapon, candidate.Kind);
        if (!gear.TryGetValue(key, out var list))
            gear[key] = list = [];
        list.Add(candidate);
    }

    /// <summary>
    /// A place next to an NPC that has a quest for the character's level and is not hostile to it
    /// </summary>
    /// <returns>Null when there is none, the character then stays where its race starts</returns>
    private static WorldSpawnPosition FindPlace(Character character, Random random, out string where)
    {
        where = "the race start";

        // Asked for by id: GetWorld logs a fatal error for a world that does not exist
        var world = WorldManager.Instance.GetWorlds().FirstOrDefault(w => w.Id == WorldManager.DefaultInstanceId);
        if (world == null)
            return null;

        var level = (int)character.Level;
        var candidates = Candidates(character, world, level);
        var index = PickSpawn(candidates, level, Config.SeedPlaceLevelsBelow, random.Next());
        if (index < 0)
            return null;

        var chosen = candidates[index];
        if (chosen.Level < level - Math.Max(0, Config.SeedPlaceLevelsBelow))
            Interlocked.Increment(ref s_placedBelowLevel);

        var angle = random.NextSingle() * MathF.Tau;
        var distance = MinPlaceDistance + random.NextSingle() * Math.Max(0f, Config.SeedPlaceSpread - MinPlaceDistance);

        var position = character.Transform.CloneAsSpawnPosition();
        position.X = chosen.X + MathF.Cos(angle) * distance;
        position.Y = chosen.Y + MathF.Sin(angle) * distance;
        position.Z = chosen.Z;
        position.Yaw = angle + MathF.PI; // facing the NPC

        var zoneId = WorldManager.Instance.GetZoneId(world.Template, position.X, position.Y);
        if (zoneId != 0)
            position.ZoneId = zoneId;

        where = $"NPC {chosen.NpcId} with a level {chosen.Level} quest ({position.X:0}, {position.Y:0}, {position.Z:0})";
        return position;
    }

    /// <summary>
    /// Whether a character can stand next to an NPC of this kind without being attacked by it or its guards,
    /// the same test a bot uses before it travels to a quest giver
    /// </summary>
    private static bool IsFriendly(Character character, uint npcTemplateId)
    {
        var template = NpcManager.Instance.GetTemplate(npcTemplateId);
        if (template == null)
            return false;

        var faction = FactionManager.Instance.GetFaction(template.FactionId);
        return faction == null || character.Faction?.GetRelationState(faction) != RelationState.Hostile;
    }

    /// <summary>
    /// Counts an error and logs it, at most once a minute
    /// </summary>
    private static void ReportError(Exception e, string message)
    {
        Interlocked.Increment(ref s_errors);
        var now = DateTime.UtcNow.Ticks;
        var next = Interlocked.Read(ref s_nextErrorLog);
        if (now < next || Interlocked.CompareExchange(ref s_nextErrorLog, now + s_errorLogInterval.Ticks, next) != next)
            return;

        Logger.Warn(e, message);
    }
}
