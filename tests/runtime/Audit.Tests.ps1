<#
.SYNOPSIS
    Audit Service runtime tests (AuditTrail.md §2, Sprint 2 checkpoint C2). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    Exercises the live Audit Service (nexora_audit, nexora-audit queue) end to end:
    outbox -> RabbitMQ -> sequential consumer -> hash chain, database protection for the runtime and owner
    logins, tamper detection, redelivery, masking, query rules and the gateway route.

    Crafted AuditRecordedV1 messages are built from a real captured message (same Wolverine envelope) and sent
    straight to the Audit queue. Audit records are append-only, so test records stay in the local database;
    the tamper test restores the original value so the local chain verifies as Valid afterwards.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$auditDb = $NexoraAuditDatabase
$runTag = [guid]::NewGuid().ToString('N').Substring(0, 8)
$windowFrom = (Get-Date).ToUniversalTime().AddHours(-2).ToString('o')
$windowTo = (Get-Date).ToUniversalTime().AddHours(2).ToString('o')

function Get-AuditScalar([string] $Sql) { Get-SqlScalar $Sql $auditDb }

# Wolverine's tables in nexora_audit belong to the runtime role (the owner login has no rights on them by design).
function Get-WolverineScalar([string] $Sql) { ((Invoke-Sql $Sql -Scalar -Database $auditDb -Role $NexoraAuditAppRole) | Out-String).Trim() }

function Get-RecordCount([string] $Id) { [int](Get-AuditScalar "select count(*) from audit.audit_records where id = '$Id';") }

function Wait-AuditRecord([string] $Id, [int] $TimeoutSeconds = 30) {
    Wait-Until { (Get-RecordCount $Id) -ge 1 } $TimeoutSeconds "audit record $Id"
}

function Get-SearchUrl([string] $BaseUrl = $AuditUrl, [string] $Extra = '') {
    "$BaseUrl/api/v1/audit/records?from=$([uri]::EscapeDataString($windowFrom))&to=$([uri]::EscapeDataString($windowTo))$Extra"
}

# Builds a crafted AuditRecordedV1 payload from the captured template (new event id, current time by default).
function New-AuditPayload([hashtable] $Overrides) {
    $o = $script:AuditTemplate.Text | ConvertFrom-Json
    $o.eventId = [guid]::NewGuid().ToString()
    $o.occurredAt = (Get-Date).ToUniversalTime().ToString('o')
    $o.correlationId = "rt-audit-$runTag"
    $o.userId = 'rt-audit-user'
    foreach ($k in $Overrides.Keys) { $o.$k = $Overrides[$k] }
    return $o
}

function Send-AuditPayload($Payload, [string] $MessageId = ([guid]::NewGuid().ToString())) {
    Send-ToEventQueue $script:AuditTemplate $MessageId ($Payload | ConvertTo-Json -Compress -Depth 10) $AuditQueue
}

function Invoke-IntegrityCheck([string] $From = $windowFrom, [string] $To = $windowTo) {
    $r = Invoke-Api POST "$AuditUrl/api/v1/audit/integrity-check" (@{ from = $From; to = $To } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "integrity-check status ($($r.Body))"
    return $r.Json.data
}

Write-Host "`n[AU] Audit Service" -ForegroundColor Cyan
$audit = @{}

Invoke-TestCase 'AU-01' 'Startup: migration, monthly + default partitions, append-only triggers, least-privilege grants' {
    $month = (Get-Date).ToUniversalTime()
    $expected = 0..2 | ForEach-Object { $m = $month.AddMonths($_); 'audit_records_y{0:D4}m{1:D2}' -f $m.Year, $m.Month }
    $partitions = @(Invoke-Sql "select c.relname from pg_inherits i join pg_class c on c.oid=i.inhrelid join pg_class p on p.oid=i.inhparent where p.relname='audit_records';" -Scalar -Database $auditDb)
    foreach ($name in $expected + 'audit_records_default') { Assert-True ($partitions -contains $name) "partition $name exists (found: $($partitions -join ', '))" }
    $triggers = @(Invoke-Sql "select tgname from pg_trigger where not tgisinternal and tgrelid = 'audit.audit_records'::regclass;" -Scalar -Database $auditDb)
    Assert-True ($triggers -contains 'audit_records_append_only') 'row trigger on audit_records'
    Assert-True ($triggers -contains 'audit_records_no_truncate') 'truncate trigger on audit_records'
    $grants = (Invoke-Sql "select table_name||':'||string_agg(privilege_type, ',' order by privilege_type) from information_schema.role_table_grants where grantee='$NexoraAuditAppRole' and table_schema='audit' group by table_name order by 1;" -Scalar -Database $auditDb) -join ' '
    Assert-Equal 'audit_chain_checkpoints:SELECT audit_records:INSERT,SELECT processed_integration_events:INSERT,SELECT user_directory:INSERT,SELECT,UPDATE' $grants 'runtime role grants on the audit schema (user_directory: names upserted from user events, never deleted; next_step.md R3)'
    Assert-Equal 'f' (Get-AuditScalar "select has_schema_privilege('$NexoraAuditAppRole', 'audit', 'CREATE');") 'runtime role cannot create objects in the audit schema'
}

Invoke-TestCase 'AU-02' 'Query through the gateway: envelope, and the search is itself audited with correlation id and filters' {
    New-CaptureQueue 'rt-capture-audit' $AuditExchange
    $corr = "rt-au02-$runTag"
    $r = Invoke-Api GET (Get-SearchUrl $GatewayUrl '&category=Security') -Headers @{ 'X-Correlation-ID' = $corr }
    Assert-Equal 200 $r.Code "gateway search status ($($r.Body))"
    Assert-Equal $true $r.Json.success 'envelope success'
    Assert-Equal $corr $r.Corr 'correlation id echoed'
    Wait-Until { [int](Get-AuditScalar "select count(*) from audit.audit_records where correlation_id = '$corr' and action = 'audit.records.queried';") -eq 1 } 30 'audit.records.queried record'
    $row = Invoke-Sql "select category, outcome, user_id, metadata->>'category' from audit.audit_records where correlation_id = '$corr';" -Scalar -Database $auditDb
    Assert-Equal "Security|Succeeded|$AdminUserId|Security" ($row | Out-String).Trim() 'category, outcome, acting user (token sub) and filter metadata'
    Wait-Until { $script:AuditTemplate = @(Get-CapturedMessages 'rt-capture-audit') | Select-Object -First 1; $null -ne $script:AuditTemplate } 20 'captured AuditRecordedV1 template'
    Remove-CaptureQueue 'rt-capture-audit'
}

Invoke-TestCase 'AU-03' 'Records with outcomes Failed/Denied and previous/new values are stored and linked into the hash chain' {
    $failed = New-AuditPayload @{ category = 'Security'; action = 'auth.login.failed'; outcome = 'Failed'; summary = "RT failed login $runTag"; entityType = $null; entityId = $null; metadata = '{"usernameAttempted":"rt-user"}' }
    $denied = New-AuditPayload @{ category = 'Security'; action = 'authz.permission.denied'; outcome = 'Denied'; summary = "RT denial $runTag"; metadata = '{"requiredPermission":"audit.record.view"}' }
    $changed = New-AuditPayload @{ category = 'Organization'; action = 'admin.organization.updated'; outcome = 'Succeeded'; summary = "RT change $runTag"; entityType = 'OrganizationUnit'; entityId = "RT-$runTag"; previousValues = '{"name":"Old name"}'; newValues = '{"name":"New name","amount":1.50}' }
    foreach ($p in $failed, $denied, $changed) { Send-AuditPayload $p }
    foreach ($p in $failed, $denied, $changed) { Wait-AuditRecord $p.eventId }
    Assert-Equal 'Failed' (Get-AuditScalar "select outcome from audit.audit_records where id = '$($failed.eventId)';") 'failed outcome'
    Assert-Equal 'Denied' (Get-AuditScalar "select outcome from audit.audit_records where id = '$($denied.eventId)';") 'denied outcome'
    Assert-Equal 'Old name|New name|1.50' (Get-AuditScalar "select previous_values->>'name'||'|'||(new_values->>'name')||'|'||(new_values->>'amount') from audit.audit_records where id = '$($changed.eventId)';") 'previous/new values'
    Assert-Equal "rt-audit-$runTag" (Get-AuditScalar "select correlation_id from audit.audit_records where id = '$($changed.eventId)';") 'correlation id stored'
    $link = Get-AuditScalar "select (r.previous_hash = p.record_hash)::text from audit.audit_records r join audit.audit_records p on p.sequence_number = r.sequence_number - 1 where r.id = '$($changed.eventId)';"
    Assert-Equal 'true' $link 'previous_hash equals the preceding record''s record_hash'
    $audit.Changed = $changed.eventId
    $detail = Invoke-Api GET "$AuditUrl/api/v1/audit/records/$($changed.eventId)"
    Assert-Equal 200 $detail.Code 'detail status'
    Assert-Equal 'New name' $detail.Json.data.newValues.name 'detail returns values as JSON objects'
    Assert-Equal 64 $detail.Json.data.recordHash.Length 'detail includes the record hash'
}

Invoke-TestCase 'AU-04' 'No stored audit record contains a password, secret or token value (masked at publisher and consumer)' {
    $p = New-AuditPayload @{ action = 'admin.user.updated'; category = 'UserAdministration'; summary = "RT masking $runTag"; newValues = '{"password":"Pa55word!","clientSecret":"s3cr3t","profile":{"refreshToken":"rt-abc","name":"Ann"}}' }
    Send-AuditPayload $p
    Wait-AuditRecord $p.eventId
    Assert-Equal '***|***|***|Ann' (Get-AuditScalar "select (new_values->>'password')||'|'||(new_values->>'clientSecret')||'|'||(new_values#>>'{profile,refreshToken}')||'|'||(new_values#>>'{profile,name}') from audit.audit_records where id = '$($p.eventId)';") 'sensitive fields masked, others kept'
    # Walks every object at every depth of every stored JSON field and counts sensitive keys whose value is not "***".
    $unmasked = Get-AuditScalar @'
select count(*)
from audit.audit_records r
cross join lateral (values (r.previous_values), (r.new_values), (r.metadata)) as f(doc)
cross join lateral jsonb_path_query(f.doc, 'strict $.**') as node
cross join lateral jsonb_each(case when jsonb_typeof(node) = 'object' then node else '{}'::jsonb end) as e
where f.doc is not null
  and e.key ~* '(password|secret|token)'
  and e.value <> '"***"'::jsonb;
'@
    Assert-Equal 0 $unmasked 'stored sensitive properties with a value other than ***'
    $plain = [int](Get-AuditScalar "select count(*) from audit.audit_records where coalesce(new_values::text,'') || coalesce(previous_values::text,'') || coalesce(metadata::text,'') like '%Pa55word!%' or coalesce(new_values::text,'') like '%rt-abc%';")
    Assert-Equal 0 $plain 'the raw secret values appear nowhere'
}

Invoke-TestCase 'AU-05' 'Redelivering the same AuditRecordedV1 (same and new message id) does not create a second record' {
    $p = New-AuditPayload @{ action = 'admin.user.created'; category = 'UserAdministration'; summary = "RT redelivery $runTag" }
    $messageId = [guid]::NewGuid().ToString()
    Send-AuditPayload $p $messageId
    Wait-AuditRecord $p.eventId
    Send-AuditPayload $p $messageId                       # same message id: rejected by the inbox
    Send-AuditPayload $p ([guid]::NewGuid().ToString())   # new message id, same EventId: ignored by the handler
    Start-Sleep -Seconds 4
    Assert-Equal 1 (Get-RecordCount $p.eventId) 'records for the redelivered EventId'
    $dup = @(Get-ServiceLog 'audit' | Where-Object { $_ -like "*already stored; duplicate ignored*$($p.eventId)*" }).Count
    Assert-True ($dup -ge 1) 'handler logged the ignored duplicate'
}

Invoke-TestCase 'AU-06' 'Runtime role (nexora_audit_app): UPDATE, DELETE and TRUNCATE are refused (permission denied)' {
    foreach ($sql in "UPDATE audit.audit_records SET summary = 'x' WHERE id = '$($audit.Changed)';",
                     "DELETE FROM audit.audit_records WHERE id = '$($audit.Changed)';",
                     'TRUNCATE audit.audit_records;',
                     "UPDATE audit.audit_chain_checkpoints SET reason = 'Manual';") {
        $r = Invoke-Sql $sql -Database $auditDb -Role $NexoraAuditAppRole -AllowFailure
        Assert-True ($r.Code -ne 0) "runtime role must fail: $sql"
        Assert-True ($r.Output -match 'permission denied') "permission denied for: $sql ($($r.Output))"
    }
    Assert-Equal 1 (Get-RecordCount $audit.Changed) 'record still present'
}

Invoke-TestCase 'AU-07' 'Owner role: direct UPDATE, DELETE and TRUNCATE are blocked by the append-only trigger' {
    foreach ($sql in "UPDATE audit.audit_records SET summary = 'x' WHERE id = '$($audit.Changed)';",
                     "DELETE FROM audit.audit_records WHERE id = '$($audit.Changed)';",
                     'TRUNCATE audit.audit_records;') {
        $r = Invoke-Sql $sql -Database $auditDb -AllowFailure
        Assert-True ($r.Code -ne 0) "owner must fail: $sql"
        Assert-True ($r.Output -match 'append-only') "append-only trigger message for: $sql ($($r.Output))"
    }
    Assert-Equal "RT change $runTag" (Get-AuditScalar "select summary from audit.audit_records where id = '$($audit.Changed)';") 'record unchanged'
}

Invoke-TestCase 'AU-08' 'Tampering (owner disables the trigger and edits a record) is reported with the first broken sequence number' {
    $before = Invoke-IntegrityCheck
    Assert-Equal 'Valid' $before.status "chain valid before tampering ($($before.reason))"
    $seq = Get-AuditScalar "select sequence_number from audit.audit_records where id = '$($audit.Changed)';"
    $original = Get-AuditScalar "select summary from audit.audit_records where id = '$($audit.Changed)';"
    $tamper = "BEGIN; ALTER TABLE audit.audit_records DISABLE TRIGGER audit_records_append_only; UPDATE audit.audit_records SET summary = 'TAMPERED' WHERE id = '$($audit.Changed)'; ALTER TABLE audit.audit_records ENABLE TRIGGER audit_records_append_only; COMMIT;"
    $restore = $tamper -replace "summary = 'TAMPERED'", "summary = '$original'"
    Invoke-Sql $tamper -Database $auditDb | Out-Null
    try {
        $broken = Invoke-IntegrityCheck
        Assert-Equal 'Broken' $broken.status 'status after tampering'
        Assert-Equal $seq $broken.firstBrokenSequence 'first broken sequence number'
        Assert-True ($broken.reason -match 'does not match its hash') "reason ($($broken.reason))"
    }
    finally { Invoke-Sql $restore -Database $auditDb | Out-Null }
    $after = Invoke-IntegrityCheck
    Assert-Equal 'Valid' $after.status "chain valid again after the original value was restored ($($after.reason))"
    $checked = Get-AuditScalar "select count(*) from audit.audit_records where action = 'audit.integrity.checked' and metadata->>'status' = 'Broken';"
    Assert-True ([int]$checked -ge 1) 'the failed integrity check is itself audited'
}

Invoke-TestCase 'AU-09' 'Concurrent publishing: 20 parallel audited requests give 20 records with contiguous sequence numbers' {
    Add-Type -AssemblyName System.Net.Http
    $corr = "rt-au09-$runTag"
    $client = New-Object System.Net.Http.HttpClient
    $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $script:Token)
    $tasks = 1..20 | ForEach-Object {
        $req = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Get, (Get-SearchUrl))
        $req.Headers.Add('X-Correlation-ID', "$corr-$_")
        $client.SendAsync($req)
    }
    [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks)
    $ok = @($tasks | Where-Object { [int]$_.Result.StatusCode -eq 200 }).Count
    $client.Dispose()
    Assert-Equal 20 $ok 'successful parallel searches'
    Wait-Until { [int](Get-AuditScalar "select count(*) from audit.audit_records where correlation_id like '$corr-%';") -eq 20 } 60 '20 stored records'
    # Gaps at or below the latest retention checkpoint are legitimate (whole months dropped, AU-13).
    $gaps = Get-AuditScalar "select count(*) from (select sequence_number, lag(sequence_number) over (order by sequence_number) prev from audit.audit_records) s where prev is not null and sequence_number <> prev + 1 and prev >= (select coalesce(max(last_sequence_number), 0) from audit.audit_chain_checkpoints);"
    Assert-Equal 0 $gaps 'gaps in the global sequence after the latest checkpoint'
    $dups = Get-AuditScalar "select count(*) - count(distinct sequence_number) from audit.audit_records;"
    Assert-Equal 0 $dups 'duplicate sequence numbers'
    Assert-Equal 'Valid' (Invoke-IntegrityCheck).status 'chain valid after concurrent appends'
}

Invoke-TestCase 'AU-10' 'Invalid records (unknown category, time far in the future) are dead-lettered, not stored' {
    $badCategory = New-AuditPayload @{ category = 'NotACategory'; summary = "RT invalid $runTag" }
    $future = New-AuditPayload @{ occurredAt = (Get-Date).ToUniversalTime().AddDays(3).ToString('o'); summary = "RT future $runTag" }
    $ids = @()
    foreach ($p in $badCategory, $future) { $id = [guid]::NewGuid().ToString(); $ids += $id; Send-AuditPayload $p $id }
    foreach ($id in $ids) {
        Wait-Until { [int](Get-WolverineScalar "select count(*) from wolverine.wolverine_dead_letters where id = '$id';") -eq 1 } 60 "dead letter $id"
    }
    Assert-Equal 0 (Get-RecordCount $badCategory.eventId) 'invalid category stored'
    Assert-Equal 0 (Get-RecordCount $future.eventId) 'future record stored'
    $types = (Invoke-Sql "select exception_type from wolverine.wolverine_dead_letters where id in ('$($ids -join "','")');" -Scalar -Database $auditDb -Role $NexoraAuditAppRole) -join ' '
    Assert-True ($types -match 'DomainException') "dead letters record the business rule ($types)"
    $list = Invoke-Api GET "$AuditUrl/api/v1/admin/dead-letters"
    Assert-Equal 200 $list.Code 'dead-letter list on the Audit service'
    Invoke-Sql "delete from wolverine.wolverine_dead_letters where id in ('$($ids -join "','")');" -Database $auditDb -Role $NexoraAuditAppRole | Out-Null
}

Invoke-TestCase 'AU-11' 'A record from a month without a partition is kept in the default partition (nothing is lost)' {
    $old = New-AuditPayload @{ occurredAt = (Get-Date).ToUniversalTime().AddDays(-40).ToString('o'); summary = "RT late arrival $runTag" }
    Send-AuditPayload $old
    Wait-AuditRecord $old.eventId
    $part = Get-AuditScalar "select tableoid::regclass::text from audit.audit_records where id = '$($old.eventId)';"
    $month = (Get-Date).ToUniversalTime().AddDays(-40)
    $monthPartition = 'audit_records_y{0:D4}m{1:D2}' -f $month.Year, $month.Month
    $exists = Get-AuditScalar "select count(*) from pg_class where relname = '$monthPartition';"
    $expected = if ($exists -eq '1') { "audit.$monthPartition" } else { 'audit.audit_records_default' }
    Assert-Equal $expected $part 'partition of the late record'
    Assert-Equal 'Valid' (Invoke-IntegrityCheck ((Get-Date).ToUniversalTime().AddDays(-41).ToString('o'))).status 'chain valid across partitions'
}

Invoke-TestCase 'AU-13' 'Retention drops a whole expired monthly partition after a checkpoint; the drop is audited and the chain still verifies' {
    # Uses a partition for a month three months back that this test creates itself. Refuses to run if any other
    # partition older than last month exists, so retention can never remove data the test did not create.
    $now = (Get-Date).ToUniversalTime()
    $current = New-Object DateTime($now.Year, $now.Month, 1, 0, 0, 0, [DateTimeKind]::Utc)
    $month = $current.AddMonths(-3)
    $name = 'audit_records_y{0:D4}m{1:D2}' -f $month.Year, $month.Month
    $old = @(Invoke-Sql "select c.relname from pg_inherits i join pg_class c on c.oid=i.inhrelid join pg_class p on p.oid=i.inhparent where p.relname='audit_records' and c.relname like 'audit_records_y%' and c.relname < '$('audit_records_y{0:D4}m{1:D2}' -f $current.AddMonths(-1).Year, $current.AddMonths(-1).Month)';" -Scalar -Database $auditDb) | Where-Object { $_ }
    Assert-True ($old.Count -eq 0) "no partitions older than last month may exist before this test (found: $($old -join ', '))"
    $inMonth = "occurred_at >= '{0:yyyy-MM-dd}T00:00:00Z' and occurred_at < '{1:yyyy-MM-dd}T00:00:00Z'" -f $month, $month.AddMonths(1)
    Assert-Equal 0 (Get-AuditScalar "select count(*) from audit.audit_records_default where $inMonth;") 'default partition holds no rows for the test month'
    Invoke-Sql ("CREATE TABLE audit.{0} PARTITION OF audit.audit_records FOR VALUES FROM ('{1:yyyy-MM-dd}T00:00:00Z') TO ('{2:yyyy-MM-dd}T00:00:00Z');" -f $name, $month, $month.AddMonths(1)) -Database $auditDb | Out-Null

    $p = New-AuditPayload @{ occurredAt = $month.AddDays(5).ToString('o'); summary = "RT retention $runTag" }
    Send-AuditPayload $p
    Wait-AuditRecord $p.eventId
    Assert-Equal "audit.$name" (Get-AuditScalar "select tableoid::regclass::text from audit.audit_records where id = '$($p.eventId)';") 'record stored in the test partition'
    $seq = Get-AuditScalar "select sequence_number from audit.audit_records where id = '$($p.eventId)';"
    $hash = Get-AuditScalar "select record_hash from audit.audit_records where id = '$($p.eventId)';"

    # Restart the Audit service with retention enabled: cutoff = current month - 2, so only the test month expires.
    Stop-TestService $script:auditService
    Wait-Until { -not (Test-NexoraPortInUse 7131) } 30 'Audit service stopped'
    $retention = @{} + $testRetries
    $retention['Audit__PartitionMaintenanceEnabled'] = 'true'
    $retention['Audit__RetentionMonths'] = '2'
    $script:auditService = Start-TestService 'audit' (Join-Path $NexoraApiRoot 'src\Services\Audit\Nexora.Audit.Api') 7131 $retention
    try {
        Wait-Until { (Get-AuditScalar "select count(*) from pg_class where relname = '$name';") -eq '0' } 60 "partition $name dropped"
        Assert-Equal "$seq|$hash|PartitionDropped" (Get-AuditScalar "select last_sequence_number||'|'||last_record_hash||'|'||reason from audit.audit_chain_checkpoints order by created_at desc limit 1;") 'checkpoint anchors the dropped records'
        Assert-Equal 0 (Get-RecordCount $p.eventId) 'records of the dropped month are gone'
        $drop = Get-AuditScalar "select action||'|'||category||'|'||entity_id||'|'||(metadata->>'records') from audit.audit_records where action = 'audit.partition.dropped' and entity_id = '$name' order by sequence_number desc limit 1;"
        Assert-Equal "audit.partition.dropped|Platform|$name|1" $drop 'the drop is itself audited, in the same chain'
        $partitionsNow = @(Invoke-Sql "select c.relname from pg_inherits i join pg_class c on c.oid=i.inhrelid join pg_class p on p.oid=i.inhparent where p.relname='audit_records';" -Scalar -Database $auditDb)
        Assert-True ($partitionsNow -contains 'audit_records_default') 'default partition is never dropped'
        $result = Invoke-IntegrityCheck ($now.AddDays(-45).ToString('o'))
        Assert-Equal 'Valid' $result.status "chain verifies across the retention gap ($($result.reason))"
    }
    finally {
        Stop-TestService $script:auditService
        Wait-Until { -not (Test-NexoraPortInUse 7131) } 30 'Audit service stopped'
        $script:auditService = Start-TestService 'audit' (Join-Path $NexoraApiRoot 'src\Services\Audit\Nexora.Audit.Api') 7131 $testRetries
        Wait-Until { (Invoke-Api GET "$AuditUrl/health/ready" -NoAuth).Code -eq 200 } 60 'Audit service readiness'
    }
}

Invoke-TestCase 'AU-12' 'Query rules: from/to mandatory, max 93 days, valid category, 401 without token, 404 for unknown id, read-only API' {
    Assert-Equal 400 (Invoke-Api GET "$AuditUrl/api/v1/audit/records?to=$([uri]::EscapeDataString($windowTo))").Code 'missing from'
    $long = "$AuditUrl/api/v1/audit/records?from=$([uri]::EscapeDataString((Get-Date).ToUniversalTime().AddDays(-94).ToString('o')))&to=$([uri]::EscapeDataString($windowTo))"
    $r = Invoke-Api GET $long
    Assert-Equal 400 $r.Code 'range over 93 days'
    Assert-True ($r.Body -match '93 days') 'validation message names the limit'
    Assert-Equal 400 (Invoke-Api GET (Get-SearchUrl $AuditUrl '&category=Bogus')).Code 'unknown category'
    Assert-Equal 401 (Invoke-Api GET (Get-SearchUrl) -NoAuth).Code 'no token'
    Assert-Equal 401 (Invoke-Api GET (Get-SearchUrl $GatewayUrl) -NoAuth).Code 'no token through the gateway'
    Assert-Equal 404 (Invoke-Api GET "$AuditUrl/api/v1/audit/records/$([guid]::NewGuid())").Code 'unknown id'
    $ic = Invoke-Api POST "$AuditUrl/api/v1/audit/integrity-check" (@{ from = (Get-Date).ToUniversalTime().AddDays(-400).ToString('o'); to = $windowTo } | ConvertTo-Json -Compress)
    Assert-Equal 400 $ic.Code 'integrity range over 366 days'
    foreach ($method in 'PUT', 'DELETE', 'PATCH') {
        $code = (Invoke-Api $method "$AuditUrl/api/v1/audit/records/$($audit.Changed)").Code
        Assert-True ($code -in 404, 405) "$method on a record is not possible (got $code)"
    }
}

Invoke-TestCase 'AU-14' 'Category Report (Phase 3 C2 remediation): a Report record is stored in the hash chain and found by the Report filter only; Platform and the other categories are still accepted; an unknown category is still refused' {
    $report = New-AuditPayload @{ category = 'Report'; action = 'reports.projection.rebuilt'; outcome = 'Succeeded'; summary = "RT report category $runTag"; entityType = 'ReportingRebuildRun'; entityId = "RT-RPT-$runTag" }
    $platform = New-AuditPayload @{ category = 'Platform'; action = 'rt.platform.check'; outcome = 'Succeeded'; summary = "RT platform category $runTag"; entityType = 'RtPlatform'; entityId = "RT-PLT-$runTag" }
    foreach ($p in $report, $platform) { Send-AuditPayload $p }
    foreach ($p in $report, $platform) { Wait-AuditRecord $p.eventId }
    Assert-Equal 'Report|reports.projection.rebuilt' (Get-AuditScalar "select category||'|'||action from audit.audit_records where id = '$($report.eventId)';") 'Report record stored with its category'
    Assert-Equal 'true' (Get-AuditScalar "select (r.previous_hash = p.record_hash)::text from audit.audit_records r join audit.audit_records p on p.sequence_number = r.sequence_number - 1 where r.id = '$($report.eventId)';") 'Report record linked into the hash chain'
    $byReport = Invoke-Api GET (Get-SearchUrl $GatewayUrl "&category=Report&entityId=RT-RPT-$runTag")
    Assert-Equal 200 $byReport.Code "search category=Report ($($byReport.Body))"
    Assert-Equal "1|$($report.eventId)" "$(@($byReport.Json.data.items).Count)|$(@($byReport.Json.data.items)[0].id)" 'the Report filter finds the record'
    Assert-Equal 0 @((Invoke-Api GET (Get-SearchUrl $AuditUrl "&category=Platform&entityId=RT-RPT-$runTag")).Json.data.items).Count 'the Platform filter does not return it'
    Assert-Equal 1 @((Invoke-Api GET (Get-SearchUrl $AuditUrl "&category=Platform&entityId=RT-PLT-$runTag")).Json.data.items).Count 'Platform still accepted and filtered'
    Assert-Equal 400 (Invoke-Api GET (Get-SearchUrl $AuditUrl '&category=Reports')).Code 'unknown category still refused'
    Assert-Equal 'Valid' (Invoke-IntegrityCheck).status 'chain valid'
}