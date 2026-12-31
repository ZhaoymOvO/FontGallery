using FontGallery.Models;
using Xunit;

namespace FontGallery.Tests;

public class ModelsTests
{
    [Fact]
    public void VariableAxisInfo_FormatRange_InvariantAndEnDash()
    {
        var axis = new VariableAxisInfo { Tag = "wght", MinValue = 100, DefaultValue = 400, MaxValue = 900 };
        Assert.Equal("100–900 (default 400)", axis.FormatRange());
    }

    [Fact]
    public void VariableAxisInfo_FormatRange_FractionalValues()
    {
        var axis = new VariableAxisInfo { Tag = "wdth", MinValue = 75.5, DefaultValue = 100, MaxValue = 125.25 };
        Assert.Equal("75.5–125.25 (default 100)", axis.FormatRange());
    }

    [Theory]
    [InlineData("wght", "Weight")]
    [InlineData("wdth", "Width")]
    [InlineData("opsz", "Optical Size")]
    [InlineData("slnt", "Slant")]
    [InlineData("ital", "Italic")]
    [InlineData("GRAD", "Grade")]
    [InlineData("XXXX", "XXXX")]
    [InlineData("", "")]
    public void VariableAxisInfo_StandardNames(string tag, string expected)
    {
        Assert.Equal(expected, VariableAxisInfo.GetStandardAxisName(tag));
    }

    [Fact]
    public void VariableAxisInfo_ToString_UsesNameThenTag()
    {
        var axis = new VariableAxisInfo { Tag = "wght", Name = "Weight", MinValue = 100, DefaultValue = 400, MaxValue = 900 };
        Assert.Equal("Weight (wght): 100–900 (default 400)", axis.ToString());
        axis.Name = "";
        Assert.Equal("Weight (wght): 100–900 (default 400)", axis.ToString());
    }

    [Fact]
    public void FontEntry_FormatWeightDisplay_VariableRange()
    {
        var entry = new FontEntry
        {
            IsVariable = true,
            VariableAxes = { new VariableAxisInfo { Tag = "wght", MinValue = 100, DefaultValue = 400, MaxValue = 900 } },
        };
        Assert.Equal("100–900 (default 400)", entry.FormatWeightDisplay());
    }

    [Fact]
    public void FontEntry_FormatWeightDisplay_VariableWithoutWght()
    {
        var entry = new FontEntry { IsVariable = true, WeightClass = 400 };
        Assert.Equal("400 (Variable)", entry.FormatWeightDisplay());
    }

    [Theory]
    [InlineData(100, "100 (Thin)")]
    [InlineData(400, "400 (Regular)")]
    [InlineData(700, "700 (Bold)")]
    [InlineData(900, "900 (Black)")]
    public void FontEntry_FormatWeightDisplay_StaticKnownWeights(int weight, string expected)
    {
        Assert.Equal(expected, new FontEntry { WeightClass = weight }.FormatWeightDisplay());
    }

    [Fact]
    public void FontEntry_FormatWeightDisplay_UnknownWeight_UsesSubfamily()
    {
        var entry = new FontEntry { WeightClass = 450, SubfamilyName = "Book" };
        Assert.Equal("450 (Book)", entry.FormatWeightDisplay());
    }

    [Fact]
    public void FontEntry_FormatWeightDisplay_UnknownWeight_NearestName()
    {
        Assert.Equal("450 (Regular)", new FontEntry { WeightClass = 450 }.FormatWeightDisplay());
        Assert.Equal("650 (SemiBold)", new FontEntry { WeightClass = 650 }.FormatWeightDisplay());
    }

    [Fact]
    public void FontEntry_FormatTypeDisplay_CombinesCategoriesAndPosture()
    {
        var entry = new FontEntry { IsItalic = true, Categories = { "sans", "italic" } };
        Assert.Equal("Sans-Serif, Italic", entry.FormatTypeDisplay());
    }

    [Fact]
    public void FontEntry_FormatTypeDisplay_MonoNormal()
    {
        var entry = new FontEntry { Categories = { "mono" } };
        Assert.Equal("Monospace, Normal", entry.FormatTypeDisplay());
    }

    [Fact]
    public void FontEntry_FormatTypeDisplay_Oblique()
    {
        var entry = new FontEntry { IsOblique = true, Categories = { "serif" } };
        Assert.Equal("Serif, Oblique", entry.FormatTypeDisplay());
    }

    [Fact]
    public void SearchQuery_IsEmpty_ReflectsContents()
    {
        var q = new SearchQuery();
        Assert.True(q.IsEmpty);
        q.FreeTextTerms.Add(new SearchTerm("x"));
        Assert.False(q.IsEmpty);
    }
}