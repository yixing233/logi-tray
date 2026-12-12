using System;
using System.Reflection;
using System.Windows;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// 从 battery-tray 程序集载入 Fluent 样式，兼容离屏自检宿主。
/// </summary>
internal static class FluentStylesLoader
{
    /// <summary>
    /// 资源所在程序集名。
    ///
    /// 不能用 Assembly.GetEntryAssembly()：那只在被自己启动时才对。
    /// 一旦被别的宿主进程加载（自检工具、测试宿主），入口程序集就变成宿主，
    /// 拼出的 pack URI 指向一个不存在该资源的程序集，三次尝试全部失败、
    /// 样式静默失效（表现为开关退化成系统默认方形复选框）。
    ///
    /// FluentStyles.xaml 与 ThemeService 一起编在本程序集里，
    /// 因此直接问 ThemeService 类型属于哪个程序集，永远是正确答案。
    /// </summary>
    private static readonly string AssemblyName =
        typeof(ThemeService).Assembly.GetName().Name ?? "battery-tray";

    public static void Load(ResourceDictionary target)
    {
        // 1. 相对 URI：同程序集内的资源，与程序集名无关
        if (TryAdd(target, new Uri("FluentStyles.xaml", UriKind.Relative))) return;

        // 2. 按入口程序集拼 pack URI
        if (TryAdd(target, new Uri(
                $"pack://application:,,,/{AssemblyName};component/FluentStyles.xaml",
                UriKind.Absolute)))
            return;

    }

    private static bool TryAdd(ResourceDictionary target, Uri uri)
    {
        try
        {
            target.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
