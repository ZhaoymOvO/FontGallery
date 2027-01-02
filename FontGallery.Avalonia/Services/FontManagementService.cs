using FontGallery.Models;
using FontGallery.Platform;

namespace FontGallery.Services;

/// <summary>
/// High-level coordinator for installing and removing user- or system-scope fonts,
/// routing system-scope changes through <see cref="PrivilegeElevator"/> and updating
/// <see cref="ManagedFontsStore"/> on success.
/// </summary>
public sealed class FontManagementService
{
    private readonly ManagedFontsStore _managedStore;

    public FontManagementService(ManagedFontsStore? managedStore = null) =>
        _managedStore = managedStore ?? new ManagedFontsStore();

    public bool IsManagedByApp(string filePath) => _managedStore.IsManaged(filePath);

    public async Task<FontOperationResult> InstallFontsAsync(
        IReadOnlyList<string> sourcePaths,
        FontScope scope,
        bool overwriteExisting,
        IPasswordPrompt passwordPrompt,
        CancellationToken cancellationToken = default)
    {
        var request = new FontOperationRequest
        {
            Kind = FontOperationKind.Install,
            Scope = scope,
            SourcePaths = sourcePaths.ToList(),
            OverwriteExisting = overwriteExisting,
        };

        FontOperationResult result;
        if (scope == FontScope.User)
        {
            result = await Task.Run(() => PlatformFontRegistrar.Execute(request), cancellationToken);
        }
        else
        {
            var names = string.Join(", ", sourcePaths.Select(Path.GetFileName).Take(3));
            if (sourcePaths.Count > 3)
            {
                names += $" (+{sourcePaths.Count - 3} more)";
            }
            var description = $"Install system font(s): {names}";
            result = await PrivilegeElevator.RunElevatedAsync(request, description, passwordPrompt, cancellationToken);
        }

        if (result.Success && result.InstalledPaths.Count > 0)
        {
            _managedStore.MarkInstalled(result.InstalledPaths);
        }
        return result;
    }

    public async Task<FontOperationResult> RemoveFontFileAsync(
        string filePath,
        FontScope scope,
        IPasswordPrompt passwordPrompt,
        CancellationToken cancellationToken = default)
    {
        var request = new FontOperationRequest
        {
            Kind = FontOperationKind.Remove,
            Scope = scope,
            TargetPaths = [filePath],
        };

        FontOperationResult result;
        if (scope == FontScope.User)
        {
            result = await Task.Run(() => PlatformFontRegistrar.Execute(request), cancellationToken);
        }
        else
        {
            var description = $"Remove system font: {Path.GetFileName(filePath)}";
            result = await PrivilegeElevator.RunElevatedAsync(request, description, passwordPrompt, cancellationToken);
        }

        if (result.Success && result.RemovedPaths.Count > 0)
        {
            _managedStore.MarkRemoved(result.RemovedPaths);
        }
        return result;
    }
}
