; ============================================================
;  OpenSSH-GUI — NSIS Installer Script
;  Build from the repository root:
;  makensis -INPUTCHARSET UTF8 -NOCD -DSOURCE_EXE=path/to/app.exe installer/OpenSSH-GUI.nsi
; ============================================================


!define APP_NAME    "OpenSSH GUI"
!define APP_VERSION "3.10.0" ; x-release-please-version
!define PUBLISHER   "frequency403"
!define EXE_NAME    "OpenSSH-GUI.exe"
!define INSTALL_DIR "$PROGRAMFILES64\OpenSSH-GUI"
!define REG_KEY     "Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenSSH-GUI"

; ── Output ────────────────────────────────────────────────
Name             "${APP_NAME} ${APP_VERSION}"
OutFile          "OpenSSH-GUI-Setup.exe"
InstallDir       "${INSTALL_DIR}"
InstallDirRegKey HKLM "${REG_KEY}" "InstallLocation"
RequestExecutionLevel admin
ManifestDPIAware true
SetCompressor /SOLID lzma

; ── File metadata ─────────────────────────────────────────
VIProductVersion "${APP_VERSION}.0"
VIFileVersion    "${APP_VERSION}.0"
VIAddVersionKey  "ProductName"     "OpenSSH-GUI"
VIAddVersionKey  "ProductVersion"  "${APP_VERSION}"
VIAddVersionKey  "FileVersion"     "${APP_VERSION}"
VIAddVersionKey  "FileDescription" "OpenSSH GUI Setup"
VIAddVersionKey  "CompanyName"     "${PUBLISHER}"
VIAddVersionKey  "LegalCopyright"  "Copyright (c) Oliver Schantz and contributors"

; ── Icons ─────────────────────────────────────────────────
Icon    "images/openssh-gui.ico"

; ── MUI2 ──────────────────────────────────────────────────
!include "MUI2.nsh"
!include "LogicLib.nsh"

!define MUI_ABORTWARNING
!define MUI_ICON   "images/openssh-gui.ico"
!define MUI_UNICON "images/openssh-gui.ico"

; Explorer starts the application without the administrator rights of the setup.
!define MUI_FINISHPAGE_RUN            "$WINDIR\explorer.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "$\"$INSTDIR\${EXE_NAME}$\""

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "German"

LangString APP_IS_RUNNING ${LANG_ENGLISH} "${APP_NAME} is running. Close it and try again."
LangString APP_IS_RUNNING ${LANG_GERMAN}  "${APP_NAME} wird ausgeführt. Beenden Sie das Programm und versuchen Sie es erneut."

; A running application cannot be replaced or deleted. A silent setup stops with exit code 2 in this case.
!macro STOP_WHILE_APP_IS_RUNNING
  ${Do}
    ${IfNot} ${FileExists} "$INSTDIR\${EXE_NAME}"
      ${ExitDo}
    ${EndIf}
    ClearErrors
    FileOpen $0 "$INSTDIR\${EXE_NAME}" a
    ${IfNot} ${Errors}
      FileClose $0
      ${ExitDo}
    ${EndIf}
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(APP_IS_RUNNING)" /SD IDCANCEL IDRETRY +2
    Abort
  ${Loop}
!macroend

; ── Install ───────────────────────────────────────────────
Section "Install" SEC_MAIN
  !insertmacro STOP_WHILE_APP_IS_RUNNING
  SetOutPath "$INSTDIR"

  ; Artifact rename: build-time name → final EXE name
  File "/oname=${EXE_NAME}" "${SOURCE_EXE}"

  ; Version 3.4.1 and earlier created the shortcuts only for the user who ran the setup.
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\Uninstall.lnk"
  RMDir  "$SMPROGRAMS\${APP_NAME}"

  ; Start Menu of all users
  SetShellVarContext all
  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortcut  "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" \
    "$INSTDIR\${EXE_NAME}" "" "$INSTDIR\${EXE_NAME}" 0
  CreateShortcut  "$SMPROGRAMS\${APP_NAME}\Uninstall.lnk" \
    "$INSTDIR\uninstall.exe"

  WriteUninstaller "$INSTDIR\uninstall.exe"

  ; Add/Remove Programs
  WriteRegStr   HKLM "${REG_KEY}" "DisplayName"          "${APP_NAME}"
  WriteRegStr   HKLM "${REG_KEY}" "DisplayVersion"       "${APP_VERSION}"
  WriteRegStr   HKLM "${REG_KEY}" "Publisher"            "${PUBLISHER}"
  WriteRegStr   HKLM "${REG_KEY}" "DisplayIcon"          "$INSTDIR\${EXE_NAME}"
  WriteRegStr   HKLM "${REG_KEY}" "URLInfoAbout"         "https://frequency403.github.io/OpenSSH-GUI/"
  WriteRegStr   HKLM "${REG_KEY}" "HelpLink"             "https://github.com/frequency403/OpenSSH-GUI/discussions"
  WriteRegStr   HKLM "${REG_KEY}" "URLUpdateInfo"        "https://github.com/frequency403/OpenSSH-GUI/releases/latest"
  WriteRegStr   HKLM "${REG_KEY}" "InstallLocation"      "$INSTDIR"
  WriteRegStr   HKLM "${REG_KEY}" "UninstallString"      '"$INSTDIR\uninstall.exe"'
  WriteRegStr   HKLM "${REG_KEY}" "QuietUninstallString" '"$INSTDIR\uninstall.exe" /S'
  WriteRegDWORD HKLM "${REG_KEY}" "NoModify"             1
  WriteRegDWORD HKLM "${REG_KEY}" "NoRepair"             1
SectionEnd

; ── Uninstall ─────────────────────────────────────────────
Section "Uninstall"
  !insertmacro STOP_WHILE_APP_IS_RUNNING
  SetShellVarContext all

  Delete "$INSTDIR\${EXE_NAME}"
  Delete "$INSTDIR\uninstall.exe"
  RMDir  "$INSTDIR"

  Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\Uninstall.lnk"
  RMDir  "$SMPROGRAMS\${APP_NAME}"

  DeleteRegKey HKLM "${REG_KEY}"
SectionEnd
