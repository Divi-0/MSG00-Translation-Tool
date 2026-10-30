using MSG00.Translation.Application.Features.Graphics;

namespace MSG00.Translation.Application.Tests.Features.Graphics;

public class SpritePartTests
{
    [Fact]
    public void All_ListsEveryTileBlockOnceWithItsUses()
    {
        var parts = SpritePart.All(Read());

        parts.Select(x => (x.TileOffset, x.Width, x.Height, x.Uses)).ShouldBe(new[] { (0, 8, 8, 2), (32, 8, 8, 1), (64, 8, 8, 1) });
    }

    [Fact]
    public void Import_ChangesEveryCellShowingTheTiles()
    {
        var sprites = Read();
        var part = SpritePart.All(sprites)[0]; // red tile, behind in cell 0 and alone in cell 1
        var image = part.Render(sprites);
        Set(image, 7, 0, (0, 0, 255, 255));

        sprites.Tiles = part.Import(sprites, image);

        part.Render(sprites).Pixels.ShouldBe(image.Pixels);
        Pixel(SpriteImage.Render(sprites, sprites.Cells[1]), 7, 0).ShouldBe((0, 0, 255, 255));
        Pixel(SpriteImage.Render(sprites, sprites.Cells[0]), 7, 0).ShouldBe((0, 0, 255, 255)); // visible where the green half is transparent
    }

    [Fact]
    public void Import_RenderedPart_KeepsAllTiles()
    {
        var sprites = Read();
        var part = SpritePart.All(sprites)[1];

        part.Import(sprites, part.Render(sprites)).ShouldBe(sprites.Tiles);
    }

    [Fact]
    public void Shared_ListsTheTileBlocksUsedSeveralTimesInACell()
    {
        var sprites = Read();
        var cell = sprites.Cells[0];
        var twice = new SpriteCell { Index = 9, Oams = [cell.Oams[1], cell.Oams[1] with { X = 8 }] };
        var withPlate = new SpriteSet
        {
            Name = sprites.Name,
            BitsPerPixel = sprites.BitsPerPixel,
            Colors = sprites.Colors,
            PaletteName = sprites.PaletteName,
            Tiles = sprites.Tiles,
            Cells = [.. sprites.Cells, twice],
        };

        SpritePart.Shared(sprites).ShouldBeEmpty();
        SpritePart.Shared(withPlate).Select(x => (x.TileOffset, x.Uses)).ShouldBe(new[] { (0, 4) });
    }

    [Fact]
    public void FileName_NamesTheTileBlock()
    {
        SpritePart.All(Read())[2].FileName("Briefing__Sprite").ShouldBe("Briefing__Sprite__tiles00064_8x8_pal0.png");
    }

    private static SpriteSet Read() => new Reader().ReadSprites(NarcFileBuilder.BuildSprites()).Single();

    private static void Set(RgbaImage image, int x, int y, (byte R, byte G, byte B, byte A) color)
    {
        var p = (y * image.Width + x) * 4;
        (image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2], image.Pixels[p + 3]) = color;
    }

    private static (int R, int G, int B, int A) Pixel(RgbaImage image, int x, int y)
    {
        var p = (y * image.Width + x) * 4;
        return (image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2], image.Pixels[p + 3]);
    }
}
