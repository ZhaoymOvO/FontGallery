using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FontGallery.Models;

namespace FontGallery.Controls;

/// <summary>
/// Attributes viewer: titled groups and name/value rows with long-value collapse/expand,
/// row selection, Ctrl+C copy (value only) and a context menu (copy value / copy row).
/// Layout is AXAML-less code-built so the implicit data templates can be the single
/// source of row/group visuals.
/// </summary>
public sealed class FontAttributesView : UserControl
{
    private const string CopyValueText = "Copy Value";
    private const string CopyRowText = "Copy Row";

    private static readonly IBrush GroupTitleBrush = new SolidColorBrush(Color.FromRgb(0, 51, 153));
    private static readonly IBrush RowDividerBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
    private static readonly IBrush SelectedBackBrush = new SolidColorBrush(Color.FromRgb(0xCC, 0xE8, 0xFF));
    private static readonly IBrush SelectedBorderBrush = new SolidColorBrush(Color.FromRgb(0x99, 0xD1, 0xFF));
    private static readonly IBrush LinkBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x56, 0xDB));
    private static readonly IBrush NormalForeground = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F));
    private static readonly IBrush MutedForeground = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));
    private static readonly IBrush Transparent = Brushes.Transparent;

    private readonly ScrollViewer _scroller;
    private readonly ItemsControl _items;
    private readonly ObservableCollection<AttributeItem> _displayItems = new();
    private readonly List<AttributeRow> _allRows = new();
    private AttributeRow? _selectedRow;

    public FontAttributesView()
    {
        _items = new ItemsControl
        {
            ItemsSource = _displayItems,
            ItemTemplate = new FuncDataTemplate<AttributeItem>((item, _) => BuildItemVisual(item)),
        };

        _scroller = new ScrollViewer
        {
            Content = _items,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        Content = _scroller;
        Focusable = true;

        AddHandler(KeyDownEvent, OnKeyDown);
        ContextMenu = BuildContextMenu();
    }

    /// <summary>Replaces all displayed attribute sections and resets scroll position to the top.</summary>
    public void SetSections(IEnumerable<AttributeSection> sections)
    {
        _displayItems.Clear();
        _allRows.Clear();
        _selectedRow = null;

        foreach (var section in sections)
        {
            if (section.Rows.Count == 0)
            {
                continue;
            }

            _displayItems.Add(new AttributeSectionItem(section));
            foreach (var row in section.Rows)
            {
                _allRows.Add(row);
                _displayItems.Add(new AttributeRowItem(row));
            }
        }

        _scroller.Offset = new Vector(0, 0);
    }

    public void Clear() => SetSections(Array.Empty<AttributeSection>());

    private Control BuildItemVisual(AttributeItem item)
    {
        switch (item)
        {
            case AttributeSectionItem sectionItem:
                return BuildSectionHeader(sectionItem.Title);
            case AttributeRowItem rowItem:
                return BuildRowVisual(rowItem.Row);
            default:
                return new Control();
        }
    }

    private Control BuildSectionHeader(string title)
    {
        var text = new TextBlock
        {
            Text = title,
            Foreground = GroupTitleBrush,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(10, 8, 10, 4),
        };
        return text;
    }

    private Control BuildRowVisual(AttributeRow row)
    {
        var nameBlock = new TextBlock
        {
            Text = row.Name,
            Foreground = MutedForeground,
            Width = 150,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
        };

        var valueBlock = new TextBlock
        {
            Foreground = NormalForeground,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
        };
        valueBlock.Bind(TextBlock.TextProperty, new ReflectionBinding(nameof(AttributeRow.DisplayValue)) { Source = row });

        var valuePanel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 2 };
        valuePanel.Children.Add(valueBlock);

        if (row.IsCollapsible)
        {
            var toggle = new Button
            {
                Padding = new Thickness(0),
                Background = Transparent,
                BorderThickness = new Thickness(0),
                Foreground = LinkBrush,
                FontSize = 11,
                Cursor = new Cursor(StandardCursorType.Hand),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            toggle.Bind(Button.ContentProperty, new ReflectionBinding(nameof(AttributeRow.ToggleText)) { Source = row });
            toggle.Click += (_, e) =>
            {
                row.ToggleExpanded();
                e.Handled = true;
            };
            valuePanel.Children.Add(toggle);
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,*"),
        };
        Grid.SetColumn(nameBlock, 0);
        Grid.SetColumn(valuePanel, 1);
        grid.Children.Add(nameBlock);
        grid.Children.Add(valuePanel);

        var border = new Border
        {
            Child = grid,
            Padding = new Thickness(10, 4, 10, 4),
            Background = Transparent,
            BorderBrush = RowDividerBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
        };

        border.PointerPressed += (_, e) =>
        {
            SelectRow(row);
            e.Handled = true;
        };

        // Highlight selected row when this row's IsSelected (or any row's) changes.
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AttributeRow.IsSelected))
            {
                border.Background = row.IsSelected ? SelectedBackBrush : Transparent;
                border.BorderBrush = row.IsSelected ? SelectedBorderBrush : RowDividerBrush;
            }
        };

        return border;
    }

    private void SelectRow(AttributeRow row)
    {
        if (_selectedRow == row)
        {
            return;
        }
        if (_selectedRow is not null)
        {
            _selectedRow.IsSelected = false;
        }
        _selectedRow = row;
        row.IsSelected = true;
        Focus();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.C)
        {
            _ = CopySelectedAsync(includeName: false);
            e.Handled = true;
        }
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        var copyValue = new MenuItem { Header = CopyValueText };
        copyValue.Click += (_, _) => _ = CopySelectedAsync(includeName: false);
        var copyRow = new MenuItem { Header = CopyRowText };
        copyRow.Click += (_, _) => _ = CopySelectedAsync(includeName: true);
        menu.Items.Add(copyValue);
        menu.Items.Add(copyRow);
        return menu;
    }

    private async Task CopySelectedAsync(bool includeName)
    {
        if (_selectedRow is null)
        {
            return;
        }
        var text = includeName ? $"{_selectedRow.Name}: {_selectedRow.FullValue}" : _selectedRow.FullValue;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}