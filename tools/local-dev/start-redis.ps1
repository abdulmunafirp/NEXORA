<#
.SYNOPSIS
    Starts Garnet (Redis-protocol cache) for NEXORA local development on 127.0.0.1:6379.

.DESCRIPTION
    Garnet is installed as a user-level .NET tool (dotnet tool install -g garnet-server).
    It runs as a background user process with password authentication, loopback only.
    The password is generated once and stored in %LOCALAPPDATA%\Nexora\local-dev\credentials.json;
    the Garnet config file holding it lives in the same folder (outside the repository).
    The cache is never the system of record, so no persistence is configured.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
param([string] $MemorySize = '256m')

. (Join-Path $PSScriptRoot 'common.ps1')

$garnet = Join-Path $env:USERPROFILE '.dotnet\tools\garnet-server.exe'
if (-not (Test-Path $garnet)) {
    Write-NexoraStep 'Installing Garnet (user-level .NET tool)'
    dotnet tool install -g garnet-server
    if ($LASTEXITCODE -ne 0) { throw 'Garnet install failed.' }
}

$pidFile = Join-Path $NexoraStateDir 'garnet.pid'
if (Test-NexoraPortInUse $NexoraRedisPort) {
    $owner = Get-NexoraPortOwner $NexoraRedisPort
    if ($owner -match '^garnet-server') {
        # Record the running instance so stop-redis.ps1 (and the runtime outage tests) can stop it.
        Initialize-NexoraStateDir
        Set-Content -Path $pidFile -Value (Get-NetTCPConnection -State Listen -LocalPort $NexoraRedisPort | Select-Object -First 1).OwningProcess
        Write-NexoraOk "Garnet is already running: $owner"
        return
    }
    throw "Port $NexoraRedisPort is in use by $owner. Nothing was started."
}

Initialize-NexoraStateDir
$password = Get-NexoraCredential 'RedisPassword' -Create
$configFile = Join-Path $NexoraStateDir 'garnet.conf'
@{
    Port               = $NexoraRedisPort
    Address            = '127.0.0.1'
    AuthenticationMode = 'Password'
    Password           = $password
    MemorySize         = $MemorySize
} | ConvertTo-Json | Set-Content -Path $configFile -Encoding utf8

Write-NexoraStep "Starting Garnet on 127.0.0.1:$NexoraRedisPort"
$log = Join-Path $NexoraStateDir 'garnet.log'
# Started through a shell-executed cmd (which redirects the log itself) so Garnet inherits no handles from the
# caller. With Start-Process -RedirectStandardOutput, Garnet inherited the caller's output pipe and anyone
# capturing this script's output (e.g. '| Out-Null') waited until Garnet exited.
Start-Process -FilePath 'cmd.exe' -WindowStyle Hidden `
    -ArgumentList '/c', "`"`"$garnet`" --config-import-path `"$configFile`" > `"$log`" 2>&1`"" | Out-Null

if (-not (Wait-NexoraPort $NexoraRedisPort 30)) { throw "Garnet did not open port $NexoraRedisPort. See $log." }
$garnetPid = (Get-NetTCPConnection -State Listen -LocalPort $NexoraRedisPort | Select-Object -First 1).OwningProcess
Set-Content -Path $pidFile -Value $garnetPid
Write-NexoraOk "Garnet running (PID $garnetPid); stop with tools\local-dev\stop-redis.ps1"
