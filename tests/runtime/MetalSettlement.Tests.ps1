<#
.SYNOPSIS
    Fine-gold settlement runtime tests (Phase 4, Sprint 20 C7b). Dot-sourced by Invoke-RuntimeTests.ps1 after JobWork.Tests.ps1.

.DESCRIPTION
    MS-00..MS-07 (KarigarJobWork.md s2.1 / s2.4, Phase4_C7_Task_Plan.md): schema and set-up; the draft through the payment
    modal endpoints (karigar options with the metal balance, settlement lots, validation codes); the partial settlement of
    the worked example (K1 owes 16.598 g worth Rs 2,40,280.56 after JW-05, more after JW-06, at Rs 14,476.48 a fine gram; 10.010 g of 24K = fine 10.000 relieves Rs 1,44,764.77) with
    Inventory's cost and the gain / loss journal; Workflow approval, rejection and the re-check at the answer; an Inventory
    refusal after the re-check and Retry stock; the final settlement clearing the owed metal exactly; permissions, cost
    masking, branch scope and the audited export; and with -IncludeOutageTests an Inventory outage (MS-07).

    The suite continues the JobWork story ($jw: company, branch B1, karigars K1 / K2, the bullion lot, accounts and users),
    so JobWork.Tests.ps1 runs first (the runner loads both for -Suite MetalSettlement). Accounts of the standard chart stand
    in for the settlement accounts: 2141 Metal payable - job workers, 1131 Inventory, 4910 Other income (gain) and 5100 Cost of goods sold (loss).

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$ms = @{}
$msTag = $jwTag
$msTables = 'metal_settlement_lines,metal_settlements'
$msKeys = 'purchasing.metal.approve,purchasing.metal.export,purchasing.metal.settle,purchasing.metal.view'

function New-MsLine([string] $Lot, [decimal] $Gross) { [ordered]@{ lotId = $Lot; grossWeight = $Gross } }

function New-MsSettlement([object[]] $Lines, [string] $Party = $jw.K1, [string] $Unit = $jw.B1) {
    [ordered]@{ unitId = $Unit; partyId = $Party; metalId = $jw.XAU; settlementDate = $jwToday; note = $null; lines = @($Lines) }
}

# Saves the draft and submits it (post); returns @{ Draft; Post }.
function Invoke-MsPost($User, $Settlement) {
    $created = Invoke-JwAs $User POST 'metal-settlements' $Settlement
    Assert-Equal 201 $created.Code "settlement draft ($($created.Body))"
    $post = Invoke-JwAs $User POST "metal-settlements/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "settlement submitted ($($post.Body))"
    @{ Draft = $created.Json.data; Post = $post }
}

function Wait-MsStatus([string] $Id, [string] $Pattern, [int] $Seconds = 120) { Wait-JwStatus 'metal_settlements' $Id $Pattern $Seconds }

function Get-MsSettlement([string] $Id, $User = $ms.Settler) { (Invoke-JwAs $User GET "metal-settlements/$Id").Json.data }

function Get-MsApproval([string] $SettlementId) {
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$SettlementId';" 'nexora_workflow') } 60 'approval instance'
    $id = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$SettlementId';" 'nexora_workflow'
    @{ Id = $id; Version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$id';" 'nexora_workflow') }
}

function Invoke-MsDecision([string] $SettlementId, [string] $Decision) {
    $approval = Get-MsApproval $SettlementId
    $r = Invoke-InvAs $ms.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$($approval.Id)/$Decision" @{ comment = "RT $Decision"; rowVersion = $approval.Version }
    Assert-Equal 200 $r.Code "$Decision ($($r.Body))"
}

# Owed fine and owed value of K1 in B1 (fine balance|owed fine|owed value).
function Get-MsOwed { Get-JwBalance $jw.K1 }

function Get-MsFine { [decimal](Get-MsOwed).Split('|')[1] }

function Get-MsValue { [decimal](Get-MsOwed).Split('|')[2] }

# The expected balance string after settling (fine, value) from (owed fine, owed value).
function Format-MsOwed([decimal] $Fine, [decimal] $Value) { "$(Format-JwWeight (-$Fine))|$(Format-JwWeight $Fine)|$(Format-JwMoney $Value)" }

# Payable relieved = owed value x fine / owed fine (2 decimals); the whole owed fine takes the whole owed value.
function Get-MsRelief([decimal] $Fine, [decimal] $OwedFine, [decimal] $OwedValue) {
    if ($Fine -eq $OwedFine) { return $OwedValue }
    [math]::Round($OwedValue * $Fine / $OwedFine, 2, [MidpointRounding]::AwayFromZero)
}

# The gross weight of 24K bullion (99.9 %) whose fine weight is exactly the given fine.
function Get-MsGross([decimal] $Fine) {
    $start = [math]::Floor($Fine / 0.999 * 1000) / 1000 - 0.002
    for ($i = 0; $i -le 5; $i++) {
        $gross = $start + $i / 1000
        if ([math]::Round($gross * 0.999, 3, [MidpointRounding]::AwayFromZero) -eq $Fine) { return $gross }
    }
    throw "No gross weight gives fine $Fine"
}

# payable relieved|inventory cost|gain or loss of a settlement.
function Get-MsMoney([string] $Id) { Get-JwScalar "select payable_relieved::numeric(19,2)||'|'||inventory_cost::numeric(19,2)||'|'||gain_loss::numeric(19,2) from purchasing.metal_settlements where id = '$Id';" }

# Journal of the settlement: lines|debits|credits|Dr payable|Cr inventory|Cr gain|Dr loss.
function Get-MsJournal([string] $Id) {
    $sum = { param([string] $Account, [string] $Side) "coalesce(sum(l.$Side) filter (where l.ledger_account_id = '$Account'), 0)::numeric(19,2)" }
    Get-JwEngineScalar ("select count(*)||'|'||sum(l.debit)::numeric(19,2)||'|'||sum(l.credit)::numeric(19,2)||'|'||" + (& $sum $jw.MetalPayable 'debit') + "||'|'||" + (& $sum $jw.Inventory 'credit') +
        "||'|'||" + (& $sum $ms.Gain 'credit') + "||'|'||" + (& $sum $ms.Loss 'debit') + " from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id = '$Id';")
}

# A new bullion lot of the given gross weight (24K, 99.9 %) in SR1 at Rs 14,462 per gram.
function New-MsLot([decimal] $Gross) {
    $receipt = [ordered]@{ unitId = $jw.B1; documentDate = $null; reason = $null; note = $null; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null; lines = @(
            [ordered]@{ kind = 'Lot'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $jw.BULLION; designId = $null; purityId = $null; description = $null
                stoneDetails = $null; purityPercent = $null; grossWeight = $Gross; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null; costStone = $null
                costHallmark = $null; costValue = $Gross * 14462; locationId = $jw.SR1 }) }
    $created = Invoke-InvAs $jw.Admin POST "$InvApi/stock/receipts" $receipt
    Assert-Equal 201 $created.Code "stock receipt draft ($($created.Body))"
    Assert-Equal 200 (Invoke-InvAs $jw.Admin POST "$InvApi/stock/receipts/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }).Code 'stock receipt posted'
    Get-InvScalar "select id from inventory.stock_lots where source_document_id = '$($created.Json.data.id)';"
}

# An Inventory adjustment of a lot (Out takes weight, In gives it back), submitted without an approval rule; waits until it is posted.
function Invoke-MsAdjustment([string] $Lot, [string] $Direction, [decimal] $Gross) {
    $line = [ordered]@{ kind = $null; direction = $Direction; pieceId = $null; tagNo = $null; lotId = $Lot; categoryId = $null; designId = $null; purityId = $null; description = $null
        stoneDetails = $null; purityPercent = $null; grossWeight = $Gross; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null; costStone = $null; costHallmark = $null
        costValue = $null; locationId = $null }
    $document = [ordered]@{ unitId = $jw.B1; documentDate = $null; reason = "RT settlement $Direction"; note = $null; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null; lines = @($line) }
    $created = Invoke-InvAs $ms.Settler POST "$InvApi/stock/adjustments" $document
    Assert-Equal 201 $created.Code "adjustment draft ($($created.Body))"
    $submitted = Invoke-InvAs $ms.Settler POST "$InvApi/stock/adjustments/$($created.Json.data.id)/submit" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $submitted.Code "adjustment submitted ($($submitted.Body))"
    Wait-Until { (Get-InvScalar "select status from inventory.stock_documents where id = '$($created.Json.data.id)';") -eq 'Posted' } 90 "adjustment $Direction posted"
}

function Get-MsLotGross([string] $Lot) { Get-InvScalar "select open_gross_weight::numeric(12,3) from inventory.stock_lots where id = '$Lot';" }

$msField = { param($r) @($r.Json.errors | ForEach-Object { "$($_.code)@$($_.field)" }) -join ';' }

Write-Host "`n[MS] Fine-gold settlement (Purchasing service)" -ForegroundColor Cyan

Invoke-TestCase 'MS-00' 'Schema and set-up: settlement tables, checks, indexes, guard triggers, grants, the accounting-event owner and sequence type; purchasing.metal.settle / approve keys, numbering settings, Workflow type purchasing.metal-settlement; Inventory type MetalSettlement and movement SettlementIssue; catalogue METAL_SETTLEMENT_POSTED; mappings and users' {
    Assert-Equal $msTables ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'purchasing' and table_name like 'metal_settlement%' order by table_name;" -Scalar -Database $jwDb) -join ',') 'settlement tables'
    Assert-Equal 'metal_settlement_lines_guard,metal_settlements_guard' (Get-JwScalar "select string_agg(t.tgname, ',' order by t.tgname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'purchasing' and not t.tgisinternal and c.relname like 'metal_settlement%';") 'guard triggers'
    Assert-True ([int](Get-JwScalar "select count(*) from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'purchasing' and c.contype = 'c' and c.conname like 'ck_metal_settlement%';") -ge 8) 'check constraints'
    Assert-Equal '2' (Get-JwScalar "select count(*) from pg_indexes where schemaname = 'purchasing' and indexname in ('ux_metal_settlements_number','ux_metal_settlement_lines_no');") 'unique number and line numbers'
    Assert-True ((Get-JwScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_purchase_accounting_events_owner';") -like '*settlement_id*') 'an accounting event may belong to a settlement'
    Assert-True ((Get-JwScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_document_sequences_type';") -like '*MetalSettlement*') 'sequence type MetalSettlement'
    Assert-Equal 'false|true|true|true' (Get-JwScalar ("select has_table_privilege('nexora_purchasing_app','purchasing.metal_settlements','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.metal_settlements','UPDATE')||'|'||" +
        "has_table_privilege('nexora_purchasing_app','purchasing.metal_settlement_lines','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.metal_settlement_lines','INSERT');")) 'runtime grants'
    Assert-True ((Get-InvScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_stock_documents_type';") -like '*MetalSettlement*') 'Inventory document type'
    Assert-True ((Get-InvScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_stock_movements_type';") -like '*SettlementIssue*') 'Inventory movement type'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from acctcfg.accounting_event_definitions where active and code = 'METAL_SETTLEMENT_POSTED';" 'nexora_acct_config') 'catalogue event'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'purchasing.metal.%' and owner_service = 'nexora-purchasing' and active;" 'nexora_useradmin') -eq $msKeys } 60 'metal permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where key in ('numbering.metal-settlement.format','numbering.stock-metal-settlement.format') and active;" 'nexora_config') -eq '2' } 60 'numbering settings'

    $ms.Gain = Get-JwAccount '4910'; $ms.Loss = Get-JwAccount '5100'
    foreach ($a in @($ms.Gain, $ms.Loss)) { Assert-True ([bool]$a) 'gain / loss accounts found' }
    New-JwRule 'METAL_SETTLEMENT_POSTED' 'PayableSettled' 'Dr' $jw.MetalPayable
    New-JwRule 'METAL_SETTLEMENT_POSTED' 'InventoryIssued' 'Cr' $jw.Inventory
    New-JwRule 'METAL_SETTLEMENT_POSTED' 'SettlementGain' 'Cr' $ms.Gain
    New-JwRule 'METAL_SETTLEMENT_POSTED' 'SettlementLoss' 'Dr' $ms.Loss

    $settle = @('purchasing.jobwork.view', 'purchasing.metal.view', 'purchasing.metal.settle', 'purchasing.metal.export', 'purchasing.payment.view')
    $ms.Settler = New-InvUser $msTag $jw.Company 'settler' ($settle + @('inventory.cost.view', 'inventory.stock.view', 'inventory.master.view', 'inventory.adjustment.create', 'inventory.adjustment.post',
        'workflow.rule.view', 'workflow.rule.configure'))
    $ms.Clerk = New-InvUser $msTag $jw.Company 'clerk' $settle
    $ms.Approver = New-InvUser $msTag $jw.Company 'approver' @('purchasing.metal.view', 'purchasing.metal.approve', 'workflow.approval.view', 'workflow.approval.decide')
    $ms.Viewer = New-InvUser $msTag $jw.Company 'msviewer' @('purchasing.metal.view')
    $ms.Payer = New-InvUser $msTag $jw.Company 'payer' @('purchasing.payment.view')
    $rule = Invoke-InvAs $ms.Settler POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'purchasing.metal-settlement'; name = "RT settlement types $msTag"; organizationUnitId = $null
        amountFrom = 999999999; amountTo = $null; requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $ms.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "Workflow knows purchasing.metal-settlement ($($rule.Body))"
    Assert-Equal 200 (Invoke-InvAs $ms.Settler POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $rule.Json.data.rowVersion }).Code 'probe rule deactivated'
    # The JobWork story leaves K1 owing 16.598 g (JW-05) plus the two necklaces of JW-06, all valued at Rs 14,462 / 99.9 % = Rs 14,476.48 per gram.
    $ms.Start = Get-MsOwed
    $ms.Fine0 = Get-MsFine; $ms.Value0 = Get-MsValue
    Assert-True ($ms.Fine0 -ge 16.598) "K1 owes metal from the JobWork story ($($ms.Start))"
    Assert-Equal '14476.48' (Format-JwMoney ([math]::Round($ms.Value0 / $ms.Fine0, 2))) 'owed value at the board rate per fine gram'
}

Invoke-TestCase 'MS-01' 'Draft through the payment modal endpoints: the payment supplier list carries K1''s owed metal; settlement lots of the branch and metal; preview; validation codes with fields (metal.nothing_owed, metal.settlement_exceeds_owed, a lot at a karigar location, a missing metal); update and cancel of a draft' {
    $found = (Invoke-JwAs $ms.Settler GET "form/payment-suppliers?q=$([uri]::EscapeDataString("K1-$jwTag"))&unitId=$($jw.B1)").Json.data
    $k1 = @($found | Where-Object id -eq $jw.K1)[0]
    Assert-True ([bool]$k1) 'K1 found among the payment suppliers'
    Assert-Equal "True|$($jw.XAU)|$(Format-JwWeight $ms.Fine0)" "$($k1.isKarigar)|$($k1.metalBalances[0].metalId)|$(Format-JwWeight $k1.metalBalances[0].owedFine)" 'owed metal on the supplier option'
    $lots = (Invoke-JwAs $ms.Settler GET "metal-settlements/form/settlement-lots?unitId=$($jw.B1)&metalId=$($jw.XAU)").Json.data
    Assert-True (@($lots | Where-Object id -eq $jw.Lot).Count -eq 1) 'the bullion lot can settle'
    $karigarLot = Get-InvScalar "select l.id from inventory.stock_lots l join inventory.locations c on c.id = l.location_id where c.party_id = '$($jw.K2)' and c.type = 'Karigar' and l.status = 'Open' limit 1;"
    Assert-True (@($lots | Where-Object id -eq $karigarLot).Count -eq 0) 'karigar lots are not offered'

    $preview = Invoke-JwAs $ms.Settler POST 'metal-settlements/preview' (New-MsSettlement @((New-MsLine $jw.Lot 10.01)))
    Assert-Equal 200 $preview.Code "preview ($($preview.Body))"
    $p = $preview.Json.data
    $relief = Get-MsRelief 10 $ms.Fine0 $ms.Value0
    Assert-Equal '144764.77' (Format-JwMoney $relief) 'worked example: 10.000 g relieves Rs 1,44,764.77 at the owed rate'
    Assert-Equal "$(Format-JwWeight $ms.Fine0)|10.000|$(Format-JwWeight ($ms.Fine0 - 10))|$(Format-JwMoney $ms.Value0)|144764.77|$(Format-JwMoney ($ms.Value0 - $relief))" "$(Format-JwWeight $p.owedFineBefore)|$(Format-JwWeight $p.totalFineWeight)|$(Format-JwWeight $p.owedFineAfter)|$(Format-JwMoney $p.owedValueBefore)|$(Format-JwMoney $p.payableRelieved)|$(Format-JwMoney $p.owedValueAfter)" 'preview of the worked example'

    $r = Invoke-JwAs $ms.Settler POST 'metal-settlements' (New-MsSettlement @((New-MsLine $jw.Lot 1)) $jw.K2)
    Assert-Equal '409|metal.nothing_owed' "$($r.Code)|$($r.Json.errors[0].code)" 'K2 is owed nothing'
    $r = Invoke-JwAs $ms.Settler POST 'metal-settlements' (New-MsSettlement @((New-MsLine $jw.Lot (Get-MsGross ($ms.Fine0 + 0.5)))))
    Assert-Equal '409|metal.settlement_exceeds_owed' "$($r.Code)|$($r.Json.errors[0].code)" 'more than the owed fine'
    if ($karigarLot) {
        $r = Invoke-JwAs $ms.Settler POST 'metal-settlements' (New-MsSettlement @((New-MsLine $karigarLot 0.5)))
        Assert-True ($r.Code -eq 400 -and (& $msField $r) -like 'jobwork.line_invalid@*lines*lotId*') "a lot at a karigar location ($($r.Body))"
    }
    $bad = New-MsSettlement @((New-MsLine $jw.Lot 1)); $bad.metalId = $null
    $r = Invoke-JwAs $ms.Settler POST 'metal-settlements' $bad
    Assert-Equal 400 $r.Code "missing metal ($($r.Body))"

    $draft = Invoke-JwAs $ms.Settler POST 'metal-settlements' (New-MsSettlement @((New-MsLine $jw.Lot 1)))
    Assert-Equal '201|Draft' "$($draft.Code)|$($draft.Json.data.status)" "draft ($($draft.Body))"
    $changed = Invoke-JwAs $ms.Settler PUT "metal-settlements/$($draft.Json.data.id)" @{ settlement = (New-MsSettlement @((New-MsLine $jw.Lot 2))); rowVersion = $draft.Json.data.rowVersion }
    Assert-Equal '200|2.000' "$($changed.Code)|$(Format-JwWeight $changed.Json.data.lines[0].grossWeight)" "draft updated ($($changed.Body))"
    $cancelled = Invoke-JwAs $ms.Settler POST "metal-settlements/$($draft.Json.data.id)/cancel" @{ rowVersion = $changed.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($cancelled.Code)|$($cancelled.Json.data.status)" 'draft cancelled'
    Assert-Equal $ms.Start (Get-MsOwed) 'drafts change nothing'
}

Invoke-TestCase 'MS-02' 'Partial settlement (worked example): 10.010 g of 24K (fine 10.000) -> MS/yy-yy/0001, payable relieved Rs 1,44,764.77 (owed value x 10.000 / owed fine), K1 owes 10.000 g and Rs 1,44,764.77 less; ledger Dr 10.000; Inventory MST/yy-yy/0001 SettlementIssue; inventory cost from Inventory, gain / loss = relieved - cost; journal Dr 2141 / Cr 1131 / gain or loss, balanced' {
    $before = [decimal](Get-MsLotGross $jw.Lot)
    $r = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $jw.Lot 10.01)))
    $ms.Partial = $r.Draft.id
    Wait-MsStatus $ms.Partial 'Posted|Issued|Posted'
    Assert-Equal "MS/$jwFy/0001|10.000|144764.77" (Get-JwScalar "select number||'|'||total_fine_weight::numeric(14,3)||'|'||payable_relieved::numeric(19,2) from purchasing.metal_settlements where id = '$($ms.Partial)';") 'number and payable relieved'
    Assert-Equal (Format-MsOwed ($ms.Fine0 - 10) ($ms.Value0 - 144764.77)) (Get-MsOwed) 'K1 owes 10.000 g and Rs 1,44,764.77 less'
    Assert-Equal 'MetalSettlement|10.000|0.000|-144764.77' (Get-JwScalar "select document_type||'|'||debit_weight::numeric(14,3)||'|'||credit_weight::numeric(14,3)||'|'||owed_value_change::numeric(19,2) from purchasing.karigar_metal_ledger where document_id = '$($ms.Partial)';") 'ledger row'
    $d = Get-MsSettlement $ms.Partial
    Assert-Equal "MST/$jwFy/0001" $d.stockDocumentNumber 'Inventory settlement document'
    Assert-Equal 'MetalSettlement|Posted|SettlementIssue|10.010' (Get-InvScalar ("select d.document_type||'|'||d.status||'|'||m.movement_type||'|'||abs(m.gross_weight)::numeric(12,3) from inventory.stock_documents d join inventory.stock_movements m on m.document_id = d.id " +
        "where d.id = '$($d.stockDocumentId)';")) 'issued from the bullion lot'
    Assert-Equal (Format-JwWeight ($before - 10.01)) (Get-MsLotGross $jw.Lot) 'lot reduced by 10.010 g'
    $money = (Get-MsMoney $ms.Partial).Split('|')
    $relieved = [decimal]$money[0]; $cost = [decimal]$money[1]; $gain = [decimal]$money[2]
    Assert-True ($cost -gt 0) "inventory cost from Inventory ($cost)"
    Assert-Equal (Format-JwMoney ($relieved - $cost)) (Format-JwMoney $gain) 'gain / loss = relieved - cost'
    Assert-Equal (Format-JwMoney $cost) (Format-JwMoney (Get-JwScalar "select sum(stock_value) from purchasing.metal_settlement_lines where settlement_id = '$($ms.Partial)';")) 'line values add up to the cost'
    $gainText = if ($gain -gt 0) { Format-JwMoney $gain } else { '0.00' }
    $lossText = if ($gain -lt 0) { Format-JwMoney (-$gain) } else { '0.00' }
    $lines = if ($gain -eq 0) { 2 } else { 3 }
    $total = [math]::Max($relieved, $cost)
    Assert-Equal "$lines|$(Format-JwMoney $total)|$(Format-JwMoney $total)|144764.77|$(Format-JwMoney $cost)|$gainText|$lossText" (Get-MsJournal $ms.Partial) 'journal Dr payable / Cr inventory / gain or loss, balanced'
    Assert-Equal '1' (Get-JwScalar "select count(*) from purchasing.purchase_accounting_events where settlement_id = '$($ms.Partial)';") 'one accounting event'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.metal-settlement.posted' and entity_id = '$($ms.Partial)';" 'nexora_audit') -ge 1 } 30 'posting audited'
}

Invoke-TestCase 'MS-03' 'Approval (type purchasing.metal-settlement): an amount rule -> Submitted, the approver posts it; a rejection -> Rejected with nothing numbered or moved; owed metal reduced by another settlement before the answer -> Rejected metal.settlement_exceeds_owed; numbers gapless' {
    $rule = Invoke-InvAs $ms.Settler POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'purchasing.metal-settlement'; name = "RT settlements $msTag"; organizationUnitId = $null
        amountFrom = 30000; amountTo = $null; requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $ms.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    try {
        $owed = Get-MsOwed
        $fine = Get-MsFine
        $big = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $jw.Lot 3.003)))
        Assert-Equal 'Submitted' $big.Post.Json.data.status 'above the rule: submitted'
        Start-Sleep -Seconds 2
        Assert-Equal 'Submitted|NotRequired|NotRequired' (Get-JwStatus 'metal_settlements' $big.Draft.id) 'waits for the approver'
        Assert-Equal $owed (Get-MsOwed) 'nothing settled before the approval'
        Invoke-MsDecision $big.Draft.id 'approve'
        Wait-MsStatus $big.Draft.id 'Posted|Issued|Posted'
        Assert-True ([bool](Get-MsSettlement $big.Draft.id).approvedBy) 'approver recorded'
        Assert-Equal (Format-JwWeight ($fine - 3)) (Format-JwWeight (Get-MsFine)) 'owed 3.000 g less after the approved settlement'

        $owedBefore = Get-MsOwed
        $rejected = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $jw.Lot 2.503)))
        Assert-Equal 'Submitted' $rejected.Post.Json.data.status 'second submitted'
        Invoke-MsDecision $rejected.Draft.id 'reject'
        Wait-MsStatus $rejected.Draft.id 'Rejected|*'
        Assert-Equal '' (Get-JwScalar "select coalesce(number,'') from purchasing.metal_settlements where id = '$($rejected.Draft.id)';") 'nothing numbered'
        Assert-Equal $owedBefore (Get-MsOwed) 'a rejection moves nothing'

        # The whole owed fine waits for the approver while a smaller settlement (below the rule) posts at once.
        $fine = Get-MsFine
        $late = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $jw.Lot (Get-MsGross $fine))))
        Assert-Equal 'Submitted' $late.Post.Json.data.status 'third submitted'
        $small = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $jw.Lot 1.001)))
        Wait-MsStatus $small.Draft.id 'Posted|Issued|Posted'
        Assert-Equal (Format-JwWeight ($fine - 1)) (Format-JwWeight (Get-MsFine)) 'a smaller settlement below the rule posts at once'
        Invoke-MsDecision $late.Draft.id 'approve'
        Wait-MsStatus $late.Draft.id 'Rejected|*'
        Assert-True ((Get-JwScalar "select rejection_reason from purchasing.metal_settlements where id = '$($late.Draft.id)';") -like 'metal.settlement_exceeds_owed*') 'rejected at the answer with metal.settlement_exceeds_owed'
        Assert-Equal '' (Get-JwScalar "select coalesce(number,'') from purchasing.metal_settlements where id = '$($late.Draft.id)';") 'nothing numbered'
    }
    finally {
        Assert-Equal 200 (Invoke-InvAs $ms.Settler POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $rule.Json.data.rowVersion }).Code 'rule deactivated'
    }
    $numbers = @(Invoke-Sql "select number from purchasing.metal_settlements where organization_id = '$($jw.Company)' and number is not null order by number;" -Scalar -Database $jwDb | Where-Object { $_ })
    Assert-Equal "MS/$jwFy/0001,MS/$jwFy/0002,MS/$jwFy/0003" ($numbers -join ',') 'gapless numbers'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.metal-settlement.rejected' and organization_id = '$($jw.Company)';" 'nexora_audit') -ge 2 } 30 'rejections audited'
}

Invoke-TestCase 'MS-04' 'Stock refusal: Inventory''s consumer held back (processed-event insert revoked) until the message is dead-lettered, the lot reduced by an adjustment meanwhile, the replay -> JobWorkStockRefusedV1, stock Failed with the reason, no accounting event; Retry stock after the weight is back -> Issued and the journal; retry audited' {
    $lot = New-MsLot 5
    $fine = Get-MsFine
    $revoked = $false
    try {
        Invoke-Sql 'REVOKE INSERT ON inventory.processed_integration_events FROM nexora_inventory_app;' -Database $InvDb | Out-Null
        $revoked = $true
        $since = (Get-Date).ToUniversalTime().AddSeconds(-5)
        $r = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $lot 1.001)))
        $ms.Refused = $r.Draft.id
        Wait-MsStatus $ms.Refused 'Posted|Pending|*' 60
        $dead = $null
        Wait-Until {
            $script:msDead = @((Invoke-Api GET "$InventoryUrl/api/v1/admin/dead-letters?limit=200").Json.data | Where-Object { $_.messageType -like '*MetalSettlementPostedV1*' -and [datetimeoffset]$_.failedAt -gt $since -and -not $_.replayPending })
            $script:msDead.Count -ge 1
        } 90 'settlement message dead-lettered in Inventory'
        $dead = $script:msDead[0].id
        Invoke-Sql 'GRANT INSERT ON inventory.processed_integration_events TO nexora_inventory_app;' -Database $InvDb | Out-Null
        $revoked = $false
        Invoke-MsAdjustment $lot 'Out' 4.5
        Assert-Equal '0.500' (Get-MsLotGross $lot) 'the lot no longer holds the settlement weight after the re-check'
        Assert-Equal 202 (Invoke-Api POST "$InventoryUrl/api/v1/admin/dead-letters/$dead/replay").Code 'replay accepted'
    }
    finally {
        if ($revoked) { Invoke-Sql 'GRANT INSERT ON inventory.processed_integration_events TO nexora_inventory_app;' -Database $InvDb | Out-Null }
    }
    Wait-MsStatus $ms.Refused 'Posted|Failed|*'
    Assert-True ([bool](Get-JwScalar "select stock_message from purchasing.metal_settlements where id = '$($ms.Refused)';")) 'reason kept'
    Assert-Equal '0|Pending' (Get-JwScalar "select (select count(*) from purchasing.purchase_accounting_events where settlement_id = '$($ms.Refused)')||'|'||accounting_status from purchasing.metal_settlements where id = '$($ms.Refused)';") 'no accounting event'
    Assert-Equal (Format-JwWeight ($fine - 1)) (Format-JwWeight (Get-MsFine)) 'the owed metal stays settled in Purchasing'

    Invoke-MsAdjustment $lot 'In' 1
    $current = Get-MsSettlement $ms.Refused
    $retry = Invoke-JwAs $ms.Settler POST "metal-settlements/$($ms.Refused)/retry-stock" @{ rowVersion = $current.rowVersion }
    Assert-Equal 200 $retry.Code "retry ($($retry.Body))"
    Wait-MsStatus $ms.Refused 'Posted|Issued|Posted'
    Assert-Equal '1' (Get-JwEngineScalar "select count(*) from engine.journals where source_document_id = '$($ms.Refused)';") 'journal after the retry'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.metal-settlement.stock-retried' and entity_id = '$($ms.Refused)';" 'nexora_audit') -ge 1 } 30 'retry audited'
}

Invoke-TestCase 'MS-05' 'Final settlement: the rest of the owed fine clears the balance exactly and takes the whole remaining owed value (balance 0.000, owed value 0.00); an issue to K1 is allowed again; posted settlements are immutable (guard)' {
    $owedFine = Get-MsFine
    $owedValue = Get-MsValue
    $r = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $jw.Lot (Get-MsGross $owedFine))))
    Wait-MsStatus $r.Draft.id 'Posted|Issued|Posted'
    Assert-Equal "$(Format-JwWeight $owedFine)|$(Format-JwMoney $owedValue)" (Get-JwScalar "select total_fine_weight::numeric(14,3)||'|'||payable_relieved::numeric(19,2) from purchasing.metal_settlements where id = '$($r.Draft.id)';") 'the whole remaining owed value'
    Assert-Equal '0.000|0.000|0.00' (Get-MsOwed) 'K1 settled'
    Assert-Equal "0.000|0.00" (Get-JwScalar "select coalesce(sum(debit_weight - credit_weight), 0)::numeric(14,3)||'|'||coalesce(sum(owed_value_change), 0)::numeric(19,2) from purchasing.karigar_metal_ledger where party_id = '$($jw.K1)' and unit_id = '$($jw.B1)' and metal_id = '$($jw.XAU)';") 'ledger sums to the balance and the owed value'
    $issue = Invoke-JwPost $jw.Admin 'metal-issues' (New-JwMetal 'Issue' $jw.K1 @((New-JwIssueLine $jw.Lot 1)))
    Assert-Equal 200 $issue.Post.Code "issue to K1 allowed again ($($issue.Post.Body))"
    Wait-JwStatus 'karigar_metal_documents' $issue.Draft.id 'Posted|Issued|Posted' 120
    $guard = Invoke-Sql "update purchasing.metal_settlements set note = 'RT' where id = '$($ms.Partial)';" -Database $jwDb -AllowFailure
    Assert-True ($guard.Code -ne 0 -and $guard.Output -like '*record_immutable*') 'a posted settlement cannot change'
    $guard = Invoke-Sql "update purchasing.metal_settlement_lines set gross_weight = 1 where settlement_id = '$($ms.Partial)';" -Database $jwDb -AllowFailure
    Assert-True ($guard.Code -ne 0 -and $guard.Output -like '*record_immutable*') 'its lines cannot change'
    $guard = Invoke-Sql "delete from purchasing.metal_settlements where id = '$($ms.Partial)';" -Database $jwDb -AllowFailure
    Assert-True ($guard.Code -ne 0) 'nor be removed'
}

Invoke-TestCase 'MS-06' 'Permissions and scope: settling 403 without purchasing.metal.settle; reading 403 without purchasing.metal.view; the payment supplier list carries no metal without it; money masked without inventory.cost.view; another branch 404 and an empty list; audited export' {
    Assert-Equal 403 (Invoke-JwAs $ms.Viewer POST 'metal-settlements' (New-MsSettlement @((New-MsLine $jw.Lot 1)))).Code 'viewer cannot settle'
    Assert-Equal 403 (Invoke-JwAs $ms.Viewer POST "metal-settlements/$($ms.Partial)/retry-stock" @{ rowVersion = 1 }).Code 'viewer cannot retry'
    Assert-Equal 200 (Invoke-JwAs $ms.Viewer GET "metal-settlements/form/settlement-lots?unitId=$($jw.B1)&metalId=$($jw.XAU)").Code 'lots under purchasing.metal.view'
    Assert-Equal 403 (Invoke-JwAs $ms.Payer GET 'metal-settlements').Code 'no metal view: list 403'
    Assert-Equal 403 (Invoke-JwAs $jw.Outsider GET "metal-settlements/$($ms.Partial)").Code 'outsider 403'
    $plain = @((Invoke-JwAs $ms.Payer GET "form/payment-suppliers?q=$([uri]::EscapeDataString("K1-$jwTag"))&unitId=$($jw.B1)").Json.data | Where-Object id -eq $jw.K1)[0]
    Assert-Equal '0' "$(@($plain.metalBalances).Count)" 'no metal balances without purchasing.metal.view'

    $masked = Get-MsSettlement $ms.Partial $ms.Clerk
    Assert-Equal '|||' "$($masked.payableRelieved)|$($masked.inventoryCost)|$($masked.gainLoss)|$($masked.lines[0].stockValue)" 'money masked without inventory.cost.view'
    $listed = @((Invoke-JwAs $ms.Clerk GET 'metal-settlements?pageSize=50').Json.data.items | Where-Object id -eq $ms.Partial)[0]
    Assert-Equal '|' "$($listed.payableRelieved)|$($listed.gainLoss)" 'masked in the list'
    $p = (Invoke-JwAs $ms.Clerk POST 'metal-settlements/preview' (New-MsSettlement @((New-MsLine $jw.Lot 1)))).Json
    Assert-Equal 'False' "$([bool]$p.data.payableRelieved)" 'preview masks the payable relieved'
    Assert-Equal '144764.77' (Format-JwMoney (Get-MsSettlement $ms.Partial).payableRelieved) 'shown with inventory.cost.view'

    Assert-Equal 404 (Invoke-JwAs $jw.B3User GET "metal-settlements/$($ms.Partial)").Code 'another branch 404'
    Assert-Equal '0' "$((Invoke-JwAs $jw.B3User GET 'metal-settlements').Json.data.totalCount)" 'another branch lists none'
    Assert-Equal 200 (Invoke-JwAs $ms.Settler GET 'metal-settlements/export').Code 'export'
    Assert-Equal 403 (Invoke-JwAs $ms.Approver GET 'metal-settlements/export').Code 'export needs purchasing.metal.export'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.metal-settlement.exported' and organization_id = '$($jw.Company)';" 'nexora_audit') -ge 1 } 30 'export audited'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'MS-07' 'Outage: Inventory stopped -> settlement preview and save 503 with nothing saved; a settlement posted before the stop gets its stock document and journal after the restart' {
        # New owed metal for K1: a chain of 3.000 g 22K (consumption 2.928) against the 0.999 g held since MS-05.
        $order = New-JwOpenOrder $jw.K1 @((New-JwOrderLine $jw.CHAIN 1))
        $receipt = Invoke-JwPost $jw.Admin 'job-receipts' (New-JwReceipt $order.id @((New-JwPiece $order.lines[0].id 3 0 (New-JwHuid))))
        Assert-Equal 200 $receipt.Post.Code "receipt posted ($($receipt.Post.Body))"
        Wait-JwStatus 'job_receipts' $receipt.Draft.id 'Posted|Issued|*' 120
        Assert-True ([decimal](Get-MsOwed).Split('|')[1] -ge 1) 'K1 owes metal again'
        $posted = Invoke-MsPost $ms.Settler (New-MsSettlement @((New-MsLine $jw.Lot 1.001)))
        Wait-MsStatus $posted.Draft.id 'Posted|*' 60
        $before = Get-JwScalar "select count(*) from purchasing.metal_settlements where organization_id = '$($jw.Company)';"
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 503 (Invoke-JwAs $ms.Settler POST 'metal-settlements/preview' (New-MsSettlement @((New-MsLine $jw.Lot 0.5)))).Code 'preview unavailable'
            Assert-Equal 503 (Invoke-JwAs $ms.Settler POST 'metal-settlements' (New-MsSettlement @((New-MsLine $jw.Lot 0.5)))).Code 'save unavailable'
            Assert-Equal $before (Get-JwScalar "select count(*) from purchasing.metal_settlements where organization_id = '$($jw.Company)';") 'nothing saved'
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            Wait-MsStatus $posted.Draft.id 'Posted|Issued|Posted'
            Assert-Equal '1' (Get-JwEngineScalar "select count(*) from engine.journals where source_document_id = '$($posted.Draft.id)';") 'journal after the restart'
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
    }
}
