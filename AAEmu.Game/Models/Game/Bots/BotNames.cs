using System.Text;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Makes up character names for bots: two or three syllables, letters only, first letter upper case
/// </summary>
public static class BotNames
{
    public const int MinLength = 4;
    public const int MaxLength = 12;

    private static readonly string[] s_starts =
    [
        "Al", "An", "Ar", "Bel", "Bran", "Cal", "Cor", "Dar", "Del", "El", "Er", "Fen", "Gal", "Har", "Il", "Jor",
        "Kal", "Kel", "Lor", "Lu", "Mar", "Mir", "Nar", "Nel", "Or", "Per", "Quin", "Ral", "Ren", "Sar", "Sel", "Tal",
        "Ther", "Ul", "Val", "Var", "Wen", "Xan", "Yor", "Zel"
    ];

    private static readonly string[] s_middles =
    [
        "a", "e", "i", "o", "u", "an", "ar", "el", "en", "ia", "il", "in", "or", "ra", "ri", "th", "va"
    ];

    private static readonly string[] s_ends =
    [
        "a", "ak", "an", "ar", "as", "dor", "el", "en", "eth", "ia", "ic", "iel", "in", "ion", "is", "lyn", "mir",
        "na", "nor", "on", "or", "ra", "ric", "rin", "th", "us", "wyn", "ya"
    ];

    /// <summary>
    /// Returns a new random name. It can repeat, so the caller checks it against the names in use.
    /// </summary>
    public static string Generate(Random random)
    {
        while (true)
        {
            var name = new StringBuilder(s_starts[random.Next(s_starts.Length)]);
            if (random.Next(3) == 0)
                name.Append(s_middles[random.Next(s_middles.Length)]);
            name.Append(s_ends[random.Next(s_ends.Length)]);

            if (name.Length is >= MinLength and <= MaxLength)
                return name.ToString();
        }
    }
}
