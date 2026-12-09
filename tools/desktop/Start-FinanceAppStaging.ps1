[CmdletBinding()]
param(
    [string]$SshHost = 'dataplataform',
    [string]$ApiBaseUrl = 'http://127.0.0.1:5000/',
    [string]$RemoteApiEndpoint = '127.0.0.1:18081',
    [int]$StartupTimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$publishDirectory = Join-Path $repoRoot 'artifacts\desktop-staging\win-x64'
$desktopExecutable = Join-Path $publishDirectory 'FinanceApp.Desktop.exe'
$healthUri = [Uri]::new([Uri]$ApiBaseUrl, 'health').AbsoluteUri
$logDirectory = Join-Path $env:LOCALAPPDATA 'FinanceApp\Logs'
$logPath = Join-Path $logDirectory 'staging-launcher.log'
$startedTunnel = $null

function Write-LauncherLog {
    param([Parameter(Mandatory)][string]$Message)

    New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
    if ((Test-Path $logPath) -and (Get-Item $logPath).Length -gt 1MB) {
        Move-Item -LiteralPath $logPath -Destination "$logPath.previous" -Force
    }
    Add-Content -LiteralPath $logPath -Value "$(Get-Date -Format o) $Message"
}

function Test-ApiHealth {
    try {
        $response = Invoke-WebRequest -UseBasicParsing -Uri $healthUri -TimeoutSec 3
        return $response.StatusCode -eq 200 -and $response.Content.Trim() -eq 'Healthy'
    }
    catch {
        return $false
    }
}

function Show-LauncherError {
    param([Parameter(Mandatory)][string]$Message)

    try {
        Add-Type -AssemblyName PresentationFramework
        [System.Windows.MessageBox]::Show(
            $Message,
            'FinanceApp - staging',
            [System.Windows.MessageBoxButton]::OK,
            [System.Windows.MessageBoxImage]::Error
        ) | Out-Null
    }
    catch {
        Write-Error $Message
    }
}

try {
    Write-LauncherLog 'Launcher iniciado.'

    if (-not (Test-Path -LiteralPath $desktopExecutable -PathType Leaf)) {
        throw "Aplicativo publicado nao encontrado em: $desktopExecutable"
    }

    if (-not (Test-ApiHealth)) {
        $ssh = Get-Command ssh.exe -ErrorAction Stop
        $localForward = "127.0.0.1:5000:$RemoteApiEndpoint"
        $sshArguments = @(
            '-N',
            '-T',
            '-o', 'BatchMode=yes',
            '-o', 'ExitOnForwardFailure=yes',
            '-o', 'ServerAliveInterval=30',
            '-o', 'ServerAliveCountMax=3',
            '-L', $localForward,
            $SshHost
        )

        Write-LauncherLog "Iniciando tunel SSH via alias '$SshHost'."
        $startedTunnel = Start-Process -FilePath $ssh.Source -ArgumentList $sshArguments -WindowStyle Hidden -PassThru

        $deadline = [DateTime]::UtcNow.AddSeconds($StartupTimeoutSeconds)
        while ([DateTime]::UtcNow -lt $deadline) {
            if ($startedTunnel.HasExited) {
                throw "O tunel SSH terminou antes de disponibilizar $healthUri. Verifique o alias SSH e a chave configurada."
            }
            if (Test-ApiHealth) {
                break
            }
            Start-Sleep -Milliseconds 500
        }
    }

    if (-not (Test-ApiHealth)) {
        throw "A API nao ficou Healthy em $healthUri dentro de $StartupTimeoutSeconds segundos."
    }

    $env:Api__BaseUrl = $ApiBaseUrl
    Write-LauncherLog "Healthcheck aprovado; iniciando desktop com API em $ApiBaseUrl"
    Start-Process -FilePath $desktopExecutable -WorkingDirectory $publishDirectory | Out-Null
}
catch {
    if ($null -ne $startedTunnel -and -not $startedTunnel.HasExited) {
        Stop-Process -Id $startedTunnel.Id -Force -ErrorAction SilentlyContinue
    }

    $message = $_.Exception.Message
    Write-LauncherLog "ERRO: $message"
    Show-LauncherError "$message`n`nLog: $logPath"
    exit 1
}

