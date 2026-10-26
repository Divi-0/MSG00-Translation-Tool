namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// A new palette for an 8-bit background, made from the colors of the image to import (<see cref="PaletteQuantizer"/>
/// on the visible pixels, top 192 rows). Color 0 (transparent, the backdrop) stays; the palette keeps its number of colors.
/// Only the colors up to the last one the map shows are replaced (<see cref="BackgroundImage.OwnColors"/>): the game keeps
/// the font colors of the screen after them. Other layers may still use colors of the BG palette, so check it in the game.
/// </summary>
public static class BackgroundPalette
{
    /// <summary>4-bit backgrounds choose one of 16 sub-palettes per tile; a new palette is only made for 8-bit ones</summary>
    public static bool CanCreate(Background background) => background.BitsPerPixel == 8 && background.Colors.Count > 1;

    /// <returns>the colors for <see cref="Background.Colors"/></returns>
    public static IReadOnlyList<Rgb> Create(Background background, RgbaImage image)
    {
        if (!CanCreate(background))
        {
            throw new InvalidOperationException("A new palette can only be made for 8-bit (256 color) backgrounds.");
        }

        var counts = new Dictionary<int, int>();
        var rows = Math.Min(image.Height, BackgroundImage.ScreenHeight);
        for (var p = 0; p < rows * image.Width * 4; p += 4)
        {
            if (image.Pixels[p + 3] >= 128)
            {
                PaletteQuantizer.Add(counts, image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2]);
            }
        }

        // colors after the last one the map shows belong to other layers (font), they stay
        var result = background.Colors.ToList();
        var colors = PaletteQuantizer.Create(counts, BackgroundImage.OwnColors(background)[0] - 1);
        for (var i = 0; i < colors.Count; i++)
        {
            result[1 + i] = colors[i];
        }

        return result;
    }
}
