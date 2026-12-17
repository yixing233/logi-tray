"""Exercise MSI installation, upgrade, repair and uninstall in isolated user directories."""
import ctypes
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import uuid
import winreg

from package_release import REPO, RELEASE, VERSION, USAGE, build_msi
from verify_battery_tray import OUTPUT

MSI = ctypes.WinDLL("msi", use_last_error=True)
MSI.MsiOpenDatabaseW.argtypes = [ctypes.c_wchar_p, ctypes.c_void_p, ctypes.POINTER(ctypes.c_uint)]
MSI.MsiDatabaseOpenViewW.argtypes = [ctypes.c_uint, ctypes.c_wchar_p, ctypes.POINTER(ctypes.c_uint)]
MSI.MsiViewExecute.argtypes = [ctypes.c_uint, ctypes.c_uint]
MSI.MsiViewFetch.argtypes = [ctypes.c_uint, ctypes.POINTER(ctypes.c_uint)]
MSI.MsiRecordGetStringW.argtypes = [ctypes.c_uint, ctypes.c_uint, ctypes.c_wchar_p, ctypes.POINTER(ctypes.c_uint)]
MSI.MsiQueryProductStateW.argtypes = [ctypes.c_wchar_p]
MSI.MsiCloseHandle.argtypes = [ctypes.c_uint]
MSI.MsiOpenPackageW.argtypes = [ctypes.c_wchar_p, ctypes.POINTER(ctypes.c_uint)]
MSI.MsiSetPropertyW.argtypes = [ctypes.c_uint, ctypes.c_wchar_p, ctypes.c_wchar_p]
MSI.MsiDoActionW.argtypes = [ctypes.c_uint, ctypes.c_wchar_p]
MSI.MsiSetInternalUI.argtypes = [ctypes.c_uint, ctypes.c_void_p]


def verify_finish_launch(package, install, logs):
    """Run the real MSI launch action against a harmless executable in the isolated install."""
    fixture = logs / "launch-fixture"
    fixture.mkdir()
    (fixture / "Fixture.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>WinExe</OutputType>'
        '<TargetFramework>net8.0</TargetFramework><AssemblyName>battery-tray</AssemblyName>'
        '</PropertyGroup></Project>', encoding="utf-8")
    (fixture / "Program.cs").write_text(
        'System.IO.File.WriteAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, '
        '"after-install-launch.txt"), string.Join(" ", args));', encoding="utf-8")
    subprocess.run(["dotnet", "build", str(fixture / "Fixture.csproj"), "-c", "Release", "-o", str(fixture / "out"), "-v", "quiet"], check=True)
    for name in ("battery-tray.exe", "battery-tray.dll", "battery-tray.runtimeconfig.json"):
        shutil.copyfile(fixture / "out" / name, install / name)
    marker = install / "after-install-launch.txt"
    handle = ctypes.c_uint()
    previous_ui = MSI.MsiSetInternalUI(2, None)
    try:
        assert MSI.MsiOpenPackageW(str(package), ctypes.byref(handle)) == 0
        assert MSI.MsiSetPropertyW(handle, "INSTALLFOLDER", str(install) + "\\") == 0
        assert MSI.MsiSetPropertyW(handle, "BATTERYTRAYTEST", "1") == 0
        for action in ("CostInitialize", "FileCost", "CostFinalize", "LaunchBatteryTray"):
            result = MSI.MsiDoActionW(handle, action)
            assert result == 0, (action, result)
        received = None
        for _ in range(50):
            try:
                received = marker.read_text(encoding="utf-8")
            except (FileNotFoundError, PermissionError):
                pass
            if received == "--after-install":
                break
            time.sleep(0.1)
        assert received == "--after-install", repr(received)
        print("MSI finish launch action: PASS (isolated executable received --after-install)")
    finally:
        if handle.value:
            MSI.MsiCloseHandle(handle)
        MSI.MsiSetInternalUI(previous_ui, None)
        if marker.exists():
            marker.unlink()


def database_rows(path, query, columns):
    database, view, record = ctypes.c_uint(), ctypes.c_uint(), ctypes.c_uint()
    try:
        assert MSI.MsiOpenDatabaseW(str(path), None, ctypes.byref(database)) == 0
        assert MSI.MsiDatabaseOpenViewW(database, query, ctypes.byref(view)) == 0
        assert MSI.MsiViewExecute(view, 0) == 0
        rows = []
        while MSI.MsiViewFetch(view, ctypes.byref(record)) == 0:
            row = []
            for field in range(1, columns + 1):
                buffer = ctypes.create_unicode_buffer(2048)
                length = ctypes.c_uint(len(buffer))
                assert MSI.MsiRecordGetStringW(record, field, buffer, ctypes.byref(length)) == 0
                row.append(buffer.value)
            rows.append(tuple(row))
            MSI.MsiCloseHandle(record)
            record.value = 0
        return rows
    finally:
        for handle in (record, view, database):
            if handle.value:
                MSI.MsiCloseHandle(handle)


def property_value(path, name):
    return database_rows(path, f"SELECT `Value` FROM `Property` WHERE `Property`='{name}'", 1)[0][0]


def legacy_registration():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER,
                           r"Software\Microsoft\Windows\CurrentVersion\Uninstall\multi-tray_is1",
                           0, winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as key:
            return [winreg.EnumValue(key, i) for i in range(winreg.QueryInfoKey(key)[1])]
    except FileNotFoundError:
        return None


def data_hashes():
    root = Path(os.environ["LOCALAPPDATA"])
    return {str(p): hashlib.sha256(p.read_bytes()).hexdigest()
            for name in ("multi-tray", "battery-tray")
            for filename in ("settings.json", "battery-history.json")
            if (p := root / name / filename).is_file()
            and not (name == "battery-tray" and filename == "battery-history.json")}


def run_msi(operation, package, log, properties=()):
    command = [str(Path(os.environ["SystemRoot"]) / "System32" / "msiexec.exe"),
               operation, str(package), "/qn", "/norestart", "/l*v", str(log), *properties]
    result = subprocess.run(command, timeout=90, check=False)
    if result.returncode not in (0, 3010):
        text = log.read_text(encoding="utf-16", errors="replace") if log.exists() else ""
        lines = text.splitlines()
        for i, line in enumerate(lines):
            if "Return value 3" in line or "Error " in line:
                print("\n".join(lines[max(0, i - 12):i + 3]))
        raise RuntimeError(f"MSI {operation} failed: {result.returncode}; {log}")
    print(f"MSI {operation}: PASS ({result.returncode}); {log}")


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    package = Path(sys.argv[1]).resolve(strict=True)
    product = property_value(package, "ProductCode")
    assert MSI.MsiQueryProductStateW(product) != 5, "Package already installed; test would affect the current install"
    assert property_value(package, "ProductVersion") == VERSION
    checkboxes = database_rows(package,
        "SELECT `Property` FROM `Control` WHERE `Dialog_`='BatteryOptionsDlg' AND `Type`='CheckBox'", 1)
    assert set(checkboxes) == {("AUTOSTART",), ("DESKTOPSHORTCUT",)}, checkboxes
    shortcut_identity = database_rows(package, "SELECT * FROM MsiShortcutProperty", 4)
    assert {(row[1], row[2], row[3]) for row in shortcut_identity} == {
        ("AppShortcut", "System.AppUserModel.ID", "yixing233.BatteryTray"),
        ("DesktopAppShortcut", "System.AppUserModel.ID", "yixing233.BatteryTray"),
    }, shortcut_identity
    assert property_value(package, "WIXUI_EXITDIALOGOPTIONALCHECKBOXTEXT") == "安装完成后启动 battery-tray"
    launch = database_rows(package, "SELECT `Source`, `Target` FROM `CustomAction` WHERE `Action`='LaunchBatteryTray'", 2)
    assert launch == [("Fileb978022db483f5053784", "--after-install")], launch
    events = database_rows(package, "SELECT `Condition` FROM `ControlEvent` WHERE `Dialog_`='ExitDialog' AND `Argument`='LaunchBatteryTray'", 1)
    assert len(events) == 1 and "NOT BATTERYTRAYTEST" in events[0][0], events
    before_registry, before_data = legacy_registration(), data_hashes()
    test_id = uuid.uuid4().hex[:12]
    programs = (Path(os.environ["LOCALAPPDATA"]) / "Programs").resolve()
    install = programs / f"battery-tray-install-test-{test_id}"
    legacy = programs / f"battery-tray-legacy-test-{test_id}"
    for directory in (install, legacy):
        assert directory.resolve().parent == programs and directory.name.startswith("battery-tray-")
        directory.mkdir()
    logs = RELEASE / f"msi-verification-{test_id}"
    logs.mkdir()
    payload = logs / "previous-payload"
    shutil.copytree(OUTPUT, payload,
                    ignore=shutil.ignore_patterns("*.pdb"))
    shutil.copyfile(REPO / "LICENSE", payload / "LICENSE")
    (payload / "使用说明.txt").write_text(USAGE.format(version=VERSION), encoding="utf-8")
    previous = logs / "previous.msi"
    version_parts = VERSION.split(".")
    major, minor, patch = map(int, version_parts[:3])
    previous_version = f"{major}.{minor}.{patch - 1}" if patch else f"{major}.{minor - 1}.0"
    build_msi(payload, previous_version, previous, test_identity=test_id)
    test_package = logs / "current.msi"
    build_msi(payload, VERSION, test_package, test_identity=test_id)
    product = property_value(test_package, "ProductCode")
    previous_product = property_value(previous, "ProductCode")
    properties = [f"INSTALLFOLDER={install}", f"LEGACYINSTALLDIR={legacy}", "BATTERYTRAYTEST=1"]
    old_uninstaller = Path(os.environ["LOCALAPPDATA"]) / "Programs" / "multi-tray" / "unins000.exe"
    startup_name = "battery-tray-test-" + test_id
    state_key = "Software\\battery-tray\\InstallerTests\\" + test_id
    desktop_buffer = ctypes.create_unicode_buffer(260)
    assert ctypes.WinDLL("shell32").SHGetFolderPathW(None, 0x10, None, 0, desktop_buffer) == 0
    desktop_link = Path(desktop_buffer.value) / (startup_name + ".lnk")
    assert not desktop_link.exists(), "Test shortcut already exists"

    def startup_command():
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r"Software\Microsoft\Windows\CurrentVersion\Run") as key:
            try:
                return winreg.QueryValueEx(key, startup_name)[0]
            except FileNotFoundError:
                return None

    def saved_option(name):
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, state_key, 0, winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as key:
            return winreg.QueryValueEx(key, name)[0]

    def seed_legacy():
        (legacy / "multi-tray.exe").write_bytes(b"old product fixture")
        (legacy / "unins000.exe").write_bytes(old_uninstaller.read_bytes() if old_uninstaller.exists() else b"old uninstaller fixture")
        (legacy / "unins000.dat").write_bytes(b"old uninstall fixture")
        (legacy / "keep-user-file.txt").write_text("preserve unknown files", encoding="utf-8")

    try:
        seed_legacy()
        run_msi("/i", previous, logs / "01-install.log", properties)
        assert (install / "battery-tray.exe").is_file()
        assert not (legacy / "unins000.exe").exists()
        assert startup_command() is None and not desktop_link.exists()
        assert saved_option("PendingAutostart") == ""
        assert saved_option("DesktopShortcutChoice") == ""
        seed_legacy()
        run_msi("/i", test_package, logs / "02-upgrade.log", properties + ["AUTOSTART=1", "DESKTOPSHORTCUT=1"])
        assert MSI.MsiQueryProductStateW(previous_product) != 5, "Previous MSI was not removed"
        assert MSI.MsiQueryProductStateW(product) == 5
        assert not (legacy / "multi-tray.exe").exists() and not (legacy / "unins000.exe").exists()
        assert (legacy / "keep-user-file.txt").is_file()
        assert startup_command() == '"' + str(install / "battery-tray.exe") + '"'
        assert desktop_link.is_file()
        assert saved_option("PendingAutostart") == "1"
        assert saved_option("DesktopShortcutChoice") == "1"
        expected = hashlib.sha256((payload / "app.png").read_bytes()).hexdigest()
        (install / "app.png").write_bytes(b"damaged icon fixture")
        run_msi("/fa", test_package, logs / "03-repair.log")
        assert hashlib.sha256((install / "app.png").read_bytes()).hexdigest() == expected
        assert desktop_link.is_file() and startup_command() is not None
        for name in ("battery-tray.exe", "battery-tray.dll", "battery-tray.deps.json",
                     "battery-tray.runtimeconfig.json", "mouse-tray.exe", "app.ico", "app.png", "Fonts/lucide.ttf"):
            assert (install / name).read_bytes() == (payload / name).read_bytes(), name
        subprocess.run(["dotnet", str(install / "battery-tray.dll"), "--test-protocols"], check=True)
        run_msi("/i", test_package, logs / "04-disable-options.log", properties +
                ["REINSTALL=ALL", "REINSTALLMODE=amus", "AUTOSTART=0", "DESKTOPSHORTCUT=0"])
        assert startup_command() is None and not desktop_link.exists()
        assert saved_option("PendingAutostart") == "0"
        assert saved_option("DesktopShortcutChoice") == "0"
        run_msi("/fa", test_package, logs / "05-repair-disabled.log")
        assert startup_command() is None and not desktop_link.exists()
        verify_finish_launch(test_package, install, logs)
        (install / "keep-user-file.txt").write_text("preserve unknown files", encoding="utf-8")
        run_msi("/x", test_package, logs / "06-uninstall.log")
        assert MSI.MsiQueryProductStateW(product) != 5
        assert not (install / "battery-tray.exe").exists()
        assert (install / "keep-user-file.txt").is_file()
        assert before_registry == legacy_registration(), "Original multi-tray registration changed"
        assert before_data == data_hashes(), "Original settings/history changed"
        assert startup_command() is None and not desktop_link.exists()
        print("MSI validation PASS: install, upgrade, repair, enabled/disabled options, shortcut, startup, finish launch, uninstall and data preservation")
    finally:
        for candidate in (product, previous_product):
            if MSI.MsiQueryProductStateW(candidate) == 5:
                run_msi("/x", candidate, logs / f"cleanup-{candidate.strip('{}')}.log", properties)
        for directory in (install, legacy):
            # Only remove our own marker and empty test directories, never recursively delete user paths.
            assert directory.resolve().parent == programs
            marker = directory / "keep-user-file.txt"
            if marker.exists():
                marker.unlink()
            if directory.exists() and not any(directory.iterdir()):
                directory.rmdir()


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("Usage: python tools/verify_msi.py INSTALLER.msi")
    main()
