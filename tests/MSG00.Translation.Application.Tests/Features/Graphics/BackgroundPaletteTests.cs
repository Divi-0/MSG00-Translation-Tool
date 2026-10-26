using MSG00.Translation.Application.Features.Graphics;

namespace MSG00.Translation.Application.Tests.Features.Graphics;

public class BackgroundPaletteTests
{
    // DS colors (5 bits per channel shown as 8 bits), so they can be matched exactly
    private static readonly (byte R, byte G, byte B)[] ImageColors = [(255, 0, 0), (0, 132, 8), (99, 99, 255)];

    [Fact]
    public void Create_ImageColorsBecomePaletteColors_AndColorZeroStays()
    {
        var background = new Reader().ReadBackgrounds(NarcFileBuilder.Build(8)).Single();
        background.Tiles[0] = 15;
        var image = Image();

        var colors = BackgroundPalette.Create(background, image);

        colors.Count.ShouldBe(background.Colors.Count);
        colors[0].ShouldBe(background.Colors[0]);
        foreach (var (r, g, b) in ImageColors)
        {
            colors.Skip(1).ShouldContain(new Rgb(r, g, b));
        }

        background.Colors = colors;
        var (tiles, map) = BackgroundImage.Import(background, image);
        background.Tiles = tiles;
        background.Map = map;
        BackgroundImage.Render(background).Pixels.ShouldBe(image.Pixels);
    }

    [Fact]
    public void Create_MoreImageColorsThanSlots_UsesEverySlot()
    {
        // the map shows color 15 (first pixel of tile 0), so colors 1–15 belong to the background
        var background = new Reader().ReadBackgrounds(NarcFileBuilder.Build(8)).Single();
        background.Tiles[0] = 15;
        var image = new RgbaImage(16, 8, new byte[16 * 8 * 4]);
        for (var i = 0; i < 128; i++)
        {
            (image.Pixels[i * 4], image.Pixels[i * 4 + 1], image.Pixels[i * 4 + 2], image.Pixels[i * 4 + 3]) = ((byte)(i * 2), (byte)(255 - i * 2), (byte)(i % 16 * 16), 255);
        }

        var colors = BackgroundPalette.Create(background, image);

        colors.Skip(1).Distinct().Count().ShouldBe(colors.Count - 1);
    }

    [Fact]
    public void Create_ColorsAfterTheLastShownColorStay()
    {
        // the map shows colors 1–3; the game keeps e.g. the font colors after them
        var background = new Reader().ReadBackgrounds(NarcFileBuilder.Build(8)).Single();
        var image = new RgbaImage(16, 8, new byte[16 * 8 * 4]);
        for (var i = 0; i < 128; i++)
        {
            (image.Pixels[i * 4], image.Pixels[i * 4 + 1], image.Pixels[i * 4 + 2], image.Pixels[i * 4 + 3]) = ((byte)(i * 2), (byte)(255 - i * 2), (byte)(i % 16 * 16), 255);
        }

        var colors = BackgroundPalette.Create(background, image);

        colors.Skip(4).ShouldBe(background.Colors.Skip(4));
        colors.Skip(1).Take(3).ShouldNotBe(background.Colors.Skip(1).Take(3));
    }

    [Fact]
    public void CanCreate_OnlyEightBitBackgrounds()
    {
        BackgroundPalette.CanCreate(new Reader().ReadBackgrounds(NarcFileBuilder.Build(8)).Single()).ShouldBeTrue();
        BackgroundPalette.CanCreate(new Reader().ReadBackgrounds(NarcFileBuilder.Build(4)).Single()).ShouldBeFalse();
    }

    private static RgbaImage Image()
    {
        var image = new RgbaImage(16, 8, new byte[16 * 8 * 4]);
        for (var p = 0; p < image.Pixels.Length; p += 4)
        {
            var (r, g, b) = ImageColors[p / 4 % ImageColors.Length];
            (image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2], image.Pixels[p + 3]) = (r, g, b, 255);
        }

        return image;
    }
}
