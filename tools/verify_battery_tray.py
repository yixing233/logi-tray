"""Verify battery-tray build inputs and offline self-tests without changing user settings."""
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

REPO = Path(__file__).resolve().parents[1]
PROJECT = ET.parse(REPO / "battery-tray" / "BatteryTray.csproj")
OUTPUT = REPO / "battery-tray" / "bin" / "Release" / PROJECT.findtext(".//TargetFramework")
REQUIRED = ("battery-tray.exe", "battery-tray.dll", "battery-tray.deps.json",
            "battery-tray.runtimeconfig.json", "mouse-tray.exe", "app.ico", "app.png",
            "Fonts/lucide.ttf", "Microsoft.Windows.SDK.NET.dll", "WinRT.Runtime.dll")


def main():
    assert PROJECT.findtext(".//AssemblyName") == "battery-tray"
    assert PROJECT.findtext(".//Product") == "battery-tray"
    for obsolete in ("lite/LogiTrayLite.csproj", "wpf/MouseBatteryTray.csproj", "multi/MultiTray.csproj",
                     "setup/logi-tray.iss", "setup/logi-tray-lite.iss", "setup/multi-tray.iss",
                     "setup/battery-tray.iss", "setup/app-common.iss", "tools/start_setup.ps1",
                     "multishot", "all", "_atk_hub.html", "tools/release_v171.py"):
        assert not (REPO / obsolete).exists(), obsolete
    assert (REPO / "setup" / "BatteryTray.wxs").is_file()
    visual_checks = ET.parse(REPO / "tests" / "VisualChecks" / "VisualChecks.csproj")
    assert visual_checks.findtext(".//AssemblyName") == "BatteryTray.VisualChecks"
    for relative in REQUIRED:
        assert (OUTPUT / relative).is_file(), relative
    assert (OUTPUT / "mouse-tray.exe").read_bytes() == (
        REPO / "native" / "build" / "mouse-tray.exe").read_bytes(), "stale native reader"
    subprocess.run(["dotnet", str(OUTPUT / "battery-tray.dll"), "--test-protocols"], check=True)
    subprocess.run([str(OUTPUT / "mouse-tray.exe"), "--test-battery"], check=True)
    print("battery-tray build verification: PASS")


if __name__ == "__main__":
    main()
