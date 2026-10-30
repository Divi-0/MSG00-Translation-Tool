using System.Collections.Generic;

namespace MSG00.Translation.UI.ViewModels;

/// <summary>one translatable text of an editor, found by the text search of the ROM browser</summary>
/// <param name="Row">the editor row holding the text, scrolled into view when the search result is opened</param>
/// <param name="Original">the Japanese text when the editor keeps it, otherwise empty</param>
public sealed record SearchableText(object Row, string Label, string Text, string Original);

/// <summary>an editor whose texts the text search of the ROM browser finds</summary>
public interface ITextSearchable
{
    /// <summary>in the order of the editor rows; a search result refers to its text by this index</summary>
    IEnumerable<SearchableText> SearchableTexts { get; }
}

/// <param name="Row">the editor row to scroll to</param>
/// <param name="Query">selected in the text box of the row when it is found there</param>
public sealed record TextReveal(object Row, string Query);
