using Avalonia.Controls;
using FontGallery.Models;

namespace FontGallery.Views;

/// <summary>
/// Result returned by <see cref="FontActionDialog.ShowInstallDialogAsync"/>.
/// </summary>
public sealed record InstallDialogChoice(FontScope Scope, bool OverwriteExisting);

/// <summary>
/// Reusable themed modal dialog for font install options, remove confirmation
/// (with multi-face and non-app-managed warnings), and error reporting.
/// </summary>
public partial class FontActionDialog : Window
{
    public FontActionDialog()
    {
        InitializeComponent();
        Icon = MainWindow.LoadAppIcon();

        CancelButton.Click += (_, _) => Close(false);
        ConfirmButton.Click += (_, _) => Close(true);
    }

    public static async Task<InstallDialogChoice?> ShowInstallDialogAsync(
        Window owner,
        IReadOnlyList<string> sourcePaths)
    {
        var dialog = new FontActionDialog
        {
            Title = "Install Fonts",
        };
        dialog.HeadingText.Text = sourcePaths.Count == 1
            ? "Install 1 font file"
            : $"Install {sourcePaths.Count} font files";
        dialog.BodyText.Text = "Choose whether to install these fonts for the current user or for all users on this computer.";
        dialog.DetailsText.Text = string.Join(Environment.NewLine, sourcePaths.Select(Path.GetFileName));
        dialog.DetailsBorder.IsVisible = true;
        dialog.InstallOptionsPanel.IsVisible = true;
        dialog.ConfirmButton.Content = "Install";

        var accepted = await dialog.ShowDialog<bool>(owner);
        if (!accepted)
        {
            return null;
        }

        var scope = dialog.SystemScopeRadio.IsChecked == true ? FontScope.System : FontScope.User;
        var overwrite = dialog.OverwriteCheckBox.IsChecked == true;
        return new InstallDialogChoice(scope, overwrite);
    }

    public static async Task<bool> ShowRemoveDialogAsync(
        Window owner,
        FontEntry entry,
        IReadOnlyList<string> affectedFaceNames,
        bool isManagedByApp)
    {
        var dialog = new FontActionDialog
        {
            Title = "Remove Font",
        };
        var scopeLabel = entry.Scope == FontScope.User ? "User" : "System";
        dialog.HeadingText.Text = $"Remove \"{entry.DisplayName}\"?";
        dialog.BodyText.Text = $"Scope: {scopeLabel}{Environment.NewLine}File: {entry.FilePath}";

        if (!isManagedByApp)
        {
            dialog.WarningText.Text =
                "Warning: This font was not installed by FontGallery. Removing it may affect the operating system or packages managed outside this app.";
            dialog.WarningBanner.IsVisible = true;
        }

        if (affectedFaceNames.Count > 1)
        {
            dialog.DetailsText.Text =
                $"This collection file contains {affectedFaceNames.Count} font faces that will all be removed:{Environment.NewLine}" +
                string.Join(Environment.NewLine, affectedFaceNames.Select(n => $"• {n}"));
            dialog.DetailsBorder.IsVisible = true;
        }

        dialog.ConfirmButton.Content = "Remove";
        return await dialog.ShowDialog<bool>(owner);
    }

    public static async Task ShowMessageAsync(Window owner, string title, string heading, string message, IReadOnlyList<string>? details = null)
    {
        var dialog = new FontActionDialog
        {
            Title = title,
        };
        dialog.HeadingText.Text = heading;
        dialog.BodyText.Text = message;
        if (details is { Count: > 0 })
        {
            dialog.DetailsText.Text = string.Join(Environment.NewLine, details);
            dialog.DetailsBorder.IsVisible = true;
        }
        dialog.CancelButton.IsVisible = false;
        dialog.ConfirmButton.Content = "OK";
        await dialog.ShowDialog<bool>(owner);
    }
}
