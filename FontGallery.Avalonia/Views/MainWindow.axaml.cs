using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FontGallery.Controls;
using FontGallery.Models;
using FontGallery.Platform;
using FontGallery.Services;

namespace FontGallery.Views;

public partial class MainWindow : Window
{
    private readonly FontDiscoveryService _discovery = new();
    private readonly FontManagementService _fontManager = new();
    private readonly DispatcherTimer _debounce;
    private readonly SearchSuggestionPopup _suggestionPopup = new();
    private List<FontEntry> _allFonts = new();
    private CancellationTokenSource? _loadCts;
    private bool _updatingList;
    private bool _suppressSuggestionRefresh;
    private bool _initialLoadCompleted;
    private SearchHelpWindow? _helpWindow;

    /// <summary>Shared typeface LRU for font list item rendering.</summary>
    public SkiaTypefaceCache ListCache { get; } = new(100);

    public MainWindow()
    {
        InitializeComponent();
        Icon = LoadAppIcon();

        PreviewBox.Text = "The quick brown fox jumps over the lazy dog.";

        _debounce = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Normal, (sender, _) =>
        {
            if (sender is DispatcherTimer timer)
            {
                timer.Stop();
            }
            ApplyFilter();
        });

        SearchBox.TextChanged += (_, _) =>
        {
            _debounce.Stop();
            _debounce.Start();
            if (!_suppressSuggestionRefresh && SearchBox.IsFocused)
            {
                RefreshSuggestions(forceShowEmpty: false);
            }
        };

        SearchBox.KeyDown += OnSearchBoxKeyDown;
        SearchBox.LostFocus += (_, _) => _suggestionPopup.Hide();
        ScopeFilterBox.SelectionChanged += (_, _) => ApplyFilter();
        InstallButton.Click += async (_, _) => await InstallFontsAsync();
        RemoveButton.Click += async (_, _) => await RemoveSelectedFontAsync();
        RemoveFontMenuItem.Click += async (_, _) => await RemoveSelectedFontAsync();
        _suggestionPopup.SuggestionAccepted += (_, suggestion) => AcceptSuggestion(suggestion);
        HelpButton.Click += (_, _) => OpenHelpWindow();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        OverlayLayer.Children.Add(_suggestionPopup);
        SizeChanged += (_, _) =>
        {
            if (_suggestionPopup.IsOpen)
            {
                RefreshPopupPosition();
            }
        };

        FontList.SelectionChanged += (_, _) =>
        {
            if (!_updatingList)
            {
                UpdateSelection(FontList.SelectedItem as FontEntry);
            }
        };

        Loaded += async (_, _) => await LoadFontsAsync();
        Closed += (_, _) =>
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _debounce.Stop();
            ListCache.Dispose();
        };
    }

    /// <summary>Application icon shared by all windows (avares resource, see csproj).</summary>
    internal static WindowIcon? LoadAppIcon()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(
            new Uri("avares://FontGallery.Avalonia/Assets/icon.png"));
        return new WindowIcon(stream);
    }

    private async Task LoadFontsAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;

        Title = "FontGallery - Loading fonts...";
        SetControlsEnabled(false);
        LoadingStatus.Text = "Reading OpenType metadata and language coverage...";
        LoadingOverlay.IsVisible = true;

        var progress = new Progress<int>(count =>
            LoadingStatus.Text = $"Indexed {count:N0} fonts...");

        try
        {
            var discovered = await _discovery.DiscoverFontsAsync(token, progress);
            if (token.IsCancellationRequested)
            {
                return;
            }

            _allFonts = discovered;
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            // Window closed or load restarted.
        }
        catch (Exception ex)
        {
            Title = "FontGallery - Error loading fonts";
            LoadingStatus.Text = $"Failed to load system fonts: {ex.Message}";
            return;
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                LoadingOverlay.IsVisible = false;
                SetControlsEnabled(true);
                if (!_initialLoadCompleted)
                {
                    _initialLoadCompleted = true;
                    Dispatcher.UIThread.Post(() => SearchBox.Focus(), DispatcherPriority.Input);
                }
            }
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        SearchBox.IsEnabled = enabled;
        ScopeFilterBox.IsEnabled = enabled;
        InstallButton.IsEnabled = enabled;
        HelpButton.IsEnabled = enabled;
        RemoveButton.IsEnabled = enabled && FontList.SelectedItem is FontEntry;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.F)
        {
            if (SearchBox.IsEnabled)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
            e.Handled = true;
        }
    }

    private void ApplyFilter()
    {
        var raw = SearchBox.Text ?? string.Empty;
        IEnumerable<FontEntry> scopeFiltered = ScopeFilterBox.SelectedIndex switch
        {
            1 => _allFonts.Where(f => f.Scope == FontScope.User),
            2 => _allFonts.Where(f => f.Scope == FontScope.System),
            _ => _allFonts,
        };
        var filtered = FontSearchEngine.Filter(scopeFiltered, raw);

        var hasScopeFilter = ScopeFilterBox.SelectedIndex is 1 or 2;
        Title = string.IsNullOrWhiteSpace(raw) && !hasScopeFilter
            ? $"FontGallery ({_allFonts.Count} fonts)"
            : $"FontGallery ({filtered.Count} / {_allFonts.Count} fonts)";

        _updatingList = true;
        try
        {
            FontList.ItemsSource = filtered;
            FontList.SelectedIndex = filtered.Count > 0 ? 0 : -1;
        }
        finally
        {
            _updatingList = false;
        }
        UpdateSelection(FontList.SelectedItem as FontEntry);
    }

    private void UpdateSelection(FontEntry? entry)
    {
        RemoveButton.IsEnabled = entry is not null && SearchBox.IsEnabled;
        if (entry is null)
        {
            PreviewBox.SetFont(null, 0);
            AttributesView.Clear();
            return;
        }

        PreviewBox.SetFont(entry.FilePath, entry.FaceIndex);
        AttributesView.SetSections(BuildSections(entry));
    }

    private async Task InstallFontsAsync()
    {
        if (StorageProvider is null)
        {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Font Files to Install",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Font files")
                {
                    Patterns = ["*.ttf", "*.otf", "*.ttc", "*.otc"],
                },
            ],
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .ToList();

        if (paths.Count == 0)
        {
            return;
        }

        var choice = await FontActionDialog.ShowInstallDialogAsync(this, paths);
        if (choice is null)
        {
            return;
        }

        SetControlsEnabled(false);
        LoadingStatus.Text = choice.Scope == FontScope.System
            ? "Installing system font(s)..."
            : "Installing user font(s)...";
        LoadingOverlay.IsVisible = true;

        FontOperationResult result;
        try
        {
            result = await _fontManager.InstallFontsAsync(
                paths, choice.Scope, choice.OverwriteExisting, new SudoPasswordDialog.PromptAdapter(this));
        }
        finally
        {
            LoadingOverlay.IsVisible = false;
            SetControlsEnabled(true);
        }

        if (result.Cancelled)
        {
            return;
        }

        if (!result.Success)
        {
            await FontActionDialog.ShowMessageAsync(this, "Install Failed", "Could not install font(s)", result.ErrorMessage, result.Warnings);
            return;
        }

        if (result.Warnings.Count > 0)
        {
            await FontActionDialog.ShowMessageAsync(
                this,
                "Install Complete with Warnings",
                $"Installed {result.AffectedCount} font file(s).",
                "Some non-fatal warnings occurred:",
                result.Warnings);
        }

        await LoadFontsAsync();
    }

    private async Task RemoveSelectedFontAsync()
    {
        if (FontList.SelectedItem is not FontEntry entry)
        {
            return;
        }

        var affectedFaces = _allFonts
            .Where(f => string.Equals(f.FilePath, entry.FilePath, FontFileEnumerator.PathComparison))
            .Select(f => f.DisplayName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var isManaged = _fontManager.IsManagedByApp(entry.FilePath);
        var confirmed = await FontActionDialog.ShowRemoveDialogAsync(this, entry, affectedFaces, isManaged);
        if (!confirmed)
        {
            return;
        }

        // Release cached native handles before deletion so Windows does not reject removal due to file locks.
        PreviewBox.SetFont(null, 0);
        ListCache.Clear();

        SetControlsEnabled(false);
        LoadingStatus.Text = entry.Scope == FontScope.System
            ? "Removing system font..."
            : "Removing user font...";
        LoadingOverlay.IsVisible = true;

        FontOperationResult result;
        try
        {
            result = await _fontManager.RemoveFontFileAsync(
                entry.FilePath, entry.Scope, new SudoPasswordDialog.PromptAdapter(this));
        }
        finally
        {
            LoadingOverlay.IsVisible = false;
            SetControlsEnabled(true);
        }

        if (result.Cancelled)
        {
            UpdateSelection(FontList.SelectedItem as FontEntry);
            return;
        }

        if (!result.Success)
        {
            await FontActionDialog.ShowMessageAsync(this, "Remove Failed", "Could not remove font", result.ErrorMessage, result.Warnings);
            UpdateSelection(FontList.SelectedItem as FontEntry);
            return;
        }

        await LoadFontsAsync();
    }

    internal static List<AttributeSection> BuildSections(FontEntry entry)
    {
        var sections = new List<AttributeSection>();

        var identity = new AttributeSection("Identity");
        identity.Rows.Add(new AttributeRow("Family Name", entry.FamilyName));
        identity.Rows.Add(new AttributeRow("Full Name", entry.Metadata.FullName));
        if (!string.IsNullOrWhiteSpace(entry.Metadata.PostScriptName))
        {
            identity.Rows.Add(new AttributeRow("PostScript Name", entry.Metadata.PostScriptName));
        }
        sections.Add(identity);

        var characteristics = new AttributeSection("Characteristics");
        characteristics.Rows.Add(new AttributeRow("Weight", entry.FormatWeightDisplay()));
        if (entry.IsVariable && entry.VariableAxes.Count > 0)
        {
            characteristics.Rows.Add(new AttributeRow(
                "Variable Axes", string.Join(Environment.NewLine, entry.VariableAxes.Select(a => a.ToString()))));
        }
        characteristics.Rows.Add(new AttributeRow("Type", entry.FormatTypeDisplay()));
        characteristics.Rows.Add(new AttributeRow("Languages", FormatLanguages(entry.Languages)));
        if (entry.SpecialCharacters.Count > 0)
        {
            characteristics.Rows.Add(new AttributeRow("Special Characters", string.Join(", ", entry.SpecialCharacters)));
        }
        sections.Add(characteristics);

        if (entry.TypographyFeatures.Count > 0)
        {
            var typography = new AttributeSection("Typography");
            typography.Rows.Add(new AttributeRow("Typography Features", FormatTypographyFeatures(entry.TypographyFeatures)));
            sections.Add(typography);
        }

        var legal = new AttributeSection("File & Legal");
        legal.Rows.Add(new AttributeRow("Scope", entry.Scope == FontScope.User ? "User" : "System"));
        legal.Rows.Add(new AttributeRow("Format", entry.Format.ToUpperInvariant()));
        legal.Rows.Add(new AttributeRow("File Path", entry.FilePath));
        legal.Rows.Add(new AttributeRow("Glyph Count", entry.Metadata.GlyphCount.ToString("N0")));
        AddIfNotEmpty(legal, "Version", entry.Metadata.Version);
        AddIfNotEmpty(legal, "Designer", entry.Metadata.Designer);
        AddIfNotEmpty(legal, "Manufacturer", entry.Metadata.Manufacturer);
        AddIfNotEmpty(legal, "Copyright", entry.Metadata.Copyright);
        AddIfNotEmpty(legal, "License", entry.Metadata.LicenseDescription);
        AddIfNotEmpty(legal, "License URL", entry.Metadata.LicenseUrl);
        sections.Add(legal);

        return sections;
    }

    private static void AddIfNotEmpty(AttributeSection section, string name, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            section.Rows.Add(new AttributeRow(name, value));
        }
    }

    private static readonly Dictionary<string, string> LanguageDisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "English",
        ["zh"] = "Chinese",
        ["zh-hant"] = "Chinese (Traditional)",
        ["zh-hans"] = "Chinese (Simplified)",
        ["ja"] = "Japanese",
        ["ko"] = "Korean",
        ["cyrillic"] = "Cyrillic",
        ["greek"] = "Greek",
        ["arabic"] = "Arabic",
    };

    private static string FormatLanguages(HashSet<string> languages)
    {
        if (languages.Count == 0)
        {
            return string.Empty;
        }
        var hasSpecificZh = languages.Contains("zh-hant") || languages.Contains("zh-hans");
        var display = new List<string>();
        foreach (var code in languages.OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
        {
            if (hasSpecificZh && string.Equals(code, "zh", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            display.Add(LanguageDisplayNames.TryGetValue(code, out var friendly) ? friendly : code);
        }
        return string.Join(", ", display);
    }

    private static string FormatTypographyFeatures(List<string> features)
    {
        var parts = new List<string>(features.Count);
        foreach (var tag in features)
        {
            parts.Add(OpenTypeMetadataReader.FeatureDisplayNames.TryGetValue(tag, out var displayName)
                ? $"{tag} ({displayName})"
                : tag);
        }
        return string.Join(", ", parts);
    }

    // ---- search suggestions (Phase 3d) ----

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        if (ctrl && e.Key == Key.Space)
        {
            RefreshSuggestions(forceShowEmpty: true);
            e.Handled = true;
            return;
        }

        if (!_suggestionPopup.IsOpen)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down:
                _suggestionPopup.MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                _suggestionPopup.MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Tab:
            case Key.Enter:
                if (_suggestionPopup.SelectedSuggestion is { } selected)
                {
                    AcceptSuggestion(selected);
                    e.Handled = true;
                }
                break;
            case Key.Escape:
                _suggestionPopup.Hide();
                e.Handled = true;
                break;
        }
    }

    private void RefreshSuggestions(bool forceShowEmpty)
    {
        var text = SearchBox.Text ?? string.Empty;

        if (string.IsNullOrWhiteSpace(text) && !forceShowEmpty)
        {
            _suggestionPopup.Hide();
            return;
        }

        var suggestions = FontSearchEngine.GetSuggestions(text, SearchBox.CaretIndex, _allFonts);
        if (suggestions.Count == 0)
        {
            _suggestionPopup.Hide();
            return;
        }

        _suggestionPopup.Show(suggestions, SearchBox.Bounds.Width, GetPopupAnchor());
    }

    private Point GetPopupAnchor()
    {
        var relative = SearchBox.TranslatePoint(new Point(0, SearchBox.Bounds.Height + 1), OverlayLayer);
        return relative ?? new Point(0, 0);
    }

    private void RefreshPopupPosition()
    {
        var anchor = GetPopupAnchor();
        _suggestionPopup.Reposition(SearchBox.Bounds.Width, anchor);
    }

    private void AcceptSuggestion(SearchSuggestion suggestion)
    {
        var currentText = SearchBox.Text ?? string.Empty;
        var startIdx = Math.Max(0, Math.Min(suggestion.ReplaceStart, currentText.Length));
        var replaceLen = Math.Max(0, Math.Min(suggestion.ReplaceLength, currentText.Length - startIdx));
        var updatedText = currentText.Substring(0, startIdx) + suggestion.InsertText + currentText.Substring(startIdx + replaceLen);
        var newCaret = startIdx + suggestion.InsertText.Length;

        _suppressSuggestionRefresh = true;
        try
        {
            SearchBox.Text = updatedText;
            SearchBox.CaretIndex = Math.Clamp(newCaret, 0, updatedText.Length);
        }
        finally
        {
            _suppressSuggestionRefresh = false;
        }

        SearchBox.Focus();

        if (suggestion.KeepPopupOpen)
        {
            RefreshSuggestions(forceShowEmpty: true);
        }
        else
        {
            _suggestionPopup.Hide();
        }
    }

    // ---- search help (Phase 3d) ----

    private void OpenHelpWindow()
    {
        if (_helpWindow is null)
        {
            _helpWindow = new SearchHelpWindow();
            _helpWindow.ExampleQuerySelected += (_, query) => AppendQueryFragment(query);
            _helpWindow.Closed += (_, _) => _helpWindow = null;
        }

        if (_helpWindow.IsVisible)
        {
            _helpWindow.Activate();
        }
        else
        {
            _helpWindow.Show(this);
        }
    }

    private void AppendQueryFragment(string queryFragment)
    {
        if (string.IsNullOrWhiteSpace(queryFragment))
        {
            return;
        }

        var currentText = (SearchBox.Text ?? string.Empty).Trim();
        SearchBox.Text = string.IsNullOrEmpty(currentText) ? queryFragment : $"{currentText} {queryFragment}";
        SearchBox.Focus();
        SearchBox.CaretIndex = SearchBox.Text!.Length;
    }
}