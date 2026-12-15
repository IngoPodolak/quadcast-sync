@echo off
setlocal
rem QuadCastSync bauen. Aufruf ohne Parameter: baut und startet das Programm.
rem Aufruf "build.cmd ci": nur bauen (fuer GitHub Actions).
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo Der C#-Compiler von Windows wurde nicht gefunden. Bitte .NET Framework 4.8 installieren.
  if not "%1"=="ci" pause
  exit /b 1
)
for %%I in ("%CSC%") do set FW=%%~dpI
if "%APP_VERSION%"=="" set APP_VERSION=1.0.0
if not exist build mkdir build
> build\AssemblyInfo.cs echo using System.Reflection;
>> build\AssemblyInfo.cs echo [assembly: AssemblyTitle("QuadCastSync")]
>> build\AssemblyInfo.cs echo [assembly: AssemblyProduct("QuadCastSync")]
>> build\AssemblyInfo.cs echo [assembly: AssemblyDescription("Mute-Sync und Lichtsteuerung fuer HyperX QuadCast 2 S")]
>> build\AssemblyInfo.cs echo [assembly: AssemblyVersion("%APP_VERSION%")]
>> build\AssemblyInfo.cs echo [assembly: AssemblyFileVersion("%APP_VERSION%")]
if not "%1"=="ci" taskkill /im QuadCastSync.exe /f >nul 2>&1
echo Baue QuadCastSync.exe (Version %APP_VERSION%) ...
"%CSC%" /nologo /optimize+ /target:winexe /codepage:65001 /win32icon:assets\QuadCastSync.ico /out:build\QuadCastSync.exe /lib:"%FW%WPF" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll src\QuadCastSync.cs src\Ui.cs src\Effects.cs build\AssemblyInfo.cs
if errorlevel 1 (
  echo FEHLER beim Bauen.
  if not "%1"=="ci" pause
  exit /b 1
)
echo Fertig: build\QuadCastSync.exe
if "%1"=="ci" exit /b 0
start "" "%~dp0build\QuadCastSync.exe"
timeout /t 3 >nul
