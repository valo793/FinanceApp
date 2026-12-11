<#
.SYNOPSIS
  Local PostgreSQL used only to rehearse migrations and run integration tests.
.DESCRIPTION
  Portable binaries and data live in %USERPROFILE%\FinanceApp-devdb, outside OneDrive and the
  repository. It listens on 127.0.0.1:55432, installs no service and needs no administrator.
  Download the zip from https://www.enterprisedb.com/download-postgresql-binaries and extract
  it so that %USERPROFILE%\FinanceApp-devdb\pgsql\bin exists.
.EXAMPLE
  pwsh tools/devdb/devdb.ps1 start
#>
param(
    [Parameter(Mandatory)]
    [ValidateSet('start', 'stop', 'status', 'reset')]
    [string]$Action
)

$ErrorActionPreference = 'Stop'
$root = Join-Path $env:USERPROFILE 'FinanceApp-devdb'
$bin = Join-Path $root 'pgsql\bin'
$data = Join-Path $root 'data'
$log = Join-Path $root 'postgres.log'
$port = 55432

if (-not (Test-Path (Join-Path $bin 'pg_ctl.exe'))) {
    throw "PostgreSQL binaries not found in $bin."
}

function Test-DevDb {
    & "$bin\pg_isready.exe" -h 127.0.0.1 -p $port -q
    return $LASTEXITCODE -eq 0
}

function Start-DevDb {
    if (Test-DevDb) { return }
    if (-not (Test-Path (Join-Path $data 'PG_VERSION'))) {
        & "$bin\initdb.exe" -D $data -U postgres -A trust -E UTF8 --locale=C | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'initdb failed.' }
    }
    Start-Process -FilePath "$bin\pg_ctl.exe" -WindowStyle Hidden -ArgumentList @(
        'start', '-D', "`"$data`"", '-l', "`"$log`"", '-o', "`"-p $port -c listen_addresses=127.0.0.1`"")
    foreach ($attempt in 1..60) {
        if (Test-DevDb) { return }
        Start-Sleep -Milliseconds 500
    }
    throw "PostgreSQL did not start. See $log."
}

function Stop-DevDb {
    if (Test-DevDb) { & "$bin\pg_ctl.exe" stop -D $data -m fast | Out-Null }
}

switch ($Action) {
    'start' { Start-DevDb }
    'stop' { Stop-DevDb }
    'reset' {
        Stop-DevDb
        if (Test-Path $data) { Remove-Item $data -Recurse -Force }
        Start-DevDb
    }
}

if (Test-DevDb) { "running on 127.0.0.1:$port (user postgres, no password)" } else { 'stopped' }
