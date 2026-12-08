param([string]$Application = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$Application) { $Application = Join-Path $root 'artifacts/portable/win-x64/MozzCatSlideshow.scr' }
if (!(Test-Path $Application)) { throw 'Publish the Windows portable build first: scripts/windows.ps1 -Task Publish' }
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class SlideshowSmokeNative {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool EnumCallback(IntPtr hwnd, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int count);
    public static string Title(IntPtr hwnd) { var text = new System.Text.StringBuilder(512); GetWindowText(hwnd, text, 512); return text.ToString(); }
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
    public static IntPtr FindVisibleWindow(int processId) {
        IntPtr result = IntPtr.Zero;
        EnumWindows((hwnd, p) => { uint pid; GetWindowThreadProcessId(hwnd, out pid); if (pid == processId && IsWindowVisible(hwnd)) { result = hwnd; return false; } return true; }, IntPtr.Zero);
        return result;
    }
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")] public static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
}
'@
$profile = Join-Path $root ('.test-data/windows-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $profile -Force | Out-Null
$hostWindow = New-Object System.Windows.Forms.Form
$hostWindow.Text = 'MozzCat screensaver preview acceptance harness'
$hostWindow.ClientSize = New-Object System.Drawing.Size(320, 240)
$process = $null
$success = $false
function Wait-Condition([scriptblock]$Condition, [string]$Failure, [bool]$AllowExit = $false) {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    while ([DateTime]::UtcNow -lt $deadline) {
        [System.Windows.Forms.Application]::DoEvents()
        if (& $Condition) { return }
        if (!$AllowExit -and $process -and $process.HasExited) { throw ("$Failure Application exited with code $($process.ExitCode): " + (Get-Content (Join-Path $profile 'stderr.log') -Raw)) }
        Start-Sleep -Milliseconds 100
    }
    throw $Failure
}
try {
    $hostWindow.Show()
    $parentHandle = $hostWindow.Handle
    $arguments = '/p ' + $parentHandle.ToInt64() + ' --data-dir "' + $profile + '"'
    $process = Start-Process -FilePath $Application -ArgumentList $arguments -RedirectStandardOutput (Join-Path $profile 'stdout.log') -RedirectStandardError (Join-Path $profile 'stderr.log') -PassThru
    $null = $process.Handle
    Wait-Condition { [SlideshowSmokeNative]::GetWindow($parentHandle, 5) -ne [IntPtr]::Zero } 'No embedded preview child was created.'
    $child = [SlideshowSmokeNative]::GetWindow($parentHandle, 5)
    if (![SlideshowSmokeNative]::IsChild($parentHandle, $child)) { throw 'Preview did not attach to its parent.' }
    $hostWindow.ClientSize = New-Object System.Drawing.Size(460, 280)
    Wait-Condition {
        $rect = New-Object SlideshowSmokeNative+Rect
        [void][SlideshowSmokeNative]::GetWindowRect($child, [ref]$rect)
        ($rect.Right - $rect.Left) -eq 460 -and ($rect.Bottom - $rect.Top) -eq 280
    } 'Preview did not resize with its host.'
    $hostWindow.Close()
    Wait-Condition { $process.HasExited } 'Preview remained running after its host closed.' $true
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "Preview exited with code $($process.ExitCode)" }
    $process = $null
    # Validate the configuration owner variant against a real Windows window.
    $hostWindow = New-Object System.Windows.Forms.Form
    $hostWindow.Text = 'MozzCat configuration owner acceptance harness'
    $hostWindow.Show()
    $parentHandle = $hostWindow.Handle
    $arguments = '/c:' + $parentHandle.ToInt64() + ' --data-dir "' + $profile + '"'
    $process = Start-Process -FilePath $Application -ArgumentList $arguments -RedirectStandardOutput (Join-Path $profile 'stdout.log') -RedirectStandardError (Join-Path $profile 'stderr.log') -PassThru
    $null = $process.Handle
    Wait-Condition { [SlideshowSmokeNative]::FindVisibleWindow($process.Id) -ne [IntPtr]::Zero } 'Configuration did not create a native window.'
    $configurationHandle = [SlideshowSmokeNative]::FindVisibleWindow($process.Id)
    Wait-Condition { [SlideshowSmokeNative]::GetWindow($configurationHandle, 4) -eq $parentHandle } 'Configuration owner was not assigned.'
    [void][SlideshowSmokeNative]::PostMessage($configurationHandle, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)
    Wait-Condition { $process.HasExited } 'Configuration did not exit after closing its window.' $true
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "Configuration exited with code $($process.ExitCode)" }
    if (Test-Path (Join-Path $profile 'settings.json')) { throw 'Preview or configuration unexpectedly saved settings.' }
    # Exercise real Windows manual-mode input using generated local fixture data.
    $photos = Join-Path $profile 'photos/2020/11'
    New-Item -ItemType Directory -Path $photos -Force | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $photos 'sample.png'), [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII='))
    @{ Version = 1; Sources = @(@{ Id = 'smoke'; Path = $photos }); Shuffle = $false; SlideSeconds = 2 } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $profile 'settings.json') -Encoding UTF8
    $arguments = '--windowed --data-dir "' + $profile + '"'
    $process = Start-Process -FilePath $Application -ArgumentList $arguments -RedirectStandardOutput (Join-Path $profile 'stdout.log') -RedirectStandardError (Join-Path $profile 'stderr.log') -PassThru
    $null = $process.Handle
    Wait-Condition { [SlideshowSmokeNative]::FindVisibleWindow($process.Id) -ne [IntPtr]::Zero } 'Manual viewer did not create a native window.'
    $viewer = [SlideshowSmokeNative]::FindVisibleWindow($process.Id)
    [void][SlideshowSmokeNative]::PostMessage($viewer, 0x100, [IntPtr]32, [IntPtr]::Zero)
    Wait-Condition { [SlideshowSmokeNative]::Title($viewer).Contains('paused') } 'Space did not pause manual playback.'
    [void][SlideshowSmokeNative]::PostMessage($viewer, 0x100, [IntPtr]39, [IntPtr]::Zero)
    [System.Windows.Forms.Application]::DoEvents()
    if ($process.HasExited) { throw 'Right arrow dismissed manual playback.' }
    [void][SlideshowSmokeNative]::PostMessage($viewer, 0x100, [IntPtr]27, [IntPtr]::Zero)
    Wait-Condition { $process.HasExited } 'Escape did not close manual playback.' $true
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "Manual viewer exited with code $($process.ExitCode)" }
    $success = $true
    Write-Host 'PASS: native .scr preview parenting/resizing/cleanup, /c owner, manual Space/Right/Escape controls, and no implicit settings save.'
} finally {
    if ($process -and !$process.HasExited) { $process.Kill(); $process.WaitForExit() }
    $hostWindow.Dispose()
    if ($success) { Remove-Item $profile -Recurse -Force } else { Write-Host "Failure diagnostics retained at $profile" }
}
