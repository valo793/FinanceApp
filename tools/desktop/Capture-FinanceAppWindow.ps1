[CmdletBinding()]
param(
    # Path to FinanceApp.Desktop.exe to launch (omit with -Attach to reuse a running instance).
    [string]$Executable,
    [switch]$Attach,
    # Logical client size (DIPs). The script multiplies by the window DPI scale.
    [int]$Width = 1440,
    [int]$Height = 900,
    # Steps:
    #   "wait:1500"            sleep
    #   "invoke:Transações"    UI Automation Invoke on the first element with that Name (no mouse/keyboard)
    #   "expand:Mês"           UI Automation ExpandCollapse (or Invoke) — opens a flyout/menu button
    #   "toggle:Name"          UI Automation Toggle
    #   "focus:Name"           UI Automation SetFocus
    #   "shot:name"            capture the window and its popups (flyouts, menus, tooltips) to OutDir\name.png
    [string[]]$Steps = @('wait:4000', 'shot:capture'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\..\docs\design\validation\after'),
    [string]$ApiBaseUrl = 'http://127.0.0.1:5000/',
    [switch]$KeepOpen,
    # Start on the login screen without reading the saved session (it is left untouched).
    [switch]$SignedOut
)

# This script never sends synthetic mouse or keyboard input: it drives the app only through
# UI Automation patterns and captures with PrintWindow, so it is safe while someone uses the PC.

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (-not ('FaWin32b' -as [type])) {
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class FaWin32b {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  public static List<IntPtr> WindowsOf(uint pid) {
    var list = new List<IntPtr>();
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) list.Add(h); return true; }, IntPtr.Zero);
    return list;
  }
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

$scale = [FaWin32b]::GetDpiForWindow($h) / 96.0
$cr = New-Object FaWin32b+RECT

# The app restores its saved window mode after start-up, so sizing is re-applied before every capture.
# SWP_NOACTIVATE keeps the window from taking focus away from whatever the user is doing.
function Set-ClientSize {
    $wantW = [int][Math]::Round($Width * $scale); $wantH = [int][Math]::Round($Height * $scale)
    for ($i = 0; $i -lt 6; $i++) {
        [FaWin32b]::GetClientRect($h, [ref]$script:cr) | Out-Null
        if (($script:cr.Right - $script:cr.Left) -eq $wantW -and ($script:cr.Bottom - $script:cr.Top) -eq $wantH) { return }
        [FaWin32b]::ShowWindow($h, 4) | Out-Null   # SW_SHOWNOACTIVATE (restores from maximized)
        Start-Sleep -Milliseconds 300
        $wr = New-Object FaWin32b+RECT; [FaWin32b]::GetWindowRect($h, [ref]$wr) | Out-Null
        [FaWin32b]::GetClientRect($h, [ref]$script:cr) | Out-Null
        $extraW = ($wr.Right - $wr.Left) - ($script:cr.Right - $script:cr.Left)
        $extraH = ($wr.Bottom - $wr.Top) - ($script:cr.Bottom - $script:cr.Top)
        [FaWin32b]::SetWindowPos($h, [IntPtr]::Zero, 20, 20, $wantW + $extraW, $wantH + $extraH, 0x0010 -bor 0x0004) | Out-Null
        Start-Sleep -Milliseconds 500
    }
}
Start-Sleep -Milliseconds 1500
Set-ClientSize
"dpi scale $scale ; client target $([int]($Width*$scale))x$([int]($Height*$scale))"

function Get-Snapshot([IntPtr]$hwnd) {
    $r = New-Object FaWin32b+RECT; [FaWin32b]::GetWindowRect($hwnd, [ref]$r) | Out-Null
    $w = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
    if ($w -le 0 -or $hh -le 0) { return $null }
    $bmp = New-Object System.Drawing.Bitmap $w, $hh
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc(); [FaWin32b]::PrintWindow($hwnd, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc); $g.Dispose()
    [pscustomobject]@{ Bitmap = $bmp; Rect = $r }
}

function Save-Shot([string]$name) {
    Set-ClientSize
    Start-Sleep -Milliseconds 150
    [FaWin32b]::GetClientRect($h, [ref]$cr) | Out-Null
    $w = $cr.Right - $cr.Left; $hh = $cr.Bottom - $cr.Top
    $origin = New-Object FaWin32b+POINT; [FaWin32b]::ClientToScreen($h, [ref]$origin) | Out-Null

    $canvas = New-Object System.Drawing.Bitmap $w, $hh
    $g = [System.Drawing.Graphics]::FromImage($canvas)
    $main = Get-Snapshot $h
    $g.DrawImage($main.Bitmap, $main.Rect.Left - $origin.X, $main.Rect.Top - $origin.Y)
    $main.Bitmap.Dispose()
    # Popups (flyouts, menus, tooltips) are separate windows of the same process: paint them on top.
    foreach ($popup in [FaWin32b]::WindowsOf([uint32]$proc.Id)) {
        if ($popup -eq $h) { continue }
        $snap = Get-Snapshot $popup
        if ($null -eq $snap) { continue }
        $g.DrawImage($snap.Bitmap, $snap.Rect.Left - $origin.X, $snap.Rect.Top - $origin.Y)
        $snap.Bitmap.Dispose()
    }
    $g.Dispose()
    $file = Join-Path $OutDir "$name.png"
    $canvas.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
    $canvas.Dispose()
    "saved $file ($w x $hh)"
}

function Find-Element([string]$name, $Pattern = $null) {
    $until = (Get-Date).AddSeconds(8)
    do {
        $found = Find-ElementOnce $name $Pattern
        if ($found) { return $found }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $until)
    throw "UI element '$name' not found"
}

function Find-ElementOnce([string]$name, $Pattern = $null) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    if ($Pattern) {
        $cond = New-Object System.Windows.Automation.AndCondition($cond, (New-Object System.Windows.Automation.PropertyCondition($Pattern, $true)))
    }
    foreach ($popup in @($h) + @([FaWin32b]::WindowsOf([uint32]$proc.Id) | Where-Object { $_ -ne $h })) {
        try {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($popup)
            $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
            if ($el) { return $el }
        } catch { }
    }
    return $null
}

foreach ($step in $Steps) {
    $kind, $arg = $step.Split(':', 2)
    switch ($kind) {
        'wait' { Start-Sleep -Milliseconds ([int]$arg) }
        'invoke' {
            $el = Find-Element $arg -Pattern ([System.Windows.Automation.AutomationElement]::IsInvokePatternAvailableProperty)
            $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        }
        'expand' {
            # Prefer the element that can expand (a label with the same name may come first in the tree).
            $el = Find-ElementOnce $arg ([System.Windows.Automation.AutomationElement]::IsExpandCollapsePatternAvailableProperty)
            if (-not $el) { $el = Find-Element $arg }
            $p = $null
            if ($el.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$p)) { $p.Expand() }
            else { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
        }
        'toggle' {
            $el = Find-Element $arg
            $el.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        }
        'select' {
            # ComboBox / list items: SelectionItemPattern (no synthetic input).
            $el = Find-Element $arg -Pattern ([System.Windows.Automation.AutomationElement]::IsSelectionItemPatternAvailableProperty)
            $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        }
        'focus' { (Find-Element $arg).SetFocus() }
        'shot' { Save-Shot $arg }
        default { throw "Unknown step '$step' (synthetic mouse/keyboard steps were removed on purpose)." }
    }
}

if (-not $KeepOpen -and -not $Attach) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
