using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FontGallery.Models;

/// <summary>
/// One attribute name/value row in the attributes panel. Owns collapse state:
/// long values (more than 3 lines or 220 chars) start collapsed to a ~190-char preview.
/// </summary>
public sealed class AttributeRow : INotifyPropertyChanged
{
    public const int CollapseLengthThreshold = 220;
    public const int CollapseLineThreshold = 3;
    public const int CollapsedPreviewChars = 190;

    private bool _isExpanded;
    private bool _isSelected;

    public AttributeRow(string name, string value)
    {
        Name = name ?? string.Empty;
        FullValue = value ?? string.Empty;
        IsCollapsible = TryCollapse(FullValue, out var collapsed);
        CollapsedValue = IsCollapsible ? collapsed : FullValue;
    }

    public string Name { get; }
    public string FullValue { get; }
    public string CollapsedValue { get; }
    public bool IsCollapsible { get; }

    /// <summary>Value shown in the UI: collapsed preview or full value.</summary>
    public string DisplayValue => IsCollapsible && !_isExpanded ? CollapsedValue : FullValue;

    /// <summary>Label of the toggle link; null when the row is not collapsible.</summary>
    public string ToggleText => !IsCollapsible ? string.Empty : _isExpanded ? "click to collapse" : "click to expand";

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded != value)
            {
                _isExpanded = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayValue));
                OnPropertyChanged(nameof(ToggleText));
            }
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public void ToggleExpanded() => IsExpanded = !IsExpanded;

    private static bool TryCollapse(string value, out string preview)
    {
        preview = value;
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var normalized = value.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var exceedsLines = lines.Length > CollapseLineThreshold;
        var exceedsLength = value.Length > CollapseLengthThreshold;
        if (!exceedsLines && !exceedsLength)
        {
            return false;
        }

        var candidate = exceedsLines
            ? string.Join("\n", lines.Take(CollapseLineThreshold))
            : value;

        if (candidate.Length > CollapsedPreviewChars)
        {
            var cut = candidate.LastIndexOfAny([' ', ',', ';', '\n'], CollapsedPreviewChars);
            if (cut < CollapsedPreviewChars / 2)
            {
                cut = CollapsedPreviewChars;
            }
            candidate = candidate.Substring(0, cut).TrimEnd(' ', ',', ';', '\r', '\n');
        }

        preview = candidate + "...";
        return true;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One titled group of attribute rows (Identity / Characteristics / Typography / File &amp; Legal).</summary>
public sealed class AttributeSection
{
    public AttributeSection(string title, IEnumerable<AttributeRow>? rows = null)
    {
        Title = title ?? string.Empty;
        Rows = rows is not null ? new ObservableCollection<AttributeRow>(rows) : new ObservableCollection<AttributeRow>();
    }

    public string Title { get; }
    public ObservableCollection<AttributeRow> Rows { get; }
}

/// <summary>A display item for the attributes panel: either a {Section} or a {Row}.</summary>
public abstract class AttributeItem
{
}

public sealed class AttributeSectionItem : AttributeItem
{
    public AttributeSectionItem(AttributeSection section) => Section = section;
    public AttributeSection Section { get; }
    public string Title => Section.Title;
}

public sealed class AttributeRowItem : AttributeItem
{
    public AttributeRowItem(AttributeRow row) => Row = row;
    public AttributeRow Row { get; }
}