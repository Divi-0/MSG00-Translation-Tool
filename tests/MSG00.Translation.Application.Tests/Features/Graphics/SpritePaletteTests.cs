using MSG00.Translation.Application.Features.Graphics;

namespace MSG00.Translation.Application.Tests.Features.Graphics;

public class SpritePaletteTests
{
    // DS colors (5 bits per channel shown as 8 bits), so they can be matched exactly
    private static readonly (byte R, byte G, byte B)[] ImageColors = [(255, 132, 0), (99, 0, 255), (0, 206, 206)];

    [Fact]
    public void Import_ImageColorsBecomePaletteColors_AndColorZeroStays()
    {
        var sprites = Read(8);
        var cell = sprites.Cells[0];
        var image = Image(cell);

        var (colors, tiles) = SpritePalette.Import(sprites, cell, image);

        colors.Count.ShouldBe(sprites.Colors.Count);
        colors[0].ShouldBe(sprites.Colors[0]);
        foreach (var (r, g, b) in ImageColors)
        {
            colors.Skip(1).ShouldContain(new Rgb(r, g, b));
        }

        sprites.Colors = colors;
        sprites.Tiles = tiles;
        SpriteImage.Render(sprites, cell).Pixels.ShouldBe(image.Pixels);
    }

    [Fact]
    public void Import_OtherCellsKeepTheirLook()
    {
        var sprites = Read(8);
        var other = SpriteImage.Render(sprites, sprites.Cells[2]);

        (sprites.Colors, sprites.Tiles) = SpritePalette.Import(sprites, sprites.Cells[0], Image(sprites.Cells[0]));

        SpriteImage.Render(sprites, sprites.Cells[2]).Pixels.ShouldBe(other.Pixels);
    }

    [Fact]
    public void Import_DoesNotChangeTheSpriteSet()
    {
        var sprites = Read(8);
        var (colors, tiles) = (sprites.Colors, sprites.Tiles.ToArray());

        SpritePalette.Import(sprites, sprites.Cells[0], Image(sprites.Cells[0]));

        sprites.Colors.ShouldBe(colors);
        sprites.Tiles.ShouldBe(tiles);
    }

    [Fact]
    public void CanCreate_OnlyEightBitSpritesWithAPaletteOfTheirOwn()
    {
        var sprites = Read(8);

        sprites.PaletteIsShared.ShouldBeFalse();
        SpritePalette.CanCreate(sprites, sprites.Cells[0]).ShouldBeTrue();
        var fourBit = Read(4);
        SpritePalette.CanCreate(fourBit, fourBit.Cells[0]).ShouldBeFalse();
    }

    private static SpriteSet Read(int bitsPerPixel) => new Reader().ReadSprites(NarcFileBuilder.BuildSprites(bitsPerPixel)).Single();

    private static RgbaImage Image(SpriteCell cell)
    {
        var image = new RgbaImage(cell.Width, cell.Height, new byte[cell.Width * cell.Height * 4]);
        for (var p = 0; p < image.Pixels.Length; p += 4)
        {
            var (r, g, b) = ImageColors[p / 4 % ImageColors.Length];
            (image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2], image.Pixels[p + 3]) = (r, g, b, 255);
        }

        return image;
    }
}
