using Avalonia.Controls;
using Avalonia.Threading;
using FontGallery.Platform;

namespace FontGallery.Views;

/// <summary>
/// Modal dialog that collects a single-use administrator password for <c>sudo -S -k</c>.
/// Clears the TextBox immediately on submit or close so the password is not retained in UI state.
/// </summary>
public partial class SudoPasswordDialog : Window
{
    private char[]? _result;

    public SudoPasswordDialog()
    {
        InitializeComponent();
        Icon = MainWindow.LoadAppIcon();

        AuthenticateButton.Click += (_, _) =>
        {
            var text = PasswordBox.Text ?? string.Empty;
            _result = text.ToCharArray();
            PasswordBox.Text = string.Empty;
            Close(_result);
        };

        CancelButton.Click += (_, _) =>
        {
            PasswordBox.Text = string.Empty;
            _result = null;
            Close(null);
        };

        Opened += (_, _) => PasswordBox.Focus();
        Closed += (_, _) => PasswordBox.Text = string.Empty;
    }

    public SudoPasswordDialog(string title, string description, string? errorMessage) : this()
    {
        Title = title;
        TitleText.Text = title;
        DescriptionText.Text = description;

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            ErrorText.Text = errorMessage;
            ErrorBanner.IsVisible = true;
        }
    }

    /// <summary>
    /// <see cref="IPasswordPrompt"/> implementation backed by <see cref="SudoPasswordDialog"/>.
    /// </summary>
    public sealed class PromptAdapter : IPasswordPrompt
    {
        private readonly Window _owner;

        public PromptAdapter(Window owner) => _owner = owner;

        public Task<char[]?> PromptAsync(string title, string description, string? errorMessage) =>
            Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var dialog = new SudoPasswordDialog(title, description, errorMessage);
                return await dialog.ShowDialog<char[]?>(_owner);
            });
    }
}
