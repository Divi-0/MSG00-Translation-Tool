namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// Best colors for a set of pixels: median cut in DS colors (5 bits per channel), then refined with k-means using the
/// "redmean" distance. Used for new background (<see cref="BackgroundPalette"/>) and sprite (<see cref="SpritePalette"/>) palettes.
/// </summary>
internal static class PaletteQuantizer
{
    private const int Iterations = 8;

    /// <summary>counts one opaque pixel; the key is its 5-bit DS color</summary>
    public static void Add(Dictionary<int, int> counts, byte r, byte g, byte b)
    {
        var key = r >> 3 << 10 | g >> 3 << 5 | b >> 3;
        counts[key] = counts.GetValueOrDefault(key) + 1;
    }

    /// <returns>at most <paramref name="count"/> colors (fewer when the pixels have fewer different colors)</returns>
    public static List<Rgb> Create(Dictionary<int, int> counts, int count)
    {
        var colors = counts.Select(x => new Entry(x.Key >> 10, x.Key >> 5 & 31, x.Key & 31, x.Value)).ToList();
        if (colors.Count == 0 || count < 1)
        {
            return [];
        }

        return KMeans(colors, MedianCut(colors, count))
            .Select(c => new Rgb(NitroFile.To8Bit(c.R), NitroFile.To8Bit(c.G), NitroFile.To8Bit(c.B)))
            .ToList();
    }

    /// <summary>a 5-bit DS color and how many pixels have it</summary>
    private readonly record struct Entry(int R, int G, int B, int Count)
    {
        public int Channel(int axis) => axis switch { 0 => R, 1 => G, _ => B };
    }

    private readonly record struct Center(int R, int G, int B);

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
