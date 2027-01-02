using Avalonia;
using FontGallery.Platform;

namespace FontGallery;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length >= 2 && string.Equals(args[0], ElevatedFontOpRunner.CliFlag, StringComparison.Ordinal))
        {
            return ElevatedFontOpRunner.Run(args[1]);
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}