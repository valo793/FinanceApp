[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$launcherPath = Join-Path $PSScriptRoot 'Start-FinanceAppStaging.ps1'
$publishDirectory = Join-Path $repoRoot 'artifacts\desktop-staging\win-x64'
$desktopExecutable = Join-Path $publishDirectory 'FinanceApp.Desktop.exe'
$desktopDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
$shortcutPath = Join-Path $desktopDirectory 'FinanceApp Staging.lnk'
$powerShellPath = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'

foreach ($requiredPath in @($launcherPath, $desktopExecutable, $powerShellPath)) {
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Arquivo necessario nao encontrado: $requiredPath"
    }
}

$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $powerShellPath
$shortcut.Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$launcherPath`""
$shortcut.WorkingDirectory = $publishDirectory
$shortcut.IconLocation = "$desktopExecutable,0"
$shortcut.Description = 'FinanceApp staging via tunel SSH local'
$shortcut.Save()

Write-Output $shortcutPath

