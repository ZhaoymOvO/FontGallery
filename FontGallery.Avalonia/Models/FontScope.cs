namespace FontGallery.Models;

/// <summary>
/// Distinguishes system-wide installed fonts from per-user installed fonts.
/// </summary>
public enum FontScope
{
    System,
    User,
}
