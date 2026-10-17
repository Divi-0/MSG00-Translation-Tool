using MSG00.Translation.Application.Features.Sound;

namespace MSG00.Translation.Application.Tests.Features.Sound;

public class SequenceTests
{
    private const int Bar = Sequence.TicksPerBar;

    private static IEnumerable<(int Tick, string Bytes)> Events(SequenceTrack track) =>
        track.Events.Select(x => (x.Tick, Convert.ToHexString(x.Bytes)));

    /// <summary>the written file read without its tag: the tracks as the game plays them</summary>
    private static Sequence Played(Sequence sequence) => Sequence.Read(sequence.Write()[..^(8 * sequence.Repeats.Count + 8)]);

    /// <summary>notes of track 0 as (bar, key)</summary>
    private static IEnumerable<(int Bar, int Key)> Notes(Sequence sequence) =>
        sequence.Tracks[0].Events.Where(x => x.IsNote).Select(x => (x.Tick / Bar, (int)x.Command));

    [Fact]
    public void Read_ExpandsCallsAndLoops_AndRestsBecomeTime()
    {
        // 0: tempo; 3: note-wait off; 5: loop 2 times { call 16 }; 11: loop end; 12: end; 13: (unused); 16: note 60, rest 48, return
        var sequence = Sequence.Read(SoundFileBuilder.Sseq([.. SoundFileBuilder.Tempo120, 0xC7, 0, 0xD4, 2, 0x95, 16, 0, 0, 0xFC, 0xFF, 0, 0, 0, 0x3C, 100, 0x30, 0x80, 0x30, 0xFD]));

        var track = sequence.Tracks.ShouldHaveSingleItem();
        Events(track).ShouldBe([(0, "E17800"), (0, "3C6430"), (48, "3C6430")]);
        track.EndTick.ShouldBe(96);
    }

    [Fact]
    public void Read_NoteWait_NotesTakeTheirDuration()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Sseq(0x3C, 100, 0x30, 0x3E, 100, 0x30, 0xFF));

        Events(sequence.Tracks[0]).Select(x => x.Tick).ShouldBe([0, 48]);
        sequence.EndTick.ShouldBe(96);
    }

    [Fact]
    public void Read_LoopingSong_IsNotSupported()
    {
        Should.Throw<NotSupportedException>(() => Sequence.Read(SoundFileBuilder.Sseq(0x80, 0x30, 0x94, 0, 0, 0)));
    }

    [Fact]
    public void Write_WithoutRepeat_ReadsBackTheSameTracks()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65));

        var written = Sequence.Read(sequence.Write());

        written.Repeats.ShouldBeEmpty();
        written.Tracks.Select(x => (x.Number, x.EndTick)).ShouldBe(sequence.Tracks.Select(x => (x.Number, x.EndTick)));
        written.Tracks.Zip(sequence.Tracks).ShouldAllBe(x => Events(x.First).SequenceEqual(Events(x.Second)));
    }

    [Fact]
    public void Write_Repeat_CopiesTheBarsInEveryTrack_AndRestoresTheState()
    {
        // track: volume 100, note 60 in bar 0; volume 50 + note 62 in bar 1; note 64 in bar 2
        var sequence = Sequence.Read(SoundFileBuilder.Sseq([.. SoundFileBuilder.Tempo120, 0xC7, 0, 0xC1, 100, 60, 100, 0x30, 0x80, 0x81, 0x40,
            0xC1, 50, 62, 100, 0x30, 0x80, 0x81, 0x40, 64, 100, 0x30, 0x80, 0x81, 0x40, 0xFF]));
        sequence.Repeats = [new BarRepeat(1, 2)];

        var stretched = Sequence.Read(sequence.Write());

        // read back: the original song and the repeat
        stretched.Repeats.ShouldBe([new BarRepeat(1, 2)]);
        Events(stretched.Tracks[0]).ShouldBe(Events(sequence.Tracks[0]));

        // what the game plays: bar 1 again in bar 2, starting with the state of bar 1 (tempo, volume 100)
        var played = Played(sequence).Tracks[0];
        played.Events.Where(x => x.Tick == 0 && x.Bytes[0] == 0xE1).ShouldNotBeEmpty();
        Events(played).Where(x => x.Tick >= Bar).ShouldBe([
            (Bar, "C132"), (Bar, "3E6430"),
            (2 * Bar, "C164"), (2 * Bar, "E17800"), (2 * Bar, "C132"), (2 * Bar, "3E6430"),
            (3 * Bar, "406430"),
        ]);
        played.EndTick.ShouldBe(4 * Bar);
    }

    [Fact]
    public void Seconds_CountsTheTempo_AndTheRepeats()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65));

        sequence.Seconds().ShouldBe(8.0, 0.02);
        sequence.BarSeconds(1).ShouldBe(2.0, 0.002);
        sequence.BarStartSeconds(2).ShouldBe(4.0, 0.004);

        sequence.Repeats = [new BarRepeat(1, 3)];
        sequence.Seconds().ShouldBe(12.0, 0.02);
    }

    [Fact]
    public void Write_RepeatTimes_PlaysTheBarsAgainEachTime()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65));
        sequence.Repeats = [new BarRepeat(1, 2, Times: 3)];

        var stretched = Sequence.Read(sequence.Write());

        stretched.Repeats.ShouldBe([new BarRepeat(1, 2, 3)]);
        Events(stretched.Tracks[0]).ShouldBe(Events(sequence.Tracks[0]));
        Notes(Played(sequence)).ShouldBe([(0, 60), (1, 62), (2, 62), (3, 62), (4, 62), (5, 64), (6, 65)]);
        Played(sequence).Tracks[0].EndTick.ShouldBe(7 * Bar);
        sequence.Seconds().ShouldBe(14.0, 0.02);
    }

    [Fact]
    public void Write_SeveralRepeats_UseTheBarsOfTheOriginalSong()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65, 67));
        // listed out of order: bar 4 (65) twice more, bars 2–3 (62, 64) once more
        sequence.Repeats = [new BarRepeat(3, 4, 2), new BarRepeat(1, 3)];

        var stretched = Sequence.Read(sequence.Write());

        Notes(Played(sequence)).ShouldBe([(0, 60), (1, 62), (2, 64), (3, 62), (4, 64), (5, 65), (6, 65), (7, 65), (8, 67)]);
        stretched.Repeats.ShouldBe(sequence.Repeats);
        stretched.Tracks.Zip(sequence.Tracks).ShouldAllBe(x => Events(x.First).SequenceEqual(Events(x.Second)));
        sequence.Seconds().ShouldBe(18.0, 0.03);
    }

    [Theory]
    [InlineData(1, 3, 2, 4)]   // overlap
    [InlineData(1, 3, 0, 2)]
    public void CheckRepeats_Overlapping_IsRefused(int from1, int to1, int from2, int to2)
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65, 67));

        sequence.CheckRepeats([new BarRepeat(from1, to1), new BarRepeat(from2, to2)]).ShouldContain("overlap");
        Should.Throw<InvalidOperationException>(() =>
        {
            sequence.Repeats = [new BarRepeat(from1, to1), new BarRepeat(from2, to2)];
            sequence.Write();
        });
    }

    [Theory]
    [InlineData(0, 0)]    // no bar
    [InlineData(2, 1)]    // first after the last
    [InlineData(3, 5)]    // includes the last bar (the ending)
    [InlineData(-1, 1)]
    public void CheckRepeats_BarsOutsideTheSong_AreRefused(int from, int to)
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65, 67));

        sequence.CheckRepeats([new BarRepeat(from, to)]).ShouldNotBeNull();
    }

    [Fact]
    public void CheckRepeats_Adjacent_AreAllowed()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65, 67));

        sequence.CheckRepeats([new BarRepeat(1, 2), new BarRepeat(2, 4)]).ShouldBeNull();
    }

    [Fact]
    public void Read_TagOfTheFirstVersion_GivesTheOriginalAndItsRepeat()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65));
        sequence.Repeats = [new BarRepeat(1, 2, 3)];
        // first version: 12 bytes "RPT\0", u16 from, u16 to, u16 times, u16 0 at the end
        byte[] oldTag = [.. "RPT\0"u8.ToArray(), 1, 0, 2, 0, 3, 0, 0, 0];
        var written = sequence.Write();
        var old = Sequence.Read([.. written[..^16], .. oldTag]);

        old.Repeats.ShouldBe([new BarRepeat(1, 2, 3)]);
        old.Tracks.Zip(sequence.Tracks).ShouldAllBe(x => Events(x.First).SequenceEqual(Events(x.Second)));
    }

    [Fact]
    public void Write_Repeat_KeepsTheTracksOpened()
    {
        var sequence = Sequence.Read(SoundFileBuilder.Song(60, 62, 64, 65));
        sequence.Repeats = [new BarRepeat(1, 2)];

        var stretched = Sequence.Read(sequence.Write());

        stretched.Tracks.Select(x => x.Number).ShouldBe([0, 1]);
        stretched.Tracks.Zip(sequence.Tracks).ShouldAllBe(x => Events(x.First).SequenceEqual(Events(x.Second)));
    }
}
