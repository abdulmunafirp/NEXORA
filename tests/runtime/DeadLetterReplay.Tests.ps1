<#
.SYNOPSIS
    F7 runtime tests: dead-letter storage and replay of failed integration events through the real
    RabbitMQ -> inbox -> handler -> dead-letter -> replay path. Dot-sourced by Invoke-RuntimeTests.ps1.

    Failures are injected by revoking INSERT on sample.processed_integration_events (the consumer's
    idempotency table), which makes every handler attempt throw until the grant is restored.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$admin = "$SampleUrl/api/v1/admin/dead-letters"
$runTag = [guid]::NewGuid().ToString("N").Substring(0, 8)   # unique item names per run (names are unique in the domain)

function Wait-DeadLetter([string] $ItemId, [int] $TimeoutSeconds = 90) {
    Wait-Until { [bool](Get-DeadLetterIdForItem $ItemId) } $TimeoutSeconds "dead letter for item $ItemId"
    return Get-DeadLetterIdForItem $ItemId
}

function Wait-Acknowledged([string] $ItemId, [int] $TimeoutSeconds = 60) {
    Wait-Until { (Get-ItemStatus $ItemId) -eq 'Acknowledged' } $TimeoutSeconds "item $ItemId to be Acknowledged"
}

Write-Host "`n[F7] Dead-letter replay" -ForegroundColor Cyan
$state = @{}

Invoke-TestCase 'F7-01' 'Failed event is dead-lettered to database storage with its original id; inbox row removed' {
    New-CaptureQueue 'rt-capture-f7'
    Set-ConsumerFailure $true
    try {
        $state.ItemA = New-SampleItem "RT F7 original-id replay $runTag" 'rt-f7-corr-a'
        $state.DlA = Wait-DeadLetter $state.ItemA
    }
    finally { Set-ConsumerFailure $false }
    $row = Invoke-Sql "select exception_type from wolverine.wolverine_dead_letters where id = '$($state.DlA)';" -Scalar
    Assert-True (($row | Out-String) -match 'DbUpdateException') 'dead letter records the handler exception'
    Assert-Equal 0 (Get-SqlScalar "select count(*) from wolverine.wolverine_incoming_envelopes where id = '$($state.DlA)';") 'inbox row for the dead-lettered id'
    Assert-Equal 'Created' (Get-ItemStatus $state.ItemA) 'item status after permanent failure'
    $consumerErrors = @(Get-ServiceLog 'sample' | Where-Object { $_ -match '"@l":"Error"' -and $_ -like "*Failed to process message*$($state.DlA)*" }).Count
    Assert-True ($consumerErrors -ge 1) "real consumer failures are still logged at Error (F12 must not hide them; found $consumerErrors)"
    $state.MsgA = Get-CapturedMessage 'rt-capture-f7' $state.ItemA
    Assert-True ($null -ne $state.MsgA) 'raw RabbitMQ message captured'
    Assert-Equal $state.MsgA.properties.message_id $state.DlA 'dead-letter id equals the RabbitMQ message id'
}

Invoke-TestCase 'F7-02' 'Dead-letter list endpoint shows the failure (authorized)' {
    $r = Invoke-Api GET $admin
    Assert-Equal 200 $r.Code 'list status'
    $entry = @($r.Json.data) | Where-Object { $_.id -eq $state.DlA }
    Assert-True ($null -ne $entry) 'dead letter listed'
    Assert-Equal $false $entry.replayPending 'replay not pending yet'
}

Invoke-TestCase 'F7-03' 'Replay endpoints require authentication (401 envelope)' {
    $r = Invoke-Api POST "$admin/$($state.DlA)/replay" -NoAuth
    Assert-Equal 401 $r.Code 'unauthenticated replay'
    Assert-Equal 'UNAUTHENTICATED' $r.Json.errors[0].code 'envelope error code'
}

Invoke-TestCase 'F7-04' 'Replay with the ORIGINAL message id is processed and acknowledged' {
    $r = Invoke-Api POST "$admin/$($state.DlA)/replay"
    Assert-Equal 202 $r.Code "replay request: $($r.Body)"
    Wait-Acknowledged $state.ItemA
    Assert-Equal 'Handled' (Get-SqlScalar "select status from wolverine.wolverine_incoming_envelopes where id = '$($state.DlA)';") 'inbox row with the original id'
    Assert-Equal 0 (Get-SqlScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$($state.DlA)';") 'dead letter removed'
    Assert-Equal 1 (Get-SqlScalar "select replay_count from wolverine.wolverine_dead_letter_history where id = '$($state.DlA)';") 'replay_count'
    $state.EventA = Get-EventIdForItem $state.ItemA
    Assert-Equal 1 (Get-ProcessedCount $state.EventA) 'processed-event rows'
}

Invoke-TestCase 'F7-05' 'Correlation id and message metadata are preserved through dead-letter and replay' {
    $body = Get-SqlScalar "select encode(body, 'escape') from wolverine.wolverine_incoming_envelopes where id = '$($state.DlA)';"
    Assert-True ($body -match '"correlationId":"rt-f7-corr-a"') 'event correlationId preserved'
    Assert-True ($body -match [regex]::Escape($state.DlA)) 'envelope id preserved in the stored envelope'
    Assert-True ($body -match 'nexora-sample') 'source header preserved'
}

Invoke-TestCase 'F7-06' 'Replaying an already replayed message is refused (404) and nothing is reprocessed' {
    $r = Invoke-Api POST "$admin/$($state.DlA)/replay"
    Assert-Equal 404 $r.Code 'second replay after success'
    Assert-Equal 'dead_letter.not_found' $r.Json.errors[0].code 'error code'
    Assert-Equal 1 (Get-ProcessedCount $state.EventA) 'processed-event rows unchanged'
}

Invoke-TestCase 'F7-07' 'Genuine duplicates are still rejected (same id by the inbox, same EventId by the handler)' {
    Send-ToEventQueue $state.MsgA
    Send-ToEventQueue $state.MsgA ([guid]::NewGuid().ToString())
    # Wait until both duplicates have actually been seen, then assert nothing was processed twice.
    Wait-Until { [bool](Get-ServiceLog 'sample' | Select-String -SimpleMatch "Discarding a duplicate delivery of envelope $($state.DlA)") } 30 'inbox to discard the same-id duplicate'
    Wait-Until { @(Get-ServiceLog 'sample' | Select-String -SimpleMatch "$($state.EventA) was already processed").Count -ge 1 } 30 'handler to skip the same-EventId duplicate'
    Assert-Equal 1 (Get-ProcessedCount $state.EventA) 'processed-event rows after duplicates'
    Assert-Equal 0 (Get-SqlScalar "select count(*) from wolverine.wolverine_dead_letters where encode(body,'escape') like '%$($state.ItemA)%';") 'no new dead letters'
}

Invoke-TestCase 'F7-08' 'Concurrent replay requests: exactly one is accepted and the event is processed once' {
    Set-ConsumerFailure $true
    try {
        $item = New-SampleItem "RT F7 concurrent replay $runTag" 'rt-f7-corr-b'
        $dl = Wait-DeadLetter $item
    }
    finally { Set-ConsumerFailure $false }
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $Token)
    $tasks = 1..8 | ForEach-Object { $client.PostAsync("$admin/$dl/replay", (New-Object System.Net.Http.StringContent(''))) }
    [Threading.Tasks.Task]::WaitAll($tasks)
    $codes = $tasks | ForEach-Object { [int]$_.Result.StatusCode }
    Assert-Equal 1 @($codes | Where-Object { $_ -eq 202 }).Count "accepted requests (codes: $($codes -join ','))"
    Assert-Equal 0 @($codes | Where-Object { $_ -notin 202, 409, 404 }).Count "unexpected codes ($($codes -join ','))"
    Wait-Acknowledged $item
    Start-Sleep -Seconds 3
    Assert-Equal 1 (Get-ProcessedCount (Get-EventIdForItem $item)) 'processed-event rows'
    Assert-Equal 1 (Get-SqlScalar "select count(*) from wolverine.wolverine_incoming_envelopes where id = '$dl';") 'inbox rows for the id'
}

Invoke-TestCase 'F7-09' 'A replay that fails again follows the retry and dead-letter policy; a later replay succeeds' {
    Set-ConsumerFailure $true
    try {
        $item = New-SampleItem "RT F7 replay fails again $runTag" 'rt-f7-corr-c'
        $dl = Wait-DeadLetter $item
        $since = (Get-ServiceLog 'sample').Count
        Assert-Equal 202 (Invoke-Api POST "$admin/$dl/replay").Code 'first replay request'
        Wait-Until { (Get-SqlScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$dl' and coalesce(replayable,false) = false;") -eq '1' } 120 'message to be dead-lettered again'
        $attempts = @(Get-ServiceLog 'sample' | Select-Object -Skip $since | Select-String -SimpleMatch "#$dl from").Count
        Assert-True ($attempts -ge 8) "replay went through the full retry policy (failed attempts logged: $attempts)"
        Assert-Equal 'Created' (Get-ItemStatus $item) 'item after failed replay'
        Assert-Equal 1 (Get-SqlScalar "select replay_count from wolverine.wolverine_dead_letter_history where id = '$dl';") 'replay_count after first replay'
    }
    finally { Set-ConsumerFailure $false }
    Assert-Equal 202 (Invoke-Api POST "$admin/$dl/replay").Code 'second replay request'
    Wait-Acknowledged $item
    Assert-Equal 2 (Get-SqlScalar "select replay_count from wolverine.wolverine_dead_letter_history where id = '$dl';") 'replay_count after second replay'
    Assert-Equal 1 (Get-ProcessedCount (Get-EventIdForItem $item)) 'processed-event rows'
}

Invoke-TestCase 'F7-10' 'Replay with a NEW message id is processed; a later original-id replay is skipped by the handler' {
    New-CaptureQueue 'rt-capture-f7'
    Set-ConsumerFailure $true
    try {
        $item = New-SampleItem "RT F7 new-id replay $runTag" 'rt-f7-corr-d'
        $dl = Wait-DeadLetter $item
    }
    finally { Set-ConsumerFailure $false }
    $msg = Get-CapturedMessage 'rt-capture-f7' $item
    Assert-True ($null -ne $msg) 'raw message captured'
    $newId = [guid]::NewGuid().ToString()
    Send-ToEventQueue $msg $newId
    Wait-Acknowledged $item
    $eventId = Get-EventIdForItem $item
    Assert-Equal 1 (Get-ProcessedCount $eventId) 'processed after new-id replay'
    Assert-Equal 202 (Invoke-Api POST "$admin/$dl/replay").Code 'original-id replay request'
    # The durability agent moves the dead letter back to the inbox ('Incoming'), then recovery processes it on its
    # next polling cycle: wait for 'Handled' before asserting, otherwise the duplicate check proves nothing.
    Wait-Until { (Get-SqlScalar "select status from wolverine.wolverine_incoming_envelopes where id = '$dl';") -eq 'Handled' } 60 'original-id replay to be handled'
    Assert-Equal 0 (Get-SqlScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$dl';") 'dead letter moved'
    Assert-Equal 1 (Get-ProcessedCount $eventId) 'business duplicate prevented by the handler'
    Assert-True ([bool](Get-ServiceLog 'sample' | Select-String -SimpleMatch "$eventId was already processed")) 'handler logged the skipped duplicate'
}

Invoke-TestCase 'F7-11' 'Unknown dead-letter id returns 404 envelope' {
    $r = Invoke-Api POST "$admin/$([guid]::NewGuid())/replay"
    Assert-Equal 404 $r.Code 'unknown id'
    Assert-Equal 'dead_letter.not_found' $r.Json.errors[0].code 'error code'
}

Remove-CaptureQueue 'rt-capture-f7'
