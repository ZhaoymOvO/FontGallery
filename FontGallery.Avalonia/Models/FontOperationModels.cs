using System.Text;
using System.Text.Json;

namespace FontGallery.Models;

/// <summary>
/// Kinds of font installation/removal operations executed directly or via elevated helper.
/// </summary>
public enum FontOperationKind
{
    Install,
    Remove,
}

/// <summary>
/// Serializable request passed to <c>--elevated-font-op</c> or executed directly for user scope.
/// </summary>
public sealed class FontOperationRequest
{
    public FontOperationKind Kind { get; set; }
    public FontScope Scope { get; set; }
    public List<string> SourcePaths { get; set; } = new();
    public List<string> TargetPaths { get; set; } = new();
    public bool OverwriteExisting { get; set; }
    public string ResultPath { get; set; } = string.Empty;
    public string? TargetDirectoryOverride { get; set; }

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", Kind.ToString());
            writer.WriteString("scope", Scope.ToString());
            writer.WriteBoolean("overwriteExisting", OverwriteExisting);
            writer.WriteString("resultPath", ResultPath);
            if (TargetDirectoryOverride is not null)
            {
                writer.WriteString("targetDirectoryOverride", TargetDirectoryOverride);
            }

            writer.WriteStartArray("sourcePaths");
            foreach (var p in SourcePaths)
            {
                writer.WriteStringValue(p);
            }
            writer.WriteEndArray();

            writer.WriteStartArray("targetPaths");
            foreach (var p in TargetPaths)
            {
                writer.WriteStringValue(p);
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static FontOperationRequest FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var req = new FontOperationRequest();

        if (root.TryGetProperty("kind", out var kindEl) &&
            Enum.TryParse<FontOperationKind>(kindEl.GetString(), ignoreCase: true, out var kind))
        {
            req.Kind = kind;
        }
        if (root.TryGetProperty("scope", out var scopeEl) &&
            Enum.TryParse<FontScope>(scopeEl.GetString(), ignoreCase: true, out var scope))
        {
            req.Scope = scope;
        }
        if (root.TryGetProperty("overwriteExisting", out var owEl))
        {
            req.OverwriteExisting = owEl.GetBoolean();
        }
        if (root.TryGetProperty("resultPath", out var rpEl))
        {
            req.ResultPath = rpEl.GetString() ?? string.Empty;
        }
        if (root.TryGetProperty("targetDirectoryOverride", out var tdoEl) &&
            tdoEl.ValueKind == JsonValueKind.String)
        {
            req.TargetDirectoryOverride = tdoEl.GetString();
        }
        if (root.TryGetProperty("sourcePaths", out var srcEl) && srcEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in srcEl.EnumerateArray())
            {
                var value = item.GetString();
                if (!string.IsNullOrEmpty(value))
                {
                    req.SourcePaths.Add(value);
                }
            }
        }
        if (root.TryGetProperty("targetPaths", out var dstEl) && dstEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in dstEl.EnumerateArray())
            {
                var value = item.GetString();
                if (!string.IsNullOrEmpty(value))
                {
                    req.TargetPaths.Add(value);
                }
            }
        }

        return req;
    }
}

/// <summary>
/// Serializable result produced by <c>PlatformFontRegistrar</c> / <c>ElevatedFontOpRunner</c>.
/// </summary>
public sealed class FontOperationResult
{
    public bool Success { get; set; }
    public bool Cancelled { get; set; }
    public int AffectedCount { get; set; }
    public List<string> InstalledPaths { get; set; } = new();
    public List<string> RemovedPaths { get; set; } = new();
    public string ErrorMessage { get; set; } = string.Empty;
    public List<string> Warnings { get; set; } = new();

    public static FontOperationResult CancelledResult() => new() { Cancelled = true };

    public static FontOperationResult Failure(string message) => new() { Success = false, ErrorMessage = message };

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("success", Success);
            writer.WriteBoolean("cancelled", Cancelled);
            writer.WriteNumber("affectedCount", AffectedCount);
            writer.WriteString("errorMessage", ErrorMessage);

            writer.WriteStartArray("installedPaths");
            foreach (var p in InstalledPaths)
            {
                writer.WriteStringValue(p);
            }
            writer.WriteEndArray();

            writer.WriteStartArray("removedPaths");
            foreach (var p in RemovedPaths)
            {
                writer.WriteStringValue(p);
            }
            writer.WriteEndArray();

            writer.WriteStartArray("warnings");
            foreach (var w in Warnings)
            {
                writer.WriteStringValue(w);
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static FontOperationResult FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var res = new FontOperationResult();

        if (root.TryGetProperty("success", out var sEl)) res.Success = sEl.GetBoolean();
        if (root.TryGetProperty("cancelled", out var cEl)) res.Cancelled = cEl.GetBoolean();
        if (root.TryGetProperty("affectedCount", out var aEl)) res.AffectedCount = aEl.GetInt32();
        if (root.TryGetProperty("errorMessage", out var eEl)) res.ErrorMessage = eEl.GetString() ?? string.Empty;

        if (root.TryGetProperty("installedPaths", out var ipEl) && ipEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in ipEl.EnumerateArray())
            {
                var v = item.GetString();
                if (!string.IsNullOrEmpty(v)) res.InstalledPaths.Add(v);
            }
        }
        if (root.TryGetProperty("removedPaths", out var rpEl) && rpEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in rpEl.EnumerateArray())
            {
                var v = item.GetString();
                if (!string.IsNullOrEmpty(v)) res.RemovedPaths.Add(v);
            }
        }
        if (root.TryGetProperty("warnings", out var wEl) && wEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in wEl.EnumerateArray())
            {
                var v = item.GetString();
                if (!string.IsNullOrEmpty(v)) res.Warnings.Add(v);
            }
        }

        return res;
    }
}
