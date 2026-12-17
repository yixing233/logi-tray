using System;
using System.IO;

namespace BatteryTray.Shared;

/// <summary>
/// 应用身份与旧 multi-tray 配置迁移。
/// </summary>
public static class AppIdentity
{
    /// <summary>应用名，同时用作数据目录名与自启项名。</summary>
    public const string Name = "battery-tray";
    public const string LegacyName = "multi-tray";

    /// <summary>
    /// 沿用旧版互斥体，避免改名后与已运行的 multi-tray 争抢 HID 接收器。
    /// </summary>
    public const string MutexName = "multi_tray_SingleInstance";

    public static bool IsDevelopment => Environment.GetEnvironmentVariable("BATTERY_TRAY_DEVELOPMENT") == "1";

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
