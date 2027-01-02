using System.Text;
using FontGallery.Models;

namespace FontGallery.Platform;

/// <summary>
/// Non-GUI helper entrypoint executed when FontGallery is launched with
/// <c>--elevated-font-op &lt;manifestPath&gt;</c>. Validates and executes the font operation
/// and writes a readable JSON result file for the parent process.
/// </summary>
public static class ElevatedFontOpRunner
{
    public const string CliFlag = "--elevated-font-op";

    private const UnixFileMode ReadableFileMode0644 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead |
        UnixFileMode.OtherRead;

    public static int Run(string manifestPath, bool skipSystemNotification = false)
    {
        if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
        {
            return 1;
        }

        FontOperationRequest request;
        try
        {
            var json = File.ReadAllText(manifestPath, Encoding.UTF8);
            request = FontOperationRequest.FromJson(json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return 1;
        }

        FontOperationResult result;
        try
        {
            result = PlatformFontRegistrar.Execute(request, skipSystemNotification);
        }
        catch (Exception ex)
        {
            result = FontOperationResult.Failure(ex.Message);
        }

        if (!string.IsNullOrWhiteSpace(request.ResultPath))
        {
            try
            {
                var dir = Path.GetDirectoryName(request.ResultPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(request.ResultPath, result.ToJson(), Encoding.UTF8);
                PlatformFontRegistrar.TrySetUnixMode(request.ResultPath, ReadableFileMode0644);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 1;
            }
        }

        return result.Success ? 0 : 1;
    }
}
