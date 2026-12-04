<#
.SYNOPSIS
    Runs rabbitmqctl against the NEXORA RabbitMQ node only.

.EXAMPLE
    tools\local-dev\rabbitmqctl.ps1 list_queues -p nexora name messages consumers

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'common.ps1')

$result = Invoke-NexoraRabbitCtl ([string[]] $args)
Write-Output $result.Output
exit $result.ExitCode
