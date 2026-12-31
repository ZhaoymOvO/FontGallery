using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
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
    private static readonly IBrush KeyBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x56, 0xDB));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));
    private static readonly IBrush ChipBack = new SolidColorBrush(Color.FromRgb(0xE8, 0xF0, 0xFE));
    private static readonly IBrush ChipBorder = new SolidColorBrush(Color.FromRgb(0xC5, 0xD9, 0xF8));

    public event EventHandler<string>? ExampleQuerySelected;

    public SearchHelpWindow()
    {
        InitializeComponent();
        Icon = MainWindow.LoadAppIcon();

        CardsHost.ItemsSource = FontSearchEngine.GetFilterDefinitions();
        CardsHost.ItemTemplate = new FuncDataTemplate<SearchFilterDefinition>((def, _) => BuildCard(def));

        Opened += (_, _) =>
        {
            if (Environment.GetCommandLineArgs().Contains("--demo-help"))
            {
                HelpCapture.IsArmed = true;
                HelpCapture.Rearm();
            }
        };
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
            Foreground = KeyBrush,
            FontWeight = FontWeight.Bold,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        });

        stack.Children.Add(new TextBlock { Text = def.Description, TextWrapping = TextWrapping.Wrap });

        if (def.Values.Count > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = $"Values: {string.Join(", ", def.Values)}",
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (def.ValueAliases.Count > 0)
        {
            var shortcuts = def.ValueAliases.Select(kvp => $"{kvp.Key}→{kvp.Value}");
            stack.Children.Add(new TextBlock
            {
                Text = $"Shortcuts: {string.Join(", ", shortcuts)}",
                Foreground = MutedBrush,
                TextWrapping = TextWrapping.Wrap,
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
                    Background = ChipBack,
                    BorderBrush = ChipBorder,
                    BorderThickness = new Thickness(1),
                    Foreground = KeyBrush,
                    FontSize = 12,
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
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0xD9, 0xD9)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10),
            Margin = new Thickness(0, 0, 0, 10),
        };
    }
}