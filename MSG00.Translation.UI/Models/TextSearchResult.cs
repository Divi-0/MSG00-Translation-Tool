using MSG00.Translation.Application.Features.Rom;

namespace MSG00.Translation.UI.Models;

/// <summary>
/// A text of the ROM found by the text search; <see cref="Index"/> is its position in the editor's
/// <see cref="ViewModels.ITextSearchable.SearchableTexts"/>.
/// </summary>
public sealed record TextSearchResult(RomFile File, int Index, string Label, string Text, string Original)
{
    public string Header => $"{File.Name} · {Label}";

    /// <summary>the translation in one line, followed by the Japanese text when it differs</summary>
    public string Preview => Original.Length == 0 || Original == Text
        ? OneLine(Text)
        : $"{OneLine(Text)}  ←  {OneLine(Original)}";

    private static string OneLine(string text) => text.Replace("\r", string.Empty).Replace('\n', ' ');
}
