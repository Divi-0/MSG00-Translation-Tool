namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// One block of tiles of a sprite set as the OAMs of its cells use it (e.g. the blue plate of the KEY_OBJ panels,
/// placed 12 times in every cell), unflipped, with the palette of the first OAM using it. Exported and imported on its
/// own: an import changes every place in every cell that shows these tiles.
/// </summary>
/// <param name="TileOffset">byte offset of the first tile in <see cref="SpriteSet.Tiles"/></param>
/// <param name="Uses">how many OAMs of all cells show these tiles</param>
public sealed record SpritePart(int TileOffset, int Width, int Height, bool Is8Bit, int Palette, int Uses)
{
    /// <summary>every tile block of the set, in the order of the tiles</summary>
    public static IReadOnlyList<SpritePart> All(SpriteSet sprites) => sprites.Cells
        .SelectMany(x => x.Oams)
        .GroupBy(x => (x.TileOffset, x.Width, x.Height, x.Is8Bit))
        .OrderBy(x => x.Key.TileOffset).ThenBy(x => x.Key.Width * x.Key.Height)
        .Select(x => new SpritePart(x.Key.TileOffset, x.Key.Width, x.Key.Height, x.Key.Is8Bit, x.First().Palette, x.Count()))
        .ToList();

    /// <summary>the tile blocks used several times in one of the cells (hidden in the cell pictures, see <see cref="SpriteImage.WithoutSharedTiles"/>)</summary>
    public static IReadOnlyList<SpritePart> Shared(SpriteSet sprites)
    {
        var shared = sprites.Cells
            .SelectMany(cell =>
            {
                var sharedInCell = SpriteImage.SharedInCell(cell);
                return cell.Oams.Where((_, i) => sharedInCell[i]);
            })
            .Select(x => (x.TileOffset, x.Width, x.Height, x.Is8Bit))
            .ToHashSet();
        return All(sprites).Where(x => shared.Contains((x.TileOffset, x.Width, x.Height, x.Is8Bit))).ToList();
    }

    /// <summary>e.g. "Briefing__KEY_OBJ__tiles00832_32x16_pal2.png"</summary>
    public string FileName(string prefix) => $"{prefix}__tiles{TileOffset:D5}_{Width}x{Height}_pal{Palette}.png";

    public RgbaImage Render(SpriteSet sprites) => SpriteImage.Render(sprites, Cell);

    /// <summary>new tile data with the image written into the tiles of the part (nearest colors of its palette); the sprite set is not changed</summary>
    /// <exception cref="InvalidOperationException">the image does not have the size of the part</exception>
    public byte[] Import(SpriteSet sprites, RgbaImage image) => SpriteImage.Import(sprites, Cell, image);

    /// <summary>a cell of just this part, so the part is rendered and imported like a cell</summary>
    private SpriteCell Cell => new() { Index = -1, Oams = [new Oam(0, 0, Width, Height, TileOffset, Palette, false, false, Is8Bit)] };
}
