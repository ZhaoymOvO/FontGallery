using FontGallery.Services;
using Xunit;

namespace FontGallery.Tests;

public class OpenTypeMetadataReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fg-tests-" + Guid.NewGuid().ToString("N"));

    public OpenTypeMetadataReaderTests() => Directory.CreateDirectory(_dir);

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
    public void ReadFace_SyntheticStatic_ParsesAllTables()
    {
        var path = Write("static.ttf", TestFontBuilder.BuildSfnt(
            "Test Family Regular", "TestFamily-Regular",
            fixedPitch: true, weight: 400, fsSelection: 0x40,
            color: true, math: true, features: ["liga", "kern", "smcp"]));

        var info = OpenTypeMetadataReader.ReadFace(path, 0);

        Assert.True(info.IsValid);
        Assert.False(info.IsCff);
        Assert.False(info.IsVariable);
        Assert.Equal(400, info.WeightClass);
        Assert.True(info.IsFixedPitch);
        Assert.Equal((ushort)0x40, info.FsSelection);
        Assert.Equal("Test Family Regular", info.FullName);
        Assert.Equal("TestFamily-Regular", info.PostScriptName);
        Assert.True(info.HasColorTable);
        Assert.True(info.HasMathTable);
        Assert.Equal(new[] { "kern", "liga", "smcp" }, info.TypographyFeatures.OrderBy(t => t, StringComparer.Ordinal));
        Assert.Equal(2, info.Panose[0]);
        Assert.Equal(11, info.Panose[1]);
    }

    [Fact]
    public void ReadFace_NameRecordPriority_PrefersWindowsEnglish()
    {
        // Builder emits en-US (priority 4), zh-TW (3) and Mac Roman (1) records for name ID 4.
        var path = Write("names.ttf", TestFontBuilder.BuildSfnt("Win Full", "WinPS"));
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.Equal("Win Full", info.FullName);
    }

    [Fact]
    public void ReadFace_SyntheticVariable_ParsesFvar()
    {
        var path = Write("vf.ttf", TestFontBuilder.BuildSfnt("Test VF", "TestVF", variable: true));
        var info = OpenTypeMetadataReader.ReadFace(path, 0);

        Assert.True(info.IsVariable);
        var axis = Assert.Single(info.VariableAxes);
        Assert.Equal("wght", axis.Tag);
        Assert.Equal("Weight", axis.Name);
        Assert.Equal(100, axis.MinValue);
        Assert.Equal(400, axis.DefaultValue);
        Assert.Equal(900, axis.MaxValue);
        Assert.Equal("100–900 (default 400)", axis.FormatRange());
    }

    [Fact]
    public void ReadFace_NotFixedPitch()
    {
        var path = Write("prop.ttf", TestFontBuilder.BuildSfnt("Prop", "Prop", fixedPitch: false));
        Assert.False(OpenTypeMetadataReader.ReadFace(path, 0).IsFixedPitch);
    }

    [Fact]
    public void ReadFace_Ttc_FaceIndexSelectsFace()
    {
        var face0 = TestFontBuilder.BuildSfnt("Face Zero", "FaceZero");
        var face1 = TestFontBuilder.BuildSfnt("Face One", "FaceOne");
        var path = Write("coll.ttc", TestFontBuilder.BuildTtc(face0, face1));

        Assert.Equal("Face Zero", OpenTypeMetadataReader.ReadFace(path, 0).FullName);
        Assert.Equal("Face One", OpenTypeMetadataReader.ReadFace(path, 1).FullName);
        Assert.Equal(2, OpenTypeMetadataReader.ReadFaceCount(path));
    }

    [Fact]
    public void ReadFace_Ttc_OutOfRange_Invalid()
    {
        var path = Write("coll2.ttc", TestFontBuilder.BuildTtc(TestFontBuilder.BuildSfnt("A", "A")));
        Assert.False(OpenTypeMetadataReader.ReadFace(path, 1).IsValid);
        Assert.False(OpenTypeMetadataReader.ReadFace(path, -1).IsValid);
    }

    [Fact]
    public void ReadFaceCount_SingleSfnt_IsOne()
    {
        var path = Write("single.ttf", TestFontBuilder.BuildSfnt("S", "S"));
        Assert.Equal(1, OpenTypeMetadataReader.ReadFaceCount(path));
    }

    [Theory]
    [InlineData(new byte[] { 0, 1, 0, 0 })]                 // truncated header
    [InlineData(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0, 0, 0, 0, 0, 0, 0, 0 })] // garbage tag
    public void ReadFace_Malformed_SafeDefault(byte[] data)
    {
        var path = Write("bad.ttf", data);
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.False(info.IsValid);
        Assert.False(info.IsVariable);
    }

    [Fact]
    public void ReadFace_MissingFile_SafeDefault()
    {
        var info = OpenTypeMetadataReader.ReadFace(Path.Combine(_dir, "nope.ttf"), 0);
        Assert.False(info.IsValid);
        Assert.Equal(0, OpenTypeMetadataReader.ReadFaceCount(Path.Combine(_dir, "nope.ttf")));
    }

    [Fact]
    public void ReadFace_CffVersion_Detected()
    {
        // OTTO-flavored sfnt: reuse builder then patch sfntVersion tag.
        var data = TestFontBuilder.BuildSfnt("Cff Face", "CffFace");
        data[0] = (byte)'O'; data[1] = (byte)'T'; data[2] = (byte)'T'; data[3] = (byte)'O';
        var path = Write("cff.otf", data);
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.True(info.IsValid);
        Assert.True(info.IsCff);
    }

    [Fact]
    public void FeatureDisplayNames_ContainsCommonTagsAndStylisticSets()
    {
        Assert.Equal("Standard Ligatures", OpenTypeMetadataReader.FeatureDisplayNames["liga"]);
        Assert.Equal("Stylistic Set 1", OpenTypeMetadataReader.FeatureDisplayNames["ss01"]);
        Assert.Equal("Stylistic Set 20", OpenTypeMetadataReader.FeatureDisplayNames["ss20"]);
    }

    // Real-font smoke tests: skip on machines without the Windows font set (e.g. Linux CI).
    private static string WindowsFont(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), name);

    [Fact]
    public void RealFont_Arial_Smoke()
    {
        var path = WindowsFont("arial.ttf");
        if (!File.Exists(path)) Assert.Skip("arial.ttf not present on this machine");
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.True(info.IsValid);
        Assert.Equal(400, info.WeightClass);
        Assert.Contains("liga", info.TypographyFeatures);
        Assert.False(info.IsVariable);
    }

    [Fact]
    public void RealFont_MsgothicTtc_FaceNames()
    {
        var path = WindowsFont("msgothic.ttc");
        if (!File.Exists(path)) Assert.Skip("msgothic.ttc not present on this machine");
        Assert.Equal(3, OpenTypeMetadataReader.ReadFaceCount(path));
        Assert.Contains("MS Gothic", OpenTypeMetadataReader.ReadFace(path, 0).FullName);
        Assert.Contains("MS UI Gothic", OpenTypeMetadataReader.ReadFace(path, 1).FullName);
        Assert.Contains("MS PGothic", OpenTypeMetadataReader.ReadFace(path, 2).FullName);
    }

    [Fact]
    public void RealFont_Bahnschrift_IsVariable()
    {
        var path = WindowsFont("bahnschrift.ttf");
        if (!File.Exists(path)) Assert.Skip("bahnschrift.ttf not present on this machine");
        var info = OpenTypeMetadataReader.ReadFace(path, 0);
        Assert.True(info.IsVariable);
        Assert.Contains(info.VariableAxes, a => a.Tag == "wght");
    }
}