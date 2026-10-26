namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// A new palette for 8-bit sprites, made when a cell is imported. All cells of the set use the same colors, so they
/// come from the imported image together with every other cell as it looks now (<see cref="PaletteQuantizer"/>). Every
/// tile drawn with these colors then gets the nearest new color, and the image is imported. Color 0 (transparent) stays,
/// and so do the colors after the last one the set shows (<see cref="SpriteImage.OwnColors"/>); the palette keeps its number of colors. With extended palettes (more than 256 colors) only the 256-color palettes
/// the imported cell uses are made new.
/// Not for 4-bit sprites (16-color sub-palettes, their tiles are often shown with several of them) or palettes that
/// other sprite sets or backgrounds of the archive use too. Other sprites of the same screen may use the OBJ palette
/// as well, so a new palette has to be checked in the game.
/// </summary>
public static class SpritePalette
{
    private const int Size = 256;

    public static bool CanCreate(SpriteSet sprites, SpriteCell cell) =>
        !sprites.PaletteIsShared && sprites.Colors.Count > 1 && cell.Oams.All(x => x.Is8Bit);

    /// <returns>the colors for <see cref="SpriteSet.Colors"/> and the tiles with the image; the sprite set itself is not changed</returns>
    /// <exception cref="InvalidOperationException">wrong size, or tiles of the cell are also shown with another palette</exception>
    public static (IReadOnlyList<Rgb> Colors, byte[] Tiles) Import(SpriteSet sprites, SpriteCell cell, RgbaImage image)
    {
        if (!CanCreate(sprites, cell))
        {
            throw new InvalidOperationException("A new palette can only be made for 8-bit (256 color) sprites with a palette of their own.");
        }

        if (image.Width != cell.Width || image.Height != cell.Height)
        {
            throw new InvalidOperationException($"The image must be {cell.Width} × {cell.Height} pixels, it is {image.Width} × {image.Height}.");
        }

        var starts = cell.Oams.Select(x => SpriteImage.PaletteStart(sprites, x)).ToHashSet();
        var palettes = PalettesOfBytes(sprites, starts);
        var written = cell.Oams.SelectMany(x => Bytes(sprites, x)).ToHashSet();

        var counts = starts.ToDictionary(x => x, _ => new Dictionary<int, int>());
        var front = SpriteImage.FrontOams(cell, SpriteImage.SharedInCell(cell));
        for (var pixel = 0; pixel < front.Length; pixel++)
        {
            var p = pixel * 4;
            if (front[pixel] >= 0 && image.Pixels[p + 3] >= 128)
            {
                PaletteQuantizer.Add(counts[SpriteImage.PaletteStart(sprites, cell.Oams[front[pixel]])], image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2]);
            }
        }

        // the other cells as they are shown now, except pixels from tiles the import overwrites (those come from the image)
        foreach (var other in sprites.Cells.Where(x => x != cell))
        {
            foreach (var (offset, start, color) in VisiblePixels(sprites, other))
            {
                if (counts.TryGetValue(start, out var count) && !written.Contains(offset))
                {
                    PaletteQuantizer.Add(count, color.R, color.G, color.B);
                }
            }
        }

        // colors after the last one the set shows may belong to other sprites of the screen, they stay
        var shown = SpriteImage.ShownColors(sprites);
        var colors = sprites.Colors.ToList();
        foreach (var start in starts)
        {
            var created = PaletteQuantizer.Create(counts[start], SpriteImage.OwnColors(shown, start, Size) - 1);
            for (var i = 0; i < created.Count; i++)
            {
                colors[start + 1 + i] = created[i];
            }
        }

        var tiles = sprites.Tiles.ToArray();
        var nearest = new Dictionary<(int Start, byte Index), byte>();
        foreach (var (offset, start) in palettes.Where(x => starts.Contains(x.Value)))
        {
            if (tiles[offset] != 0)
            {
                tiles[offset] = Nearest(sprites.Colors, colors, start, SpriteImage.OwnColors(shown, start, Size), tiles[offset], nearest);
            }
        }

        var remapped = new SpriteSet
        {
            Name = sprites.Name,
            BitsPerPixel = sprites.BitsPerPixel,
            Colors = colors,
            PaletteName = sprites.PaletteName,
            PaletteIsShared = sprites.PaletteIsShared,
            Tiles = tiles,
            Cells = sprites.Cells,
        };
        return (colors, SpriteImage.Import(remapped, cell, image, SpriteImage.Render(sprites, cell), shown));
    }

    /// <summary>
    /// tile byte → first color of the palette it is shown with, for every byte of an OAM with one of the new palettes
    /// </summary>
    /// <exception cref="InvalidOperationException">a byte is shown with a new palette and with another one</exception>
    private static Dictionary<int, int> PalettesOfBytes(SpriteSet sprites, HashSet<int> starts)
    {
        // 4-bit OAMs get keys below zero, so they never match the first color of an 8-bit palette
        var oams = sprites.Cells.SelectMany(x => x.Oams).Select(x => (Oam: x, Key: x.Is8Bit ? SpriteImage.PaletteStart(sprites, x) : -1 - x.Palette)).ToList();
        var result = new Dictionary<int, int>();
        foreach (var (oam, key) in oams.Where(x => starts.Contains(x.Key)))
        {
            foreach (var offset in Bytes(sprites, oam))
            {
                if (result.TryGetValue(offset, out var start) && start != key)
                {
                    throw Shared();
                }

                result[offset] = key;
            }
        }

        if (oams.Where(x => !starts.Contains(x.Key)).Any(x => Bytes(sprites, x.Oam).Any(result.ContainsKey)))
        {
            throw Shared();
        }

        return result;

        static InvalidOperationException Shared() =>
            new("Tiles of this cell are also shown with another palette, so they cannot get new colors. Import without a new palette.");
    }

    /// <summary>tile bytes of the OAM inside the NCGR</summary>
    private static IEnumerable<int> Bytes(SpriteSet sprites, Oam oam) =>
        Enumerable.Range(oam.TileOffset, oam.Width * oam.Height / (oam.Is8Bit ? 1 : 2)).Where(x => x < sprites.Tiles.Length);

    /// <summary>shown pixels of the cell: tile byte, first color of the palette and color (the first OAM is in front)</summary>
    private static IEnumerable<(int Offset, int Start, Rgb Color)> VisiblePixels(SpriteSet sprites, SpriteCell cell)
    {
        var shown = new (int Offset, int Start, Rgb Color)?[cell.Width * cell.Height];
        foreach (var oam in cell.Oams.Reverse())
        {
            var start = SpriteImage.PaletteStart(sprites, oam);
            for (var y = 0; y < oam.Height; y++)
            {
                for (var x = 0; x < oam.Width; x++)
                {
                    var (offset, nibble) = SpriteImage.PixelOffset(sprites, oam, x, y);
                    if (offset >= sprites.Tiles.Length)
                    {
                        continue;
                    }

                    var index = oam.Is8Bit ? sprites.Tiles[offset] : nibble ? sprites.Tiles[offset] >> 4 : sprites.Tiles[offset] & 0x0F;
                    if (index != 0 && start + index < sprites.Colors.Count)
                    {
                        // 4-bit pixels are left out of the new palettes (they are never in an 8-bit palette's colors)
                        shown[(oam.Y - cell.Top + y) * cell.Width + oam.X - cell.Left + x] = (offset, oam.Is8Bit ? start : -1, sprites.Colors[start + index]);
                    }
                }
            }
        }

        return shown.Where(x => x != null).Select(x => x!.Value);
    }

    /// <summary>the new color index nearest to the old color of <paramref name="index"/> (index 0, transparent, is never chosen)</summary>
    private static byte Nearest(IReadOnlyList<Rgb> old, List<Rgb> colors, int start, int own, byte index, Dictionary<(int, byte), byte> cache)
    {
        if (cache.TryGetValue((start, index), out var cached))
        {
            return cached;
        }

        if (start + index >= old.Count)
        {
            return index;
        }

        var c = old[start + index];
        var best = (Index: 1, Distance: int.MaxValue);
        for (var i = 1; i < own && start + i < colors.Count; i++)
        {
            var distance = BackgroundImage.ColorDistance(c.R, c.G, c.B, colors[start + i].R, colors[start + i].G, colors[start + i].B);
            if (distance < best.Distance)
            {
                best = (i, distance);
            }
        }

        cache[(start, index)] = (byte)best.Index;
        return (byte)best.Index;
    }
}
