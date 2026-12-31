<#
.SYNOPSIS
    Board rate runtime tests (Phase 4, Sprint 18 C3). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    BR-00..BR-10 (BoardRates.md s1.4, Phase4_C3_Task_Plan.md S6): schema, guard triggers and catalogues; entry validation;
    derivation (24K 14,462 -> 22K 13,260, 18K 10,857; rounding steps 10 and 0.01; Manual purities not derived; preview equals
    the stored rows); manual overrides for the rest of the day; the rate in force at a time and rate.missing; append-only rows
    and locks; approval through Workflow (no rule -> rejected; rule -> pending, approved by an independent approver, rejected);
    RateService through the gRPC probe, rate locks through the Development harness; permissions; the Redis cache; the company
    time zone. BR-09b stops Redis and runs only with -IncludeOutageTests.

    Each run creates its own company (time zone UTC unless a test sets another). Rates are entered for "now", so a run that
    crosses the company's midnight may fail BR-03 / BR-04; run again. Passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$brTag = 'br' + [guid]::NewGuid().ToString('N').Substring(0, 6)
$br = @{}

function Invoke-BrAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$InvApi/$Path" $Body }

function Get-BrPurity([string] $Metal, [string] $Code) { @(@((Invoke-BrAs $br.Rates GET 'metals').Json.data | Where-Object code -eq $Metal)[0].purities | Where-Object code -eq $Code)[0] }

# An entry body: $Rates maps purity ids to rates per gram.
function New-BrEntry([string] $MetalId, [hashtable] $Rates, $EffectiveAt = $null, [string] $Note = $null) {
    @{ metalId = $MetalId; effectiveAt = $EffectiveAt; entries = @($Rates.Keys | ForEach-Object { @{ purityId = $_; ratePerGram = $Rates[$_] } }); note = $Note }
}

# "22K=13260;24K=14462" from an entry result (purity code = rate), ordered by code.
function Format-BrRows($Result) { (@($Result.rows | Sort-Object purityCode | ForEach-Object { "$($_.purityCode)=$(Format-InvNumber $_.ratePerGram)" })) -join ';' }

# The rate in force for a purity at a time (REST); returns the response.
function Get-BrRateAt([string] $PurityId, [DateTime] $AtUtc) { Invoke-BrAs $br.Viewer GET "board-rates/rate?purityId=$PurityId&at=$([uri]::EscapeDataString((Format-InvTime $AtUtc)))" }

function Get-BrRateValue([string] $PurityId) { Format-InvNumber (Invoke-BrAs $br.Viewer GET "board-rates/rate?purityId=$PurityId").Json.data.ratePerGram }

function Get-BrInstance([string] $EntryId) {
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$EntryId' order by created_at desc limit 1;" 'nexora_workflow') } 30 "approval instance of entry $EntryId"
    Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$EntryId' order by created_at desc limit 1;" 'nexora_workflow'
}

function Invoke-BrDecision($User, [string] $EntryId, [string] $Decision) {
    $instance = Get-BrInstance $EntryId
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

function Get-BrEntryStatus([string] $EntryId) { Get-InvScalar "select string_agg(distinct status, ',') from inventory.board_rates where entry_id = '$EntryId';" }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$br += New-InvCompany "RT-BR-$brTag" "RT board rates $brTag" @('B1')

Write-Host "`n[BR] Board rates (Inventory service)" -ForegroundColor Cyan

Invoke-TestCase 'BR-00' 'Set-up and schema: board_rates and rate_locks with their checks, lookup and owner indexes and the two guard triggers; inventory.rate.* keys and the two rate settings registered; template applied; users' {
    Assert-Equal '4' (Get-InvScalar "select count(*) from pg_constraint where conname in ('ck_board_rates_rate','ck_board_rates_source','ck_board_rates_basis','ck_board_rates_status');") 'board rate checks'
    Assert-Equal '2|2' (Get-InvScalar "select (select count(*) from pg_indexes where schemaname = 'inventory' and indexname in ('ix_board_rates_lookup','ux_rate_locks_owner'))||'|'||(select count(*) from pg_trigger where tgname in ('board_rates_guard','rate_locks_guard'));") 'indexes and guard triggers'
    Wait-InvCatalogue
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where key in ('inventory.rate.rounding','inventory.rate.approval-required') and active;" 'nexora_config') -eq '2' } 60 'rate settings registered'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id = '$($br.Company)';") -eq '1' } 60 'company known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($br.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'
    $br.Approver = New-InvUser $brTag $br.Company 'approver' @('inventory.rate.view', 'inventory.rate.approve', 'workflow.approval.view', 'workflow.approval.decide')
    $br.Rates = New-InvUser $brTag $br.Company 'rates' @('inventory.rate.view', 'inventory.rate.configure', 'inventory.master.view', 'inventory.master.configure', 'config.setting.view', 'config.setting.configure', 'workflow.rule.view', 'workflow.rule.configure', 'workflow.approval.view', 'workflow.approval.decide')
    $br.Viewer = New-InvUser $brTag $br.Company 'viewer' @('inventory.rate.view')
    $br.Outsider = New-InvUser $brTag $br.Company 'outsider' @('inventory.master.view')
    Assert-Equal 200 (Set-InvSetting $br.Rates 'general.time-zone' 'UTC').Code 'company time zone UTC'
    Assert-Equal 200 (Invoke-BrAs $br.Rates POST 'apply-template').Code 'inventory template'
    $metals = @((Invoke-BrAs $br.Rates GET 'metals').Json.data)
    $br.XAU = @($metals | Where-Object code -eq 'XAU')[0].id
    $br.XAG = @($metals | Where-Object code -eq 'XAG')[0].id
    $br.P24 = (Get-BrPurity 'XAU' '24K').id
    $br.P22 = (Get-BrPurity 'XAU' '22K').id
    $br.P18 = (Get-BrPurity 'XAU' '18K').id
    $br.S999 = (Get-BrPurity 'XAG' '999').id
    $br.S925 = (Get-BrPurity 'XAG' '925').id
    Assert-True ([bool]$br.P24 -and [bool]$br.S925) 'purities of the template'
    Assert-Equal 6 @(@((Invoke-BrAs $br.Viewer GET 'board-rates/today').Json.data.rows) | Where-Object missing).Count 'no rates yet: six purities missing'
}

Invoke-TestCase 'BR-01' 'Entry validation: rate 0, a purity of another metal, an inactive purity, an effective time in the past or on another day -> 400 with the rate.* code; nothing stored' {
    Assert-InvError (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 0 })) 400 'rate.invalid' 'rate 0'
    Assert-InvError (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.S999 = 90 })) 400 'rate.purity_invalid' 'silver purity under gold'
    $p14 = Get-BrPurity 'XAU' '14K'
    Assert-Equal 200 (Invoke-BrAs $br.Rates PUT "purities/$($p14.id)/status" @{ active = $false; rowVersion = $p14.rowVersion }).Code '14K deactivated'
    Assert-InvError (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $p14.id = 8000 })) 400 'rate.purity_invalid' 'inactive purity'
    Assert-InvError (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14462 } (Format-InvTime ([DateTime]::UtcNow.AddMinutes(-10))))) 400 'rate.effective_invalid' 'ten minutes ago'
    Assert-InvError (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14462 } (Format-InvTime ([DateTime]::UtcNow.Date.AddDays(1).AddHours(1))))) 400 'rate.effective_invalid' 'tomorrow'
    Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.board_rates where organization_id = '$($br.Company)';") 'nothing stored'
}

Invoke-TestCase 'BR-02' 'Derivation: 24K 14,462 -> 22K 13,260 and 18K 10,857 (step 1); step 10 -> 13,260; step 0.01 -> 13,260.45; the Manual purity is not derived; preview equals what is stored' {
    $entry = New-BrEntry $br.XAU @{ $br.P24 = 14462 } $null 'RT BR-02'
    $preview = Invoke-BrAs $br.Viewer POST 'board-rates/preview' $entry
    Assert-Equal '200|18K=10857;22K=13260;24K=14462' "$($preview.Code)|$(Format-BrRows $preview.Json.data)" "preview at step 1 ($($preview.Body))"
    $stored = Invoke-BrAs $br.Rates POST 'board-rates' $entry
    Assert-Equal "201|$(Format-BrRows $preview.Json.data)|Active" "$($stored.Code)|$(Format-BrRows $stored.Json.data)|$($stored.Json.data.status)" "stored rows equal the preview ($($stored.Body))"
    Assert-Equal 'Derived|Derived|Manual' (@($stored.Json.data.rows | Sort-Object purityCode | ForEach-Object source) -join '|') 'sources'
    Assert-Equal 200 (Set-InvSetting $br.Rates 'inventory.rate.rounding' 10).Code 'step 10'
    Wait-Until { ((Format-BrRows (Invoke-BrAs $br.Viewer POST 'board-rates/preview' $entry).Json.data) -split ';')[1] -eq '22K=13260' } 30 'step 10: 13,260.45 -> 13,260'
    Assert-Equal 200 (Set-InvSetting $br.Rates 'inventory.rate.rounding' 0.01).Code 'step 0.01'
    Wait-Until { ((Format-BrRows (Invoke-BrAs $br.Viewer POST 'board-rates/preview' $entry).Json.data) -split ';')[1] -eq '22K=13260.45' } 30 'step 0.01: 13,260.45'
    Assert-Equal 200 (Set-InvSetting $br.Rates 'inventory.rate.rounding' $null).Code 'step back to the default'
    $s999 = Get-BrPurity 'XAG' '999'
    $s925 = Get-BrPurity 'XAG' '925'
    Assert-Equal 200 (Invoke-BrAs $br.Rates PUT "purities/$($s925.id)" @{ purity = @{ code = '925'; name = $s925.name; purityPercent = 92.5; isRateBasis = $false; rateMode = 'Manual'; sortOrder = $s925.sortOrder }; rowVersion = $s925.rowVersion }).Code '925 set to Manual'
    $silver = Invoke-BrAs $br.Viewer POST 'board-rates/preview' (New-BrEntry $br.XAG @{ $s999.id = 95 })
    Assert-Equal '999=95' (Format-BrRows $silver.Json.data) 'Manual 925 not derived'
}

Invoke-TestCase 'BR-03' 'Overrides: a 22K rate entered by hand holds for the rest of the day after a later 24K entry; a manual rate of yesterday does not hold today' {
    Assert-Equal 201 (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P22 = 13300 })).Code '22K by hand'
    $later = Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14500 })
    Assert-Equal '18K=10886;24K=14500' (Format-BrRows $later.Json.data) "later 24K entry derives 18K only ($($later.Body))"
    Assert-Equal '13300' (Get-BrRateValue $br.P22) '22K still the hand-entered rate'
    $s925 = Get-BrPurity 'XAG' '925'
    Assert-Equal 200 (Invoke-BrAs $br.Rates PUT "purities/$($s925.id)" @{ purity = @{ code = '925'; name = $s925.name; purityPercent = 92.5; isRateBasis = $false; rateMode = 'Derived'; sortOrder = $s925.sortOrder }; rowVersion = $s925.rowVersion }).Code '925 derived again'
    $yesterday = [DateTime]::UtcNow.Date.AddDays(-1)
    Invoke-Sql "insert into inventory.board_rates (id, organization_id, metal_id, purity_id, rate_per_gram, rate_date, effective_at, source, basis_rate_id, entry_id, status, note, created_at, created_by) values (gen_random_uuid(), '$($br.Company)', '$($br.XAG)', '$($br.S925)', 99, '$($yesterday.ToString('yyyy-MM-dd'))', '$(Format-InvTime $yesterday.AddHours(10))', 'Manual', null, gen_random_uuid(), 'Active', 'RT yesterday', now(), 'rt-br03');" -Database $InvDb | Out-Null
    $silver = Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAG @{ $br.S999 = 95 })
    Assert-Equal '925=88;999=95' (Format-BrRows $silver.Json.data) "925 derived today despite yesterday's hand rate ($($silver.Body))"
}

Invoke-TestCase 'BR-04' 'In force at a time: with two entries on one day the earlier rate answers before the second effective time and the later one after it; a day without rates -> 422 rate.missing (yesterday not carried forward)' {
    $before = Get-BrRateValue $br.P24
    # Late in the company day (UTC here), so the later tests, which read "now", are not reached by this entry.
    $second = if ([DateTime]::UtcNow.TimeOfDay.TotalHours -lt 23.5) { [DateTime]::UtcNow.Date.AddHours(23).AddMinutes(59) } else { [DateTime]::UtcNow.AddSeconds(90) }
    $r = Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14600 } (Format-InvTime $second))
    Assert-Equal 201 $r.Code "entry in force later today ($($r.Body))"
    Assert-Equal $before (Format-InvNumber (Get-BrRateAt $br.P24 $second.AddSeconds(-1)).Json.data.ratePerGram) 'before the second effective time'
    Assert-Equal '14600' (Format-InvNumber (Get-BrRateAt $br.P24 $second.AddSeconds(1)).Json.data.ratePerGram) 'after it'
    Assert-InvError (Get-BrRateAt $br.P24 ([DateTime]::UtcNow.AddDays(-3))) 422 'rate.missing' 'three days ago'
    Assert-InvError (Get-BrRateAt $br.S999 ([DateTime]::UtcNow.Date.AddDays(-1).AddHours(12))) 422 'rate.missing' 'yesterday noon: no rate of 999, today''s rate not carried back'
}

Invoke-TestCase 'BR-05' 'Append-only: UPDATE and DELETE of an active board rate are refused by the guard trigger (record_immutable) even for the owner; the runtime role has no DELETE / TRUNCATE' {
    $id = Get-InvScalar "select id from inventory.board_rates where organization_id = '$($br.Company)' and status = 'Active' limit 1;"
    $update = Invoke-Sql "update inventory.board_rates set rate_per_gram = 1 where id = '$id';" -Database $InvDb -AllowFailure
    Assert-True ($update.Code -ne 0 -and $update.Output -like '*record_immutable*') "UPDATE refused ($($update.Output))"
    $delete = Invoke-Sql "delete from inventory.board_rates where id = '$id';" -Database $InvDb -AllowFailure
    Assert-True ($delete.Code -ne 0 -and $delete.Output -like '*record_immutable*') "DELETE refused ($($delete.Output))"
    Assert-Equal 'false|false|false|false' (Get-InvScalar "select has_table_privilege('nexora_inventory_app','inventory.board_rates','DELETE')||'|'||has_table_privilege('nexora_inventory_app','inventory.board_rates','TRUNCATE')||'|'||has_table_privilege('nexora_inventory_app','inventory.rate_locks','DELETE')||'|'||has_table_privilege('nexora_inventory_app','inventory.rate_locks','TRUNCATE');") 'runtime grants'
}

Invoke-TestCase 'BR-06' 'Approval: approval on and no Workflow rule -> the entry is rejected; with a rule the rows wait (not served) until an independent approver approves (rows active, BoardRateChangedV1, audit with the approver); a rejected entry stays Rejected' {
    Assert-Equal 200 (Set-InvSetting $br.Rates 'inventory.rate.approval-required' $true).Code 'approval required'
    try {
        Wait-Until { (Invoke-BrAs $br.Viewer POST 'board-rates/preview' (New-BrEntry $br.XAU @{ $br.P24 = 14650 })).Json.data.status -eq 'PendingApproval' } 30 'the setting reaches Inventory'
        $noRule = Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14650 })
        Assert-Equal '201|PendingApproval' "$($noRule.Code)|$($noRule.Json.data.status)" "pending without a rule ($($noRule.Body))"
        Wait-Until { (Get-BrEntryStatus $noRule.Json.data.entryId) -eq 'Rejected' } 60 'rejected by Workflow (no matching rule)'
        $rule = Invoke-InvAs $br.Rates POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'inventory.board-rate'; name = "RT board rate $brTag"; organizationUnitId = $null; amountFrom = 0; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $br.Approver.RoleId }) })
        Assert-Equal 201 $rule.Code "Workflow rule ($($rule.Body))"
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($br.Rates.Id)/roles" (@{ organizationId = $br.Company; roleIds = @($br.Rates.RoleId, $br.Approver.RoleId) } | ConvertTo-Json -Compress)).Code 'the initiator also holds the approver role'
        $capture = "rt-br-$brTag"
        New-CaptureQueue $capture 'Nexora.Contracts.IntegrationEvents.Inventory.BoardRateChangedV1'
        try {
            $before = Get-BrRateValue $br.P24
            $pending = Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14700 })
            $entryId = $pending.Json.data.entryId
            Assert-Equal 'PendingApproval' $pending.Json.data.status 'pending with a rule'
            Assert-Equal $before (Get-BrRateValue $br.P24) 'pending rate not served'
            Assert-True ([bool]@((Invoke-BrAs $br.Viewer GET 'board-rates/today').Json.data.rows | Where-Object { $_.purityId -eq $br.P24 -and $_.pending })) 'today marks the pending entry'
            $self = Invoke-BrDecision $br.Rates $entryId 'approve'
            Assert-True ($self.Code -ge 400) "the initiator cannot approve ($($self.Code) $($self.Body))"
            Assert-Equal 200 (Invoke-BrDecision $br.Approver $entryId 'approve').Code 'independent approver approves'
            Wait-Until { (Get-BrEntryStatus $entryId) -eq 'Active' } 60 'rows active after approval'
            Assert-Equal '14700' (Get-BrRateValue $br.P24) 'approved rate served'
            Assert-Equal $br.Approver.Id (Get-InvScalar "select distinct approved_by from inventory.board_rates where entry_id = '$entryId';") 'approver recorded'
            Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.rate.approved' and organization_id = '$($br.Company)' and user_id = '$($br.Approver.Id)';" 'nexora_audit') -ge 1 } 30 'approval audited for the approver in the company'
            Wait-Until { @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($br.P24)*" -and $_.Text -like '*14700*' }).Count -ge 1 } 30 'BoardRateChangedV1 published on approval'
        }
        finally { Remove-CaptureQueue $capture }
        $rejected = Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14750 })
        Assert-Equal 200 (Invoke-BrDecision $br.Approver $rejected.Json.data.entryId 'reject').Code 'approver rejects'
        Wait-Until { (Get-BrEntryStatus $rejected.Json.data.entryId) -eq 'Rejected' } 60 'rows rejected'
        Assert-Equal '14700' (Get-BrRateValue $br.P24) 'rejected rate never served'
        Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.rate.rejected' and entity_id = '$($rejected.Json.data.entryId)' and organization_id = '$($br.Company)' and user_id = '$($br.Approver.Id)';" 'nexora_audit') -eq 1 } 30 'rejection audited for the approver in the company'
    }
    finally {
        Set-InvSetting $br.Rates 'inventory.rate.approval-required' $null | Out-Null
        Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($br.Rates.Id)/roles" (@{ organizationId = $br.Company; roleIds = @($br.Rates.RoleId) } | ConvertTo-Json -Compress) | Out-Null
    }
}

Invoke-TestCase 'BR-07' 'RateService: GetRate / GetRates (gRPC probe) equal the REST answers; LockRate (Development harness) is idempotent per owner and keeps its rate after a later entry; future time 400; missing rate 422; locks immutable in the database' {
    Wait-Until { (Invoke-BrAs $br.Viewer POST 'board-rates/preview' (New-BrEntry $br.XAU @{ $br.P24 = 14800 })).Json.data.status -eq 'Active' } 30 'approval off again'
    $rest = (Invoke-BrAs $br.Viewer GET "board-rates/rate?purityId=$($br.P22)").Json.data
    $probe = Invoke-InvProbe 'rates' $br.Viewer.Token @($br.Company, $br.P22, '-')
    Assert-Equal "OK:$($rest.rateId)|$(Format-InvNumber $rest.ratePerGram)|$($rest.source)|$($rest.rateDate)" $probe['rate'] 'GetRate equals REST'
    $today = (Invoke-BrAs $br.Viewer GET 'board-rates/today').Json.data
    $expected = @($today.rows | Sort-Object metalCode, purityCode | ForEach-Object { "$($_.metalCode) $($_.purityCode):$(if ($_.missing) { 'missing' } else { Format-InvNumber $_.rate.ratePerGram })" }) -join ','
    Assert-Equal "OK:$($today.rateDate)|$expected" $probe['rates'] 'GetRates equals the today grid'
    Assert-True ($probe['anonymous'] -like 'Unauthenticated*') 'anonymous refused'
    $harness = "$InventoryUrl/api/v1/inventory/test/rate-locks"
    $owner = [guid]::NewGuid().ToString()
    $at = Format-InvTime ([DateTime]::UtcNow)
    $first = Invoke-InvAs $br.Rates POST $harness @{ purityId = $br.P22; at = $at; ownerType = 'RT.Document'; ownerId = $owner }
    Assert-Equal 200 $first.Code "lock ($($first.Body))"
    $again = Invoke-InvAs $br.Rates POST $harness @{ purityId = $br.P22; at = $at; ownerType = 'RT.Document'; ownerId = $owner }
    Assert-Equal $first.Json.data.id $again.Json.data.id 'same owner -> same lock'
    $locked = Format-InvNumber $first.Json.data.ratePerGram
    Assert-Equal 201 (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P22 = 13999 })).Code 'a later 22K entry'
    Assert-Equal $locked (Format-InvNumber (Invoke-BrAs $br.Viewer GET "rate-locks/$($first.Json.data.id)").Json.data.ratePerGram) 'the lock keeps its rate'
    $getLock = Invoke-InvProbe 'rate-lock' $br.Viewer.Token @($br.Company, $br.P22, $at, 'RT.Document', $owner, $first.Json.data.id)
    Assert-Equal "OK:$($first.Json.data.id)|$($first.Json.data.rateId)|$locked" $getLock['get-lock'] 'GetLock through gRPC'
    Assert-InvError (Invoke-InvAs $br.Rates POST $harness @{ purityId = $br.P22; at = (Format-InvTime ([DateTime]::UtcNow.AddMinutes(10))); ownerType = 'RT.Document'; ownerId = [guid]::NewGuid() }) 400 'rate.lock_time_invalid' 'future time'
    Assert-InvError (Invoke-InvAs $br.Rates POST $harness @{ purityId = $br.P22; at = (Format-InvTime ([DateTime]::UtcNow.AddDays(-3))); ownerType = 'RT.Document'; ownerId = [guid]::NewGuid() }) 422 'rate.missing' 'no rate three days ago'
    $update = Invoke-Sql "update inventory.rate_locks set rate_per_gram = 1 where id = '$($first.Json.data.id)';" -Database $InvDb -AllowFailure
    Assert-True ($update.Code -ne 0 -and $update.Output -like '*record_immutable*') "lock UPDATE refused ($($update.Output))"
}

Invoke-TestCase 'BR-08' 'Permissions: viewer cannot enter, outsider cannot read (403); RateService refuses users without inventory.rate.view; LockRate refused for a user token and for a service token without inventory.rate.lock (PermissionDenied, audited)' {
    Assert-Equal 403 (Invoke-BrAs $br.Viewer POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14900 })).Code 'viewer cannot enter'
    foreach ($path in 'board-rates/today', 'board-rates', "board-rates/rate?purityId=$($br.P24)", 'board-rates/export') {
        Assert-Equal 403 (Invoke-BrAs $br.Outsider GET $path).Code "outsider refused on $path"
    }
    Assert-True ((Invoke-InvProbe 'rates' $br.Outsider.Token @($br.Company, $br.P24, '-'))['rate'] -like 'PermissionDenied*') 'GetRate without inventory.rate.view'
    $at = Format-InvTime ([DateTime]::UtcNow)
    Assert-True ((Invoke-InvProbe 'rate-lock' $br.Rates.Token @($br.Company, $br.P24, $at, 'RT.Document', [guid]::NewGuid().ToString()))['lock'] -like 'PermissionDenied*') 'LockRate with a user token'
    $service = Get-InvServiceToken
    Assert-True ((Invoke-InvProbe 'rate-lock' $service @($br.Company, $br.P24, $at, 'RT.Document', [guid]::NewGuid().ToString()))['lock'] -like 'PermissionDenied*') 'LockRate with a service token lacking inventory.rate.lock'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($br.Outsider.Id)';" 'nexora_audit') -ge 1 } 30 'denials audited'
}

Invoke-TestCase 'BR-09' 'Cache: a new entry is served at once (the day''s cache entry is replaced)' {
    Assert-True ([bool](Get-BrRateValue $br.P24)) 'rate read (cache filled)'
    Assert-Equal 201 (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14950 })).Code 'new entry'
    Assert-Equal '14950' (Get-BrRateValue $br.P24) 'served at once'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'BR-09b' 'Outage: Redis stopped -> rates still answered from the database; entries still accepted' {
        $redisStopped = $false
        try {
            & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\stop-redis.ps1') | Out-Null
            $redisStopped = $true
            Assert-Equal '14950' (Get-BrRateValue $br.P24) 'rate from the database'
            Assert-Equal 201 (Invoke-BrAs $br.Rates POST 'board-rates' (New-BrEntry $br.XAU @{ $br.P24 = 14960 })).Code 'entry with Redis down'
            Assert-Equal '14960' (Get-BrRateValue $br.P24) 'new rate served without the cache'
        }
        finally {
            if ($redisStopped) { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\start-redis.ps1') | Out-Null }
        }
        Wait-Until { (Invoke-BrAs $br.Viewer GET 'board-rates/today').Code -eq 200 } 60 'rates after the Redis restart'
    }
}

Invoke-TestCase 'BR-10' 'Time zone: the rate date is the company''s local date - Asia/Kolkata (UTC+5:30, so 20:00 UTC is the next day) and Etc/GMT+12 (UTC-12)' {
    try {
        foreach ($case in @(@{ Zone = 'Asia/Kolkata'; Offset = 5.5 }, @{ Zone = 'Etc/GMT+12'; Offset = -12 })) {
            Assert-Equal 200 (Set-InvSetting $br.Rates 'general.time-zone' $case.Zone).Code "zone $($case.Zone)"
            $expected = [DateTime]::UtcNow.AddHours($case.Offset).ToString('yyyy-MM-dd')
            Wait-Until { (Invoke-BrAs $br.Viewer POST 'board-rates/preview' (New-BrEntry $br.XAU @{ $br.P24 = 15000 })).Json.data.rateDate -eq $expected } 30 "rate date $expected in $($case.Zone)"
            Assert-Equal $expected (Invoke-BrAs $br.Viewer GET 'board-rates/today').Json.data.rateDate "today grid in $($case.Zone)"
        }
    }
    finally { Set-InvSetting $br.Rates 'general.time-zone' 'UTC' | Out-Null }
}
