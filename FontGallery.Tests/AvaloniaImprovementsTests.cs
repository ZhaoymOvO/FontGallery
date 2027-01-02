using FontGallery.Controls;
using FontGallery.Models;
using FontGallery.Platform;
using FontGallery.Services;
using FontGallery.Views;
using SkiaSharp;
using Xunit;

namespace FontGallery.Tests;

public class AvaloniaImprovementsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fg-imp-" + Guid.NewGuid().ToString("N"));

    public AvaloniaImprovementsTests() => Directory.CreateDirectory(_dir);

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

    private static string? FindSystemFontPath()
    {
        if (OperatingSystem.IsWindows())
        {
            var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            foreach (var candidate in new[] { "msgothic.ttc", "arial.ttf", "segoeui.ttf" })
            {
                var full = Path.Combine(fontsDir, candidate);
                if (File.Exists(full))
                {
                    return full;
                }
            }
            return null;
        }
        return FontFileEnumerator.CreateForCurrentPlatform().EnumerateFontFiles().FirstOrDefault(File.Exists);
    }

    [Fact]
    public void SkiaTypefaceCache_Acquire_SurvivesEvictionAndCacheDisposeUntilLeaseDisposed()
    {
        var path = FindSystemFontPath();
        if (path is null) Assert.Skip("No known system font found");

        var cache = new SkiaTypefaceCache(1);
        using var lease = cache.Acquire(path, 0);
        Assert.NotNull(lease.Typeface);

        // Force eviction of the leased entry and then dispose the cache itself.
        cache.GetOrCreate(Path.Combine(_dir, "missing.ttf"), 0);
        cache.Dispose();

        // The leased typeface must remain usable while the lease is held.
        using (var font = new SKFont(lease.Typeface!, 16f))
        {
            Assert.True(font.MeasureText("Hello") > 0f);
        }

        // Disposing the lease is idempotent.
        lease.Dispose();
        Assert.Null(lease.Typeface);
        lease.Dispose();
    }

    [Fact]
    public void RefCountedTypeface_DisposesOnlyAfterAllLeasesReleased()
    {
        var path = FindSystemFontPath();
        if (path is null) Assert.Skip("No known system font found");

        var rc = new RefCountedTypeface(SKTypeface.FromFile(path, 0));
        var lease1 = rc.TryAcquireLease();
        var lease2 = rc.TryAcquireLease();
        Assert.NotNull(lease1);
        Assert.NotNull(lease2);
        Assert.False(rc.IsDisposed);

        // Owner releases its reference; leases still hold references.
        rc.Release();
        Assert.False(rc.IsDisposed);

        lease1!.Dispose();
        Assert.False(rc.IsDisposed);

        lease2!.Dispose();
        Assert.True(rc.IsDisposed);
        Assert.Null(rc.TryAcquireLease());
    }

    [Fact]
    public void SkiaTypefaceCache_Acquire_MissingFile_ReturnsNullTypefaceLease()
    {
        using var cache = new SkiaTypefaceCache(4);
        using var lease = cache.Acquire(Path.Combine(_dir, "does-not-exist.ttf"), 0);
        Assert.Null(lease.Typeface);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void OpenTypeMetadataReader_ReadAllFaces_SampledMatchesFullCmapIntersection()
    {
        // Include both BMP (Format 4/12) and SMP (Format 12) code points.
        int[] fontCodePoints = [0x0041, 0x0042, 0x0043, 0x4E2D, 0x6587, 0x1F600, 0x1F601];
        var path = Write("sample-test.ttf", TestFontBuilder.BuildSfnt(
            "Sample Font", "SampleFont", codePoints: fontCodePoints));

        int[] sortedSamples = [0x0041, 0x0044, 0x4E2D, 0x9999, 0x1F600, 0x1F602];

        var full = OpenTypeMetadataReader.ReadFace(path, 0, readCodePoints: true);
        var all = OpenTypeMetadataReader.ReadAllFaces(path, readCodePoints: true, sortedSampleCodePoints: sortedSamples);

        var sampled = Assert.Single(all);
        Assert.True(sampled.IsValid);
        Assert.NotNull(full.CodePoints);
        Assert.NotNull(sampled.CodePoints);

        var expected = full.CodePoints!.Intersect(sortedSamples).OrderBy(x => x).ToArray();
        var actual = sampled.CodePoints!.OrderBy(x => x).ToArray();
        Assert.Equal(expected, actual);
        Assert.Equal([0x0041, 0x4E2D, 0x1F600], actual);
    }

    [Fact]
    public void OpenTypeMetadataReader_ReadAllFaces_MultiFaceTtcAndEdgeCases()
    {
        var ttcPath = Write("two.ttc", TestFontBuilder.BuildTtc(
            TestFontBuilder.BuildSfnt("Face Zero", "FaceZero", familyName: "Duo"),
            TestFontBuilder.BuildSfnt("Face One", "FaceOne", familyName: "Duo")));

        var faces = OpenTypeMetadataReader.ReadAllFaces(ttcPath, readCodePoints: false);
        Assert.Equal(2, faces.Count);
        Assert.True(faces[0].IsValid);
        Assert.True(faces[1].IsValid);
        Assert.Equal("Face Zero", faces[0].FullName);
        Assert.Equal("Face One", faces[1].FullName);

        // Missing and empty files return empty list without throwing.
        Assert.Empty(OpenTypeMetadataReader.ReadAllFaces(Path.Combine(_dir, "nope.ttf")));
        var tiny = Write("tiny.ttf", [1, 2, 3]);
        Assert.Empty(OpenTypeMetadataReader.ReadAllFaces(tiny));
    }

    [Fact]
    public void FontListItemControl_Ellipsize_HandlesEdgeCasesAndSurrogates()
    {
        using var font = new SKFont(SkiaTypefaceCache.DefaultTypeface, 16f);

        Assert.Equal(string.Empty, FontListItemControl.Ellipsize(font, string.Empty, 100f));
        Assert.Equal("Short", FontListItemControl.Ellipsize(font, "Short", 500f));
        Assert.Equal("…", FontListItemControl.Ellipsize(font, "Hello World", 0f));
        Assert.Equal("…", FontListItemControl.Ellipsize(font, "Hello World", 1f));

        var longText = "A Very Long Font Family Name That Must Be Truncated With Ellipsis";
        var maxWidth = 120f;
        var truncated = FontListItemControl.Ellipsize(font, longText, maxWidth);
        Assert.EndsWith("…", truncated);
        Assert.True(font.MeasureText(truncated) <= maxWidth + 0.01f);

        // Ensure surrogate pairs are never split before the ellipsis.
        var emojiText = string.Concat(Enumerable.Repeat("😀", 20));
        var emojiTruncated = FontListItemControl.Ellipsize(font, emojiText, 60f);
        Assert.EndsWith("…", emojiTruncated);
        var prefix = emojiTruncated[..^1];
        Assert.False(prefix.Length > 0 && char.IsHighSurrogate(prefix[^1]));
    }

    [Fact]
    public void MainWindow_BuildSections_IncludesLicenseUrlWhenPresent()
    {
        var entry = new FontEntry
        {
            FamilyName = "TestFamily",
            DisplayName = "TestFamily",
            Format = "ttf",
            FilePath = "test.ttf",
        };
        entry.Metadata.FullName = "TestFamily Regular";
        entry.Metadata.LicenseDescription = "MIT License";
        entry.Metadata.LicenseUrl = "https://opensource.org/licenses/MIT";

        var sections = MainWindow.BuildSections(entry);
        var legal = Assert.Single(sections, s => s.Title == "File & Legal");
        var urlRow = Assert.Single(legal.Rows, r => r.Name == "License URL");
        Assert.Equal("https://opensource.org/licenses/MIT", urlRow.FullValue);

        // When empty, License URL row is omitted.
        entry.Metadata.LicenseUrl = string.Empty;
        var sectionsWithoutUrl = MainWindow.BuildSections(entry);
        var legalWithoutUrl = Assert.Single(sectionsWithoutUrl, s => s.Title == "File & Legal");
        Assert.DoesNotContain(legalWithoutUrl.Rows, r => r.Name == "License URL");
    }

    [Fact]
    public void FontFileEnumerator_PathComparer_MatchesPlatformSemantics()
    {
        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(StringComparer.Ordinal, FontFileEnumerator.PathComparer);
        }
        else
        {
            Assert.Equal(StringComparer.OrdinalIgnoreCase, FontFileEnumerator.PathComparer);
        }
    }

    [Fact]
    public void SkiaTypefaceCache_TryAcquire_AfterDispose_ReturnsNullWithoutThrowing()
    {
        var cache = new SkiaTypefaceCache(4);
        cache.Dispose();

        Assert.Null(cache.TryAcquire(Path.Combine(_dir, "any.ttf"), 0));
    }

    [Fact]
    public void OpenTypeMetadataReader_ReadAllFaces_UnsortedSampleCodePoints_StillMatchesIntersection()
    {
        int[] fontCodePoints = [0x0041, 0x0042, 0x4E2D, 0x1F600];
        var path = Write("unsorted-sample.ttf", TestFontBuilder.BuildSfnt(
            "Unsorted Sample", "UnsortedSample", codePoints: fontCodePoints));

        int[] unsortedSamples = [0x1F600, 0x0041, 0x9999, 0x4E2D, 0x0044];
        var faces = OpenTypeMetadataReader.ReadAllFaces(path, readCodePoints: true, sortedSampleCodePoints: unsortedSamples);

        var face = Assert.Single(faces);
        Assert.NotNull(face.CodePoints);
        Assert.Equal([0x0041, 0x4E2D, 0x1F600], face.CodePoints!.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void SkiaPreviewBox_BlinkTimer_StaysStoppedWhenUnfocused_AndRelayoutsOnWidthChange()
    {
        var box = new SkiaPreviewBox
        {
            Text = "The quick brown fox jumps over the lazy dog.",
        };

        Assert.False(box.IsBlinkTimerRunning);

        box.SimulateSelect(0, 5);
        box.SimulateTextInput("Hello");
        Assert.False(box.IsBlinkTimerRunning);

        // Narrow bounds force multi-line wrapping; widening collapses back to fewer lines.
        box.Arrange(new Avalonia.Rect(0, 0, 120, 200));
        box.RefreshLayoutForTest();
        var narrowLines = box.VisualLineCount;
        Assert.True(narrowLines > 1);

        box.Arrange(new Avalonia.Rect(0, 0, 1200, 200));
        box.RefreshLayoutForTest();
        var wideLines = box.VisualLineCount;
        Assert.True(wideLines < narrowLines);
    }

    [Fact]
    public void SkiaTypefaceCache_DefaultTypeface_HasUsableGlyphs()
    {
        var typeface = SkiaTypefaceCache.DefaultTypeface;
        Assert.NotNull(typeface);
        Assert.True(typeface.GlyphCount > 0);

        using var font = new SKFont(typeface, 16f);
        Assert.True(font.MeasureText("Hello") > 0f);
    }
}
