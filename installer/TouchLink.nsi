Unicode true
!include MUI2.nsh
!include x64.nsh
!include LogicLib.nsh
!ifndef VERSION
  !define VERSION 1.1.0
!endif
!define REGU "Software\Microsoft\Windows\CurrentVersion\Uninstall\TouchLink"
Name "TouchLink"
OutFile "${OUT}"
InstallDir "$PROGRAMFILES64\TouchLink"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
ManifestDPIAware true
BrandingText "TouchLink ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "TouchLink"
VIAddVersionKey FileDescription "TouchLink Setup"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey LegalCopyright "TouchLink"
!define MUI_ICON "${SRC}\src\TouchLink\touchlink.ico"
!define MUI_UNICON "${SRC}\src\TouchLink\touchlink.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "${SRC}\installer\welcome.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "${SRC}\installer\welcome.bmp"
!define MUI_WELCOMEPAGE_TITLE "Set up TouchLink"
!define MUI_WELCOMEPAGE_TEXT "Control this PC from your iPhone over your own Wi-Fi.$\r$\n$\r$\nSetup adds the app and one Windows Firewall rule that lets devices on your local network connect. It doesn't install any drivers or services."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Open TouchLink and pair my iPhone"
!define MUI_FINISHPAGE_RUN_FUNCTION RunAsUser
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_COMPONENTS
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "TouchLink needs 64-bit Windows." /SD IDOK
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
  ReadRegStr $0 HKLM "${REGU}" "InstallLocation"
  ${If} $0 != ""
    StrCpy $INSTDIR $0
  ${EndIf}
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 528040
    MessageBox MB_ICONSTOP "TouchLink needs .NET Framework 4.8, which is part of Windows 11. Please run Windows Update, then try again." /SD IDOK
    Abort
  ${EndIf}
FunctionEnd

; Explorer starts it with normal rights, so games it opens never run as administrator.
Function RunAsUser
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\TouchLink.exe"'
FunctionEnd

Section "TouchLink" S1
  SectionIn RO
  ${If} ${FileExists} "$INSTDIR\TouchLink.exe"
    ExecWait '"$INSTDIR\TouchLink.exe" --quit'
  ${EndIf}
  RMDir /r "$INSTDIR\wwwroot"
  SetOutPath "$INSTDIR"
  File "${APP}\TouchLink.exe"
  File "${APP}\TouchLink.exe.config"
  File "${SRC}\README.md"
  File "${SRC}\THIRD-PARTY-NOTICES.txt"
  SetOutPath "$INSTDIR\wwwroot"
  File /r "${APP}\wwwroot\*"
  SetOutPath "$INSTDIR"
  CreateShortcut "$SMPROGRAMS\TouchLink.lnk" "$INSTDIR\TouchLink.exe"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "${REGU}" "DisplayName" "TouchLink"
  WriteRegStr HKLM "${REGU}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${REGU}" "DisplayIcon" "$INSTDIR\TouchLink.exe"
  WriteRegStr HKLM "${REGU}" "Publisher" "TouchLink"
  WriteRegStr HKLM "${REGU}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${REGU}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKLM "${REGU}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${REGU}" "NoModify" 1
  WriteRegDWORD HKLM "${REGU}" "NoRepair" 1
  nsExec::Exec 'netsh advfirewall firewall delete rule name="TouchLink"'
  nsExec::Exec 'netsh advfirewall firewall add rule name="TouchLink" dir=in action=allow protocol=TCP localport=47800,47801 remoteip=localsubnet profile=any program="$INSTDIR\TouchLink.exe"'
  Pop $0
  ${If} $0 != 0
    DetailPrint "Windows Firewall rule could not be added; Windows will ask the first time TouchLink runs."
  ${EndIf}
SectionEnd
Section "Desktop shortcut" S2
  CreateShortcut "$DESKTOP\TouchLink.lnk" "$INSTDIR\TouchLink.exe"
SectionEnd
!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${S1} "The app, its iPhone interface and a local-network firewall rule."
  !insertmacro MUI_DESCRIPTION_TEXT ${S2} "Adds TouchLink to your desktop."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Function un.onInit
  SetRegView 64
  SetShellVarContext all
FunctionEnd
Section "un.TouchLink" U1
  SectionIn RO
  ExecWait '"$INSTDIR\TouchLink.exe" --quit'
  nsExec::Exec 'netsh advfirewall firewall delete rule name="TouchLink"'
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "TouchLink"
  Delete "$SMPROGRAMS\TouchLink.lnk"
  Delete "$DESKTOP\TouchLink.lnk"
  RMDir /r "$INSTDIR\wwwroot"
  Delete "$INSTDIR\TouchLink.exe"
  Delete "$INSTDIR\TouchLink.exe.config"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\THIRD-PARTY-NOTICES.txt"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKLM "${REGU}"
SectionEnd
Section /o "un.Paired phones, layouts and settings" U2
  SetShellVarContext current
  RMDir /r "$APPDATA\TouchLink"
  RMDir /r "$LOCALAPPDATA\TouchLink"
SectionEnd
