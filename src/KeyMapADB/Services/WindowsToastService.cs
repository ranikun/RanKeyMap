using KeyMapADB.Core;
using Microsoft.Toolkit.Uwp.Notifications;

namespace KeyMapADB.Services;

/// <summary>
/// Sends a native Windows toast notification for global-hotkey feedback.
/// The notification is owned by the Windows shell, so it never steals focus.
/// </summary>
public static class WindowsToastService
{
    public static bool Show(string message, ToastKind kind)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        try
        {
            new ToastContentBuilder()
                .AddArgument("source", "hotkey")
                .AddText(message)
                .AddText("RanKeyMap · " + kind switch
                {
                    ToastKind.Success => "完成",
                    ToastKind.Warning => "提示",
                    ToastKind.Error => "错误",
                    _ => "状态"
                })
                .Show();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
