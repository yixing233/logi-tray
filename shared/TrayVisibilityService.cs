using Microsoft.Win32;

namespace BatteryTray.Shared;

/// <summary>安装完成后的首次启动，尝试让当前程序的托盘图标显示在任务栏。</summary>
public static class TrayVisibilityService
{
    public static async Task PromoteAfterInstallAsync()
    {
        string executable = AutoStartService.ExecutablePath;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            if (TryPromote(@"Control Panel\NotifyIconSettings", executable)) return;
            await Task.Delay(500).ConfigureAwait(false);
        }
    }

    internal static bool TryPromote(string registryPath, string executable)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(registryPath, false);
            if (root == null) return false;
            bool promoted = false;
            foreach (string name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name, true);
                if (key?.GetValue("ExecutablePath") is not string path) continue;
                path = Environment.ExpandEnvironmentVariables(path).Replace('/', '\\').Trim('"');
                if (!path.EndsWith(executable, StringComparison.OrdinalIgnoreCase)) continue;
                key.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                promoted = true;
            }
            return promoted;
        }
        catch { return false; }
    }
}
