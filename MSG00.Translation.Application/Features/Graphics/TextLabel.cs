using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using MSG00.Translation.Application.Features.Csvb;

namespace MSG00.Translation.Application.Features.Graphics;

/// <summary>
/// A text painted onto a background or sprite cell: the old text in the area is removed (<see cref="Fill"/>), then the
/// new text is drawn (<see cref="LabelPainter"/>). See docs/graphics/README.md.
/// </summary>
public sealed class TextLabel : NotifyBase
{
    /// <summary>fill modes, see <see cref="Fill"/></summary>
    public static readonly IReadOnlyList<string> FillModes = ["none", "col", "row", "rect", "color", "lerp", "clear", "reconstruct"];

    /// <summary>values of <see cref="Align"/></summary>
    public static readonly IReadOnlyList<string> Alignments = ["left", "center", "right"];

    private int _x;
    private int _y;
    private int _w = 32;
    private int _h = 12;
    private string _text = string.Empty;
    private string _fill = "none";
    private string _color = "auto";
    private string _align = "center";
    private float _size = 9;
    private string _font = "Tahoma";
    private bool _bold;
    private bool _italic;
    private string? _outline;
    private string? _shadow;
    private int? _textX;
    private int _dy;
    private bool _smooth;
    private float _spacing;

    public int X { get => _x; set => SetProperty(ref _x, value); }

    public int Y { get => _y; set => SetProperty(ref _y, value); }

    public int W { get => _w; set => SetProperty(ref _w, Math.Max(1, value)); }

    public int H { get => _h; set => SetProperty(ref _h, Math.Max(1, value)); }

    /// <summary>"\n" starts a new line; empty = only remove the old text</summary>
    public string Text { get => _text; set => SetProperty(ref _text, value ?? string.Empty); }

    /// <summary>
    /// how the old text is removed from the area: "col:X" (copy column X per row), "row:Y" (copy row Y per column),
    /// "rect:X,Y" (copy the same-size area from X,Y), "color:#RRGGBB", "lerp:X0,X1" (per row a gradient between two
    /// clean columns), "clear" (transparent), "reconstruct:#RRGGBB,...,tolerance" (recalculate only the pixels of the old
    /// text from their surroundings, see <see cref="LabelPainter.Reconstruct"/>), "none"
    /// </summary>
    public string Fill
    {
        get => _fill;
        set
        {
            if (SetProperty(ref _fill, string.IsNullOrWhiteSpace(value) ? "none" : value))
            {
                RaisePropertyChanged(nameof(FillMode));
                RaisePropertyChanged(nameof(FillValue));
                RaisePropertyChanged(nameof(ReconstructColors));
                RaisePropertyChanged(nameof(ReconstructTolerance));
            }
        }
    }

    /// <summary>the part of <see cref="Fill"/> before ':'</summary>
    [JsonIgnore]
    public string FillMode
    {
        get => Fill.Split(':')[0];
        set => Fill = value is "none" or "clear" ? value : $"{value}:{FillValue}";
    }

    /// <summary>the part of <see cref="Fill"/> after ':' (column, row, position, color)</summary>
    [JsonIgnore]
    public string FillValue
    {
        get => Fill.Contains(':') ? Fill[(Fill.IndexOf(':') + 1)..] : string.Empty;
        set => Fill = FillMode is "none" or "clear" ? FillMode : $"{FillMode}:{value}";
    }

    /// <summary>"reconstruct": the colors of the old text ("#RRGGBB"; none = the brightest frequent color of the area)</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ReconstructColors => FillMode == "reconstruct" ? ParseReconstruct(Fill).Colors : [];

    /// <summary>"reconstruct": largest difference of R, G or B for a pixel to count as old text</summary>
    [JsonIgnore]
    public int ReconstructTolerance
    {
        get => ParseReconstruct(Fill).Tolerance;
        set => Fill = FormatReconstruct(ReconstructColors, Math.Clamp(value, 0, 255));
    }

    /// <summary>switches the fill to "reconstruct" with this text color; when it already reconstructs, the color is added</summary>
    public void AddReconstructColor(string color) => Fill = FillMode == "reconstruct"
        ? FormatReconstruct(ReconstructColors.Append(color).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), ReconstructTolerance)
        : FormatReconstruct([color], LabelPainter.DefaultReconstructTolerance);

    /// <summary>"reconstruct:#FFFFFF,#202020,48" → the colors and the tolerance (default when no number is given)</summary>
    public static (IReadOnlyList<string> Colors, int Tolerance) ParseReconstruct(string fill)
    {
        var values = fill.Contains(':') ? fill[(fill.IndexOf(':') + 1)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
        var tolerance = values.Select(x => int.TryParse(x, out var n) ? n : (int?)null).LastOrDefault(x => x != null) ?? LabelPainter.DefaultReconstructTolerance;
        return (values.Where(x => x.StartsWith('#')).ToList(), tolerance);
    }

    private static string FormatReconstruct(IEnumerable<string> colors, int tolerance) =>
        "reconstruct:" + string.Join(",", colors.Append(tolerance.ToString()));

    /// <summary>"#RRGGBB" or "auto" (brightest frequent color of the old text)</summary>
    public string Color { get => _color; set => SetProperty(ref _color, string.IsNullOrWhiteSpace(value) ? "auto" : value); }

    /// <summary>left, center or right inside the area (<see cref="TextX"/> overrides it)</summary>
    public string Align { get => _align; set => SetProperty(ref _align, value ?? "center"); }

    /// <summary>font size in pixels</summary>
    public float Size { get => _size; set => SetProperty(ref _size, Math.Max(1, value)); }

    public string Font { get => _font; set => SetProperty(ref _font, value ?? "Tahoma"); }

    public bool Bold { get => _bold; set => SetProperty(ref _bold, value); }

    public bool Italic { get => _italic; set => SetProperty(ref _italic, value); }

    /// <summary>"#RRGGBB" of a 1 px outline, or null</summary>
    public string? Outline { get => _outline; set => SetProperty(ref _outline, string.IsNullOrWhiteSpace(value) ? null : value); }

    /// <summary>"#RRGGBB" of a shadow 1 px right and down, or null</summary>
    public string? Shadow { get => _shadow; set => SetProperty(ref _shadow, string.IsNullOrWhiteSpace(value) ? null : value); }

    /// <summary>x of the text start in the image, instead of <see cref="Align"/></summary>
    public int? TextX { get => _textX; set => SetProperty(ref _textX, value); }

    /// <summary>moves the text down (or up) from the vertical center</summary>
    public int DY { get => _dy; set => SetProperty(ref _dy, value); }

    /// <summary>anti-aliased text; off: crisp pixels like the game's own text</summary>
    public bool Smooth { get => _smooth; set => SetProperty(ref _smooth, value); }

    /// <summary>extra pixels between letters (may be negative)</summary>
    public float Spacing { get => _spacing; set => SetProperty(ref _spacing, value); }

    /// <summary>a new label with the same settings (no event subscribers)</summary>
    public TextLabel Copy() => new()
    {
        X = X, Y = Y, W = W, H = H, Text = Text, Fill = Fill, Color = Color, Align = Align, Size = Size, Font = Font, Bold = Bold,
        Italic = Italic, Outline = Outline, Shadow = Shadow, TextX = TextX, DY = DY, Smooth = Smooth, Spacing = Spacing,
    };
}

/// <summary>the text labels of one background or sprite cell</summary>
public sealed class LabelLayout
{
    /// <summary>archive name without extension, e.g. "Briefing" (2D/Briefing.narc)</summary>
    public string? Archive { get; set; }

    /// <summary>background name ("Briefing2_2B_BG") or sprite set and cell ("Pilot_Select01#121")</summary>
    public required string Item { get; set; }

    /// <summary>the same picture in other archives, as "archive__item"</summary>
    public List<string>? Also { get; set; }

    /// <summary>keep changes on sprite tiles used more than once in the cell (only when the other uses are hidden)</summary>
    public bool AllowShared { get; set; }

    public List<TextLabel> Labels { get; set; } = [];

    public bool Matches(string archive, string item) =>
        (Archive == null || Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)) && Item == item
        || Also?.Contains($"{archive}__{item}", StringComparer.OrdinalIgnoreCase) == true;
}

/// <summary>JSON files of <see cref="LabelLayout"/>s and the layouts of the English test images shipped with the tool</summary>
public static class LabelLayouts
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    private static readonly Lazy<IReadOnlyList<LabelLayout>> BuiltIn = new(() =>
    {
        using var stream = typeof(LabelLayouts).Assembly.GetManifestResourceStream("MSG00.Translation.Application.Features.Graphics.LabelPresets.json")!;
        return Read(stream);
    });

    /// <summary>English layouts (Features/Graphics/LabelPresets.json)</summary>
    public static IReadOnlyList<LabelLayout> Presets => BuiltIn.Value;

    /// <summary>text of the labels from <see cref="FindPreset"/>, one per line</summary>
    public const string Placeholder = "TEXT";

    /// <returns>
    /// a copy of the built-in layout (areas, fills, fonts, colors), or null. The texts are replaced by
    /// <see cref="Placeholder"/> (one per line; labels without text stay empty), the translation is up to the user.
    /// </returns>
    public static LabelLayout? FindPreset(string archive, string item) =>
        Presets.FirstOrDefault(x => x.Matches(archive, item)) is { } preset
            ? new LabelLayout { Archive = archive, Item = item, AllowShared = preset.AllowShared, Labels = preset.Labels.Select(WithPlaceholder).ToList() }
            : null;

    private static TextLabel WithPlaceholder(TextLabel label)
    {
        var copy = label.Copy();
        copy.Text = string.Join("\n", copy.Text.Split('\n').Select(WithPlaceholder));
        return copy;
    }

    /// <summary>keeps symbols around the text with their spaces (the squares of "■  SITUATION FORECAST  ■")</summary>
    private static string WithPlaceholder(string line)
    {
        static bool IsDecoration(char c) => char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) is UnicodeCategory.OtherSymbol or UnicodeCategory.MathSymbol;

        if (line.Length == 0 || line.All(IsDecoration))
        {
            return line;
        }

        var start = line.TakeWhile(IsDecoration).Count();
        var end = line.Reverse().TakeWhile(IsDecoration).Count();
        return line[..start] + Placeholder + line[^end..];
    }

    public static IReadOnlyList<LabelLayout> Read(Stream stream) => JsonSerializer.Deserialize<List<LabelLayout>>(stream, Options) ?? [];

    public static void Write(Stream stream, IEnumerable<LabelLayout> layouts) => JsonSerializer.Serialize(stream, layouts.ToList(), Options);
}
