using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using FontGallery.Models;

namespace FontGallery.Controls;

/// <summary>
/// Search suggestion dropdown drawn as an in-window overlay (NOT a Popup: the Win32/X11
/// popup window rendered blank and sat above other app windows). It is a child of the
/// main window's root grid, positioned under the search box by the owner.
/// Display text on the left, hint on the right, Up/Down/Tab/Enter/Escape and mouse click.
/// </summary>
public sealed class SearchSuggestionPopup : Border
{
    public const int MaxVisibleRows = 8;
    private const double RowHeight = 26;

    private readonly ListBox _listBox;
    private IReadOnlyList<SearchSuggestion> _items = Array.Empty<SearchSuggestion>();

    public event EventHandler<SearchSuggestion>? SuggestionAccepted;

    public SearchSuggestionPopup()
    {
        this[!BackgroundProperty] = new DynamicResourceExtension("FgCardBackgroundBrush");
        this[!BorderBrushProperty] = new DynamicResourceExtension("FgPopupBorderBrush");
        BorderThickness = new Thickness(1);
        BoxShadow = new BoxShadows(new BoxShadow { Blur = 8, OffsetY = 2, Color = Color.FromArgb(0x30, 0, 0, 0) });
        IsVisible = false;
        ZIndex = 200;

        _listBox = new ListBox
        {
            Focusable = false,
            Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<SearchSuggestion>((item, _) => BuildRow(item)),
            [!ListBox.BackgroundProperty] = new DynamicResourceExtension("FgCardBackgroundBrush"),
        };
        _listBox.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                new Setter(ListBoxItem.MinHeightProperty, 0d),
                new Setter(ListBoxItem.FocusableProperty, false),
                new Setter(ListBoxItem.BackgroundProperty, new DynamicResourceExtension("FgCardBackgroundBrush")),
                new Setter(ListBoxItem.ForegroundProperty, new DynamicResourceExtension("FgPrimaryForegroundBrush")),
            },
        });
        _listBox.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected"))
        {
            Setters =
            {
                new Setter(ListBoxItem.BackgroundProperty, new DynamicResourceExtension("FgSelectionBackgroundBrush")),
            },
        });
        _listBox.PointerReleased += (_, e) =>
        {
            if (_listBox.SelectedItem is SearchSuggestion suggestion)
            {
                SuggestionAccepted?.Invoke(this, suggestion);
            }
            e.Handled = true;
        };
        _listBox.PointerMoved += (_, e) =>
        {
            var idx = IndexFromPoint(e.GetPosition(_listBox));
            if (idx >= 0 && idx < _items.Count && idx != _listBox.SelectedIndex)
            {
                _listBox.SelectedIndex = idx;
            }
        };

        Child = _listBox;
        PointerPressed += (_, e) => e.Handled = true; // keep clicks from reaching the list underneath
        PointerReleased += (_, e) => e.Handled = true;
    }

    public bool IsOpen => IsVisible;

    public SearchSuggestion? SelectedSuggestion =>
        _listBox.SelectedIndex >= 0 && _listBox.SelectedIndex < _items.Count
            ? _items[_listBox.SelectedIndex]
            : null;

    public void Show(IReadOnlyList<SearchSuggestion> suggestions, double anchorWidth, Point anchorTopLeft)
    {
        if (suggestions.Count == 0)
        {
            Hide();
            return;
        }

        _items = suggestions;
        _listBox.ItemsSource = _items;
        _listBox.SelectedIndex = 0;

        var visibleCount = Math.Min(MaxVisibleRows, suggestions.Count);
        Width = Math.Max(260, anchorWidth);
        _listBox.Height = visibleCount * RowHeight;
        Canvas.SetLeft(this, anchorTopLeft.X);
        Canvas.SetTop(this, anchorTopLeft.Y);
        IsVisible = true;
    }

    public void Reposition(double anchorWidth, Point anchorTopLeft)
    {
        if (!IsVisible)
        {
            return;
        }
        Width = Math.Max(260, anchorWidth);
        Canvas.SetLeft(this, anchorTopLeft.X);
        Canvas.SetTop(this, anchorTopLeft.Y);
    }

    public void Hide()
    {
        if (IsVisible)
        {
            IsVisible = false;
        }
    }

    public void MoveSelection(int delta)
    {
        if (_items.Count == 0)
        {
            return;
        }
        var next = _listBox.SelectedIndex + delta;
        if (next < 0) next = _items.Count - 1;
        else if (next >= _items.Count) next = 0;
        _listBox.SelectedIndex = next;
    }

    private int IndexFromPoint(Point point)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            var container = _listBox.ContainerFromIndex(i);
            if (container is { } c && c.Bounds.Height > 0)
            {
                var top = c.Bounds.Y;
                if (point.Y >= top && point.Y <= top + c.Bounds.Height)
                {
                    return i;
                }
            }
        }
        return -1;
    }

    private static Control BuildRow(SearchSuggestion? item)
    {
        // Container recycling can briefly bind a recycled item to null while the
        // ItemsSource is being replaced — render an empty row instead of crashing.
        if (item is null)
        {
            return new Grid { Height = RowHeight - 2 };
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(8, 0),
            Height = RowHeight - 2,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var display = new TextBlock
        {
            Text = item.DisplayText,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 12, 0),
        };
        Grid.SetColumn(display, 0);

        var hint = new TextBlock
        {
            Text = item.Hint,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            TextTrimming = TextTrimming.CharacterEllipsis,
            [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("FgMutedForegroundBrush"),
        };
        Grid.SetColumn(hint, 1);

        grid.Children.Add(display);
        grid.Children.Add(hint);
        return grid;
    }
}