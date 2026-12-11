@echo off
setlocal

rem Builds the target window used by hotkey-test.ps1.
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Could not find csc.exe at "%CSC%".
    exit /b 1
)

"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 ^
    /out:tests\TargetWindow.exe ^
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
    tests\TargetWindow.cs

if errorlevel 1 (
    echo.
    echo Build FAILED.
    exit /b 1
)

echo Build succeeded: tests\TargetWindow.exe
endlocal
