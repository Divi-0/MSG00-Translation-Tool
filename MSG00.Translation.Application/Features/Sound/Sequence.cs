namespace MSG00.Translation.Application.Features.Sound;

/// <summary>a command of a track at its tick; <see cref="Bytes"/> = the command with its arguments</summary>
public sealed record SequenceEvent(int Tick, byte[] Bytes)
{
    public byte Command => Bytes[0];

    public bool IsNote => Command < 0x80;
}

/// <param name="Number">track number 0..15</param>
/// <param name="EndTick">tick of the track's end command</param>
public sealed record SequenceTrack(int Number, IReadOnlyList<SequenceEvent> Events, int EndTick);

/// <summary>bars [<see cref="FromBar"/>, <see cref="ToBar"/>) are played <see cref="Times"/> more times; bars count from 0</summary>
public sealed record BarRepeat(int FromBar, int ToBar, int Times = 1)
{
    public int Bars => ToBar - FromBar;

    /// <summary>ticks the repeat adds to the song</summary>
    public int AddedTicks => Bars * Times * Sequence.TicksPerBar;
}

/// <summary>
/// An SSEQ sequence with every track flattened into timed events: calls and counted loops are expanded, rests become
/// time. Writing encodes each track linearly again (note-wait off, rests between the events), optionally with
/// <see cref="Repeats"/>: the bars are copied in all tracks, and the track state at the first repeated bar (instrument,
/// volume, pan, …) is restored before each copy. Bars of all repeats refer to the original song. A tag after the data
/// remembers the repeats, so reading a written file gives the original song with its <see cref="Repeats"/>. Songs that
/// loop, or use random or variable commands, are not supported. See docs/sound/README.md.
/// </summary>
public sealed class Sequence
{
    /// <summary>4/4 at 48 ticks per quarter note</summary>
    public const int TicksPerBar = 192;

    /// <summary>the sound driver runs every 64 × 2728 cycles of the 33.5 MHz ARM7 and adds the tempo to a counter; a tick is due every 240</summary>
    public const double DriverFrameSeconds = 64.0 * 2728 / 33513982;

    private const int TempoCounterPerTick = 240;

    /// <summary>
    /// After the data: per repeat u16 first bar, u16 bar after the last, u16 times, u16 0; then u16 count, u16 0 and
    /// this tag as the last 4 bytes. Files of the first version end with 12 bytes: the tag, first bar, bar after the
    /// last, times, 0.
    /// </summary>
    private static ReadOnlySpan<byte> RepeatTag => "RPT\0"u8;

    private const int SingleRepeatTagLength = 12;

    /// <summary>commands whose last value before the repeat is restored at its start</summary>
    private static bool IsState(byte command) => command is 0x81 or (>= 0xC0 and <= 0xDF and not 0xC7 and not 0xD4) or 0xE0 or 0xE1 or 0xE3;

    private readonly byte[] _header;
    private readonly ushort _trackMask;

    private Sequence(byte[] header, ushort trackMask, IReadOnlyList<SequenceTrack> tracks, IReadOnlyList<BarRepeat> repeats)
    {
        _header = header;
        _trackMask = trackMask;
        Tracks = tracks;
        Repeats = repeats;
    }

    /// <summary>the tracks of the original song, without the repeats</summary>
    public IReadOnlyList<SequenceTrack> Tracks { get; }

    /// <summary>repeats of bars of the original song; they must not overlap (see <see cref="CheckRepeats"/>)</summary>
    public IReadOnlyList<BarRepeat> Repeats { get; set; }

    public int EndTick => Tracks.Max(x => x.EndTick);

    /// <summary>bars of the original song, the last one may be incomplete</summary>
    public int Bars => (EndTick + TicksPerBar - 1) / TicksPerBar;

    public static Sequence Read(byte[] sseq)
    {
        if (sseq.Length < 0x1C || !sseq.AsSpan(0, 4).SequenceEqual("SSEQ"u8))
        {
            throw new InvalidDataException("not an SSEQ sequence");
        }

        var dataStart = BitConverter.ToInt32(sseq, 0x18);
        var starts = new SortedDictionary<int, int> { [0] = dataStart };
        var position = dataStart;
        ushort mask = 1;
        if (sseq[position] == 0xFE)
        {
            mask = BitConverter.ToUInt16(sseq, position + 1);
            position += 3;
            while (sseq[position] == 0x93)
            {
                starts[sseq[position + 1]] = dataStart + (sseq[position + 2] | sseq[position + 3] << 8 | sseq[position + 4] << 16);
                position += 5;
            }

            starts[0] = position;
        }

        var tracks = starts.Select(x => Flatten(sseq, dataStart, x.Key, x.Value)).ToList();

        var repeats = ReadRepeatTag(sseq);
        // the last repeat was applied first, so the earliest copy is where its bars say; remove it first
        foreach (var repeat in repeats.OrderBy(x => x.FromBar))
        {
            tracks = tracks.Select(x => RemoveRepeat(x, repeat)).ToList();
        }

        return new Sequence(sseq[..0x1C], mask, tracks, repeats);
    }

    /// <returns>a reason why the repeats can not be applied, or null</returns>
    public string? CheckRepeats(IReadOnlyList<BarRepeat> repeats)
    {
        foreach (var repeat in repeats)
        {
            if (repeat.FromBar < 0 || repeat.Bars < 1 || repeat.ToBar > Bars - 1 || repeat.Times < 1)
            {
                return $"bars {repeat.FromBar + 1}–{repeat.ToBar}: choose bars between 1 and {Bars - 1} (the last bar holds the ending), the first not after the last";
            }
        }

        var sorted = repeats.OrderBy(x => x.FromBar).ToList();
        for (var i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].FromBar < sorted[i - 1].ToBar)
            {
                return $"bars {sorted[i - 1].FromBar + 1}–{sorted[i - 1].ToBar} and {sorted[i].FromBar + 1}–{sorted[i].ToBar} overlap";
            }
        }

        return null;
    }

    /// <summary>seconds from the start of the original song to the start of the bar</summary>
    public double BarStartSeconds(int bar) => Enumerable.Range(0, bar).Sum(BarSeconds);

    /// <summary>the SSEQ file with <see cref="Repeats"/> applied (and tagged)</summary>
    public byte[] Write()
    {
        var tracks = PlayedTracks();
        var bodies = tracks.Select(Encode).ToList();

        var data = new List<byte> { 0xFE };
        data.AddRange(BitConverter.GetBytes(_trackMask));
        var offset = 3 + 5 * (tracks.Count - 1) + bodies[0].Length;
        for (var i = 1; i < tracks.Count; i++)
        {
            data.AddRange([0x93, (byte)tracks[i].Number, (byte)offset, (byte)(offset >> 8), (byte)(offset >> 16)]);
            offset += bodies[i].Length;
        }

        foreach (var body in bodies)
        {
            data.AddRange(body);
        }

        var sseq = new List<byte>(_header);
        sseq.AddRange(data);
        while (sseq.Count % 4 != 0)
        {
            sseq.Add(0);
        }

        if (Repeats.Count > 0)
        {
            foreach (var repeat in Repeats)
            {
                sseq.AddRange(BitConverter.GetBytes((ushort)repeat.FromBar));
                sseq.AddRange(BitConverter.GetBytes((ushort)repeat.ToBar));
                sseq.AddRange(BitConverter.GetBytes((ushort)repeat.Times));
                sseq.AddRange([0, 0]);
            }

            sseq.AddRange(BitConverter.GetBytes((ushort)Repeats.Count));
            sseq.AddRange([0, 0]);
            sseq.AddRange(RepeatTag.ToArray());
        }

        var bytes = sseq.ToArray();
        BitConverter.TryWriteBytes(bytes.AsSpan(0x08), bytes.Length);
        BitConverter.TryWriteBytes(bytes.AsSpan(0x14), bytes.Length - 0x10);
        BitConverter.TryWriteBytes(bytes.AsSpan(0x18), 0x1C);
        return bytes;
    }

    /// <summary>seconds until the last track ends, with <see cref="Repeats"/>; the tempo comes from the tempo commands</summary>
    public double Seconds()
    {
        var tracks = PlayedTracks();
        var tempos = tracks.SelectMany(x => x.Events).Where(x => x.Command == 0xE1)
            .Select(x => (x.Tick, Tempo: Math.Max(1, (int)BitConverter.ToInt16(x.Bytes, 1))))
            .OrderBy(x => x.Tick)
            .ToList();
        var end = tracks.Max(x => x.EndTick);

        long frames = 0;
        int tick = 0, counter = 0, tempo = 120, next = 0;
        while (tick < end)
        {
            while (next < tempos.Count && tempos[next].Tick <= tick)
            {
                tempo = tempos[next++].Tempo;
            }

            frames++;
            counter += tempo;
            while (counter >= TempoCounterPerTick)
            {
                counter -= TempoCounterPerTick;
                tick++;
            }
        }

        return frames * DriverFrameSeconds;
    }

    /// <summary>seconds of one bar at the tempo the song has at that bar</summary>
    public double BarSeconds(int bar)
    {
        var tempo = Tracks.SelectMany(x => x.Events).Where(x => x.Command == 0xE1 && x.Tick <= bar * TicksPerBar)
            .OrderBy(x => x.Tick).Select(x => (int)BitConverter.ToInt16(x.Bytes, 1)).LastOrDefault(120);
        return TicksPerBar * TempoCounterPerTick / (double)Math.Max(tempo, 1) * DriverFrameSeconds;
    }

    /// <summary>
    /// the tracks as the game plays them; the last repeat is applied first, so the bars of the earlier ones still refer
    /// to the original song
    /// </summary>
    private List<SequenceTrack> PlayedTracks()
    {
        if (CheckRepeats(Repeats) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        var tracks = Tracks.ToList();
        foreach (var repeat in Repeats.OrderByDescending(x => x.FromBar))
        {
            tracks = tracks.Select(x => ApplyRepeat(x, repeat)).ToList();
        }

        return tracks;
    }

    private static List<BarRepeat> ReadRepeatTag(byte[] sseq)
    {
        var repeats = new List<BarRepeat>();
        if (sseq.Length < 0x1C + 8 || !sseq.AsSpan(sseq.Length - 4).SequenceEqual(RepeatTag))
        {
            var single = sseq.Length - SingleRepeatTagLength;
            if (single >= 0x1C && sseq.AsSpan(single, 4).SequenceEqual(RepeatTag))
            {
                repeats.Add(new BarRepeat(BitConverter.ToUInt16(sseq, single + 4), BitConverter.ToUInt16(sseq, single + 6), BitConverter.ToUInt16(sseq, single + 8)));
            }

            return repeats;
        }

        var count = BitConverter.ToUInt16(sseq, sseq.Length - 8);
        var start = sseq.Length - 8 - count * 8;
        for (var i = 0; i < count && start >= 0x1C; i++)
        {
            var entry = start + i * 8;
            repeats.Add(new BarRepeat(BitConverter.ToUInt16(sseq, entry), BitConverter.ToUInt16(sseq, entry + 2), BitConverter.ToUInt16(sseq, entry + 4)));
        }

        return repeats;
    }

    /// <summary>each copy starts with the state of the first repeated bar, then the bars' events</summary>
    private static SequenceTrack ApplyRepeat(SequenceTrack track, BarRepeat repeat)
    {
        int from = repeat.FromBar * TicksPerBar, to = repeat.ToBar * TicksPerBar, length = to - from;
        if (track.EndTick <= from)
        {
            return track;
        }

        var restore = track.Events.Where(x => x.Tick < from && IsState(x.Command))
            .GroupBy(x => x.Command)
            .Select(x => x.Last().Bytes)
            .OrderBy(x => x[0])
            .ToList();
        var bars = track.Events.Where(x => x.Tick >= from && x.Tick < to).ToList();

        var events = track.Events.Where(x => x.Tick < to).ToList();
        for (var copy = 1; copy <= repeat.Times; copy++)
        {
            var start = to + (copy - 1) * length;
            events.AddRange(restore.Select(x => new SequenceEvent(start, x)));
            events.AddRange(bars.Select(x => x with { Tick = x.Tick + copy * length }));
        }

        events.AddRange(track.Events.Where(x => x.Tick >= to).Select(x => x with { Tick = x.Tick + repeat.AddedTicks }));
        return new SequenceTrack(track.Number, events, track.EndTick + repeat.AddedTicks);
    }

    /// <summary>the inverse of <see cref="ApplyRepeat"/>: drops the copies and the restored state</summary>
    private static SequenceTrack RemoveRepeat(SequenceTrack track, BarRepeat repeat)
    {
        int from = repeat.FromBar * TicksPerBar, to = repeat.ToBar * TicksPerBar, added = repeat.AddedTicks;
        if (track.EndTick <= from)
        {
            return track;
        }

        var events = track.Events.Where(x => x.Tick < to)
            .Concat(track.Events.Where(x => x.Tick >= to + added).Select(x => x with { Tick = x.Tick - added }))
            .ToList();
        return new SequenceTrack(track.Number, events, track.EndTick - added);
    }

    /// <summary>follows a track from its start to its end command; calls and counted loops are expanded</summary>
    private static SequenceTrack Flatten(byte[] sseq, int dataStart, int number, int start)
    {
        var events = new List<SequenceEvent>();
        var stack = new Stack<(int Position, int Count)>();
        var position = start;
        var tick = 0;
        var noteWait = true;

        for (var steps = 0; steps < 5_000_000; steps++)
        {
            if (position >= sseq.Length)
            {
                throw new InvalidDataException($"track {number} runs past the end of the file");
            }

            var command = sseq[position];
            var next = position + Length(sseq, position);
            switch (command)
            {
                case 0xFF:
                    return new SequenceTrack(number, events, tick);
                case 0x80:
                    tick += VariableLength(sseq, position + 1, out _);
                    break;
                case 0x94:
                    var target = dataStart + Offset24(sseq, position + 1);
                    if (target <= position)
                    {
                        throw new NotSupportedException("the song loops; only songs that end can be lengthened");
                    }

                    next = target;
                    break;
                case 0x95:
                    stack.Push((next, -1));
                    next = dataStart + Offset24(sseq, position + 1);
                    break;
                case 0xFD:
                    next = stack.Count > 0 ? stack.Pop().Position : throw new InvalidDataException($"track {number} returns without a call");
                    break;
                case 0xD4:
                    stack.Push((next, sseq[position + 1]));
                    break;
                case 0xFC:
                    if (stack.Count > 0 && stack.Peek().Count >= 0)
                    {
                        var (loopStart, count) = stack.Pop();
                        if (count == 0)
                        {
                            throw new NotSupportedException("the song loops; only songs that end can be lengthened");
                        }

                        if (count > 1)
                        {
                            stack.Push((loopStart, count - 1));
                            next = loopStart;
                        }
                    }

                    break;
                case 0x93 or 0xFE:
                    break;
                case 0xA0 or 0xA1 or 0xA2 or (>= 0xB0 and <= 0xBD):
                    throw new NotSupportedException("the song uses random or variable commands");
                case 0xC7:
                    noteWait = sseq[position + 1] != 0;
                    break;
                default:
                    events.Add(new SequenceEvent(tick, sseq[position..next]));
                    if (command < 0x80 && noteWait)
                    {
                        tick += VariableLength(sseq, position + 2, out _);
                    }

                    break;
            }

            position = next;
        }

        throw new InvalidDataException($"track {number} does not end");
    }

    /// <summary>note-wait off, then the events with rests between them, then the end command</summary>
    private static byte[] Encode(SequenceTrack track)
    {
        var bytes = new List<byte> { 0xC7, 0x00 };
        var tick = 0;
        foreach (var e in track.Events.OrderBy(x => x.Tick))
        {
            AddRest(bytes, e.Tick - tick);
            tick = Math.Max(tick, e.Tick);
            bytes.AddRange(e.Bytes);
        }

        AddRest(bytes, track.EndTick - tick);
        bytes.Add(0xFF);
        return bytes.ToArray();
    }

    private static void AddRest(List<byte> bytes, int ticks)
    {
        if (ticks <= 0)
        {
            return;
        }

        bytes.Add(0x80);
        var value = new List<byte> { (byte)(ticks & 0x7F) };
        for (ticks >>= 7; ticks > 0; ticks >>= 7)
        {
            value.Insert(0, (byte)(0x80 | (ticks & 0x7F)));
        }

        bytes.AddRange(value);
    }

    /// <summary>bytes of the command at position, with its arguments</summary>
    private static int Length(byte[] sseq, int position)
    {
        var command = sseq[position];
        return command switch
        {
            < 0x80 => 2 + VariableLengthSize(sseq, position + 2),
            0x80 or 0x81 => 1 + VariableLengthSize(sseq, position + 1),
            0x93 => 5,
            0x94 or 0x95 => 4,
            >= 0xB0 and <= 0xBD => 4,
            >= 0xC0 and <= 0xDF => 2,
            >= 0xE0 and <= 0xEF => 3,
            0xFE => 3,
            0xFC or 0xFD or 0xFF => 1,
            _ => throw new InvalidDataException($"unknown sequence command 0x{command:X2} at 0x{position:X}"),
        };
    }

    private static int Offset24(byte[] sseq, int position) => sseq[position] | sseq[position + 1] << 8 | sseq[position + 2] << 16;

    private static int VariableLengthSize(byte[] sseq, int position)
    {
        VariableLength(sseq, position, out var size);
        return size;
    }

    internal static int VariableLength(byte[] sseq, int position, out int size)
    {
        var value = 0;
        size = 0;
        byte next;
        do
        {
            next = sseq[position + size++];
            value = (value << 7) | (next & 0x7F);
        }
        while ((next & 0x80) != 0);

        return value;
    }
}
