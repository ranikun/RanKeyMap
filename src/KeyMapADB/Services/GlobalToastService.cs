using System.Diagnostics;
using System.IO;
using System.Text;
using KeyMapADB.Core;

namespace KeyMapADB.Services;

/// <summary>
/// Starts the independent WinUI 3 toast window. The toast process owns a
/// borderless, topmost, click-through window and exits after two seconds.
/// </summary>
public static class GlobalToastService
{
    public static bool Show(string message, ToastKind kind)
    {
        var executable = ResolveToastExecutable();
        if (executable is null)
        {
            return false;
        }

        try
        {
            var text = Convert.ToBase64String(Encoding.UTF8.GetBytes(message ?? string.Empty));
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
            };
            startInfo.ArgumentList.Add("--text");
            startInfo.ArgumentList.Add(text);
            startInfo.ArgumentList.Add("--kind");
            startInfo.ArgumentList.Add(kind.ToString().ToLowerInvariant());
            Process.Start(startInfo);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveToastExecutable()
    {
        var packaged = Path.Combine(AppContext.BaseDirectory, "Toast", "KeyMapADB.Toast.exe");
        if (File.Exists(packaged))
        {
            return packaged;
        }

        // Debug/development fallback. The release package uses Toast/.
        var toastRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "KeyMapADB.Toast"));
        foreach (var relative in new[]
                 {
                     Path.Combine("bin", "Debug", "net8.0-windows10.0.19041.0", "win-x64"),
                     Path.Combine("bin", "x64", "Debug", "net8.0-windows10.0.19041.0", "win-x64")
                 })
        {
            var candidate = Path.Combine(toastRoot, relative, "KeyMapADB.Toast.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
