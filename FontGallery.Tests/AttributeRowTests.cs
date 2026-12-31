using FontGallery.Models;
using Xunit;

namespace FontGallery.Tests;

public class AttributeRowTests
{
    [Fact]
    public void ShortValue_NotCollapsible()
    {
        var row = new AttributeRow("Format", "TTF");
        Assert.False(row.IsCollapsible);
        Assert.Equal("TTF", row.DisplayValue);
        Assert.Equal(string.Empty, row.ToggleText);
    }

    [Fact]
    public void LongSingleLine_IsCollapsed()
    {
        var value = new string('x', 300);
        var row = new AttributeRow("Copyright", value);
        Assert.True(row.IsCollapsible);
        Assert.True(row.DisplayValue.Length <= 194);
        Assert.EndsWith("...", row.DisplayValue);
        Assert.Equal("click to expand", row.ToggleText);
    }

    [Fact]
    public void Collapse_CutsAtWordBoundary()
    {
        var value = string.Join(" ", Enumerable.Repeat("word", 80)); // ~400 chars, spaces
        var row = new AttributeRow("License", value);
        Assert.True(row.IsCollapsible);
        Assert.EndsWith("...", row.DisplayValue);
        Assert.DoesNotContain("  ", row.DisplayValue);
        var stem = row.DisplayValue[..^3];
        Assert.DoesNotContain("wordw", stem); // no mid-word cut
    }

    [Fact]
    public void MoreThanThreeLines_CollapsedToThreeLines()
    {
        var lines = Enumerable.Range(0, 6).Select(i => $"line {i}").ToList();
        var row = new AttributeRow("License", string.Join("\n", lines));
        Assert.True(row.IsCollapsible);
        var shownLines = row.DisplayValue.TrimEnd('.').Split('\n');
        Assert.Equal(3, shownLines.Length);
        Assert.Equal("line 0", shownLines[0]);
    }

    [Fact]
    public void ExactlyThreeLines_NotCollapsible()
    {
        var row = new AttributeRow("License", "a\nb\nc");
        Assert.False(row.IsCollapsible);
        Assert.Equal(string.Empty, row.ToggleText);
    }

    [Fact]
    public void ExactlyThresholdLength_NotCollapsible()
    {
        var value = new string('x', AttributeRow.CollapseLengthThreshold);
        Assert.False(new AttributeRow("X", value).IsCollapsible);
        var value2 = new string('x', AttributeRow.CollapseLengthThreshold + 1);
        Assert.True(new AttributeRow("X", value2).IsCollapsible);
    }

    [Fact]
    public void ToggleExpand_ShowsFullValue()
    {
        var value = new string('y', 300);
        var row = new AttributeRow("License", value);
        row.ToggleExpanded();
        Assert.True(row.IsExpanded);
        Assert.Equal(value, row.DisplayValue);
        Assert.Equal("click to collapse", row.ToggleText);
        row.ToggleExpanded();
        Assert.False(row.IsExpanded);
        Assert.EndsWith("...", row.DisplayValue);
    }

    [Fact]
    public void EmptyValue_NotCollapsible()
    {
        Assert.False(new AttributeRow("X", "").IsCollapsible);
    }
}