using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using FontGallery.Models;

namespace FontGallery.Platform;

/// <summary>
/// UI-agnostic callback for requesting a single-use administrator password when neither
/// <c>xdg-su</c> nor <c>pkexec</c> can elevate on Linux.
/// </summary>
public interface IPasswordPrompt
{
    Task<char[]?> PromptAsync(string title, string description, string? errorMessage);
}

/// <summary>
/// Elevates system-scope font operations using native UAC on Windows, and
/// <c>geteuid() == 0 -&gt; xdg-su -&gt; pkexec -&gt; in-app sudo -S -k</c> on Linux.
/// Passwords are never persisted, cached, or logged, and buffers are zeroed immediately.
/// </summary>
public static class PrivilegeElevator
{
    private const int MaxSudoAttempts = 3;
    private const int Win32ErrorCancelled = 1223;

    private const UnixFileMode ReadableFileMode0644 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead |
        UnixFileMode.OtherRead;

    public static async Task<FontOperationResult> RunElevatedAsync(
        FontOperationRequest request,
        string actionDescription,
        IPasswordPrompt passwordPrompt,
        CancellationToken cancellationToken = default)
    {
        if (OperatingSystem.IsLinux() && IsRunningAsRoot())
        {
            return await Task.Run(() => PlatformFontRegistrar.Execute(request), cancellationToken);
        }

        var id = Guid.NewGuid().ToString("N");
        var manifestPath = Path.Combine(Path.GetTempPath(), $"fg-op-{id}.json");
        var resultPath = Path.Combine(Path.GetTempPath(), $"fg-res-{id}.json");
        request.ResultPath = resultPath;

        try
        {
            File.WriteAllText(manifestPath, request.ToJson(), Encoding.UTF8);
            PlatformFontRegistrar.TrySetUnixMode(manifestPath, ReadableFileMode0644);

            if (OperatingSystem.IsWindows())
            {
                return await RunElevatedWindowsAsync(manifestPath, resultPath, cancellationToken);
            }
            if (OperatingSystem.IsLinux())
            {
                return await RunElevatedLinuxAsync(manifestPath, resultPath, actionDescription, passwordPrompt, cancellationToken);
            }

            return FontOperationResult.Failure("System-scope privilege elevation is not supported on this operating system.");
        }
        catch (OperationCanceledException)
        {
            return FontOperationResult.CancelledResult();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            return FontOperationResult.Failure($"Failed to prepare elevated operation: {ex.Message}");
        }
        finally
        {
            TryDeleteFile(manifestPath);
            TryDeleteFile(resultPath);
        }
    }

    private static async Task<FontOperationResult> RunElevatedWindowsAsync(
        string manifestPath,
        string resultPath,
        CancellationToken cancellationToken)
    {
        var (exePath, _) = ResolveHelperExecutable();
        if (string.IsNullOrEmpty(exePath))
        {
            return FontOperationResult.Failure("Could not determine the executable path for elevation.");
        }

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"{ElevatedFontOpRunner.CliFlag} \"{manifestPath}\"",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return FontOperationResult.Failure("Failed to start the elevated helper process.");
            }
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == Win32ErrorCancelled)
        {
            return FontOperationResult.CancelledResult();
        }

        return ReadResultOrFailure(resultPath, "Elevated operation did not produce a result.");
    }

    private static async Task<FontOperationResult> RunElevatedLinuxAsync(
        string manifestPath,
        string resultPath,
        string actionDescription,
        IPasswordPrompt passwordPrompt,
        CancellationToken cancellationToken)
    {
        var (exePath, isAppImage) = ResolveHelperExecutable();
        if (string.IsNullOrEmpty(exePath))
        {
            return FontOperationResult.Failure("Could not determine the executable path for elevation.");
        }

        var hasDisplay = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) ||
                         !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

        // 1. Prefer xdg-su when available in a graphical session.
        if (hasDisplay && FindOnPath("xdg-su") is { } xdgSuPath)
        {
            var innerCmd = isAppImage
                ? $"APPIMAGE_EXTRACT_AND_RUN=1 {QuotePosix(exePath)} {ElevatedFontOpRunner.CliFlag} {QuotePosix(manifestPath)}"
                : $"{QuotePosix(exePath)} {ElevatedFontOpRunner.CliFlag} {QuotePosix(manifestPath)}";

            var (exitCode, stderr) = await RunCommandAsync(
                xdgSuPath, ["-c", innerCmd], cancellationToken);

            if (File.Exists(resultPath))
            {
                return ReadResultOrFailure(resultPath, "xdg-su completed without a readable result.");
            }
            if (exitCode != 0)
            {
                // xdg-su exits with code 3 or "no graphical method available" when no GUI su backend exists;
                // fall through to pkexec / in-app sudo instead of misclassifying as user cancellation.
                if (!ShouldFallbackFromXdgSu(exitCode, stderr))
                {
                    return FontOperationResult.CancelledResult();
                }
            }
        }

        // 2. Fallback to pkexec (Polkit native dialog) when available.
        if (hasDisplay && FindOnPath("pkexec") is { } pkexecPath)
        {
            var args = isAppImage
                ? new[] { "env", "APPIMAGE_EXTRACT_AND_RUN=1", exePath, ElevatedFontOpRunner.CliFlag, manifestPath }
                : new[] { exePath, ElevatedFontOpRunner.CliFlag, manifestPath };

            var (exitCode, stderr) = await RunCommandAsync(pkexecPath, args, cancellationToken);

            if (File.Exists(resultPath))
            {
                return ReadResultOrFailure(resultPath, "pkexec completed without a readable result.");
            }
            if (exitCode == 126)
            {
                return FontOperationResult.CancelledResult();
            }
            // Exit code 127 or no Polkit authentication agent -> fall through to in-app sudo dialog.
            if (!ShouldFallbackFromPkexec(exitCode, stderr))
            {
                return FontOperationResult.Failure(
                    string.IsNullOrWhiteSpace(stderr) ? $"pkexec failed with exit code {exitCode}." : stderr.Trim());
            }
        }

        // 3. Fallback to in-app single-use sudo authentication dialog (sudo -S -k).
        return await RunWithInAppSudoAsync(
            exePath, isAppImage, manifestPath, resultPath, actionDescription, passwordPrompt, cancellationToken);
    }

    private static async Task<FontOperationResult> RunWithInAppSudoAsync(
        string exePath,
        bool isAppImage,
        string manifestPath,
        string resultPath,
        string actionDescription,
        IPasswordPrompt passwordPrompt,
        CancellationToken cancellationToken)
    {
        if (FindOnPath("sudo") is not { } sudoPath)
        {
            return FontOperationResult.Failure("No elevation tool found (xdg-su, pkexec, or sudo).");
        }

        string? lastError = null;
        for (var attempt = 0; attempt < MaxSudoAttempts; attempt++)
        {
            var passwordChars = await passwordPrompt.PromptAsync(
                "Administrator Authentication Required",
                actionDescription,
                lastError);

            if (passwordChars is null)
            {
                return FontOperationResult.CancelledResult();
            }

            var psi = new ProcessStartInfo(sudoPath)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-S"); // read password from stdin
            psi.ArgumentList.Add("-k"); // invalidate/ignore cached timestamp (single-use)
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(string.Empty);
            psi.ArgumentList.Add("--");
            if (isAppImage)
            {
                // Pass via env after "--" so sudo's default env_reset does not strip it.
                psi.ArgumentList.Add("env");
                psi.ArgumentList.Add("APPIMAGE_EXTRACT_AND_RUN=1");
            }
            psi.ArgumentList.Add(exePath);
            psi.ArgumentList.Add(ElevatedFontOpRunner.CliFlag);
            psi.ArgumentList.Add(manifestPath);

            int exitCode;
            string stderr = string.Empty;

            using var process = Process.Start(psi);
            if (process is null)
            {
                ClearCharArray(passwordChars);
                return FontOperationResult.Failure("Failed to start sudo.");
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            var payload = EncodePasswordWithNewline(passwordChars);
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(payload, cancellationToken);
                await process.StandardInput.BaseStream.FlushAsync(cancellationToken);
            }
            catch (IOException)
            {
                // sudo may close stdin early on error.
            }
            finally
            {
                ClearByteArray(payload);
                ClearCharArray(passwordChars);
                try { process.StandardInput.Close(); } catch (IOException) { }
            }

            await process.WaitForExitAsync(cancellationToken);
            exitCode = process.ExitCode;
            try { _ = await stdoutTask; } catch (IOException) { }
            try { stderr = await stderrTask; } catch (IOException) { }

            if (File.Exists(resultPath))
            {
                return ReadResultOrFailure(resultPath, "sudo completed without a readable result.");
            }

            if (exitCode == 0)
            {
                return FontOperationResult.Failure("Elevated operation did not produce a result.");
            }

            if (IsFatalSudoError(stderr))
            {
                return FontOperationResult.Failure(stderr.Trim());
            }

            lastError = "Authentication failed. Please check your password and try again.";
        }

        return FontOperationResult.Failure("Authentication failed after multiple attempts.");
    }

    internal static (string? FileName, bool IsAppImage) ResolveHelperExecutable()
    {
        if (OperatingSystem.IsLinux())
        {
            var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
            if (!string.IsNullOrWhiteSpace(appImage) && File.Exists(appImage))
            {
                return (appImage, true);
            }
        }
        return (Environment.ProcessPath, false);
    }

    internal static string QuotePosix(string value) =>
        "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    internal static byte[] EncodePasswordWithNewline(char[] passwordChars)
    {
        var byteCount = Encoding.UTF8.GetByteCount(passwordChars);
        var buffer = new byte[byteCount + 1];
        Encoding.UTF8.GetBytes(passwordChars, 0, passwordChars.Length, buffer, 0);
        buffer[byteCount] = (byte)'\n';
        return buffer;
    }

    internal static void ClearCharArray(char[] chars) => Array.Clear(chars, 0, chars.Length);

    internal static void ClearByteArray(byte[] bytes) => Array.Clear(bytes, 0, bytes.Length);

    internal static bool ShouldFallbackFromXdgSu(int exitCode, string stderr) =>
        exitCode == 3 || IsMissingAgentError(stderr);

    internal static bool ShouldFallbackFromPkexec(int exitCode, string stderr) =>
        exitCode == 127 || IsMissingAgentError(stderr);

    private static bool IsFatalSudoError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
        {
            return false;
        }
        return stderr.Contains("not in the sudoers", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("command not found", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("cannot execute", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMissingAgentError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
        {
            return false;
        }
        return stderr.Contains("no graphical method", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("no authentication agent", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("not available", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("cannot open display", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("cannot connect", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("could not connect", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("no such file", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("command not found", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("not found", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(int ExitCode, string Stderr)> RunCommandAsync(
        string fileName,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi);
        if (process is null)
        {
            return (-1, $"Could not start {fileName}.");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        try { _ = await stdoutTask; } catch (IOException) { }
        var stderr = string.Empty;
        try { stderr = await stderrTask; } catch (IOException) { }
        return (process.ExitCode, stderr);
    }

    private static FontOperationResult ReadResultOrFailure(string resultPath, string fallbackMessage)
    {
        try
        {
            if (!File.Exists(resultPath))
            {
                return FontOperationResult.Failure(fallbackMessage);
            }
            return FontOperationResult.FromJson(File.ReadAllText(resultPath, Encoding.UTF8));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return FontOperationResult.Failure($"Failed to read operation result: {ex.Message}");
        }
    }

    private static string? FindOnPath(string executableName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv))
        {
            return null;
        }
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, executableName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool IsRunningAsRoot()
    {
        try
        {
            return geteuid() == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint geteuid();
}
