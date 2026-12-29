using MSG00.Translation.Application.Features.Font;

namespace MSG00.Translation.Application.Tests.Features.Font;

public class LetterSpacingTests
{
    private readonly byte[] _data = NitroFontBuilder.Build();
    private readonly NitroFont _font;

    public LetterSpacingTests()
    {
        _font = new NitroFont(_data, 0);
    }

    [Theory]
    [InlineData(1, 1, 2)]
    [InlineData(2, 1, 3)]
    [InlineData(3, 2, 4)]
    [InlineData(4, 2, 5)]
    public void Apply_NarrowLetter_HasTheSpaceAround(int spacing, int left, int advance)
    {
        LetterSpacing.Apply(_font, spacing, []);

        _font.WidthsOf('i').ShouldBe(new GlyphWidths(left, 1, advance));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Apply_NoCharacterGetsWider(int spacing)
    {
        var before = _font.Codes.ToDictionary(x => x, _font.AdvanceOf);

        LetterSpacing.Apply(_font, spacing, CharacterTable.Slots);

        before.ShouldAllBe(x => _font.AdvanceOf(x.Key) <= x.Value);
    }

    [Fact]
    public void Apply_WideLettersDigitsAndFullWidthCharacters_StayAsTheyAre()
    {
        int[] codes = ['A', 'O', 'a', '1', 0xA1, .. NitroFontBuilder.TwoByteCodes];
        var before = codes.Select(_font.WidthsOf).ToList();

        LetterSpacing.Apply(_font, 1, []);

        codes.Select(_font.WidthsOf).ShouldBe(before);
    }

    [Fact]
    public void Apply_Blank_GetsNarrower_ButStaysWiderThanTheSpaceBetweenLetters()
    {
        LetterSpacing.Apply(_font, 1, []);

        _font.AdvanceOf(' ').ShouldBe(3);
    }

    [Fact]
    public void Apply_ExtraCharacters_OnlyTheGivenSlots()
    {
        LetterSpacing.Apply(_font, 1, [0xAA]);

        _font.AdvanceOf(0xAA).ShouldBe(_font.WidthsOf(0xAA).Width + 1);
        _font.AdvanceOf(0xAF).ShouldBe(6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Remove_RestoresTheOriginalFont(int spacing)
    {
        var original = _data.ToArray();
        LetterSpacing.Apply(_font, spacing, CharacterTable.Slots);
        LetterSpacing.Read(new NitroFont(_data, 0)).ShouldBe(spacing);

        LetterSpacing.Remove(new NitroFont(_data, 0));

        _data.ShouldBe(original);
        LetterSpacing.Read(_font).ShouldBeNull();
    }

    [Fact]
    public void Remove_OriginalFont_ChangesNothing()
    {
        var original = _data.ToArray();

        LetterSpacing.Remove(_font);

        _data.ShouldBe(original);
    }

    [Fact]
    public void Apply_KeepsTheCharacterTable()
    {
        var table = CharacterTable.Slots.Select((slot, i) => (slot, character: (char)('Ā' + i))).ToDictionary(x => x.slot, x => x.character);
        _font.WriteSpareBytes(new CharacterTable(table).ToBytes());

        LetterSpacing.Apply(_font, 1, table.Keys);

        CharacterTable.FromBytes(_font.ReadSpareBytes).Characters.ShouldBe(table);
        LetterSpacing.Read(_font).ShouldBe(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Apply_OutOfRange_Throws(int spacing)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => LetterSpacing.Apply(_font, spacing, []));
    }
}