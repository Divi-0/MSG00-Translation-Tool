using System.Globalization;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// Paints <see cref="TextLabel"/>s onto an image: removes the old text of each area, then draws the new text (SkiaSharp,
/// crisp pixels unless <see cref="TextLabel.Smooth"/>). Labels are painted in order, each on the result of the ones before.
/// The result is imported like an edited PNG. See docs/graphics/README.md.
/// </summary>
public static class LabelPainter
{
    private static readonly (int Dx, int Dy)[] OutlineOffsets = [(-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)];

    /// <summary>installed font families, sorted</summary>
    public static IReadOnlyList<string> FontFamilies { get; } = SKFontManager.Default.FontFamilies.Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <returns>a new image; <paramref name="image"/> is not changed</returns>
    public static RgbaImage Paint(RgbaImage image, IEnumerable<TextLabel> labels)
    {
        var result = new RgbaImage(image.Width, image.Height, (byte[])image.Pixels.Clone());
        foreach (var label in labels)
        {
            Paint(result, label);
        }

        return result;
    }

    private static void Paint(RgbaImage image, TextLabel label)
    {
        var area = SKRectI.Intersect(SKRectI.Create(label.X, label.Y, label.W, label.H), SKRectI.Create(image.Width, image.Height));
        if (area.IsEmpty)
        {
            return;
        }

        var color = label.Color == "auto" ? TextColor(image, area) : ParseColor(label.Color) ?? SKColors.White;
        RemoveText(image, area, label.Fill);
        if (label.Text.Length > 0)
        {
            DrawText(image, area, label, color);
        }
    }

    /// <summary>default of the color tolerance of "reconstruct" (largest difference of R, G or B)</summary>
    public const int DefaultReconstructTolerance = 48;

    /// <summary>
    /// pixels around the letters that differ from the reconstruction by at most this (largest R, G or B difference)
    /// are background and stay; more different ones are the letters' edge (shadow, outline, anti-aliasing)
    /// </summary>
    private const int ReconstructEdgeTolerance = 64;

    /// <summary>
    /// a direction (e.g. down right) in which at least this share of the letter pixels has a noticeably different
    /// neighbor is the letters' shadow or outline: those neighbors are replaced even when they differ only a little …
    /// </summary>
    private const double ReconstructShadowShare = 0.6;

    /// <summary>… noticeably: by at least this, and by at least <see cref="ReconstructShadowBusyness"/> times the background's busyness</summary>
    private const int ReconstructShadowDifference = 16;

    private const int ReconstructShadowBusyness = 3;

    /// <summary>reconstructed pixels take the nearest color found within this many pixels around them …</summary>
    private const int ReconstructSnapRadius = 6;

    /// <summary>… when it is at most this far away (color distance)</summary>
    private const int ReconstructSnapTolerance = 32;

    /// <summary>
    /// "reconstruct": the pixels of the old text (colors within the tolerance of the given text colors, or of the
    /// brightest frequent color of the area when none are given) are calculated anew from the pixels around them;
    /// all other pixels stay.
    /// <list type="number">
    /// <item>The letters and the pixel around them are filled smoothly from their surroundings (<see cref="Inpainting.Smooth"/>).</item>
    /// <item>Pixels around the letters that look like that result are background: they keep their color. Pixels that
    /// differ a lot, or that differ noticeably in a direction where most letters have such a neighbor (a shadow or
    /// outline), are the letters' edge. The letters and their edge are then filled again with the background known.</item>
    /// <item>Each filled pixel takes the nearest color that occurs close by (<see cref="Inpainting.Snap"/>), so
    /// plates, gradients and patterns get their exact colors back instead of colors in between.</item>
    /// </list>
    /// Measured on text painted onto real backgrounds of the ROM, this has about 40% less error than the plain smooth
    /// fill and restores over 40% of the pixels exactly (see docs/graphics/README.md).
    /// </summary>
    /// <returns>how many pixels were reconstructed</returns>
    internal static int Reconstruct(RgbaImage image, SKRectI area, IReadOnlyList<SKColor> textColors, int tolerance)
    {
        if (textColors.Count == 0)
        {
            textColors = [TextColor(image, area)];
        }

        // everything happens within a few pixels of the box: work on that part of the image only
        var margin = ReconstructSnapRadius + 2;
        var crop = SKRectI.Intersect(SKRectI.Inflate(area, margin, margin), SKRectI.Create(image.Width, image.Height));
        var part = new RgbaImage(crop.Width, crop.Height, new byte[crop.Width * crop.Height * 4]);
        for (var y = 0; y < crop.Height; y++)
        {
            Array.Copy(image.Pixels, ((crop.Top + y) * image.Width + crop.Left) * 4, part.Pixels, y * crop.Width * 4, crop.Width * 4);
        }

        // the preview paints all labels again on every change; unchanged boxes take their last result
        var key = $"{crop}|{area}|{string.Join(",", textColors)}|{tolerance}";
        var input = (byte[])part.Pixels.Clone();
        (byte[] Input, byte[] Output, int Count) cached;
        lock (ReconstructCache)
        {
            ReconstructCache.TryGetValue(key, out cached);
        }

        int count;
        if (cached.Input != null && cached.Input.AsSpan().SequenceEqual(input))
        {
            cached.Output.CopyTo(part.Pixels, 0);
            count = cached.Count;
        }
        else
        {
            count = ReconstructPart(part, SKRectI.Create(area.Left - crop.Left, area.Top - crop.Top, area.Width, area.Height), textColors, tolerance);
            lock (ReconstructCache)
            {
                if (ReconstructCache.Count >= 256)
                {
                    ReconstructCache.Clear();
                }

                ReconstructCache[key] = (input, (byte[])part.Pixels.Clone(), count);
            }
        }

        for (var y = 0; y < area.Height; y++)
        {
            Array.Copy(part.Pixels, ((area.Top - crop.Top + y) * crop.Width + area.Left - crop.Left) * 4,
                image.Pixels, ((area.Top + y) * image.Width + area.Left) * 4, area.Width * 4);
        }

        return count;
    }

    /// <summary>results of <see cref="Reconstruct"/> by box and settings, with the pixels they were made from</summary>
    private static readonly Dictionary<string, (byte[] Input, byte[] Output, int Count)> ReconstructCache = new();

    /// <summary><see cref="Reconstruct"/> on the part of the image around the box</summary>
    private static int ReconstructPart(RgbaImage image, SKRectI area, IReadOnlyList<SKColor> textColors, int tolerance)
    {
        var (width, height) = (image.Width, image.Height);
        var text = TextMask(image, area, textColors, tolerance);
        if (!text.Contains(true))
        {
            return 0;
        }

        // the 1 px around the letters (their edge) inside the box
        var edge = Widen(text, width, height, 1);
        for (var i = 0; i < edge.Length; i++)
        {
            edge[i] &= !text[i] && area.Contains(i % width, i / width);
        }

        // other text near the box is not used as background for the colors
        var window = SKRectI.Intersect(SKRectI.Inflate(area, ReconstructSnapRadius, ReconstructSnapRadius), SKRectI.Create(width, height));
        var otherText = Widen(TextMask(image, window, textColors, tolerance), width, height, 1);

        RgbaImage Fill(bool[] unknown)
        {
            var result = image with { Pixels = (byte[])image.Pixels.Clone() };
            Inpainting.Smooth(result, unknown);
            Inpainting.Snap(image, result, unknown, otherText, ReconstructSnapRadius, ReconstructSnapTolerance);
            return result;
        }

        var unknown = text.Select((t, i) => t || edge[i]).ToArray();
        var filled = Fill(unknown);
        var differences = new int[edge.Length];
        for (var i = 0; i < edge.Length; i++)
        {
            if (edge[i])
            {
                differences[i] = Difference(image.Pixels, filled.Pixels, i * 4);
            }
        }

        var background = new bool[width * height];
        for (var y = window.Top; y < window.Bottom; y++)
        {
            for (var x = window.Left; x < window.Right; x++)
            {
                var i = y * width + x;
                background[i] = !text[i] && !edge[i] && !otherText[i];
            }
        }

        // the letters' edge: very different pixels, and noticeably different ones in the directions of a shadow or
        // outline; the rest is background and keeps its color
        var noticeable = Math.Max(ReconstructShadowDifference, ReconstructShadowBusyness * Busyness(image, background));
        var shadow = Shadow(text, edge, differences, width, height, noticeable);
        for (var i = 0; i < edge.Length; i++)
        {
            if (edge[i] && !shadow[i] && differences[i] <= ReconstructEdgeTolerance)
            {
                unknown[i] = false;
            }
        }

        filled = Fill(unknown);
        var count = 0;
        for (var i = 0; i < unknown.Length; i++)
        {
            if (unknown[i])
            {
                Array.Copy(filled.Pixels, i * 4, image.Pixels, i * 4, 4);
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// the pixels of the old text in <paramref name="rect"/> (whole image): the first color is the letters; further
    /// colors (outline, shadow) only count within 2 px of them, so the same color in the background is not taken for text
    /// </summary>
    private static bool[] TextMask(RgbaImage image, SKRectI rect, IReadOnlyList<SKColor> colors, int tolerance)
    {
        bool[] Matching(SKColor c)
        {
            var mask = new bool[image.Width * image.Height];
            for (var y = rect.Top; y < rect.Bottom; y++)
            {
                for (var x = rect.Left; x < rect.Right; x++)
                {
                    var p = (y * image.Width + x) * 4;
                    mask[y * image.Width + x] = image.Pixels[p + 3] >= 128
                        && Math.Max(Math.Abs(c.Red - image.Pixels[p]), Math.Max(Math.Abs(c.Green - image.Pixels[p + 1]), Math.Abs(c.Blue - image.Pixels[p + 2]))) <= tolerance;
                }
            }

            return mask;
        }

        var text = Matching(colors[0]);
        var nearLetters = Widen(text, image.Width, image.Height, 2);
        foreach (var color in colors.Skip(1))
        {
            var matching = Matching(color);
            for (var i = 0; i < text.Length; i++)
            {
                text[i] |= matching[i] && nearLetters[i];
            }
        }

        return text;
    }

    /// <summary>
    /// how busy the background is: the 75th percentile of the <see cref="Difference"/>s of neighboring background
    /// pixels (right and below); edges are rare and do not count
    /// </summary>
    private static int Busyness(RgbaImage image, bool[] background)
    {
        var differences = new List<int>();
        for (var i = 0; i < background.Length; i++)
        {
            if (!background[i])
            {
                continue;
            }

            foreach (var n in new[] { i % image.Width < image.Width - 1 ? i + 1 : -1, i + image.Width < background.Length ? i + image.Width : -1 })
            {
                if (n >= 0 && background[n])
                {
                    differences.Add(Difference(image.Pixels, image.Pixels, i * 4, n * 4));
                }
            }
        }

        differences.Sort();
        return differences.Count == 0 ? 0 : differences[(differences.Count - 1) * 3 / 4];
    }

    /// <summary>
    /// the edge pixels in the directions of a shadow or outline: where at least <see cref="ReconstructShadowShare"/>
    /// of the letter pixels have a neighbor differing by more than <paramref name="noticeable"/> from the reconstruction
    /// </summary>
    private static bool[] Shadow(bool[] text, bool[] edge, int[] differences, int width, int height, int noticeable)
    {
        var shadow = new bool[edge.Length];
        foreach (var (dx, dy) in OutlineOffsets)
        {
            var neighbors = new List<int>();
            for (var i = 0; i < text.Length; i++)
            {
                var (x, y) = (i % width + dx, i / width + dy);
                if (text[i] && x >= 0 && x < width && y >= 0 && y < height && edge[y * width + x])
                {
                    neighbors.Add(y * width + x);
                }
            }

            var different = neighbors.Where(n => differences[n] > noticeable).ToList();
            if (neighbors.Count >= 4 && different.Count >= ReconstructShadowShare * neighbors.Count)
            {
                different.ForEach(n => shadow[n] = true);
            }
        }

        return shadow;
    }

    private static int Difference(byte[] a, byte[] b, int p, int q) =>
        a[p + 3] >= 128 != b[q + 3] >= 128 ? 255 : Math.Max(Math.Abs(a[p] - b[q]), Math.Max(Math.Abs(a[p + 1] - b[q + 1]), Math.Abs(a[p + 2] - b[q + 2])));

    /// <summary>largest difference of R, G or B, 255 when only one of the pixels is transparent</summary>
    private static int Difference(byte[] a, byte[] b, int p) =>
        a[p + 3] >= 128 != b[p + 3] >= 128 ? 255 : Math.Max(Math.Abs(a[p] - b[p]), Math.Max(Math.Abs(a[p + 1] - b[p + 1]), Math.Abs(a[p + 2] - b[p + 2])));

    /// <summary>the pixels set in <paramref name="mask"/> and those within <paramref name="radius"/> px of them (8 neighbors per step)</summary>
    private static bool[] Widen(bool[] mask, int w, int h, int radius)
    {
        var result = mask;
        for (var step = 0; step < radius; step++)
        {
            var source = result;
            result = new bool[w * h];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    for (var dy = -1; dy <= 1 && !result[y * w + x]; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var (nx, ny) = (x + dx, y + dy);
                            if (nx >= 0 && nx < w && ny >= 0 && ny < h && source[ny * w + nx])
                            {
                                result[y * w + x] = true;
                                break;
                            }
                        }
                    }
                }
            }
        }

        return result;
    }

    /// <summary>fills the area as described by <see cref="TextLabel.Fill"/>; invalid values leave it as it is</summary>
    private static void RemoveText(RgbaImage image, SKRectI area, string fill)
    {
        var mode = fill.Split(':')[0];
        if (mode == "reconstruct")
        {
            var (colors, tolerance) = TextLabel.ParseReconstruct(fill);
            Reconstruct(image, area, colors.Select(x => ParseColor(x)).OfType<SKColor>().ToList(), tolerance);
            return;
        }

        var values = fill.Contains(':') ? fill[(fill.IndexOf(':') + 1)..].Split(',') : [];
        var numbers = values.Select(x => int.TryParse(x.Trim(), CultureInfo.InvariantCulture, out var n) ? n : (int?)null).ToArray();
        var source = (byte[])image.Pixels.Clone();

        Func<int, int, int>? from = mode switch
        {
            "col" when numbers is [{ } column] && column >= 0 && column < image.Width => (_, y) => y * image.Width + column,
            "row" when numbers is [{ } row] && row >= 0 && row < image.Height => (x, _) => row * image.Width + x,
            "rect" when numbers is [{ } left, { } top] => (x, y) =>
            {
                var (sx, sy) = (left + x - area.Left, top + y - area.Top);
                return sx >= 0 && sx < image.Width && sy >= 0 && sy < image.Height ? sy * image.Width + sx : y * image.Width + x;
            },
            _ => null,
        };

        var fillColor = mode == "color" && values.Length == 1 ? ParseColor(values[0]) : null;
        var lerp = mode == "lerp" && numbers is [{ } c0, { } c1] && c0 != c1 && c0 >= 0 && c1 >= 0 && c0 < image.Width && c1 < image.Width ? (c0, c1) : ((int, int)?)null;
        if (from == null && fillColor == null && lerp == null && mode != "clear")
        {
            return;
        }

        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var p = (y * image.Width + x) * 4;
                if (from != null)
                {
                    Array.Copy(source, from(x, y) * 4, image.Pixels, p, 4);
                }
                else if (fillColor is { } c)
                {
                    Set(image.Pixels, p, c.Red, c.Green, c.Blue, 255);
                }
                else if (lerp is var (l0, l1))
                {
                    // per row, blend between two clean columns (horizontal gradients)
                    var (a, b) = ((y * image.Width + l0) * 4, (y * image.Width + l1) * 4);
                    var t = (x - l0) / (float)(l1 - l0);
                    Set(image.Pixels, p, Blend(source[a], source[b], t), Blend(source[a + 1], source[b + 1], t), Blend(source[a + 2], source[b + 2], t), 255);
                }
                else
                {
                    Set(image.Pixels, p, 0, 0, 0, 0);
                }
            }
        }
    }

    private static void DrawText(RgbaImage image, SKRectI area, TextLabel label, SKColor color)
    {
        // SKCanvas draws premultiplied; the pixels are converted in and out
        using var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var pixels = (byte[])image.Pixels.Clone();
        for (var p = 0; p < pixels.Length; p += 4)
        {
            for (var c = 0; c < 3; c++)
            {
                pixels[p + c] = (byte)(pixels[p + c] * pixels[p + 3] / 255);
            }
        }

        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);

        using (var canvas = new SKCanvas(bitmap))
        using (var text = new LabelText(label))
        {
            canvas.ClipRect(area);
            var lines = label.Text.Replace("\r", string.Empty).Split('\n');
            var top = area.Top + (area.Height - text.LineHeight * lines.Length) / 2 + label.DY;
            for (var i = 0; i < lines.Length; i++)
            {
                var width = text.Measure(lines[i]);
                var x = label.TextX ?? (label.Align switch
                {
                    "left" => area.Left + 1,
                    "right" => area.Right - 1 - width,
                    _ => area.Left + (area.Width - width) / 2,
                });
                var baseline = MathF.Round(top + i * text.LineHeight + text.Ascent);
                x = MathF.Round(x);

                if (ParseColor(label.Shadow) is { } shadow)
                {
                    text.Draw(canvas, lines[i], x + 1, baseline + 1, shadow);
                }

                if (ParseColor(label.Outline) is { } outline)
                {
                    foreach (var (dx, dy) in OutlineOffsets)
                    {
                        text.Draw(canvas, lines[i], x + dx, baseline + dy, outline);
                    }
                }

                text.Draw(canvas, lines[i], x, baseline, color);
            }
        }

        Marshal.Copy(bitmap.GetPixels(), pixels, 0, pixels.Length);
        for (var p = 0; p < pixels.Length; p += 4)
        {
            var alpha = pixels[p + 3];
            for (var c = 0; c < 3; c++)
            {
                image.Pixels[p + c] = alpha == 0 ? (byte)0 : (byte)Math.Min(255, pixels[p + c] * 255 / alpha);
            }

            image.Pixels[p + 3] = alpha;
        }
    }

    /// <summary>brightest of the frequent colors in the area: text is usually lighter than its plate</summary>
    private static SKColor TextColor(RgbaImage image, SKRectI area)
    {
        var counts = new Dictionary<SKColor, int>();
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                var p = (y * image.Width + x) * 4;
                if (image.Pixels[p + 3] >= 128)
                {
                    var c = new SKColor(image.Pixels[p], image.Pixels[p + 1], image.Pixels[p + 2]);
                    counts[c] = counts.GetValueOrDefault(c) + 1;
                }
            }
        }

        var total = counts.Values.Sum();
        return counts.Where(x => x.Value >= total / 20).Select(x => x.Key).OrderByDescending(c => c.Red * 299 + c.Green * 587 + c.Blue * 114)
            .DefaultIfEmpty(SKColors.White).First();
    }

    private static SKColor? ParseColor(string? value) => value != null && SKColor.TryParse(value.Trim(), out var color) ? color.WithAlpha(255) : null;

    private static byte Blend(byte a, byte b, float t) => (byte)Math.Clamp(a + (b - a) * t, 0, 255);

    private static void Set(byte[] pixels, int p, byte r, byte g, byte b, byte a)
    {
        pixels[p] = r;
        pixels[p + 1] = g;
        pixels[p + 2] = b;
        pixels[p + 3] = a;
    }

    /// <summary>
    /// The font of a label. Characters the font does not have come from a fallback font; letters are placed one by
    /// one, so there are no ligatures (Tahoma's "fl").
    /// </summary>
    private sealed class LabelText : IDisposable
    {
        private readonly TextLabel _label;
        private readonly SKFontStyle _style;
        private readonly SKFont _font;
        private readonly Dictionary<int, SKFont> _fallbacks = new();

        public LabelText(TextLabel label)
        {
            _label = label;
            _style = new SKFontStyle(label.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
                label.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            _font = CreateFont(SKTypeface.FromFamilyName(label.Font, _style) ?? SKTypeface.Default);
            _font.GetFontMetrics(out var metrics);
            Ascent = -metrics.Ascent;
            LineHeight = _font.Spacing;
        }

        /// <summary>baseline below the top of a line</summary>
        public float Ascent { get; }

        public float LineHeight { get; }

        public float Measure(string line) => Layout(line).Width;

        public void Draw(SKCanvas canvas, string line, float x, float baseline, SKColor color)
        {
            using var paint = new SKPaint { Color = color, IsAntialias = _label.Smooth };
            foreach (var (text, font, offset) in Layout(line).Glyphs)
            {
                canvas.DrawText(text, x + offset, baseline, SKTextAlign.Left, font, paint);
            }
        }

        /// <summary>
        /// Letters at whole pixels with their hinted widths (made for this pixel size, so letters do not touch).
        /// Hinted text is wider than the font's nominal (linear) width, which GDI+ and image editors keep; to stay
        /// about as wide, whole pixels are taken from the widest gaps between the letters' ink (word gaps first),
        /// never closing a gap below 1 px.
        /// </summary>
        private (List<(string Text, SKFont Font, float Offset)> Glyphs, float Width) Layout(string line)
        {
            var glyphs = line.EnumerateRunes().Select(rune => (Text: rune.ToString(), Font: FontFor(rune.Value))).ToList();
            var offsets = new float[glyphs.Count];
            var ink = new SKRect[glyphs.Count];
            var x = 0f;
            for (var i = 0; i < glyphs.Count; i++)
            {
                offsets[i] = x;
                glyphs[i].Font.MeasureText(glyphs[i].Text, out ink[i]);
                x += glyphs[i].Font.MeasureText(glyphs[i].Text) + (i < glyphs.Count - 1 ? _label.Spacing : 0);
            }

            // gaps between visible letters: 1 px at least; a gap with spaces (word gap) keeps the nominal width of
            // one space, rounded (as GDI+ does)
            var visible = Enumerable.Range(0, glyphs.Count).Where(i => !ink[i].IsEmpty).ToList();
            float Gap(int k) => offsets[visible[k + 1]] + ink[visible[k + 1]].Left - (offsets[visible[k]] + ink[visible[k]].Right);
            var minimum = Enumerable.Range(0, Math.Max(0, visible.Count - 1))
                .Select(k => visible[k + 1] - visible[k] > 1
                    ? Math.Max(2, MathF.Floor(Linear(glyphs[visible[k] + 1].Font, glyphs[visible[k] + 1].Text) + 0.5f))
                    : 1)
                .ToArray();

            var nominal = glyphs.Sum(g => Linear(g.Font, g.Text)) + _label.Spacing * Math.Max(0, glyphs.Count - 1);
            for (var remove = (int)MathF.Round(x - nominal); remove > 0 && visible.Count > 1; remove--)
            {
                var widest = Enumerable.Range(0, visible.Count - 1).MaxBy(k => Gap(k) - minimum[k]);
                if (Gap(widest) - minimum[widest] < 1)
                {
                    break;
                }

                for (var i = visible[widest + 1]; i < glyphs.Count; i++)
                {
                    offsets[i] -= 1;
                }

                x -= 1;
            }

            return (glyphs.Select((g, i) => (g.Text, g.Font, MathF.Round(offsets[i]))).ToList(), MathF.Round(x));
        }

        private static float Linear(SKFont font, string text)
        {
            font.LinearMetrics = true;
            var width = font.MeasureText(text);
            font.LinearMetrics = false;
            return width;
        }

        private SKFont FontFor(int codepoint)
        {
            if (_font.ContainsGlyph(codepoint))
            {
                return _font;
            }

            if (!_fallbacks.TryGetValue(codepoint, out var font))
            {
                var typeface = SKFontManager.Default.MatchCharacter(_label.Font, _style, null, codepoint);
                font = typeface == null ? _font : CreateFont(typeface);
                _fallbacks[codepoint] = font;
            }

            return font;
        }

        private SKFont CreateFont(SKTypeface typeface) => new(typeface, _label.Size)
        {
            Edging = _label.Smooth ? SKFontEdging.Antialias : SKFontEdging.Alias,
            Hinting = SKFontHinting.Normal,
            Subpixel = false,
            // fonts without a bold or italic face get a synthetic one
            Embolden = _label.Bold && typeface.FontWeight < (int)SKFontStyleWeight.SemiBold,
            SkewX = _label.Italic && typeface.FontSlant == SKFontStyleSlant.Upright ? -0.2f : 0,
        };

        public void Dispose()
        {
            foreach (var font in _fallbacks.Values.Append(_font).Distinct())
            {
                font.Dispose();
            }
        }
    }
}
