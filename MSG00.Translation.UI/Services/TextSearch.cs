using System.Collections.Generic;
using System.Globalization;
using MSG00.Translation.UI.Models;

namespace MSG00.Translation.UI.Services;

/// <summary>
/// Finds texts of the ROM: ignores case, full-/half-width and hiragana/katakana, and line breaks inside the text,
/// so a sentence wrapped over two lines is still found.
/// </summary>
public static class TextSearch
{
    private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;

    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    public static bool Matches(TextSearchResult text, string query)
        => Contains(text.Text, query) || Contains(text.Original, query);

    public static List<TextSearchResult> Find(IEnumerable<TextSearchResult> texts, string query, int maxResults)
    {
        var results = new List<TextSearchResult>();
        foreach (var text in texts)
        {
            if (Matches(text, query))
            {
                results.Add(text);
                if (results.Count >= maxResults)
                {
                    break;
                }
            }
        }

        return results;
    }

    /// <returns>position of the query in the text, -1 when it is not there; line breaks count</returns>
    public static int IndexOf(string text, string query, out int matchLength) => Compare.IndexOf(text, query, Options, out matchLength);

    private static bool Contains(string text, string query)
        => text.Length > 0 && Compare.IndexOf(RemoveLineBreaks(text), RemoveLineBreaks(query), Options) >= 0;

    private static string RemoveLineBreaks(string text) => text.Replace("\r", string.Empty).Replace("\n", string.Empty);
}
