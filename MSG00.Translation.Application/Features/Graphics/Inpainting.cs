namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// Fills unknown pixels of an image from the pixels around them (used by "reconstruct", see <see cref="LabelPainter"/>).
/// Masks are per pixel of the whole image.
/// </summary>
internal static class Inpainting
{
    /// <summary>
    /// Smooth fill: each unknown pixel becomes the average of its four neighbors (first filled from the edge inward,
    /// then smoothed until nothing changes visibly). Gradients go on; texture is not recreated.
    /// </summary>
    public static void Smooth(RgbaImage image, bool[] unknown)
    {
        var (width, height) = (image.Width, image.Height);
        var targets = Enumerable.Range(0, width * height).Where(i => unknown[i]).ToArray();
        if (targets.Length == 0)
        {
            return;
        }

        // the unknown pixels get slots; values[slot * 4 + channel], unreached ones keep their own color
        var slot = new int[width * height];
        Array.Fill(slot, -1);
        var values = new float[targets.Length * 4];
        for (var k = 0; k < targets.Length; k++)
        {
            slot[targets[k]] = k;
            for (var c = 0; c < 4; c++)
            {
                values[k * 4 + c] = image.Pixels[targets[k] * 4 + c];
            }
        }

        var neighbors = targets.Select(i => Neighbors(i, width, height).ToArray()).ToArray();

        // start: peel from the edge inward, each pixel the average of its already known neighbors
        var known = new bool[targets.Length];
        var remaining = Enumerable.Range(0, targets.Length).ToList();
        var sum = new float[4];
        while (remaining.Count > 0)
        {
            var filled = new List<(int K, float[] Value)>();
            var next = new List<int>();
            foreach (var k in remaining)
            {
                Array.Clear(sum);
                var count = 0;
                foreach (var n in neighbors[k])
                {
                    var s = slot[n];
                    if (s >= 0 && !known[s])
                    {
                        continue;
                    }

                    for (var c = 0; c < 4; c++)
                    {
                        sum[c] += s >= 0 ? values[s * 4 + c] : image.Pixels[n * 4 + c];
                    }

                    count++;
                }

                if (count > 0)
                {
                    filled.Add((k, sum.Select(v => v / count).ToArray()));
                }
                else
                {
                    next.Add(k);
                }
            }

            if (filled.Count == 0)
            {
                break;
            }

            foreach (var (k, value) in filled)
            {
                known[k] = true;
                Array.Copy(value, 0, values, k * 4, 4);
            }

            remaining = next;
        }

        // smooth (Gauss-Seidel) until nothing changes visibly; known neighbors are summed once
        var fixedSums = new float[targets.Length * 4];
        var unknownNeighbors = new int[targets.Length][];
        for (var k = 0; k < targets.Length; k++)
        {
            foreach (var n in neighbors[k].Where(n => slot[n] < 0))
            {
                for (var c = 0; c < 4; c++)
                {
                    fixedSums[k * 4 + c] += image.Pixels[n * 4 + c];
                }
            }

            unknownNeighbors[k] = neighbors[k].Where(n => slot[n] >= 0).Select(n => slot[n]).ToArray();
        }

        for (var iteration = 0; iteration < 200; iteration++)
        {
            var largestChange = 0f;
            for (var k = 0; k < targets.Length; k++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var total = fixedSums[k * 4 + c];
                    foreach (var s in unknownNeighbors[k])
                    {
                        total += values[s * 4 + c];
                    }

                    var average = total / neighbors[k].Length;
                    largestChange = Math.Max(largestChange, Math.Abs(average - values[k * 4 + c]));
                    values[k * 4 + c] = average;
                }
            }

            if (largestChange < 0.1f)
            {
                break;
            }
        }

        for (var k = 0; k < targets.Length; k++)
        {
            var p = targets[k] * 4;
            for (var c = 0; c < 3; c++)
            {
                image.Pixels[p + c] = (byte)Math.Clamp(MathF.Round(values[k * 4 + c]), 0, 255);
            }

            image.Pixels[p + 3] = values[k * 4 + 3] >= 128 ? (byte)255 : (byte)0;
        }
    }

    /// <summary>
    /// Each filled pixel takes the nearest color that occurs within <paramref name="radius"/> px in the original
    /// (known pixels, not text) when it is at most <paramref name="tolerance"/> away (color distance). Backgrounds of
    /// the DS are made of few palette colors; this gives plates and gradients their exact colors back.
    /// </summary>
    public static void Snap(RgbaImage original, RgbaImage filled, bool[] unknown, bool[] invalidSource, int radius, int tolerance)
    {
        var (width, height) = (original.Width, original.Height);
        for (var i = 0; i < unknown.Length; i++)
        {
            if (!unknown[i])
            {
                continue;
            }

            var (x, y) = (i % width, i / width);
            var p = i * 4;
            var best = -1;
            var bestDistance = int.MaxValue;
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var (nx, ny) = (x + dx, y + dy);
                    if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                    {
                        continue;
                    }

                    var n = ny * width + nx;
                    if (unknown[n] || invalidSource[n])
                    {
                        continue;
                    }

                    var q = n * 4;
                    var distance = 0;
                    for (var c = 0; c < 3; c++)
                    {
                        var d = filled.Pixels[p + c] - original.Pixels[q + c];
                        distance += d * d;
                    }

                    if (distance < bestDistance)
                    {
                        (best, bestDistance) = (q, distance);
                    }
                }
            }

            if (best >= 0 && Math.Sqrt(bestDistance) <= tolerance)
            {
                Array.Copy(original.Pixels, best, filled.Pixels, p, 4);
            }
        }
    }

    private static IEnumerable<int> Neighbors(int i, int width, int height)
    {
        var (x, y) = (i % width, i / width);
        if (x > 0) yield return i - 1;
        if (x < width - 1) yield return i + 1;
        if (y > 0) yield return i - width;
        if (y < height - 1) yield return i + width;
    }
}
