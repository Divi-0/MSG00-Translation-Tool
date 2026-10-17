using System.Text;

namespace MSG00.Translation.Application.Features.Sound;

/// <param name="Id">index in the SEQ info record</param>
public sealed record SequenceEntry(int Id, string Name, int FileId);

/// <summary>
/// SDAT sound archive (Snd/sound_data.sdat): header with the offsets of SYMB (names), INFO (records), FAT (file
/// offsets) and FILE (data). Only the sequences (SSEQ) are read. A replaced file is appended to the FILE block and its
/// FAT entry points there; all other files stay where they are. See docs/sound/README.md.
/// </summary>
public sealed class SoundArchive
{
    private const int SequenceRecord = 0;

    private readonly byte[] _sdat;
    private readonly int _symb;
    private readonly int _info;
    private readonly int _fat;
    private readonly int _file;

    private SoundArchive(byte[] sdat)
    {
        _sdat = sdat;
        _symb = BitConverter.ToInt32(sdat, 0x10);
        _info = BitConverter.ToInt32(sdat, 0x18);
        _fat = BitConverter.ToInt32(sdat, 0x20);
        _file = BitConverter.ToInt32(sdat, 0x28);
        Sequences = ReadSequences();
    }

    public IReadOnlyList<SequenceEntry> Sequences { get; }

    public static SoundArchive Read(byte[] sdat)
    {
        if (sdat.Length < 0x40 || !sdat.AsSpan(0, 4).SequenceEqual("SDAT"u8))
        {
            throw new InvalidDataException("not an SDAT sound archive");
        }

        return new SoundArchive(sdat);
    }

    public SequenceEntry Sequence(string name) =>
        Sequences.FirstOrDefault(x => x.Name == name) ?? throw new InvalidDataException($"sequence {name} not found");

    /// <summary>FAT entry: u32 offset (from the start of the archive), u32 size, 8 reserved bytes</summary>
    public byte[] SequenceData(SequenceEntry sequence)
    {
        var entry = FatEntry(sequence.FileId);
        return _sdat.AsSpan(BitConverter.ToInt32(_sdat, entry), BitConverter.ToInt32(_sdat, entry + 4)).ToArray();
    }

    /// <returns>a new archive with the file appended (32-byte aligned) and the FAT entry, block and archive sizes updated</returns>
    public byte[] ReplaceSequence(SequenceEntry sequence, byte[] sseq)
    {
        var fileBlockSize = BitConverter.ToInt32(_sdat, _file + 4);
        if (_file + fileBlockSize != _sdat.Length)
        {
            throw new InvalidDataException("the FILE block is not at the end of the sound archive");
        }

        var offset = (_sdat.Length + 0x1F) & ~0x1F;
        var sdat = new byte[offset + sseq.Length];
        _sdat.CopyTo(sdat, 0);
        sseq.CopyTo(sdat, offset);

        var entry = FatEntry(sequence.FileId);
        BitConverter.TryWriteBytes(sdat.AsSpan(entry), offset);
        BitConverter.TryWriteBytes(sdat.AsSpan(entry + 4), sseq.Length);
        BitConverter.TryWriteBytes(sdat.AsSpan(_file + 4), sdat.Length - _file);
        BitConverter.TryWriteBytes(sdat.AsSpan(0x2C), sdat.Length - _file);
        BitConverter.TryWriteBytes(sdat.AsSpan(0x08), sdat.Length);
        return sdat;
    }

    private int FatEntry(int fileId) => _fat + 12 + fileId * 16;

    private List<SequenceEntry> ReadSequences()
    {
        var names = Names(SequenceRecord);
        var table = Record(_info, SequenceRecord);
        var sequences = new List<SequenceEntry>();
        for (var id = 0; id < BitConverter.ToInt32(_sdat, table); id++)
        {
            var offset = BitConverter.ToInt32(_sdat, table + 4 + id * 4);
            if (offset == 0)
            {
                continue;
            }

            // u16 file id, u16, u16 bank, u8 volume, u8 channel priority, u8 player priority, u8 player
            var name = id < names.Count && names[id] is { } symbol ? symbol : $"SEQ_{id:D3}";
            sequences.Add(new SequenceEntry(id, name, BitConverter.ToUInt16(_sdat, _info + offset)));
        }

        return sequences;
    }

    /// <summary>record table of a SYMB or INFO block: u32 count, then u32 offsets relative to the block</summary>
    private int Record(int block, int record) => block + BitConverter.ToInt32(_sdat, block + 8 + record * 4);

    /// <summary>names of a record; archives without a SYMB block have none</summary>
    private List<string?> Names(int record)
    {
        var names = new List<string?>();
        if (_symb == 0)
        {
            return names;
        }

        var table = Record(_symb, record);
        for (var i = 0; i < BitConverter.ToInt32(_sdat, table); i++)
        {
            var offset = BitConverter.ToInt32(_sdat, table + 4 + i * 4);
            if (offset == 0)
            {
                names.Add(null);
                continue;
            }

            var start = _symb + offset;
            var end = Array.IndexOf(_sdat, (byte)0, start);
            names.Add(Encoding.ASCII.GetString(_sdat, start, end - start));
        }

        return names;
    }
}
