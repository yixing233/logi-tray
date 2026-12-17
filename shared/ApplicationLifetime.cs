using System.Threading;

namespace BatteryTray.Shared;

/// <summary>让本地开发重启能正常保存记录、释放 HID 与托盘资源。</summary>
internal static class ApplicationLifetime
{
    internal static string ExitEventName => AppIdentity.IsDevelopment ? @"Local\battery-tray.dev.exit" : @"Local\battery-tray.exit";

    internal static bool TryRequestExit(string? eventName = null)
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(eventName ?? ExitEventName);
            return signal.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { return false; }
    }
}
