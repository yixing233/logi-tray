"""Exercise fresh NSIS installation, MSI migration and uninstall under a test identity."""
from pathlib import Path
import os
import shutil
import subprocess
import time
import uuid
import winreg
import ctypes

from package_release import REPO, RELEASE, PROJECT, VERSION, USAGE, build_msi, build_nsis, payload_files
from verify_msi import MSI, data_hashes, legacy_registration, property_value, run_msi

RUN_KEY = r"Software\Microsoft\Windows\CurrentVersion\Run"


def registry_value(key, value):
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, key, 0, winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as entry:
            return winreg.QueryValueEx(entry, value)[0]
    except FileNotFoundError:
        return None


def shell_folder(folder_id):
    path = ctypes.create_unicode_buffer(260)
    assert ctypes.WinDLL("shell32").SHGetFolderPathW(None, folder_id, None, 0, path) == 0
    return Path(path.value)


def install_exe(setup, env, install=None):
    command = subprocess.list2cmdline([str(setup), "/S"])
    if install:
        command += f" /D={install}"
    subprocess.run(command, env=env, check=True, timeout=90)


def uninstall_exe(install, uninstall_key, env):
    subprocess.run([str(install / "uninstall.exe"), "/S"], env=env, check=True, timeout=45)
    for _ in range(100):
        if (not registry_value(uninstall_key, "DisplayVersion")
                and not (install / "uninstall.exe").exists()):
            return
        time.sleep(0.2)
    raise AssertionError(f"NSIS uninstall did not finish: {install}")


def main():
    RELEASE.mkdir(exist_ok=True)
    identity = uuid.uuid4().hex[:12]
    name = f"battery-tray-test-{identity}"
    state_key = "Software\\battery-tray\\InstallerTests\\" + identity
    uninstall_key = r"Software\Microsoft\Windows\CurrentVersion\Uninstall" + "\\" + name
    production_key = r"Software\battery-tray\Installer"
    before = (data_hashes(), legacy_registration(), registry_value(production_key, "InstallPath"),
              registry_value(RUN_KEY, "battery-tray"))
    logs = RELEASE / f"nsis-verification-{identity}"
    logs.mkdir()
    scratch = logs / "temp"
    scratch.mkdir()
    env = os.environ.copy()
    env.update(TEMP=str(scratch), TMP=str(scratch))
    payload = logs / "payload"
    subprocess.run(
        ["dotnet", "publish", str(PROJECT), "-c", "Release", "--self-contained", "false", "-o", str(payload)],
        cwd=REPO, check=True,
    )
    shutil.copyfile(REPO / "LICENSE", payload / "LICENSE")
    (payload / "使用说明.txt").write_text(USAGE.format(version=VERSION), encoding="utf-8")
    setup = logs / "test-setup.exe"
    build_nsis(payload, VERSION, setup, test_identity=identity)
    package = logs / "previous.msi"
    build_msi(payload, "1.11.0", package, test_identity=identity)
    product = property_value(package, "ProductCode")
    install = logs / "安装验证"
    legacy = logs / "legacy"
    start_menu = logs / "start-menu"
    desktop = logs / "desktop.lnk"
    msi_desktop = shell_folder(0x10) / (name + ".lnk")
    preserved = install / "keep-user-file.txt"
    app_id = "yixing233.BatteryTray".encode("utf-16le")

    def check_payload():
        for source in payload_files(payload):
            assert (install / source.relative_to(payload)).read_bytes() == source.read_bytes(), source
        assert registry_value(uninstall_key, "DisplayVersion") == VERSION
        assert app_id in (start_menu / "battery-tray.lnk").read_bytes()

    try:
        assert not install.exists() and not legacy.exists() and not desktop.exists() and not msi_desktop.exists()
        install_exe(setup, env, install)
        check_payload()
        assert registry_value(state_key, "PendingAutostart") == "0"
        assert registry_value(RUN_KEY, name) is None and not desktop.exists()
        (install / "app.png").write_bytes(b"damaged fixture")
        install_exe(setup, env)
        check_payload()
        preserved.write_bytes(b"keep")
        uninstall_exe(install, uninstall_key, env)
        assert preserved.read_bytes() == b"keep" and not (install / "battery-tray.exe").exists()
        print("NSIS clean install, same-version reinstall, shortcut identity and uninstall PASS", flush=True)

        properties = [f"INSTALLFOLDER={install}", f"LEGACYINSTALLDIR={legacy}", "BATTERYTRAYTEST=1",
                      "AUTOSTART=1", "DESKTOPSHORTCUT=1"]
        run_msi("/i", package, logs / "01-msi-install.log", properties)
        assert MSI.MsiQueryProductStateW(product) == 5
        assert msi_desktop.exists() and registry_value(RUN_KEY, name)
        install_exe(setup, env)
        assert MSI.MsiQueryProductStateW(product) != 5
        check_payload()
        assert registry_value(state_key, "PendingAutostart") == "1"
        assert registry_value(state_key, "DesktopShortcutChoice") == "1"
        assert registry_value(RUN_KEY, name) == f'"{install / "battery-tray.exe"}"'
        assert app_id in desktop.read_bytes()
        assert not msi_desktop.exists()
        assert preserved.read_bytes() == b"keep"
        uninstall_exe(install, uninstall_key, env)
        assert registry_value(RUN_KEY, name) is None and not desktop.exists() and not start_menu.exists()
        assert preserved.read_bytes() == b"keep"
        assert before == (data_hashes(), legacy_registration(), registry_value(production_key, "InstallPath"),
                          registry_value(RUN_KEY, "battery-tray"))
        print("MSI migration, carried-over options and user data preservation PASS", flush=True)
    finally:
        if (install / "uninstall.exe").exists():
            uninstall_exe(install, uninstall_key, env)
        if MSI.MsiQueryProductStateW(product) == 5:
            run_msi("/x", product, logs / "cleanup-msi.log")
        if preserved.exists():
            preserved.unlink()
        for directory in (install, legacy):
            if directory.is_dir() and not any(directory.iterdir()):
                directory.rmdir()


if __name__ == "__main__":
    main()
