<#
.SYNOPSIS
    Stops the NEXORA RabbitMQ node and its private epmd (port 4370).

.DESCRIPTION
    Talks only to node nexora@localhost through the private epmd. The Lighthouse Nexus
    'RabbitMQ' service and the shared epmd on 4369 are never touched.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'common.ps1')

Write-NexoraStep "Stopping $NexoraRabbitNodeName"
$r = Invoke-NexoraRabbitCtl @('stop')
if ($r.ExitCode -eq 0) { Write-NexoraOk 'Node stopped' }
else { Write-NexoraWarn "Node was not running or did not answer: $($r.Output)" }

if (Test-NexoraPortInUse $NexoraEpmdPort) {
    # epmd.exe ships in the ERTS folder (erts-<version>\bin), not in <ERLANG_HOME>\bin.
    $epmd = Get-ChildItem (Get-NexoraErlangHome) -Directory -Filter 'erts-*' |
        Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'bin\epmd.exe' } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $epmd) { throw 'epmd.exe not found under the Erlang ERTS folder.' }
    Invoke-WithNexoraRabbitEnv {
        $ErrorActionPreference = 'Continue'
        & $epmd -port $script:NexoraEpmdPort -kill | Out-Null
    }
    if (Test-NexoraPortInUse $NexoraEpmdPort) { Write-NexoraWarn "Private epmd on port $NexoraEpmdPort is still running" }
    else { Write-NexoraOk "Private epmd on port $NexoraEpmdPort stopped" }
}
