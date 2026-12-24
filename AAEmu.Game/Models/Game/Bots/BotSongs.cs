using System.Buffers.Binary;

using AAEmu.Game.Models.Game.Items;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>A tune a bot can play</summary>
/// <param name="Title">What it is called in chat</param>
/// <param name="Score">Its notes, written the way players write their sheet music (MML)</param>
public sealed record BotSong(string Title, string Score);

/// <summary>
/// The tunes bots play in town. The client plays MIDI data with its own instruments, the client of a player who makes
/// music turns the notes into it. Bots have no client, so that is done here.
/// </summary>
public static class BotSongs
{
    /// <summary>Length of a quarter note in the MIDI data</summary>
    private const int Quarter = 480;

    private const int Whole = Quarter * 4;
    private const int LowestNote = 12;
    private const int HighestNote = 108;
    private const int MaxVoices = 3;

    /// <summary>Longer songs are cut off, in quarter notes</summary>
    private const int MaxQuarters = 600;

    /// <summary>More does not fit in one packet, in bytes</summary>
    private const int MaxSize = 60_000;

    /// <summary>Old tunes that belong to nobody</summary>
    public static IReadOnlyList<BotSong> Songs { get; } =
    [
        new("Ode to Joy", "t112 l4 o4 eefg gfed ccde e.d8d2 eefg gfed ccde d.c8c2 ddec de8f8ec de8f8ed cd<g2> eefg gfed ccde d.c8c2"),
        new("Greensleeves", "t150 l4 o4 a >c2d e.f8e d2<b g.a8b >c2<a a.g+8a b2g+ e2a >c2d e.f8e d2<b g.a8b >c.<b8a g+.f+8g+ a2.a2. "
                            + ">g2.g.f+8e d2<b g.a8b >c2<a a.g+8a b2g+e2. >g2.g.f+8e d2<b g.a8b >c.<b8a g+.f+8g+ a2.a2."),
        new("Twinkle, Twinkle, Little Star", "t110 l4 o4 ccgg aag2 ffee ddc2 ggff eed2 ggff eed2 ccgg aag2 ffee ddc2"),
        new("Frere Jacques", "t120 l4 o4 cdec cdec efg2 efg2 g8a8g8f8ec g8a8g8f8ec c<g>c2 c<g>c2"),
        new("Korobeiniki", "t144 l4 o5 e<b8>c8dc8<b8 aa8>c8ed8c8 <b.>c8de c<aa2 r8>d8.r16f8ag8f8 e.c8ed8c8 <bb8>c8de c<aa2 "
                           + "o5 e2c2 d2<b2 >c2<a2 g+2b2 >e2c2 d2<b2 >cea2 g+1"),
        new("Fur Elise", "t70 l16 o5 ed+ ed+e<b>dc <a8rcea b8reg+b >c8r<e>ed+ ed+e<b>dc <a8rcea b8re>c<b a8rb>cd "
                         + "e8.<g>fe d8.<f>ed c8.<e>dc <b8re>er re>er r<d+ err d+ed+ ed+e<b>dc <a8rcea b8reg+b >c8r<e>ed+ ed+e<b>dc "
                         + "<a8rcea b8re>c<b a4"),
        new("Canon in D", "t104 l4 o5 f+2e2 d2c+2 <b2a2 b2>c+2 d2c+2 <b2a2 g2f+2 g2e2 df+ag f+df+e d<b>da gbag f+de>c+ df+a<a bgaf+ d>dd.c+8 d1,"
                          + "l2 o3 dabf+ gdga dabf+ gdga dabf+ gdga dabf+ gdga d1"),
        new("Auld Lang Syne", "t100 l4 o4 c f.f8fa g.f8ga f.f8a>c d2.d c.<a8af g.f8ga f.d8dc f2.>d c.<a8af g.f8g>d c.<a8a>c d2.d "
                              + "c.<a8af g.f8ga f.d8dc f2."),
        new("Jingle Bells", "t180 l4 o5 eee2 eee2 egc.d8 e1 fff.f8 feee8e8 edde d2g2 eee2 eee2 egc.d8 e1 fff.f8 feee8e8 ggfd c1")
    ];

    /// <summary>
    /// Picks a tune
    /// </summary>
    /// <param name="own">Songs from the settings, titles and notes. With any of them the old tunes are left out.</param>
    /// <param name="random">Where the choice comes from</param>
    public static BotSong Pick(IReadOnlyDictionary<string, string> own, Random random)
    {
        if (own is not { Count: > 0 })
            return Songs[random.Next(Songs.Count)];

        var (title, score) = own.ElementAt(random.Next(own.Count));
        return new BotSong(title, score);
    }

    /// <summary>
    /// How an instrument sounds
    /// </summary>
    /// <returns>Its number in the General MIDI list and how many octaves above the notes it is played</returns>
    public static (int Program, int Octaves) SoundOf(ItemCategory instrument)
    {
        return instrument == ItemCategory.Flute ? (73, 1) : (24, 0);
    }

    /// <summary>
    /// Turns sheet music into the data of a MIDI file, which is what clients send each other
    /// </summary>
    /// <param name="score">The notes in MML, voices are separated by commas</param>
    /// <param name="program">The instrument, a number of the General MIDI list</param>
    /// <param name="octaves">How many octaves higher than written it is played</param>
    /// <returns>Null when there is no note in it or far too many</returns>
    public static byte[] ToMidi(string score, int program, int octaves = 0)
    {
        var text = (score ?? "").Trim();
        if (text.StartsWith("MML@", StringComparison.OrdinalIgnoreCase))
            text = text[4..];

        var tracks = new List<byte[]>();
        foreach (var voice in text.TrimEnd(';').Split(',').Take(MaxVoices))
        {
            if (Track(voice, tracks.Count, program, octaves) is { } track)
                tracks.Add(track);
        }

        if (tracks.Count == 0)
            return null;

        var file = new List<byte>();
        file.AddRange("MThd"u8);
        AddNumber(file, 6, 4);
        AddNumber(file, tracks.Count == 1 ? 0 : 1, 2);
        AddNumber(file, tracks.Count, 2);
        AddNumber(file, Quarter, 2);
        foreach (var track in tracks)
        {
            file.AddRange("MTrk"u8);
            AddNumber(file, track.Length, 4);
            file.AddRange(track);
        }

        // The data of real clients ends with a zero
        file.Add(0);
        return file.Count > MaxSize ? null : [.. file];
    }

    /// <summary>
    /// How long a song takes, in seconds
    /// </summary>
    public static float Seconds(string score)
    {
        var longest = 0f;
        foreach (var voice in (score ?? "").Split(',').Take(MaxVoices))
        {
            var (seconds, tempo) = (0f, 120);
            foreach (var step in Read(voice))
            {
                tempo = step.Tempo ?? tempo;
                seconds += step.Length * 60f / (tempo * Quarter);
            }

            longest = MathF.Max(longest, seconds);
        }

        return longest;
    }

    /// <summary>One note, one rest or a change of the tempo</summary>
    /// <param name="Note">Number of the note, null for a rest</param>
    /// <param name="Length">Length of the note</param>
    /// <param name="Volume">0 to 127</param>
    /// <param name="Tempo">Quarter notes in a minute from here on, null when it stays the same</param>
    internal readonly record struct Step(int? Note, int Length, int Volume, int? Tempo);

    /// <summary>
    /// Reads the notes of one voice. Anything that is not known is skipped.
    /// </summary>
    internal static List<Step> Read(string voice)
    {
        var steps = new List<Step>();
        var (octave, length, volume, total, isTied) = (4, Quarter, 96, 0, false);
        var at = 0;
        while (at < voice.Length && total < MaxQuarters * Quarter)
        {
            var letter = char.ToLowerInvariant(voice[at++]);
            switch (letter)
            {
                case 't':
                    steps.Add(new Step(null, 0, 0, Math.Clamp(Number(120), 32, 255)));
                    break;
                case 'o':
                    octave = Math.Clamp(Number(4), 1, 8);
                    break;
                case '<':
                    octave = Math.Max(1, octave - 1);
                    break;
                case '>':
                    octave = Math.Min(8, octave + 1);
                    break;
                case 'v':
                    volume = Math.Clamp(Number(12), 0, 15) * 127 / 15;
                    break;
                case 'l':
                    length = Length(Quarter);
                    break;
                case '&':
                    isTied = true;
                    break;
                case 'r':
                    Add(null, Length(length));
                    break;
                case >= 'a' and <= 'g':
                    var note = 12 * (octave + 1) + "c d ef g a b".IndexOf(letter);
                    while (at < voice.Length && voice[at] is '+' or '#' or '-')
                        note += voice[at++] == '-' ? -1 : 1;
                    Add(note, Length(length));
                    break;
            }
        }

        return steps;

        void Add(int? note, int ticks)
        {
            total += ticks;
            if (isTied && note != null && steps.Count > 0 && steps[^1].Note == note)
                steps[^1] = steps[^1] with { Length = steps[^1].Length + ticks };
            else
                steps.Add(new Step(note, ticks, volume, null));
            isTied = false;
        }

        int Number(int otherwise)
        {
            var (number, digits) = (0, 0);
            for (; at < voice.Length && char.IsAsciiDigit(voice[at]) && digits < 4; at++, digits++)
                number = number * 10 + voice[at] - '0';
            return digits == 0 ? otherwise : number;
        }

        int Length(int otherwise)
        {
            var part = Number(0);
            var ticks = part == 0 ? otherwise : Whole / Math.Clamp(part, 1, 64);
            var dot = ticks / 2;
            for (; at < voice.Length && voice[at] == '.'; at++, dot /= 2)
                ticks += dot;
            return ticks;
        }
    }

    private static byte[] Track(string voice, int channel, int program, int octaves)
    {
        var steps = Read(voice);
        if (steps.All(step => step.Note == null))
            return null;

        var track = new List<byte>();
        AddLength(track, 0);
        track.Add((byte)(0xC0 | channel));
        track.Add((byte)Math.Clamp(program, 0, 127));

        var pause = 0;
        foreach (var step in steps)
        {
            if (step.Tempo is { } tempo)
            {
                AddLength(track, pause);
                track.AddRange([0xFF, 0x51, 0x03]);
                AddNumber(track, 60_000_000 / tempo, 3);
                pause = 0;
                continue;
            }

            if (step.Note is not { } note)
            {
                pause += step.Length;
                continue;
            }

            // A short gap keeps two equal notes apart
            var key = (byte)Math.Clamp(note + 12 * octaves, LowestNote, HighestNote);
            var sounds = Math.Max(1, step.Length * 9 / 10);
            AddLength(track, pause);
            track.AddRange([(byte)(0x90 | channel), key, (byte)step.Volume]);
            AddLength(track, sounds);
            track.AddRange([(byte)(0x80 | channel), key, 0]);
            pause = step.Length - sounds;
        }

        AddLength(track, pause);
        track.AddRange([0xFF, 0x2F, 0x00]);
        return [.. track];
    }

    private static void AddNumber(List<byte> data, int number, int bytes)
    {
        Span<byte> all = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(all, number);
        data.AddRange(all[(4 - bytes)..]);
    }

    /// <summary>
    /// Writes a time in the way of MIDI, seven bits to a byte with the highest first
    /// </summary>
    private static void AddLength(List<byte> data, int ticks)
    {
        for (var shift = 21; shift > 0; shift -= 7)
        {
            if (ticks >> shift > 0)
                data.Add((byte)(0x80 | (ticks >> shift) & 0x7F));
        }

        data.Add((byte)(ticks & 0x7F));
    }
}
