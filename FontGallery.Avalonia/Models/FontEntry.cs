namespace FontGallery.Models;

/// <summary>
/// Represents a single list item in FontGallery:
/// merged by (LocalPath, FaceIndex) for Variable Fonts, or one entry per static font face.
/// Rendering resolves the exact face from (FilePath, FaceIndex); no GDI family-name
/// resolution is needed (unlike the legacy WinForms version).
/// </summary>
public class FontEntry
{
    public string GroupKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string FamilyName { get; set; } = string.Empty;
    public string SubfamilyName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public int FaceIndex { get; set; }
    public FontScope Scope { get; set; } = FontScope.System;
    public string Format { get; set; } = string.Empty;
    public bool IsVariable { get; set; }
    public int WeightClass { get; set; } = 400;
    public bool IsItalic { get; set; }
    public bool IsOblique { get; set; }
    public List<VariableAxisInfo> VariableAxes { get; set; } = new();
    public List<string> NamedInstances { get; set; } = new();
    public HashSet<string> Categories { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Languages { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> TypographyFeatures { get; set; } = new();
    public List<string> SpecialCharacters { get; set; } = new();
    public bool IsSymbolFont { get; set; }
    public FontMetadata Metadata { get; set; } = new();

    /// <summary>
    /// Formats the weight display string for both variable and static fonts.
    /// </summary>
    public string FormatWeightDisplay()
    {
        if (IsVariable)
        {
            var wghtAxis = VariableAxes.FirstOrDefault(a => string.Equals(a.Tag, "wght", StringComparison.Ordinal));
            if (wghtAxis is not null)
            {
                return wghtAxis.FormatRange();
            }
            return $"{WeightClass} (Variable)";
        }

        var weightLabel = GetWeightClassName(WeightClass);
        if (string.IsNullOrWhiteSpace(weightLabel))
        {
            return WeightClass.ToString();
        }
        return $"{WeightClass} ({weightLabel})";
    }

    /// <summary>
    /// Formats combined font classification and posture (e.g., "Sans-Serif, Normal").
    /// </summary>
    public string FormatTypeDisplay()
    {
        var parts = new List<string>();

        if (Categories.Contains("mono")) parts.Add("Monospace");
        if (Categories.Contains("serif")) parts.Add("Serif");
        if (Categories.Contains("sans")) parts.Add("Sans-Serif");
        if (Categories.Contains("script")) parts.Add("Script");
        if (Categories.Contains("display")) parts.Add("Display");
        if (Categories.Contains("symbol")) parts.Add("Symbol");

        if (IsItalic)
        {
            parts.Add("Italic");
        }
        else if (IsOblique)
        {
            parts.Add("Oblique");
        }
        else
        {
            parts.Add("Normal");
        }

        return string.Join(", ", parts);
    }

    private string GetWeightClassName(int weight)
    {
        switch (weight)
        {
            case 100: return "Thin";
            case 200: return "ExtraLight";
            case 300: return "Light";
            case 400: return "Regular";
            case 500: return "Medium";
            case 600: return "SemiBold";
            case 700: return "Bold";
            case 800: return "ExtraBold";
            case 900: return "Black";
            default:
                if (!string.IsNullOrWhiteSpace(SubfamilyName))
                {
                    return SubfamilyName;
                }
                return GetNearestWeightName(weight);
        }
    }

    private static string GetNearestWeightName(int weight)
    {
        if (weight <= 150) return "Thin";
        if (weight <= 250) return "ExtraLight";
        if (weight <= 350) return "Light";
        if (weight <= 450) return "Regular";
        if (weight <= 550) return "Medium";
        if (weight <= 650) return "SemiBold";
        if (weight <= 750) return "Bold";
        if (weight <= 850) return "ExtraBold";
        return "Black";
    }

    public override string ToString() => DisplayName;
}