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
    #   "scroll:40"            UI Automation vertical scroll of the page, in percent
    #   "shot:name"            capture the window and its popups (flyouts, menus, tooltips) to OutDir\name.png
    [string[]]$Steps = @('wait:4000', 'shot:capture'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\..\docs\design\validation\after'),
    [string]$ApiBaseUrl = 'http://127.0.0.1:5000/',
    [switch]$KeepOpen,
    # Folder made by make-fixture.py: DEBUG builds answer from it instead of the API and keep the saved session untouched.
    [string]$Fixture,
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
    # DEBUG builds only: the motion probe (Controls/MotionProbe.cs) reads commands written by 'probe:' steps.
    $env:FINANCEAPP_MOTION_PROBE = if ($Steps | Where-Object { $_ -like 'probe:*' }) { Join-Path $OutDir 'probe.cmd' } else { $null }
    $env:FINANCEAPP_FIXTURE = if ($Fixture) { (Resolve-Path $Fixture).Path } else { $null }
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

# Burst capture for motion evidence: grabs the client area as fast as PrintWindow allows (no resize, no sleep),
# keeps the frames in memory and writes them afterwards as <name>-NNN-<ms>ms.png plus a filmstrip
# (<name>-strip.png, every Nth frame with its timestamp). Frame interval is limited by PrintWindow (~15-40 ms).
function Save-Burst([string]$spec) {
    $parts = $spec.Split(':'); $name = $parts[0]; $count = [int]$parts[1]; $every = if ($parts.Count -gt 2) { [int]$parts[2] } else { 0 }
    [FaWin32b]::GetClientRect($h, [ref]$cr) | Out-Null
    $w = $cr.Right - $cr.Left; $hh = $cr.Bottom - $cr.Top
    $origin = New-Object FaWin32b+POINT; [FaWin32b]::ClientToScreen($h, [ref]$origin) | Out-Null
    $frames = New-Object System.Collections.Generic.List[object]
    $clock = [Diagnostics.Stopwatch]::StartNew()
    for ($i = 0; $i -lt $count; $i++) {
        $t0 = $clock.ElapsedMilliseconds
        $snap = Get-Snapshot $h
        # Popups (dropdown lists, tooltips) are separate windows of the process: grab them in the same frame.
        $pops = @(foreach ($p in [FaWin32b]::WindowsOf([uint32]$proc.Id)) { if ($p -ne $h) { $s = Get-Snapshot $p; if ($null -ne $s) { $s } } })
        if ($null -ne $snap) { $frames.Add([pscustomobject]@{ Snap = $snap; Pops = $pops; Ms = $t0 }) }
        if ($every -gt 0) { $left = $every - ($clock.ElapsedMilliseconds - $t0); if ($left -gt 0) { Start-Sleep -Milliseconds $left } }
    }
    $i = 0; $saved = @()
    foreach ($fr in $frames) {
        $canvas = New-Object System.Drawing.Bitmap $w, $hh
        $g = [System.Drawing.Graphics]::FromImage($canvas)
        $g.DrawImage($fr.Snap.Bitmap, $fr.Snap.Rect.Left - $origin.X, $fr.Snap.Rect.Top - $origin.Y)
        foreach ($p in $fr.Pops) { $g.DrawImage($p.Bitmap, $p.Rect.Left - $origin.X, $p.Rect.Top - $origin.Y); $p.Bitmap.Dispose() }
        $g.Dispose(); $fr.Snap.Bitmap.Dispose()
        $file = Join-Path $OutDir ("{0}-{1:000}-{2:0000}ms.png" -f $name, $i, $fr.Ms)
        $canvas.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $saved += [pscustomobject]@{ File = $file; Ms = $fr.Ms; Bmp = $canvas }; $i++
    }
    # Filmstrip: up to 8 evenly spaced frames, half size, labelled with elapsed time.
    if ($saved.Count -gt 1) {
        $pick = 0..([Math]::Min(7, $saved.Count - 1)) | ForEach-Object { $saved[[int][Math]::Round($_ * ($saved.Count - 1) / [Math]::Min(7, $saved.Count - 1))] }
        $tw = [int]($w / 2); $th = [int]($hh / 2); $cols = 4; $rows = [Math]::Ceiling($pick.Count / $cols)
        $strip = New-Object System.Drawing.Bitmap ($tw * $cols), (($th + 22) * $rows)
        $g = [System.Drawing.Graphics]::FromImage($strip); $g.Clear([System.Drawing.Color]::Black)
        $font = New-Object System.Drawing.Font 'Consolas', 11
        for ($k = 0; $k -lt $pick.Count; $k++) {
            $x = ($k % $cols) * $tw; $y = [Math]::Floor($k / $cols) * ($th + 22)
            $g.DrawImage($pick[$k].Bmp, $x, $y + 22, $tw, $th)
            $g.DrawString(("t = {0} ms" -f $pick[$k].Ms), $font, [System.Drawing.Brushes]::White, $x + 6, $y + 3)
        }
        $g.Dispose(); $strip.Save((Join-Path $OutDir "$name-strip.png"), [System.Drawing.Imaging.ImageFormat]::Png); $strip.Dispose()
    }
    foreach ($s in $saved) { $s.Bmp.Dispose() }
    $span = if ($saved.Count -gt 1) { $saved[-1].Ms - $saved[0].Ms } else { 0 }
    "burst $name : $($saved.Count) frames over $span ms (avg $([int]($span / [Math]::Max(1, $saved.Count - 1))) ms/frame)"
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
        'scroll' {
            # Movimentos has no page scroller: the list of entries is the page.
            $scrollable = [System.Windows.Automation.AutomationElement]::IsScrollPatternAvailableProperty
            $el = try { Find-Element 'Página' -Pattern $scrollable } catch { Find-Element 'Lançamentos' -Pattern $scrollable }
            $p = $el.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
            if ($p.Current.VerticallyScrollable) { $p.SetScrollPercent(-1, [double]$arg) } else { 'page does not scroll' }
        }
        'focus' { (Find-Element $arg).SetFocus() }
        'closewindow' {
            # Asks the window to close, as its close button does (WindowPattern; no synthetic input).
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($h)
            $root.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        }
        'shot' { Save-Shot $arg }
        'burst' { Save-Burst $arg }
        'probe' { $script:probeSeq++; [IO.File]::WriteAllText((Join-Path $OutDir 'probe.cmd'), "$arg#$script:probeSeq"); "probe $arg" }
        default { throw "Unknown step '$step' (synthetic mouse/keyboard steps were removed on purpose)." }
    }
}

if (-not $KeepOpen -and -not $Attach) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
