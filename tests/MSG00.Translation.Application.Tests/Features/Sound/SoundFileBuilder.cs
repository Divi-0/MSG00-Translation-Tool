using System.Text;

namespace MSG00.Translation.Application.Tests.Features.Sound;

/// <summary>Builds small sound files like those in Snd/sound_data.sdat: SSEQ sequences and an SDAT archive holding them.</summary>
internal static class SoundFileBuilder
{
    /// <summary>tempo 120: a bar of 192 ticks lasts 2 s</summary>
    public static readonly byte[] Tempo120 = [0xE1, 120, 0];

    /// <summary>a single-track sequence; commands start at 0x1C, offsets in jumps and calls are relative to there</summary>
    public static byte[] Sseq(params byte[] commands)
    {
        var bytes = new List<byte>();
        bytes.AddRange("SSEQ"u8.ToArray());
        bytes.AddRange([0xFF, 0xFE, 0x00, 0x01]);
        bytes.AddRange(BitConverter.GetBytes(0x1C + commands.Length));
        bytes.AddRange([0x10, 0x00, 0x01, 0x00]);
        bytes.AddRange("DATA"u8.ToArray());
        bytes.AddRange(BitConverter.GetBytes(0x0C + commands.Length));
        bytes.AddRange(BitConverter.GetBytes(0x1C));
        bytes.AddRange(commands);
        return bytes.ToArray();
    }

    /// <summary>
    /// A song of whole bars at tempo 120 with note-wait off: one note per bar on track 0 (the key of the bar) and,
    /// from bar 1, one on track 1; track 1 is opened by track 0.
    /// </summary>
    public static byte[] Song(params int[] barKeys)
    {
        var track0 = new List<byte>(Tempo120) { 0xC7, 0 };
        var track1 = new List<byte> { 0xC7, 0, 0x80, 0x81, 0x40 };   // rest one bar (192 ticks)
        foreach (var key in barKeys)
        {
            track0.AddRange([(byte)key, 100, 0x81, 0x40, 0x80, 0x81, 0x40]);
        }

        foreach (var key in barKeys.Skip(1))
        {
            track1.AddRange([(byte)(key + 12), 80, 0x60, 0x80, 0x81, 0x40]);
        }

        track0.Add(0xFF);
        track1.Add(0xFF);

        var header = new List<byte> { 0xFE, 0x03, 0x00 };
        var offset = header.Count + 5 + track0.Count;
        header.AddRange([0x93, 1, (byte)offset, (byte)(offset >> 8), 0]);
        return Sseq([.. header, .. track0, .. track1]);
    }

    /// <summary>an archive with the sequences: header 0x40, SYMB (names), INFO, FAT and FILE (32-byte aligned files)</summary>
    public static byte[] Sdat(params (string Name, byte[] Sseq)[] sequences)
    {
        var seqEntries = sequences.Select((_, i) => (byte[])[.. BitConverter.GetBytes((ushort)i), 0, 0, 0, 0, 127, 64, 64, 0, 0, 0]).ToList();
        var info = Block("INFO", seqEntries);
        var symb = Block("SYMB", sequences.Select(x => (byte[])[.. Encoding.ASCII.GetBytes(x.Name), 0]).ToList());

        const int header = 0x40;
        var fatSize = 12 + sequences.Length * 16;
        var fileBlockStart = header + symb.Length + info.Length + fatSize;
        var fileData = new List<byte>();
        var fat = new List<byte>();
        fat.AddRange("FAT "u8.ToArray());
        fat.AddRange(BitConverter.GetBytes(fatSize));
        fat.AddRange(BitConverter.GetBytes(sequences.Length));
        foreach (var (_, file) in sequences)
        {
            while ((fileBlockStart + 16 + fileData.Count) % 0x20 != 0)
            {
                fileData.Add(0);
            }

            fat.AddRange(BitConverter.GetBytes(fileBlockStart + 16 + fileData.Count));
            fat.AddRange(BitConverter.GetBytes(file.Length));
            fat.AddRange(new byte[8]);
            fileData.AddRange(file);
        }

        var fileBlock = new List<byte>();
        fileBlock.AddRange("FILE"u8.ToArray());
        fileBlock.AddRange(BitConverter.GetBytes(16 + fileData.Count));
        fileBlock.AddRange(BitConverter.GetBytes(sequences.Length));
        fileBlock.AddRange(new byte[4]);
        fileBlock.AddRange(fileData);

        var sdat = new List<byte>();
        sdat.AddRange("SDAT"u8.ToArray());
        sdat.AddRange([0xFF, 0xFE, 0x00, 0x01]);
        sdat.AddRange(BitConverter.GetBytes(fileBlockStart + fileBlock.Count));
        sdat.AddRange(BitConverter.GetBytes((ushort)header));
        sdat.AddRange(BitConverter.GetBytes((ushort)4));
        foreach (var (offset, size) in new[] { (header, symb.Length), (header + symb.Length, info.Length), (header + symb.Length + info.Length, fatSize), (fileBlockStart, fileBlock.Count) })
        {
            sdat.AddRange(BitConverter.GetBytes(offset));
            sdat.AddRange(BitConverter.GetBytes(size));
        }

        sdat.AddRange(new byte[header - sdat.Count]);
        sdat.AddRange(symb);
        sdat.AddRange(info);
        sdat.AddRange(fat);
        sdat.AddRange(fileBlock);
        return sdat.ToArray();
    }

    /// <summary>SYMB/INFO: magic, size, 8 record offsets, 24 reserved bytes; record 0 holds the entries, the others are empty</summary>
    private static byte[] Block(string magic, List<byte[]> entries)
    {
        const int start = 8 + 8 * 4 + 24;
        var body = new List<byte>();
        var recordOffsets = new int[8];
        for (var record = 0; record < 8; record++)
        {
            var recordEntries = record == 0 ? entries : [];
            recordOffsets[record] = start + body.Count;
            var offset = start + body.Count + 4 + recordEntries.Count * 4;
            body.AddRange(BitConverter.GetBytes(recordEntries.Count));
            foreach (var entry in recordEntries)
            {
                body.AddRange(BitConverter.GetBytes(offset));
                offset += entry.Length;
            }

            foreach (var entry in recordEntries)
            {
                body.AddRange(entry);
            }
        }

        var block = new List<byte>();
        block.AddRange(Encoding.ASCII.GetBytes(magic));
        block.AddRange(BitConverter.GetBytes(start + body.Count));
        foreach (var offset in recordOffsets)
        {
            block.AddRange(BitConverter.GetBytes(offset));
        }

        block.AddRange(new byte[24]);
        block.AddRange(body);
        return block.ToArray();
    }
}
