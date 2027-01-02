using FontGallery.Models;
using FontGallery.Platform;
using FontGallery.Services;
using FontGallery.Views;
using Xunit;

namespace FontGallery.Tests;

public class FontScopeAndManagementTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fg-mgmt-" + Guid.NewGuid().ToString("N"));

    public FontScopeAndManagementTests() => Directory.CreateDirectory(_dir);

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
    public void FontFileEnumerator_ClassifyScope_RespectsUserRootsAndPrefixBoundaries()
    {
        if (OperatingSystem.IsWindows())
        {
            var userRoot = @"C:\Users\Test\AppData\Local\Microsoft\Windows\Fonts";
            Assert.Equal(FontScope.User, FontFileEnumerator.ClassifyScope(
                @"C:\Users\Test\AppData\Local\Microsoft\Windows\Fonts\custom.ttf",
                [userRoot], StringComparison.OrdinalIgnoreCase));
            Assert.Equal(FontScope.User, FontFileEnumerator.ClassifyScope(
                @"c:\users\test\appdata\local\microsoft\windows\fonts\sub\custom.otf",
                [userRoot], StringComparison.OrdinalIgnoreCase));
            Assert.Equal(FontScope.System, FontFileEnumerator.ClassifyScope(
                @"C:\Windows\Fonts\arial.ttf",
                [userRoot], StringComparison.OrdinalIgnoreCase));
            Assert.Equal(FontScope.System, FontFileEnumerator.ClassifyScope(
                @"C:\Users\Test\AppData\Local\Microsoft\Windows\Fonts2\fake.ttf",
                [userRoot], StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            var userRoots = new[] { "/home/alice/.local/share/fonts", "/home/alice/.fonts", "/home/alice" };
            Assert.Equal(FontScope.User, FontFileEnumerator.ClassifyScope(
                "/home/alice/.local/share/fonts/FontGallery/custom.ttf",
                userRoots, StringComparison.Ordinal));
            Assert.Equal(FontScope.User, FontFileEnumerator.ClassifyScope(
                "/home/alice/.fonts/mono.otf",
                userRoots, StringComparison.Ordinal));
            Assert.Equal(FontScope.System, FontFileEnumerator.ClassifyScope(
                "/home/alice2/other.ttf",
                userRoots, StringComparison.Ordinal));
            Assert.Equal(FontScope.System, FontFileEnumerator.ClassifyScope(
                "/usr/share/fonts/truetype/dejavu.ttf",
                userRoots, StringComparison.Ordinal));
            Assert.Equal(FontScope.System, FontFileEnumerator.ClassifyScope(
                "/usr/local/share/fonts/FontGallery/global.ttf",
                userRoots, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void FontSearchEngine_ScopeFilter_MatchesAliasesNegationAndSuggestions()
    {
        var fonts = new List<FontEntry>
        {
            new() { DisplayName = "SysFont", FamilyName = "SysFont", Scope = FontScope.System },
            new() { DisplayName = "UserFont", FamilyName = "UserFont", Scope = FontScope.User },
        };

        Assert.Equal(["SysFont"], FontSearchEngine.Filter(fonts, "scope:system").Select(f => f.DisplayName));
        Assert.Equal(["SysFont"], FontSearchEngine.Filter(fonts, "source:sys").Select(f => f.DisplayName));
        Assert.Equal(["UserFont"], FontSearchEngine.Filter(fonts, "scope:user").Select(f => f.DisplayName));
        Assert.Equal(["UserFont"], FontSearchEngine.Filter(fonts, "scope:local").Select(f => f.DisplayName));
        Assert.Equal(["UserFont"], FontSearchEngine.Filter(fonts, "-scope:system").Select(f => f.DisplayName));
        Assert.Equal(2, FontSearchEngine.Filter(fonts, "scope:system,user").Count);

        var suggestions = FontSearchEngine.GetSuggestions("scope:", 6, fonts);
        Assert.Contains(suggestions, s => s.DisplayText == "system");
        Assert.Contains(suggestions, s => s.DisplayText == "user");

        var defs = FontSearchEngine.GetFilterDefinitions();
        Assert.Contains(defs, d => d.Key == "scope" && d.Aliases.Contains("source"));
    }

    [Fact]
    public void MainWindow_BuildSections_IncludesScopeRow()
    {
        var entry = new FontEntry
        {
            FamilyName = "Test",
            DisplayName = "Test",
            Format = "ttf",
            FilePath = "test.ttf",
            Scope = FontScope.User,
        };
        entry.Metadata.FullName = "Test Regular";

        var sections = MainWindow.BuildSections(entry);
        var legal = Assert.Single(sections, s => s.Title == "File & Legal");
        var scopeRow = Assert.Single(legal.Rows, r => r.Name == "Scope");
        Assert.Equal("User", scopeRow.FullValue);

        entry.Scope = FontScope.System;
        legal = Assert.Single(MainWindow.BuildSections(entry), s => s.Title == "File & Legal");
        scopeRow = Assert.Single(legal.Rows, r => r.Name == "Scope");
        Assert.Equal("System", scopeRow.FullValue);
    }

    [Fact]
    public void ManagedFontsStore_TracksInstalledAndRemovedPaths()
    {
        var storePath = Path.Combine(_dir, "managed-fonts.json");
        var fontPath = Path.Combine(_dir, "installed.ttf");

        var store = new ManagedFontsStore(storePath, checkManagedDirectories: false);
        Assert.False(store.IsManaged(fontPath));

        store.MarkInstalled([fontPath]);
        Assert.True(store.IsManaged(fontPath));

        // Reload from disk to verify persistence.
        var reloaded = new ManagedFontsStore(storePath, checkManagedDirectories: false);
        Assert.True(reloaded.IsManaged(fontPath));

        reloaded.MarkRemoved([fontPath]);
        Assert.False(reloaded.IsManaged(fontPath));

        var reloadedAfterRemove = new ManagedFontsStore(storePath, checkManagedDirectories: false);
        Assert.False(reloadedAfterRemove.IsManaged(fontPath));
    }

    [Fact]
    public void PlatformFontRegistrar_InstallAndRemove_InTempDirectory()
    {
        var srcDir = Path.Combine(_dir, "src");
        var dstDir = Path.Combine(_dir, "dst");
        Directory.CreateDirectory(srcDir);
        Directory.CreateDirectory(dstDir);

        var fontBytes = TestFontBuilder.BuildSfnt("Install Test", "InstallTest");
        var validSrc = Path.Combine(srcDir, "install-test.ttf");
        File.WriteAllBytes(validSrc, fontBytes);

        // Install valid font.
        var installReq = new FontOperationRequest
        {
            Kind = FontOperationKind.Install,
            Scope = FontScope.User,
            SourcePaths = [validSrc],
            OverwriteExisting = false,
            TargetDirectoryOverride = dstDir,
        };
        var installRes = PlatformFontRegistrar.Execute(installReq, skipSystemNotification: true);
        Assert.True(installRes.Success, installRes.ErrorMessage);
        Assert.Equal(1, installRes.AffectedCount);
        var installedPath = Assert.Single(installRes.InstalledPaths);
        Assert.True(File.Exists(installedPath));

        // Duplicate install with OverwriteExisting = false fails.
        var dupRes = PlatformFontRegistrar.Execute(installReq, skipSystemNotification: true);
        Assert.False(dupRes.Success);

        // Duplicate install with OverwriteExisting = true succeeds.
        installReq.OverwriteExisting = true;
        var owRes = PlatformFontRegistrar.Execute(installReq, skipSystemNotification: true);
        Assert.True(owRes.Success, owRes.ErrorMessage);

        // Reject invalid non-font file.
        var badSrc = Path.Combine(srcDir, "bad.ttf");
        File.WriteAllBytes(badSrc, [1, 2, 3, 4]);
        var badRes = PlatformFontRegistrar.Execute(new FontOperationRequest
        {
            Kind = FontOperationKind.Install,
            Scope = FontScope.User,
            SourcePaths = [badSrc],
            TargetDirectoryOverride = dstDir,
        }, skipSystemNotification: true);
        Assert.False(badRes.Success);

        // Reject path traversal on remove.
        var outsideFile = Write("outside.ttf", fontBytes);
        var traversalRes = PlatformFontRegistrar.Execute(new FontOperationRequest
        {
            Kind = FontOperationKind.Remove,
            Scope = FontScope.User,
            TargetPaths = [outsideFile],
            TargetDirectoryOverride = dstDir,
        }, skipSystemNotification: true);
        Assert.False(traversalRes.Success);
        Assert.True(File.Exists(outsideFile));

        // Remove installed font succeeds.
        var removeRes = PlatformFontRegistrar.Execute(new FontOperationRequest
        {
            Kind = FontOperationKind.Remove,
            Scope = FontScope.User,
            TargetPaths = [installedPath],
            TargetDirectoryOverride = dstDir,
        }, skipSystemNotification: true);
        Assert.True(removeRes.Success, removeRes.ErrorMessage);
        Assert.False(File.Exists(installedPath));
    }

    [Fact]
    public void ElevatedFontOpRunner_ExecutesManifestAndWritesResult()
    {
        var dstDir = Path.Combine(_dir, "helper-dst");
        Directory.CreateDirectory(dstDir);
        var srcPath = Write("helper.ttf", TestFontBuilder.BuildSfnt("Helper Font", "HelperFont"));
        var manifestPath = Path.Combine(_dir, "manifest.json");
        var resultPath = Path.Combine(_dir, "result.json");

        var req = new FontOperationRequest
        {
            Kind = FontOperationKind.Install,
            Scope = FontScope.User,
            SourcePaths = [srcPath],
            OverwriteExisting = true,
            ResultPath = resultPath,
            TargetDirectoryOverride = dstDir,
        };
        File.WriteAllText(manifestPath, req.ToJson());

        var exitCode = ElevatedFontOpRunner.Run(manifestPath, skipSystemNotification: true);
        Assert.Equal(0, exitCode);
        Assert.True(File.Exists(resultPath));

        var res = FontOperationResult.FromJson(File.ReadAllText(resultPath));
        Assert.True(res.Success);
        Assert.Equal(1, res.AffectedCount);
        Assert.True(File.Exists(Assert.Single(res.InstalledPaths)));
    }

    [Fact]
    public void FontOperationModels_AndPrivilegeElevatorHelpers_WorkCorrectly()
    {
        var req = new FontOperationRequest
        {
            Kind = FontOperationKind.Install,
            Scope = FontScope.System,
            SourcePaths = ["/tmp/a.ttf", "/tmp/b'c.otf"],
            OverwriteExisting = true,
            ResultPath = "/tmp/res.json",
        };
        var roundTripped = FontOperationRequest.FromJson(req.ToJson());
        Assert.Equal(req.Kind, roundTripped.Kind);
        Assert.Equal(req.Scope, roundTripped.Scope);
        Assert.Equal(req.SourcePaths, roundTripped.SourcePaths);
        Assert.Equal(req.OverwriteExisting, roundTripped.OverwriteExisting);
        Assert.Equal(req.ResultPath, roundTripped.ResultPath);

        Assert.Equal("'a'\\''b'", PrivilegeElevator.QuotePosix("a'b"));

        var chars = "s3cr3t!".ToCharArray();
        var bytes = PrivilegeElevator.EncodePasswordWithNewline(chars);
        Assert.Equal((byte)'\n', bytes[^1]);

        PrivilegeElevator.ClearCharArray(chars);
        PrivilegeElevator.ClearByteArray(bytes);
        Assert.All(chars, c => Assert.Equal('\0', c));
        Assert.All(bytes, b => Assert.Equal((byte)0, b));
    }

    [Fact]
    public void PrivilegeElevator_FallbackDetection_HandlesXdgSuAndPkexec()
    {
        Assert.True(PrivilegeElevator.ShouldFallbackFromXdgSu(
            3, "xdg-su: no graphical method available for invoking '/bin/true' as 'root'"));
        Assert.True(PrivilegeElevator.ShouldFallbackFromXdgSu(
            4, "xdg-su: no graphical method available"));
        Assert.False(PrivilegeElevator.ShouldFallbackFromXdgSu(4, ""));

        Assert.True(PrivilegeElevator.ShouldFallbackFromPkexec(127, ""));
        Assert.True(PrivilegeElevator.ShouldFallbackFromPkexec(1, "Error executing command as another user: No authentication agent found."));
        Assert.False(PrivilegeElevator.ShouldFallbackFromPkexec(126, ""));
    }
}
