
namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// Converts a background to an RGBA image and back. Color index 0 is transparent (the game shows the backdrop).
/// Importing uses the background's palette (the original or one made by <see cref="BackgroundPalette"/>): every pixel gets
/// the nearest palette color, identical and mirrored tiles are shared.
/// </summary>
public static class BackgroundImage
{
    private const int Tile = 8;
    private const ushort TileIndexMask = 0x3FF;
    private const ushort HorizontalFlip = 1 << 10;
    private const ushort VerticalFlip = 1 << 11;

    /// <summary>the DS shows the top 192 rows of the map</summary>
    internal const int ScreenHeight = 192;

    private static readonly ushort[] AllFlips = [0, HorizontalFlip, VerticalFlip, HorizontalFlip | VerticalFlip];

    /// <summary>error of a transparent pixel where an opaque one should be (or the other way round), larger than any color difference</summary>
    private const int TransparencyError = 16 * 255 * 255;

    public static RgbaImage Render(Background background)
    {
        var pixels = new byte[background.Width * background.Height * 4];
        var columns = background.Width / Tile;
        for (var cell = 0; cell < background.Map.Length && cell / columns * Tile < background.Height; cell++)
        {
            var entry = background.Map[cell];
            var tile = entry & TileIndexMask;
            if (tile >= background.TileCount)
            {
                continue;
            }

            var indices = TileIndices(background, tile);
            var palette = background.BitsPerPixel == 4 ? (entry >> 12) * 16 : 0;
            for (var y = 0; y < Tile; y++)
            {
                for (var x = 0; x < Tile; x++)
                {
                    var index = indices[((entry & VerticalFlip) != 0 ? 7 - y : y) * Tile + ((entry & HorizontalFlip) != 0 ? 7 - x : x)];
                    if (index == 0 || palette + index >= background.Colors.Count)
                    {
                        continue;
                    }

                    var color = background.Colors[palette + index];
                    var p = ((cell / columns * Tile + y) * background.Width + cell % columns * Tile + x) * 4;
                    pixels[p] = color.R;
                    pixels[p + 1] = color.G;
                    pixels[p + 2] = color.B;
                    pixels[p + 3] = 255;
                }
            }
        }

        return new RgbaImage(background.Width, background.Height, pixels);
    }

    /// <summary>
    /// New tiles and map for the image; the background itself is not changed.
    /// Visible cells are done first. Cells below the screen (rows 192+, never shown) that would need a new tile when the
    /// NCGR is full show the most similar existing tile instead.
    /// </summary>
    /// <exception cref="InvalidOperationException">wrong size or more different tiles on the screen than the NCGR can hold</exception>
    public static (byte[] Tiles, ushort[] Map) Import(Background background, RgbaImage image)
    {
        if (image.Width != background.Width || image.Height != background.Height)
        {
            throw new InvalidOperationException($"The image must be {background.Width} × {background.Height} pixels, it is {image.Width} × {image.Height}.");
        }

        var columns = background.Width / Tile;
        var palettes = background.BitsPerPixel == 4 ? Math.Max(1, background.Colors.Count / 16) : 1;
        var tiles = new List<byte[]>();
        var known = new Dictionary<string, int>();
        var map = (ushort[])background.Map.Clone();
        var nearest = new Dictionary<(int Rgb, int Palette), (int Index, int Error)>();
        var distances = new Dictionary<int, int[]>();

        var own = OwnColors(background);

        var cells = Enumerable.Range(0, map.Length).Where(c => c / columns * Tile < background.Height).OrderBy(c => c / columns * Tile >= ScreenHeight);
        foreach (var cell in cells)
        {
            // 16-color backgrounds: the palette with the smallest error; on a tie the one the cell had before
            var previous = background.BitsPerPixel == 4 ? background.Map[cell] >> 12 : 0;
            var best = (Palette: previous, Indices: Array.Empty<byte>(), Error: long.MaxValue);
            foreach (var palette in Enumerable.Range(0, palettes).OrderBy(x => x != previous))
            {
                var (indices, error) = Quantize(background, image, cell % columns * Tile, cell / columns * Tile, palette, own, nearest);
                if (error < best.Error)
                {
                    best = (palette, indices, error);
                }
            }

            var (tile, flips) = Find(best.Indices, known) ?? (tiles.Count >= background.TileCount && cell / columns * Tile >= ScreenHeight
                ? Closest(background, best.Indices, best.Palette, tiles, distances)
                : Add(best.Indices, tiles, known));
            map[cell] = (ushort)(tile | flips | best.Palette << 12);
        }

        if (tiles.Count > background.TileCount)
        {
            throw new InvalidOperationException($"The image needs {tiles.Count} different 8×8 tiles on the screen (top {ScreenHeight} rows), the background has room for {background.TileCount}. Use fewer different details (e.g. no smooth gradients behind new text).");
        }

        if (tiles.Count > TileIndexMask + 1)
        {
            throw new InvalidOperationException("The image needs more than 1024 different tiles.");
        }

        var data = new byte[background.Tiles.Length];
        for (var t = 0; t < tiles.Count; t++)
        {
            Pack(tiles[t], background.BitsPerPixel).CopyTo(data, t * background.TileSize);
        }

        return (data, map);
    }

    /// <summary>the existing tile (with the best flip) that looks most like <paramref name="indices"/> in the palette</summary>
    private static (int Tile, ushort Flips) Closest(Background background, byte[] indices, int palette, List<byte[]> tiles, Dictionary<int, int[]> distances)
    {
        var size = background.BitsPerPixel == 4 ? 16 : 256;
        if (!distances.TryGetValue(palette, out var paletteDistances))
        {
            paletteDistances = distances[palette] = Distances(background, palette, size);
        }

        var best = (Tile: 0, Flips: (ushort)0, Error: long.MaxValue);
        foreach (var flips in AllFlips)
        {
            var shown = Flip(indices, flips);
            for (var t = 0; t < tiles.Count; t++)
            {
                var error = Difference(shown, tiles[t], paletteDistances, size, best.Error);
                if (error < best.Error)
                {
                    best = (t, flips, error);
                }
            }
        }

        return (best.Tile, best.Flips);
    }

    /// <summary>sum of the color distances, stops as soon as it reaches <paramref name="limit"/></summary>
    private static long Difference(byte[] a, byte[] b, int[] distances, int size, long limit)
    {
        long error = 0;
        for (var i = 0; i < a.Length && error < limit; i++)
        {
            error += distances[a[i] * size + b[i]];
        }

        return error;
    }

    /// <summary><see cref="ColorDistance"/> between every two color indices of the palette; index 0 is transparent</summary>
    private static int[] Distances(Background background, int palette, int size)
    {
        var distances = new int[size * size];
        for (var a = 0; a < size; a++)
        {
            for (var b = 0; b < size; b++)
            {
                if (a == b)
                {
                    continue;
                }

                if (a == 0 || b == 0)
                {
                    distances[a * size + b] = TransparencyError;
                    continue;
                }

                var ca = Color(a);
                var cb = Color(b);
                distances[a * size + b] = ColorDistance(ca.R, ca.G, ca.B, cb.R, cb.G, cb.B);
            }
        }

        return distances;

        Rgb Color(int index) => palette * size + index < background.Colors.Count ? background.Colors[palette * size + index] : default;
    }

    /// <summary>
    /// "redmean" weighted squared RGB distance: closer to what the eye sees than plain RGB (green differences count most,
    /// red more in reddish colors, blue more in bluish ones). At most 10 × 255².
    /// </summary>
    internal static int ColorDistance(int r1, int g1, int b1, int r2, int g2, int b2)
    {
        var redMean = (r1 + r2) / 2;
        var r = r1 - r2;
        var g = g1 - g2;
        var b = b1 - b2;
        return ((512 + redMean) * r * r >> 8) + 4 * g * g + ((767 - redMean) * b * b >> 8);
    }

    private static byte[] TileIndices(Background background, int tile)
    {
        var data = background.Tiles.AsSpan(tile * background.TileSize, background.TileSize);
        return background.BitsPerPixel == 8
            ? data.ToArray()
            : data.ToArray().SelectMany(b => new[] { (byte)(b & 0x0F), (byte)(b >> 4) }).ToArray();
    }

    /// <summary>
    /// Per palette (16 colors for 4 bpp, 256 for 8 bpp): how many of its colors belong to the background, i.e. up to the
    /// last color the map shows (all rows). The game keeps the colors of other layers of the same screen after them,
    /// e.g. the font colors 253–255 of the TacticalSupport cards or 240–255 of Briefing2_2B_BG; imports and new palettes
    /// leave them alone. A palette the map does not show at all may be used completely.
    /// </summary>
    public static int[] OwnColors(Background background)
    {
        var size = background.BitsPerPixel == 4 ? 16 : 256;
        var palettes = Math.Max(1, (background.Colors.Count + size - 1) / size);
        var last = new int[palettes];
        var columns = background.Width / Tile;
        for (var cell = 0; cell < background.Map.Length && cell / columns * Tile < background.Height; cell++)
        {
            var entry = background.Map[cell];
            var palette = background.BitsPerPixel == 4 ? entry >> 12 : 0;
            if ((entry & TileIndexMask) < background.TileCount && palette < palettes)
            {
                last[palette] = Math.Max(last[palette], TileIndices(background, entry & TileIndexMask).Max());
            }
        }

        return last.Select((x, p) => x == 0 ? Math.Min(size, background.Colors.Count - p * size) : x + 1).ToArray();
    }

    private static (byte[] Indices, long Error) Quantize(Background background, RgbaImage image, int left, int top, int palette, int[] own, Dictionary<(int, int), (int Index, int Error)> nearest)
    {
        var indices = new byte[Tile * Tile];
        long error = 0;
        for (var y = 0; y < Tile; y++)
        {
            for (var x = 0; x < Tile; x++)
            {
                var p = ((top + y) * image.Width + left + x) * 4;
                if (image.Pixels[p + 3] < 128)
                {
                    continue;
                }

                var rgb = image.Pixels[p] << 16 | image.Pixels[p + 1] << 8 | image.Pixels[p + 2];
                if (!nearest.TryGetValue((rgb, palette), out var match))
                {
                    match = Nearest(background, palette, own[palette], image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2]);
                    nearest[(rgb, palette)] = match;
                }

                indices[y * Tile + x] = (byte)match.Index;
                error += match.Error;
            }
        }

        return (indices, error);
    }

    /// <summary>nearest opaque color (index 1 to <paramref name="own"/> - 1, see <see cref="OwnColors"/>) of the palette</summary>
    private static (int Index, int Error) Nearest(Background background, int palette, int own, int r, int g, int b)
    {
        var size = background.BitsPerPixel == 4 ? 16 : 256;
        var first = palette * size;
        var best = (Index: 1, Error: int.MaxValue);
        for (var i = 1; i < own && first + i < background.Colors.Count; i++)
        {
            var c = background.Colors[first + i];
            var error = ColorDistance(c.R, c.G, c.B, r, g, b);
            if (error < best.Error)
            {
                best = (i, error);
            }
        }

        return best;
    }

    /// <summary>index of an equal tile (also mirrored) with the flip bits</summary>
    private static (int Tile, ushort Flips)? Find(byte[] indices, Dictionary<string, int> known)
    {
        foreach (var flips in AllFlips)
        {
            if (known.TryGetValue(Convert.ToBase64String(Flip(indices, flips)), out var existing))
            {
                return (existing, flips);
            }
        }

        return null;
    }

    private static (int Tile, ushort Flips) Add(byte[] indices, List<byte[]> tiles, Dictionary<string, int> known)
    {
        known[Convert.ToBase64String(indices)] = tiles.Count;
        tiles.Add(indices);
        return (tiles.Count - 1, 0);
    }

    private static byte[] Flip(byte[] indices, ushort flips)
    {
        var flipped = new byte[indices.Length];
        for (var y = 0; y < Tile; y++)
        {
            for (var x = 0; x < Tile; x++)
            {
                flipped[y * Tile + x] = indices[((flips & VerticalFlip) != 0 ? 7 - y : y) * Tile + ((flips & HorizontalFlip) != 0 ? 7 - x : x)];
            }
        }

        return flipped;
    }

    private static byte[] Pack(byte[] indices, int bitsPerPixel) => bitsPerPixel == 8
        ? indices
        : Enumerable.Range(0, indices.Length / 2).Select(i => (byte)(indices[i * 2] | indices[i * 2 + 1] << 4)).ToArray();
}
