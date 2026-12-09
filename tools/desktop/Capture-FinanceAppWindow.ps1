[CmdletBinding()]
param(
    # Path to FinanceApp.Desktop.exe to launch (omit with -Attach to reuse a running instance).
    [string]$Executable,
    [switch]$Attach,
    # Logical client size (DIPs). The script multiplies by the window DPI scale.
    [int]$Width = 1440,
    [int]$Height = 900,
    # Sequence of steps: "key:^d", "wait:1500", "shot:name", "click:x,y" (logical client coords).
    [string[]]$Steps = @('wait:4000', 'shot:capture'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\..\docs\design\validation\after'),
    [string]$ApiBaseUrl = 'http://127.0.0.1:5000/',
    [switch]$KeepOpen,
    # Start on the login screen without reading the saved session (it is left untouched).
    [switch]$SignedOut
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
if (-not ('FaWin32' -as [type])) {
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class FaWin32 {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
}
"@
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

if ($Attach) {
    $proc = Get-Process FinanceApp.Desktop | Where-Object MainWindowHandle -ne 0 | Sort-Object StartTime -Descending | Select-Object -First 1
} else {
    $env:Api__BaseUrl = $ApiBaseUrl
    $env:FINANCEAPP_SKIP_SESSION_RESTORE = if ($SignedOut) { '1' } else { $null }
    $proc = Start-Process -FilePath $Executable -WorkingDirectory (Split-Path $Executable) -PassThru
}

$deadline = (Get-Date).AddSeconds(30)
while ($proc.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250; $proc.Refresh() }
if ($proc.MainWindowHandle -eq 0) { throw 'Main window did not open within 30 s.' }
$h = $proc.MainWindowHandle
"window opened: pid $($proc.Id) handle $h"

$scale = [FaWin32]::GetDpiForWindow($h) / 96.0
$cr = New-Object FaWin32+RECT
# The app restores its saved window mode (maximized/full screen) after start-up, so sizing
# is re-applied before every capture until the client area matches the requested size.
function Set-ClientSize {
    $wantW = [int][Math]::Round($Width * $scale); $wantH = [int][Math]::Round($Height * $scale)
    for ($i = 0; $i -lt 6; $i++) {
        [FaWin32]::GetClientRect($h, [ref]$script:cr) | Out-Null
        if (($script:cr.Right - $script:cr.Left) -eq $wantW -and ($script:cr.Bottom - $script:cr.Top) -eq $wantH) { return }
        [FaWin32]::ShowWindow($h, 9) | Out-Null   # SW_RESTORE
        Start-Sleep -Milliseconds 300
        $wr = New-Object FaWin32+RECT; [FaWin32]::GetWindowRect($h, [ref]$wr) | Out-Null
        [FaWin32]::GetClientRect($h, [ref]$script:cr) | Out-Null
        $extraW = ($wr.Right - $wr.Left) - ($script:cr.Right - $script:cr.Left)
        $extraH = ($wr.Bottom - $wr.Top) - ($script:cr.Bottom - $script:cr.Top)
        [FaWin32]::SetWindowPos($h, [IntPtr]::Zero, 20, 20, $wantW + $extraW, $wantH + $extraH, 0x0040) | Out-Null
        Start-Sleep -Milliseconds 500
    }
}
Start-Sleep -Milliseconds 1500
Set-ClientSize
"dpi scale $scale ; client target $([int]($Width*$scale))x$([int]($Height*$scale))"
function Save-Shot([string]$name) {
    Set-ClientSize
    [FaWin32]::GetClientRect($h, [ref]$cr) | Out-Null
    $w = $cr.Right - $cr.Left; $hh = $cr.Bottom - $cr.Top
    $wr2 = New-Object FaWin32+RECT; [FaWin32]::GetWindowRect($h, [ref]$wr2) | Out-Null
    $full = New-Object System.Drawing.Bitmap ($wr2.Right - $wr2.Left), ($wr2.Bottom - $wr2.Top)
    $g = [System.Drawing.Graphics]::FromImage($full)
    $hdc = $g.GetHdc(); [FaWin32]::PrintWindow($h, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc); $g.Dispose()
    $p = New-Object FaWin32+POINT; [FaWin32]::ClientToScreen($h, [ref]$p) | Out-Null
    $ox = $p.X - $wr2.Left; $oy = $p.Y - $wr2.Top
    $rect = [System.Drawing.Rectangle]::Intersect([System.Drawing.Rectangle]::new($ox, $oy, $w, $hh), [System.Drawing.Rectangle]::new(0, 0, $full.Width, $full.Height))
    $client = $full.Clone($rect, $full.PixelFormat)
    $file = Join-Path $OutDir "$name.png"
    $client.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
    $client.Dispose(); $full.Dispose()
    "saved $file ($w x $hh)"
}

foreach ($step in $Steps) {
    $kind, $arg = $step.Split(':', 2)
    switch ($kind) {
        'wait' { Start-Sleep -Milliseconds ([int]$arg) }
        'key' {
            [FaWin32]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 150
            [System.Windows.Forms.SendKeys]::SendWait($arg)
        }
        'click' {
            $xy = $arg.Split(','); $p = New-Object FaWin32+POINT
            $p.X = [int]([double]$xy[0] * $scale); $p.Y = [int]([double]$xy[1] * $scale)
            [FaWin32]::ClientToScreen($h, [ref]$p) | Out-Null
            [FaWin32]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 120
            [FaWin32]::SetCursorPos($p.X, $p.Y) | Out-Null; Start-Sleep -Milliseconds 120
            [FaWin32]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero); [FaWin32]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
        }
        'hover' {
            $xy = $arg.Split(','); $p = New-Object FaWin32+POINT
            $p.X = [int]([double]$xy[0] * $scale); $p.Y = [int]([double]$xy[1] * $scale)
            [FaWin32]::ClientToScreen($h, [ref]$p) | Out-Null
            [FaWin32]::SetCursorPos($p.X, $p.Y) | Out-Null
        }
        'shot' { Save-Shot $arg }
    }
}

if (-not $KeepOpen -and -not $Attach) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
