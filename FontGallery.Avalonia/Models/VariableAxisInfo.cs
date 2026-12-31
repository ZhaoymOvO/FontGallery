using System.Globalization;

namespace FontGallery.Models;

/// <summary>
/// Describes a single variation axis from the OpenType fvar table.
/// </summary>
public class VariableAxisInfo
{
    public string Tag { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public double MinValue { get; set; }
    public double DefaultValue { get; set; }
    public double MaxValue { get; set; }

    /// <summary>
    /// Formats the axis range as "&lt;min&gt;–&lt;max&gt; (default &lt;default&gt;)".
    /// </summary>
    public string FormatRange()
    {
        var minText = MinValue.ToString("0.##", CultureInfo.InvariantCulture);
        var maxText = MaxValue.ToString("0.##", CultureInfo.InvariantCulture);
        var defaultText = DefaultValue.ToString("0.##", CultureInfo.InvariantCulture);
        return $"{minText}–{maxText} (default {defaultText})";
    }

    /// <summary>
    /// Returns a human-readable standard name for common OpenType variation axis tags.
    /// </summary>
    public static string GetStandardAxisName(string tag)
    {
        if (string.IsNullOrEmpty(tag))
        {
            return string.Empty;
        }

        return tag switch
        {
            "wght" => "Weight",
            "wdth" => "Width",
            "opsz" => "Optical Size",
            "slnt" => "Slant",
            "ital" => "Italic",
            "GRAD" => "Grade",
            _ => tag,
        };
    }

    public override string ToString()
    {
        var label = string.IsNullOrWhiteSpace(Name) ? GetStandardAxisName(Tag) : Name;
        return $"{label} ({Tag}): {FormatRange()}";
    }
}