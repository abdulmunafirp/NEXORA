<#
.SYNOPSIS
    Stops start-all.bat early when NEXORA services are already running from this repository.

.DESCRIPTION
    A running service locks the DLLs in its bin folder, so the backend build would fail with many
    MSB3021 / MSB3027 "being used by another process" errors. The runtime tests
    (tests\runtime\Invoke-RuntimeTests.ps1) start the services from the same folders and ports.
    Read-only: never stops a process. Exit code 0 = free, 1 = something is running.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>
. "$PSScriptRoot\common.ps1"

$tests = @(Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe' OR Name = 'pwsh.exe'" |
    Where-Object { $_.CommandLine -match '-File\s+\S*Invoke-RuntimeTests\.ps1' })
# The path of a process started as administrator is not readable from a normal prompt: count it by name.
$services = @(Get-Process -Name 'Nexora.*' -ErrorAction SilentlyContinue |
    Where-Object { -not $_.Path -or $_.Path.StartsWith("$NexoraApiRoot\", [StringComparison]::OrdinalIgnoreCase) })

if ($tests.Count -eq 0 -and $services.Count -eq 0) { exit 0 }

if ($services.Count -gt 0) {
    Write-NexoraWarn 'NEXORA services are already running; they lock the files the build has to replace:'
    $services | Sort-Object ProcessName | ForEach-Object { Write-NexoraWarn "  $($_.ProcessName) (PID $($_.Id))" }
}
if ($tests.Count -gt 0) {
    Write-NexoraWarn "The runtime tests are running (PID $($tests.ProcessId -join ', ')). Wait until they finish, then run start-all.bat again."
}
else {
    Write-NexoraWarn 'Run tools\local-dev\stop-all.bat first, then start-all.bat again.'
}
exit 1
