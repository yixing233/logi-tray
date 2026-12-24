"""Publish fresh application files and build the per-user NSIS installer."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import uuid
import xml.etree.ElementTree as ET

REPO = Path(__file__).resolve().parents[1]
RELEASE = REPO / "release"
PROJECT = REPO / "battery-tray" / "BatteryTray.csproj"
VERSION = ET.parse(PROJECT).findtext(".//Version")
NS = "http://wixtoolset.org/schemas/v4/wxs"
ET.register_namespace("", NS)
COMPONENT_NAMESPACE = uuid.UUID("f710d9bf-3354-578a-a2c6-7ba3383a21f9")
EXTENSIONS = ("WixToolset.UI.wixext", "WixToolset.Netfx.wixext")
WIX_VERSION = "4.0.6"

USAGE = """battery-tray v{version} · 使用说明

支持罗技、迈从 MCHOSE、ATK / VXE / VGN 无线设备的电量读取与低电量提醒。
Windows 10 1703 及以上还可读取已配对且已连接的蓝牙 LE 设备，设备需支持标准 GATT 电量服务。
左键托盘打开最低电量设备的独立详情气泡，右键提供设备选择、设置、刷新和退出。
在设备卡片上切换“近 24 小时电量”和“近 30 天趋势”，悬停柱状图可查看采样时间、充放电状态、变化量和充电记录。
保持运行以积累样本。充电、充电状态未知、离线、读数中断或数据不足时暂停预测。
设置中可选择跟随系统、浅色、深色主题，窗口材质可选纯色、Mica 或亚克力。
电量胶囊作为子窗口嵌入 Windows 主任务栏，仅显示设备类型图标与电量，悬停查看设备名称，点击打开对应设备的独立详情气泡。
默认贴在主任务栏右侧托盘的左边，最低电量设备位于左侧最前层，其他层向右错位露出。
升级时会清理旧版保存的“任务栏上方”模式，统一显示在任务栏内部。
点击堆叠向左展开，右边缘固定。设备从左向右按电量递增排列，短暂掉读时灰色保留上次电量并自动复查，确认离线后显示“--”。
点击外侧收起，设备较多时使用滚轮横向滚动。可拖动调整位置。
资源管理器重建主任务栏后会自动恢复嵌入；全屏应用时自动收起。

安装到当前用户的 Programs\\battery-tray。
需要 .NET Desktop Runtime 8.0 x64：
https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0
卸载通过 Windows 设置中的应用列表或开始菜单的卸载入口完成。
升级会保留设置和电量记录。
首次启动会复制旧 multi-tray 的 settings.json 与 battery-history.json；新配置优先。
数据目录：%LOCALAPPDATA%\\battery-tray。
安装选项页可选择开机自动启动和创建桌面快捷方式；全新安装默认不勾选。
安装完成页可选择立即启动，启动后会尝试将托盘图标显示在任务栏。

命令行：--list、--test-protocols、--check-update、--show-settings、--show-details。
项目：https://github.com/yixing233/logi-tray
"""


def run(command, env=None):
    subprocess.run([str(x) for x in command], cwd=REPO, env=env, check=True)


def wix_environment():
    env = os.environ.copy()
    scratch = RELEASE / "build-temp"
    scratch.mkdir(parents=True, exist_ok=True)
    env.update(TEMP=str(scratch), TMP=str(scratch), DOTNET_ROLL_FORWARD="LatestMajor")
    return env


def find_wix():
    candidates = [os.environ.get("WIX_TOOL_PATH", ""), RELEASE / "wix" / "wix.exe",
                  shutil.which("wix") or ""]
    for candidate in candidates:
        if candidate and Path(candidate).is_file():
            return Path(candidate)
    raise SystemExit("Install WiX: dotnet tool install wix --version 4.0.6 --tool-path release/wix")


def find_nsis():
    candidates = [
        os.environ.get("MAKENSIS_PATH"),
        shutil.which("makensis"),
        Path(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)")) / "NSIS" / "makensis.exe",
        RELEASE / "nsis" / "makensis.exe",
    ]
    for candidate in candidates:
        if candidate and Path(candidate).is_file():
            return Path(candidate).resolve()
    raise SystemExit("Install NSIS 3 or set MAKENSIS_PATH to makensis.exe")


def ensure_extensions(wix):
    paths = []
    for extension in EXTENSIONS:
        path = REPO / ".wix" / "extensions" / extension / WIX_VERSION / "wixext4" / f"{extension}.dll"
        if not path.is_file():
            run([wix, "extension", "add", f"{extension}/{WIX_VERSION}"], wix_environment())
        if not path.is_file():
            raise SystemExit(f"Missing WiX extension: {path}")
        paths.append(path)
    return paths


def element(parent, tag, **attributes):
    return ET.SubElement(parent, f"{{{NS}}}{tag}", attributes)


def payload_files(staging):
    return sorted(p for p in staging.rglob("*")
                  if p.is_file() and p.suffix not in (".pdb", ".xml", ".wxs", ".rtf"))


def write_files_fragment(staging, state_key="Software\\battery-tray\\Installer", component_namespace=COMPONENT_NAMESPACE):
    files = payload_files(staging)
    root = ET.Element(f"{{{NS}}}Wix")
    fragment = element(root, "Fragment")
    directory_ref = element(fragment, "DirectoryRef", Id="INSTALLFOLDER")
    directories = {Path("."): ("INSTALLFOLDER", directory_ref)}
    group = element(fragment, "ComponentGroup", Id="AppFiles")
    for path in files:
        relative = path.relative_to(staging)
        for parent in reversed(relative.parent.parents):
            if parent == Path("."):
                continue
            if parent not in directories:
                key = "Dir" + hashlib.sha1(parent.as_posix().encode()).hexdigest()[:16]
                directories[parent] = (key, element(directories[parent.parent][1], "Directory", Id=key, Name=parent.name))
        if relative.parent not in directories:
            parent = relative.parent
            key = "Dir" + hashlib.sha1(parent.as_posix().encode()).hexdigest()[:16]
            directories[parent] = (key, element(directories[parent.parent][1], "Directory", Id=key, Name=parent.name))
        key = hashlib.sha1(relative.as_posix().encode()).hexdigest()[:20]
        component_id = "Cmp" + key
        component = element(directories[relative.parent][1], "Component", Id=component_id,
                            Guid=str(uuid.uuid5(component_namespace, relative.as_posix())).upper())
        element(component, "File", Id="File" + key, Source=str(path), KeyPath="no")
        element(component, "RegistryValue", Root="HKCU", Key=state_key + "\\Files",
                Name=key, Type="integer", Value="1", KeyPath="yes")
        element(group, "ComponentRef", Id=component_id)
    cleanup = element(directory_ref, "Component", Id="AppFolders",
                      Guid="*")
    for index, (directory_id, _) in enumerate(directories.values()):
        element(cleanup, "RemoveFolder", Id=f"RemoveAppFolder{index}", Directory=directory_id, On="uninstall")
    element(cleanup, "RemoveFolder", Id="RemoveUserPrograms", Directory="UserPrograms", On="uninstall")
    element(cleanup, "RegistryValue", Root="HKCU", Key=state_key,
            Name="Folders", Type="integer", Value="1", KeyPath="yes")
    element(group, "ComponentRef", Id="AppFolders")
    destination = staging / "AppFiles.wxs"
    ET.indent(root)
    ET.ElementTree(root).write(destination, encoding="utf-8", xml_declaration=True)
    return destination


def write_license(staging):
    text = (REPO / "LICENSE").read_text(encoding="utf-8")
    text = text.replace("\\", "\\\\").replace("{", "\\{").replace("}", "\\}")
    text = text.replace("\n", "\\par\n")
    destination = staging / "License.rtf"
    destination.write_text("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Segoe UI;}}\\f0\\fs18\n" + text + "}", encoding="utf-8")
    return destination


def build_msi(staging, version, output, wix=None, test_identity=None):
    wix = wix or find_wix()
    extensions = ensure_extensions(wix)
    state_key = "Software\\battery-tray\\Installer"
    namespace = COMPONENT_NAMESPACE
    test_defines = []
    if test_identity:
        namespace = uuid.uuid5(COMPONENT_NAMESPACE, test_identity)
        state_key = "Software\\battery-tray\\InstallerTests\\" + test_identity
        for name, value in {
            "UpgradeCode": str(namespace).upper(), "InstallerRegistryKey": state_key,
            "StartupValueName": "battery-tray-test-" + test_identity,
            "DesktopShortcutName": "battery-tray-test-" + test_identity,
        }.items():
            test_defines.extend(["-d", f"{name}={value}"])
    files_fragment = write_files_fragment(staging, state_key, namespace)
    license_rtf = write_license(staging)
    command = [wix, "build", REPO / "setup" / "BatteryTray.wxs", REPO / "setup" / "BatteryOptionsDlg.wxs", files_fragment,
               "-arch", "x64", "-culture", "zh-CN", "-d", f"AppVersion={version}",
               "-d", f"RepoRoot={REPO}", "-d", f"LicenseRtf={license_rtf}",
               "-intermediatefolder", RELEASE / "build-temp", "-pdbtype", "none", "-out", output]
    command.extend(test_defines)
    for extension in extensions:
        command.extend(["-ext", extension])
    run(command, wix_environment())
    return output


def build_nsis(staging, version, output, nsis=None, test_identity=None):
    nsis = nsis or find_nsis()
    files = payload_files(staging)
    with tempfile.TemporaryDirectory(prefix="nsis-build-", dir=RELEASE) as temporary:
        macros = Path(temporary) / "payload.nsh"
        install = []
        uninstall = []
        directories = set()
        for file in files:
            relative = file.relative_to(staging)
            destination = str(relative).replace("$", "$$")
            parent = "" if relative.parent == Path(".") else "\\" + str(relative.parent).replace("$", "$$")
            source = str(file).replace("$", "$$")
            install.extend([f'SetOutPath "$INSTDIR{parent}"', f'File "{source}"', 'IfErrors install_failed'])
            uninstall.extend([f'Delete "$INSTDIR\\{destination}"', 'IfErrors uninstall_failed'])
            directories.update(folder for folder in relative.parents if folder != Path("."))
        for folder in sorted(directories, key=lambda path: (-len(path.parts), path)):
            uninstall.append(f'RMDir "$INSTDIR\\{str(folder).replace("$", "$$")}"')
        macros.write_text("\n".join((
            "!macro InstallPayload", *install, "!macroend",
            "!macro UninstallPayload", *uninstall, "!macroend", "",
        )), encoding="utf-8-sig")
        command = [
            nsis, "/V3", "/WX", "/INPUTCHARSET", "UTF8", f"/DAppVersion={version}", f"/DOutputFile={output}",
            f"/DPayloadInclude={macros}", REPO / "setup" / "BatteryTray.nsi",
        ]
        if test_identity:
            test_upgrade = str(uuid.uuid5(COMPONENT_NAMESPACE, test_identity)).upper()
            command[-1:-1] = [
                f"/DTestIdentity={test_identity}", f"/DUpgradeCode={{{test_upgrade}}}",
                f"/DTestRoot={output.parent}",
            ]
        env = os.environ.copy()
        env.update(TEMP=temporary, TMP=temporary)
        run(command, env)
    return output


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--msi", action="store_true", help="Build the legacy WiX installer")
    args = parser.parse_args()
    RELEASE.mkdir(exist_ok=True)
    tool = find_wix() if args.msi else find_nsis()
    native = REPO / "native" / "build" / "mouse-tray.exe"
    if not native.is_file():
        subprocess.run(["cmd", "/c", "build.bat"], cwd=REPO / "native", check=True)
    with tempfile.TemporaryDirectory(prefix="battery-tray-publish-", dir=RELEASE) as temporary:
        staging = Path(temporary).resolve()
        assert staging.is_relative_to(RELEASE.resolve()), "Unexpected publish directory"
        run(["dotnet", "publish", PROJECT, "-c", "Release", "--self-contained", "false",
             "-o", staging, "-v", "minimal"])
        run(["dotnet", staging / "battery-tray.dll", "--test-protocols"])
        run([staging / "mouse-tray.exe", "--test-battery"])
        shutil.copyfile(REPO / "LICENSE", staging / "LICENSE")
        (staging / "使用说明.txt").write_text(USAGE.format(version=VERSION), encoding="utf-8")
        if args.msi:
            output = RELEASE / f"battery-tray-v{VERSION}-setup.msi"
            build_msi(staging, VERSION, output, tool)
        else:
            output = RELEASE / f"battery-tray-v{VERSION}-setup.exe"
            build_nsis(staging, VERSION, output, tool)
    print(f"\n{output} · {output.stat().st_size / 1024 / 1024:.2f} MiB")


if __name__ == "__main__":
    main()
