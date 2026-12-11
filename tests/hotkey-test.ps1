# End-to-end hotkey test:
#   start a target window -> bring it to foreground -> send hotkey
#   -> verify WS_EX_TOPMOST is set, then send again -> verify it is cleared.
# Requires AlwaysOnTop.exe to be running.

param(
    [string]$Hotkey = 'CtrlAltT'
)

$TargetExe = Join-Path $PSScriptRoot 'TargetWindow.exe'

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class AotTestNative {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr hWnd, bool fAltTab);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
}
"@

$WS_EX_TOPMOST = 0x8
$GWL_EXSTYLE = -20
$VK_CONTROL = 0x11
$VK_MENU = 0x12
$VK_LWIN = 0x5B
$VK_T = 0x54
$VK_ESCAPE = 0x1B
$KEYUP = 0x0002

function Send-Hotkey {
    $second = $VK_MENU
    if ($Hotkey -eq 'CtrlWinT') { $second = $VK_LWIN }

    [AotTestNative]::keybd_event($VK_CONTROL, 0, 0, [UIntPtr]::Zero)
    [AotTestNative]::keybd_event($second, 0, 0, [UIntPtr]::Zero)
    [AotTestNative]::keybd_event($VK_T, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 80
    [AotTestNative]::keybd_event($VK_T, 0, $KEYUP, [UIntPtr]::Zero)
    [AotTestNative]::keybd_event($second, 0, $KEYUP, [UIntPtr]::Zero)
    [AotTestNative]::keybd_event($VK_CONTROL, 0, $KEYUP, [UIntPtr]::Zero)
}

function Is-Topmost($hwnd) {
    return (([AotTestNative]::GetWindowLong($hwnd, $GWL_EXSTYLE) -band $WS_EX_TOPMOST) -ne 0)
}

$target = Start-Process -FilePath $TargetExe -PassThru
$result = 'FAIL'

try {
    $hwnd = [IntPtr]::Zero
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 100
        $target.Refresh()
        if ($target.HasExited) { throw 'Target window exited.' }
        if ($target.MainWindowHandle -ne [IntPtr]::Zero) {
            $hwnd = $target.MainWindowHandle
            break
        }
    }
    if ($hwnd -eq [IntPtr]::Zero) { throw 'Target window not found.' }

    [void][AotTestNative]::ShowWindow($hwnd, 5)  # SW_SHOW
    [uint32]$targetPid = 0
    $targetThread = [AotTestNative]::GetWindowThreadProcessId($hwnd, [ref]$targetPid)
    $selfThread = [AotTestNative]::GetCurrentThreadId()
    [void][AotTestNative]::AttachThreadInput($selfThread, $targetThread, $true)
    [void][AotTestNative]::BringWindowToTop($hwnd)
    [void][AotTestNative]::SetForegroundWindow($hwnd)
    [void][AotTestNative]::AttachThreadInput($selfThread, $targetThread, $false)
    Start-Sleep -Milliseconds 400

    $fg = [AotTestNative]::GetForegroundWindow()
    if ($fg -ne $hwnd) {
        [AotTestNative]::SwitchToThisWindow($hwnd, $true)
        Start-Sleep -Milliseconds 400
        $fg = [AotTestNative]::GetForegroundWindow()
    }
    if ($fg -ne $hwnd) {
        # Windows foreground lock prevents this non-interactive session from
        # taking focus; abort BEFORE sending the hotkey so no other window is touched.
        $result = 'SKIP'
        Write-Output ('foreground==target : False (fg=0x' + $fg.ToString('X') +
            ' target=0x' + $hwnd.ToString('X') + ')')
        Write-Output 'SKIP: could not acquire foreground here; run this script from an interactive desktop terminal.'
    }
    else {
        $before = Is-Topmost $hwnd

        Send-Hotkey
        Start-Sleep -Milliseconds 900
        $after1 = Is-Topmost $hwnd

        Send-Hotkey
        Start-Sleep -Milliseconds 900
        $after2 = Is-Topmost $hwnd

        # If the hotkey is not registered, the Win/Alt key may open a menu; close it.
        [AotTestNative]::keybd_event($VK_ESCAPE, 0, 0, [UIntPtr]::Zero)
        [AotTestNative]::keybd_event($VK_ESCAPE, 0, $KEYUP, [UIntPtr]::Zero)

        Write-Output ('foreground==target : True')
        Write-Output ('topmost before     : ' + $before)
        Write-Output ('topmost after 1st  : ' + $after1)
        Write-Output ('topmost after 2nd  : ' + $after2)

        if ((-not $before) -and $after1 -and (-not $after2)) {
            $result = 'PASS'
        }
    }
}
catch {
    Write-Output ('ERROR: ' + $_.Exception.Message)
}
finally {
    try {
        if (-not $target.HasExited) { Stop-Process -Id $target.Id -Force }
    }
    catch { }
}

Write-Output ('RESULT: ' + $result)
if ($result -eq 'FAIL') { exit 1 }
