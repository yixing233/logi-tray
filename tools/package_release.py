"""Build, verify and package the single battery-tray application.

Usage: python tools/package_release.py
Requires .NET 8 SDK and Inno Setup 6. The native reader is built if missing.
All installer inputs come from a fresh publish directory, excluding stale builds.
"""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

REPO = Path(__file__).resolve().parents[1]
APP = "battery-tray"
PROJECT = REPO / APP / "BatteryTray.csproj"
RELEASE = REPO / "release"
VERSION = ET.parse(PROJECT).findtext(".//Version")
ISCC_CANDIDATES = [
    os.environ.get("INNO_SETUP_DIR", ""),
    os.path.expandvars(r"%LOCALAPPDATA%\Programs\Inno Setup 6"),
    r"C:\Program Files (x86)\Inno Setup 6",
    r"C:\Program Files\Inno Setup 6",
]

USAGE = """battery-tray v{version} · 使用说明
==================================================

在一个托盘图标里显示鼠标、键盘与耳机的电量，支持罗技、迈从 MCHOSE、
ATK / VXE / VGN。显示电量最低的在线设备，并提供低电量桌面提醒。

【操作】
左键点击托盘图标：查看设备列表。
右键点击托盘图标：查看设备、立即刷新、设置或退出。
设置支持电量阈值、刷新间隔、设备来源、自启与检查更新。
休眠设备的当前电量显示 --，小字显示上次电量与采集时间。

【命令行】
battery-tray.exe --list                   列出设备与电量
battery-tray.exe --test-protocols         离线协议与迁移自检
battery-tray.exe --check-update           检查 battery-tray 安装包版本
battery-tray.exe --diag-atk               ATK 收发诊断
battery-tray.exe --diag-mchose watch      迈从状态连续采样
battery-tray.exe --show-details           打开设备卡片
battery-tray.exe --show-settings          打开设置

【安装与数据】
需要 .NET Desktop Runtime 8.0（x64），安装器在缺失时提供下载入口。
默认安装目录：%LOCALAPPDATA%\\Programs\\battery-tray。
配置与上次电量：%LOCALAPPDATA%\\battery-tray。
升级自 multi-tray 时沿用旧安装登记与安装位置，移除旧程序入口。
首次运行会复制旧 multi-tray 的设置与电量记录；已有的新设置优先。
旧配置文件保留，卸载也保留配置与历史记录。
仓库与更新地址：https://github.com/yixing233/logi-tray。
"""


def run(command, cwd=REPO):
    subprocess.run([str(part) for part in command], cwd=cwd, check=True)


def find_iscc():
    for base in ISCC_CANDIDATES:
        if base and (Path(base) / "ISCC.exe").is_file():
            return Path(base) / "ISCC.exe"
    raise SystemExit("请安装 Inno Setup 6，或设置 INNO_SETUP_DIR 指向安装目录。")


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    iscc = find_iscc()
    if not VERSION:
        raise SystemExit("BatteryTray.csproj 缺少 Version。")
    native = REPO / "native" / "build" / "mouse-tray.exe"
    if not native.is_file():
        run(["cmd", "/c", "build.bat"], REPO / "native")
    RELEASE.mkdir(exist_ok=True)
    readme_dir = REPO / "setup" / "readme"
    readme_dir.mkdir(exist_ok=True)
    (readme_dir / f"{APP}.txt").write_text(
        USAGE.format(version=VERSION), encoding="utf-8")

    with tempfile.TemporaryDirectory(prefix="battery-tray-package-") as staging:
        run(["dotnet", "publish", PROJECT, "-c", "Release", "--self-contained", "false",
             "-o", staging, "-v", "minimal"])
        run(["dotnet", Path(staging) / f"{APP}.dll", "--test-protocols"])
        run([Path(staging) / "mouse-tray.exe", "--test-battery"])
        for forbidden in ("multi-tray.exe", "logi-tray.exe", "logi-tray-lite.exe"):
            if (Path(staging) / forbidden).exists():
                raise SystemExit(f"发布目录混入旧程序：{forbidden}")
        run([iscc, "/Qp", f"/DRepoRoot={REPO}", f"/DAppSourceDir={staging}",
             f"/DAppVersion={VERSION}", REPO / "setup" / f"{APP}.iss"])

    installer = RELEASE / f"{APP}-v{VERSION}-setup.exe"
    if not installer.is_file():
        raise SystemExit(f"安装包未生成：{installer}")
    print(f"\n{installer.name} · {installer.stat().st_size / 1024 / 1024:.2f} MiB")


if __name__ == "__main__":
    main()
