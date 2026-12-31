namespace FontGallery.Models;

/// <summary>
/// Holds descriptive OpenType metadata strings for a font face.
/// </summary>
public class FontMetadata
{
    public string FullName { get; set; } = string.Empty;
    public string PostScriptName { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Designer { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string Copyright { get; set; } = string.Empty;
    public string LicenseDescription { get; set; } = string.Empty;
    public string LicenseUrl { get; set; } = string.Empty;
    public int GlyphCount { get; set; }
}