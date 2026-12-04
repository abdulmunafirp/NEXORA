<#
.SYNOPSIS
    Phase 0 runtime regression (P1-P6, R1-R5) plus guards for the fixed findings F8, F9 and F11.
    Dot-sourced by Invoke-RuntimeTests.ps1. R1 and R4 stop and restart NEXORA local services and run only
    when -IncludeOutageTests is passed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$items = "$SampleUrl/api/v1/sample-items"
$gatewayItems = "$GatewayUrl/api/v1/sample-items"

Write-Host "`n[P] Happy path" -ForegroundColor Cyan

Invoke-TestCase 'P1' 'Startup migrations applied and seed data present exactly once' {
    Assert-True ((Get-SqlScalar 'select migration_id from __ef_migrations_history;') -match 'InitialCreate') 'InitialCreate migration'
    Assert-Equal 1 (Get-SqlScalar "select count(*) from sample.sample_items where name = 'Platform foundation check';") 'seed rows'
    Assert-Equal 1 (Get-SqlScalar "select count(*) from information_schema.schemata where schema_name = 'wolverine';") 'wolverine schema'
}

Invoke-TestCase 'P2' 'Readiness: service and gateway healthy with all dependencies' {
    $r = Invoke-Api GET "$SampleUrl/health/ready" -NoAuth
    Assert-Equal 200 $r.Code 'service readiness'
    foreach ($check in 'postgresql', 'rabbitmq', 'redis') {
        Assert-Equal 'Healthy' (@($r.Json.checks) | Where-Object { $_.name -eq $check }).status "$check check"
    }
    Assert-Equal 200 (Invoke-Api GET "$GatewayUrl/health/ready" -NoAuth).Code 'gateway readiness'
}

Invoke-TestCase 'P3' 'REST through the gateway: envelope, correlation id, status codes' {
    $r = Invoke-Api POST $gatewayItems (New-SampleItemBody "RT P3 $([guid]::NewGuid().ToString('N').Substring(0,8))") @{ 'X-Correlation-ID' = 'rt-p3' }
    Assert-Equal 201 $r.Code 'create'
    Assert-Equal 'rt-p3' $r.Corr 'correlation id echoed'
    Assert-Equal $true $r.Json.success 'envelope success'
    $get = Invoke-Api GET "$gatewayItems/$($r.Json.data.id)"
    Assert-Equal 200 $get.Code 'get by id'
    Assert-Equal 400 (Invoke-Api POST $gatewayItems '{"name":""}').Code 'validation'
    Assert-Equal 404 (Invoke-Api GET "$gatewayItems/$([guid]::NewGuid())").Code 'not found'
    Assert-Equal 409 (Invoke-Api POST $gatewayItems (New-SampleItemBody $r.Json.data.name)).Code 'duplicate name'
}

Invoke-TestCase 'F9' 'Empty error responses carry the envelope; 401 has a Bearer challenge' {
    foreach ($url in $gatewayItems, $items) {
        $r = Invoke-Api GET $url -NoAuth
        Assert-Equal 401 $r.Code "401 at $url"
        Assert-Equal 'UNAUTHENTICATED' $r.Json.errors[0].code "envelope at $url (IdentityAndAuthentication.md §1.7)"
        Assert-True ($r.Head -match '(?im)^WWW-Authenticate:\s*Bearer') "challenge header at $url"
    }
    Assert-Equal 'not_found' (Invoke-Api GET "$GatewayUrl/api/v1/no-such-route").Json.errors[0].code 'unknown gateway route'
}

Invoke-TestCase 'F11' 'Business errors are not retried (fast 400/404/409)' {
    Invoke-Api POST $items '{"name":""}' | Out-Null   # warm up handler code generation
    foreach ($case in @(@{ M = 'POST'; U = $items; B = '{"name":""}'; C = 400 }, @{ M = 'GET'; U = "$items/$([guid]::NewGuid())"; B = $null; C = 404 })) {
        $r = Invoke-Api $case.M $case.U $case.B
        Assert-Equal $case.C $r.Code 'status'
        Assert-True ($r.Ms -lt 1000) "$($case.C) answered in $($r.Ms) ms (retries would add ~1.6 s)"
    }
}

Invoke-TestCase 'F12' 'Expected business errors are logged once at Information, never as Error or 500' {
    $cases = @(
        @{ M = 'POST'; U = $items; B = '{"name":""}'; C = 400; E = 'NotEmptyValidator' },
        @{ M = 'GET'; U = "$items/$([guid]::NewGuid())"; B = $null; C = 404; E = 'not_found' },
        @{ M = 'POST'; U = $items; B = (New-SampleItemBody 'Platform foundation check'); C = 409; E = 'sample.name_duplicate' })
    foreach ($case in $cases) {
        $corr = "rt-f12-$($case.C)-$([guid]::NewGuid().ToString('N').Substring(0,8))"
        Assert-Equal $case.C (Invoke-Api $case.M $case.U $case.B @{ 'X-Correlation-ID' = $corr }).Code "status for $corr"
        Start-Sleep -Milliseconds 500
        $lines = @(Get-ServiceLog 'sample' | Where-Object { $_ -like "*$corr*" })
        Assert-True ($lines.Count -ge 2) "log lines for $corr ($($lines.Count))"
        Assert-Equal 0 @($lines | Where-Object { $_ -match '"@l":"(Error|Fatal|Warning)"' }).Count "Error/Warning lines for $($case.C)"
        Assert-Equal 1 @($lines | Where-Object { $_ -match "rejected with $($case.C) \(\\?`"?$([regex]::Escape($case.E))\\?`"?\)" }).Count "single 'rejected' line for $($case.C)"
        Assert-True ([bool]($lines | Where-Object { $_ -match "responded $($case.C) in" })) "request log shows $($case.C)"
        Assert-Equal 0 @($lines | Where-Object { $_ -match 'Invocation of .* failed|responded 500' }).Count "no Wolverine invocation error / 500 for $($case.C)"
    }
}

Invoke-TestCase 'P4' 'Outbox -> RabbitMQ -> inbox round trip acknowledges the item' {
    $item = New-SampleItem "RT P4 $([guid]::NewGuid().ToString('N').Substring(0,8))" 'rt-p4-corr'
    Wait-Until { (Get-ItemStatus $item) -eq 'Acknowledged' } 30 'acknowledgement'
    $receivedAt = Get-SqlScalar "select received_at from wolverine.wolverine_incoming_envelopes where encode(body,'escape') like '%$item%';"
    Assert-True ($receivedAt -like 'rabbitmq://queue/*') "received via RabbitMQ ($receivedAt)"
    Assert-Equal 0 (Get-SqlScalar 'select count(*) from wolverine.wolverine_outgoing_envelopes;') 'outbox drained'
    $script:P4Item = $item
}

Invoke-TestCase 'F8' 'Integration events carry the request correlation id' {
    $body = Get-SqlScalar "select encode(body,'escape') from wolverine.wolverine_incoming_envelopes where encode(body,'escape') like '%$script:P4Item%';"
    Assert-True ($body -match '"correlationId":"rt-p4-corr"') 'event correlationId'
}

Invoke-TestCase 'P5' 'gRPC GetSampleItem: found, NotFound, InvalidArgument, Unauthenticated' {
    $tokenFile = Join-Path $TestRunDir 'token.txt'
    Set-Content -Path $tokenFile -Value $Token -NoNewline
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- $tokenFile $script:P4Item 2>&1 | Out-String
    $ErrorActionPreference = $prev
    Assert-True ($out -match "existing=OK:$script:P4Item") "existing item ($out)"
    Assert-True ($out -match 'unknown=NotFound') 'unknown id'
    Assert-True ($out -match 'invalid=InvalidArgument') 'invalid id'
    Assert-True ($out -match 'anonymous=Unauthenticated') 'no token'
}

Invoke-TestCase 'P6' 'RabbitMQ topology: fanout exchange, bound service queue with consumer, no native DLX' {
    $exchange = Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $EventExchange)"
    Assert-Equal 'fanout' $exchange.type 'exchange type'
    $queue = Invoke-Mq GET "/queues/nexora/$(ConvertTo-UriPart $EventQueue)"
    Assert-True ($queue.consumers -ge 1) 'queue has a consumer'
    Assert-True ($null -eq $queue.arguments.'x-dead-letter-exchange') 'no native dead-letter exchange (database dead-letter storage)'
    $bindings = Invoke-Mq GET "/exchanges/nexora/$(ConvertTo-UriPart $EventExchange)/bindings/source"
    Assert-True ([bool](@($bindings) | Where-Object { $_.destination -eq $EventQueue })) 'queue bound to exchange'
}

Write-Host "`n[R] Resilience" -ForegroundColor Cyan

Invoke-TestCase 'R2' 'Duplicate delivery rejected by inbox (same id) and handler (same EventId)' {
    New-CaptureQueue 'rt-capture-r2'
    $item = New-SampleItem "RT R2 $([guid]::NewGuid().ToString('N').Substring(0,8))"
    Wait-Until { (Get-ItemStatus $item) -eq 'Acknowledged' } 30 'acknowledgement'
    $msg = Get-CapturedMessage 'rt-capture-r2' $item
    Remove-CaptureQueue 'rt-capture-r2'
    Send-ToEventQueue $msg
    Send-ToEventQueue $msg ([guid]::NewGuid().ToString())
    Start-Sleep -Seconds 4
    Assert-Equal 1 (Get-ProcessedCount (Get-EventIdForItem $item)) 'processed-event rows'
}

Invoke-TestCase 'R3' 'Unprocessable (malformed) message is dead-lettered without blocking later messages' {
    New-CaptureQueue 'rt-capture-r3'
    $item = New-SampleItem "RT R3 template $([guid]::NewGuid().ToString('N').Substring(0,8))"
    Wait-Until { $script:R3Msg = Get-CapturedMessage 'rt-capture-r3' $item; $null -ne $script:R3Msg } 20 'template message'
    Remove-CaptureQueue 'rt-capture-r3'
    $poisonId = [guid]::NewGuid().ToString()
    Send-ToEventQueue $script:R3Msg $poisonId '{"itemId":"not-a-guid","eventId":1, broken'
    Wait-Until { (Get-SqlScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$poisonId';") -eq '1' } 60 'malformed message in dead-letter storage'
    $type = Get-SqlScalar "select exception_type from wolverine.wolverine_dead_letters where id = '$poisonId';"
    Assert-True ($type -match 'Json') "exception type ($type)"
    $next = New-SampleItem "RT R3 after poison $([guid]::NewGuid().ToString('N').Substring(0,8))"
    Wait-Until { (Get-ItemStatus $next) -eq 'Acknowledged' } 30 'next message processed'
    Assert-Equal 200 (Invoke-Api GET "$SampleUrl/health/ready" -NoAuth).Code 'service healthy'
    Invoke-Sql "delete from wolverine.wolverine_dead_letters where id = '$poisonId';" | Out-Null
}

Invoke-TestCase 'R5' 'Gateway rate limiting: burst of 30 -> 20 allowed, 10 rejected with 429 envelope' {
    Start-Sleep -Seconds 2
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $Token)
    $tasks = 1..30 | ForEach-Object { $client.GetAsync("$gatewayItems`?page=1&pageSize=1") }
    [Threading.Tasks.Task]::WaitAll($tasks)
    $codes = $tasks | ForEach-Object { [int]$_.Result.StatusCode }
    Assert-Equal 20 @($codes | Where-Object { $_ -eq 200 }).Count "allowed ($($codes -join ','))"
    Assert-Equal 10 @($codes | Where-Object { $_ -eq 429 }).Count 'rejected'
    $limited = $tasks | Where-Object { [int]$_.Result.StatusCode -eq 429 } | Select-Object -First 1
    Assert-True ($limited.Result.Content.ReadAsStringAsync().Result -match '"RATE_LIMITED"') '429 envelope'
    Start-Sleep -Seconds 2
    Assert-Equal 200 ([int]$client.GetAsync("$gatewayItems`?page=1&pageSize=1").Result.StatusCode) 'allowed after the window'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'R1' 'Outbox recovery after a broker outage' {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\stop-rabbitmq.ps1') | Out-Null
        try {
            Start-Sleep -Seconds 3
            $item = New-SampleItem "RT R1 $([guid]::NewGuid().ToString('N').Substring(0,8))"
            Wait-Until { [int](Get-SqlScalar 'select count(*) from wolverine.wolverine_outgoing_envelopes;') -ge 1 } 20 'event waiting in the outbox'
            Assert-Equal 'Created' (Get-ItemStatus $item) 'not acknowledged while broker is down'
        }
        finally { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\start-rabbitmq.ps1') | Out-Null }
        Wait-Until { (Get-ItemStatus $item) -eq 'Acknowledged' } 120 'delivery after broker restart'
        Assert-Equal 0 (Get-SqlScalar 'select count(*) from wolverine.wolverine_outgoing_envelopes;') 'outbox drained'
    }

    Invoke-TestCase 'R4' 'Readiness reports a failed dependency and recovers' {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\stop-redis.ps1') | Out-Null
        try {
            Start-Sleep -Seconds 2
            $r = Invoke-Api GET "$SampleUrl/health/ready" -NoAuth
            Assert-Equal 503 $r.Code 'readiness with Redis down'
            Assert-Equal 'Unhealthy' (@($r.Json.checks) | Where-Object { $_.name -eq 'redis' }).status 'redis check'
            Assert-Equal 200 (Invoke-Api GET "$SampleUrl/health/live" -NoAuth).Code 'liveness'
        }
        finally { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\start-redis.ps1') | Out-Null }
        Wait-Until { (Invoke-Api GET "$SampleUrl/health/ready" -NoAuth).Code -eq 200 } 30 'readiness recovery'
        # Redis restarts empty: the next permission check goes to User Administration, whose Redis client reconnects first.
        # Leave the stack recovered for the next suite: an authorised request must succeed again.
        Wait-Until { (Invoke-Api GET "$SampleUrl/api/v1/sample-items").Code -eq 200 } 60 'authorised request after the Redis restart'
    }
}
