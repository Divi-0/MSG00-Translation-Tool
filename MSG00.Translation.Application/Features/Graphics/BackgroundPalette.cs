
namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// A new palette for an 8-bit background, made from the colors of the image to import: median cut on the visible pixels
/// (top 192 rows) in DS colors (5 bits per channel), then refined with k-means. Color 0 (transparent, the backdrop) stays;
/// the palette keeps its number of colors.
/// Other layers of the same screen may use colors of the BG palette, so a new palette has to be checked in the game.
/// </summary>
public static class BackgroundPalette
{
    private const int Iterations = 8;

    /// <summary>4-bit backgrounds choose one of 16 sub-palettes per tile; a new palette is only made for 8-bit ones</summary>
    public static bool CanCreate(Background background) => background.BitsPerPixel == 8 && background.Colors.Count > 1;

    /// <returns>the colors for <see cref="Background.Colors"/></returns>
    public static IReadOnlyList<Rgb> Create(Background background, RgbaImage image)
    {
        if (!CanCreate(background))
        {
            throw new InvalidOperationException("A new palette can only be made for 8-bit (256 color) backgrounds.");
        }

        var colors = Histogram(image);
        var result = background.Colors.ToList();
        if (colors.Count == 0)
        {
            return result;
        }

        var centers = KMeans(colors, MedianCut(colors, result.Count - 1));
        for (var i = 0; i < centers.Count; i++)
        {
            result[1 + i] = new Rgb(NitroFile.To8Bit(centers[i].R), NitroFile.To8Bit(centers[i].G), NitroFile.To8Bit(centers[i].B));
        }

        return result;
    }

    /// <summary>a 5-bit DS color and how many visible opaque pixels have it</summary>
    private readonly record struct Entry(int R, int G, int B, int Count)
    {
        public int Channel(int axis) => axis switch { 0 => R, 1 => G, _ => B };
    }

    private readonly record struct Center(int R, int G, int B);

    private static List<Entry> Histogram(RgbaImage image)
    {
        var counts = new Dictionary<int, int>();
        var rows = Math.Min(image.Height, BackgroundImage.ScreenHeight);
        for (var p = 0; p < rows * image.Width * 4; p += 4)
        {
            if (image.Pixels[p + 3] >= 128)
            {
                var key = image.Pixels[p] >> 3 << 10 | image.Pixels[p + 1] >> 3 << 5 | image.Pixels[p + 2] >> 3;
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        return counts.Select(x => new Entry(x.Key >> 10, x.Key >> 5 & 31, x.Key & 31, x.Value)).ToList();
    }

    /// <summary>splits the box with the most pixels × widest channel at the pixel median of that channel until there are <paramref name="count"/> boxes</summary>
    private static List<Center> MedianCut(List<Entry> colors, int count)
    {
        var boxes = new List<List<Entry>> { colors };
        while (boxes.Count < count)
        {
            var (box, axis, score) = (-1, 0, 0L);
            for (var i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Count < 2)
                {
                    continue;
                }

                var population = boxes[i].Sum(x => (long)x.Count);
                for (var a = 0; a < 3; a++)
                {
                    var range = boxes[i].Max(x => x.Channel(a)) - boxes[i].Min(x => x.Channel(a));
                    if (population * range > score)
                    {
                        (box, axis, score) = (i, a, population * range);
                    }
                }
            }

            if (box < 0)
            {
                break;
            }

            var sorted = boxes[box].OrderBy(x => x.Channel(axis)).ToList();
            var half = sorted.Sum(x => (long)x.Count) / 2;
            var split = 1;
            for (long sum = sorted[0].Count; split < sorted.Count - 1 && sum < half; split++)
            {
                sum += sorted[split].Count;
            }

            boxes[box] = sorted[..split];
            boxes.Add(sorted[split..]);
        }

        return boxes.Select(Mean).ToList();
    }

    /// <summary>moves every center to the mean of the colors nearest to it (Lloyd's algorithm)</summary>
    private static List<Center> KMeans(List<Entry> colors, List<Center> centers)
    {
        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            var clusters = centers.Select(_ => new List<Entry>()).ToArray();
            var shown = centers.Select(c => (R: NitroFile.To8Bit(c.R), G: NitroFile.To8Bit(c.G), B: NitroFile.To8Bit(c.B))).ToArray();
            foreach (var color in colors)
            {
                var (r, g, b) = (NitroFile.To8Bit(color.R), NitroFile.To8Bit(color.G), NitroFile.To8Bit(color.B));
                var best = (Index: 0, Distance: int.MaxValue);
                for (var i = 0; i < shown.Length; i++)
                {
                    var distance = BackgroundImage.ColorDistance(r, g, b, shown[i].R, shown[i].G, shown[i].B);
                    if (distance < best.Distance)
                    {
                        best = (i, distance);
                    }
                }

                clusters[best.Index].Add(color);
            }

            centers = centers.Select((center, i) => clusters[i].Count == 0 ? center : Mean(clusters[i])).ToList();
        }

        return centers;
    }

    private static Center Mean(List<Entry> colors)
    {
        var total = colors.Sum(x => (long)x.Count);
        return new Center(
            (int)Math.Round(colors.Sum(x => (long)x.R * x.Count) / (double)total),
            (int)Math.Round(colors.Sum(x => (long)x.G * x.Count) / (double)total),
            (int)Math.Round(colors.Sum(x => (long)x.B * x.Count) / (double)total));
    }
}
