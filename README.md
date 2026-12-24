<p align="center">
  <img src="assets/logo.png" alt="battery-tray logo" width="128" height="128" />
</p>

<h1 align="center">battery-tray</h1>

Windows 多品牌无线设备电量托盘工具，支持鼠标、键盘与耳机。在一个托盘图标里查看各设备电量，并接收低电量提醒。使用 .NET 8、WPF 和 Windows DWM 亚克力效果。

项目只维护 **battery-tray** 一个应用。现有 GitHub 仓库为 [yixing233/logi-tray](https://github.com/yixing233/logi-tray)。

## 功能

- 托盘显示电量最低的在线设备，多设备时附带小圆点；也可切换为按鼠标/键盘/耳机轮换，或仅在低电量时显示警告、全部正常时显示对勾。悬停查看所有在线设备。
- 左键托盘打开最低电量设备的详情气泡；右键的设备详情子菜单可选择设备，并提供立即刷新、设置与退出。
- 墨蓝与绿色的 Fluent 界面，支持浅色 / 深色系统主题、亚克力效果和电量进度条。
- 设置页默认双栏，窄屏时会切换为单栏。静默时段按 24 小时制输入，时间数字左对齐。固定设备列表显示图标、型号和电量或离线状态，点击整行即可勾选，悬停可查看完整名称。
- 设置、关于与设备详情中的解释收进信息图标按钮，悬停显示气泡卡片，也可点击或用键盘聚焦查看。电量、状态、时间和错误直接显示在页面中。
- 可配置低电量、严重低电量阈值、提醒冷却时间、静默时段、全屏应用时延后提醒和设备充满提醒。
- Windows 通知按设备类型使用鼠标、键盘、耳机或通用电池图标。标题显示设备类型和电量，估算值带“约”。正文显示型号，有足够放电记录时还会显示预计续航。
- 类型图标优先使用已知型号配置、罗技 HID++ 上报类型、蓝牙外观或同一物理设备的 HID 接口类型。名称识别用于回退，类别未知时显示通用设备图标。
- 自动识别所有已支持品牌的设备。插拔接收器、休眠恢复或解锁会话时立即刷新；若正在读取，事件合并到下一轮补刷。可设置后台刷新间隔和当前用户开机自启。
- 自动读取已配对、已连接且支持标准 GATT 电量服务的蓝牙 LE 设备，接入托盘、胶囊和低电量提醒。
- 支持从兼容的蓝牙 LE 设备读取充电状态。设置中可关闭充电状态读取，并继续读取电量。
- 托盘右键菜单的「USB 存储监控」显示 U 盘和 USB 外接硬盘的实时读写速度。窗口打开时每秒采样，设置中可关闭入口。
- 自适应后台刷新会在设备充电、状态变化或打开详情时缩短轮询间隔。可在设置中关闭，使用固定间隔。
- 设备卡片以型号为标题，可在「近 24 小时电量」和「近 30 天趋势」之间切换。数据充足时还会显示预计剩余使用时间、放电速率和预测置信度。
- 主题可选跟随系统、浅色、深色。设置窗口与设备详情卡片的材质可选纯色、Mica 或亚克力。点击选项即可预览，取消时恢复原外观。
- 电量胶囊以子窗口嵌入 Windows 主任务栏，显示设备类型图标和电量，悬停查看名称。默认堆叠在右侧托盘左边，最低电量的在线设备位于最前层，其他层向右错位露出。可在托盘右键菜单或设置中固定设备，固定项优先显示。只有一台设备时，点击胶囊直接打开详情。多台设备时，点击折叠胶囊先向左展开堆叠，再点击对应设备查看详情。点击外侧或在右键菜单选择“收起堆叠”即可收起。设备较多时可用滚轮横向滚动。
- 最近 3 分钟内在线的设备首次掉读时，胶囊、普通托盘和详情卡片以灰色保留上次电量，约 2 秒后自动复查。期间不写入电量样本、不触发提醒。设备明确报告休眠、断开，或复查仍无响应时，当前电量显示 `--`，可在卡片查看上次电量和采集时间。
- 应用内检查更新选择 `battery-tray-v<版本>-setup.msi`，兼容之前的 EXE 安装包，忽略旧应用安装包。
- 已确认没有电池的 ATK RS 63 Air（`373B:126B`）会被排除。

续航预测使用最近连续放电段，至少积累 30 分钟、三个样本并观察到电量下降后才显示。充电、离线、未知充电状态、电量回升或超过 10 分钟的采样间断都会重新积累。悬停预测置信度旁的信息按钮可查看放电时长与实际降幅。

24 小时图表按小时展示最后读数，悬停查看采样时间、充放电状态、连续采样中的耗电和回升。淡色柱标明沿用的读数及其来源时间，空白表示尚无记录。

30 天趋势包含今天及之前 29 个本地自然日。每根柱显示当天最低和最高电量，悬停可看日期、耗电、放电时长、平均速率及充电记录。缺少读数的日期留空。升级时会从保留的原始样本补充充电记录。

- 日均耗电按有连续读数的日期计算。程序累计每天观察到的电量降幅，跳过充电、离线和超过 10 分钟的间断。跨午夜的变化计入后一天。
- 充电次数只统计连续读数中从放电转为充电的次数。设备只上报电量时，充电次数和典型续航显示横线。
- 最近充电显示本次观察的起始时间和电量变化。悬停信息按钮可查看充电时长、充电后累计放电时长；未观察到完整起止时会标明。每天只保留最后一段充电的明细。
- 耗电偏快仅在卡片内提示。近 30 天内，今天之前至少有 3 天放电满 1 小时且下降至少 2%，才计算这些日期放电速率的中位数。当前连续放电满 1 小时且下降至少 3%，速率达到平时的 1.5 倍且每小时至少多消耗 1 个百分点时提示。
- 典型续航按每天的放电速度折算满电使用时间，再取中位数。只计入明确放电累计至少 30 分钟且电量有下降的日期。

## 界面

| 蓝牙设备卡片（浅色） | 蓝牙设备卡片（深色） |
| --- | --- |
| <img src="assets/card_light.png" width="300" /> | <img src="assets/card_dark.png" width="300" /> |

| 设置（浅色） | 设置（深色） |
| --- | --- |
| <img src="assets/settings_light.png" width="340" /> | <img src="assets/settings_dark.png" width="340" /> |

| 续航与 24 小时记录（浅色） | 续航与 24 小时记录（深色） |
| --- | --- |
| <img src="assets/analysis_light.png" width="300" /> | <img src="assets/analysis_dark.png" width="300" /> |

| 30 天日趋势（浅色） | 30 天日趋势（深色） |
| --- | --- |
| <img src="assets/trend_light.png" width="300" /> | <img src="assets/trend_dark.png" width="300" /> |

设备与分析预览使用合成样本。实际使用时，应用会随设备读数逐步积累历史。

| 胶囊默认折叠 | 胶囊展开 |
| --- | --- |
| <img src="assets/capsules_light.png" width="110" /> | <img src="assets/capsules_expanded_light.png" width="258" /> |

胶囊通过子窗口嵌入 Windows 主任务栏，可拖到任务栏空白处。资源管理器重建任务栏后会自动恢复嵌入；升级时会清理旧版保存的“任务栏上方”模式，统一显示在任务栏内部。右键可进入设置或隐藏胶囊。

前台应用在胶囊所在的屏幕上进入全屏时，胶囊和已打开的设备详情会自动隐藏。退出全屏后胶囊恢复折叠显示，详情保持关闭。普通最大化窗口或其他显示器上的全屏不会触发隐藏。任务栏自动隐藏时胶囊也会随之收起。

胶囊会读取通知区域、时钟和显示桌面的实际边界并留出间隔。通知图标数量或任务栏位置变化后会重新排布。托盘边界暂时读不到时，胶囊会短暂保留在上次的安全位置，若与已知通知区域重叠则立即隐藏。

## 安装与旧版升级

运行环境：Windows 10 / 11 x64，以及 [.NET Desktop Runtime 8.0 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)。安装器会检查运行时，安装到当前用户目录，无需管理员权限。

当前源码版本为 **1.11.0**，本地安装包为 `release/battery-tray-v1.11.0-setup.msi`。双击 MSI 通过 Windows Installer 安装；源码打包与线上发布分别执行，线上版本见 [Releases](https://github.com/yixing233/logi-tray/releases)。

安装向导在“目标文件夹”之后提供“安装选项”页，可分别选择“开机自动启动 battery-tray”和“创建桌面快捷方式”。全新安装默认不勾选；升级时读取现有自启状态和上次桌面快捷方式选择。开始菜单入口自动创建，修复会保留选择。安装时的自启选择会在下次运行时同步到应用设置，优先于旧配置中的自启值。

新安装的默认程序目录是 `%LOCALAPPDATA%\Programs\battery-tray`，数据目录是 `%LOCALAPPDATA%\battery-tray`。

安装完成页可选择立即启动程序，默认勾选；该次启动会尝试将当前程序的托盘图标显示到任务栏，系统未采纳时仍可从折叠区找到。静默安装只部署文件，不启动窗口。

从 multi-tray 升级时：

请手动运行 MSI 安装包。旧版更新检查按 `multi-tray` 文件名寻找安装包，这次更名需要手动升级一次；后续由 battery-tray 内的更新检查继续获取新版。

1. MSI 安装到新的 `battery-tray` 目录，使用 Windows Installer 管理升级、修复和卸载。
2. 安装前退出旧应用；安装时清理旧程序文件、卸载登记和旧快捷方式。未知用户文件保留。
3. 首次运行会把 `%LOCALAPPDATA%\multi-tray` 中的 `settings.json` 与 `battery-history.json` 复制到新数据目录。
4. 已有的新配置优先，旧数据文件保留；安装向导中的自启选择会同步到新配置，并清理旧开机自启项。
5. 单实例互斥体沿用旧值，避免新旧应用同时争抢 HID 接收器。

卸载通过 Windows「设置 → 应用」或开始菜单的卸载入口完成，配置与电量记录保留。

1.8.1 使用系统安装服务完成文件写入和卸载登记，解决旧 Inno 安装包在创建临时目录及覆盖 `unins000.exe` 时的拒绝访问问题。安装路径会保存，以便后续修复和升级沿用。

## 设备支持

本机已实测罗技 PRO X Wireless、迈从 V9 PRO 和 ATK Z87。除原有读取路径外，[扩展型号表](battery-tray/DeviceProfiles.cs) 注册了 137 个 USB `VID:PID`，分为 51 组配置、24 个协议分支。部分设备的有线、无线或不同硬件版本各有一个 ID，也有多个型号共用一个接收器，以上数字不代表独立型号数量。

| 来源 | 类别 | 代表型号或系列 |
| --- | --- | --- |
| 蓝牙 LE | 鼠标、键盘、耳机及其他设备 | 支持标准 GATT Battery Service 的已配对设备 |
| 罗技 Logitech | 鼠标、键盘 | PRO X Wireless；HID++ 设备按功能探测，可读取同一接收器上多台在线设备，识别 MX Keys、MX Mechanical、G915 等键盘名称 |
| 罗技 Logitech | 耳机 | G325、G533、G535、G633 / G933、G733、G735、G PRO、G PRO X 2 |
| 迈从 MCHOSE | 耳机 | V9 PRO、V9 Pro 2、V9 Turbo / Turbo+、X9、R9 |
| 迈从 MCHOSE | 鼠标 | A7 V2 Pro、A7X Ultra、A5 V2 Ultra、G3 Ultra、G3 V2 / V2 Pro、L7 Pro，以及部分使用 `4D 09` 指令的新款鼠标 |
| 迈从 MCHOSE | 键盘 | K87、G98 Pro、K87 / G87 V3，以及共用 `3837:3033` 接收器的 G75 V2、G87 V2、K87S、K99 V3 |
| ATK / VXE | 鼠标、键盘 | Z87、F1 Ultimate、A9 Ultimate、Zero、部分 NearLink 和 Holtek 接收器；MAD R / Major Plus、R1 Pro / Pro Max、R1 SE+ |
| VGN | 鼠标、键盘 | F1 Pro、F2 Pro Max、Dragonfly 3 MasterGT、Dragonfly F1 V2 Extreme、Falcon3 Extreme / Extreme+、部分 YJX 接收器；N75 V2、V108、V87 V2、V98 Pro V3 / V4 |

扩展适配参考 [Battery Hub 的 HID 驱动及报文样例](https://github.com/battery-hub/battery-hub/tree/380f3ff50d93180f4c17914bd7cb6097de326c77/src/main/hid/drivers) 和 [mouse_tray 的芯片协议](https://github.com/Fan4Metal/mouse_tray/tree/65ec0db/mouse_tray/drivers/chipset)。新增型号以公开样本与合成报文做离线测试，尚未逐台实测。实际兼容性取决于 USB ID、HID 用途页和固件，蓝牙模式可能使用其它协议。

蓝牙读取需要 Windows 10 1703 或更新版本。应用会查询已连接设备的 Battery Service（`180F`）和 Battery Level（`2A19`），多块电池取可读的最低值。可明确读取 Battery Power State（`2A1A`）时，详情卡片显示充电状态，否则显示「充电状态未知」。同名蓝牙设备按 Windows 配对标识分别记忆。仅支持经典蓝牙或厂商私有电量协议的设备需单独适配。

已知配对的有线接口和接收器优先读取有线接口，拔线后沿用同一份历史。共享接收器优先显示设备上报的型号，缺少具体型号时显示系列名。相同 ID 的多台同款设备可能合并显示。

罗技优先尝试 `0x1004` UnifiedBattery，再依次尝试 `0x1000` BatteryStatus、`0x0104` CenturionBatterySOC、`0x1001` BatteryVoltage 和 `0x1F20` ADC_MEASUREMENT。仅提供档位或电压的设备会明确标记「推算」。

迈从 V9 PRO（`291D:385D`）响应的 `[3]` 已双向采样校准：`0x00` 为充电中，`0x02` 为放电中；其它值显示充电状态未知。V9 Turbo、X9 等使用不同的状态码。

ATK Z87 使用 64 字节帧，电量命令 `0x1A` 必须跟随初始化前导序列。设备暴露多个 HID 接口，程序逐个试读再按物理设备去重；已验证的接口为 `UP=0xFF1C IN=64 OUT=64`。

上次电量记录按设备标识保存，有效期 30 天，最多保留 64 台设备。扩展型号严格按设备标识匹配；原有设备标识变化时，仅在同一来源只有一个候选的情况下回退匹配。

## 命令行

```powershell
battery-tray.exe --list                   # 列出设备、电量和休眠前记录
battery-tray.exe --test-protocols         # 协议、通知、更新检查与迁移自检
battery-tray.exe --check-update           # 0=最新，1=有更新，2=查询失败
battery-tray.exe --diag-atk               # ATK 原始收发诊断
battery-tray.exe --diag-mchose watch      # 迈从状态持续采样
battery-tray.exe --diag-refresh           # 启动托盘并记录刷新性能
battery-tray.exe --show-details           # 打开设备卡片
battery-tray.exe --show-settings          # 打开设置
battery-tray.exe --help
```

## 源码构建

需要 .NET 8 SDK；构建原生读取器还需要 Visual Studio 2022 C++ 工具与 Windows SDK。

本地开发直接运行源码，无需安装 MSI。在仓库目录执行：

```powershell
.\dev.ps1 -TakeOver      # 首次从正在运行的安装版切换到开发版
.\dev.ps1                # 修改代码后，编译并正常退出、重启开发版
.\dev.ps1 -Action Stop   # 停止开发版并保存电量记录
.\dev.ps1 -Action Build  # 只编译，不启动窗口
.\dev.ps1 -Action Test   # 编译并运行离线自检
.\dev.ps1 -Action Status # 查看当前运行的程序路径
```

开发程序位于 `.dev/bin/`，由 `dotnet` 直接运行主程序集；配置和电量记录位于 `.dev/data/`，首次复制安装版设置并重置胶囊位置。开发模式关闭开机启动操作，保留安装版的配置和注册表。开发版沿用单实例锁，避免两个程序同时读取设备；`-TakeOver` 首次切换时会停止旧安装版，后续开发重启通过退出信号正常保存记录。脚本不执行安装或打包；发布时再使用下面的打包流程。

```powershell
# 原生罗技读取器
cmd /c native\build.bat

# 唯一的应用工程
dotnet build battery-tray/BatteryTray.csproj -c Release

# 离线自检
dotnet battery-tray/bin/Release/net8.0-windows10.0.19041.0/battery-tray.dll --test-protocols
native/build/mouse-tray.exe --test-battery
python tools/verify_frames.py

# 设置、关于、设备卡片与通知图标的离屏渲染自检
dotnet run --project tests/VisualChecks/VisualChecks.csproj -c Release -- _shots

# 可选：用临时托盘图标检查 Windows 接口，发送空正文以免弹出测试提醒
dotnet tests/VisualChecks/bin/Release/net8.0-windows10.0.19041.0/BatteryTray.VisualChecks.dll _shots --check-shell
```

```text
battery-tray/  唯一主应用：WPF 窗口、托盘、设备模型、品牌读取器与协议自检
shared/        身份与迁移、自启、状态文案、更新检查、主题与字体
native/        C++ HID++ 罗技读取器
tests/        离屏渲染验证工具（非独立产品）
setup/         battery-tray 的 WiX / Windows Installer 安装工程
tools/         打包、图标生成、协议验证与 ATK 采样
assets/        README 图标与截图
```

`battery-tray/BatteryTray.csproj` 直接编译 `shared/`，字体与主题资源由本工程包含。原生 `mouse-tray.exe` 是随主程序分发的罗技读取辅助程序。

## 打包

安装 WiX Toolset 4.0.6 后执行：

```powershell
dotnet tool install wix --version 4.0.6 --tool-path release/wix
python tools/package_release.py
```

脚本读取主工程版本，发布到全新的临时目录，运行协议与原生电量自检，自动准备 WiX UI 与运行时检测扩展，再产出唯一的 `release/battery-tray-v<版本>-setup.msi`。旧构建目录里的程序不会混入安装包。

真实安装验证：

```powershell
python tools/verify_msi.py release/battery-tray-v1.11.0-setup.msi
```

验证工具使用独立产品标识、组件、注册表项、启动项、桌面快捷方式和用户目录，测试安装、升级、损坏文件修复、选项开启与关闭、旧文件清理和卸载。安装完成后的启动动作用隔离目录中的测试程序验证路径和参数；当前安装和旧版卸载登记保持不变，设置与旧版电量记录通过哈希核对。测试日志保存在 `release/msi-verification-*`。

图标源文件为 `battery-tray/app.svg`。先运行 `python -m pip install -r tools/requirements-icons.txt`，再通过 `python tools/make_battery_icon.py` 生成透明 PNG、多尺寸 ICO 与 README 图标。本地打包不会上传或修改线上发布。

## 资源占用

资源占用受运行时、已打开窗口和设备情况影响，具体数值应以当前构建在本机的运行测量为准。

Mica 使用 Windows 11 22H2 起提供的系统背景接口，在旧系统上回退为纯色。亚克力使用透明 WPF 渲染底与半透明分组背景。系统透明效果策略也可能使背景显示为纯色。离屏截图只验证控件，真实背景模糊可通过 `dotnet run --project tests/LiveBackdrop/LiveBackdrop.csproj -c Release` 的受控条纹背景窗口核对（会显示测试窗口，不保存用户配置）。

全部窗口收起后延迟 3 秒修剪一次工作集，显示窗口时取消。该逻辑不常驻轮询，也不代表应用提交内存同步减少。在线时每分钟采样，状态变化立即留样，每 5 分钟落盘并在正常退出时保存。每台设备保留 48 小时原始样本（最多 6000 条）和 30 天日汇总，共保留至多 64 台设备。

## 许可证

[GNU General Public License v3.0](LICENSE)，Copyright (C) 2026 yixing233。
