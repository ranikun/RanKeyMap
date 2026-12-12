using System.Diagnostics;
using System.Security.Principal;
using System.Windows;

namespace KeyMapADB.Services;

/// <summary>
/// Games protected by anti-cheat are often elevated. A medium-integrity process
/// cannot receive their keyboard input through WH_KEYBOARD_LL, so offer an
/// explicit UAC restart instead of silently forcing elevation on every launch.
/// </summary>
public static class ElevationService
{
    public static bool IsElevated { get; } = DetectElevation();

    public static bool TryRestartElevated(out string? error)
    {
        error = null;
        if (IsElevated)
        {
            return true;
        }

        try
        {
            var executable = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executable))
            {
                error = "无法确定程序路径。";
                return false;
            }

            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = "--elevated-restart",
                WorkingDirectory = AppContext.BaseDirectory
            };
            Process.Start(startInfo);
            Application.Current.Shutdown();
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool DetectElevation()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
