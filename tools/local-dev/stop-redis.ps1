<#
.SYNOPSIS
    Stops the NEXORA Garnet process (only that process).

.DESCRIPTION
    Uses the PID recorded by start-redis.ps1. When the PID file is missing or stale (e.g. Garnet was started in an
    earlier session), it falls back to the process listening on the NEXORA Redis port, but only if that process is
    garnet-server started with NEXORA's own config file (%LOCALAPPDATA%\Nexora\local-dev\garnet.conf). Nothing else
    is ever stopped.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'common.ps1')

$pidFile = Join-Path $NexoraStateDir 'garnet.pid'
$configFile = Join-Path $NexoraStateDir 'garnet.conf'

# A garnet-server process started with NEXORA's config file, or $null.
function Get-NexoraGarnetProcess([int] $ProcessId) {
    $process = Get-CimInstance Win32_Process -Filter "ProcessId = $ProcessId" -ErrorAction SilentlyContinue
    if ($process -and $process.Name -eq 'garnet-server.exe' -and "$($process.CommandLine)".IndexOf($configFile, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $process }
    return $null
}

$candidates = @()
if (Test-Path $pidFile) { $candidates += [int] (Get-Content $pidFile -Raw).Trim() }
$listener = Get-NetTCPConnection -State Listen -LocalPort $NexoraRedisPort -ErrorAction SilentlyContinue | Select-Object -First 1
if ($listener) { $candidates += [int] $listener.OwningProcess }

$target = $candidates | Select-Object -Unique | Where-Object { Get-NexoraGarnetProcess $_ } | Select-Object -First 1
if ($target) {
    Stop-Process -Id $target -Confirm:$false
    Write-NexoraOk "Garnet (PID $target) stopped"
}
elseif ($listener) {
    Write-NexoraWarn "Port $NexoraRedisPort is held by PID $($listener.OwningProcess), which is not the NEXORA Garnet; nothing stopped."
}
else {
    Write-NexoraWarn 'NEXORA Garnet is not running; nothing to stop.'
}
if (Test-Path $pidFile) { Remove-Item $pidFile -Confirm:$false }
