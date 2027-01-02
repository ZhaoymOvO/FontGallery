using System.Text;
using System.Text.Json;
using FontGallery.Platform;

namespace FontGallery.Services;

/// <summary>
/// Tracks font files installed through FontGallery so the remove dialog can distinguish
/// app-managed fonts from OS/package-manager fonts.
/// </summary>
public sealed class ManagedFontsStore
{
    private readonly object _sync = new();
    private readonly string _storePath;
    private readonly bool _checkManagedDirectories;
    private HashSet<string> _managedPaths;

    public ManagedFontsStore(string? storePath = null, bool checkManagedDirectories = true)
    {
        _storePath = string.IsNullOrWhiteSpace(storePath) ? GetDefaultStorePath() : storePath;
        _checkManagedDirectories = checkManagedDirectories;
        _managedPaths = Load();
    }

    public static string GetDefaultStorePath()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FontGallery", "managed-fonts.json");
        }
        return Path.Combine(FontFileEnumerator.GetXdgDataHome(), "FontGallery", "managed-fonts.json");
    }

    public bool IsManaged(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var normalized = Normalize(filePath);
        lock (_sync)
        {
            if (_managedPaths.Contains(normalized))
            {
                return true;
            }
        }

        if (_checkManagedDirectories && OperatingSystem.IsLinux())
        {
            if (FontFileEnumerator.IsPathUnderRoot(filePath, FontFileEnumerator.GetUserFontInstallDirectory(), FontFileEnumerator.PathComparison) ||
                FontFileEnumerator.IsPathUnderRoot(filePath, FontFileEnumerator.GetSystemFontInstallDirectory(), FontFileEnumerator.PathComparison))
            {
                return true;
            }
        }

        return false;
    }

    public void MarkInstalled(IEnumerable<string> paths)
    {
        lock (_sync)
        {
            var changed = false;
            foreach (var p in paths)
            {
                if (!string.IsNullOrWhiteSpace(p) && _managedPaths.Add(Normalize(p)))
                {
                    changed = true;
                }
            }
            if (changed)
            {
                Save();
            }
        }
    }

    public void MarkRemoved(IEnumerable<string> paths)
    {
        lock (_sync)
        {
            var changed = false;
            foreach (var p in paths)
            {
                if (!string.IsNullOrWhiteSpace(p) && _managedPaths.Remove(Normalize(p)))
                {
                    changed = true;
                }
            }
            if (changed)
            {
                Save();
            }
        }
    }

    private HashSet<string> Load()
    {
        var set = new HashSet<string>(FontFileEnumerator.PathComparer);
        try
        {
            if (!File.Exists(_storePath))
            {
                return set;
            }
            var json = File.ReadAllText(_storePath, Encoding.UTF8);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    var value = item.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        set.Add(Normalize(value));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fault-tolerant: start with an empty store if unreadable or corrupt.
        }
        return set;
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_storePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartArray();
                foreach (var path in _managedPaths.OrderBy(p => p, FontFileEnumerator.PathComparer))
                {
                    writer.WriteStringValue(path);
                }
                writer.WriteEndArray();
            }
            File.WriteAllBytes(_storePath, stream.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort persistence; do not fail font install/remove if metadata store is unwritable.
        }
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
