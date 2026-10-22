
namespace MSG00.Translation.Application.Features.Graphics;

public interface IWriter
{
    /// <summary>a copy of the archive with the tiles, map and colors of the background</summary>
    byte[] Write(byte[] narc, Background background);

    /// <summary>a copy of the archive with the tiles and colors of the sprites</summary>
    byte[] Write(byte[] narc, SpriteSet sprites);
}

/// <summary>
/// Writes tiles (NCGR), map (NSCR) and colors (NCLR) in place: all keep their size, so no other file of the archive moves.
/// </summary>
internal sealed class Writer : IWriter
{
    public byte[] Write(byte[] narc, Background background)
    {
        var entries = Narc.Read(narc).ToDictionary(x => x.Name.ToUpperInvariant());
        var tiles = NitroFile.Tiles(narc, entries[$"{background.Name}.NCGR".ToUpperInvariant()]);
        var map = NitroFile.Map(narc, entries[$"{background.Name}.NSCR".ToUpperInvariant()]);

        if (background.Tiles.Length != tiles.DataLength || background.Map.Length * 2 != map.DataLength)
        {
            throw new InvalidOperationException($"{background.Name}: tiles and map must keep their size");
        }

        var result = narc.ToArray();
        background.Tiles.CopyTo(result, tiles.DataOffset);
        for (var i = 0; i < background.Map.Length; i++)
        {
            BitConverter.GetBytes(background.Map[i]).CopyTo(result, map.DataOffset + i * 2);
        }

        WriteColors(result, entries[$"{background.Name}.NCLR".ToUpperInvariant()], background.Colors, background.Name);
        return result;
    }

    public byte[] Write(byte[] narc, SpriteSet sprites)
    {
        var entries = Narc.Read(narc).ToDictionary(x => x.Name.ToUpperInvariant());
        var tiles = NitroFile.Tiles(narc, entries[$"{sprites.Name}.NCGR".ToUpperInvariant()]);
        if (sprites.Tiles.Length != tiles.DataLength)
        {
            throw new InvalidOperationException($"{sprites.Name}: tiles must keep their size");
        }

        var result = narc.ToArray();
        sprites.Tiles.CopyTo(result, tiles.DataOffset);
        WriteColors(result, entries[sprites.PaletteName.ToUpperInvariant()], sprites.Colors, sprites.Name);
        return result;
    }

    /// <summary>only changed colors are written, so an unchanged palette keeps every bit (also the unused bit 15)</summary>
    private static void WriteColors(byte[] narc, NarcEntry palette, IReadOnlyList<Rgb> colors, string name)
    {
        var (data, length) = NitroFile.ColorData(narc, palette);
        if (colors.Count * 2 != length)
        {
            throw new InvalidOperationException($"{name}: the palette must keep its number of colors");
        }

        for (var i = 0; i < colors.Count; i++)
        {
            var c = colors[i];
            var color = (ushort)(NitroFile.To5Bit(c.R) | NitroFile.To5Bit(c.G) << 5 | NitroFile.To5Bit(c.B) << 10);
            if ((BitConverter.ToUInt16(narc, data + i * 2) & 0x7FFF) != color)
            {
                BitConverter.GetBytes(color).CopyTo(narc, data + i * 2);
            }
        }
    }
}