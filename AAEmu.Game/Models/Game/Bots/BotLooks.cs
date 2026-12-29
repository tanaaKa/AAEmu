using AAEmu.Commons.Network;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Units;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What a bot looks like: race, gender, the body part items (face, hair, ...) and the face and color settings
/// </summary>
public sealed record BotLook(Race Race, Gender Gender, uint[] BodyItems, UnitCustomModelParams ModelParams);

/// <summary>
/// Faces for bots. A client builds a face in the character creation screen, which the server has no data for.
/// The game's own NPCs do carry complete faces of the playable races, so bots borrow theirs.
/// </summary>
public static class BotLooks
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Number of body part items a character has: face, hair, glasses, reserved, tail, body, beard</summary>
    public const int BodyItemCount = 7;

    /// <summary>The races a player can pick in this game version. The two sides take turns, so that a few bots already cover both.</summary>
    private static readonly Race[] s_candidateRaces = [Race.Nuian, Race.Hariharan, Race.Elf, Race.Ferre];

    private static readonly object s_buildLock = new();
    private static volatile Dictionary<(Race, Gender), List<BotLook>> s_looks;
    private static volatile Dictionary<(Race, Gender), (uint Shirt, uint Pants, uint Shoes)> s_clothes;
    private static volatile Race[] s_playableRaces;

    /// <summary>
    /// Which of the borrowed body parts a bot takes: face, hair and beard. The body itself, tails and glasses stay
    /// the race's own, an NPC's body is not always one a player's clothes show on.
    /// </summary>
    private static readonly bool[] s_borrowedParts = [true, true, false, false, false, false, true];

    /// <summary>
    /// The races bots can be created as: playable, set up on this server, and with at least one face to borrow
    /// </summary>
    public static IReadOnlyList<Race> PlayableRaces
    {
        get
        {
            EnsureBuilt();
            return s_playableRaces;
        }
    }

    /// <summary>Number of different looks found, for the status line</summary>
    public static int Count => s_looks?.Values.Sum(list => list.Count) ?? 0;

    /// <summary>
    /// A random look for a race
    /// </summary>
    /// <param name="race">Race to look like</param>
    /// <param name="gender">Gender, or null for either</param>
    /// <param name="random">Source of randomness</param>
    /// <returns>Null when the game data has no usable face for that race and gender</returns>
    public static BotLook Pick(Race race, Gender? gender, Random random)
    {
        EnsureBuilt();

        var first = gender ?? (random.Next(2) == 0 ? Gender.Male : Gender.Female);
        var second = first == Gender.Male ? Gender.Female : Gender.Male;
        Gender[] order = gender.HasValue ? [first] : [first, second];

        foreach (var candidate in order)
        {
            if (!s_looks.TryGetValue((race, candidate), out var looks) || looks.Count == 0)
                continue;

            var look = looks[random.Next(looks.Count)];

            // Every bot gets its own copy, a character changes its model settings when it is loaded
            return look with { BodyItems = (uint[])look.BodyItems.Clone(), ModelParams = Clone(look.ModelParams) };
        }

        return null;
    }

    /// <summary>
    /// A shirt, trousers and shoes that an NPC of the race wears, for a bot that would otherwise have none
    /// </summary>
    /// <returns>False when no NPC of that race and gender wears all three</returns>
    public static bool TryGetClothes(Race race, Gender gender, out uint shirt, out uint pants, out uint shoes)
    {
        EnsureBuilt();
        var found = s_clothes.TryGetValue((race, gender), out var clothes);
        (shirt, pants, shoes) = clothes;
        return found;
    }

    /// <summary>
    /// The look of an existing character, to make a bot that is its twin
    /// </summary>
    public static BotLook Of(Character source)
    {
        // Body part items sit in the equipment slots from Face on
        const int firstBodyItemSlot = 19;
        var bodyItems = new uint[BodyItemCount];
        for (var i = 0; i < BodyItemCount; i++)
            bodyItems[i] = source.Inventory.Equipment.GetItemBySlot(firstBodyItemSlot + i)?.TemplateId ?? 0;

        return new BotLook(source.Race, source.Gender, bodyItems, Clone(source.ModelParams));
    }

    private static UnitCustomModelParams Clone(UnitCustomModelParams source)
    {
        var clone = new UnitCustomModelParams();
        clone.Read(new PacketStream(source.Write(new PacketStream()).GetBytes()));
        return clone;
    }

    private static void EnsureBuilt()
    {
        if (s_playableRaces != null)
            return;

        lock (s_buildLock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_playableRaces != null)
                return;
#pragma warning restore CA1508

            var looks = new Dictionary<(Race, Gender), List<BotLook>>();
            var clothes = new Dictionary<(Race, Gender), (uint, uint, uint)>();
            foreach (var template in NpcManager.Instance.GetAllTemplates().Values)
            {
                var race = (Race)template.Race;
                var gender = (Gender)template.Gender;
                if (Array.IndexOf(s_candidateRaces, race) < 0 || gender is not (Gender.Male or Gender.Female))
                    continue;

                var worn = template.Items;
                if (worn != null && worn.Shirt != 0 && worn.Pants != 0 && worn.Shoes != 0)
                    clothes.TryAdd((race, gender), (worn.Shirt, worn.Pants, worn.Shoes));

                // Only NPCs with a full face of their own. The first body part is the face.
                if (template.ModelParams?.Face == null || template.BodyItems == null || template.BodyItems.Length < BodyItemCount
                    || template.BodyItems[0].ItemId == 0)
                    continue;

                try
                {
                    var bodyItems = new uint[BodyItemCount];
                    for (var i = 0; i < BodyItemCount; i++)
                    {
                        // Parts marked for NPCs only are left out, the race's default takes their place
                        var (itemId, npcOnly) = template.BodyItems[i];
                        bodyItems[i] = npcOnly || !s_borrowedParts[i] ? 0 : itemId;
                    }

                    if (!looks.TryGetValue((race, gender), out var list))
                        looks[(race, gender)] = list = [];
                    list.Add(new BotLook(race, gender, bodyItems, Clone(template.ModelParams)));
                }
                catch (Exception e)
                {
                    Logger.Debug(e, $"NPC template {template.Id} has a face the bots cannot copy");
                }
            }

            var playable = new List<Race>();
            foreach (var race in s_candidateRaces)
            {
                if (!looks.Keys.Any(key => key.Item1 == race))
                    continue;

                try
                {
                    // Throws for a race this server has no character template for
                    if (CharacterManager.Instance.GetTemplate(race, Gender.Male) != null)
                        playable.Add(race);
                }
                catch (KeyNotFoundException)
                {
                }
            }

            s_looks = looks;
            s_clothes = clothes;
            s_playableRaces = [.. playable];
            Logger.Info($"Bot looks: {looks.Values.Sum(list => list.Count)} faces borrowed from NPCs, "
                        + string.Join(", ", looks.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key.Item1} {pair.Key.Item2}: {pair.Value.Count}")));
        }
    }
}
