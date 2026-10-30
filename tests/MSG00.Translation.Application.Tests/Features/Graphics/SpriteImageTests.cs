using MSG00.Translation.Application.Features.Graphics;

namespace MSG00.Translation.Application.Tests.Features.Graphics;

public class SpriteImageTests
{
    [Fact]
    public void ReadSprites_ReadsCellsAndOams()
    {
        var sprites = Read();

        sprites.Name.ShouldBe(NarcFileBuilder.SpriteName);
        sprites.Cells.Select(x => (x.Index, x.Oams.Count, x.Width, x.Height)).ShouldBe(new[] { (0, 3, 16, 8), (1, 1, 8, 8) });
        sprites.Cells[0].Oams.Select(x => (x.X, x.TileOffset)).ShouldBe(new[] { (0, 32), (0, 0), (8, 64) });
    }

    [Fact]
    public void Render_FirstOamIsInFront()
    {
        var sprites = Read();

        var image = SpriteImage.Render(sprites, sprites.Cells[0]);

        Pixel(image, 0, 0).ShouldBe((0, 255, 0, 255)); // green half of the front OAM
        Pixel(image, 4, 0).ShouldBe((255, 0, 0, 255)); // red of the OAM behind, where the front one is transparent
        Pixel(image, 8, 0).ShouldBe((0, 0, 255, 255));
    }

    [Fact]
    public void Import_RenderedImage_KeepsAllTiles()
    {
        var sprites = Read();

        SpriteImage.Import(sprites, sprites.Cells[0], SpriteImage.Render(sprites, sprites.Cells[0])).ShouldBe(sprites.Tiles);
    }

    [Fact]
    public void Import_WritesChangedPixelsIntoTheFrontOamOnly()
    {
        var sprites = Read();
        var image = SpriteImage.Render(sprites, sprites.Cells[0]);
        for (var x = 0; x < 8; x++)
        {
            Set(image, x, 0, (0, 0, 255, 255)); // first row of the front OAM blue
        }

        sprites.Tiles = SpriteImage.Import(sprites, sprites.Cells[0], image);

        SpriteImage.Render(sprites, sprites.Cells[0]).Pixels.ShouldBe(image.Pixels);
        var behind = SpriteImage.Render(sprites, sprites.Cells[1]);
        Pixel(behind, 0, 0).ShouldBe((255, 0, 0, 255)); // the OAM behind keeps its tiles
        Pixel(behind, 4, 0).ShouldBe((255, 0, 0, 255)); // also where it was visible through the front OAM
    }

    [Fact]
    public void Import_TransparentPixel_IsClearedInAllOams()
    {
        var sprites = Read();
        var image = SpriteImage.Render(sprites, sprites.Cells[0]);
        Set(image, 0, 0, (0, 0, 0, 0)); // green front OAM over the red one

        sprites.Tiles = SpriteImage.Import(sprites, sprites.Cells[0], image);

        Pixel(SpriteImage.Render(sprites, sprites.Cells[0]), 0, 0).A.ShouldBe(0);
        Pixel(SpriteImage.Render(sprites, sprites.Cells[1]), 0, 0).A.ShouldBe(0);
    }

    [Fact]
    public void Import_UnchangedPixels_KeepTheirTiles()
    {
        var sprites = Read();
        var image = SpriteImage.Render(sprites, sprites.Cells[0]);
        Set(image, 8, 0, (255, 0, 0, 255)); // one pixel of the blue OAM

        var tiles = SpriteImage.Import(sprites, sprites.Cells[0], image);

        tiles.Where((b, i) => b != sprites.Tiles[i]).Count().ShouldBe(1);
    }

    [Fact]
    public void Import_WrongSize_Throws()
    {
        var sprites = Read();

        Should.Throw<InvalidOperationException>(() => SpriteImage.Import(sprites, sprites.Cells[0], new RgbaImage(8, 8, new byte[256])))
            .Message.ShouldContain("16 × 8");
    }

    [Fact]
    public void Write_Sprites_WritesTilesInPlace()
    {
        var narc = NarcFileBuilder.BuildSprites();
        var sprites = new Reader().ReadSprites(narc).Single();
        sprites.Tiles = Enumerable.Repeat((byte)0x33, sprites.Tiles.Length).ToArray();

        var written = new Writer().Write(narc, sprites);

        written.Length.ShouldBe(narc.Length);
        new Reader().ReadSprites(written).Single().Tiles.ShouldBe(sprites.Tiles);
    }

    [Fact]
    public void Write_Sprites_WritesChangedColors()
    {
        var narc = NarcFileBuilder.BuildSprites(8);
        var sprites = new Reader().ReadSprites(narc).Single();
        sprites.Colors = sprites.Colors.Select((c, i) => i == 2 ? new Rgb(99, 132, 8) : c).ToList();

        var reread = new Reader().ReadSprites(new Writer().Write(narc, sprites)).Single();

        reread.Colors.ShouldBe(sprites.Colors);
        new Writer().Write(narc, new Reader().ReadSprites(narc).Single()).ShouldBe(narc);
    }

    [Fact]
    public void RevertSharedTiles_RevertsPixelsOnTilesUsedTwiceInTheCell()
    {
        // two plates showing the same tiles, and a text part with tiles of its own
        var cell = new SpriteCell
        {
            Index = 0,
            Oams =
            [
                new Oam(16, 0, 8, 8, 64, 0, false, false, false),
                new Oam(0, 0, 8, 8, 0, 0, false, false, false),
                new Oam(8, 0, 8, 8, 0, 0, false, false, false),
            ],
        };
        var before = new RgbaImage(24, 8, new byte[24 * 8 * 4]);
        var image = before with { Pixels = before.Pixels.ToArray() };
        Set(image, 2, 3, (255, 255, 255, 255)); // on a plate
        Set(image, 18, 3, (255, 255, 255, 255)); // on the text part

        var (result, reverted) = SpriteImage.RevertSharedTiles(cell, before, image);

        reverted.ShouldBe(1);
        Pixel(result, 2, 3).ShouldBe((0, 0, 0, 0));
        Pixel(result, 18, 3).ShouldBe((255, 255, 255, 255));
        Pixel(image, 2, 3).ShouldBe((255, 255, 255, 255)); // the given image is not changed
    }

    [Fact]
    public void RenderImported_ShowsTheResultWithoutChangingTheSprites()
    {
        var sprites = Read();
        var tiles = sprites.Tiles.ToArray();
        var image = SpriteImage.Render(sprites, sprites.Cells[0]);
        Set(image, 0, 0, (0, 0, 255, 255));

        var imported = SpriteImage.RenderImported(sprites, sprites.Cells[0], image);

        imported.Pixels.ShouldBe(image.Pixels);
        sprites.Tiles.ShouldBe(tiles);
    }

    [Fact]
    public void WithoutSharedTiles_LeavesOutTilesUsedTwiceAndKeepsTheArea()
    {
        var sprites = Read();
        var cell = sprites.Cells[0];
        var plate = new SpriteCell { Index = 5, Oams = [cell.Oams[0], cell.Oams[2], cell.Oams[2] with { X = 16 }] };

        var own = SpriteImage.WithoutSharedTiles(plate);

        own.Oams.ShouldBe([cell.Oams[0]]);
        (own.Left, own.Top, own.Width, own.Height).ShouldBe((plate.Left, plate.Top, plate.Width, plate.Height));
        var image = SpriteImage.Render(sprites, own);
        Pixel(image, 0, 0).ShouldBe((0, 255, 0, 255));
        Pixel(image, 4, 0).ShouldBe((0, 0, 0, 0)); // the green part alone, without anything behind it
        Pixel(image, 8, 0).ShouldBe((0, 0, 0, 0)); // the blue plate, used twice, is left out
    }

    [Fact]
    public void VisibilityDifferences_CountsOnlyTransparency()
    {
        var a = new RgbaImage(3, 1, [1, 2, 3, 255, 0, 0, 0, 0, 9, 9, 9, 255]);
        var b = new RgbaImage(3, 1, [7, 7, 7, 255, 5, 5, 5, 255, 9, 9, 9, 0]);

        SpriteImage.VisibilityDifferences(a, b).ShouldBe(2);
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