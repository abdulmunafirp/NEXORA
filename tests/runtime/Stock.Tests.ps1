<#
.SYNOPSIS
    Stock management runtime tests (Phase 4, Sprint 19 C4). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    ST-00..ST-16 (StockManagement.md s1.15): schema and set-up; opening receipts (weights, tag / lot / document numbers, gapless
    numbering, no financial year); tagging from an untagged lot (cost shares); HUID; the append-only ledger and the summary;
    reservations (harness and gRPC); transfers within and between branches; adjustments with and without Workflow approval;
    accounting events and answers from the Engine; melting; stock counts; valuation and cost visibility; permissions and branch
    scope; tag labels; and with -IncludeOutageTests the Engine, Accounting Configuration and Inventory outages.

    One company with branches B1 and B2 runs the whole story, so the tests run in order. Amounts are chosen so every value is
    exact (cost shares, pool averages, melt loss).

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$stTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$st = @{}
$stApi = "$InvApi/stock"
$stAcctDb = 'nexora_acct_config'
$stEngineDb = 'nexora_acct_engine'
$stToday = Get-Date
$stFyStart = if ($stToday.Month -ge 4) { $stToday.Year } else { $stToday.Year - 1 }
$stFy = '{0:00}-{1:00}' -f ($stFyStart % 100), (($stFyStart + 1) % 100)

# All inventory keys of C4 except the two approvals (the initiator is never the approver).
$stOperate = @('inventory.master.view', 'inventory.master.configure', 'inventory.stock.view', 'inventory.stock.export', 'inventory.receipt.create', 'inventory.tag.create',
    'inventory.tag.print', 'inventory.transfer.create', 'inventory.transfer.receive', 'inventory.adjustment.create', 'inventory.adjustment.post', 'inventory.melt.create',
    'inventory.melt.post', 'inventory.count.manage')

function Invoke-StAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$stApi/$Path" $Body }

function Invoke-StMaster($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$InvApi/$Path" $Body }

function Get-StId([string] $Table, [string] $Code) { Get-InvScalar "select id from inventory.$Table where organization_id = '$($st.Company)' and code = '$Code';" }

function Get-StAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($st.Company)' and code = '$Code';" $stAcctDb }

# A line of a stock document; $Values sets the fields used.
function New-StLine([hashtable] $Values) {
    $line = [ordered]@{ kind = $null; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $null; designId = $null; purityId = $null; description = $null
        stoneDetails = $null; purityPercent = $null; grossWeight = $null; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null; costStone = $null
        costHallmark = $null; costValue = $null; locationId = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

function New-StDocument([string] $Unit, [object[]] $Lines, [hashtable] $Extra = @{}) {
    $document = [ordered]@{ unitId = $Unit; documentDate = $null; reason = $null; note = $null; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $document[$k] = $Extra[$k] }
    $document
}

# Creates the draft and runs its action (post / dispatch / submit); returns the action's response.
function Invoke-StDocument($User, [string] $Route, $Document, [string] $Action) {
    $created = Invoke-StAs $User POST $Route $Document
    Assert-Equal 201 $created.Code "draft $Route ($($created.Body))"
    Invoke-StAs $User POST "$Route/$($created.Json.data.id)/$Action" @{ rowVersion = $created.Json.data.rowVersion }
}

function Get-StDocumentStatus([string] $Id) { Get-InvScalar "select status||'|'||accounting_status from inventory.stock_documents where id = '$Id';" }

function Get-StPiece([string] $Id) { (Invoke-StAs $st.Admin GET "pieces/$Id").Json.data.piece }

function Get-StLot([string] $Id) { (Invoke-StAs $st.Admin GET "lots/$Id").Json.data.lot }

function Get-StPool { @((Invoke-StAs $st.Admin GET 'pools').Json.data | Where-Object metalCode -eq 'XAU')[0] }

function Get-StMoney([decimal] $Value) { [decimal]::Round($Value, 2, [MidpointRounding]::AwayFromZero) }

function Get-StInstance([string] $DocumentId) {
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$DocumentId' order by created_at desc limit 1;" 'nexora_workflow') } 60 "approval instance of $DocumentId"
    Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$DocumentId' order by created_at desc limit 1;" 'nexora_workflow'
}

function Invoke-StDecision($User, [string] $DocumentId, [string] $Decision) {
    $instance = Get-StInstance $DocumentId
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

function New-StRule([string] $Event, [string] $Component, [string] $Side, [string] $Account, $Category = $null) {
    $r = Invoke-InvAs $st.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = $Event; component = $Component; side = $Side; accountSource = 'Fixed'; ledgerAccountId = $Account; itemCategory = $Category }
    Assert-Equal 201 $r.Code "mapping $Event $Component $Side $Category ($($r.Body))"
}

# The accounting event of a document (published by Inventory) and the Engine's journal for it.
function Get-StAccounting([string] $Route, [string] $Id) { @((Invoke-StAs $st.Admin GET "$Route/$Id").Json.data.accounting)[0] }

# The journal lines of an event as code:debit:credit (2 decimals), ordered by code, debit, credit; the codes come from the test's accounts.
function Get-StJournalLines([string] $EventId) {
    $codes = @{ "$($st.Inventory)" = '1131'; "$($st.NecklaceInventory)" = '1141'; "$($st.Loss)" = '5100' }
    $rows = foreach ($row in (Invoke-Sql "select l.ledger_account_id||'|'||l.debit::numeric(19,2)||'|'||l.credit::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_event_id = '$EventId';" -Scalar -Database $stEngineDb)) {
        if ($row) { $p = "$row".Split('|'); [pscustomobject]@{ Code = $codes[$p[0]]; Debit = [decimal]$p[1]; Credit = [decimal]$p[2] } }
    }
    (@($rows) | Sort-Object Code, Debit, Credit | ForEach-Object { "$($_.Code):$(Format-StMoney $_.Debit):$(Format-StMoney $_.Credit)" }) -join ','
}

function Format-StMoney([decimal] $Value) { $Value.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$st += New-InvCompany "RT-ST-$stTag" "RT stock $stTag" @('B1', 'B2')

Write-Host "`n[ST] Stock management (Inventory service)" -ForegroundColor Cyan

Invoke-TestCase 'ST-00' 'Schema and set-up: stock tables, checks, indexes and guard triggers; runtime grants; the 22 inventory.* keys and the stock settings; chart, financial year, template, warehouses and locations in two branches; mapping rules; users' {
    Assert-Equal 'metal_cost_pools,stock_accounting_events,stock_code_sequences,stock_document_lines,stock_document_sequences,stock_documents,stock_lots,stock_movements,stock_pieces,stock_reservations' `
        ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'inventory' and (table_name like 'stock\_%' or table_name = 'metal_cost_pools') order by table_name;" -Scalar -Database $InvDb) -join ',') 'stock tables'
    Assert-Equal '36' (Get-InvScalar "select count(*) from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'inventory' and c.contype = 'c' and (c.conname like 'ck\_stock\_%' or c.conname like 'ck\_metal\_cost\_pools\_%');") 'stock check constraints'
    Assert-Equal '7' (Get-InvScalar "select count(*) from pg_indexes where schemaname = 'inventory' and indexname in ('ux_stock_pieces_tag_ci','ux_stock_lots_no_ci','ix_stock_pieces_search','ux_stock_pieces_huid','ux_stock_documents_open_count','ux_stock_reservations_active','ux_stock_documents_number');") 'stock indexes'
    Assert-Equal '6' (Get-InvScalar "select count(*) from pg_trigger where tgname in ('stock_documents_guard','stock_document_lines_guard','stock_pieces_guard','stock_lots_guard','stock_movements_guard','stock_reservations_guard');") 'guard triggers'
    Assert-Equal 'false|false|false|true|false' (Get-InvScalar "select has_table_privilege('nexora_inventory_app','inventory.stock_movements','DELETE')||'|'||has_table_privilege('nexora_inventory_app','inventory.stock_movements','TRUNCATE')||'|'||has_table_privilege('nexora_inventory_app','inventory.stock_pieces','DELETE')||'|'||has_table_privilege('nexora_inventory_app','inventory.stock_document_lines','DELETE')||'|'||has_table_privilege('nexora_inventory_app','inventory.stock_documents','DELETE');") 'runtime grants (DELETE only on draft lines)'
    Wait-InvCatalogue
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where key in ('numbering.stock-receipt.format','numbering.stock-tagging.format','numbering.stock-transfer.format','numbering.stock-adjustment.format','numbering.melt.format','numbering.stock-count.format','numbering.tag.format','numbering.lot.format','inventory.reservation.minutes','inventory.melt.gain-tolerance-grams') and active;" 'nexora_config') -eq '10' } 60 'ten stock settings registered'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($st.Company)','$($st.B1)','$($st.B2)');") -eq '3' } 60 'units known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($st.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'

    $accounts = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view', 'accounts.event.configure',
        'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.journal.view')
    $st.Admin = New-InvUser $stTag $st.Company 'admin' ($stOperate + @('inventory.cost.view', 'config.setting.view', 'config.setting.configure', 'workflow.rule.view', 'workflow.rule.configure', 'workflow.approval.view', 'workflow.approval.decide') + $accounts)
    $st.Approver = New-InvUser $stTag $st.Company 'approver' @('inventory.stock.view', 'inventory.adjustment.approve', 'inventory.melt.approve', 'workflow.approval.view', 'workflow.approval.decide')
    $st.NoCost = New-InvUser $stTag $st.Company 'nocost' $stOperate
    $st.Viewer = New-InvUser $stTag $st.Company 'viewer' @('inventory.stock.view')
    $st.Outsider = New-InvUser $stTag $st.Company 'outsider' @('inventory.master.view')
    $st.B1User = New-InvUser $stTag $st.Company 'branch1' @('inventory.stock.view', 'inventory.transfer.create', 'inventory.transfer.receive')
    $st.B2User = New-InvUser $stTag $st.Company 'branch2' @('inventory.stock.view', 'inventory.transfer.create', 'inventory.transfer.receive')
    foreach ($pair in @(@($st.B1User, $st.B1), @($st.B2User, $st.B2))) {
        $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($pair[0].Id)/data-scopes?organizationId=$($st.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $pair[1]; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
        Assert-Equal 200 $scope.Code "data scope of $($pair[0].Username) ($($scope.Body))"
    }

    Assert-Equal 200 (Invoke-InvAs $st.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $st.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$stFyStart"; startDate = "$stFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year $stFyStart-04-01 ($($year.Body))"
    # Documents default to today: open every period of the year (only the first is Open after creation).
    foreach ($period in @((Invoke-InvAs $st.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        $opened = Invoke-InvAs $st.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }
        Assert-Equal 200 $opened.Code "period $($period.name) opened ($($opened.Body))"
    }
    Assert-Equal 200 (Invoke-StMaster $st.Admin POST 'apply-template').Code 'inventory template'
    foreach ($c in 'NECKLACE', 'RING', 'CHAIN', 'BULLION', 'OLDGOLD') { $st[$c] = Get-StId 'item_categories' $c }
    $st.P22 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($st.Company)' and m.code = 'XAU' and p.code = '22K';"
    $st.P24 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($st.Company)' and m.code = 'XAU' and p.code = '24K';"

    $w1 = Invoke-StMaster $st.Admin POST 'warehouses' @{ unitId = $st.B1; code = "SW1$stTag"; name = 'RT stock B1' }
    Assert-Equal 201 $w1.Code "B1 warehouse ($($w1.Body))"
    $w2 = Invoke-StMaster $st.Admin POST 'warehouses' @{ unitId = $st.B2; code = "SW2$stTag"; name = 'RT stock B2' }
    Assert-Equal 201 $w2.Code "B2 warehouse ($($w2.Body))"
    foreach ($l in @(@('SR1', $w1, 'Showroom'), @('SF1', $w1, 'Safe'), @('X1', $w1, 'Showroom'), @('SR2', $w2, 'Showroom'))) {
        $r = Invoke-StMaster $st.Admin POST 'locations' @{ warehouseId = $l[1].Json.data.id; code = $l[0]; name = "RT $($l[0])"; type = $l[2]; partyId = $null }
        Assert-Equal 201 $r.Code "location $($l[0]) ($($r.Body))"
        $st[$l[0]] = $r.Json.data.id
    }
    $st.Transit1 = Get-InvScalar "select id from inventory.locations where warehouse_id = '$($w1.Json.data.id)' and code = 'TRANSIT';"

    # Increase Dr only for BULLION, so an increase of another category misses its mapping (ST-08); NECKLACE decreases have their own account.
    $st.Inventory = Get-StAccount '1131'; $st.NecklaceInventory = Get-StAccount '1141'; $st.Loss = Get-StAccount '5100'
    New-StRule 'STOCK_ADJUSTMENT_POSTED' 'Decrease' 'Dr' $st.Loss
    New-StRule 'STOCK_ADJUSTMENT_POSTED' 'Decrease' 'Cr' $st.Inventory
    New-StRule 'STOCK_ADJUSTMENT_POSTED' 'Decrease' 'Cr' $st.NecklaceInventory 'NECKLACE'
    New-StRule 'STOCK_ADJUSTMENT_POSTED' 'Increase' 'Cr' $st.Loss
    New-StRule 'STOCK_ADJUSTMENT_POSTED' 'Increase' 'Dr' $st.Inventory 'BULLION'
    New-StRule 'METAL_LOSS_POSTED' 'InputCost' 'Cr' $st.Inventory
    New-StRule 'METAL_LOSS_POSTED' 'OutputCost' 'Dr' $st.Inventory
    New-StRule 'METAL_LOSS_POSTED' 'MeltLoss' 'Dr' $st.Loss
}

Invoke-TestCase 'ST-01' 'Opening receipt: pieces and lots with net / fine weights, tag and lot numbers from the formats, SR/yy-yy/0001 then 0002 (gapless after a failed posting), movements, pool, no accounting event, audit; no financial year -> 422; validation codes' {
    $piece = @{ direction = 'In'; kind = 'Piece'; locationId = $st.SR1 }
    $badStone = New-StDocument $st.B1 @((New-StLine ($piece + @{ categoryId = $st.RING; description = 'Bad'; grossWeight = 2; stoneWeight = 2; costMetal = 1 })))
    Assert-InvError (Invoke-StAs $st.Admin POST 'receipts/preview' $badStone) 400 'stock.line_invalid' 'stone weight not below gross'
    Assert-InvError (Invoke-StAs $st.Admin POST 'receipts/preview' (New-StDocument $st.B1 @((New-StLine @{ kind = 'Box'; categoryId = $st.RING; grossWeight = 1 })))) 400 'stock.line_invalid' 'unknown kind'
    Assert-InvError (Invoke-StAs $st.Admin POST 'receipts/preview' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; kind = 'Piece'; locationId = $st.SR1; categoryId = $st.RING; description = 'Out'; grossWeight = 1 })))) 400 'stock.line_invalid' 'Out line on a receipt'

    # No financial year for the date: 422, nothing numbered.
    $early = Invoke-StDocument $st.Admin 'receipts' (New-StDocument $st.B1 @((New-StLine ($piece + @{ categoryId = $st.RING; description = 'Early'; grossWeight = 1; costMetal = 1 }))) @{ documentDate = "$($stFyStart - 3)-06-01" }) 'post'
    Assert-InvError $early 422 'period.not_found' 'posting without a financial year'
    Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.stock_document_sequences where organization_id = '$($st.Company)';") 'no number consumed'

    $lines = @(
        (New-StLine ($piece + @{ categoryId = $st.NECKLACE; description = 'RT necklace'; grossWeight = 20; stoneWeight = 2; huid = 'ab12cd'; costMetal = 100000; costMaking = 10000; costStone = 5000; costHallmark = 45 })),
        (New-StLine ($piece + @{ categoryId = $st.RING; description = 'RT ring A'; grossWeight = 5; costMetal = 30000; costMaking = 3000 })),
        (New-StLine ($piece + @{ categoryId = $st.RING; description = 'RT ring B'; grossWeight = 6; costMetal = 36000 })),
        (New-StLine ($piece + @{ categoryId = $st.CHAIN; description = 'RT chain'; grossWeight = 10; costMetal = 60000 })),
        (New-StLine ($piece + @{ categoryId = $st.RING; description = 'RT ring C'; grossWeight = 4; costMetal = 20000 })),
        (New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.BULLION; grossWeight = 100; costValue = 1000000; locationId = $st.SR1 }),
        (New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.NECKLACE; grossWeight = 50; costValue = 300000; locationId = $st.SR1 }),
        (New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.RING; grossWeight = 20; costValue = 120000; locationId = $st.SR1 }))
    $posted = Invoke-StDocument $st.Admin 'receipts' (New-StDocument $st.B1 $lines) 'post'
    Assert-Equal 200 $posted.Code "receipt posted ($($posted.Body))"
    $r1 = $posted.Json.data
    Assert-Equal "Posted|SR/$stFy/0001|NotRequired|0" "$($r1.status)|$($r1.number)|$($r1.accountingStatus)|$(@($r1.accounting).Count)" 'number 0001 after the failed posting, no accounting event'
    $st.R1 = $r1.id
    $byLine = @{}; foreach ($l in $r1.lines) { $byLine[[int]$l.lineNo] = $l }
    $st.NecklacePiece = $byLine[1].pieceId; $st.RingA = $byLine[2].pieceId; $st.RingB = $byLine[3].pieceId; $st.ChainPiece = $byLine[4].pieceId; $st.RingC = $byLine[5].pieceId
    $st.BullionLot = $byLine[6].lotId; $st.UntaggedLot = $byLine[7].lotId; $st.RingLot = $byLine[8].lotId
    $necklace = Get-StPiece $st.NecklacePiece
    Assert-Equal '18|16.488|AB12CD|115045|InStock' "$(Format-InvNumber $necklace.netWeight)|$(Format-InvNumber $necklace.fineWeight)|$($necklace.huid)|$(Format-InvNumber $necklace.costTotal)|$($necklace.status)" 'necklace net, fine, HUID, cost'
    Assert-True ($necklace.tagNo -match "^RT-ST-$stTag-B1\d{6}$") "tag from {BRANCH}{SEQ:6} ($($necklace.tagNo))"
    $st.Tags = @{}; foreach ($k in 'Necklace', 'RingA', 'RingB', 'Chain', 'RingC') { $st.Tags[$k] = (Get-StPiece $st[$k]).tagNo }
    $bullion = Get-StLot $st.BullionLot
    Assert-Equal 'Average|99.9|Open' "$($bullion.valuation)|$(Format-InvNumber $bullion.fineWeight)|$($bullion.status)" 'BULLION is an Average lot'
    Assert-True ($bullion.lotNo -match "^LRT-ST-$stTag-B1\d{6}$") "lot number from L{BRANCH}{SEQ:6} ($($bullion.lotNo))"
    Assert-Equal 'Specific|45.8|300000' "$((Get-StLot $st.UntaggedLot).valuation)|$(Format-InvNumber (Get-StLot $st.UntaggedLot).fineWeight)|$(Format-InvNumber (Get-StLot $st.UntaggedLot).openCost)" 'untagged jewellery lot keeps its specific cost'
    Assert-Equal '8|Receipt' (Get-InvScalar "select count(*)||'|'||string_agg(distinct movement_type, ',') from inventory.stock_movements where document_id = '$($st.R1)';") 'one Receipt movement per line'
    $pool = Get-StPool
    Assert-Equal '99.9|1000000' "$(Format-InvNumber $pool.fineWeight)|$(Format-InvNumber $pool.value)" 'gold pool after the receipt'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.receipt.posted' and entity_id = '$($st.R1)' and user_id = '$($st.Admin.Id)';" 'nexora_audit') -eq 1 } 30 'posting audited'
}

Invoke-TestCase 'ST-02' 'Tagging: pieces from an untagged lot with cost shares (the last piece takes the rest), the lot emptied and closed; more than the lot 409; a metal lot refused' {
    $tagLine = { param($d, $g, $s) New-StLine @{ direction = 'In'; kind = 'Piece'; description = $d; grossWeight = $g; stoneWeight = $s; locationId = $st.SR1 } }
    Assert-InvError (Invoke-StAs $st.Admin POST 'taggings/preview' (New-StDocument $st.B1 @((& $tagLine 'Too much' 51 0)) @{ sourceLotId = $st.UntaggedLot })) 409 'stock.lot_insufficient' 'more than the lot holds'
    Assert-InvError (Invoke-StAs $st.Admin POST 'taggings/preview' (New-StDocument $st.B1 @((& $tagLine 'Metal' 1 0)) @{ sourceLotId = $st.BullionLot })) 400 'stock.lot_invalid' 'metal lot'
    $posted = Invoke-StDocument $st.Admin 'taggings' (New-StDocument $st.B1 @((& $tagLine 'RT tagged 1' 20 0), (& $tagLine 'RT tagged 2' 15 1), (& $tagLine 'RT tagged 3' 16 0)) @{ sourceLotId = $st.UntaggedLot }) 'post'
    Assert-Equal 200 $posted.Code "tagging posted ($($posted.Body))"
    Assert-Equal "Posted|TG/$stFy/0001" "$($posted.Json.data.status)|$($posted.Json.data.number)" 'tagging number'
    $st.Tagged = @{}; foreach ($l in $posted.Json.data.lines) { $st.Tagged[[int]$l.lineNo] = $l.pieceId }
    Assert-Equal '120000|84000|96000' ((1..3 | ForEach-Object { Format-InvNumber (Get-StPiece $st.Tagged[$_]).costTotal }) -join '|') 'cost shares by fine weight, the last piece takes the rest'
    $lot = Get-StLot $st.UntaggedLot
    Assert-Equal 'Closed|0|0' "$($lot.status)|$(Format-InvNumber $lot.openGrossWeight)|$(Format-InvNumber $lot.openCost)" 'lot emptied and closed'
    Assert-Equal 'TagIssue:3,TagReceipt:3' (Get-InvScalar "select string_agg(movement_type||':'||n, ',' order by movement_type) from (select movement_type, count(*) n from inventory.stock_movements where document_id = '$($posted.Json.data.id)' group by movement_type) m;") 'lot issues and piece receipts'
    $st.Tags.Tagged3 = (Get-StPiece $st.Tagged[3]).tagNo
}

Invoke-TestCase 'ST-03' 'HUID: format checked and stored in upper case, unique per company ignoring case (409), set later with audit; a receipt repeating a HUID 409' {
    $ring = Get-StPiece $st.RingA
    Assert-InvError (Invoke-StAs $st.Admin PUT "pieces/$($st.RingA)/huid" @{ huid = 'abc'; hallmarkedOn = $null; rowVersion = $ring.rowVersion }) 400 'stock.huid_invalid' 'HUID format'
    $set = Invoke-StAs $st.Admin PUT "pieces/$($st.RingA)/huid" @{ huid = 'zz9yy8'; hallmarkedOn = $stToday.ToString('yyyy-MM-dd'); rowVersion = $ring.rowVersion }
    Assert-Equal '200|ZZ9YY8' "$($set.Code)|$($set.Json.data.huid)" "HUID set later ($($set.Body))"
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.piece.huid-changed' and entity_id = '$($st.RingA)';" 'nexora_audit') -eq 1 } 30 'HUID change audited'
    $other = Get-StPiece $st.RingB
    Assert-InvError (Invoke-StAs $st.Admin PUT "pieces/$($st.RingB)/huid" @{ huid = 'ab12CD'; hallmarkedOn = $null; rowVersion = $other.rowVersion }) 409 'stock.huid_duplicate' 'HUID of the necklace (other case)'
    $dup = New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; kind = 'Piece'; categoryId = $st.RING; description = 'Dup'; grossWeight = 1; huid = 'ZZ9YY8'; costMetal = 1; locationId = $st.SR1 }))
    Assert-InvError (Invoke-StAs $st.Admin POST 'receipts/preview' $dup) 409 'stock.huid_duplicate' 'receipt repeating a HUID'
}

Invoke-TestCase 'ST-04' 'Ledger: UPDATE / DELETE of movements and of a posted document refused by the database; the summary per location equals the movements; StockMovementRecordedV1 published; the second receipt is 0002' {
    $movement = Get-InvScalar "select id from inventory.stock_movements where document_id = '$($st.R1)' limit 1;"
    $update = Invoke-Sql "update inventory.stock_movements set gross_weight = 1 where id = '$movement';" -Database $InvDb -AllowFailure
    Assert-True ($update.Code -ne 0 -and $update.Output -like '*record_immutable*') "movement UPDATE refused ($($update.Output))"
    $delete = Invoke-Sql "delete from inventory.stock_movements where id = '$movement';" -Database $InvDb -AllowFailure
    Assert-True ($delete.Code -ne 0 -and $delete.Output -like '*record_immutable*') "movement DELETE refused ($($delete.Output))"
    $doc = Invoke-Sql "update inventory.stock_documents set note = 'x' where id = '$($st.R1)';" -Database $InvDb -AllowFailure
    Assert-True ($doc.Code -ne 0 -and $doc.Output -like '*record_immutable*') "posted document UPDATE refused ($($doc.Output))"
    $docDelete = Invoke-Sql "delete from inventory.stock_documents where id = '$($st.R1)';" -Database $InvDb -AllowFailure
    Assert-True ($docDelete.Code -ne 0 -and $docDelete.Output -like '*record_immutable*') "posted document DELETE refused ($($docDelete.Output))"

    $ledger = @{}
    foreach ($row in (Invoke-Sql "select loc||'|'||sum(f)::numeric(19,3) from (select to_location_id loc, fine_weight f from inventory.stock_movements where organization_id = '$($st.Company)' and to_location_id is not null union all select from_location_id, -fine_weight from inventory.stock_movements where organization_id = '$($st.Company)' and from_location_id is not null) m group by loc having sum(f) <> 0;" -Scalar -Database $InvDb)) {
        if ($row) { $p = "$row".Split('|'); $ledger[$p[0]] = ([decimal]$p[1]).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture) }
    }
    $summary = @{}
    foreach ($row in @((Invoke-StAs $st.Admin GET "summary?unitId=$($st.B1)").Json.data)) { $summary[$row.locationId] = [decimal]$summary[$row.locationId] + [decimal]$row.fineWeight }
    Assert-True ($ledger.Count -gt 0) 'ledger has balances'
    foreach ($k in $ledger.Keys) { Assert-Equal $ledger[$k] ([decimal]$summary[$k]).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture) "summary of location $k = sum of movements" }

    $capture = "rt-st-$stTag"
    New-CaptureQueue $capture 'Nexora.Contracts.IntegrationEvents.Inventory.StockMovementRecordedV1'
    try {
        $r2 = Invoke-StDocument $st.Admin 'receipts' (New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.BULLION; grossWeight = 50; costValue = 600000; locationId = $st.SR1 }))) 'post'
        Assert-Equal "200|SR/$stFy/0002" "$($r2.Code)|$($r2.Json.data.number)" "second receipt is 0002 ($($r2.Body))"
        Wait-Until { @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($r2.Json.data.id)*" }).Count -ge 1 } 30 'StockMovementRecordedV1 published'
    }
    finally { Remove-CaptureQueue $capture }
    $pool = Get-StPool
    $st.PoolAfterTwo = "$(Format-InvNumber $pool.fineWeight)|$(Format-InvNumber $pool.value)"
}

Invoke-TestCase 'ST-05' 'Reservations: reserve / release through the Development harness (service path); idempotent for the owner, another owner 409; a reserved piece refused by transfer, adjustment and melt; gRPC GetPieces / GetLots with a user token, Reserve / Release PermissionDenied; the expiry job releases' {
    $owner = [guid]::NewGuid().ToString()
    $reserve = @{ ownerType = 'SalesInvoice'; ownerId = $owner; pieceIds = @($st.RingB); tagNos = $null; expires = $false }
    $first = Invoke-InvAs $st.Admin POST "$InvApi/test/reservations" $reserve
    Assert-Equal 200 $first.Code "reserved ($($first.Body))"
    Assert-Equal 200 (Invoke-InvAs $st.Admin POST "$InvApi/test/reservations" $reserve).Code 'same owner again'
    Assert-Equal 'Reserved|1' (Get-InvScalar "select (select status from inventory.stock_pieces where id = '$($st.RingB)')||'|'||(select count(*) from inventory.stock_reservations where piece_id = '$($st.RingB)' and released_at is null);") 'one active reservation'
    $other = $reserve.Clone(); $other.ownerId = [guid]::NewGuid().ToString()
    Assert-InvError (Invoke-InvAs $st.Admin POST "$InvApi/test/reservations" $other) 409 'stock.piece_unavailable' 'another owner'
    $out = New-StLine @{ direction = 'Out'; pieceId = $st.RingB }
    Assert-InvError (Invoke-StAs $st.Admin POST 'transfers/preview' (New-StDocument $st.B1 @($out) @{ targetLocationId = $st.SF1 })) 409 'stock.piece_unavailable' 'transfer of a reserved piece'
    Assert-InvError (Invoke-StAs $st.Admin POST 'adjustments/preview' (New-StDocument $st.B1 @($out) @{ reason = 'RT reason text' })) 409 'stock.piece_unavailable' 'adjustment of a reserved piece'
    $meltOut = New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.OLDGOLD; purityId = $st.P22; grossWeight = 1; locationId = $st.SR1 }
    Assert-InvError (Invoke-StAs $st.Admin POST 'melts/preview' (New-StDocument $st.B1 @($out, $meltOut) @{ reason = 'RT reason text' })) 409 'stock.piece_unavailable' 'melt of a reserved piece'

    $probe = Invoke-InvProbe 'stock' $st.Admin.Token @($st.Company, $st.Tags.RingB, 'SalesInvoice', $owner)
    Assert-Equal "OK:$($st.Tags.RingB):Reserved:SalesInvoice" $probe['pieces'] 'GetPieces with a user token'
    Assert-True ($probe['lots'] -like 'OK:*') "GetLots with a user token ($($probe['lots']))"
    Assert-True ($probe['reserve'] -like 'PermissionDenied*') "Reserve refused for a user token ($($probe['reserve']))"
    Assert-True ($probe['release'] -like 'PermissionDenied*') "Release refused for a user token ($($probe['release']))"

    $released = Invoke-InvAs $st.Admin POST "$InvApi/test/reservations/release" @{ ownerType = 'SalesInvoice'; ownerId = $owner; pieceIds = $null }
    Assert-Equal '200|1' "$($released.Code)|$($released.Json.data.released)" 'released'
    Assert-Equal 'InStock|Owner' (Get-InvScalar "select (select status from inventory.stock_pieces where id = '$($st.RingB)')||'|'||(select release_reason from inventory.stock_reservations where piece_id = '$($st.RingB)' order by reserved_at desc limit 1);") 'piece back in stock'

    Assert-Equal 200 (Set-InvSetting $st.Admin 'inventory.reservation.minutes' 1).Code 'reservations expire after a minute'
    try {
        $expiring = Invoke-InvAs $st.Admin POST "$InvApi/test/reservations" @{ ownerType = 'SalesInvoice'; ownerId = [guid]::NewGuid().ToString(); pieceIds = @($st.RingB); tagNos = $null; expires = $true }
        Assert-Equal 200 $expiring.Code "expiring reservation ($($expiring.Body))"
        Assert-True ([bool](Get-InvScalar "select expires_at from inventory.stock_reservations where piece_id = '$($st.RingB)' and released_at is null;")) 'expiry time set'
        Wait-Until { (Get-InvScalar "select (select status from inventory.stock_pieces where id = '$($st.RingB)')||'|'||(select release_reason from inventory.stock_reservations where piece_id = '$($st.RingB)' order by reserved_at desc limit 1);") -eq 'InStock|Expired' } 150 'the expiry job released the piece'
    }
    finally { Set-InvSetting $st.Admin 'inventory.reservation.minutes' $null | Out-Null }
}

Invoke-TestCase 'ST-06' 'Transfers: within a branch in one step (piece moved, part of a lot split); between branches dispatch -> InTransit -> receive by the target branch (lot weight with its cost share); branch users see their side; target validation' {
    Assert-InvError (Invoke-StAs $st.Admin POST 'transfers/preview' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.RingA })) @{ targetLocationId = $st.Transit1 })) 400 'stock.location_invalid' 'in-transit target'
    Assert-InvError (Invoke-StAs $st.Admin POST 'transfers/preview' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.RingA })) @{ targetLocationId = $st.SR1 })) 400 'stock.location_invalid' 'piece already at the target'

    $within = Invoke-StDocument $st.Admin 'transfers' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.RingA }), (New-StLine @{ direction = 'Out'; lotId = $st.BullionLot; grossWeight = 30 })) @{ targetLocationId = $st.SF1 }) 'dispatch'
    Assert-Equal "200|Posted|ST/$stFy/0001" "$($within.Code)|$($within.Json.data.status)|$($within.Json.data.number)" "within the branch in one step ($($within.Body))"
    Assert-Equal "$($st.SF1)|InStock" "$((Get-StPiece $st.RingA).locationId)|$((Get-StPiece $st.RingA).status)" 'piece moved'
    Assert-Equal '70' (Format-InvNumber (Get-StLot $st.BullionLot).openGrossWeight) 'source lot keeps the rest'
    Assert-Equal '30|29.97' (Get-InvScalar "select gross_weight::numeric(19,3)::float8||'|'||fine_weight::numeric(19,3)::float8 from inventory.stock_lots where source_document_id = '$($within.Json.data.id)';") 'split lot at the target'
    Assert-Equal $st.PoolAfterTwo "$(Format-InvNumber (Get-StPool).fineWeight)|$(Format-InvNumber (Get-StPool).value)" 'a move leaves the pool unchanged'

    $between = Invoke-StDocument $st.Admin 'transfers' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.RingB }), (New-StLine @{ direction = 'Out'; lotId = $st.RingLot; grossWeight = 5 })) @{ targetLocationId = $st.SR2 }) 'dispatch'
    Assert-Equal "200|Dispatched" "$($between.Code)|$($between.Json.data.status)" "between branches: dispatched ($($between.Body))"
    $st.Between = $between.Json.data.id
    Assert-Equal "InTransit|$($st.Transit1)" "$((Get-StPiece $st.RingB).status)|$((Get-StPiece $st.RingB).locationId)" 'piece in transit'
    Assert-Equal '15|90000' "$(Format-InvNumber (Get-StLot $st.RingLot).openGrossWeight)|$(Format-InvNumber (Get-StLot $st.RingLot).openCost)" 'lot issued with its cost share (30000)'
    Wait-Until { @((Invoke-StAs $st.B2User GET 'transfers?incomingOnly=true').Json.data.items | Where-Object id -eq $st.Between).Count -eq 1 } 30 'the target branch sees the incoming transfer'
    Assert-True (@((Invoke-StAs $st.B1User GET 'transfers').Json.data.items | Where-Object id -eq $st.Between).Count -eq 1) 'the source branch sees its transfer'
    Assert-Equal 0 @((Invoke-StAs $st.B1User GET 'transfers?incomingOnly=true').Json.data.items | Where-Object id -eq $st.Between).Count 'not incoming for the source branch'
    Assert-Equal 404 (Invoke-StAs $st.B1User POST "transfers/$($st.Between)/receive" @{ rowVersion = $between.Json.data.rowVersion }).Code 'the source branch cannot receive'
    $received = Invoke-StAs $st.B2User POST "transfers/$($st.Between)/receive" @{ rowVersion = $between.Json.data.rowVersion }
    Assert-Equal '200|Received' "$($received.Code)|$($received.Json.data.status)" "received by the target branch ($($received.Body))"
    Assert-Equal "InStock|$($st.SR2)|$($st.B2)" "$((Get-StPiece $st.RingB).status)|$((Get-StPiece $st.RingB).locationId)|$((Get-StPiece $st.RingB).unitId)" 'piece in stock at the target'
    Assert-Equal '5|30000.00' (Get-InvScalar "select gross_weight::numeric(19,3)::float8||'|'||cost_received::numeric(19,2) from inventory.stock_lots where unit_id = '$($st.B2)';") 'received lot with the cost share'
    Assert-Equal 'TransferIn:2,TransferOut:2' (Get-InvScalar "select string_agg(movement_type||':'||n, ',' order by movement_type) from (select movement_type, count(*) n from inventory.stock_movements where document_id = '$($st.Between)' group by movement_type) m;") 'out and in movements'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.transfer.received' and entity_id = '$($st.Between)' and user_id = '$($st.B2User.Id)';" 'nexora_audit') -eq 1 } 30 'receipt audited for the receiving user'
}

Invoke-TestCase 'ST-07' 'Adjustments: values (piece cost, pool average, specific lot share); no Workflow rule -> approved and posted automatically; a value rule -> pending, an independent approver posts it, a rejection posts nothing; a line changed before approval -> Rejected stock.line_changed' {
    $preview = Invoke-StAs $st.Admin POST 'adjustments/preview' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.NecklacePiece }), (New-StLine @{ direction = 'Out'; lotId = $st.BullionLot; grossWeight = 10 }), (New-StLine @{ direction = 'Out'; lotId = $st.RingLot; grossWeight = 5 })) @{ reason = 'RT value check' })
    Assert-Equal 200 $preview.Code "preview ($($preview.Body))"
    $values = @($preview.Json.data.lines | Sort-Object lineNo | ForEach-Object { Format-InvNumber $_.value }) -join '|'
    Assert-Equal "115045|$(Format-InvNumber (Get-StMoney (1600000d * 9.99d / 149.85d)))|30000" $values 'piece cost, pool average, specific share'
    Assert-Equal '149.85|1600000' $st.PoolAfterTwo 'pool after two receipts at different costs'

    $auto = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; lotId = $st.BullionLot; grossWeight = 10 })) @{ reason = 'RT found weight' }) 'submit'
    Assert-Equal '200|Submitted' "$($auto.Code)|$($auto.Json.data.status)" "submitted ($($auto.Body))"
    $st.AutoAdjustment = $auto.Json.data.id
    Wait-Until { (Get-StDocumentStatus $st.AutoAdjustment) -like 'Posted|*' } 60 'no rule: approved and posted automatically'
    Assert-Equal "SA/$stFy/0001" (Get-InvScalar "select number from inventory.stock_documents where id = '$($st.AutoAdjustment)';") 'adjustment number at posting'
    Assert-Equal '159.84|1706666.67' "$(Format-InvNumber (Get-StPool).fineWeight)|$(Format-InvNumber (Get-StPool).value)" 'weight in at the pool average'

    $rule = Invoke-InvAs $st.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'inventory.adjustment'; name = "RT stock $stTag"; organizationUnitId = $null; amountFrom = 150000; amountTo = $null
        requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $st.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "Workflow rule ($($rule.Body))"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($st.Admin.Id)/roles" (@{ organizationId = $st.Company; roleIds = @($st.Admin.RoleId, $st.Approver.RoleId) } | ConvertTo-Json -Compress)).Code 'the initiator also holds the approver role'

    $pending = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.NecklacePiece }), (New-StLine @{ direction = 'Out'; pieceId = $st.Tagged[1] })) @{ reason = 'RT write-off' }) 'submit'
    Assert-Equal '200|Submitted|235045' "$($pending.Code)|$($pending.Json.data.status)|$(Format-InvNumber $pending.Json.data.totalValue)" "submitted with its value ($($pending.Body))"
    $id = $pending.Json.data.id
    Assert-InvError (Invoke-StAs $st.Admin POST 'transfers/preview' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.NecklacePiece })) @{ targetLocationId = $st.SF1 })) 409 'stock.piece_unavailable' 'a piece on a submitted adjustment is held'
    $self = Invoke-StDecision $st.Admin $id 'approve'
    Assert-True ($self.Code -ge 400) "the initiator cannot approve ($($self.Code))"
    Assert-Equal 'Submitted|NotRequired' (Get-StDocumentStatus $id) 'still pending'
    Assert-Equal 200 (Invoke-StDecision $st.Approver $id 'approve').Code 'independent approver approves'
    Wait-Until { (Get-StDocumentStatus $id) -like 'Posted|*' } 60 'posted after approval'
    Assert-Equal "$($st.Approver.Id)|WrittenOff" (Get-InvScalar "select (select approved_by from inventory.stock_documents where id = '$id')||'|'||(select status from inventory.stock_pieces where id = '$($st.NecklacePiece)');") 'approver recorded, piece written off'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.adjustment.posted' and entity_id = '$id';" 'nexora_audit') -eq 1 } 30 'posting audited'

    $rejected = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.Tagged[3] }), (New-StLine @{ direction = 'Out'; lotId = $st.BullionLot; grossWeight = 10 })) @{ reason = 'RT reject me' }) 'submit'
    Assert-Equal 'Submitted' $rejected.Json.data.status "pending ($($rejected.Body))"
    Assert-Equal 200 (Invoke-StDecision $st.Approver $rejected.Json.data.id 'reject').Code 'approver rejects'
    Wait-Until { (Get-StDocumentStatus $rejected.Json.data.id) -like 'Rejected|*' } 60 'rejected'
    Assert-Equal '0|InStock|80|1706666.67' "$(Get-InvScalar "select count(*) from inventory.stock_movements where document_id = '$($rejected.Json.data.id)';")|$((Get-StPiece $st.Tagged[3]).status)|$(Format-InvNumber (Get-StLot $st.BullionLot).openGrossWeight)|$(Format-InvNumber (Get-StPool).value)" 'a rejection posts nothing'

    $changed = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.BULLION; grossWeight = 20; costValue = 200000; locationId = $st.X1 })) @{ reason = 'RT changed' }) 'submit'
    Assert-Equal 'Submitted' $changed.Json.data.status "pending ($($changed.Body))"
    $x1 = @((Invoke-StMaster $st.Admin GET 'locations').Json.data | Where-Object id -eq $st.X1)[0]
    Assert-Equal 200 (Invoke-StMaster $st.Admin PUT "locations/$($st.X1)/status" @{ active = $false; rowVersion = $x1.rowVersion }).Code 'its location deactivated while it waits'
    Assert-Equal 200 (Invoke-StDecision $st.Approver $changed.Json.data.id 'approve').Code 'approved'
    Wait-Until { (Get-StDocumentStatus $changed.Json.data.id) -like 'Rejected|*' } 60 'rejected instead of posted'
    Assert-True ((Get-InvScalar "select rejection_reason from inventory.stock_documents where id = '$($changed.Json.data.id)';") -like 'stock.line_changed:*') 'reason stock.line_changed'
    Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.stock_movements where document_id = '$($changed.Json.data.id)';") 'nothing posted'
}

Invoke-TestCase 'ST-08' 'Accounting: STOCK_ADJUSTMENT_POSTED with two categories -> one journal with the category-specific inventory account; the document shows Posted and the journal number; a missing mapping -> Failed and a posting exception, reprocessed after the mapping -> Posted' {
    Wait-Until { (Get-StDocumentStatus $st.AutoAdjustment) -eq 'Posted|Posted' } 60 'the first adjustment is posted in the accounts'
    $two = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; lotId = $st.RingLot; grossWeight = 5 }), (New-StLine @{ direction = 'Out'; pieceId = $st.Tagged[2] })) @{ reason = 'RT two categories' }) 'submit'
    Assert-Equal 200 $two.Code "submitted ($($two.Body))"
    $id = $two.Json.data.id
    Wait-Until { (Get-StDocumentStatus $id) -eq 'Posted|Posted' } 90 'posted in stock and in the accounts'
    $acc = Get-StAccounting 'adjustments' $id
    Assert-Equal 'STOCK_ADJUSTMENT_POSTED|Posted' "$($acc.eventCode)|$($acc.status)" 'accounting event answered'
    Assert-True ([bool]$acc.journalNumber) "journal number shown ($($acc.journalNumber))"
    Assert-Equal '1131:0.00:30000.00,1141:0.00:84000.00,5100:30000.00:0.00,5100:84000.00:0.00' (Get-StJournalLines $acc.eventId) 'one journal: RING and NECKLACE credited to their accounts'

    $missing = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; kind = 'Piece'; categoryId = $st.RING; description = 'RT found ring'; grossWeight = 3; costMetal = 15000; locationId = $st.SR1 })) @{ reason = 'RT found stock' }) 'submit'
    Assert-Equal 200 $missing.Code "submitted ($($missing.Body))"
    $st.FoundRing = $null
    Wait-Until { (Get-StDocumentStatus $missing.Json.data.id) -eq 'Posted|Failed' } 90 'posted in stock, Failed in the accounts'
    $failed = Get-StAccounting 'adjustments' $missing.Json.data.id
    Assert-Equal 'mapping.missing' $failed.reasonCode 'reason shown'
    $st.FoundRing = (Invoke-StAs $st.Admin GET "adjustments/$($missing.Json.data.id)").Json.data.lines[0].pieceId
    $exception = Get-SqlScalar "select id from engine.posting_exceptions where source_event_id = '$($failed.eventId)' order by created_at desc limit 1;" $stEngineDb
    Assert-True ([bool]$exception) 'posting exception in the Engine'
    New-StRule 'STOCK_ADJUSTMENT_POSTED' 'Increase' 'Dr' $st.Inventory
    $reprocess = Invoke-InvAs $st.Admin POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$exception/reprocess"
    Assert-Equal 200 $reprocess.Code "reprocessed ($($reprocess.Body))"
    Wait-Until { (Get-StDocumentStatus $missing.Json.data.id) -eq 'Posted|Posted' } 60 'Posted after the reprocess'
    Assert-Equal '1131:15000.00:0.00,5100:0.00:15000.00' (Get-StJournalLines $failed.eventId) 'journal of the reprocessed event'
}

Invoke-TestCase 'ST-09' 'Melting: a piece and lot weight -> a new lot at the measured purity; loss and output values; METAL_LOSS_POSTED journal (inputs Cr, output Dr, loss Dr); a gain beyond the tolerance 400; the piece Melted and its HUID locked' {
    $inputs = @((New-StLine @{ direction = 'Out'; pieceId = $st.ChainPiece }), (New-StLine @{ direction = 'Out'; lotId = $st.BullionLot; grossWeight = 10 }))
    $output = { param($g, $p) New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.OLDGOLD; purityId = $st.P22; purityPercent = $p; grossWeight = $g; locationId = $st.SR1 } }
    Assert-InvError (Invoke-StAs $st.Admin POST 'melts/preview' (New-StDocument $st.B1 ($inputs + @(& $output 21 91.6)) @{ reason = 'RT gain beyond' })) 400 'stock.melt_invalid' 'gain beyond the tolerance'
    $bullionValue = Get-StMoney (1706666.67d * 9.99d / 159.84d)
    $inputValue = 60000d + $bullionValue
    $lossValue = Get-StMoney ($inputValue * 1.05d / 19.15d)
    $outputValue = $inputValue - $lossValue
    $preview = Invoke-StAs $st.Admin POST 'melts/preview' (New-StDocument $st.B1 ($inputs + @(& $output 20 90.5)) @{ reason = 'RT melt check' })
    Assert-Equal 200 $preview.Code "preview ($($preview.Body))"
    $m = $preview.Json.data.melt
    Assert-Equal "19.15|18.1|1.05|$(Format-InvNumber $inputValue)|$(Format-InvNumber $lossValue)|$(Format-InvNumber $outputValue)" "$(Format-InvNumber $m.inputFine)|$(Format-InvNumber $m.outputFine)|$(Format-InvNumber $m.lossFine)|$(Format-InvNumber $m.inputValue)|$(Format-InvNumber $m.lossValue)|$(Format-InvNumber $m.outputValue)" 'melt outcome'

    $melt = Invoke-StDocument $st.Admin 'melts' (New-StDocument $st.B1 ($inputs + @(& $output 20 90.5)) @{ reason = 'RT melt check' }) 'submit'
    Assert-Equal 200 $melt.Code "submitted ($($melt.Body))"
    $id = $melt.Json.data.id
    Wait-Until { (Get-StDocumentStatus $id) -eq 'Posted|Posted' } 90 'melt posted in stock and in the accounts (no rule for melts)'
    $chain = Get-StPiece $st.ChainPiece
    Assert-Equal 'Melted' $chain.status 'piece melted'
    Assert-Equal 'Average|90.5|18.1' (Get-InvScalar "select valuation||'|'||purity_percent::float8||'|'||fine_weight::float8 from inventory.stock_lots where source_document_id = '$id';") 'new lot at the measured purity'
    $acc = Get-StAccounting 'melts' $id
    Assert-Equal "1131:0.00:60000.00,1131:0.00:$(Format-StMoney $bullionValue),1131:$(Format-StMoney $outputValue):0.00,5100:$(Format-StMoney $lossValue):0.00" (Get-StJournalLines $acc.eventId) 'inputs Cr per category, output Dr, loss Dr'
    Assert-InvError (Invoke-StAs $st.Admin PUT "pieces/$($st.ChainPiece)/huid" @{ huid = 'mm1nn2'; hallmarkedOn = $null; rowVersion = $chain.rowVersion }) 409 'stock.piece_locked' 'HUID locked once melted'
}

Invoke-TestCase 'ST-10' 'Stock count: one open count per location; scans found (idempotent) / misplaced / unknown; lot weight variance; closing lists the missing pieces and creates a draft adjustment linked to the count' {
    $count = Invoke-StAs $st.Admin POST 'counts' (New-StDocument $st.B1 @() @{ sourceLocationId = $st.SR1 })
    Assert-Equal '201|Open' "$($count.Code)|$($count.Json.data.status)" "count opened ($($count.Body))"
    $id = $count.Json.data.id
    Assert-InvError (Invoke-StAs $st.Admin POST 'counts' (New-StDocument $st.B1 @() @{ sourceLocationId = $st.SR1 })) 409 'stock.count_open' 'second open count of the location'
    Assert-Equal 'Found' (Invoke-StAs $st.Admin POST "counts/$id/scan" @{ tagNo = $st.Tags.Tagged3 }).Json.data.result 'found'
    Assert-Equal 'Found' (Invoke-StAs $st.Admin POST "counts/$id/scan" @{ tagNo = $st.Tags.Tagged3.ToLowerInvariant() }).Json.data.result 'scanned again (any case)'
    Assert-Equal 'Misplaced' (Invoke-StAs $st.Admin POST "counts/$id/scan" @{ tagNo = $st.Tags.RingA }).Json.data.result 'piece of another location'
    Assert-Equal 'Unknown' (Invoke-StAs $st.Admin POST "counts/$id/scan" @{ tagNo = "NOPE$stTag" }).Json.data.result 'unknown tag'
    $lot = Invoke-StAs $st.Admin POST "counts/$id/lots" @{ lotId = $st.BullionLot; countedGrossWeight = 69.5 }
    Assert-Equal 200 $lot.Code "lot counted ($($lot.Body))"
    Assert-Equal '3' (Get-InvScalar "select count(*) from inventory.stock_document_lines where document_id = '$id';") 'one line per scanned piece and counted lot'
    $close = Invoke-StAs $st.Admin POST "counts/$id/close" @{ rowVersion = $lot.Json.data.rowVersion }
    Assert-Equal '200|Closed' "$($close.Code)|$($close.Json.data.count.status)" "closed ($($close.Body))"
    $missing = @($close.Json.data.missing | Sort-Object) -join ','
    Assert-Equal ((@($st.Tags.RingC, (Get-StPiece $st.FoundRing).tagNo) | Sort-Object) -join ',') $missing 'missing pieces'
    Assert-Equal $st.Tags.RingA (@($close.Json.data.misplaced) -join ',') 'misplaced piece listed'
    Assert-Equal 1 $close.Json.data.lotVariances 'one lot variance'
    $adjustment = $close.Json.data.adjustmentId
    Assert-Equal "Draft|$id|3|Out" (Get-InvScalar "select d.status||'|'||d.source_count_id||'|'||count(l.id)||'|'||string_agg(distinct l.direction, ',') from inventory.stock_documents d join inventory.stock_document_lines l on l.document_id = d.id where d.id = '$adjustment' group by d.status, d.source_count_id;") 'draft adjustment of the variances'
    $reopen = Invoke-StAs $st.Admin POST 'counts' (New-StDocument $st.B1 @() @{ sourceLocationId = $st.SR1 })
    Assert-Equal 201 $reopen.Code 'a new count after closing'
    Assert-Equal 'Cancelled' (Invoke-StAs $st.Admin POST "counts/$($reopen.Json.data.id)/cancel" @{ rowVersion = $reopen.Json.data.rowVersion }).Json.data.status 'and cancelled'
}

Invoke-TestCase 'ST-11' 'Valuation and visibility: cost null without inventory.cost.view in lists, details, documents, pools, previews and exports; master usage checks (location, category, purity % in use); R-C3-a basis rule' {
    $piece = (Invoke-StAs $st.NoCost GET "pieces/$($st.RingC)").Json.data
    Assert-True ($null -eq $piece.piece.costTotal -and $null -eq $piece.piece.costMetal) 'piece detail without cost'
    Assert-True (@($piece.history | Where-Object { $null -ne $_.costValue }).Count -eq 0) 'history without cost'
    Assert-True (@((Invoke-StAs $st.NoCost GET 'pieces').Json.data.items | Where-Object { $null -ne $_.costTotal }).Count -eq 0) 'piece list without cost'
    Assert-True (@((Invoke-StAs $st.NoCost GET 'lots').Json.data.items | Where-Object { $null -ne $_.openCost }).Count -eq 0) 'lot list without cost'
    Assert-True ($null -eq @((Invoke-StAs $st.NoCost GET 'pools').Json.data)[0].value) 'pool without value'
    Assert-True ($null -eq (Invoke-StAs $st.NoCost GET "receipts/$($st.R1)").Json.data.totalValue) 'document without value'
    $export = Invoke-StAs $st.NoCost GET 'pieces/export'
    Assert-Equal 200 $export.Code "export ($($export.Code))"
    Assert-True (@($export.Json.data.rows | Where-Object { $null -ne $_.costTotal }).Count -eq 0) 'export without cost'
    $preview = Invoke-StAs $st.NoCost POST 'adjustments/preview' (New-StDocument $st.B1 @((New-StLine @{ direction = 'Out'; pieceId = $st.RingC })) @{ reason = 'RT reason text' })
    Assert-True ($null -eq $preview.Json.data.totalValue -and $null -eq $preview.Json.data.lines[0].value) 'preview without value'
    Assert-Equal '20000' (Format-InvNumber (Invoke-StAs $st.Admin GET "pieces/$($st.RingC)").Json.data.piece.costTotal) 'with inventory.cost.view the cost is shown'

    $sr1 = @((Invoke-StMaster $st.Admin GET 'locations').Json.data | Where-Object id -eq $st.SR1)[0]
    Assert-InvError (Invoke-StMaster $st.Admin PUT "locations/$($st.SR1)/status" @{ active = $false; rowVersion = $sr1.rowVersion }) 409 'inventory.location_in_use' 'location holding stock'
    $ring = @((Invoke-StMaster $st.Admin GET 'categories').Json.data | Where-Object code -eq 'RING')[0]
    Assert-InvError (Invoke-StMaster $st.Admin PUT "categories/$($ring.id)/status" @{ active = $false; rowVersion = $ring.rowVersion }) 409 'inventory.category_in_use' 'category with stock'
    $metals = @((Invoke-StMaster $st.Admin GET 'metals').Json.data)
    $p22 = @(@($metals | Where-Object code -eq 'XAU')[0].purities | Where-Object code -eq '22K')[0]
    Assert-InvError (Invoke-StMaster $st.Admin PUT "purities/$($p22.id)" @{ purity = @{ code = '22K'; name = $p22.name; purityPercent = 91.7; isRateBasis = $false; rateMode = 'Derived'; sortOrder = $p22.sortOrder }; rowVersion = $p22.rowVersion }) 409 'inventory.purity_in_use' 'purity % of stock'
    # R-C3-a: the silver basis may be deactivated once it is the last active purity of the metal.
    $xag = @($metals | Where-Object code -eq 'XAG')[0]
    $p925 = @($xag.purities | Where-Object code -eq '925')[0]
    $silver = @((Invoke-StMaster $st.Admin GET 'categories').Json.data | Where-Object code -eq 'SILVER')[0]
    Assert-Equal 200 (Invoke-StMaster $st.Admin PUT "categories/$($silver.id)/status" @{ active = $false; rowVersion = $silver.rowVersion }).Code 'silver category deactivated (no stock)'
    Assert-Equal 200 (Invoke-StMaster $st.Admin PUT "purities/$($p925.id)/status" @{ active = $false; rowVersion = $p925.rowVersion }).Code '925 deactivated'
    $p999 = @(@((Invoke-StMaster $st.Admin GET 'metals').Json.data | Where-Object code -eq 'XAG')[0].purities | Where-Object code -eq '999')[0]
    Assert-Equal 200 (Invoke-StMaster $st.Admin PUT "purities/$($p999.id)/status" @{ active = $false; rowVersion = $p999.rowVersion }).Code 'the last active purity (basis) deactivated'
}

Invoke-TestCase 'ST-12' 'Permissions: a viewer cannot change stock (403), an outsider cannot read it (403, audited; gRPC PermissionDenied); a branch user gets 404 for a piece of the other branch; every posting audited' {
    foreach ($call in @(@('POST', 'receipts'), @('POST', 'taggings'), @('POST', 'transfers'), @('POST', 'adjustments'), @('POST', 'melts'), @('POST', 'counts'))) {
        Assert-Equal 403 (Invoke-StAs $st.Viewer $call[0] $call[1] (New-StDocument $st.B1 @())).Code "viewer: $($call[0]) $($call[1])"
    }
    Assert-Equal 403 (Invoke-StAs $st.Viewer GET 'pieces/export').Code 'viewer: export'
    Assert-Equal 403 (Invoke-StAs $st.Viewer PUT "pieces/$($st.RingC)/huid" @{ huid = 'QQ1WW2'; hallmarkedOn = $null; rowVersion = 1 }).Code 'viewer: HUID'
    foreach ($path in 'pieces', 'lots', 'summary', 'pools', 'receipts', "pieces/$($st.RingC)") {
        Assert-Equal 403 (Invoke-StAs $st.Outsider GET $path).Code "outsider: $path"
    }
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($st.Outsider.Id)';" 'nexora_audit') -ge 1 } 30 'denials audited'
    $probe = Invoke-InvProbe 'stock' $st.Outsider.Token @($st.Company, $st.Tags.RingC, 'SalesInvoice', [guid]::NewGuid().ToString())
    Assert-True ($probe['pieces'] -like 'PermissionDenied*') "gRPC GetPieces without inventory.stock.view ($($probe['pieces']))"
    Assert-Equal 404 (Invoke-StAs $st.B1User GET "pieces/$($st.RingB)").Code 'a B2 piece is not found for a B1 user'
    Assert-Equal 200 (Invoke-StAs $st.B2User GET "pieces/$($st.RingB)").Code 'but found for a B2 user'
    $actions = 'inventory.receipt.posted', 'inventory.tagging.posted', 'inventory.transfer.posted', 'inventory.transfer.dispatched', 'inventory.transfer.received', 'inventory.adjustment.posted', 'inventory.melt.posted', 'inventory.count.closed'
    $audited = Get-SqlScalar "select string_agg(distinct action, ',' order by action) from audit.audit_records where organization_id = '$($st.Company)' and action in ('$($actions -join "','")');" 'nexora_audit'
    Assert-Equal (($actions | Sort-Object) -join ',') $audited 'every kind of posting audited'
}

Invoke-TestCase 'ST-13' 'Labels: pieces/labels returns tag, category, karat, weights and HUID of the requested pieces (no cost); inventory.tag.print required' {
    $labels = Invoke-StAs $st.Admin POST 'pieces/labels' @{ pieceIds = @($st.RingA, $st.Tagged[3]) }
    Assert-Equal 200 $labels.Code "labels ($($labels.Body))"
    $ringA = @($labels.Json.data | Where-Object tagNo -eq $st.Tags.RingA)[0]
    Assert-Equal 'RING|22K|5|0|5|ZZ9YY8' "$($ringA.categoryCode)|$($ringA.purityCode)|$(Format-InvNumber $ringA.grossWeight)|$(Format-InvNumber $ringA.stoneWeight)|$(Format-InvNumber $ringA.netWeight)|$($ringA.huid)" 'label of ring A'
    Assert-Equal 2 @($labels.Json.data).Count 'one label per piece'
    Assert-True ($labels.Body -notlike '*cost*') 'no cost on labels'
    Assert-Equal 403 (Invoke-StAs $st.Viewer POST 'pieces/labels' @{ pieceIds = @($st.RingA) }).Code 'inventory.tag.print required'
}

if ($IncludeOutageTests) {
    $stEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
    $stAcctCfgProject = Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api'

    Invoke-TestCase 'ST-14' 'Outage: Accounting Engine stopped -> an adjustment posts in Inventory with accounting status Pending; after the restart the journal exists and the status is Posted' {
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $r = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; lotId = $st.BullionLot; grossWeight = 1 })) @{ reason = 'RT engine down' }) 'submit'
            Assert-Equal 200 $r.Code "submitted ($($r.Body))"
            $id = $r.Json.data.id
            Wait-Until { (Get-StDocumentStatus $id) -eq 'Posted|Pending' } 60 'posted in stock, accounting Pending'
            Start-Sleep -Seconds 3
            Assert-Equal 'Posted|Pending' (Get-StDocumentStatus $id) 'still Pending while the Engine is down'
            $script:engineService = Start-TestService 'engine' $stEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            Wait-Until { (Get-StDocumentStatus $id) -eq 'Posted|Posted' } 90 'Posted after the restart'
            Assert-True ([bool](Get-StAccounting 'adjustments' $id).journalNumber) 'journal number'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $stEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
    }

    Invoke-TestCase 'ST-15' 'Outage: Accounting Configuration stopped -> posting answers 503 with nothing numbered or moved; drafts still save; after the restart the posting succeeds with the next number' {
        $receipt = New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; kind = 'Lot'; categoryId = $st.BULLION; grossWeight = 1; costValue = 10000; locationId = $st.SR1 }))
        $before = Get-InvScalar "select next_value from inventory.stock_document_sequences where organization_id = '$($st.Company)' and document_type = 'Receipt';"
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7151) -and -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
            $draft = Invoke-StAs $st.Admin POST 'receipts' $receipt
            Assert-Equal 201 $draft.Code "draft saved ($($draft.Body))"
            $post = Invoke-StAs $st.Admin POST "receipts/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }
            Assert-Equal 503 $post.Code "posting unavailable ($($post.Body))"
            Assert-Equal "Draft|NotRequired|0|$before" "$(Get-StDocumentStatus $draft.Json.data.id)|$(Get-InvScalar "select count(*) from inventory.stock_movements where document_id = '$($draft.Json.data.id)';")|$(Get-InvScalar "select next_value from inventory.stock_document_sequences where organization_id = '$($st.Company)' and document_type = 'Receipt';")" 'nothing numbered or moved'
            $script:acctCfgService = Start-TestService 'acctcfg' $stAcctCfgProject 7151 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            $again = Invoke-StAs $st.Admin POST "receipts/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }
            Assert-Equal "200|SR/$stFy/0003" "$($again.Code)|$($again.Json.data.number)" "posted with the next number ($($again.Body))"
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' $stAcctCfgProject 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
    }

    Invoke-TestCase 'ST-16' 'Outage: Inventory stopped after posting an adjustment -> its endpoints answer 502 / 503 through the gateway; the Engine posts and its answer waits in the queue; after the restart the document shows Posted' {
        $engineStopped = $false; $inventoryStopped = $false
        try {
            Stop-TestService $script:engineService
            $engineStopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $r = Invoke-StDocument $st.Admin 'adjustments' (New-StDocument $st.B1 @((New-StLine @{ direction = 'In'; lotId = $st.BullionLot; grossWeight = 1 })) @{ reason = 'RT inventory down' }) 'submit'
            Assert-Equal 200 $r.Code "submitted ($($r.Body))"
            $id = $r.Json.data.id
            Wait-Until { (Get-StDocumentStatus $id) -eq 'Posted|Pending' } 60 'posted in stock, accounting Pending'
            $eventId = Get-InvScalar "select event_id from inventory.stock_accounting_events where document_id = '$id';"
            Stop-TestService $script:inventoryService
            $inventoryStopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) } 30 'Inventory stopped'
            $down = Invoke-StAs $st.Admin GET 'pieces'
            Assert-True ($down.Code -in 502, 503) "stock endpoints unavailable through the gateway ($($down.Code))"
            $script:engineService = Start-TestService 'engine' $stEngineProject 7161 $testRetries
            $engineStopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            Wait-Until { [bool](Get-SqlScalar "select id from engine.journals where source_event_id = '$eventId';" $stEngineDb) } 90 'the Engine posted the journal while Inventory is down'
            Assert-Equal 'Posted|Pending' (Get-StDocumentStatus $id) 'the answer waits in the queue'
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $inventoryStopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            Wait-Until { (Get-StDocumentStatus $id) -eq 'Posted|Posted' } 90 'Posted after the restart'
        }
        finally {
            if ($engineStopped) {
                $script:engineService = Start-TestService 'engine' $stEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
            if ($inventoryStopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
    }
}
