; AeroVoice -- Installer
;
; Installiert AeroVoice fuer den aktuellen Benutzer (kein Admin noetig),
; legt Start-Menue- und Desktop-Verknuepfung an und schreibt einen
; sauberen Deinstaller. Die Sprach- und Erkennungsmodelle laedt AeroVoice
; selbst beim ersten Start ueber Einstellungen -> Einrichtung.

!include "MUI2.nsh"

; ---------------------------------------------------------------- Angaben
Name "AeroVoice 1.0"
OutFile "AeroVoiceSetup.exe"
Unicode true

; Kein Admin noetig -- Installation ins Benutzerprofil.
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\AeroVoice"
InstallDirRegKey HKCU "Software\AeroVoice" "InstallDir"

VIProductVersion "1.0.1.0"
VIAddVersionKey "ProductName"     "AeroVoice"
VIAddVersionKey "CompanyName"     "Thomas Kant, Gifhorn"
VIAddVersionKey "LegalCopyright"  "(C) 2026 Thomas Kant, Gifhorn"
VIAddVersionKey "FileDescription" "AeroVoice Setup"
VIAddVersionKey "FileVersion"     "1.0.1.0"

; ------------------------------------------------------------------ Optik
!define MUI_ABORTWARNING
!define MUI_ICON "app.ico"
!define MUI_UNICON "app.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "wizard.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "wizard.bmp"

!define MUI_WELCOMEPAGE_TITLE "AeroVoice wird eingerichtet"
!define MUI_WELCOMEPAGE_TEXT "Dieser Assistent installiert AeroVoice -- Sprachsteuerung für GSX Pro.$\r$\n$\r$\nAeroVoice wird nur für dieses Benutzerkonto installiert, es sind keine Administratorrechte nötig.$\r$\n$\r$\nKlicke auf Weiter, um fortzufahren."

!define MUI_FINISHPAGE_RUN "$INSTDIR\AeroVoice.exe"
!define MUI_FINISHPAGE_RUN_TEXT "AeroVoice jetzt starten"
!define MUI_FINISHPAGE_LINK "Erstellt mit Herz in Gifhorn von Thomas Kant"
!define MUI_FINISHPAGE_LINK_LOCATION "https://github.com/"

; ------------------------------------------------------------------ Seiten
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "German"

; -------------------------------------------------------------- Installation
Section "AeroVoice" SecMain
  SectionIn RO
  SetOutPath "$INSTDIR"

  File "AeroVoice.exe"
  File "URHEBERRECHT.md"

  ; Native Whisper-Bibliothek -- MUSS in genau diesem Unterordner liegen,
  ; sonst bleibt die Spracherkennung stumm (siehe GsxVoice.csproj).
  SetOutPath "$INSTDIR\runtimes\win-x64"
  File "runtimes\win-x64\whisper.dll"
  File "runtimes\win-x64\ggml-whisper.dll"
  File "runtimes\win-x64\ggml-base-whisper.dll"
  File "runtimes\win-x64\ggml-cpu-whisper.dll"
  SetOutPath "$INSTDIR"

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateDirectory "$SMPROGRAMS\AeroVoice"
  CreateShortCut "$SMPROGRAMS\AeroVoice\AeroVoice.lnk" "$INSTDIR\AeroVoice.exe"
  CreateShortCut "$SMPROGRAMS\AeroVoice\AeroVoice deinstallieren.lnk" "$INSTDIR\Uninstall.exe"

  WriteRegStr HKCU "Software\AeroVoice" "InstallDir" "$INSTDIR"

  ; Eintrag in "Programme und Features", damit man sauber deinstallieren kann.
  WriteRegStr   HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice" "DisplayName"     "AeroVoice"
  WriteRegStr   HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice" "UninstallString" "$INSTDIR\Uninstall.exe"
  WriteRegStr   HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice" "InstallLocation" "$INSTDIR"
  WriteRegStr   HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice" "Publisher"       "Thomas Kant"
  WriteRegStr   HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice" "DisplayVersion"  "1.0.1"
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice" "NoRepair" 1
SectionEnd

Section "Desktop-Verknüpfung" SecDesktop
  CreateShortCut "$DESKTOP\AeroVoice.lnk" "$INSTDIR\AeroVoice.exe"
SectionEnd

; -------------------------------------------------------------- Deinstallation
Section "Uninstall"
  Delete "$INSTDIR\AeroVoice.exe"
  Delete "$INSTDIR\URHEBERRECHT.md"
  Delete "$INSTDIR\Uninstall.exe"

  Delete "$INSTDIR\runtimes\win-x64\whisper.dll"
  Delete "$INSTDIR\runtimes\win-x64\ggml-whisper.dll"
  Delete "$INSTDIR\runtimes\win-x64\ggml-base-whisper.dll"
  Delete "$INSTDIR\runtimes\win-x64\ggml-cpu-whisper.dll"
  RMDir  "$INSTDIR\runtimes\win-x64"
  RMDir  "$INSTDIR\runtimes"

  ; Piper/Whisper-Modelle und Einstellungen bleiben bewusst stehen (grosser
  ; Download, eigene Einstellungen) -- nur Programm selbst wird entfernt.
  ; Wer alles loeschen will, tut das im Ordner von Hand.

  Delete "$SMPROGRAMS\AeroVoice\AeroVoice.lnk"
  Delete "$SMPROGRAMS\AeroVoice\AeroVoice deinstallieren.lnk"
  RMDir  "$SMPROGRAMS\AeroVoice"
  Delete "$DESKTOP\AeroVoice.lnk"

  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\AeroVoice"
  DeleteRegKey HKCU "Software\AeroVoice"

  RMDir "$INSTDIR"
SectionEnd

; -------------------------------------------------------- Beschreibungstexte
!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "AeroVoice selbst -- erforderlich."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Legt eine Verknüpfung auf dem Desktop an."
!insertmacro MUI_FUNCTION_DESCRIPTION_END
