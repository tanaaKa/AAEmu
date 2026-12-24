using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.Items;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotSongsTests
{
    private const int Quarter = 480;

    private static readonly int?[] s_scale = [60, 62, 64, 65, 67, 69, 71, 72];
    private static readonly int?[] s_sharpAndFlat = [61, 63, 58];
    private static readonly int[] s_lengths = [Quarter, Quarter * 2, Quarter / 2, Quarter * 3 / 2, Quarter * 7 / 4];

    private static int?[] Notes(string voice) => BotSongs.Read(voice).Where(step => step.Tempo == null).Select(step => step.Note).ToArray();

    [Test]
    public async Task Read_AScale_GivesTheNumbersOfItsNotes()
    {
        await Assert.That(Notes("o4 cdefgab>c")).IsEquivalentTo(s_scale);
        await Assert.That(Notes("C D E F G A B > C")).IsEquivalentTo(s_scale);
    }

    [Test]
    public async Task Read_SharpsAndFlats_MoveANoteByOne()
    {
        await Assert.That(Notes("o4 c+ e- <b-")).IsEquivalentTo(s_sharpAndFlat);
    }

    [Test]
    public async Task Read_LengthsAndDots_AddUp()
    {
        var steps = BotSongs.Read("l4 c c2 c8 c. c..");

        await Assert.That(steps.Select(step => step.Length).ToArray()).IsEquivalentTo(s_lengths);
    }

    [Test]
    public async Task Read_ATie_MakesOneLongNote()
    {
        var steps = BotSongs.Read("l4 c&c d&e");

        await Assert.That(steps.Count).IsEqualTo(3);
        await Assert.That(steps[0].Length).IsEqualTo(Quarter * 2);
    }

    [Test]
    public async Task Read_TempoAndVolume_StayInTheirLimits()
    {
        var steps = BotSongs.Read("t999 v99 c t1 c");

        await Assert.That(steps[0].Tempo).IsEqualTo(255);
        await Assert.That(steps[1].Volume).IsEqualTo(127);
        await Assert.That(steps[2].Tempo).IsEqualTo(32);
    }

    [Test]
    public async Task Read_ThingsNobodyKnows_AreSkipped()
    {
        await Assert.That(Notes("c ! x 7 ( ) c").Length).IsEqualTo(2);
        await Assert.That(Notes("").Length).IsEqualTo(0);
    }

    [Test]
    public async Task Seconds_TempoChangesOnTheWay_IsTheLengthOfTheLongestVoice()
    {
        await Assert.That(BotSongs.Seconds("t60 l4 cccc")).IsEqualTo(4f).Within(0.01f);
        await Assert.That(BotSongs.Seconds("t60 cc t120 cc")).IsEqualTo(3f).Within(0.01f);
        await Assert.That(BotSongs.Seconds("t60 c, t60 cccccc")).IsEqualTo(6f).Within(0.01f);
        await Assert.That(BotSongs.Seconds(null)).IsEqualTo(0f);
    }

    [Test]
    public async Task ToMidi_OneNote_IsAFileWithOneTrack()
    {
        var data = BotSongs.ToMidi("t120 l4 c", 24);

        byte[] expected =
        [
            (byte)'M', (byte)'T', (byte)'h', (byte)'d', 0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0,
            (byte)'M', (byte)'T', (byte)'r', (byte)'k', 0, 0, 0, 23,
            0, 0xC0, 24, // instrument
            0, 0xFF, 0x51, 3, 0x07, 0xA1, 0x20, // 500,000 microseconds for a quarter note
            0, 0x90, 60, 96,
            0x83, 0x30, 0x80, 60, 0, // 432 of 480 ticks later
            48, 0xFF, 0x2F, 0,
            0
        ];
        await Assert.That(data).IsEquivalentTo(expected);
    }

    [Test]
    public async Task ToMidi_SeveralVoices_HaveATrackEach()
    {
        var data = BotSongs.ToMidi("MML@c,e,g,b;", 24);

        // Format 1 with three tracks, more voices are left out
        await Assert.That((int)data[9]).IsEqualTo(1);
        await Assert.That((int)data[11]).IsEqualTo(3);
    }

    [Test]
    public async Task ToMidi_NothingToPlay_IsNull()
    {
        await Assert.That(BotSongs.ToMidi("t120 l4 r r", 24)).IsNull();
        await Assert.That(BotSongs.ToMidi("", 24)).IsNull();
        await Assert.That(BotSongs.ToMidi(null, 24)).IsNull();
    }

    [Test]
    public async Task ToMidi_MoreNotesThanFitInAPacket_IsNull()
    {
        var voice = "l64 " + new string('c', 9000);

        await Assert.That(BotSongs.ToMidi($"{voice},{voice}", 24)).IsNull();
    }

    [Test]
    public async Task Songs_AllOfThem_AreShortTunesWithVoicesOfTheSameLength()
    {
        foreach (var song in BotSongs.Songs)
        {
            await Assert.That(BotSongs.ToMidi(song.Score, 24)).IsNotNull();
            await Assert.That(BotSongs.Seconds(song.Score)).IsBetween(10f, 60f);

            var voices = song.Score.Split(',').Select(voice => BotSongs.Read(voice).Sum(step => step.Length)).ToArray();
            await Assert.That(voices.Distinct().Count()).IsEqualTo(1);
        }
    }

    [Test]
    public async Task Pick_SongsInTheSettings_TakeThePlaceOfTheOldTunes()
    {
        var own = new Dictionary<string, string> { ["Mine"] = "cde" };

        await Assert.That(BotSongs.Pick(own, new Random(1))).IsEqualTo(new BotSong("Mine", "cde"));
        await Assert.That(BotSongs.Songs.Contains(BotSongs.Pick(new Dictionary<string, string>(), new Random(1)))).IsTrue();
        await Assert.That(BotSongs.Songs.Contains(BotSongs.Pick(null, new Random(1)))).IsTrue();
    }

    [Test]
    public async Task SoundOf_AFlute_IsHigherThanALute()
    {
        await Assert.That(BotSongs.SoundOf(ItemCategory.Lute)).IsEqualTo((24, 0));
        await Assert.That(BotSongs.SoundOf(ItemCategory.Flute)).IsEqualTo((73, 1));
    }

    [Test]
    public async Task IsForAnyone_BedsAndTheSeatsOfJurors_AreNot()
    {
        await Assert.That(BotChair.IsForAnyone(4429, BondKind.BondChairSingle)).IsTrue();
        await Assert.That(BotChair.IsForAnyone(4461, BondKind.BondChairTriple)).IsTrue();
        await Assert.That(BotChair.IsForAnyone(2331, BondKind.BondBedSingle)).IsFalse();
        await Assert.That(BotChair.IsForAnyone(4937, BondKind.BondChairSingle)).IsFalse();
        await Assert.That(BotChair.IsForAnyone(4956, BondKind.BondChairSingle)).IsFalse();
    }
}
