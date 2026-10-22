using MSG00.Translation.Application.Features.Graphics;

namespace MSG00.Translation.Application.Tests.Features.Graphics;

public class LabelPainterTests
{
    private static readonly (byte, byte, byte, byte) Plate = (0, 0, 64, 255);
    private static readonly (byte, byte, byte, byte) Clean = (0, 0, 128, 255);
    private static readonly (byte, byte, byte, byte) OldText = (255, 255, 0, 255);

    [Fact]
    public void Paint_ColFill_CopiesTheCleanColumnIntoEveryRowOfTheArea()
    {
        var image = Image(32, 16);
        Set(image, 2, 5, Clean);
        Set(image, 10, 5, OldText);

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 8, Y = 4, W = 8, H = 4, Fill = "col:2" }]);

        Pixel(painted, 10, 5).ShouldBe(Clean);
        Pixel(painted, 10, 4).ShouldBe(Plate);
        Pixel(painted, 7, 5).ShouldBe(Plate); // left of the area
    }

    [Fact]
    public void Paint_DoesNotChangeTheSourceImage()
    {
        var image = Image(16, 16);
        var before = image.Pixels.ToArray();

        LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 16, H = 16, Fill = "clear", Text = "A" }]);

        image.Pixels.ShouldBe(before);
    }

    [Theory]
    [InlineData("clear", 0, 0, 0, 0)]
    [InlineData("color:#102030", 0x10, 0x20, 0x30, 255)]
    [InlineData("rect:0,0", 0, 0, 128, 255)]
    [InlineData("row:0", 0, 0, 128, 255)]
    public void Paint_Fill(string fill, int r, int g, int b, int a)
    {
        var image = Image(32, 16);
        for (var x = 0; x < 32; x++)
        {
            Set(image, x, 0, Clean);
        }

        for (var y = 0; y < 16; y++)
        {
            Set(image, 0, y, Clean);
        }

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 8, Y = 8, W = 8, H = 4, Fill = fill }]);

        Pixel(painted, 8, 8).ShouldBe(((byte)r, (byte)g, (byte)b, (byte)a));
    }

    [Fact]
    public void Paint_LerpFill_BlendsBetweenTheTwoColumns()
    {
        var image = Image(16, 4);
        Set(image, 0, 1, (0, 0, 0, 255));
        Set(image, 10, 1, (200, 100, 0, 255));

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 1, Y = 1, W = 9, H = 1, Fill = "lerp:0,10" }]);

        Pixel(painted, 5, 1).ShouldBe(((byte)100, (byte)50, (byte)0, (byte)255));
    }

    [Theory]
    [InlineData("col:99")]
    [InlineData("col:")]
    [InlineData("rect:1")]
    [InlineData("color:nope")]
    [InlineData("none")]
    public void Paint_InvalidOrNoFill_KeepsTheArea(string fill)
    {
        var image = Image(16, 16);
        Set(image, 4, 4, OldText);

        LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 16, H = 16, Fill = fill }]).Pixels.ShouldBe(image.Pixels);
    }

    [Fact]
    public void Paint_Text_IsCrispAndStaysInsideTheArea()
    {
        var image = Image(64, 24);

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 4, Y = 4, W = 40, H = 14, Text = "WWWWWWWWWW", Size = 12, Color = "#FFFFFF" }]);

        var changed = Changed(image, painted);
        changed.ShouldNotBeEmpty();
        changed.ShouldAllBe(p => p.X >= 4 && p.X < 44 && p.Y >= 4 && p.Y < 18);
        changed.Select(p => Pixel(painted, p.X, p.Y)).Distinct().ShouldBe([((byte)255, (byte)255, (byte)255, (byte)255)]);
    }

    [Fact]
    public void Paint_Reconstruct_ContinuesAGradientThroughTheOldText()
    {
        // horizontal gradient 0..240 in red, a white "letter" in the middle
        var image = Image(32, 9);
        for (var y = 0; y < 9; y++)
        {
            for (var x = 0; x < 32; x++)
            {
                Set(image, x, y, ((byte)(x * 240 / 31), 0, 64, 255));
            }
        }

        for (var y = 3; y < 6; y++)
        {
            Set(image, 15, y, (255, 255, 255, 255));
            Set(image, 16, y, (255, 255, 255, 255));
        }

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 4, Y = 1, W = 24, H = 7, Fill = "reconstruct:#FFFFFF,48" }]);

        for (var y = 2; y < 7; y++)
        {
            for (var x = 14; x < 18; x++)
            {
                var (r, g, b, a) = Pixel(painted, x, y);
                ((int)r).ShouldBeInRange(x * 240 / 31 - 4, x * 240 / 31 + 4);
                (g, b, a).ShouldBe(((byte)0, (byte)64, (byte)255));
            }
        }

        // only the letter and the pixel around it are recalculated
        Changed(image, painted).ShouldAllBe(p => p.X >= 14 && p.X <= 17 && p.Y >= 2 && p.Y <= 6);
    }

    [Fact]
    public void Paint_Reconstruct_FurtherColorsOnlyCountNearTheLetters()
    {
        // a white letter with a black shadow pixel, and black pixels of the background far away
        var image = Image(40, 9);
        Set(image, 5, 4, (255, 255, 255, 255));
        Set(image, 6, 5, (0, 0, 0, 255)); // shadow, next to the letter
        Set(image, 7, 6, (0, 0, 0, 255)); // shadow, 2 px from the letter
        Set(image, 30, 4, (0, 0, 0, 255)); // background

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 40, H = 9, Fill = "reconstruct:#FFFFFF,#000000,8" }]);

        Pixel(painted, 6, 5).ShouldBe(Plate);
        Pixel(painted, 7, 6).ShouldBe(Plate);
        Pixel(painted, 30, 4).ShouldBe(((byte)0, (byte)0, (byte)0, (byte)255));
    }

    [Fact]
    public void Paint_Reconstruct_WithoutColors_UsesTheBrightestFrequentColor()
    {
        var image = Image(32, 9);
        for (var x = 8; x < 24; x++)
        {
            Set(image, x, 4, OldText);
        }

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 32, H = 9, Fill = "reconstruct" }]);

        Pixel(painted, 16, 4).ShouldBe(Plate);
    }

    [Fact]
    public void Paint_Reconstruct_KeepsPixelsAroundTheLettersThatAreBackground()
    {
        // a white letter on a fine checkered texture: only the letter changes, the texture around it is not smoothed
        var image = Image(16, 9);
        for (var y = 0; y < 9; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                Set(image, x, y, (x + y) % 2 == 0 ? Plate : ((byte)24, (byte)24, (byte)88, (byte)255));
            }
        }

        for (var y = 2; y < 7; y++)
        {
            Set(image, 7, y, (255, 255, 255, 255));
        }

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 16, H = 9, Fill = "reconstruct:#FFFFFF,48" }]);

        Changed(image, painted).ShouldBe(Enumerable.Range(2, 5).Select(y => (7, y)).ToList(), ignoreOrder: true);
    }

    [Fact]
    public void Paint_Reconstruct_ReplacesTheLettersEdge()
    {
        // an anti-aliased gray edge pixel next to the letter is not background
        var image = Image(16, 9);
        Set(image, 7, 4, (255, 255, 255, 255));
        Set(image, 8, 4, (140, 140, 160, 255));

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 16, H = 9, Fill = "reconstruct:#FFFFFF,48" }]);

        Pixel(painted, 7, 4).ShouldBe(Plate);
        Pixel(painted, 8, 4).ShouldBe(Plate);
    }

    [Fact]
    public void Paint_Reconstruct_RemovesASoftShadowWithoutPickingIt()
    {
        // a letter with a shadow only a little darker than the plate, down right of every letter pixel
        var image = Image(20, 12);
        var letter = Enumerable.Range(2, 7).Select(y => (X: 6, Y: y)).Concat(Enumerable.Range(6, 6).Select(x => (X: x, Y: 5))).ToList();
        foreach (var (x, y) in letter)
        {
            Set(image, x + 1, y + 1, (0, 0, 34, 255));
        }

        foreach (var (x, y) in letter)
        {
            Set(image, x, y, (255, 255, 255, 255));
        }

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 20, H = 12, Fill = "reconstruct:#FFFFFF,48" }]);

        Changed(painted, Image(20, 12)).ShouldBeEmpty();
    }

    [Fact]
    public void Paint_Reconstruct_UsesColorsOfTheSurroundings()
    {
        // two plates side by side; the letter on their border gets their exact colors, no colors in between
        (byte, byte, byte, byte) left = (40, 40, 120, 255), right = (70, 70, 150, 255);
        var image = Image(20, 9);
        for (var y = 0; y < 9; y++)
        {
            for (var x = 0; x < 20; x++)
            {
                Set(image, x, y, x < 10 ? left : right);
            }
        }

        for (var y = 2; y < 7; y++)
        {
            Set(image, 9, y, (255, 255, 255, 255));
            Set(image, 10, y, (255, 255, 255, 255));
        }

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 20, H = 9, Fill = "reconstruct:#FFFFFF,48" }]);

        var colors = Changed(image, painted).Select(p => Pixel(painted, p.X, p.Y)).ToList();
        colors.ShouldNotBeEmpty();
        colors.Except([left, right]).ShouldBeEmpty();
    }

    [Fact]
    public void Paint_Reconstruct_NewSurroundings_AreNotTakenFromAnEarlierResult()
    {
        var label = new TextLabel { X = 0, Y = 0, W = 16, H = 9, Fill = "reconstruct:#FFFFFF,48" };
        var dark = Image(16, 9);
        var light = Image(16, 9);
        for (var i = 0; i < 16 * 9; i++)
        {
            Set(light, i % 16, i / 16, (90, 90, 200, 255));
        }

        Set(dark, 7, 4, (255, 255, 255, 255));
        Set(light, 7, 4, (255, 255, 255, 255));

        Pixel(LabelPainter.Paint(dark, [label]), 7, 4).ShouldBe(Plate);
        Pixel(LabelPainter.Paint(light, [label]), 7, 4).ShouldBe(((byte)90, (byte)90, (byte)200, (byte)255));
        Pixel(LabelPainter.Paint(dark, [label]), 7, 4).ShouldBe(Plate);
    }

    [Theory]
    [InlineData("UNION", "Tahoma", false, 5)]
    [InlineData("AEU", "Tahoma", false, 3)]
    [InlineData("HRL", "Tahoma", false, 3)]
    [InlineData("LOCK ON", "Arial", true, 6)]
    public void Paint_LettersDoNotTouch(string text, string font, bool bold, int letters)
    {
        // every letter of these words is one connected run of columns, so the runs count the letters
        var image = Image(80, 16);

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 80, H = 16, Text = text, Font = font, Bold = bold, Size = bold ? 9 : 10, Color = "#FFFFFF" }]);

        var columns = Changed(image, painted).Select(p => p.X).Distinct().Order().ToList();
        columns.Zip(columns.Skip(1)).Count(x => x.Second - x.First > 1).ShouldBe(letters - 1);
    }

    [Fact]
    public void Paint_WordGap_StaysWiderThanALetterGap()
    {
        var image = Image(80, 16);

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 80, H = 16, Text = "I I", Size = 10, Color = "#FFFFFF" }]);

        var columns = Changed(image, painted).Select(p => p.X).Distinct().Order().ToList();
        (columns[^1] - columns[0]).ShouldBeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public void Paint_Outline_SurroundsTheText()
    {
        var image = Image(48, 24);

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 48, H = 24, Text = "I", Size = 14, Color = "#FFFFFF", Outline = "#FF0000" }]);

        var colors = Changed(image, painted).Select(p => Pixel(painted, p.X, p.Y)).Distinct().ToList();
        colors.ShouldBe([((byte)255, (byte)255, (byte)255, (byte)255), ((byte)255, (byte)0, (byte)0, (byte)255)], ignoreOrder: true);
    }

    [Fact]
    public void Paint_LeftAlignedText_StartsLeftOfRightAlignedText()
    {
        var image = Image(64, 16);
        TextLabel Label(string align) => new() { X = 0, Y = 0, W = 64, H = 16, Text = "AB", Size = 10, Color = "#FFFFFF", Align = align };

        var left = Changed(image, LabelPainter.Paint(image, [Label("left")]));
        var right = Changed(image, LabelPainter.Paint(image, [Label("right")]));

        left.Min(p => p.X).ShouldBeLessThan(8);
        right.Max(p => p.X).ShouldBeGreaterThan(55);
    }

    [Fact]
    public void Paint_AutoColor_UsesTheBrightestFrequentColorOfTheOldText()
    {
        var image = Image(32, 16);
        for (var x = 2; x < 30; x++)
        {
            Set(image, x, 8, OldText);
        }

        var painted = LabelPainter.Paint(image, [new TextLabel { X = 0, Y = 0, W = 32, H = 16, Fill = "row:0", Text = "II", Size = 12 }]);

        Changed(image, painted).Select(p => Pixel(painted, p.X, p.Y)).ShouldContain(OldText);
    }

    [Fact]
    public void Paint_LabelOutsideTheImage_IsIgnored()
    {
        var image = Image(16, 16);

        LabelPainter.Paint(image, [new TextLabel { X = 40, Y = 40, W = 8, H = 8, Fill = "clear", Text = "A" }]).Pixels.ShouldBe(image.Pixels);
    }

    private static RgbaImage Image(int width, int height)
    {
        var image = new RgbaImage(width, height, new byte[width * height * 4]);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                Set(image, x, y, Plate);
            }
        }

        return image;
    }

    private static List<(int X, int Y)> Changed(RgbaImage a, RgbaImage b) =>
        Enumerable.Range(0, a.Width * a.Height).Where(i => !a.Pixels.AsSpan(i * 4, 4).SequenceEqual(b.Pixels.AsSpan(i * 4, 4)))
            .Select(i => (i % a.Width, i / a.Width)).ToList();

    private static (byte, byte, byte, byte) Pixel(RgbaImage image, int x, int y)
    {
        var p = (y * image.Width + x) * 4;
        return (image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2], image.Pixels[p + 3]);
    }

    private static void Set(RgbaImage image, int x, int y, (byte R, byte G, byte B, byte A) color)
    {
        var p = (y * image.Width + x) * 4;
        (image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2], image.Pixels[p + 3]) = color;
    }
}
