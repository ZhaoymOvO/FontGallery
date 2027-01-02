using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using FontGallery.Models;
using FontGallery.Services;

namespace FontGallery.Views;

/// <summary>
/// "Search Syntax Guide" window rendered dynamically from FontSearchEngine.GetFilterDefinitions():
/// one card per filter key with aliases, description, values, value shortcuts and clickable
/// example chips that append the query fragment to the search box.
/// </summary>
public partial class SearchHelpWindow : Window
{
    public event EventHandler<string>? ExampleQuerySelected;

    public SearchHelpWindow()
    {
        InitializeComponent();
        Icon = MainWindow.LoadAppIcon();

        CardsHost.ItemsSource = FontSearchEngine.GetFilterDefinitions();
        CardsHost.ItemTemplate = new FuncDataTemplate<SearchFilterDefinition>((def, _) => BuildCard(def));
    }

    private Control BuildCard(SearchFilterDefinition def)
    {
        var stack = new StackPanel { Spacing = 3 };

        var header = $"{def.Key}:";
        if (def.Aliases.Count > 0)
        {
            header += $"   (aliases: {string.Join(", ", def.Aliases.Select(a => a + ":"))})";
        }
        stack.Children.Add(new TextBlock
        {
            Text = header,
            FontWeight = FontWeight.Bold,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("FgAccentForegroundBrush"),
        });

        stack.Children.Add(new TextBlock { Text = def.Description, TextWrapping = TextWrapping.Wrap });

        if (def.Values.Count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"Values: {string.Join(", ", def.Values)}",
                TextWrapping = TextWrapping.Wrap,
                [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("FgMutedForegroundBrush"),
            });
        }

        if (def.ValueAliases.Count > 0)
        {
            var shortcuts = def.ValueAliases.Select(kvp => $"{kvp.Key}→{kvp.Value}");
            stack.Children.Add(new TextBlock
            {
                Text = $"Shortcuts: {string.Join(", ", shortcuts)}",
                TextWrapping = TextWrapping.Wrap,
                [!TextBlock.ForegroundProperty] = new DynamicResourceExtension("FgMutedForegroundBrush"),
            });
        }

        if (def.Examples.Count > 0)
        {
            var examples = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            foreach (var example in def.Examples)
            {
                var chip = new Button
                {
                    Content = example,
                    Padding = new Thickness(6, 2),
                    Margin = new Thickness(0, 0, 6, 4),
                    BorderThickness = new Thickness(1),
                    FontSize = 12,
                    [!Button.BackgroundProperty] = new DynamicResourceExtension("FgChipBackgroundBrush"),
                    [!Button.BorderBrushProperty] = new DynamicResourceExtension("FgChipBorderBrush"),
                    [!Button.ForegroundProperty] = new DynamicResourceExtension("FgAccentForegroundBrush"),
                };
                var query = example;
                chip.Click += (_, _) => ExampleQuerySelected?.Invoke(this, query);
                examples.Children.Add(chip);
            }
            stack.Children.Add(examples);
        }

        return new Border
        {
            Child = stack,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10),
            Margin = new Thickness(0, 0, 0, 10),
            [!Border.BackgroundProperty] = new DynamicResourceExtension("FgCardBackgroundBrush"),
            [!Border.BorderBrushProperty] = new DynamicResourceExtension("FgBorderBrush"),
        };
    }
}