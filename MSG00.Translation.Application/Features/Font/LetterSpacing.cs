namespace MSG00.Translation.Application.Features.Font;

/// <summary>
/// Moves the letters of the game font closer together. In the original font every 1-byte character is 6 px wide, so
/// narrow letters (i, l, t) stand in wide gaps. The game draws and centers texts with the widths of the font, so only
/// these are changed: a letter gets at most the chosen space around it and never becomes wider than before. Digits
/// keep their width, so numbers stay aligned. The original widths are kept in the spare bits of the font to restore
/// them (<see cref="Remove"/>). See docs/font/README.md.
/// </summary>
public static class LetterSpacing
{
    /// <summary>1 px between all letters; wide letters (A, m, O) have this in the original font already</summary>
    public const int Minimum = 1;

    /// <summary>above this even the narrowest letters are as wide as in the original font</summary>
    public const int Maximum = 4;

    public const int Recommended = 1;

    /// <summary>a blank is this much wider than the space between letters</summary>
    private const int BlankWidth = 2;

    // kept behind the largest possible character table: "MSGW", version, spacing, count, then per character: code,
    // original left, original advance
    private static readonly byte[] Magic = "MSGW"u8.ToArray();
    private const byte Version = 1;
    private const int HeaderSize = 7;
    private const int EntrySize = 3;

    /// <returns>the spacing of the font, null when it has the original one</returns>
    public static int? Read(NitroFont font) => ReadBlock(font)?.Spacing;

    /// <summary>changes the widths of the ASCII characters (without digits) and of the extra characters</summary>
    /// <param name="font">a font with the original spacing, see <see cref="Remove"/></param>
    /// <param name="extraCharacters">slots of <see cref="CharacterTable"/> that hold a character</param>
    public static void Apply(NitroFont font, int spacing, IEnumerable<byte> extraCharacters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(spacing, Minimum);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(spacing, Maximum);

        var codes = Enumerable.Range(' ', '~' - ' ' + 1)
            .Where(x => !char.IsAsciiDigit((char)x))
            .Select(x => (byte)x)
            .Concat(extraCharacters)
            .Where(x => font.HasCode(x))
            .ToList();

        var block = new List<byte>(Magic) { Version, (byte)spacing, (byte)codes.Count };
        foreach (var code in codes)
        {
            var original = font.WidthsOf(code);
            block.AddRange([code, (byte)(sbyte)original.Left, (byte)original.Advance]);
        }

        // first, because it throws when the font has no room for it
        font.WriteSpareBytes(CharacterTable.MaxSize, block.ToArray());
        foreach (var code in codes)
        {
            font.SetWidths(code, Reduce(font.WidthsOf(code), spacing, font.ReadGlyph(code).IsEmpty));
        }
    }

    /// <summary>restores the original widths and clears the spare bits used by <see cref="Apply"/></summary>
    public static void Remove(NitroFont font)
    {
        if (ReadBlock(font) is not { } block)
        {
            return;
        }

        foreach (var (code, left, advance) in block.Originals.Where(x => font.HasCode(x.Code)))
        {
            font.SetWidths(code, font.WidthsOf(code) with { Left = left, Advance = advance });
        }

        font.WriteSpareBytes(CharacterTable.MaxSize, new byte[HeaderSize + block.Originals.Count * EntrySize]);
    }

    private static GlyphWidths Reduce(GlyphWidths original, int spacing, bool isBlank)
    {
        if (isBlank)
        {
            return original with { Advance = Math.Min(original.Advance, BlankWidth + spacing) };
        }

        var space = Math.Min(spacing, original.Advance - original.Width);
        return space <= 0
            ? original
            // like in the original font, the first pixel of space is on the left of the letter
            : original with { Left = 1 + (space - 1) / 2, Advance = original.Width + space };
    }

    private static (int Spacing, List<(int Code, int Left, int Advance)> Originals)? ReadBlock(NitroFont font)
    {
        var header = font.ReadSpareBytes(CharacterTable.MaxSize, HeaderSize);
        if (header.Length < HeaderSize || !header.AsSpan(0, 4).SequenceEqual(Magic) || header[4] != Version)
        {
            return null;
        }

        var entries = font.ReadSpareBytes(CharacterTable.MaxSize + HeaderSize, header[6] * EntrySize);
        return entries.Length < header[6] * EntrySize
            ? null
            : (header[5], entries.Chunk(EntrySize).Select(x => ((int)x[0], (int)(sbyte)x[1], (int)x[2])).ToList());
    }
}