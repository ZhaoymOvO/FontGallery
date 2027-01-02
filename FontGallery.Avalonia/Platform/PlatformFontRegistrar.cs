using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using FontGallery.Models;
using FontGallery.Services;

namespace FontGallery.Platform;

/// <summary>
/// Performs OS-level font file installation, removal, registration, and cache refresh.
/// User-scope operations run in-process; system-scope operations are invoked through
/// <see cref="ElevatedFontOpRunner"/> after privilege elevation.
/// </summary>
public static class PlatformFontRegistrar
{
    public static FontOperationResult Execute(FontOperationRequest request, bool skipSystemNotification = false) =>
        request.Kind switch
        {
            FontOperationKind.Install => ExecuteInstall(request, skipSystemNotification),
            FontOperationKind.Remove => ExecuteRemove(request, skipSystemNotification),
            _ => FontOperationResult.Failure($"Unsupported operation kind: {request.Kind}"),
        };

    private static FontOperationResult ExecuteInstall(FontOperationRequest request, bool skipSystemNotification)
    {
        var result = new FontOperationResult();
        if (request.SourcePaths.Count == 0)
        {
            return FontOperationResult.Failure("No source font files were specified.");
        }

        var targetDir = !string.IsNullOrWhiteSpace(request.TargetDirectoryOverride)
            ? request.TargetDirectoryOverride
            : request.Scope == FontScope.User
                ? FontFileEnumerator.GetUserFontInstallDirectory()
                : FontFileEnumerator.GetSystemFontInstallDirectory();

        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return FontOperationResult.Failure("Target font directory could not be resolved.");
        }

        try
        {
            Directory.CreateDirectory(targetDir);
            if (OperatingSystem.IsLinux() && request.Scope == FontScope.System)
            {
                TrySetUnixMode(targetDir, UnixDirectoryMode0755);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return FontOperationResult.Failure($"Failed to create target directory '{targetDir}': {ex.Message}");
        }

        var fullTargetDir = Path.GetFullPath(targetDir);

        foreach (var rawSource in request.SourcePaths)
        {
            if (string.IsNullOrWhiteSpace(rawSource) || !File.Exists(rawSource))
            {
                return FontOperationResult.Failure($"Source font file not found: {rawSource}");
            }
            if (!FontFileEnumerator.IsFontFile(rawSource))
            {
                return FontOperationResult.Failure($"Unsupported font file extension: {Path.GetFileName(rawSource)}");
            }
            if (OpenTypeMetadataReader.ReadFaceCount(rawSource) <= 0)
            {
                return FontOperationResult.Failure($"Invalid or unreadable font file: {Path.GetFileName(rawSource)}");
            }

            var fileName = Path.GetFileName(rawSource);
            var destPath = Path.GetFullPath(Path.Combine(fullTargetDir, fileName));
            if (!FontFileEnumerator.IsPathUnderRoot(destPath, fullTargetDir, FontFileEnumerator.PathComparison))
            {
                return FontOperationResult.Failure($"Refusing unsafe destination path: {fileName}");
            }

            if (File.Exists(destPath) && !request.OverwriteExisting)
            {
                return FontOperationResult.Failure($"Font file already exists: {fileName}");
            }

            try
            {
                File.Copy(rawSource, destPath, request.OverwriteExisting);
                if (OperatingSystem.IsLinux())
                {
                    TrySetUnixMode(destPath, UnixFileMode0644);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return FontOperationResult.Failure($"Failed to install '{fileName}': {ex.Message}");
            }

            if (OperatingSystem.IsWindows() && !skipSystemNotification)
            {
                RegisterWindowsFont(destPath, request.Scope, result.Warnings);
            }

            result.InstalledPaths.Add(destPath);
            result.AffectedCount++;
        }

        if (!skipSystemNotification)
        {
            if (OperatingSystem.IsWindows())
            {
                BroadcastWindowsFontChange();
            }
            else if (OperatingSystem.IsLinux())
            {
                RefreshLinuxFontCache(fullTargetDir, result.Warnings);
            }
        }

        result.Success = true;
        return result;
    }

    private static FontOperationResult ExecuteRemove(FontOperationRequest request, bool skipSystemNotification)
    {
        var result = new FontOperationResult();
        if (request.TargetPaths.Count == 0)
        {
            return FontOperationResult.Failure("No target font files were specified.");
        }

        IReadOnlyList<string> allowedRoots = !string.IsNullOrWhiteSpace(request.TargetDirectoryOverride)
            ? [request.TargetDirectoryOverride]
            : request.Scope == FontScope.User
                ? FontFileEnumerator.GetAllowedUserFontRoots()
                : FontFileEnumerator.GetAllowedSystemFontRoots();

        var dirsToRefresh = new HashSet<string>(FontFileEnumerator.PathComparer);

        foreach (var rawTarget in request.TargetPaths)
        {
            if (string.IsNullOrWhiteSpace(rawTarget))
            {
                continue;
            }
            if (!FontFileEnumerator.IsFontFile(rawTarget))
            {
                return FontOperationResult.Failure($"Refusing to remove non-font file: {Path.GetFileName(rawTarget)}");
            }

            string fullTarget;
            try
            {
                fullTarget = Path.GetFullPath(rawTarget);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return FontOperationResult.Failure($"Invalid target path: {rawTarget}");
            }

            if (!allowedRoots.Any(root => FontFileEnumerator.IsPathUnderRoot(fullTarget, root, FontFileEnumerator.PathComparison)))
            {
                return FontOperationResult.Failure($"Refusing to remove font outside allowed {request.Scope} directories: {fullTarget}");
            }

            if (OperatingSystem.IsWindows() && !skipSystemNotification)
            {
                UnregisterWindowsFont(fullTarget, request.Scope, result.Warnings);
            }

            if (File.Exists(fullTarget))
            {
                try
                {
                    File.Delete(fullTarget);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return FontOperationResult.Failure($"Failed to remove '{Path.GetFileName(fullTarget)}': {ex.Message}");
                }
            }

            var parentDir = Path.GetDirectoryName(fullTarget);
            if (!string.IsNullOrEmpty(parentDir))
            {
                dirsToRefresh.Add(parentDir);
            }

            result.RemovedPaths.Add(fullTarget);
            result.AffectedCount++;
        }

        if (!skipSystemNotification)
        {
            if (OperatingSystem.IsWindows())
            {
                BroadcastWindowsFontChange();
            }
            else if (OperatingSystem.IsLinux())
            {
                foreach (var dir in dirsToRefresh)
                {
                    RefreshLinuxFontCache(dir, result.Warnings);
                }
            }
        }

        result.Success = true;
        return result;
    }

    // ---- Linux helpers ----

    private const UnixFileMode UnixDirectoryMode0755 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    private const UnixFileMode UnixFileMode0644 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead |
        UnixFileMode.OtherRead;

    internal static void TrySetUnixMode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(path, mode);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Best-effort permission update.
        }
    }

    private static void RefreshLinuxFontCache(string directory, List<string> warnings)
    {
        try
        {
            var psi = new ProcessStartInfo("fc-cache")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add(directory);

            using var process = Process.Start(psi);
            if (process is null)
            {
                warnings.Add("Could not start fc-cache to refresh the font cache.");
                return;
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                try { process.Kill(); } catch (InvalidOperationException) { }
                warnings.Add("fc-cache timed out while refreshing the font cache.");
                return;
            }

            try { stdoutTask.GetAwaiter().GetResult(); } catch (IOException) { }
            var stderr = string.Empty;
            try { stderr = stderrTask.GetAwaiter().GetResult(); } catch (IOException) { }
            if (process.ExitCode != 0)
            {
                warnings.Add($"fc-cache exited with code {process.ExitCode}{(string.IsNullOrWhiteSpace(stderr) ? string.Empty : $": {stderr.Trim()}")}");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            warnings.Add($"fc-cache is unavailable: {ex.Message}");
        }
    }

    // ---- Windows Registry + GDI32 + User32 P/Invoke (zero extra NuGet dependencies) ----

    private const string WindowsFontsRegistrySubKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";
    private static readonly IntPtr HKEY_CURRENT_USER = unchecked((IntPtr)0x80000001);
    private static readonly IntPtr HKEY_LOCAL_MACHINE = unchecked((IntPtr)0x80000002);
    private const uint KEY_READ = 0x20019;
    private const uint KEY_WRITE = 0x20006;
    private const uint REG_SZ = 1;
    private const int ERROR_SUCCESS = 0;
    private const int ERROR_NO_MORE_ITEMS = 259;
    private static readonly IntPtr HWND_BROADCAST = (IntPtr)0xFFFF;
    private const uint WM_FONTCHANGE = 0x001D;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    [SupportedOSPlatform("windows")]
    private static void RegisterWindowsFont(string fullPath, FontScope scope, List<string> warnings)
    {
        var hive = scope == FontScope.User ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE;
        var valueName = BuildWindowsRegistryValueName(fullPath);
        var valueData = scope == FontScope.User ? fullPath : Path.GetFileName(fullPath);

        try
        {
            var status = RegCreateKeyExW(
                hive, WindowsFontsRegistrySubKey, 0, null, 0, KEY_WRITE, IntPtr.Zero, out var hKey, out _);
            if (status != ERROR_SUCCESS)
            {
                warnings.Add($"Registry open failed for '{Path.GetFileName(fullPath)}' (error {status}).");
            }
            else
            {
                try
                {
                    var bytes = Encoding.Unicode.GetBytes(valueData + '\0');
                    var setStatus = RegSetValueExW(hKey, valueName, 0, REG_SZ, bytes, (uint)bytes.Length);
                    if (setStatus != ERROR_SUCCESS)
                    {
                        warnings.Add($"Registry write failed for '{valueName}' (error {setStatus}).");
                    }
                }
                finally
                {
                    RegCloseKey(hKey);
                }
            }

            if (AddFontResourceW(fullPath) == 0)
            {
                warnings.Add($"AddFontResourceW returned 0 for '{Path.GetFileName(fullPath)}'.");
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            warnings.Add($"Windows font registration API unavailable: {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void UnregisterWindowsFont(string fullPath, FontScope scope, List<string> warnings)
    {
        var hive = scope == FontScope.User ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE;
        var fileName = Path.GetFileName(fullPath);

        try
        {
            RemoveFontResourceW(fullPath);

            var status = RegOpenKeyExW(hive, WindowsFontsRegistrySubKey, 0, KEY_READ | KEY_WRITE, out var hKey);
            if (status != ERROR_SUCCESS)
            {
                return;
            }

            try
            {
                var namesToDelete = new List<string>();
                var nameBuf = new char[16383];
                var dataBuf = new byte[4096];
                uint index = 0;

                while (true)
                {
                    uint nameLen = (uint)nameBuf.Length;
                    uint dataLen = (uint)dataBuf.Length;
                    uint type = 0;
                    var enumStatus = RegEnumValueW(
                        hKey, index++, nameBuf, ref nameLen, IntPtr.Zero, ref type, dataBuf, ref dataLen);
                    if (enumStatus == ERROR_NO_MORE_ITEMS)
                    {
                        break;
                    }
                    if (enumStatus != ERROR_SUCCESS)
                    {
                        continue;
                    }
                    if (type != REG_SZ)
                    {
                        continue;
                    }

                    var data = Encoding.Unicode.GetString(dataBuf, 0, (int)dataLen).TrimEnd('\0');
                    if (string.Equals(data, fullPath, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(data, fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        namesToDelete.Add(new string(nameBuf, 0, (int)nameLen));
                    }
                }

                foreach (var name in namesToDelete)
                {
                    RegDeleteValueW(hKey, name);
                }
            }
            finally
            {
                RegCloseKey(hKey);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            warnings.Add($"Windows font unregistration API unavailable: {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void BroadcastWindowsFontChange()
    {
        try
        {
            SendMessageTimeoutW(HWND_BROADCAST, WM_FONTCHANGE, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 1000, out _);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Ignore broadcast failure.
        }
    }

    private static string BuildWindowsRegistryValueName(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var suffix = ext is ".otf" or ".otc" ? " (OpenType)" : " (TrueType)";
        var faces = OpenTypeMetadataReader.ReadAllFaces(filePath, readCodePoints: false);
        var names = faces
            .Where(f => f.IsValid && !string.IsNullOrWhiteSpace(f.FullName))
            .Select(f => f.FullName.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var baseName = names.Count > 0 ? string.Join(" & ", names) : Path.GetFileNameWithoutExtension(filePath);
        return baseName + suffix;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegCreateKeyExW(
        IntPtr hKey, string lpSubKey, uint reserved, string? lpClass, uint dwOptions,
        uint samDesired, IntPtr lpSecurityAttributes, out IntPtr phkResult, out uint lpdwDisposition);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(
        IntPtr hKey, string lpSubKey, uint ulOptions, uint samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegSetValueExW(
        IntPtr hKey, string lpValueName, uint reserved, uint dwType, byte[] lpData, uint cbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegEnumValueW(
        IntPtr hKey, uint dwIndex, [Out] char[] lpValueName, ref uint lpcchValueName,
        IntPtr lpReserved, ref uint lpType, [Out] byte[] lpData, ref uint lpcbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegDeleteValueW(IntPtr hKey, string lpValueName);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int RegCloseKey(IntPtr hKey);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AddFontResourceW(string lpFileName);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool RemoveFontResourceW(string lpFileName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
}
