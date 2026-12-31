using FontGallery.Models;
using FontGallery.Platform;
using FontGallery.Services;
using Xunit;

namespace FontGallery.Tests;

public class FontDiscoveryServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fg-disc-" + Guid.NewGuid().ToString("N"));

    public FontDiscoveryServiceTests() => Directory.CreateDirectory(_dir);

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

    private sealed class FakeEnumerator : IFontFileEnumerator
    {
        private readonly IReadOnlyList<string> _files;
        public FakeEnumerator(IReadOnlyList<string> files) => _files = files;
        public IEnumerable<string> EnumerateFontFiles() => _files;
    }

    private static int[] LatinAndTraditionalChinese() =>
        Enumerable.Range(0x41, 26).Concat(Enumerable.Range(0x61, 26))
            .Concat("體國學書說對這為發會開關點網語繁".Select(c => (int)c)).ToArray();

    private (FakeEnumerator Enumerator, string Vf, string Static, string Ttc) BuildFixture()
    {
        var vf = Write("vf.ttf", TestFontBuilder.BuildSfnt(
            "Test VF Regular", "TestVF", variable: true,
            namedInstances: ["Regular", "Bold"], familyName: "Test VF",
            codePoints: LatinAndTraditionalChinese(), features: ["liga"]));
        var staticFont = Write("static.ttf", TestFontBuilder.BuildSfnt(
            "Test Static Bold", "TestStatic-Bold", weight: 700,
            familyName: "Test Static", subfamilyName: "Bold",
            codePoints: Enumerable.Range(0x41, 26).ToArray()));
        var ttc = Write("coll.ttc", TestFontBuilder.BuildTtc(
            TestFontBuilder.BuildSfnt("Coll Face Zero", "CollZero", familyName: "Coll"),
            TestFontBuilder.BuildSfnt("Coll Face One", "CollOne", familyName: "Coll")));
        Write("bad.ttf", [0xDE, 0xAD, 0xBE, 0xEF, 0, 0, 0, 0, 0, 0, 0, 0]);
        return (new FakeEnumerator([vf, staticFont, staticFont, ttc, Path.Combine(_dir, "bad.ttf")]), vf, staticFont, ttc);
    }

    [Fact]
    public async Task Discover_MergesVf_Dedups_SkipsCorrupt()
    {
        var (enumerator, vf, staticFont, ttc) = BuildFixture();
        var service = new FontDiscoveryService(enumerator);

        // Pin UI culture so localized-name selection is deterministic on any machine.
        var originalCulture = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("en-US");
        List<FontEntry> entries;
        try
        {
            entries = await service.DiscoverFontsAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = originalCulture;
        }

        Assert.Equal(4, entries.Count);

        var vfEntry = Assert.Single(entries, e => e.FilePath == vf);
        Assert.True(vfEntry.IsVariable);
        Assert.Equal("Test VF", vfEntry.DisplayName);
        Assert.Equal("Variable", vfEntry.SubfamilyName);
        Assert.Equal(new[] { "Regular", "Bold" }, vfEntry.NamedInstances);
        Assert.Contains("liga", vfEntry.TypographyFeatures);
        Assert.Equal(500, vfEntry.Metadata.GlyphCount);
        Assert.Contains("en", vfEntry.Languages);
        Assert.Contains("zh-hant", vfEntry.Languages);
        Assert.Contains("zh", vfEntry.Languages);
        Assert.Contains("sans", vfEntry.Categories);
        Assert.Contains("mono", vfEntry.Categories); // builder panose proportion 9

        var staticEntry = Assert.Single(entries, e => e.FilePath == staticFont);
        Assert.Equal("Test Static Bold", staticEntry.DisplayName);
        Assert.Equal(700, staticEntry.WeightClass);
        Assert.Equal("ttf", staticEntry.Format);
        Assert.False(staticEntry.IsVariable);

        var ttcEntries = entries.Where(e => e.FilePath == ttc).OrderBy(e => e.FaceIndex).ToList();
        Assert.Equal(2, ttcEntries.Count);
        Assert.Equal("Coll Face Zero", ttcEntries[0].DisplayName);
        Assert.Equal("Coll Face One", ttcEntries[1].DisplayName);

        // Sorted by display name, culture-insensitive case.
        Assert.Equal(entries.Select(e => e.DisplayName).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase),
            entries.Select(e => e.DisplayName));
    }

    private sealed class SyncProgress : IProgress<int>
    {
        public List<int> Reports { get; } = new();
        public void Report(int value) => Reports.Add(value);
    }

    [Fact]
    public async Task Discover_ReportsProgress_FinalCount()
    {
        var (enumerator, _, _, _) = BuildFixture();
        var progress = new SyncProgress();
        var service = new FontDiscoveryService(enumerator);

        await service.DiscoverFontsAsync(TestContext.Current.CancellationToken, progress);

        Assert.Equal(4, progress.Reports.Last());
    }

    [Fact]
    public async Task Discover_PreCancelled_Throws()
    {
        var (enumerator, _, _, _) = BuildFixture();
        var service = new FontDiscoveryService(enumerator);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.DiscoverFontsAsync(cts.Token));
    }

    [Fact]
    public async Task Discover_EmptyEnumerator_EmptyList()
    {
        var service = new FontDiscoveryService(new FakeEnumerator([]));
        Assert.Empty(await service.DiscoverFontsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WindowsRealDiscovery_Smoke()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Windows-only smoke");
        var service = new FontDiscoveryService();
        var entries = await service.DiscoverFontsAsync(TestContext.Current.CancellationToken);

        Assert.True(entries.Count > 50, $"expected >50 fonts, got {entries.Count}");
        Assert.Contains(entries, e => e.FamilyName == "Arial");
        Assert.Contains(entries, e => e.IsVariable);
        Assert.Contains(entries, e => e.FilePath.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase) && e.FaceIndex > 0);
    }

    [Fact]
    public async Task LinuxFontconfigDiscovery_Smoke()
    {
        if (!OperatingSystem.IsLinux()) Assert.Skip("Linux-only smoke");
        var files = new FontconfigFileEnumerator().EnumerateFontFiles().ToList();
        Assert.True(files.Count > 0);
        Assert.All(files, f => Assert.True(File.Exists(f)));

        var service = new FontDiscoveryService();
        var entries = await service.DiscoverFontsAsync(TestContext.Current.CancellationToken);
        Assert.True(entries.Count > 50, $"expected >50 fonts, got {entries.Count}");
    }
}

public class SkiaTypefaceCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fg-cache-" + Guid.NewGuid().ToString("N"));

    public SkiaTypefaceCacheTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string MsgothicPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msgothic.ttc");

    [Fact]
    public void Lru_EvictsLeastRecentlyUsed()
    {
        var path = MsgothicPath();
        if (!File.Exists(path)) Assert.Skip("msgothic.ttc not present on this machine");

        using var cache = new SkiaTypefaceCache(2);
        var first = cache.GetOrCreate(path, 0);
        cache.GetOrCreate(path, 1);
        Assert.Equal(2, cache.Count);

        cache.GetOrCreate(path, 2); // evicts face 0
        Assert.Equal(2, cache.Count);

        var recreated = cache.GetOrCreate(path, 0);
        Assert.NotNull(first);
        Assert.NotNull(recreated);
        Assert.False(ReferenceEquals(first, recreated));
    }

    [Fact]
    public void GetOrCreate_SameKey_ReturnsCachedInstance()
    {
        var path = MsgothicPath();
        if (!File.Exists(path)) Assert.Skip("msgothic.ttc not present on this machine");

        using var cache = new SkiaTypefaceCache(4);
        var a = cache.GetOrCreate(path, 0);
        var b = cache.GetOrCreate(path, 0);
        Assert.True(ReferenceEquals(a, b));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void FailedLoad_CachedAsNull()
    {
        using var cache = new SkiaTypefaceCache(4);
        var missing = Path.Combine(_dir, "missing.ttf");
        Assert.Null(cache.GetOrCreate(missing));
        Assert.Null(cache.GetOrCreate(missing));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void Clear_EmptiesCache()
    {
        using var cache = new SkiaTypefaceCache(4);
        cache.GetOrCreate(Path.Combine(_dir, "missing.ttf"));
        cache.Clear();
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Dispose_ThenGet_Throws()
    {
        var cache = new SkiaTypefaceCache(4);
        cache.Dispose();
        Assert.Throws<ObjectDisposedException>(() => cache.GetOrCreate("x.ttf"));
    }

    [Fact]
    public void Ctor_ZeroCapacity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SkiaTypefaceCache(0));
    }
}