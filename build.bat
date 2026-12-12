@echo off
setlocal

rem Uses the C# compiler built into Windows (no SDK needed).
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Could not find csc.exe at "%CSC%".
    exit /b 1
)

if not exist bin mkdir bin

"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 ^
    /out:bin\AlwaysOnTop.exe ^
    /win32manifest:app.manifest ^
    /win32icon:app.ico ^
    /resource:app.ico,AlwaysOnTop.app.ico ^
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll ^
    src\NativeMethods.cs src\Config.cs src\Log.cs src\WindowManager.cs src\HotkeyWindow.cs ^
    src\HotkeyCaptureBox.cs src\SettingsForm.cs src\TrayApp.cs src\AppIcon.cs ^
    src\AppShortcuts.cs src\Uninstaller.cs src\Program.cs src\AssemblyInfo.cs

if errorlevel 1 (
    echo.
    echo Build FAILED.
    exit /b 1
)

echo.
echo Build succeeded: bin\AlwaysOnTop.exe
endlocal
