; Ayo Jama'ah! NSIS installer.
;
; The payload itself is generated explicitly from the reviewed x64/x86 receipts.
; This script ports the Inno Setup lifecycle guards to NSIS: current-user install,
; running-product/process checks, lock-screen recovery journal checks, reparse and
; file-lock checks, a held safety mutex, explicit force-close confirmation, no
; silent install/uninstall, stale-file cleanup and an opt-in start-fresh page.
;
; Compile through installer/build_installer_nsis.py so the receipts are re-hashed
; immediately before makensis and the csproj version is injected. Direct makensis
; use is possible but skips that preflight and must pass -DAPP_VERSION=x.y.z.

Unicode true

!define APP_NAME "Ayo Jama'ah!"
!define APP_EXE "AyoJamaah.exe"

; The version has exactly one source: <Version> in
; src/PrayerAutomation.UI/PrayerAutomation.UI.csproj. installer/build_installer_nsis.py
; reads it and injects -DAPP_VERSION/-DAPP_VERSION_QUAD here. A bare makensis run
; without those defines fails loudly instead of shipping a stale version.
!ifndef APP_VERSION
  !error "APP_VERSION belum didefinisikan. Kompilasi lewat installer/build_installer_nsis.py."
!endif
!ifndef APP_VERSION_QUAD
  !define APP_VERSION_QUAD "${APP_VERSION}.0"
!endif

!define APP_PUBLISHER "Ayo Jama'ah!"
!define APP_UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\{8B76B6D5-1B3C-4E13-9A39-000000000001}_is1"
!define APP_MUTEX "Global\PrayerAutomation.Desktop.SingleInstance"
!define APP_INSTALL_DIR "$LOCALAPPDATA\Programs\PrayerAutomation"
!define APP_MANIFEST "$LOCALAPPDATA\PrayerAutomation\install-manifest.txt"

!ifndef PAYLOAD_X64
  !define PAYLOAD_X64 "../../dist/portable-x64"
!endif
!ifndef PAYLOAD_X86
  !define PAYLOAD_X86 "../../dist/portable-x86"
!endif
!ifndef OUTFILE
  !define OUTFILE "../../dist/installer/AyoJamaah.Setup-${APP_VERSION}-nsis.exe"
!endif

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "Sections.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"
!include "nsDialogs.nsh"
!include "VersionCompare.nsh"
!include "AyoJamaahLanguageChoices.nsh"

; Read-only multiline text that wraps word-wise and only shows a vertical scrollbar.
!define __NSD_MLWrap_CLASS EDIT
!define __NSD_MLWrap_STYLE ${DEFAULT_STYLES}|${WS_TABSTOP}|${ES_AUTOVSCROLL}|${ES_MULTILINE}|${WS_VSCROLL}
!define __NSD_MLWrap_EXSTYLE ${WS_EX_WINDOWEDGE}|${WS_EX_CLIENTEDGE}
!insertmacro __NSD_DefineControl MLWrap
!include "WinMessages.nsh"
!insertmacro GetParameters
!insertmacro GetParent

Name "${APP_NAME}"
OutFile "${OUTFILE}"
InstallDir "${APP_INSTALL_DIR}"
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 128
SetDatablockOptimize on
CRCCheck on
XPStyle on
AutoCloseWindow false
AllowSkipFiles off
SetOverwrite on
ShowInstDetails show
ShowUninstDetails show
BrandingText "${APP_NAME} ${APP_VERSION}"
FileErrorText "Berkas tidak dapat ditulis: $0.$\r$\nTutup aplikasi secara normal lalu coba lagi. Jangan gunakan End task."

VIProductVersion "${APP_VERSION_QUAD}"
VIAddVersionKey /LANG=1033 "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=1033 "FileVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=1033 "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=1033 "FileDescription" "Pemasang ${APP_NAME} ${APP_VERSION}"

!define MUI_ABORTWARNING
!define MUI_UNABORTWARNING
!define MUI_ICON "${PAYLOAD_X64}/AyoJamaah.ico"
!define MUI_UNICON "${PAYLOAD_X64}/AyoJamaah.ico"
; Branded side banner for the welcome/finish pages (cropped from the
; "sedang sholat" artwork, without text, plus the app logo).
!define MUI_WELCOMEFINISHPAGE_BITMAP "wizard-banner.bmp"
!define MUI_WELCOMEPAGE_TITLE_3LINES
!define MUI_FINISHPAGE_NOAUTOCLOSE
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"

; Standard MUI language dialog, shown before any prompt. The installer is
; Unicode, so all contributed NSIS languages are offered regardless of the
; system ANSI codepage. $LANGUAGE is set to Indonesian first; LangDLL preselects it.
!define MUI_LANGDLL_ALWAYSSHOW
!define MUI_LANGDLL_ALLLANGUAGES
!define MUI_LANGDLL_WINDOWTITLE "Pilih bahasa / Choose language"
!define MUI_LANGDLL_INFO "Pilih bahasa untuk pemasang dan aplikasi. / Choose the language for the installer and app."

!insertmacro MUI_PAGE_WELCOME
Page custom InfoPageCreate InfoPageLeave
Page custom StartFreshPageCreate StartFreshPageLeave
Page custom InitialSetupPageCreate InitialSetupPageLeave
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
UninstPage custom un.UninstallDataPageCreate un.UninstallDataPageLeave
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "Indonesian"
!insertmacro MUI_LANGUAGE "English"
!include "AyoJamaahExtraLanguages.nsh"

; --- Installer strings (Indonesian + English + contributed languages) --------
LangString STR_INFO_HEADER_TITLE ${LANG_INDONESIAN} "Pemasangan untuk akun Windows Anda"
LangString STR_INFO_HEADER_SUB ${LANG_INDONESIAN} "Pilih apakah pintasan desktop perlu dibuat"
LangString STR_INFO_HEADER_TITLE ${LANG_ENGLISH} "Install for your Windows account"
LangString STR_INFO_HEADER_SUB ${LANG_ENGLISH} "Choose whether to create a desktop shortcut"
LangString STR_INFO_BODY ${LANG_INDONESIAN} "${APP_NAME} ${APP_VERSION} dipasang untuk akun Windows Anda.$\r$\n$\r$\nJika aplikasi masih berjalan, pilih Keluar dari menu ikon di dekat jam Windows. Tombol X hanya menyembunyikan jendela. Jika pemulihan layar kunci masih berjalan, tunggu sampai selesai atau batalkan pemasangan.$\r$\n$\r$\nAplikasi akan dibuka saat Anda menekan Selesai. Hapus centang pada halaman terakhir jika ingin membukanya nanti."
LangString STR_INFO_BODY ${LANG_ENGLISH} "${APP_NAME} ${APP_VERSION} will be installed for your Windows account.$\r$\n$\r$\nIf the app is still running, choose Exit from its notification-area icon menu. The X button only hides the window. If a lock screen restore is still running, wait for it to finish or cancel setup.$\r$\n$\r$\nThe app opens when you click Finish. Clear the checkbox on the last page to open it later."
LangString STR_INFO_DESKTOP ${LANG_INDONESIAN} "Buat pintasan di desktop"
LangString STR_INFO_DESKTOP ${LANG_ENGLISH} "Create a desktop shortcut"

LangString STR_FRESH_HEADER_TITLE ${LANG_INDONESIAN} "Pengaturan lama ditemukan"
LangString STR_FRESH_HEADER_SUB ${LANG_INDONESIAN} "Lanjutkan dengan pengaturan lama atau mulai dari awal"
LangString STR_FRESH_HEADER_TITLE ${LANG_ENGLISH} "Existing settings found"
LangString STR_FRESH_HEADER_SUB ${LANG_ENGLISH} "Keep existing settings or start fresh"
LangString STR_FRESH_BODY ${LANG_INDONESIAN} "Pengaturan lama tetap dipakai jika kotak di bawah dibiarkan kosong.$\r$\n$\r$\nJika Anda memilih Mulai dari awal, folder pengaturan lama beserta cadangannya dihapus permanen. Entri untuk menjalankan aplikasi saat masuk Windows juga dihapus. Saat dibuka lagi, aplikasi memakai pengaturan awal.$\r$\n$\r$\nPemasangan tidak bisa dilanjutkan selama pemulihan layar kunci masih tertunda."
LangString STR_FRESH_BODY ${LANG_ENGLISH} "Existing settings are kept when the checkbox below is left empty.$\r$\n$\r$\nIf you choose Start fresh, the old settings folder and its backup are permanently deleted. The entry that starts the app at Windows sign-in is removed too. On next launch the app uses default settings.$\r$\n$\r$\nInstallation cannot continue while a lock screen restore is pending."
LangString STR_FRESH_CHECK ${LANG_INDONESIAN} "Mulai dari awal (hapus pengaturan lama secara permanen)"
LangString STR_FRESH_CHECK ${LANG_ENGLISH} "Start fresh (permanently delete old settings)"

LangString STR_INIT_HEADER_TITLE ${LANG_INDONESIAN} "Penyiapan awal"
LangString STR_INIT_HEADER_SUB ${LANG_INDONESIAN} "Pilih apakah aplikasi boleh mengganti gambar layar kunci"
LangString STR_INIT_HEADER_TITLE ${LANG_ENGLISH} "Initial setup"
LangString STR_INIT_HEADER_SUB ${LANG_ENGLISH} "Choose whether the app may replace the lock screen image"
LangString STR_INIT_LABEL ${LANG_INDONESIAN} "Jika Anda mengizinkan, aplikasi dapat menampilkan gambar sementara saat waktu sholat. Windows mungkin meminta izin administrator saat aplikasi pertama dibuka."
LangString STR_INIT_LABEL ${LANG_ENGLISH} "If allowed, the app can show a temporary image at prayer times. Windows may ask for administrator permission on first launch."
LangString STR_INIT_CHECK ${LANG_INDONESIAN} "Izinkan ${APP_NAME} mengganti sementara gambar layar kunci"
LangString STR_INIT_CHECK ${LANG_ENGLISH} "Allow ${APP_NAME} to temporarily replace the lock screen image"
LangString STR_INIT_HINT ${LANG_INDONESIAN} "Anda juga bisa memberi izin nanti dari Pengaturan aplikasi."
LangString STR_INIT_HINT ${LANG_ENGLISH} "You can also grant permission later in the app's Settings."

LangString STR_UDATA_HEADER_TITLE ${LANG_INDONESIAN} "Pengaturan dan data"
LangString STR_UDATA_HEADER_SUB ${LANG_INDONESIAN} "Pilih apakah data aplikasi perlu disimpan"
LangString STR_UDATA_HEADER_TITLE ${LANG_ENGLISH} "Settings and data"
LangString STR_UDATA_HEADER_SUB ${LANG_ENGLISH} "Choose whether to keep app data"
LangString STR_UDATA_BODY ${LANG_INDONESIAN} "Simpan data jika Anda ingin memakai pengaturan yang sama saat memasang aplikasi lagi.$\r$\n$\r$\nPilihan Hapus pengaturan dan data akan menghapus pengaturan, log, unduhan pembaruan, serta data lokasi tambahan milik akun ini secara permanen.$\r$\n$\r$\nPenghapusan aplikasi hanya bisa dilanjutkan setelah pemulihan layar kunci selesai."
LangString STR_UDATA_BODY ${LANG_ENGLISH} "Keep data if you want to reuse the same settings when installing the app again.$\r$\n$\r$\nDelete settings and data permanently removes settings, logs, update downloads, and additional location data for this account.$\r$\n$\r$\nUninstalling can continue only after the lock screen restore has finished."
LangString STR_UDATA_KEEP ${LANG_INDONESIAN} "Simpan pengaturan dan data saya (disarankan)"
LangString STR_UDATA_KEEP ${LANG_ENGLISH} "Keep my settings and data (recommended)"
LangString STR_UDATA_DELETE ${LANG_INDONESIAN} "Hapus pengaturan dan data ${APP_NAME}"
LangString STR_UDATA_DELETE ${LANG_ENGLISH} "Delete ${APP_NAME} settings and data"

LangString STR_MSG_X64_ONLY ${LANG_INDONESIAN} "Paket ini hanya untuk Windows 64-bit. Unduh paket universal atau versi 32-bit."
LangString STR_MSG_X64_ONLY ${LANG_ENGLISH} "This package is for 64-bit Windows only. Download the universal package or the 32-bit version."
LangString STR_MSG_INSTALLED_SAME ${LANG_INDONESIAN} "Versi ${APP_VERSION} sudah terpasang. Melanjutkan akan menimpa pemasangan yang ada.$\r$\nTetap lanjutkan?"
LangString STR_MSG_INSTALLED_SAME ${LANG_ENGLISH} "Version ${APP_VERSION} is already installed. Continuing will overwrite the existing installation.$\r$\nContinue anyway?"
LangString STR_MSG_INSTALLED_NEWER ${LANG_INDONESIAN} "Versi $InstalledVersion lebih baru daripada pemasang ini (${APP_VERSION}). Melanjutkan akan menurunkan versi.$\r$\nTetap lanjutkan?"
LangString STR_MSG_INSTALLED_NEWER ${LANG_ENGLISH} "Version $InstalledVersion is newer than this installer (${APP_VERSION}). Continuing will downgrade it.$\r$\nContinue anyway?"
LangString STR_MSG_UNINSTALLER_FAIL ${LANG_INDONESIAN} "Program penghapus tidak bisa dibuat di $INSTDIR. Pemasangan dibatalkan."
LangString STR_MSG_UNINSTALLER_FAIL ${LANG_ENGLISH} "The uninstaller could not be created in $INSTDIR. Installation cancelled."
LangString STR_MSG_OLD_LINK ${LANG_INDONESIAN} "Folder pengaturan mengarah ke lokasi lain. Aplikasi melewati pilihan Mulai dari awal agar data di lokasi tersebut tidak terhapus."
LangString STR_MSG_OLD_LINK ${LANG_ENGLISH} "The settings folder points elsewhere. The app skipped Start fresh so data at that location is not deleted."
LangString STR_MSG_LOCK_PENDING ${LANG_INDONESIAN} "Lock screen masih menampilkan gambar sholat.$\r$\n$\r$\nBuka Ayo Jama'ah! lalu ke Pengaturan tambahan, klik Kembalikan gambar semula, tunggu sampai selesai, dan coba lagi. Kalau gambar masih belum pulih, buka Perbaiki mode layar kunci."
LangString STR_MSG_LOCK_PENDING ${LANG_ENGLISH} "The lock screen still shows the prayer image.$\r$\n$\r$\nOpen Ayo Jama'ah!, go to Additional settings, click Restore original image, wait for it to finish, then try again. If the image is still not restored, open Fix lock screen mode."
LangString STR_MSG_APP_RUNNING ${LANG_INDONESIAN} "Ayo Jama'ah! masih terbuka; pembaruan otomatis dibatalkan. Tutup aplikasi lewat ikon tray, lalu jalankan pemasang lagi."
LangString STR_MSG_APP_RUNNING ${LANG_ENGLISH} "Ayo Jama'ah! is still running; the automatic update was cancelled. Close the app from its tray icon, then run the installer again."
LangString STR_MSG_ADMIN_WARN ${LANG_INDONESIAN} "Pemasang ini sedang berjalan dengan hak Administrator.$\r$\n$\r$\nPemasangan tetap dilakukan untuk pengguna saat ini, tetapi berkas di folder pengguna bisa menjadi milik Administrator dan menyulitkan pembaruan berikutnya.$\r$\n$\r$\nSebaiknya jalankan pemasang seperti biasa, tanpa 'Run as administrator'.$\r$\n$\r$\nTetap lanjutkan?"
LangString STR_MSG_ADMIN_WARN ${LANG_ENGLISH} "This installer is running as Administrator.$\r$\n$\r$\nSetup still installs for the current user, but files in the user folder may become owned by Administrator and make future updates harder.$\r$\n$\r$\nPrefer running the installer normally, without 'Run as administrator'.$\r$\n$\r$\nContinue anyway?"
LangString STR_SECTION_APP ${LANG_INDONESIAN} "Aplikasi"
LangString STR_SECTION_APP ${LANG_ENGLISH} "Application"
LangString STR_SECTION_FINAL ${LANG_INDONESIAN} "Finalisasi"
LangString STR_SECTION_FINAL ${LANG_ENGLISH} "Finalizing"
LangString STR_DETAIL_STARTFRESH_DONE ${LANG_INDONESIAN} "Pengaturan lama dihapus. Catatan pemulihan layar kunci tetap disimpan."
LangString STR_DETAIL_STARTFRESH_DONE ${LANG_ENGLISH} "Old settings deleted. Lock screen restore notes were kept."
LangString STR_DETAIL_CONSENT_SAVE_FAIL ${LANG_INDONESIAN} "Izin gambar layar kunci belum tersimpan. Anda bisa memberikannya dari Pengaturan aplikasi."
LangString STR_DETAIL_CONSENT_SAVE_FAIL ${LANG_ENGLISH} "The lock screen image permission was not saved yet. You can grant it in the app's Settings."
LangString STR_DETAIL_INNO_CLEAN ${LANG_INDONESIAN} "Instalasi Inno lama terdeteksi; membersihkan payload lama."
LangString STR_DETAIL_INNO_CLEAN ${LANG_ENGLISH} "Legacy Inno installation detected; cleaning the old payload."
LangString STR_DETAIL_STALE_KEEP ${LANG_INDONESIAN} "Pertahankan (akan ditimpa payload): $1"
LangString STR_DETAIL_STALE_KEEP ${LANG_ENGLISH} "Keep (will be overwritten by payload): $1"
LangString STR_DETAIL_STALE_REMOVE ${LANG_INDONESIAN} "Berkas usang dihapus: $1"
LangString STR_DETAIL_STALE_REMOVE ${LANG_ENGLISH} "Stale file removed: $1"

Var SafetyMutex
Var SafetyUninstall
Var SafetyProblem
Var SafetyDetails
Var SafetyPath
Var SafetyPath2
Var SafetyPayload
Var SafetyRecoveryExists
Var SafetyCandidate
Var InspectPid
Var InspectProblem
Var InspectImage
Var InspectSession
Var InspectSameSession
Var InspectExited
Var StartFreshCheck
Var StartFreshSelected
Var DesktopShortcutCheck
Var DesktopShortcutSelected
Var InstallerLanguage
Var InitialLockScreenConsentCheck
Var InitialLockScreenConsentSelected
Var UninstallKeepDataRadio
Var UninstallDeleteDataRadio
Var UninstallDeleteData
Var UpdateMode
Var UpdateWait
Var InstalledVersion
Var VersionResult
Var IsElevated

Section "$(STR_SECTION_APP)" SEC_INSTALL_MAIN
  SectionIn RO

  InitPluginsDir
  File /oname=$PLUGINSDIR\ayojamaah-payload-x64.txt "AyoJamaahPayloadFiles-x64.txt"
  File /oname=$PLUGINSDIR\ayojamaah-payload-x86.txt "AyoJamaahPayloadFiles-x86.txt"

  StrCpy $SafetyUninstall 0
  Call RequireSafeBoundary
  ${If} $SafetyProblem != ""
    MessageBox MB_ICONSTOP "$SafetyProblem"
    SetErrorLevel 4
    Quit
  ${EndIf}

  ; An NSIS manifest allows stale files from a previous build to be removed
  ; without deleting unrelated files the user placed in the install folder.
  ; A previous Inno install has no NSIS manifest; clear its payload after the
  ; same boundary check, which is equivalent to running the old uninstaller.
  IfFileExists "${APP_MANIFEST}" 0 no_nsis_manifest
    Call RemoveStalePayload
    ${If} $SafetyProblem != ""
      MessageBox MB_ICONSTOP "$SafetyProblem"
      SetErrorLevel 4
      Quit
    ${EndIf}
    Goto manifest_handled
  no_nsis_manifest:
    IfFileExists "$INSTDIR\unins*.exe" 0 manifest_handled
      DetailPrint "$(STR_DETAIL_INNO_CLEAN)"
      RMDir /r "$INSTDIR"
  manifest_handled:

  CreateDirectory "$INSTDIR"
SectionEnd

; Payload sections are generated from the reviewed receipts. They are included
; here so they run after the preflight/cleanup section and before finalization.
; The section identifiers are still defined before .onInit references them.
; A single-architecture build includes only that payload, so the installer does
; not ship a second copy the user will never install.
!ifdef SINGLE_ARCH_X64
  !include "AyoJamaahPayload-x64.nsh"
!else
  !ifdef SINGLE_ARCH_X86
    !include "AyoJamaahPayload-x86.nsh"
  !else
    !include "AyoJamaahPayload-dual.nsh"
  !endif
!endif

Section "$(STR_SECTION_FINAL)" SEC_INSTALL_FINAL
  SectionIn RO
  SetOutPath "$INSTDIR"

  WriteUninstaller "$INSTDIR\Uninstall.exe"
  IfFileExists "$INSTDIR\Uninstall.exe" 0 uninstaller_failed
    Goto uninstaller_ok
  uninstaller_failed:
    MessageBox MB_ICONSTOP "$(STR_MSG_UNINSTALLER_FAIL)"
    SetErrorLevel 5
    Quit
  uninstaller_ok:

  Call WriteInstallManifest

  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortCut "$SMPROGRAMS\${APP_NAME}\AyoJamaah.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL "" "Jalankan ${APP_NAME}"
  ${If} $DesktopShortcutSelected != 0
    CreateShortCut "$DESKTOP\AyoJamaah.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0 SW_SHOWNORMAL "" "Jalankan ${APP_NAME}"
  ${EndIf}

  ; Remove values left by the legacy Inno entry for the same AppId before
  ; writing the NSIS entry. A stale QuietUninstallString would point at the
  ; Inno uninstaller that no longer exists.
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "QuietUninstallString"
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "InstallSource"
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "EstimatedSize"
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "Inno Setup: App Path"
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "Inno Setup: Icon Group"
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "Inno Setup: Language"
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "Inno Setup: Setup Version"
  DeleteRegValue HKCU "${APP_UNINSTALL_KEY}" "Inno Setup: User"

  WriteRegStr HKCU "${APP_UNINSTALL_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKCU "${APP_UNINSTALL_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${APP_UNINSTALL_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "${APP_UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE},0"
  WriteRegStr HKCU "${APP_UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${APP_UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe" _?=$INSTDIR'
  WriteRegDWORD HKCU "${APP_UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${APP_UNINSTALL_KEY}" "NoRepair" 1
  WriteRegStr HKCU "Software\AyoJamaah" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\AyoJamaah" "InstallerLanguage" "$InstallerLanguage"
  ; The app uses this compile-time list to sync InstallerLanguage only to languages
  ; this installer's uninstaller can actually display.
  WriteRegStr HKCU "Software\AyoJamaah" "InstallerLanguages" "${AYOJAMAAH_INSTALLER_LANGUAGES}"

  ${If} $StartFreshSelected != 0
    Call ApplyStartFresh
  ${EndIf}

  ${If} $UpdateMode == 0
    ${IfNot} ${FileExists} "$APPDATA\PrayerAutomation\config.json"
      WriteRegStr HKCU "Software\AyoJamaah" "InitialLanguage" "$InstallerLanguage"
      WriteRegStr HKCU "Software\AyoJamaah" "InitialLanguageExe" "$INSTDIR\${APP_EXE}"
      ${If} $InitialLockScreenConsentSelected == 1
        ClearErrors
        WriteRegStr HKCU "Software\AyoJamaah" "InitialLockScreenConsent" "$INSTDIR\${APP_EXE}"
        ${If} ${Errors}
          DetailPrint "$(STR_DETAIL_CONSENT_SAVE_FAIL)"
        ${EndIf}
      ${Else}
        DeleteRegValue HKCU "Software\AyoJamaah" "InitialLockScreenConsent"
      ${EndIf}
    ${EndIf}
  ${EndIf}

  Call ReleaseSafetyMutex

  ; Automatic updates run without pages, so the installer starts the new build
  ; itself. A manual install keeps the finish-page "run" choice.
  ${If} $UpdateMode != 0
    IfFileExists "$INSTDIR\${APP_EXE}" 0 update_launch_skip
      Exec '"$INSTDIR\${APP_EXE}"'
    update_launch_skip:
  ${EndIf}
SectionEnd

Section "Uninstall"
  ; The generated list covers both architectures; deleting a missing path is a
  ; no-op. Only payload paths and empty payload folders are removed.
  !insertmacro NSIS_DELETE_PAYLOAD

  Delete "$INSTDIR\Uninstall.exe"
  Delete "${APP_MANIFEST}"
  Delete "$SMPROGRAMS\${APP_NAME}\AyoJamaah.lnk"
  RMDir "$SMPROGRAMS\${APP_NAME}"
  Delete "$DESKTOP\AyoJamaah.lnk"
  ; Remove the startup entry only when it still belongs to this installation.
  ; A portable copy may have taken it over; that entry is not ours to delete.
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "PrayerAutomation"
  ${If} $0 != ""
    System::Call 'shlwapi::StrStrIW(w r0, w "$INSTDIR\${APP_EXE}") p .r1'
    ${If} $1 != 0
      DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "PrayerAutomation"
    ${EndIf}
  ${EndIf}
  DeleteRegKey HKCU "${APP_UNINSTALL_KEY}"
  DeleteRegKey HKCU "Software\AyoJamaah"

  ; NS-04: user data is deleted only when the page's second option was chosen.
  ; un.onInit already refused to run while a lock-screen restore journal is
  ; pending, so the recovery journal cannot be lost here; all folders are
  ; per-user and hold only this application's data. The offline accuracy pack
  ; lives under the product folder (AyoJamaah), separate from settings.
  ${If} $UninstallDeleteData == 1
    RMDir /r "$APPDATA\PrayerAutomation"
    RMDir /r "$LOCALAPPDATA\PrayerAutomation"
    RMDir /r "$LOCALAPPDATA\AyoJamaah"
  ${EndIf}

  RMDir "$INSTDIR"

  Call un.ReleaseSafetyMutex
SectionEnd

; ---------------------------------------------------------------------------
; Installer entry points and pages
; ---------------------------------------------------------------------------

Function .onInit
  StrCpy $InstallerLanguage "id"
  StrCpy $LANGUAGE ${LANG_INDONESIAN}
  StrCpy $StartFreshSelected 0
  StrCpy $DesktopShortcutSelected 0
  StrCpy $InitialLockScreenConsentSelected 0
  StrCpy $UpdateMode 0

  ; The application launches this installer with /UPDATEMODE after it exits.
  ; That switch allows a silent, page-less update; ordinary silent installs are
  ; still refused because they would skip the safety review. The installed
  ; version confirmation below is for manual installs only: /UPDATEMODE runs
  ; silently and must never wait on a modal dialog.
  ;
  ; NS-02: match the switch as a whole, space-delimited argument. A bare
  ; StrStrIW search would also accept a path or a longer switch that merely
  ; contains "/UPDATEMODE", silently turning a manual run into the app's
  ; page-less update mode. The padding makes the first and last argument match
  ; without a special case. FileFunc's ${GetOptions} is not used because it
  ; cannot distinguish a valueless switch from a missing one.
  ${GetParameters} $0
  StrCpy $1 " $0 "
  System::Call 'shlwapi::StrStrIW(w r1, w " /UPDATEMODE ") p .r2'
  ${If} $2 != 0
    StrCpy $UpdateMode 1
  ${Else}
    StrCpy $UpdateMode 0
  ${EndIf}

  IfSilent silent_guard
  Goto guard_ready
  silent_guard:
    ${If} $UpdateMode == 0
      SetErrorLevel 2
      Quit
    ${EndIf}
  guard_ready:

  ; NSIS only honours $LANGUAGE changes made in .onInit (NSIS manual 4.2/4.10),
  ; so the GUI language must be chosen before any page or prompt is created.
  ; Manual runs show the standard MUI language dialog (Indonesian preselected).
  ; /UPDATEMODE is silent and keeps the last installer language from registry.
  ${If} $UpdateMode != 0
    ReadRegStr $InstallerLanguage HKCU "Software\AyoJamaah" "InstallerLanguage"
    !insertmacro AYOJAMAAH_LANGUAGE_FROM_CODE
  ${Else}
    !insertmacro MUI_LANGDLL_DISPLAY
    !insertmacro AYOJAMAAH_LANGUAGE_CODE_FROM_ID
  ${EndIf}

  ; A 64-bit-only package cannot run on a 32-bit Windows installation. Refuse
  ; early instead of leaving a broken install behind. The universal package
  ; selects the matching payload itself, and the 32-bit package runs anywhere.
!ifdef SINGLE_ARCH_X64
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "$(STR_MSG_X64_ONLY)"
    SetErrorLevel 2
    Quit
  ${EndIf}
!endif

  ; NS-01 (warn-only): an elevated installer is allowed, but the per-user install
  ; can leave Administrator-owned files in the user profile and complicate the
  ; next update. Warn once for manual GUI runs; /UPDATEMODE is silent and must
  ; never wait on a modal dialog.
  ${If} $UpdateMode == 0
    Call IsProcessElevated
    ${If} $IsElevated == 1
      MessageBox MB_OKCANCEL|MB_ICONEXCLAMATION|MB_DEFBUTTON2 \
    "$(STR_MSG_ADMIN_WARN)" \
        IDOK elevation_warn_continue
      SetErrorLevel 3
      Quit
      elevation_warn_continue:
    ${EndIf}
  ${EndIf}

  Call CheckUnsafeCommandLine
  ${If} $SafetyProblem != ""
    MessageBox MB_ICONSTOP "$SafetyProblem"
    SetErrorLevel 2
    Quit
  ${EndIf}

  ; Confirm duplicate installs and downgrades for manual runs only. /UPDATEMODE
  ; is the app's silent, page-less updater, where a modal question would hang
  ; with nobody to answer it. An unreadable installed version skips the prompt.
  ${If} $UpdateMode != 0
    Goto version_check_done
  ${EndIf}
  IfSilent version_check_done
  ReadRegStr $InstalledVersion HKCU "${APP_UNINSTALL_KEY}" "DisplayVersion"
  ${If} $InstalledVersion == ""
    IfFileExists "$INSTDIR\${APP_EXE}" 0 version_check_done
    ${GetFileVersion} "$INSTDIR\${APP_EXE}" $InstalledVersion
    IfErrors 0 +3
    ClearErrors
    StrCpy $InstalledVersion ""
  ${EndIf}
  ${If} $InstalledVersion != ""
    ; Version 1 is this installer, version 2 is the installed build, so
    ; result 2 means the installed build is newer (continuing is a downgrade).
    ${AyoVersionCompare} "${APP_VERSION}" "$InstalledVersion" $VersionResult
    ${If} $VersionResult == 0
      MessageBox MB_YESNO|MB_ICONEXCLAMATION|MB_DEFBUTTON2 \
        "$(STR_MSG_INSTALLED_SAME)" \
        IDNO version_check_declined
    ${ElseIf} $VersionResult == 2
      MessageBox MB_YESNO|MB_ICONEXCLAMATION|MB_DEFBUTTON2 \
        "$(STR_MSG_INSTALLED_NEWER)" \
        IDNO version_check_declined
    ${EndIf}
  ${EndIf}
  Goto version_check_done

  version_check_declined:
    SetErrorLevel 3
    Quit

  version_check_done:

  ; Elevated is allowed on single-account administrator machines. The
  ; installation target stays per-user; the token only changes privileges for
  ; the lifetime of this process and is never used for machine-wide writes.
  ; Unprivileged runs are unaffected.

  StrCpy $SafetyUninstall 0
  Call ValidateInstallTarget
  ${If} $SafetyProblem != ""
    MessageBox MB_ICONSTOP "$SafetyProblem"
    SetErrorLevel 2
    Quit
  ${EndIf}

!ifndef SINGLE_ARCH_X64
!ifndef SINGLE_ARCH_X86
  ${If} ${RunningX64}
    SectionSetFlags ${SEC_PAYLOAD_X64} ${SF_SELECTED}
    SectionSetFlags ${SEC_PAYLOAD_X86} 0
  ${Else}
    SectionSetFlags ${SEC_PAYLOAD_X64} 0
    SectionSetFlags ${SEC_PAYLOAD_X86} ${SF_SELECTED}
  ${EndIf}
!endif
!endif

  Return
FunctionEnd

Function .onGUIEnd
  Call ReleaseSafetyMutex
FunctionEnd

; NS-01 helper: an elevated token makes `fltmc` exit with code 0. Anything else
; (non-elevated, tool missing, spawn error) is treated as not elevated. This is a
; read-only query and never changes the system.
Function IsProcessElevated
  StrCpy $IsElevated 0
  nsExec::Exec '"$SYSDIR\fltmc.exe"'
  Pop $0
  ${If} $0 == "0"
    StrCpy $IsElevated 1
  ${EndIf}
FunctionEnd

Function InfoPageCreate
  !insertmacro MUI_HEADER_TEXT "$(STR_INFO_HEADER_TITLE)" "$(STR_INFO_HEADER_SUB)"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateMLWrap} 0 0 100% 96u ""
  Pop $1
  ${NSD_SetText} $1 "$(STR_INFO_BODY)"
  SendMessage $1 ${EM_SETREADONLY} 1 0
  ${NSD_CreateCheckBox} 0 102u 100% 12u "$(STR_INFO_DESKTOP)"
  Pop $DesktopShortcutCheck
  ${NSD_Uncheck} $DesktopShortcutCheck
  nsDialogs::Show
FunctionEnd

Function InfoPageLeave
  ${NSD_GetState} $DesktopShortcutCheck $0
  StrCpy $DesktopShortcutSelected $0
FunctionEnd

Function StartFreshPageCreate
  IfFileExists "$APPDATA\PrayerAutomation\config.json" 0 skip
  !insertmacro MUI_HEADER_TEXT "$(STR_FRESH_HEADER_TITLE)" "$(STR_FRESH_HEADER_SUB)"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateMLWrap} 0 0 100% 72u ""
  Pop $1
  ${NSD_SetText} $1 "$(STR_FRESH_BODY)"
  SendMessage $1 ${EM_SETREADONLY} 1 0
  ${NSD_CreateCheckBox} 0 78u 100% 24u "$(STR_FRESH_CHECK)"
  Pop $StartFreshCheck
  ${NSD_SetState} $StartFreshCheck $StartFreshSelected
  nsDialogs::Show
  Return
  skip:
    Abort
FunctionEnd

Function StartFreshPageLeave
  ${NSD_GetState} $StartFreshCheck $0
  StrCpy $StartFreshSelected $0
FunctionEnd

Function InitialSetupPageCreate
  ${If} $UpdateMode != 0
    Abort
  ${EndIf}
  ${If} ${FileExists} "$APPDATA\PrayerAutomation\config.json"
  ${AndIf} $StartFreshSelected == 0
    Abort
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "$(STR_INIT_HEADER_TITLE)" "$(STR_INIT_HEADER_SUB)"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 38u "$(STR_INIT_LABEL)"
  Pop $0
  ${NSD_CreateCheckBox} 0 42u 100% 28u "$(STR_INIT_CHECK)"
  Pop $InitialLockScreenConsentCheck
  ${NSD_SetState} $InitialLockScreenConsentCheck $InitialLockScreenConsentSelected
  ${NSD_CreateLabel} 0 76u 100% 24u "$(STR_INIT_HINT)"
  Pop $0
  nsDialogs::Show
FunctionEnd

Function InitialSetupPageLeave
  ${NSD_GetState} $InitialLockScreenConsentCheck $InitialLockScreenConsentSelected
FunctionEnd

; ---------------------------------------------------------------------------
; NS-04: uninstaller data choice
; ---------------------------------------------------------------------------

; Asks whether the user's settings and data should survive the uninstall.
; Keeping them is preselected: the installer already preserves data on
; upgrade, so the safe default must not surprise anyone who just clicks Next.
Function un.UninstallDataPageCreate
  StrCpy $UninstallDeleteData 0
  IfFileExists "$APPDATA\PrayerAutomation" un.DataPageHasData
  IfFileExists "$LOCALAPPDATA\PrayerAutomation" un.DataPageHasData
  IfFileExists "$LOCALAPPDATA\AyoJamaah" un.DataPageHasData
  Abort
  un.DataPageHasData:
  !insertmacro MUI_HEADER_TEXT "$(STR_UDATA_HEADER_TITLE)" "$(STR_UDATA_HEADER_SUB)"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateMLWrap} 0 0 100% 72u ""
  Pop $1
  ${NSD_SetText} $1 "$(STR_UDATA_BODY)"
  SendMessage $1 ${EM_SETREADONLY} 1 0
  ${NSD_CreateRadioButton} 0 78u 100% 12u "$(STR_UDATA_KEEP)"
  Pop $UninstallKeepDataRadio
  ${NSD_CreateRadioButton} 0 94u 100% 12u "$(STR_UDATA_DELETE)"
  Pop $UninstallDeleteDataRadio
  ${NSD_Check} $UninstallKeepDataRadio
  nsDialogs::Show
FunctionEnd

Function un.UninstallDataPageLeave
  ; NSD_GetState returns BST_CHECKED (1) for the selected radio button.
  ${NSD_GetState} $UninstallDeleteDataRadio $0
  StrCpy $UninstallDeleteData $0
FunctionEnd

; ---------------------------------------------------------------------------
; Installer helpers
; ---------------------------------------------------------------------------

Function CheckUnsafeCommandLine
  StrCpy $SafetyProblem ""
  ${GetParameters} $0

  ; NS-02: /S is handled by IfSilent and /UPDATEMODE is matched as a whole
  ; argument in .onInit. The switches below are Inno-style or integrity-bypass
  ; options that must never change the safety boundary. They are matched as
  ; substrings on purpose: a near miss such as "/LOADINF=file" has to be
  ; refused too, so this check fails closed.
  System::Call 'shlwapi::StrStrIW(w r0, w "/LOADINF") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi pemasangan khusus tidak diizinkan. Jalankan pemasang biasa."
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w r0, w "/CLOSEAPPLICATIONS") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi pemasangan khusus tidak didukung. Jalankan pemasang biasa."
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w r0, w "/FORCECLOSEAPPLICATIONS") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi pemasangan khusus tidak didukung. Jalankan pemasang biasa."
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w r0, w "/RESTARTAPPLICATIONS") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi pemasangan khusus tidak didukung. Jalankan pemasang biasa."
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w r0, w "/ALLUSERS") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi pemasangan khusus tidak didukung. Jalankan pemasang biasa."
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w r0, w "/NOCANCEL") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi pemasangan khusus tidak didukung. Jalankan pemasang biasa."
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w r0, w "/NCRC") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi /NCRC tidak diizinkan. Jalankan pemasang biasa."
    Return
  ${EndIf}

  ; /D= would move $INSTDIR after .onInit has already checked the fixed
  ; per-user target and its reparse/ownership boundary. NSIS applies it late,
  ; so refusing it here is the only reliable place to stop it before a page.
  System::Call 'shlwapi::StrStrIW(w r0, w "/D=") p .r1'
  ${If} $1 != 0
    StrCpy $SafetyProblem "Opsi /D= tidak diizinkan; pemasang selalu memasang ke folder pengguna. Jalankan pemasang biasa."
    Return
  ${EndIf}
FunctionEnd


Function ${P}LoadPayload
  ; Reads the whole payload list once into memory as a newline-delimited
  ; string so IsPayloadFile costs a single substring search per manifest entry.
  StrCpy $SafetyPayload "$\n"
!ifdef SINGLE_ARCH_X64
  FileOpen $2 "$PLUGINSDIR\ayojamaah-payload-x64.txt" r
!else
  !ifdef SINGLE_ARCH_X86
    FileOpen $2 "$PLUGINSDIR\ayojamaah-payload-x86.txt" r
  !else
    ${If} ${RunningX64}
      FileOpen $2 "$PLUGINSDIR\ayojamaah-payload-x64.txt" r
    ${Else}
      FileOpen $2 "$PLUGINSDIR\ayojamaah-payload-x86.txt" r
    ${EndIf}
  !endif
!endif
  ${If} $2 != ""
    ${Do}
      FileRead $2 $3
      ${If} $3 == ""
        ${ExitDo}
      ${EndIf}
      StrCpy $SafetyPayload "$SafetyPayload$3"
    ${Loop}
    FileClose $2
  ${EndIf}
  StrCpy $SafetyPayload "$SafetyPayload$\n"
FunctionEnd

Function ${P}IsPayloadFile
  ; Input: $R1 = relative POSIX path. Output: $R0 = 1 when the file is part
  ; of the payload that will be installed on this machine, so the stale-file
  ; cleanup can leave it alone and let the payload copy overwrite it.
  StrCpy $R0 0
  ${If} $SafetyPayload == ""
    Return
  ${EndIf}
  StrCpy $R9 "$\n$R1$\n"
  System::Call 'shlwapi::StrStrIW(w "$SafetyPayload", w "$R9") p .R9'
  ${If} $R9 != 0
    StrCpy $R0 1
  ${EndIf}
FunctionEnd

Function RemoveStalePayload
  StrCpy $SafetyProblem ""
  Call ${P}LoadPayload
  FileOpen $0 "${APP_MANIFEST}" r
  ${If} $0 == ""
    Return
  ${EndIf}

  ${Do}
    FileRead $0 $1
    ${If} $1 == ""
      ${ExitDo}
    ${EndIf}
    StrCpy $1 $1 -2
    ${If} $1 == ""
      ${Continue}
    ${EndIf}

    ; Manifest entries are generated as relative POSIX paths. Refuse anything
    ; that could escape the install directory if the manifest was edited.
    StrCpy $2 $1 1
    ${If} $2 == "\"
    ${OrIf} $2 == "/"
      StrCpy $SafetyProblem "Manifest pemasangan tidak aman; pemasangan dibatalkan."
      Goto done
    ${EndIf}
    System::Call 'shlwapi::StrStrIW(w r1, w "..") p .r2'
    ${If} $2 != 0
      StrCpy $SafetyProblem "Manifest pemasangan tidak aman; pemasangan dibatalkan."
      Goto done
    ${EndIf}
    System::Call 'shlwapi::StrStrIW(w r1, w ":") p .r2'
    ${If} $2 != 0
      StrCpy $SafetyProblem "Manifest pemasangan tidak aman; pemasangan dibatalkan."
      Goto done
    ${EndIf}

    StrCpy $SafetyPath2 "$INSTDIR\$1"
    ${If} ${FileExists} "$SafetyPath2"
      ; Files that are part of the new payload are overwritten in place;
      ; deleting them first only makes the install fail for no reason.
      StrCpy $R1 $1
      Call ${P}IsPayloadFile
      ${If} $R0 != 0
        DetailPrint "$(STR_DETAIL_STALE_KEEP)"
        ${Continue}
      ${EndIf}
      StrCpy $R3 0
      retry_delete:
        System::Call 'kernel32::SetFileAttributesW(w "$SafetyPath2", i 128) i .R4'
        System::Call 'kernel32::DeleteFileW(w "$SafetyPath2") i .R5 ?e'
        Pop $R6
        ${If} $R5 != 0
          Goto delete_done
        ${EndIf}
        IntOp $R3 $R3 + 1
        ${If} $R3 < 4
          Sleep 250
          Goto retry_delete
        ${EndIf}
      delete_done:
      ${If} $R5 == 0
        StrCpy $SafetyProblem "Berkas lama tidak bisa dihapus: $SafetyPath2. Tutup aplikasi yang memakai berkas ini, lalu coba lagi."
        Goto done
      ${EndIf}
    ${EndIf}
    DetailPrint "$(STR_DETAIL_STALE_REMOVE)"
  ${Loop}

  done:
  FileClose $0
FunctionEnd

Function WriteInstallManifest
  CreateDirectory "$LOCALAPPDATA\PrayerAutomation"
!ifdef SINGLE_ARCH_X64
  !insertmacro NSIS_WRITE_MANIFEST_X64
!else
  !ifdef SINGLE_ARCH_X86
    !insertmacro NSIS_WRITE_MANIFEST_X86
  !else
    ${If} ${RunningX64}
      !insertmacro NSIS_WRITE_MANIFEST_X64
    ${Else}
      !insertmacro NSIS_WRITE_MANIFEST_X86
    ${EndIf}
  !endif
!endif
FunctionEnd

Function ApplyStartFresh
  ; Never recurse through a junction/symlink in the user profile.
  System::Call 'kernel32::GetFileAttributesW(w "$APPDATA\PrayerAutomation") i .R1'
  ${If} $R1 != -1
    IntOp $R2 $R1 & 0x400
    ${If} $R2 != 0
      MessageBox MB_ICONEXCLAMATION "$(STR_MSG_OLD_LINK)"
      Return
    ${EndIf}
  ${EndIf}
  RMDir /r "$APPDATA\PrayerAutomation"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "PrayerAutomation"
  DetailPrint "$(STR_DETAIL_STARTFRESH_DONE)"
FunctionEnd

; ---------------------------------------------------------------------------
; Uninstaller entry points
; ---------------------------------------------------------------------------

Function un.onInit
  StrCpy $InstallerLanguage "id"
  ReadRegStr $InstallerLanguage HKCU "Software\AyoJamaah" "InstallerLanguage"
  !insertmacro AYOJAMAAH_LANGUAGE_FROM_CODE
  IfSilent un_silent_blocked
  StrCpy $SafetyUninstall 1
  Call un.ValidateInstallTarget
  ${If} $SafetyProblem != ""
    MessageBox MB_ICONSTOP "$SafetyProblem"
    SetErrorLevel 2
    Quit
  ${EndIf}
  Call un.RequireSafeBoundary
  ${If} $SafetyProblem != ""
    MessageBox MB_ICONSTOP "$SafetyProblem"
    SetErrorLevel 2
    Quit
  ${EndIf}
  Return

  un_silent_blocked:
    SetErrorLevel 2
    Quit
FunctionEnd

Function un.onGUIEnd
  Call un.ReleaseSafetyMutex
FunctionEnd

; ---------------------------------------------------------------------------
; Safety guard ported from installer/SafetyGuard.iss
; ---------------------------------------------------------------------------

!macro SafetyFunctions P
  !insertmacro SafetyFunctionsBody "${P}"
!macroend

!macro SafetyFunctionsBody P
Function ${P}IsProductImagePath
  ; Input: $InspectImage. Output: $SafetyCandidate = 1 when the image lives in
  ; the product directory (covers legacy python.exe/dotnet.exe launches).
  StrCpy $SafetyCandidate 0
  System::Call 'shlwapi::StrStrIW(w "$InspectImage", w "\Programs\PrayerAutomation\") p .R1'
  ${If} $R1 != 0
    StrCpy $SafetyCandidate 1
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w "$InspectImage", w "\Programs\prayerautomation\") p .R1'
  ${If} $R1 != 0
    StrCpy $SafetyCandidate 1
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w "$InspectImage", w "\prayer_automation\") p .R1'
  ${If} $R1 != 0
    StrCpy $SafetyCandidate 1
    Return
  ${EndIf}
  System::Call 'shlwapi::StrStrIW(w "$InspectImage", w "\prayer automation\") p .R1'
  ${If} $R1 != 0
    StrCpy $SafetyCandidate 1
  ${EndIf}
FunctionEnd

Function ${P}InspectProcessExited
  ; Input: $R1 is an open process handle. Sets $InspectExited = 1 when the
  ; process has already stopped, so a PID that exits mid-check is reported as
  ; gone instead of as an inspection failure.
  StrCpy $InspectExited 0
  System::Call 'kernel32::GetExitCodeProcess(p R1, *i .R2) i .R3'
  ${If} $R3 == 0
    StrCpy $InspectExited 1
  ${ElseIf} $R2 != 259
    StrCpy $InspectExited 1
  ${EndIf}
FunctionEnd

Function ${P}InspectProcess
  ; Input: $InspectPid. Output: $InspectProblem, $InspectImage, $InspectSession,
  ; $InspectSameSession. Opens with QUERY LIMITED only; never terminates here.
  ; Uses $R registers so callers can keep their own $0-$9 loop state.
  ; Auto-update launches the installer and immediately shuts down the app, so
  ; the old PID may vanish between the Toolhelp snapshot and these checks.
  ; ERROR_INVALID_PARAMETER (87) and a non-active exit code mean "gone", not a
  ; fatal inspection error.
  StrCpy $InspectProblem ""
  StrCpy $InspectImage ""
  StrCpy $InspectSession 0
  StrCpy $InspectSameSession 0

  System::Call 'kernel32::OpenProcess(i 0x1000, i 0, i $InspectPid) p .R1 ?e'
  Pop $R2
  ${If} $R1 == 0
    ${If} $R2 == 87
      Return
    ${EndIf}
    StrCpy $InspectProblem "Identitas proses tidak dapat diperiksa (PID $InspectPid)."
    Return
  ${EndIf}

  System::Call 'kernel32::GetExitCodeProcess(p R1, *i .R2) i .R3'
  ${If} $R3 == 0
    StrCpy $InspectProblem "Status proses tidak dapat diperiksa (PID $InspectPid)."
    Goto close
  ${EndIf}
  ${If} $R2 != 259
    Goto close
  ${EndIf}

  System::Call 'kernel32::ProcessIdToSessionId(i $InspectPid, *i .R2) i .R3'
  ${If} $R3 == 0
    Call ${P}InspectProcessExited
    ${If} $InspectExited != 0
      Goto close
    ${EndIf}
    StrCpy $InspectProblem "Sesi proses tidak dapat dibaca (PID $InspectPid)."
    Goto close
  ${EndIf}
  StrCpy $InspectSession $R2

  System::Call 'kernel32::GetCurrentProcessId() i .R4'
  System::Call 'kernel32::ProcessIdToSessionId(i $R4, *i .R5) i .R6'
  ${If} $R6 == 0
    StrCpy $InspectProblem "Sesi pemasang tidak dapat dibaca."
    Goto close
  ${EndIf}
  ${If} $R5 == $R2
    StrCpy $InspectSameSession 1
  ${EndIf}

  StrCpy $R7 1024
  System::Call 'kernel32::QueryFullProcessImageNameW(p R1, i 0, t .R8, *i R7) i .R9'
  ${If} $R9 == 0
    Call ${P}InspectProcessExited
    ${If} $InspectExited != 0
      Goto close
    ${EndIf}
    StrCpy $InspectProblem "Lokasi program tidak dapat dibaca (PID $InspectPid)."
    Goto close
  ${EndIf}
  StrCpy $InspectImage $R8

  close:
  System::Call 'kernel32::CloseHandle(p R1)'
FunctionEnd

Function ${P}DetectRunningProduct
  ; Output: $SafetyProblem (inspection failure) and $SafetyDetails (same-session
  ; instances). Unknown ownership is handled by session isolation: processes in
  ; another session are reported only by the global mutex check.
  StrCpy $SafetyProblem ""
  StrCpy $SafetyDetails ""

  System::Call 'kernel32::CreateToolhelp32Snapshot(i 0x2, i 0) p .r1'
  ${If} $1 == -1
    StrCpy $SafetyProblem "Pemasangan dibatalkan karena jendela sistem tidak merespons. Tidak ada berkas yang diubah."
    Return
  ${EndIf}

  System::Call 'kernel32::GetCurrentProcessId() i .r2'
  System::Call 'kernel32::ProcessIdToSessionId(i r2, *i .r3) i .r4'

  System::Alloc 556
  Pop $5
  System::Call '*$5(i 556)'
  System::Call 'kernel32::Process32FirstW(p r1, p r5) i .r6'

  ${While} $6 != 0
    System::Call '*$5(i, i, i .r7, i, i, i, i, i, i, &w260 .r8)'
    ${If} $7 != $2
      StrCpy $SafetyCandidate 0

      System::Call 'kernel32::lstrcmpiW(w r8, w "AyoJamaah.exe") i .r9'
      ${If} $9 == 0
        StrCpy $SafetyCandidate 1
      ${Else}
        System::Call 'kernel32::lstrcmpiW(w r8, w "PrayerAutomation.UI.exe") i .r9'
        ${If} $9 == 0
          StrCpy $SafetyCandidate 1
        ${Else}
          System::Call 'kernel32::lstrcmpiW(w r8, w "PrayerAutomation.exe") i .r9'
          ${If} $9 == 0
            StrCpy $SafetyCandidate 1
          ${Else}
            System::Call 'kernel32::lstrcmpiW(w r8, w "prayer_automation.exe") i .r9'
            ${If} $9 == 0
              StrCpy $SafetyCandidate 1
            ${EndIf}
          ${EndIf}
        ${EndIf}
      ${EndIf}

      ; Interpreters are candidates only when their image itself is inside the
      ; product folder. This catches embedded Python/dotnet launches without
      ; blocking every unrelated python.exe/dotnet.exe on the machine.
      ${If} $SafetyCandidate == 0
        StrCpy $InspectPid $7
        System::Call 'kernel32::lstrcmpiW(w r8, w "dotnet.exe") i .r9'
        ${If} $9 == 0
          Call ${P}InspectProcess
          ${If} $InspectProblem == ""
            Call ${P}IsProductImagePath
          ${EndIf}
        ${Else}
          System::Call 'kernel32::lstrcmpiW(w r8, w "python.exe") i .r9'
          ${If} $9 == 0
            Call ${P}InspectProcess
            ${If} $InspectProblem == ""
              Call ${P}IsProductImagePath
            ${EndIf}
          ${Else}
            System::Call 'kernel32::lstrcmpiW(w r8, w "pythonw.exe") i .r9'
            ${If} $9 == 0
              Call ${P}InspectProcess
              ${If} $InspectProblem == ""
                Call ${P}IsProductImagePath
              ${EndIf}
            ${EndIf}
          ${EndIf}
        ${EndIf}
      ${EndIf}

      ${If} $SafetyCandidate != 0
        StrCpy $InspectPid $7
        Call ${P}InspectProcess
        ${If} $InspectProblem != ""
          StrCpy $SafetyProblem $InspectProblem
          Goto done
        ${EndIf}
        ${If} $InspectSameSession != 0
          StrCpy $SafetyDetails "$SafetyDetails$8 (PID $7, sesi $InspectSession)$\r$\n"
        ${EndIf}
      ${EndIf}
    ${EndIf}

    System::Call 'kernel32::Process32NextW(p r1, p r5) i .r6'
  ${EndWhile}

  done:
  System::Free $5
  System::Call 'kernel32::CloseHandle(p r1)'
FunctionEnd

Function ${P}ForceCloseProductProcesses
  ; Terminates only same-session, product-related candidates after the caller
  ; received an explicit Yes. Uses PROCESS_TERMINATE|SYNCHRONIZE.
  StrCpy $SafetyProblem ""
  StrCpy $SafetyDetails ""

  System::Call 'kernel32::CreateToolhelp32Snapshot(i 0x2, i 0) p .r1'
  ${If} $1 == -1
    StrCpy $SafetyProblem "Pemeriksaan proses Windows gagal; tidak ada yang dihentikan."
    Return
  ${EndIf}

  System::Call 'kernel32::GetCurrentProcessId() i .r2'
  System::Alloc 556
  Pop $5
  System::Call '*$5(i 556)'
  System::Call 'kernel32::Process32FirstW(p r1, p r5) i .r6'

  ${While} $6 != 0
    System::Call '*$5(i, i, i .r7, i, i, i, i, i, i, &w260 .r8)'
    ${If} $7 != $2
      StrCpy $SafetyCandidate 0

      System::Call 'kernel32::lstrcmpiW(w r8, w "AyoJamaah.exe") i .r9'
      ${If} $9 == 0
        StrCpy $SafetyCandidate 1
      ${Else}
        System::Call 'kernel32::lstrcmpiW(w r8, w "PrayerAutomation.UI.exe") i .r9'
        ${If} $9 == 0
          StrCpy $SafetyCandidate 1
        ${Else}
          System::Call 'kernel32::lstrcmpiW(w r8, w "PrayerAutomation.exe") i .r9'
          ${If} $9 == 0
            StrCpy $SafetyCandidate 1
          ${Else}
            System::Call 'kernel32::lstrcmpiW(w r8, w "prayer_automation.exe") i .r9'
            ${If} $9 == 0
              StrCpy $SafetyCandidate 1
            ${EndIf}
          ${EndIf}
        ${EndIf}
      ${EndIf}

      ${If} $SafetyCandidate == 0
        StrCpy $InspectPid $7
        System::Call 'kernel32::lstrcmpiW(w r8, w "dotnet.exe") i .r9'
        ${If} $9 == 0
          Call ${P}InspectProcess
          ${If} $InspectProblem == ""
            Call ${P}IsProductImagePath
          ${EndIf}
        ${Else}
          System::Call 'kernel32::lstrcmpiW(w r8, w "python.exe") i .r9'
          ${If} $9 == 0
            Call ${P}InspectProcess
            ${If} $InspectProblem == ""
              Call ${P}IsProductImagePath
            ${EndIf}
          ${Else}
            System::Call 'kernel32::lstrcmpiW(w r8, w "pythonw.exe") i .r9'
            ${If} $9 == 0
              Call ${P}InspectProcess
              ${If} $InspectProblem == ""
                Call ${P}IsProductImagePath
              ${EndIf}
            ${EndIf}
          ${EndIf}
        ${EndIf}
      ${EndIf}

      ${If} $SafetyCandidate != 0
        StrCpy $InspectPid $7
        Call ${P}InspectProcess
        ${If} $InspectProblem != ""
          StrCpy $SafetyProblem $InspectProblem
          Goto done
        ${EndIf}
        ${If} $InspectSameSession != 0
          System::Call 'kernel32::OpenProcess(i 0x00100001, i 0, i r7) p .r3'
          ${If} $3 == 0
            StrCpy $SafetyProblem "Proses $8 tidak dapat ditutup."
            Goto done
          ${EndIf}
          System::Call 'kernel32::TerminateProcess(p r3, i 0) i .r4'
          ${If} $4 == 0
            StrCpy $SafetyProblem "Proses $8 tidak dapat dihentikan."
            System::Call 'kernel32::CloseHandle(p r3)'
            Goto done
          ${EndIf}
          System::Call 'kernel32::WaitForSingleObject(p r3, i 5000)'
          System::Call 'kernel32::CloseHandle(p r3)'
          StrCpy $SafetyDetails "$SafetyDetails$8 (PID $7)$\r$\n"
        ${EndIf}
      ${EndIf}
    ${EndIf}

    System::Call 'kernel32::Process32NextW(p r1, p r5) i .r6'
  ${EndWhile}

  done:
  System::Free $5
  System::Call 'kernel32::CloseHandle(p r1)'
FunctionEnd

Function ${P}CheckProductMutex
  StrCpy $SafetyProblem ""
  ; ?e asks the System plug-in to call GetLastError() right after the API and
  ; push the result; the separate GetLastError() call is never valid because
  ; the plug-in clobbers the error code itself.
  System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "${APP_MUTEX}") p .R1 ?e'
  Pop $R2
  ${If} $R1 != 0
    System::Call 'kernel32::CloseHandle(p R1)'
    StrCpy $SafetyProblem "Aplikasi masih terbuka (mungkin dari sesi Windows lain). Pilih Keluar di dalam aplikasi, tunggu sampai tertutup, lalu coba lagi."
    Return
  ${EndIf}
  ${If} $R2 != 2
    StrCpy $SafetyProblem "Aplikasi tidak dapat diperiksa (Windows $R2). Coba lagi."
  ${EndIf}
FunctionEnd

Function ${P}AcquireSafetyMutex
  StrCpy $SafetyProblem ""
  ${If} $SafetyMutex != 0
    Return
  ${EndIf}
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "${APP_MUTEX}") p .R1 ?e'
  Pop $R2
  ${If} $R1 == 0
    StrCpy $SafetyProblem "Pemasang tidak dapat mulai dalam mode aman. Coba lagi."
  ${ElseIf} $R2 == 183
    System::Call 'kernel32::CloseHandle(p R1)'
    StrCpy $SafetyProblem "Aplikasi atau pemasang lain sedang berjalan. Tutup dulu, lalu coba lagi."
  ${Else}
    StrCpy $SafetyMutex $R1
  ${EndIf}
FunctionEnd

Function ${P}ReleaseSafetyMutex
  ${If} $SafetyMutex != 0
    System::Call 'kernel32::CloseHandle(p $SafetyMutex)'
    StrCpy $SafetyMutex 0
  ${EndIf}
FunctionEnd

Function ${P}CheckFileUnlocked
  ; Input: $SafetyPath. Read+write, exclusive sharing, OPEN_EXISTING only.
  ; Uses $R registers because CheckTargetFiles owns $0/$1 for FindFirst/FindNext.
  StrCpy $SafetyProblem ""
  System::Call 'kernel32::GetFileAttributesW(w "$SafetyPath") i .R1 ?e'
  Pop $R2
  ${If} $R1 == -1
    ${If} $R2 == 2
      Return
    ${ElseIf} $R2 == 3
      Return
    ${EndIf}
    StrCpy $SafetyProblem "Berkas tidak bisa diperiksa: $SafetyPath"
    Return
  ${EndIf}
  IntOp $R2 $R1 & 0x400
  ${If} $R2 != 0
    StrCpy $SafetyProblem "Lokasi tujuan adalah tautan, bukan folder biasa: $SafetyPath. Gunakan folder biasa."
    Return
  ${EndIf}
  System::Call 'kernel32::CreateFileW(w "$SafetyPath", i 0xC0000000, i 0, p 0, i 3, i 0x80, p 0) p .R3'
  ${If} $R3 == -1
    StrCpy $SafetyProblem "Berkas masih dipakai: $SafetyPath. Tutup aplikasi secara normal, lalu coba lagi."
  ${Else}
    System::Call 'kernel32::CloseHandle(p R3)'
  ${EndIf}
FunctionEnd

Function ${P}CheckTargetFiles
  ; Input: $SafetyPath (directory). Recurses with saved FindFirst state.
  ; FindFirst/FindNext own $0/$1; attributes use $R2/$R3.
  StrCpy $SafetyProblem ""
  FindFirst $0 $1 "$SafetyPath\*.*"
  ${If} $0 == ""
    System::Call 'kernel32::GetFileAttributesW(w "$SafetyPath") i .R2 ?e'
    Pop $R3
    ${If} $R2 == -1
      ${If} $R3 != 2
      ${AndIf} $R3 != 3
        StrCpy $SafetyProblem "Folder tujuan tidak bisa diperiksa: $SafetyPath"
      ${EndIf}
    ${Else}
      StrCpy $SafetyProblem "Folder tujuan tidak bisa diperiksa: $SafetyPath"
    ${EndIf}
    Return
  ${EndIf}

  ${Do}
    ${If} $1 == ""
      ${ExitDo}
    ${EndIf}
    ${If} $1 != "."
    ${AndIf} $1 != ".."
      StrCpy $SafetyPath2 "$SafetyPath\$1"
      System::Call 'kernel32::GetFileAttributesW(w "$SafetyPath2") i .R2'
      ${If} $R2 == -1
        StrCpy $SafetyProblem "Folder tujuan tidak bisa diperiksa: $SafetyPath2"
        ${ExitDo}
      ${EndIf}
      IntOp $R3 $R2 & 0x400
      ${If} $R3 != 0
        StrCpy $SafetyProblem "Folder tujuan berisi tautan, bukan folder biasa: $SafetyPath2"
        ${ExitDo}
      ${EndIf}
      IntOp $R3 $R2 & 0x10
      ${If} $R3 != 0
        Push $0
        Push $1
        Push $SafetyPath
        StrCpy $SafetyPath $SafetyPath2
        Call ${P}CheckTargetFiles
        Pop $SafetyPath
        Pop $1
        Pop $0
        ${If} $SafetyProblem != ""
          ${ExitDo}
        ${EndIf}
      ${Else}
        StrCpy $R3 $1 5
        ${If} $SafetyUninstall != 0
        ${AndIf} $R3 == "unins"
          ; The running Inno uninstaller owns its own uninsNNN files.
        ${ElseIf} $SafetyUninstall != 0
        ${AndIf} $1 == "Uninstall.exe"
          ; The running NSIS uninstaller is copied to temp; skip its original.
        ${Else}
          Push $SafetyPath
          StrCpy $SafetyPath "$SafetyPath2"
          Call ${P}CheckFileUnlocked
          Pop $SafetyPath
          ${If} $SafetyProblem != ""
            ${ExitDo}
          ${EndIf}
        ${EndIf}
      ${EndIf}
    ${EndIf}
    FindNext $0 $1
  ${Loop}

  FindClose $0
FunctionEnd

Function ${P}ValidateInstallTarget
  StrCpy $SafetyProblem ""
  StrCmp "$INSTDIR" "${APP_INSTALL_DIR}" 0 wrong_dir

  IfFileExists "$INSTDIR\PrayerAutomation.exe" legacy_python
  IfFileExists "$INSTDIR\prayer_automation.exe" legacy_python
  IfFileExists "$INSTDIR\_internal\*.*" legacy_python
  Goto check_ancestors

  wrong_dir:
    StrCpy $SafetyProblem "Aplikasi hanya dipasang di folder standar untuk pengguna ini."
    Return
  legacy_python:
    StrCpy $SafetyProblem "Folder tujuan berisi instalasi versi Python lama. Jangan timpa; simpan folder lama secara manual dulu."
    Return

  check_ancestors:
    StrCpy $SafetyPath "$INSTDIR"
    StrCpy $SafetyPath2 ""
    ${Do}
      ; GetParent("C:\") returns the drive-relative "C:", and the empty path
      ; after it makes GetFileAttributesW fail with ERROR_INVALID_NAME. That
      ; aborted valid installs with "Lokasi tujuan tidak dapat diperiksa".
      ; Drive and UNC roots are the end of the ancestor chain.
      StrLen $3 "$SafetyPath"
      ${If} $3 == 0
        ${ExitDo}
      ${EndIf}
      StrCpy $4 "$SafetyPath" 1 1
      ${If} $3 == 1
        ${AndIf} $SafetyPath == "\"
          ${ExitDo}
      ${EndIf}
      ${If} $3 == 2
        ${If} $4 == ":"
        ${OrIf} $SafetyPath == "\\"
          ${ExitDo}
        ${EndIf}
      ${EndIf}
      StrCmp "$SafetyPath" "$SafetyPath2" 0 +2
        ${ExitDo}
      StrCpy $SafetyPath2 "$SafetyPath"
      System::Call 'kernel32::GetFileAttributesW(w "$SafetyPath") i .r1 ?e'
      Pop $2
      ${If} $1 != -1
        IntOp $2 $1 & 0x400
        ${If} $2 != 0
          StrCpy $SafetyProblem "Lokasi pemasangan adalah tautan, bukan folder biasa: $SafetyPath. Gunakan folder biasa."
          Return
        ${EndIf}
        IntOp $2 $1 & 0x10
        ${If} $2 == 0
          StrCpy $SafetyProblem "Lokasi pemasangan bukan folder biasa: $SafetyPath"
          Return
        ${EndIf}
      ${Else}
        ${If} $2 != 2
        ${AndIf} $2 != 3
          StrCpy $SafetyProblem "Lokasi pemasangan tidak bisa diperiksa: $SafetyPath (Windows $2)"
          Return
        ${EndIf}
      ${EndIf}
      ${GetParent} "$SafetyPath" $SafetyPath
    ${Loop}
FunctionEnd

Function ${P}CheckRecoveryComponent
  ; Input: $SafetyPath. Output: $SafetyRecoveryExists.
  StrCpy $SafetyProblem ""
  StrCpy $SafetyRecoveryExists 0
  System::Call 'kernel32::GetFileAttributesW(w "$SafetyPath") i .R1 ?e'
  Pop $R2
  ${If} $R1 == -1
    ${If} $R2 == 2
      Return
    ${ElseIf} $R2 == 3
      Return
    ${EndIf}
    StrCpy $SafetyProblem "Folder data aplikasi tidak bisa diperiksa: $SafetyPath"
    Return
  ${EndIf}
  IntOp $R2 $R1 & 0x10
  ${If} $R2 == 0
    StrCpy $SafetyProblem "Folder data aplikasi bukan folder biasa: $SafetyPath"
    Return
  ${EndIf}
  IntOp $R2 $R1 & 0x400
  ${If} $R2 != 0
    StrCpy $SafetyProblem "Folder data aplikasi adalah tautan, bukan folder biasa: $SafetyPath"
    Return
  ${EndIf}
  StrCpy $SafetyRecoveryExists 1
FunctionEnd

Function ${P}CheckPersistentRecovery
  StrCpy $SafetyProblem ""

  StrCpy $SafetyPath "$LOCALAPPDATA"
  Call ${P}CheckRecoveryComponent
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}
  ${If} $SafetyRecoveryExists == 0
    StrCpy $SafetyProblem "Folder profil pengguna tidak bisa diperiksa: $SafetyPath"
    Return
  ${EndIf}

  StrCpy $SafetyPath "$LOCALAPPDATA\PrayerAutomation"
  Call ${P}CheckRecoveryComponent
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}
  ${If} $SafetyRecoveryExists == 0
    Return
  ${EndIf}

  StrCpy $SafetyPath "$LOCALAPPDATA\PrayerAutomation\LockScreen"
  Call ${P}CheckRecoveryComponent
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}
  ${If} $SafetyRecoveryExists == 0
    Return
  ${EndIf}

  FindFirst $0 $1 "$SafetyPath\*.*"
  ${If} $0 == ""
    ; An empty LockScreen directory is normal. NSIS FindFirst does not expose
    ; the Win32 error, so probe once natively to separate "no files" from a
    ; real enumeration failure.
    System::Alloc 1024
    Pop $R8
    System::Call 'kernel32::FindFirstFileW(w "$SafetyPath\*", p R8) p .R9 ?e'
    Pop $R7
    ${If} $R9 == -1
      ${If} $R7 != 2
        StrCpy $SafetyProblem "Folder pemulihan lock screen tidak bisa diperiksa: $SafetyPath"
      ${EndIf}
    ${Else}
      System::Call 'kernel32::FindClose(p R9)'
      StrCpy $SafetyProblem "Folder pemulihan lock screen tidak bisa diperiksa: $SafetyPath"
    ${EndIf}
    System::Free $R8
    Return
  ${EndIf}
  ${Do}
    ${If} $1 == ""
      ${ExitDo}
    ${EndIf}
    ${If} $1 != "."
    ${AndIf} $1 != ".."
      StrCpy $SafetyPath2 "$SafetyPath\$1"
      System::Call 'kernel32::GetFileAttributesW(w "$SafetyPath2") i .R2'
      ${If} $R2 == -1
        StrCpy $SafetyProblem "Folder pemulihan lock screen tidak bisa diperiksa: $SafetyPath2"
        ${ExitDo}
      ${EndIf}
      IntOp $R3 $R2 & 0x400
      ${If} $R3 != 0
        StrCpy $SafetyProblem "Folder pemulihan lock screen berisi tautan: $1"
        ${ExitDo}
      ${EndIf}
      StrCpy $R4 $1 24
      ${If} $R4 == "lock-screen-restore.json"
        StrCpy $SafetyProblem "$(STR_MSG_LOCK_PENDING)"
        ${ExitDo}
      ${EndIf}
    ${EndIf}
    FindNext $0 $1
  ${Loop}
  FindClose $0
FunctionEnd

Function ${P}BoundarySnapshot
  StrCpy $SafetyProblem ""
  StrCpy $SafetyDetails ""

  Call ${P}CheckPersistentRecovery
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}

  Call ${P}DetectRunningProduct
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}
  ${If} $SafetyDetails != ""
    StrCpy $SafetyProblem "Ayo Jama'ah! masih terbuka:$\r$\n$SafetyDetails"
    Return
  ${EndIf}

  Call ${P}CheckProductMutex
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}

  StrCpy $SafetyPath "$INSTDIR"
  Call ${P}CheckTargetFiles
FunctionEnd

Function ${P}RecheckHeldBoundary
  StrCpy $SafetyProblem ""
  ${If} $SafetyMutex == 0
    StrCpy $SafetyProblem "Pemasang tidak bisa berjalan aman. Coba lagi."
    Return
  ${EndIf}
  Call ${P}CheckPersistentRecovery
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}
  Call ${P}DetectRunningProduct
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}
  ${If} $SafetyDetails != ""
    StrCpy $SafetyProblem "Ayo Jama'ah! masih terbuka:$\r$\n$SafetyDetails"
    Return
  ${EndIf}
  StrCpy $SafetyPath "$INSTDIR"
  Call ${P}CheckTargetFiles
FunctionEnd

Function ${P}WaitForUpdateExit
  ; /UPDATEMODE: the application starts this installer and then exits. Give it
  ; up to 60 seconds to finish restoring state and releasing its files instead
  ; of showing the interactive "still running" prompt.
  ${If} $UpdateMode != 1
    Return
  ${EndIf}
  StrCpy $UpdateWait 0
  update_wait_loop:
    Call ${P}DetectRunningProduct
    ${If} $SafetyProblem != ""
      Return
    ${EndIf}
    ${If} $SafetyDetails == ""
      Return
    ${EndIf}
    IntOp $UpdateWait $UpdateWait + 1
    ${If} $UpdateWait >= 120
  StrCpy $SafetyProblem "$(STR_MSG_APP_RUNNING)"
      Return
    ${EndIf}
    Sleep 500
    Goto update_wait_loop
FunctionEnd

Function ${P}RequireSafeBoundary
  StrCpy $SafetyProblem ""
  Call ${P}WaitForUpdateExit
  ${If} $SafetyProblem != ""
    MessageBox MB_ICONSTOP "$SafetyProblem"
    Return
  ${EndIf}
  Call ${P}BoundarySnapshot
  ${If} $SafetyProblem != ""
    MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 \
      "$SafetyProblem$\r$\n$\r$\nAyo Jama'ah! masih terbuka. Pilih Ya untuk menutup paksa dan melanjutkan, atau Tidak untuk menutup aplikasi secara normal lalu coba lagi." \
      IDYES force_close

    ; Retry loop after the user closes the application normally.
    retry:
      MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION \
        "Tutup Ayo Jama'ah! lewat ikon tray atau tombol Keluar di dalam aplikasi, tunggu beberapa detik, lalu klik Coba Lagi. Klik Batal untuk mengurungkan pemasangan." \
        IDRETRY retry_check
      StrCpy $SafetyProblem "Pemasangan dibatalkan; tidak ada yang diubah."
      Return

    retry_check:
      Sleep 750
      Call ${P}BoundarySnapshot
      ${If} $SafetyProblem == ""
        Goto boundary_ok
      ${EndIf}
      Goto retry

    force_close:
      Call ${P}ForceCloseProductProcesses
      ${If} $SafetyProblem != ""
        Return
      ${EndIf}
      Sleep 750
      Call ${P}BoundarySnapshot
      ${If} $SafetyProblem != ""
        StrCpy $SafetyProblem "Ayo Jama'ah! ditutup paksa, tetapi lock screen atau berkas masih belum bersih. Selesaikan lewat Ayo Jama'ah! lalu coba lagi."
        Return
      ${EndIf}
  ${EndIf}

  boundary_ok:
  Call ${P}AcquireSafetyMutex
  ${If} $SafetyProblem != ""
    Return
  ${EndIf}
  Call ${P}RecheckHeldBoundary
  ${If} $SafetyProblem != ""
    Call ${P}ReleaseSafetyMutex
  ${EndIf}
FunctionEnd
!macroend

!insertmacro SafetyFunctions ""
!insertmacro SafetyFunctions "un."
