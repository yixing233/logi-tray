"""Verify battery-tray build inputs and offline self-tests without changing user settings."""
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

REPO = Path(__file__).resolve().parents[1]
OUTPUT = REPO / "battery-tray" / "bin" / "Release" / "net8.0-windows"
REQUIRED = ("battery-tray.exe", "battery-tray.dll", "battery-tray.deps.json",
            "battery-tray.runtimeconfig.json", "mouse-tray.exe", "app.ico", "app.png",
            "Fonts/lucide.ttf")


def main():
    project = ET.parse(REPO / "battery-tray" / "BatteryTray.csproj")
    assert project.findtext(".//AssemblyName") == "battery-tray"
    assert project.findtext(".//Product") == "battery-tray"
    for obsolete in ("lite/LogiTrayLite.csproj", "wpf/MouseBatteryTray.csproj", "multi/MultiTray.csproj",
                     "setup/logi-tray.iss", "setup/logi-tray-lite.iss", "setup/multi-tray.iss",
                     "multishot", "all", "_atk_hub.html", "tools/release_v171.py"):
        assert not (REPO / obsolete).exists(), obsolete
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
