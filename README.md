<p align="center">
  <img src="assets/logo.png" alt="battery-tray logo" width="128" height="128" />
</p>

<h1 align="center">battery-tray</h1>

Windows 多品牌无线设备电量托盘工具，支持鼠标、键盘与耳机。在一个托盘图标里查看各设备电量，并接收低电量提醒。使用 .NET 8、WPF 和 Windows DWM 亚克力效果。

项目只维护 **battery-tray** 一个应用。现有 GitHub 仓库为 [yixing233/logi-tray](https://github.com/yixing233/logi-tray)。

## 功能

- 托盘显示电量最低的在线设备，多设备时附带小圆点；悬停查看所有在线设备。
- 左键打开设备卡片，右键提供立即刷新、设置与退出。
- 墨蓝与绿色的 Fluent 界面，支持浅色 / 深色系统主题、亚克力效果和电量进度条。
- 阈值并列展示、刷新间隔分段选择；小屏幕下设置内容可滚动，操作按钮保持可见。
- 可配置低电量、严重低电量阈值与桌面通知。
- 可设置刷新间隔、按品牌启用设备来源，以及当前用户开机自启。
- 休眠或离线时，当前电量显示 `--`，小字单独显示上次电量与采集时间。
- 应用内检查更新只选择 `battery-tray-v<版本>-setup.exe`，忽略旧应用安装包。
- 已确认没有电池的 ATK RS 63 Air（`373B:126B`）会被排除。

本应用专注于设备电量和提醒，不包含续航预测或历史曲线。历史记录只供显示上次电量，排序、托盘与低电量通知始终使用在线读数。

## 界面

| 设备卡片（浅色） | 设备卡片（深色） |
| --- | --- |
| <img src="assets/card_light.png" width="300" /> | <img src="assets/card_dark.png" width="300" /> |

| 设置（浅色） | 设置（深色） |
| --- | --- |
| <img src="assets/settings_light.png" width="340" /> | <img src="assets/settings_dark.png" width="340" /> |

## 安装与旧版升级

运行环境：Windows 10 / 11 x64，以及 [.NET Desktop Runtime 8.0 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)。安装器会检查运行时，安装到当前用户目录，无需管理员权限。

当前版本为 **1.8.0**。下载 [battery-tray-v1.8.0-setup.exe](https://github.com/yixing233/logi-tray/releases/download/v1.8.0/battery-tray-v1.8.0-setup.exe)，或查看 [发布说明](https://github.com/yixing233/logi-tray/releases/tag/v1.8.0)。本地打包产物为 `release/battery-tray-v1.8.0-setup.exe`。

新安装的默认程序目录是 `%LOCALAPPDATA%\Programs\battery-tray`，数据目录是 `%LOCALAPPDATA%\battery-tray`。

从 multi-tray 升级时：

请手动下载并运行上述安装包。旧版更新检查按 `multi-tray` 文件名寻找安装包，这次更名需要手动升级一次；后续由 battery-tray 内的更新检查继续获取新版。

1. 安装器沿用旧安装身份，更新同一个卸载登记项，并保留用户原先选择的安装位置。
2. 安装前会提示退出运行中的旧应用；安装时移除旧程序文件与旧快捷方式。
3. 首次运行会把 `%LOCALAPPDATA%\multi-tray` 中的 `settings.json` 与 `battery-history.json` 复制到新数据目录。
4. 已有的新配置优先，旧数据文件保留；旧开机自启项会迁移至 `battery-tray`。
5. 单实例互斥体沿用旧值，避免新旧应用同时争抢 HID 接收器。

卸载通过 Windows「设置 → 应用」或开始菜单的卸载入口完成，配置与电量记录保留。

## 设备支持

| 来源 | 读取方式 | 验证与限制 |
| --- | --- | --- |
| 罗技 Logitech | 原生 C++ HID++ 2.0 读取器 | PRO X Wireless 已实机验证；覆盖五条电量特性回退路径 |
| 迈从 MCHOSE | 64 字节请求 `55 65 01`，支持 `291D:385D` | V9 PRO 已实机校准充电与放电状态 |
| ATK / VXE / VGN | 厂商 HID 协议，支持 `373B` / `3554` | ATK Z87 已实机验证；其它型号可能使用不同指令 |

罗技优先尝试 `0x1004` UnifiedBattery，再依次尝试 `0x1000` BatteryStatus、`0x0104` CenturionBatterySOC、`0x1001` BatteryVoltage 和 `0x1F20` ADC_MEASUREMENT。仅提供档位或电压的设备会明确标记「推算」。

迈从耳机响应的 `[3]` 已双向采样校准：`0x00` 为充电中，`0x02` 为放电中；其它值显示充电状态未知。

ATK Z87 使用 64 字节帧，电量命令 `0x1A` 必须跟随初始化前导序列。设备暴露多个 HID 接口，程序逐个试读再按物理设备去重；已验证的接口为 `UP=0xFF1C IN=64 OUT=64`。

上次电量记录按设备标识保存，有效期 30 天，最多保留 64 台设备。标识变化时，仅在同一来源只有一个候选的情况下回退匹配。

## 命令行

```powershell
battery-tray.exe --list                   # 列出设备、电量和休眠前记录
battery-tray.exe --test-protocols         # 协议、通知、更新检查与迁移自检
battery-tray.exe --check-update           # 0=最新，1=有更新，2=查询失败
battery-tray.exe --diag-atk               # ATK 原始收发诊断
battery-tray.exe --diag-mchose watch      # 迈从状态持续采样
battery-tray.exe --show-details           # 打开设备卡片
battery-tray.exe --show-settings          # 打开设置
battery-tray.exe --help
```

## 源码构建

需要 .NET 8 SDK；构建原生读取器还需要 Visual Studio 2022 C++ 工具与 Windows SDK。

```powershell
# 原生罗技读取器
cmd /c native\build.bat

# 唯一的应用工程
dotnet build battery-tray/BatteryTray.csproj -c Release

# 离线自检
dotnet battery-tray/bin/Release/net8.0-windows/battery-tray.dll --test-protocols
native/build/mouse-tray.exe --test-battery
python tools/verify_frames.py

# 设置、关于与设备卡片的离屏渲染自检，不显示窗口
dotnet run --project tests/VisualChecks/VisualChecks.csproj -c Release -- _shots
```

```text
battery-tray/  唯一主应用：WPF 窗口、托盘、设备模型、品牌读取器与协议自检
shared/        身份与迁移、自启、状态文案、更新检查、主题与字体
native/        C++ HID++ 罗技读取器
tests/        离屏渲染验证工具（非独立产品）
setup/         battery-tray 的 Inno Setup 安装工程
tools/         打包、图标生成、协议验证与 ATK 采样
assets/        README 图标与截图
```

`battery-tray/BatteryTray.csproj` 直接编译 `shared/`，字体与主题资源由本工程包含。原生 `mouse-tray.exe` 是随主程序分发的罗技读取辅助程序。

## 打包

安装 Inno Setup 6 后执行：

```powershell
python tools/package_release.py
```

脚本读取主工程版本，发布到全新的临时目录，运行协议与原生电量自检，再产出唯一的 `release/battery-tray-v<版本>-setup.exe`。旧构建目录里的程序不会混入安装包。

图标源文件为 `battery-tray/app.svg`。先运行 `python -m pip install -r tools/requirements-icons.txt`，再通过 `python tools/make_battery_icon.py` 生成透明 PNG、多尺寸 ICO 与 README 图标。本地打包不会上传或修改线上发布。

## 资源占用

资源占用受运行时、已打开窗口和设备情况影响，具体数值应以当前构建在本机的运行测量为准。

## 许可证

[GNU General Public License v3.0](LICENSE)，Copyright (C) 2026 yixing233。
