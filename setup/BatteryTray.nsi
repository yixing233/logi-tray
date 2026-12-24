Unicode true
ManifestDPIAware true
RequestExecutionLevel user

!include "MUI2.nsh"
!include "WordFunc.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"
!include "Win\COM.nsh"
!include "Win\Propkey.nsh"
!include "${PayloadInclude}"

!ifdef TestIdentity
  !define InstallName "battery-tray-test-${TestIdentity}"
  !define StateKey "Software\battery-tray\InstallerTests\${TestIdentity}"
  !define AppMenu "${TestRoot}\start-menu"
  !define DesktopLink "${TestRoot}\desktop.lnk"
!else
  !define InstallName "battery-tray"
  !define StateKey "Software\battery-tray\Installer"
  !define UpgradeCode "{D6DCA4B3-482F-56DF-8C74-14C0DA5F819E}"
  !define AppMenu "$SMPROGRAMS\${InstallName}"
  !define DesktopLink "$DESKTOP\${InstallName}.lnk"
!endif
!define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\${InstallName}"
!define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
!define Url "https://github.com/yixing233/logi-tray"

Name "battery-tray ${AppVersion}"
OutFile "${OutputFile}"
InstallDir "$LOCALAPPDATA\Programs\${InstallName}"
SetCompressor /SOLID lzma
AllowSkipFiles off
VIProductVersion "${AppVersion}.0"
VIAddVersionKey /LANG=2052 "ProductName" "battery-tray"
VIAddVersionKey /LANG=2052 "CompanyName" "yixing233"
VIAddVersionKey /LANG=2052 "FileDescription" "battery-tray 安装程序"
VIAddVersionKey /LANG=2052 "FileVersion" "${AppVersion}"
VIAddVersionKey /LANG=2052 "ProductVersion" "${AppVersion}"
VIAddVersionKey /LANG=2052 "LegalCopyright" "Copyright (C) 2026 yixing233"

Var MsiProduct
Var ExistingDirectory
Var ShortcutPath
Var ShortcutResult

!macro TestTrace Text
!ifdef TestIdentity
  FileOpen $9 "$EXEDIR\installer-trace.txt" a
  FileSeek $9 0 END
  FileWriteUTF16LE $9 "${Text}$\r$\n"
  FileClose $9
!endif
!macroend

!define MUI_ICON "..\battery-tray\app.ico"
!define MUI_UNICON "..\battery-tray\app.ico"
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_NODESC
!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipUpgradeDirectory
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\battery-tray.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--after-install"
!define MUI_FINISHPAGE_RUN_TEXT "启动 battery-tray"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Section "battery-tray" AppSection
  SectionIn RO
  ${If} $ExistingDirectory != ""
    StrCpy $INSTDIR $ExistingDirectory
  ${EndIf}
  Call CheckRegistryAccess
  Call RequestAppExit
  !insertmacro TestTrace "destination=$INSTDIR"
  ClearErrors
  CreateDirectory "$INSTDIR"
  IfErrors install_failed
  GetTempFileName $0 "$INSTDIR"
  IfErrors install_failed
  !insertmacro TestTrace "write probe=$0"
  Delete "$0"

  ${If} $MsiProduct != ""
    ClearErrors
    StrCpy $0 -1
    ExecWait '"$SYSDIR\msiexec.exe" /x $MsiProduct /qn /norestart /l*v "$TEMP\${InstallName}-msi-migration.log"' $0
    ${If} ${Errors}
    ${OrIf} $0 != 0
      ${If} $0 == 3010
        MessageBox MB_ICONINFORMATION|MB_OK "旧版 MSI 已移除。请重启 Windows 后重新运行安装包。" /SD IDOK
        SetErrorLevel 3010
      ${Else}
        MessageBox MB_ICONSTOP|MB_OK "旧 MSI 卸载失败（$0）。请在 Windows 设置中卸载旧版后重试。日志：$TEMP\${InstallName}-msi-migration.log" /SD IDOK
        SetErrorLevel 20
      ${EndIf}
      Abort
    ${EndIf}
  ${EndIf}

  ClearErrors
  SetOverwrite on
  !insertmacro InstallPayload
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  IfErrors install_failed
  !insertmacro TestTrace "payload and uninstaller written"

  CreateDirectory "${AppMenu}"
  IfErrors install_failed
  StrCpy $ShortcutPath "${AppMenu}\battery-tray.lnk"
  Call WriteAppShortcut
  IfErrors install_failed
  CreateShortcut "${AppMenu}\卸载 battery-tray.lnk" "$INSTDIR\uninstall.exe"
  IfErrors install_failed
  !insertmacro TestTrace "shortcuts written"

  ClearErrors
  WriteRegStr HKCU "${StateKey}" "InstallPath" "$INSTDIR"
  IfErrors install_failed
  !insertmacro TestTrace "install path registered"
  WriteRegStr HKCU "${UninstallKey}" "DisplayName" "${InstallName}"
  WriteRegStr HKCU "${UninstallKey}" "DisplayVersion" "${AppVersion}"
  WriteRegStr HKCU "${UninstallKey}" "Publisher" "yixing233"
  WriteRegStr HKCU "${UninstallKey}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UninstallKey}" "DisplayIcon" "$INSTDIR\battery-tray.exe"
  WriteRegStr HKCU "${UninstallKey}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegStr HKCU "${UninstallKey}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegStr HKCU "${UninstallKey}" "URLInfoAbout" "${Url}"
  WriteRegDWORD HKCU "${UninstallKey}" "NoModify" 1
  WriteRegDWORD HKCU "${UninstallKey}" "NoRepair" 1
  IfErrors install_failed
  Goto install_done
install_failed:
  MessageBox MB_ICONSTOP|MB_OK "安装失败。请确认安装目录可写、程序已退出，然后重新运行安装包。$\r$\n$INSTDIR" /SD IDOK
  SetErrorLevel 21
  Abort
install_done:
SectionEnd

Section /o "开机自动启动 battery-tray" StartOption
SectionEnd

Section /o "创建桌面快捷方式" DesktopOption
SectionEnd

Section "-保存安装选项"
  ClearErrors
  ${If} ${SectionIsSelected} ${StartOption}
    WriteRegStr HKCU "${RunKey}" "${InstallName}" '"$INSTDIR\battery-tray.exe"'
    WriteRegStr HKCU "${StateKey}" "PendingAutostart" "1"
  ${Else}
    DeleteRegValue HKCU "${RunKey}" "${InstallName}"
    ClearErrors
    WriteRegStr HKCU "${StateKey}" "PendingAutostart" "0"
  ${EndIf}
  IfErrors options_failed
  ${If} ${SectionIsSelected} ${DesktopOption}
    StrCpy $ShortcutPath "${DesktopLink}"
    Call WriteAppShortcut
    IfErrors options_failed
    WriteRegStr HKCU "${StateKey}" "DesktopShortcutChoice" "1"
  ${Else}
    Delete "${DesktopLink}"
    ClearErrors
    WriteRegStr HKCU "${StateKey}" "DesktopShortcutChoice" "0"
  ${EndIf}
  IfErrors options_failed options_done
options_failed:
  MessageBox MB_ICONSTOP|MB_OK "无法保存全部安装选项，请重新运行安装程序。" /SD IDOK
  SetErrorLevel 22
  Abort
options_done:
SectionEnd

Function .onInit
  !insertmacro TestTrace "initialized; temp=$TEMP local=$LOCALAPPDATA"
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP|MB_OK "此安装包需要 64 位 Windows。" /SD IDOK
    SetErrorLevel 23
    Abort
  ${EndIf}
  SetRegView 64
  ReadRegStr $0 HKLM "SOFTWARE\dotnet\Setup\InstalledVersions\x64" "InstallLocation"
  ${If} $0 == ""
    StrCpy $0 "$PROGRAMFILES64\dotnet"
  ${EndIf}
  StrCpy $0 "$0\shared\Microsoft.WindowsDesktop.App"
  FindFirst $1 $2 "$0\8.0.*"
  ${While} $2 != ""
    IfFileExists "$0\$2\PresentationFramework.dll" runtime_found
    FindNext $1 $2
  ${EndWhile}
  FindClose $1
  MessageBox MB_ICONSTOP|MB_OK "请先安装 .NET Desktop Runtime 8.0 x64。$\r$\nhttps://dotnet.microsoft.com/zh-cn/download/dotnet/8.0" /SD IDOK
  SetErrorLevel 24
  Abort
runtime_found:
  FindClose $1

  ; Use the per-user install path shared with the previous MSI.
  ReadRegStr $ExistingDirectory HKCU "${StateKey}" "InstallPath"
  ReadRegStr $0 HKCU "${UninstallKey}" "DisplayVersion"
  ${If} $0 != ""
    ${VersionCompare} "$0" "${AppVersion}" $1
    ${If} $1 == 1
      MessageBox MB_ICONSTOP|MB_OK "已安装更新版本的 battery-tray。" /SD IDOK
      SetErrorLevel 25
      Abort
    ${EndIf}
  ${EndIf}

  System::Call 'msi::MsiEnumRelatedProductsW(w "${UpgradeCode}", i 0, i 0, &w39 .r1)i.r0'
  !insertmacro TestTrace "MSI enumeration status=$0 product=$1"
  ${If} $0 == 0
    StrCpy $MsiProduct $1
    System::Call 'msi::MsiEnumRelatedProductsW(w "${UpgradeCode}", i 0, i 1, &w39 .r1)i.r0'
    ${If} $0 != 259
      MessageBox MB_ICONSTOP|MB_OK "检测到多条或异常的旧版 MSI 登记，请先在 Windows 设置中检查 battery-tray 的安装状态。" /SD IDOK
      SetErrorLevel 26
      Abort
    ${EndIf}
  ${ElseIf} $0 != 259
    MessageBox MB_ICONSTOP|MB_OK "无法读取旧版 MSI 登记（$0）。" /SD IDOK
    SetErrorLevel 27
    Abort
  ${EndIf}

  ReadRegStr $0 HKCU "${RunKey}" "${InstallName}"
  !ifndef TestIdentity
    ${If} $0 == ""
      ReadRegStr $0 HKCU "${RunKey}" "multi-tray"
    ${EndIf}
  !endif
  ${If} $0 != ""
    !insertmacro SelectSection ${StartOption}
  ${EndIf}
  ReadRegStr $0 HKCU "${StateKey}" "DesktopShortcutChoice"
  ${If} $0 == "1"
    !insertmacro SelectSection ${DesktopOption}
  ${EndIf}
FunctionEnd

Function SkipUpgradeDirectory
  ${If} $ExistingDirectory != ""
    StrCpy $INSTDIR $ExistingDirectory
    Abort
  ${EndIf}
FunctionEnd

!macro CheckRegistryKey Key Access
  System::Call 'advapi32::RegOpenKeyExW(p 0x80000001, w "${Key}", i 0, i ${Access}, *p .r0)i.r1'
  ${If} $1 != 0
    !insertmacro TestTrace "registry access failed: ${Key} ($1)"
    MessageBox MB_ICONSTOP|MB_OK "无法写入当前用户的安装登记（$1）。请检查账户权限后重试。$\r$\nHKCU\${Key}" /SD IDOK
    SetErrorLevel 29
    Abort
  ${EndIf}
  System::Call 'advapi32::RegCloseKey(p r0)'
!macroend

Function CheckRegistryAccess
  ; Check create/write permissions before asking Windows Installer to remove the old package.
  !insertmacro CheckRegistryKey "Software" 0x104
  !insertmacro CheckRegistryKey "Software\Microsoft\Windows\CurrentVersion\Uninstall" 0x104
  !insertmacro CheckRegistryKey "Software\Microsoft\Windows\CurrentVersion" 0x104
FunctionEnd

!macro DefineRequestAppExit Prefix
Function ${Prefix}RequestAppExit
  System::Call 'kernel32::OpenEventW(i 2, i 0, w "Local\${InstallName}.exit")p.r0'
  ${If} $0 P= 0
    Return
  ${EndIf}
  System::Call 'kernel32::SetEvent(p r0)'
  System::Call 'kernel32::CloseHandle(p r0)'
  StrCpy $1 0
  ${Do}
    Sleep 250
    System::Call 'kernel32::OpenEventW(i 2, i 0, w "Local\${InstallName}.exit")p.r0'
    ${If} $0 P= 0
      Return
    ${EndIf}
    System::Call 'kernel32::CloseHandle(p r0)'
    IntOp $1 $1 + 1
  ${LoopWhile} $1 < 40
  MessageBox MB_ICONSTOP|MB_OK "battery-tray 尚未退出，请从托盘菜单退出后重试。" /SD IDOK
  SetErrorLevel 28
  Abort
FunctionEnd
!macroend
!insertmacro DefineRequestAppExit ""
!insertmacro DefineRequestAppExit "un."

Function WriteAppShortcut
  ; Set the same AppUserModelID used by the tray and notification identity.
  StrCpy $ShortcutResult 1
  !insertmacro ComHlpr_CreateInProcInstance ${CLSID_ShellLink} ${IID_IShellLink} r0 ".r5"
  !insertmacro TestTrace "create ShellLink=$5 interface=$0"
  ${If} $0 P<> 0
    ${IShellLink::SetPath} $0 '("$INSTDIR\battery-tray.exe")'
    ${IShellLink::SetWorkingDirectory} $0 '("$INSTDIR")'
    ${IUnknown::QueryInterface} $0 '("${IID_IPropertyStore}",.r1)'
    ${If} $1 P<> 0
      System::Call '*${SYSSTRUCT_PROPERTYKEY}(${PKEY_AppUserModel_ID})p.r2'
      System::Call '*(&w64 "yixing233.BatteryTray")p.r3'
      System::Call '*${SYSSTRUCT_PROPVARIANT}(${VT_LPWSTR},,$3)p.r6'
      ${IPropertyStore::SetValue} $1 '($2,$6).r4'
      !insertmacro TestTrace "set property=$4"
      ${If} $4 == 0
        ${IPropertyStore::Commit} $1 '.r4'
      ${EndIf}
      System::Free $6
      System::Free $3
      System::Free $2
      ${IUnknown::Release} $1 ""
      ${If} $4 == 0
        ${IUnknown::QueryInterface} $0 '("${IID_IPersistFile}",.r1)'
        ${If} $1 P<> 0
          ${IPersistFile::Save} $1 '("$ShortcutPath",1).r4'
          !insertmacro TestTrace "save shortcut=$4 path=$ShortcutPath"
          ${IUnknown::Release} $1 ""
          StrCpy $ShortcutResult $4
        ${EndIf}
      ${EndIf}
    ${EndIf}
    ${IUnknown::Release} $0 ""
  ${EndIf}
  ${If} $ShortcutResult != 0
    SetErrors
  ${Else}
    ClearErrors
  ${EndIf}
FunctionEnd

Function un.onInit
  SetRegView 64
FunctionEnd

Section "Uninstall"
  Call un.RequestAppExit
  SetOutPath "$TEMP"
  ClearErrors
  !insertmacro UninstallPayload
  Delete "$INSTDIR\uninstall.exe"
  RMDir "$INSTDIR"
  Delete "${AppMenu}\battery-tray.lnk"
  Delete "${AppMenu}\卸载 battery-tray.lnk"
  RMDir "${AppMenu}"
  Delete "${DesktopLink}"
  DeleteRegValue HKCU "${RunKey}" "${InstallName}"
  DeleteRegKey HKCU "${UninstallKey}"
  DeleteRegKey HKCU "${StateKey}"
  Goto uninstall_done
uninstall_failed:
  MessageBox MB_ICONSTOP|MB_OK "部分程序文件无法删除，请确认 battery-tray 已退出后重新卸载。" /SD IDOK
  SetErrorLevel 30
  Abort
uninstall_done:
SectionEnd
