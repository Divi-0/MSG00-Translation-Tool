using System.Text;
using MSG00.Translation.Application.Features.Graphics;

namespace MSG00.Translation.Application.Tests.Features.Graphics;

public class TextLabelTests
{
    [Theory]
    [InlineData("col:13", "col", "13")]
    [InlineData("rect:4,5", "rect", "4,5")]
    [InlineData("clear", "clear", "")]
    [InlineData("none", "none", "")]
    public void FillModeAndValue_SplitFill(string fill, string mode, string value)
    {
        var label = new TextLabel { Fill = fill };

        label.FillMode.ShouldBe(mode);
        label.FillValue.ShouldBe(value);
    }

    [Fact]
    public void FillMode_KeepsTheValue()
    {
        var label = new TextLabel { Fill = "col:13" };

        label.FillMode = "row";
        label.Fill.ShouldBe("row:13");

        label.FillMode = "clear";
        label.Fill.ShouldBe("clear");

        label.FillMode = "col";
        label.FillValue = "7";
        label.Fill.ShouldBe("col:7");
    }

    [Fact]
    public void AddReconstructColor_StartsReconstructAndAddsFurtherColors()
    {
        var label = new TextLabel { Fill = "col:13" };

        label.AddReconstructColor("#FFFFFF");
        label.Fill.ShouldBe("reconstruct:#FFFFFF,48");

        label.ReconstructTolerance = 30;
        label.AddReconstructColor("#000000");
        label.AddReconstructColor("#ffffff");
        label.Fill.ShouldBe("reconstruct:#FFFFFF,#000000,30");
        label.ReconstructColors.ShouldBe(["#FFFFFF", "#000000"]);
    }

    [Theory]
    [InlineData("reconstruct", 0, 48)]
    [InlineData("reconstruct:#FFFFFF", 1, 48)]
    [InlineData("reconstruct:#FFFFFF,#000000,20", 2, 20)]
    public void ParseReconstruct(string fill, int colors, int tolerance)
    {
        var parsed = TextLabel.ParseReconstruct(fill);

        (parsed.Colors.Count, parsed.Tolerance).ShouldBe((colors, tolerance));
    }

    [Fact]
    public void Copy_HasTheSameSettingsButNoSubscribers()
    {
        var label = new TextLabel { X = 1, Y = 2, W = 3, H = 4, Text = "A", Fill = "col:1", Font = "Arial", Bold = true, Outline = "#000000", TextX = 9, Spacing = -1 };
        var raised = 0;
        label.PropertyChanged += (_, _) => raised++;

        var copy = label.Copy();
        copy.Text = "B";

        raised.ShouldBe(0);
        (copy.X, copy.Y, copy.W, copy.H, copy.Fill, copy.Font, copy.Bold, copy.Outline, copy.TextX, copy.Spacing)
            .ShouldBe((1, 2, 3, 4, "col:1", "Arial", true, "#000000", (int?)9, -1f));
    }

    [Fact]
    public void Layouts_WriteAndRead_KeepEverything()
    {
        var layout = new LabelLayout
        {
            Archive = "Briefing", Item = "KEY_OBJ#1", AllowShared = true,
            Labels = [new TextLabel { X = 5, Y = 6, W = 30, H = 12, Text = "LOCK ON\nTARGET", Fill = "clear", Size = 9.5f, Italic = true, Shadow = "#202020", DY = -1, Smooth = true }],
        };
        using var stream = new MemoryStream();

        LabelLayouts.Write(stream, [layout]);
        stream.Position = 0;
        var read = LabelLayouts.Read(stream).ShouldHaveSingleItem();

        (read.Archive, read.Item, read.AllowShared).ShouldBe(("Briefing", "KEY_OBJ#1", true));
        var label = read.Labels.ShouldHaveSingleItem();
        (label.X, label.Y, label.W, label.H, label.Text, label.Fill, label.Size, label.Italic, label.Shadow, label.DY, label.Smooth)
            .ShouldBe((5, 6, 30, 12, "LOCK ON\nTARGET", "clear", 9.5f, true, "#202020", -1, true));
        Encoding.UTF8.GetString(stream.ToArray()).ShouldNotContain("fillMode");
    }

    [Fact]
    public void Layouts_Read_AcceptsCommentsAndDefaults()
    {
        var json = """
            [
              // comment
              { "archive": "Result", "item": "Result_Plate00#9", "labels": [ { "x": 1, "y": 2, "w": 3, "h": 4, "text": "A: NEXT" } ] },
            ]
            """;

        var label = LabelLayouts.Read(new MemoryStream(Encoding.UTF8.GetBytes(json))).ShouldHaveSingleItem().Labels.ShouldHaveSingleItem();

        (label.Fill, label.Color, label.Align, label.Font, label.Size).ShouldBe(("none", "auto", "center", "Tahoma", 9f));
    }

    [Fact]
    public void Matches_ItemOfTheArchiveOrAlsoEntries()
    {
        var layout = new LabelLayout { Archive = "Briefing", Item = "Briefing2_2B_BG", Also = ["Common__Briefing2_2B_BG"] };

        layout.Matches("Briefing", "Briefing2_2B_BG").ShouldBeTrue();
        layout.Matches("Common", "Briefing2_2B_BG").ShouldBeTrue();
        layout.Matches("LogueCommon", "Briefing2_2B_BG").ShouldBeFalse();
        layout.Matches("Briefing", "Briefing2_4_BG").ShouldBeFalse();
        new LabelLayout { Item = "X" }.Matches("Any", "X").ShouldBeTrue();
    }

    [Fact]
    public void Presets_AreBuiltIn()
    {
        LabelLayouts.Presets.Count.ShouldBeGreaterThan(40);
        var preset = LabelLayouts.FindPreset("LogueCommon", "Briefing2_2B_BG").ShouldNotBeNull();

        (preset.Archive, preset.Item).ShouldBe(("LogueCommon", "Briefing2_2B_BG"));
        preset.Labels.Count.ShouldBe(8);
        LabelLayouts.FindPreset("Briefing", "does not exist").ShouldBeNull();
    }

    [Fact]
    public void FindPreset_HasPlaceholdersInsteadOfTheEnglishTexts()
    {
        var labels = LabelLayouts.FindPreset("Briefing", "Briefing2_2B_BG")!.Labels;

        labels[0].Text.ShouldBe("■  TEXT  ■"); // the squares around the title are kept
        labels.Skip(1).Select(x => x.Text).ShouldAllBe(x => x == LabelLayouts.Placeholder);
        LabelLayouts.FindPreset("Briefing", "KEY_OBJ#1")!.Labels.Select(x => x.Text).ShouldNotContain(x => x.Contains(')'));
        (labels[0].X, labels[0].Fill, labels[0].Size).ShouldBe((66, "col:60", 10f)); // the layout itself is kept
        // two lines stay two lines
        LabelLayouts.FindPreset("Briefing", "Pilot_Select01#121")!.Labels.ShouldContain(x => x.Text == "TEXT\nTEXT");
    }

    [Fact]
    public void FindPreset_ReturnsACopy()
    {
        LabelLayouts.FindPreset("Briefing", "Briefing2_2B_BG")!.Labels[0].X = 999;

        LabelLayouts.FindPreset("Briefing", "Briefing2_2B_BG")!.Labels[0].X.ShouldNotBe(999);
    }
}
