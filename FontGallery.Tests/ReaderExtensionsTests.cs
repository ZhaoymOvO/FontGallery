using System.Globalization;
using FontGallery.Services;
using Xunit;

namespace FontGallery.Tests;

public class ReaderExtensionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fg-tests-" + Guid.NewGuid().ToString("N"));

    public ReaderExtensionsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Write(string name, byte[] data)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    [Fact]
    public void ReadFace_CmapFormat12_Coverage()
    {
        var points = new[] { 0x41, 0x42, 0x43, 0x4E00, 0x4E01, 0x1F600, 0x1F601 };
        var path = Write("cmap12.ttf", TestFontBuilder.BuildSfnt("C12", "C12", codePoints: points));
        var info = OpenTypeMetadataReader.ReadFace(path, 0, readCodePoints: true);

        Assert.NotNull(info.CodePoints);
        Assert.Equal(points.OrderBy(x => x), info.CodePoints!.OrderBy(x => x));
    }

    [Fact(Timeout = 10_000)]
    public void ReadFace_CmapFormat4_BmpCoverage()
    {
        var points = new[] { 0x41, 0x42, 0x4E00, 0x9FFF, 0xFFFF };
        var path = Write("cmap4.ttf", TestFontBuilder.BuildSfnt("C4", "C4", codePoints: points, cmapFormat: 4));
        var info = OpenTypeMetadataReader.ReadFace(path, 0, readCodePoints: true);

        Assert.NotNull(info.CodePoints);
        Assert.Equal(points.OrderBy(x => x), info.CodePoints!.OrderBy(x => x));
    }

    [Fact]
    public void ReadFace_WithoutCmap_CodePointsNull()
    {
        var path = Write("nocmap.ttf", TestFontBuilder.BuildSfnt("N", "N"));
        Assert.Null(OpenTypeMetadataReader.ReadFace(path, 0, readCodePoints: true).CodePoints);
    }

    [Fact]
    public void ReadFace_MaxpAndHead()
    {
        var path = Write("mh.ttf", TestFontBuilder.BuildSfnt("M", "M", glyphCount: 1234, unitsPerEm: 2048));
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.Equal(1234, info.GlyphCount);
        Assert.Equal((ushort)2048, info.UnitsPerEm);
    }

    [Theory]
    [InlineData((ushort)0x0001, true, false)]
    [InlineData((ushort)0x0200, false, true)]
    [InlineData((ushort)0x0201, true, true)]
    [InlineData((ushort)0x0040, false, false)]
    public void ReadFace_FsSelection_PostureBits(ushort fsSelection, bool italic, bool oblique)
    {
        var path = Write("fs.ttf", TestFontBuilder.BuildSfnt("F", "F", fsSelection: fsSelection));
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.Equal(italic, info.IsItalic);
        Assert.Equal(oblique, info.IsOblique);
    }

    [Fact]
    public void ReadFace_FvarNamedInstances()
    {
        var path = Write("inst.ttf", TestFontBuilder.BuildSfnt(
            "V", "V", variable: true, namedInstances: ["Regular", "Bold", "Black"]));
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.True(info.IsVariable);
        Assert.Equal(new[] { "Regular", "Bold", "Black" }, info.NamedInstanceNames);
    }

    [Fact]
    public void GetPreferredName_FollowsCurrentUiCulture()
    {
        var path = Write("loc.ttf", TestFontBuilder.BuildSfnt("Win Full", "WinPS"));
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("zh-TW");
            Assert.Equal("TC Win Full", OpenTypeMetadataReader.GetPreferredName(info, 4));

            CultureInfo.CurrentUICulture = new CultureInfo("ja-JP");
            Assert.Equal("Win Full", OpenTypeMetadataReader.GetPreferredName(info, 4));
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }

        Assert.Equal("fallback", OpenTypeMetadataReader.GetPreferredName(info, 99, "fallback"));
        Assert.Contains(info.LocalizedNames[4], n => n.Language == "zh-TW");
    }
}