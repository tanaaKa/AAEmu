using System.Text;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What kind of thing a player's question is most likely about
/// </summary>
public enum BotQuestionHint
{
    /// <summary>A place question such as "where is X": an NPC first, then a quest, then an item</summary>
    Any,
    Item,
    Quest
}

/// <summary>
/// Names of one kind of thing (NPCs, items or quests) to the ids that carry the name, searchable the way
/// a player would type them: without capitals or punctuation, in the plural, or only in part.
/// </summary>
public class BotNameIndex
{
    /// <summary>A shorter subject than this is only matched as a whole name, "ore" would otherwise match half the items</summary>
    private const int MinPartialLength = 4;

    private readonly Dictionary<string, (string Display, List<uint> Ids)> _byName = new(StringComparer.Ordinal);

    public int Count => _byName.Count;

    public void Add(string name, uint id)
    {
        var key = BotKnowledgeRules.Normalize(name);
        if (key.Length == 0)
            return;

        if (!_byName.TryGetValue(key, out var entry))
            _byName[key] = entry = (name.Trim(), []);
        entry.Ids.Add(id);
    }

    /// <summary>
    /// Finds what a player meant by a name
    /// </summary>
    /// <param name="subject">The name as the player typed it</param>
    /// <param name="display">The name as the game spells it</param>
    /// <param name="ids">Everything that carries the name</param>
    public bool TryFind(string subject, out string display, out IReadOnlyList<uint> ids)
    {
        // As typed first, some names start with "The" or end in "Start". Then without the small words around it.
        var typed = BotKnowledgeRules.Normalize(subject);
        if (TryFindKey(typed, out display, out ids))
            return true;

        var stripped = BotKnowledgeRules.StripSmallWords(typed);
        return stripped != typed && TryFindKey(stripped, out display, out ids);
    }

    private bool TryFindKey(string key, out string display, out IReadOnlyList<uint> ids)
    {
        display = null;
        ids = null;

        if (key.Length == 0)
            return false;

        if (!_byName.TryGetValue(key, out var entry) && !(key.EndsWith('s') && _byName.TryGetValue(key[..^1], out entry)))
        {
            if (key.Length < MinPartialLength)
                return false;

            // Part of a name: whole words only, and the shortest name that holds them is the closest one
            string best = null;
            foreach (var name in _byName.Keys)
            {
                if ((best == null || name.Length < best.Length || (name.Length == best.Length && string.CompareOrdinal(name, best) < 0))
                    && ContainsWords(name, key))
                    best = name;
            }

            if (best == null)
                return false;
            entry = _byName[best];
        }

        display = entry.Display;
        ids = entry.Ids;
        return true;
    }

    private static bool ContainsWords(string name, string words)
    {
        var at = name.IndexOf(words, StringComparison.Ordinal);
        while (at >= 0)
        {
            var end = at + words.Length;
            var startsWord = at == 0 || name[at - 1] == ' ';
            // "wolf" also finds "wolves"-free plurals such as "wolfs", and "boar" finds "boars"
            var endsWord = end == name.Length || name[end] == ' ' || (name[end] == 's' && (end + 1 == name.Length || name[end + 1] == ' '));
            if (startsWord && endsWord)
                return true;

            at = name.IndexOf(words, at + 1, StringComparison.Ordinal);
        }

        return false;
    }
}

/// <summary>
/// The rules for answering a player's question from the game data: recognising the question, and putting
/// a place into words. No game state is used here, see <see cref="BotKnowledge"/> for that.
/// </summary>
public static class BotKnowledgeRules
{
    private static readonly (string Phrase, BotQuestionHint Hint)[] s_openers =
    [
        // Longer phrases first, "where do i get the quest" must not be read as "where do i get"
        ("where do i hand in", BotQuestionHint.Quest),
        ("where do i turn in", BotQuestionHint.Quest),
        ("where to hand in", BotQuestionHint.Quest),
        ("where to turn in", BotQuestionHint.Quest),
        ("where do i start", BotQuestionHint.Quest),
        ("where does the quest", BotQuestionHint.Quest),
        ("who gives the quest", BotQuestionHint.Quest),
        ("who gives", BotQuestionHint.Quest),
        ("who has the quest", BotQuestionHint.Quest),
        ("where do i get the quest", BotQuestionHint.Quest),
        ("where is the quest", BotQuestionHint.Quest),
        ("what mob drops", BotQuestionHint.Item),
        ("what mobs drop", BotQuestionHint.Item),
        ("which mob drops", BotQuestionHint.Item),
        ("which mobs drop", BotQuestionHint.Item),
        ("what drops", BotQuestionHint.Item),
        ("who drops", BotQuestionHint.Item),
        ("where can i farm", BotQuestionHint.Item),
        ("where do i farm", BotQuestionHint.Item),
        ("where to farm", BotQuestionHint.Item),
        ("where can i get", BotQuestionHint.Item),
        ("where do i get", BotQuestionHint.Item),
        ("where do you get", BotQuestionHint.Item),
        ("where to get", BotQuestionHint.Item),
        ("how do i get", BotQuestionHint.Item),
        ("where can i find", BotQuestionHint.Any),
        ("where do i find", BotQuestionHint.Any),
        ("where do you find", BotQuestionHint.Any),
        ("where to find", BotQuestionHint.Any),
        ("where would i find", BotQuestionHint.Any),
        ("where are", BotQuestionHint.Any),
        ("where is", BotQuestionHint.Any),
        ("wheres", BotQuestionHint.Any),
        ("where s", BotQuestionHint.Any),
        ("anyone seen", BotQuestionHint.Any),
        ("looking for", BotQuestionHint.Any),
        ("where does", BotQuestionHint.Item)
    ];

    private static readonly string[] s_leadingWords = ["the", "a", "an", "some", "any", "more", "my", "that", "those", "these", "all"];
    private static readonly string[] s_trailingWords =
        ["at", "located", "from", "drop", "drops", "is", "are", "please", "pls", "plz", "anyone", "guys", "now", "again", "start", "starts", "here", "come", "to"];

    private static readonly string[] s_directions = ["east", "north-east", "north", "north-west", "west", "south-west", "south", "south-east"];

    /// <summary>
    /// Lowercase letters and digits with single spaces, so "Wolf's  Den!" and "wolfs den" are the same name
    /// </summary>
    public static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";

        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
                result.Append(char.ToLowerInvariant(c));
            else if (c != '\'' && c != '’' && result.Length > 0 && result[^1] != ' ')
                result.Append(' ');
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// Recognises a question the game data can answer, such as "where is X", "what drops X" or "who gives X"
    /// </summary>
    /// <param name="message">The chat line</param>
    /// <param name="hint">What X most likely is</param>
    /// <param name="subject">X, cleaned of small words</param>
    public static bool TryParse(string message, out BotQuestionHint hint, out string subject)
    {
        hint = BotQuestionHint.Any;
        subject = null;

        var text = Normalize(message);
        if (text.Length == 0)
            return false;

        foreach (var (phrase, phraseHint) in s_openers)
        {
            var at = FindPhrase(text, phrase);
            if (at < 0)
                continue;

            var words = text[(at + phrase.Length)..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            var aboutQuest = words.Remove("quest");
            var rest = string.Join(' ', words);
            if (StripSmallWords(rest).Length == 0)
                return false;

            // Small words stay in for now: "A Fresh Start" is a quest name, the name search drops them when needed
            hint = aboutQuest ? BotQuestionHint.Quest : phraseHint;
            subject = rest;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Takes the words off both ends of a normalized name that are part of the sentence, not of the name:
    /// "the blacksmith at" becomes "blacksmith"
    /// </summary>
    public static string StripSmallWords(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 0 && s_leadingWords.Contains(words[0]))
            words.RemoveAt(0);
        while (words.Count > 0 && s_trailingWords.Contains(words[^1]))
            words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }

    private static int FindPhrase(string text, string phrase)
    {
        var at = text.IndexOf(phrase, StringComparison.Ordinal);
        while (at >= 0)
        {
            var end = at + phrase.Length;
            if ((at == 0 || text[at - 1] == ' ') && end < text.Length && text[end] == ' ')
                return at;
            at = text.IndexOf(phrase, at + 1, StringComparison.Ordinal);
        }

        return -1;
    }

    /// <summary>
    /// The compass direction from one place to another. East is +X and north is +Y in this world.
    /// </summary>
    public static string Direction(JVector from, JVector to)
    {
        var angle = MathF.Atan2(to.Y - from.Y, to.X - from.X);
        var sector = (int)MathF.Round(angle / (MathF.PI / 4f));
        return s_directions[(sector % 8 + 8) % 8];
    }

    /// <summary>
    /// Says where a place is, seen from the player who asked
    /// </summary>
    /// <param name="zoneName">Name of the zone the place is in, empty when it is the player's own zone or has no name</param>
    public static string DescribePlace(JVector from, JVector to, string zoneName)
    {
        var distance = MathF.Sqrt(MathF.Pow(to.X - from.X, 2) + MathF.Pow(to.Y - from.Y, 2));
        if (distance < 30f)
            return "right next to you";

        var howFar = distance < 1000f
            ? $"about {MathF.Round(distance / 10f) * 10f:0} m"
            : $"about {distance / 1000f:0.#} km";
        var place = $"{howFar} {Direction(from, to)} of you";
        return string.IsNullOrWhiteSpace(zoneName) ? place : $"in {zoneName}, {place}";
    }

    /// <summary>
    /// "A", "A and B" or "A, B and C"
    /// </summary>
    public static string JoinNames(IReadOnlyList<string> names)
    {
        return names.Count switch
        {
            0 => "",
            1 => names[0],
            _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1]
        };
    }
}
