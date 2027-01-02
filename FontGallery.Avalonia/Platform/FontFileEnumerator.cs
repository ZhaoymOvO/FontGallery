using System.ComponentModel;
using System.Diagnostics;
using FontGallery.Models;

namespace FontGallery.Platform;

/// <summary>
/// Supplies the set of installed font files. Implementations must return deduplicated
/// absolute paths; face enumeration inside each file is the reader's job.
/// </summary>
public interface IFontFileEnumerator
{
    IEnumerable<string> EnumerateFontFiles();
}

public static class FontFileEnumerator
{
    private static readonly string[] FontExtensions = [".ttf", ".otf", ".ttc", ".otc"];

    public static IFontFileEnumerator CreateForCurrentPlatform()
    {
        if (OperatingSystem.IsLinux())
        {
            return new FontconfigFileEnumerator();
        }
        if (OperatingSystem.IsWindows())
        {
            return new DirectoryFileEnumerator(WindowsDirectories());
        }
        if (OperatingSystem.IsMacOS())
        {
            return new DirectoryFileEnumerator(MacDirectories());
        }
        return new DirectoryFileEnumerator(LinuxDirectories());
    }

    internal static IEnumerable<string> WindowsDirectories()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Fonts");
    }

    internal static IEnumerable<string> LinuxDirectories()
    {
        yield return "/usr/share/fonts";
        yield return "/usr/local/share/fonts";
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "fonts");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".fonts");
    }

    internal static IEnumerable<string> MacDirectories()
    {
        yield return "/System/Library/Fonts";
        yield return "/Library/Fonts";
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Fonts");
    }

    internal static bool IsFontFile(string path) =>
        FontExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    internal static StringComparer PathComparer =>
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    internal static StringComparison PathComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public static string GetXdgDataHome()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdg))
        {
            return xdg;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
    }

    public static string GetUserFontInstallDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "Windows", "Fonts");
        }
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Fonts");
        }
        return Path.Combine(GetXdgDataHome(), "fonts", "FontGallery");
    }

    public static string GetSystemFontInstallDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        }
        if (OperatingSystem.IsMacOS())
        {
            return "/Library/Fonts";
        }
        return "/usr/local/share/fonts/FontGallery";
    }

    public static IReadOnlyList<string> GetAllowedSystemFontRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            return [Environment.GetFolderPath(Environment.SpecialFolder.Fonts)];
        }
        if (OperatingSystem.IsMacOS())
        {
            return ["/Library/Fonts", "/System/Library/Fonts"];
        }
        return ["/usr/local/share/fonts", "/usr/share/fonts"];
    }

    public static IReadOnlyList<string> GetAllowedUserFontRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            return
            [
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "Windows", "Fonts"),
            ];
        }
        if (OperatingSystem.IsMacOS())
        {
            return [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Fonts")];
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return
        [
            Path.Combine(GetXdgDataHome(), "fonts"),
            Path.Combine(profile, ".fonts"),
            profile,
        ];
    }

    public static FontScope ClassifyScope(string filePath) =>
        ClassifyScope(filePath, GetAllowedUserFontRoots(), PathComparison);

    internal static FontScope ClassifyScope(
        string filePath,
        IEnumerable<string> userRoots,
        StringComparison comparison)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return FontScope.System;
        }

        foreach (var root in userRoots)
        {
            if (IsPathUnderRoot(filePath, root, comparison))
            {
                return FontScope.User;
            }
        }
        return FontScope.System;
    }

    internal static bool IsPathUnderRoot(string path, string root, StringComparison comparison)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
        {
            return false;
        }

        string fullPath;
        string fullRoot;
        try
        {
            fullPath = NormalizePathForComparison(path);
            fullRoot = NormalizePathForComparison(root);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (fullRoot.Length == 0)
        {
            return false;
        }

        var rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        return fullPath.StartsWith(rootWithSep, comparison);
    }

    private static string NormalizePathForComparison(string path)
    {
        var normalized = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        return Path.GetFullPath(normalized);
    }
}

/// <summary>
/// Linux primary source: fontconfig (respects /etc/fonts and per-user configuration,
/// accept/reject rules). Only the file list is taken; FC_INDEX encodes variable-font
/// named instances in its high 16 bits and is intentionally not used.
/// Falls back to directory scanning when fc-list is unavailable.
/// </summary>
public sealed class FontconfigFileEnumerator : IFontFileEnumerator
{
    public IEnumerable<string> EnumerateFontFiles()
    {
        var files = TryRunFcList();
        if (files is not null)
        {
            return files;
        }
        return new DirectoryFileEnumerator(FontFileEnumerator.LinuxDirectories()).EnumerateFontFiles();
    }

    private static List<string>? TryRunFcList()
    {
        try
        {
            var startInfo = new ProcessStartInfo("fc-list", "--format %{file}\\n")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            // Drain stdout and stderr concurrently so neither pipe buffer can deadlock
            // and WaitForExit reliably enforces the timeout if fc-list stalls.
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                return null;
            }
            var output = stdoutTask.GetAwaiter().GetResult();
            try { stderrTask.GetAwaiter().GetResult(); } catch (IOException) { }
            if (process.ExitCode != 0)
            {
                return null;
            }

            return output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>
/// Recursive directory scan with per-directory error tolerance (Windows font folders,
/// Linux fallback, macOS).
/// </summary>
public sealed class DirectoryFileEnumerator : IFontFileEnumerator
{
    private readonly IReadOnlyList<string> _roots;

    public DirectoryFileEnumerator(IEnumerable<string> roots) => _roots = roots.ToList();

    public IEnumerable<string> EnumerateFontFiles()
    {
        var seen = new HashSet<string>(FontFileEnumerator.PathComparer);
        foreach (var root in _roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                continue;
            }

            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                var dir = pending.Pop();
                string[] entries;
                try
                {
                    entries = Directory.GetFileSystemEntries(dir);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                foreach (var entry in entries)
                {
                    if (Directory.Exists(entry))
                    {
                        pending.Push(entry);
                    }
                    else if (FontFileEnumerator.IsFontFile(entry) && seen.Add(entry))
                    {
                        yield return entry;
                    }
                }
            }
        }
    }
}