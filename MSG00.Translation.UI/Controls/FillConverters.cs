using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace MSG00.Translation.UI.Controls
{
    /// <summary>the color of a <see cref="Application.Features.Graphics.TextLabel.Fill"/> "color:#RRGGBB" as brush, transparent otherwise</summary>
    public class FillColorBrushConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is string fill && fill.StartsWith("color:") && Color.TryParse(fill[6..].Trim(), out var color)
                ? new SolidColorBrush(color)
                : Brushes.Transparent;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>what a fill other than a color does, e.g. "copies column 60" (fills loaded with Auto or from a label file)</summary>
    public class FillDescriptionConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is not string fill)
            {
                return string.Empty;
            }

            var argument = fill.Contains(':') ? fill[(fill.IndexOf(':') + 1)..] : string.Empty;
            return fill.Split(':')[0] switch
            {
                "none" => "No fill: the old text stays.",
                "col" => $"Copies column {argument} into every row (a clean column next to the text). Pick a color to fill with one color instead.",
                "row" => $"Copies row {argument} into every column. Pick a color to fill with one color instead.",
                "rect" => $"Copies the area at {argument}. Pick a color to fill with one color instead.",
                "lerp" => $"Gradient between columns {argument.Replace(",", " and ")}. Pick a color to fill with one color instead.",
                "clear" => "Makes the area transparent. Pick a color to fill with one color instead.",
                "reconstruct" => Reconstruct(fill),
                _ => string.Empty,
            };
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();

        private static string Reconstruct(string fill)
        {
            var (colors, _) = Application.Features.Graphics.TextLabel.ParseReconstruct(fill);
            var which = colors.Count == 0 ? "the brightest frequent color" : string.Join(", ", colors);
            return $"Reconstructs the pixels of the old text ({which}) from the pixels around them. "
                + "Click Reconstruct again and a pixel of a remaining color (outline, shadow) to add it.";
        }
    }
}
