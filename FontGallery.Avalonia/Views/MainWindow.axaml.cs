using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using FontGallery.Controls;
using FontGallery.Models;
using FontGallery.Services;

namespace FontGallery.Views;

public partial class MainWindow : Window
{
    private readonly FontDiscoveryService _discovery = new();
    private readonly DispatcherTimer _debounce;
    private readonly SearchSuggestionPopup _suggestionPopup = new();
    private List<FontEntry> _allFonts = new();
    private CancellationTokenSource? _loadCts;
    private bool _updatingList;
    private bool _suppressSuggestionRefresh;
    private SearchHelpWindow? _helpWindow;

    /// <summary>Shared typeface LRU for font list item rendering.</summary>
    public SkiaTypefaceCache ListCache { get; } = new(100);

    public MainWindow()
    {
        InitializeComponent();
        Icon = LoadAppIcon();

        PreviewBox.Text = "The quick brown fox jumps over the lazy dog.";

        if (Environment.GetCommandLineArgs().Contains("--preview-demo"))
        {
            PreviewBox.Text =
                "The quick brown fox jumps over the lazy dog.\n" +
                "繁體中文預覽：體國學書說對這為發會開關點網語繁，測試多行 wrap 與選取。\n" +
                "A very long line that must wrap across several visual lines because the preview area is not wide enough to hold it in one single line.";
            PreviewBox.SimulateSelect(46, 80);
        }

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
        _suggestionPopup.SuggestionAccepted += (_, suggestion) => AcceptSuggestion(suggestion);
        HelpButton.Click += (_, _) => OpenHelpWindow();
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
        SearchBox.IsEnabled = false;
        HelpButton.IsEnabled = false;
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
                SearchBox.IsEnabled = true;
                HelpButton.IsEnabled = true;
            }
        }

        // Capture hook runs after the overlay is hidden so the captured scene is final.
        MainCapture.IsArmed = true;
        MainCapture.Rearm();

        if (Environment.GetCommandLineArgs().Contains("--demo-3d"))
        {
            SearchBox.Text = "la";
            SearchBox.Focus();
            RefreshSuggestions(forceShowEmpty: false);
            DispatcherTimer.RunOnce(() =>
            {
                MainCapture.Rearm();
            }, TimeSpan.FromMilliseconds(400));
        }
        if (Environment.GetCommandLineArgs().Contains("--demo-type"))
        {
            // Simulates real typing: focus first, then change text (fires TextChanged auto-refresh)
            // through several successive values to exercise popup list replacement.
            SearchBox.Focus();
            var steps = new[] { "l", "la", "lan", "lang", "lang:", "lang:t", "lang:tc,", "lang:tc,j", "" };
            var step = 0;
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Normal, (s, _) =>
            {
                if (step >= steps.Length)
                {
                    ((DispatcherTimer)s!).Stop();
                    return;
                }
                SearchBox.Text = steps[step++];
                SearchBox.CaretIndex = SearchBox.Text!.Length;
            });
            timer.Start();
        }
        if (Environment.GetCommandLineArgs().Contains("--demo-help"))
        {
            OpenHelpWindow();
        }
    }

    private void ApplyFilter()
    {
        var raw = SearchBox.Text ?? string.Empty;
        var filtered = FontSearchEngine.Filter(_allFonts, raw);

        Title = string.IsNullOrWhiteSpace(raw)
            ? $"FontGallery ({_allFonts.Count} fonts)"
            : $"FontGallery ({filtered.Count} / {_allFonts.Count} fonts)";

        _updatingList = true;
        try
        {
            FontList.ItemsSource = filtered;
            // Optional verification hook: --select=N starts with row N selected.
            var selectArg = Environment.GetCommandLineArgs()
                .FirstOrDefault(a => a.StartsWith("--select=", StringComparison.Ordinal));
            var desired = 0;
            if (selectArg is not null && int.TryParse(selectArg["--select=".Length..], out var selectIndex) && _allFonts.Count > 0)
            {
                desired = Math.Clamp(selectIndex, 0, Math.Max(0, filtered.Count - 1));
            }
            FontList.SelectedIndex = filtered.Count > 0 ? desired : -1;
        }
        finally
        {
            _updatingList = false;
        }
        UpdateSelection(FontList.SelectedItem as FontEntry);
    }

    private void UpdateSelection(FontEntry? entry)
    {
        if (entry is null)
        {
            PreviewBox.SetFont(null, 0);
            AttributesView.Clear();
            return;
        }

        PreviewBox.SetFont(entry.FilePath, entry.FaceIndex);
        AttributesView.SetSections(BuildSections(entry));
    }

    private static List<AttributeSection> BuildSections(FontEntry entry)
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
        legal.Rows.Add(new AttributeRow("Format", entry.Format.ToUpperInvariant()));
        legal.Rows.Add(new AttributeRow("File Path", entry.FilePath));
        legal.Rows.Add(new AttributeRow("Glyph Count", entry.Metadata.GlyphCount.ToString("N0")));
        AddIfNotEmpty(legal, "Version", entry.Metadata.Version);
        AddIfNotEmpty(legal, "Designer", entry.Metadata.Designer);
        AddIfNotEmpty(legal, "Manufacturer", entry.Metadata.Manufacturer);
        AddIfNotEmpty(legal, "Copyright", entry.Metadata.Copyright);
        AddIfNotEmpty(legal, "License", entry.Metadata.LicenseDescription);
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