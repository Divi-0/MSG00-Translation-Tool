
namespace MSG00.Translation.Application.Features.Graphics;

public interface IWriter
{
    /// <summary>a copy of the archive with the tiles, map and colors of the background</summary>
    byte[] Write(byte[] narc, Background background);

    /// <summary>a copy of the archive with the tiles of the sprites</summary>
    byte[] Write(byte[] narc, SpriteSet sprites);
}

/// <summary>
/// Writes tiles (NCGR), map (NSCR) and background colors (NCLR) in place: all keep their size, so no other file of the archive moves.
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

        var (colors, colorsLength) = NitroFile.ColorData(narc, entries[$"{background.Name}.NCLR".ToUpperInvariant()]);
        if (background.Colors.Count * 2 != colorsLength)
        {
            throw new InvalidOperationException($"{background.Name}: the palette must keep its number of colors");
        }

        var result = narc.ToArray();
        background.Tiles.CopyTo(result, tiles.DataOffset);
        for (var i = 0; i < background.Map.Length; i++)
        {
            BitConverter.GetBytes(background.Map[i]).CopyTo(result, map.DataOffset + i * 2);
        }

        // only changed colors are written, so an unchanged palette keeps every bit (also the unused bit 15)
        for (var i = 0; i < background.Colors.Count; i++)
        {
            var c = background.Colors[i];
            var color = (ushort)(NitroFile.To5Bit(c.R) | NitroFile.To5Bit(c.G) << 5 | NitroFile.To5Bit(c.B) << 10);
            if ((BitConverter.ToUInt16(result, colors + i * 2) & 0x7FFF) != color)
            {
                BitConverter.GetBytes(color).CopyTo(result, colors + i * 2);
            }
        }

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
        return result;
    }
}