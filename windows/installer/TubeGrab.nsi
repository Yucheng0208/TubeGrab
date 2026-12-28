; TubeGrab Windows 安裝程式（由 windows/scripts/package.ps1 呼叫）
; 只安裝到目前使用者的資料夾，不需要系統管理員權限
Unicode true
!include "MUI2.nsh"
!include "FileFunc.nsh"

!define APP "TubeGrab"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP}"

Name "${APP} ${VERSION}"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\${APP}"
InstallDirRegKey HKCU "Software\${APP}" "InstallDir"
RequestExecutionLevel user
SetCompressor /SOLID lzma
ManifestDPIAware true
BrandingText "${APP} ${VERSION}"

VIProductVersion "${VERSION4}"
VIAddVersionKey /LANG=1033 "ProductName" "${APP}"
VIAddVersionKey /LANG=1033 "FileDescription" "${APP} Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright (c) 2026 Yu-Cheng Chang. MIT License."

!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"
!define MUI_FINISHPAGE_RUN "$INSTDIR\TubeGrab.exe"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${SOURCE}\LICENSE.txt"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; 依系統語言自動選擇；找不到時用第一個（英文）
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "TradChinese"
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "Japanese"
!insertmacro MUI_LANGUAGE "Korean"

LangString RUNNING ${LANG_ENGLISH} "TubeGrab is running. Close it, then click Retry."
LangString RUNNING ${LANG_TRADCHINESE} "TubeGrab 正在執行。請先關閉，再按「重試」。"
LangString RUNNING ${LANG_SIMPCHINESE} "TubeGrab 正在运行。请先关闭，再点“重试”。"
LangString RUNNING ${LANG_JAPANESE} "TubeGrab が実行中です。終了してから「再試行」を押してください。"
LangString RUNNING ${LANG_KOREAN} "TubeGrab이 실행 중입니다. 종료한 뒤 '다시 시도'를 누르세요."
LangString NEEDX64 ${LANG_ENGLISH} "TubeGrab needs 64-bit Windows 10 or later."
LangString NEEDX64 ${LANG_TRADCHINESE} "TubeGrab 需要 64 位元的 Windows 10 以上版本。"
LangString NEEDX64 ${LANG_SIMPCHINESE} "TubeGrab 需要 64 位的 Windows 10 以上版本。"
LangString NEEDX64 ${LANG_JAPANESE} "TubeGrab には 64 ビット版の Windows 10 以降が必要です。"
LangString NEEDX64 ${LANG_KOREAN} "TubeGrab은 64비트 Windows 10 이상이 필요합니다."

; 程式還開著時 exe 不能覆寫，請使用者先關閉
!macro WaitForClose
  retry_close:
  IfFileExists "$INSTDIR\TubeGrab.exe" 0 closed
  ClearErrors
  FileOpen $0 "$INSTDIR\TubeGrab.exe" a
  IfErrors 0 opened
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(RUNNING)" /SD IDCANCEL IDRETRY retry_close
    SetErrorLevel 2
    Quit
  opened:
  FileClose $0
  closed:
!macroend

Function .onInit
  ; 程式資料夾在 64 位元系統才有 Sysnative 對應
  IfFileExists "$WINDIR\Sysnative\cmd.exe" ok
    MessageBox MB_OK|MB_ICONSTOP "$(NEEDX64)" /SD IDOK
    Abort
  ok:
FunctionEnd

Section
  !insertmacro WaitForClose
  ; 只清掉舊版程式自己的資料夾，使用者另外放的檔案不動
  RMDir /r "$INSTDIR\libvlc"
  SetOutPath "$INSTDIR"
  File /r "${SOURCE}\*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\TubeGrab.exe"
  WriteRegStr HKCU "Software\${APP}" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${UNKEY}" "DisplayName" "${APP}"
  WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNKEY}" "Publisher" "Yu-Cheng Chang"
  WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\TubeGrab.exe"
  WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNKEY}" "EstimatedSize" "$0"
SectionEnd

; 移除程式；設定與下載的檔案會保留
Section "Uninstall"
  !insertmacro WaitForClose
  !include "${FILELIST}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\${APP}.lnk"
  DeleteRegKey HKCU "${UNKEY}"
  DeleteRegKey HKCU "Software\${APP}"
SectionEnd
