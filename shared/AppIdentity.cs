using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BatteryTray.Shared;

/// <summary>
/// 应用身份与旧 multi-tray 配置迁移。
/// </summary>
public static class AppIdentity
{
    /// <summary>应用名，同时用作数据目录名与自启项名。</summary>
    public const string Name = "battery-tray";
    public const string LegacyName = "multi-tray";

    /// <summary>Windows 通知、任务栏和快捷方式共用的应用身份。</summary>
    public const string AppUserModelId = "yixing233.BatteryTray";

    private const string AppUserModelClassesKey = @"Software\Classes\AppUserModelId";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appUserModelId);

    /// <summary>
    /// 沿用旧版互斥体，避免改名后与已运行的 multi-tray 争抢 HID 接收器。
    /// </summary>
    public const string MutexName = "multi_tray_SingleInstance";

    public static bool IsDevelopment => Environment.GetEnvironmentVariable("BATTERY_TRAY_DEVELOPMENT") == "1";

    /// <summary>在创建窗口和通知图标前设置应用身份，让通知来源图标不再由 Shell 猜测。</summary>
    public static void ConfigureNotificationIdentity(string? iconPath = null)
    {
        try
        {
            int result = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
            if (result < 0) Console.Error.WriteLine($"Failed to set AppUserModelID: 0x{result:X8}");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Console.Error.WriteLine($"Failed to set AppUserModelID: {ex.Message}");
        }

        string icon = iconPath ?? Path.Combine(AppContext.BaseDirectory, "app.png");
        if (!Path.IsPathFullyQualified(icon) || !File.Exists(icon)) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"{AppUserModelClassesKey}\{AppUserModelId}");
            if (key != null) ApplyUserModelRegistration(key, Name, Path.GetFullPath(icon));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Console.Error.WriteLine($"Failed to register notification identity: {ex.Message}");
        }
    }

    internal static bool ApplyUserModelRegistration(RegistryKey key, string displayName, string iconUri)
    {
        bool changed = false;
        if (!string.Equals(key.GetValue("DisplayName") as string, displayName, StringComparison.Ordinal))
        {
            key.SetValue("DisplayName", displayName, RegistryValueKind.String);
            changed = true;
        }
        if (!string.Equals(key.GetValue("IconUri") as string, iconUri, StringComparison.Ordinal))
        {
            key.SetValue("IconUri", iconUri, RegistryValueKind.String);
            changed = true;
        }
        return changed;
    }

    /// <summary>数据目录：%LOCALAPPDATA%\{Name}</summary>
    public static string DataDirectory
    {
        get
        {
            if (IsDevelopment && Environment.GetEnvironmentVariable("BATTERY_TRAY_DATA_DIRECTORY") is string path &&
                Path.IsPathFullyQualified(path)) return Path.GetFullPath(path);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                IsDevelopment ? Name + "-dev" : Name);
        }
    }

    /// <summary>开机自启在 Run 项下的值名。</summary>
    public static string AutoStartValueName => Name;

    /// <summary>主程序文件名。</summary>
    public static string ExecutableName => Name + ".exe";

    /// <summary>
    /// 只复制旧版的设置与电量记录；已有的新配置优先，原文件保留。
    /// </summary>
    public static void MigrateLegacyData()
    {
        if (IsDevelopment) return;
        MigrateLegacyData(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    internal static void MigrateLegacyData(string localDataRoot)
    {
        string source = Path.Combine(localDataRoot, LegacyName);
        string destination = Path.Combine(localDataRoot, Name);
        foreach (string file in new[] { "settings.json", "battery-history.json" })
        {
            try
            {
                string oldPath = Path.Combine(source, file);
                string newPath = Path.Combine(destination, file);
                if (!File.Exists(oldPath) || File.Exists(newPath)) continue;
                Directory.CreateDirectory(destination);
                File.Copy(oldPath, newPath, overwrite: false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
