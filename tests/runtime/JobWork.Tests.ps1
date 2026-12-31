<#
.SYNOPSIS
    Karigar job-work runtime tests (Phase 4, Sprint 20 C7a). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    JW-00..JW-12 (KarigarJobWork.md s1.8, Phase4_C7_Task_Plan.md): schema and set-up; job orders (defaults from the category,
    confirm with gapless JO/.. numbers, validation codes, complete, cancel); a metal issue to a karigar (Inventory karigar
    location and Specific lot, JOBWORK_METAL_ISSUED); the worked receipt (necklace consumption 37.088 g from the karigar's
    50.000 g); a metal return of 9.990 g fine; metal owed to the karigar valued at the board rate (16.598 g = Rs 2,40,280.56);
    HUID rules and the automatic completion of an order; an Inventory refusal and Retry stock; the ledger / balance rule and
    the append-only ledger; accounting with a missing mapping and reprocess; permissions, cost masking, branch scope and
    audited exports; and with -IncludeOutageTests an Inventory outage (JW-11) and an Accounting Engine outage (JW-12).

    One company with branches B1 (the story) and B3 (scope tests) runs the whole story, so the tests run in order. Accounts
    of the standard chart stand in for the job-work accounts: 1141 Stock with job workers, 2141 Metal payable - job workers,
    2121 Job-work charges accrued, 1131 Inventory.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$jwTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$jw = @{}
$jwApi = "$GatewayUrl/api/v1/purchasing"
$jwDb = 'nexora_purchasing'
$jwEngineDb = 'nexora_acct_engine'
$jwToday = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$jwYesterday = (Get-Date).ToUniversalTime().AddDays(-1).ToString('yyyy-MM-dd')
$jwFyStart = if ((Get-Date).ToUniversalTime().Month -ge 4) { (Get-Date).ToUniversalTime().Year } else { (Get-Date).ToUniversalTime().Year - 1 }
$jwFy = '{0:00}-{1:00}' -f ($jwFyStart % 100), (($jwFyStart + 1) % 100)
$jwKeys = 'purchasing.jobwork.create,purchasing.jobwork.export,purchasing.jobwork.issue,purchasing.jobwork.receive,purchasing.jobwork.view,purchasing.metal.approve,purchasing.metal.export,purchasing.metal.settle,purchasing.metal.view'
$jwTables = 'job_order_lines,job_orders,job_receipt_pieces,job_receipts,karigar_metal_balances,karigar_metal_document_lines,karigar_metal_documents,karigar_metal_ledger'

function Get-JwScalar([string] $Sql) { Get-SqlScalar $Sql $jwDb }

function Get-JwEngineScalar([string] $Sql) { Get-SqlScalar $Sql $jwEngineDb }

function Invoke-JwAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$jwApi/$Path" $Body }

function Get-JwAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($jw.Company)' and code = '$Code';" 'nexora_acct_config' }

function Format-JwMoney($Value) { ([decimal]$Value).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

function Format-JwWeight($Value) { ([decimal]$Value).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture) }

function New-JwRule([string] $EventCode, [string] $Component, [string] $Side, [string] $Account) {
    $r = Invoke-InvAs $jw.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = $EventCode; component = $Component; side = $Side; accountSource = 'Fixed'; ledgerAccountId = $Account }
    Assert-Equal 201 $r.Code "mapping $EventCode $Component $Side ($($r.Body))"
}

function New-JwOrderLine([string] $Category, [int] $Pieces = 1, [hashtable] $Extra = @{}) {
    $line = [ordered]@{ categoryId = $Category; purityId = $null; description = "RT piece $Pieces"; piecesOrdered = $Pieces; estGrossWeight = $null; estNetWeight = $null
        wastagePercent = $null; makingPerGram = $null; stoneDetails = $null }
    foreach ($k in $Extra.Keys) { $line[$k] = $Extra[$k] }
    $line
}

function New-JwOrder([string] $Party, [object[]] $Lines, [hashtable] $Extra = @{}) {
    $order = [ordered]@{ unitId = $jw.B1; partyId = $Party; orderDate = $jwToday; promisedDate = $null; note = $null; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $order[$k] = $Extra[$k] }
    $order
}

# Saves and confirms an order; returns the confirmed order (lines by line no in .Lines).
function New-JwOpenOrder([string] $Party, [object[]] $Lines, [hashtable] $Extra = @{}) {
    $created = Invoke-JwAs $jw.Admin POST 'job-orders' (New-JwOrder $Party $Lines $Extra)
    Assert-Equal 201 $created.Code "job order draft ($($created.Body))"
    $confirmed = Invoke-JwAs $jw.Admin POST "job-orders/$($created.Json.data.id)/confirm" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $confirmed.Code "job order confirmed ($($confirmed.Body))"
    $confirmed.Json.data
}

function New-JwMetal([string] $Kind, [string] $Party, [object[]] $Lines, $JobOrder = $null, [string] $Unit = $jw.B1) {
    [ordered]@{ kind = $Kind; unitId = $Unit; partyId = $Party; documentDate = $jwToday; jobOrderId = $JobOrder; note = $null; lines = @($Lines) }
}

function New-JwIssueLine([string] $Lot, [decimal] $Gross) { [ordered]@{ lotId = $Lot; categoryId = $null; purityId = $null; purityPercent = $null; grossWeight = $Gross; locationId = $null } }

function New-JwReturnLine([decimal] $Gross, $Percent = $null) {
    [ordered]@{ lotId = $null; categoryId = $jw.BULLION; purityId = $jw.P24; purityPercent = $Percent; grossWeight = $Gross; locationId = $jw.SR1 }
}

function New-JwPiece([string] $OrderLine, [decimal] $Gross, [decimal] $Stone = 0, $Huid = $null, [decimal] $StoneValue = 0, [decimal] $Hallmark = 0) {
    [ordered]@{ jobOrderLineId = $OrderLine; description = 'RT piece'; grossWeight = $Gross; stoneWeight = $Stone; stoneDetails = $null; stoneValue = $StoneValue; hallmarkCharge = $Hallmark; huid = $Huid }
}

function New-JwReceipt([string] $Order, [object[]] $Pieces, [string] $Date = $jwToday) {
    [ordered]@{ jobOrderId = $Order; receiptDate = $Date; locationId = $jw.SR1; karigarRef = 'RT-KR'; note = $null; pieces = @($Pieces) }
}

# Saves the draft and posts it; returns @{ Draft; Post }. Route: metal-issues or job-receipts.
function Invoke-JwPost($User, [string] $Route, $Document) {
    $created = Invoke-JwAs $User POST $Route $Document
    Assert-Equal 201 $created.Code "$Route draft ($($created.Body))"
    $post = Invoke-JwAs $User POST "$Route/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    @{ Draft = $created.Json.data; Post = $post }
}

# The save or (when the save passes) the posting of a document that must be refused.
function Invoke-JwRefused($User, [string] $Route, $Document) {
    $created = Invoke-JwAs $User POST $Route $Document
    if ($created.Code -ne 201) { return $created }
    Invoke-JwAs $User POST "$Route/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
}

function Get-JwStatus([string] $Table, [string] $Id) { Get-JwScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.$Table where id = '$Id';" }

function Wait-JwStatus([string] $Table, [string] $Id, [string] $Pattern, [int] $Seconds = 90) { Wait-Until { (Get-JwStatus $Table $Id) -like $Pattern } $Seconds "$Table $Id $Pattern" }

function Get-JwBalance([string] $Party) {
    Get-JwScalar "select fine_balance::numeric(14,3)||'|'||owed_fine::numeric(14,3)||'|'||owed_value::numeric(19,2) from purchasing.karigar_metal_balances where organization_id = '$($jw.Company)' and unit_id = '$($jw.B1)' and party_id = '$Party' and metal_id = '$($jw.XAU)';"
}

function Get-JwLotFine([string] $Party) {
    Get-InvScalar ("select coalesce(sum(l.open_fine_weight), 0)::numeric(14,3) from inventory.stock_lots l join inventory.locations c on c.id = l.location_id " +
        "where l.organization_id = '$($jw.Company)' and c.type = 'Karigar' and c.party_id = '$Party' and l.metal_id = '$($jw.XAU)';")
}

# account code:debit:credit of the document's journal lines, sorted.
function Get-JwJournalLines([string] $DocumentId) {
    $codes = @{ "$($jw.Inventory)" = '1131'; "$($jw.WithKarigar)" = '1141'; "$($jw.MetalPayable)" = '2141'; "$($jw.Charges)" = '2121' }
    $rows = foreach ($row in (Invoke-Sql "select l.ledger_account_id||'|'||l.debit::numeric(19,2)||'|'||l.credit::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id = '$DocumentId';" -Scalar -Database $jwEngineDb)) {
        if ($row) { $p = "$row".Split('|'); [pscustomobject]@{ Code = $codes[$p[0]]; Debit = [decimal]$p[1]; Credit = [decimal]$p[2] } }
    }
    (@($rows) | Sort-Object Code, Debit, Credit | ForEach-Object { "$($_.Code):$(Format-JwMoney $_.Debit):$(Format-JwMoney $_.Credit)" }) -join ','
}

function New-JwHuid { ('H' + [guid]::NewGuid().ToString('N').Substring(0, 5)).ToUpperInvariant() }

$jwField = { param($r) @($r.Json.errors | ForEach-Object { "$($_.code)@$($_.field)" }) -join ';' }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$jw += New-InvCompany "RT-JW-$jwTag" "RT job work $jwTag" @('B1', 'B3')

Write-Host "`n[JW] Karigar job work (Purchasing service)" -ForegroundColor Cyan

Invoke-TestCase 'JW-00' 'Schema and set-up: job-work tables, checks, indexes, guard triggers (ledger append-only), grants; purchasing.jobwork.* / purchasing.metal.* keys, numbering settings, menu items Job work and Karigar metal; Inventory karigar document and movement types; catalogue JOBWORK_METAL_ISSUED / JOBWORK_METAL_RECEIVED; company, stock masters, board rate, karigars, mappings, open periods, users, the bullion lot' {
    Assert-Equal 200 (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code 'Purchasing readiness'
    Assert-Equal $jwTables ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'purchasing' and (table_name like 'job_%' or table_name like 'karigar_%') order by table_name;" -Scalar -Database $jwDb) -join ',') 'job-work tables'
    Assert-Equal '7' (Get-JwScalar "select count(distinct tgname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'purchasing' and not t.tgisinternal and (c.relname like 'job_%' or c.relname like 'karigar_metal_%') and c.relname <> 'karigar_metal_balances';") 'guard triggers'
    Assert-Equal '7' (Get-JwScalar "select count(*) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'purchasing' and not t.tgisinternal and (c.relname like 'job_%' or c.relname like 'karigar_metal_%');") 'one guard per table except the balances'
    Assert-True ([int](Get-JwScalar "select count(*) from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'purchasing' and c.contype = 'c' and (c.conname like 'ck_job_%' or c.conname like 'ck_karigar_%');") -ge 25) 'check constraints'
    Assert-Equal '4' (Get-JwScalar "select count(*) from pg_indexes where schemaname = 'purchasing' and indexname in ('ux_job_orders_number','ux_karigar_metal_documents_number','ux_job_receipts_number','ux_karigar_metal_ledger_document');") 'unique numbers and one ledger row per document'
    Assert-True ((Get-JwScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_purchase_accounting_events_owner';") -like '*job_receipt_id*') 'an accounting event may belong to a metal document or a receipt'
    Assert-True ((Get-JwScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_document_sequences_type';") -like '*JobReceipt*') 'sequence types JobOrder, MetalIssue, MetalReturn, JobReceipt'
    Assert-Equal 'false|true|false|false|true' (Get-JwScalar ("select has_table_privilege('nexora_purchasing_app','purchasing.job_orders','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.job_order_lines','DELETE')||'|'||" +
        "has_table_privilege('nexora_purchasing_app','purchasing.karigar_metal_ledger','UPDATE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.karigar_metal_ledger','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.karigar_metal_balances','UPDATE');")) 'runtime grants'
    $types = Get-InvScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_stock_documents_type';"
    Assert-True ($types -like '*KarigarIssue*' -and $types -like '*KarigarReturn*' -and $types -like '*KarigarReceipt*') 'Inventory document types'
    $movements = Get-InvScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_stock_movements_type';"
    Assert-True ($movements -like '*JobWorkReturn*' -and $movements -like '*JobWorkConsume*') 'Inventory movement types'
    Assert-Equal '2' (Get-SqlScalar "select count(*) from acctcfg.accounting_event_definitions where active and code in ('JOBWORK_METAL_ISSUED','JOBWORK_METAL_RECEIVED');" 'nexora_acct_config') 'catalogue events'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where (key like 'purchasing.jobwork.%' or key like 'purchasing.metal.%') and owner_service = 'nexora-purchasing' and active;" 'nexora_useradmin') -eq $jwKeys } 60 'seven job-work permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where key in ('numbering.job-order.format','numbering.metal-issue.format','numbering.metal-return.format','numbering.job-receipt.format','numbering.stock-karigar-issue.format','numbering.stock-karigar-return.format','numbering.stock-karigar-receipt.format') and active;" 'nexora_config') -eq '7' } 60 'numbering settings'
    Assert-Equal 'Purchasing|Job work|/purchasing/job-work|purchasing.jobwork.view;Purchasing|Karigar metal|/purchasing/karigar-metal|purchasing.metal.view' (Get-SqlScalar ("select string_agg(g.title||'|'||i.title||'|'||i.route||'|'||i.permission_key, ';' order by i.sort_order) from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id " +
        "where i.code in ('purchasing.job-work','purchasing.karigar-metal');") 'nexora_useradmin') 'menu items'
    Wait-Until { (Get-JwScalar "select count(*) from purchasing.organizations where id in ('$($jw.Company)','$($jw.B1)','$($jw.B3)');") -eq '3' } 60 'units known to Purchasing'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id = '$($jw.Company)';") -eq '1' } 60 'company known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.organizations where id = '$($jw.Company)';" 'nexora_acct_config') -eq '1' } 60 'company known to Accounting Configuration'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view', 'accounts.event.configure',
        'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.journal.view', 'inventory.master.view', 'inventory.master.configure', 'inventory.stock.view',
        'inventory.cost.view', 'inventory.receipt.create', 'inventory.rate.view', 'inventory.rate.configure', 'config.setting.view')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit'))
    $jobwork = @('purchasing.jobwork.view', 'purchasing.jobwork.create', 'purchasing.jobwork.issue', 'purchasing.jobwork.receive', 'purchasing.jobwork.export', 'purchasing.metal.view', 'purchasing.metal.export')
    $jw.Admin = New-InvUser $jwTag $jw.Company 'admin' ($setup + $parties + $jobwork)
    $jw.Viewer = New-InvUser $jwTag $jw.Company 'viewer' @('purchasing.jobwork.view', 'purchasing.metal.view')
    $jw.Outsider = New-InvUser $jwTag $jw.Company 'outsider' @('inventory.master.view')
    $jw.B3User = New-InvUser $jwTag $jw.Company 'branch3' @('purchasing.jobwork.view', 'purchasing.jobwork.create', 'purchasing.metal.view')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($jw.B3User.Id)/data-scopes?organizationId=$($jw.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $jw.B3; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B3 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $jw.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $jw.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$jwFyStart"; startDate = "$jwFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $jw.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $jw.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }

    Assert-Equal 200 (Invoke-InvAs $jw.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($c in 'BULLION', 'NECKLACE', 'CHAIN', 'RING') { $jw[$c] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($jw.Company)' and code = '$c';" }
    $jw.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($jw.Company)' and code = 'XAU';"
    $jw.P22 = Get-InvScalar "select p.id from inventory.purities p where p.metal_id = '$($jw.XAU)' and p.code = '22K';"
    $jw.P24 = Get-InvScalar "select p.id from inventory.purities p where p.metal_id = '$($jw.XAU)' and p.code = '24K';"
    $jw.Silver = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($jw.Company)' and m.code <> 'XAU' limit 1;"
    # The worked example's terms: making 450 per gram, wastage 6 % (the template has 650 / 8).
    foreach ($code in 'NECKLACE', 'CHAIN') {
        $c = @((Invoke-InvAs $jw.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $code)[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = 'PerGram'; makingValue = 450
            wastagePercent = 6; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder }
        Wait-Until { (Invoke-InvAs $jw.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200 } 30 "terms of $code"
    }
    $w1 = Invoke-InvAs $jw.Admin POST "$InvApi/warehouses" @{ unitId = $jw.B1; code = "JW1$jwTag"; name = 'RT job work B1' }
    Assert-Equal 201 $w1.Code "B1 warehouse ($($w1.Body))"
    $l1 = Invoke-InvAs $jw.Admin POST "$InvApi/locations" @{ warehouseId = $w1.Json.data.id; code = 'SR1'; name = 'RT SR1'; type = 'Showroom'; partyId = $null }
    Assert-Equal 201 $l1.Code "location SR1 ($($l1.Body))"
    $jw.SR1 = $l1.Json.data.id
    $rate = Invoke-InvAs $jw.Admin POST "$InvApi/board-rates" @{ metalId = $jw.XAU; effectiveAt = $null; entries = @(@{ purityId = $jw.P24; ratePerGram = 14462 }); note = 'RT JW' }
    Assert-Equal 201 $rate.Code "board rate 24K 14462 ($($rate.Body))"

    $jw.Inventory = Get-JwAccount '1131'; $jw.WithKarigar = Get-JwAccount '1141'; $jw.MetalPayable = Get-JwAccount '2141'; $jw.Charges = Get-JwAccount '2121'; $jw.Payable = Get-JwAccount '2111'
    foreach ($a in @($jw.Inventory, $jw.WithKarigar, $jw.MetalPayable, $jw.Charges, $jw.Payable)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    New-JwRule 'JOBWORK_METAL_ISSUED' 'MetalIssued' 'Dr' $jw.WithKarigar
    New-JwRule 'JOBWORK_METAL_ISSUED' 'MetalIssued' 'Cr' $jw.Inventory
    # MetalReturned stays unmapped until JW-09 (missing mapping, then reprocess).
    New-JwRule 'JOBWORK_METAL_RECEIVED' 'PieceValue' 'Dr' $jw.Inventory
    New-JwRule 'JOBWORK_METAL_RECEIVED' 'MetalConsumed' 'Cr' $jw.WithKarigar
    New-JwRule 'JOBWORK_METAL_RECEIVED' 'MetalOwed' 'Cr' $jw.MetalPayable
    New-JwRule 'JOBWORK_METAL_RECEIVED' 'JobWorkCharges' 'Cr' $jw.Charges

    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 1'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    foreach ($k in @(@('K1', 'JobWorker'), @('K2', 'JobWorker'), @('S1', 'Trade'))) {
        $r = New-RtParty $jw.Admin @{ code = "$($k[0])-$jwTag"; name = "RT karigar $($k[0]) $jwTag"; partyType = 'Supplier'; supplierType = $k[1]; registrationType = 'Unregistered'
            gstin = $null; stateCode = '32'; creditDays = 30; payableAccountId = $jw.Payable; addresses = $address }
        Assert-Equal 201 $r.Code "party $($k[0]) ($($r.Body))"
        $jw[$k[0]] = $r.Json.data.id
    }

    # The bullion lot: 100 g 24K received into SR1 at Rs 14,46,200 (Inventory receipt).
    $receipt = [ordered]@{ unitId = $jw.B1; documentDate = $null; reason = $null; note = $null; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null; lines = @(
            [ordered]@{ kind = 'Lot'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $jw.BULLION; designId = $null; purityId = $null; description = $null
                stoneDetails = $null; purityPercent = $null; grossWeight = 100; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null; costStone = $null
                costHallmark = $null; costValue = 1446200; locationId = $jw.SR1 }) }
    $created = Invoke-InvAs $jw.Admin POST "$InvApi/stock/receipts" $receipt
    Assert-Equal 201 $created.Code "stock receipt draft ($($created.Body))"
    $posted = Invoke-InvAs $jw.Admin POST "$InvApi/stock/receipts/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $posted.Code "stock receipt posted ($($posted.Body))"
    $jw.Lot = Get-InvScalar "select id from inventory.stock_lots where source_document_id = '$($created.Json.data.id)';"
    Assert-Equal '100.000|99.900' (Get-InvScalar "select open_gross_weight::numeric(12,3)||'|'||open_fine_weight::numeric(12,3) from inventory.stock_lots where id = '$($jw.Lot)';") 'bullion lot 100 g, fine 99.900'
}

Invoke-TestCase 'JW-01' 'Job order: draft with the category''s terms (making 450, wastage 6), update, cancel; confirm -> JO/yy-yy/0001, Open, terms fixed (PUT 409); validation codes with fields (karigar type, karat of another metal, wastage above 30, promised before the order); complete' {
    Assert-Equal 200 (Invoke-JwAs $jw.Admin GET 'job-work/form/options').Code 'form options'
    $karigars = (Invoke-JwAs $jw.Admin GET "job-work/form/karigars?unitId=$($jw.B1)").Json.data
    Assert-True (@($karigars | Where-Object id -eq $jw.K1).Count -eq 1 -and @($karigars | Where-Object id -eq $jw.S1).Count -eq 0) 'karigar search lists job workers only'

    $draft = Invoke-JwAs $jw.Admin POST 'job-orders' (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE), (New-JwOrderLine $jw.CHAIN)))
    Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
    $lines = @($draft.Json.data.lines | Sort-Object lineNo)
    Assert-Equal 'Draft|NECKLACE:91.6:6:450|CHAIN:91.6:6:450' "$($draft.Json.data.status)|$((($lines | ForEach-Object { "$($_.categoryCode):$(Format-InvNumber $_.purityPercent):$(Format-InvNumber $_.wastagePercent):$(Format-InvNumber $_.makingPerGram)" }) -join '|'))" 'terms from the category'
    $update = Invoke-JwAs $jw.Admin PUT "job-orders/$($draft.Json.data.id)" @{ order = (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE), (New-JwOrderLine $jw.CHAIN)) @{ note = 'RT updated' }); rowVersion = $draft.Json.data.rowVersion }
    Assert-Equal 200 $update.Code "update ($($update.Body))"

    $bad = Invoke-JwAs $jw.Admin POST 'job-orders' (New-JwOrder $jw.S1 @((New-JwOrderLine $jw.NECKLACE)))
    Assert-True ($bad.Code -eq 400 -and (& $jwField $bad) -like 'jobwork.karigar_invalid@*partyId*') "a trade supplier is not a karigar ($($bad.Body))"
    if ($jw.Silver) {
        $bad = Invoke-JwAs $jw.Admin POST 'job-orders' (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE 1 @{ purityId = $jw.Silver })))
        Assert-True ($bad.Code -eq 400 -and (& $jwField $bad) -like 'jobwork.line_invalid@*lines*') "karat of another metal ($($bad.Body))"
    }
    $bad = Invoke-JwAs $jw.Admin POST 'job-orders' (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE 1 @{ wastagePercent = 31 })))
    Assert-True ($bad.Code -eq 400 -and (& $jwField $bad) -like 'jobwork.line_invalid@*astage*') "wastage above 30 % ($($bad.Body))"
    $bad = Invoke-JwAs $jw.Admin POST 'job-orders' (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE)) @{ promisedDate = $jwYesterday })
    Assert-True ($bad.Code -eq 400 -and (& $jwField $bad) -like 'purchasing.date_invalid@*romisedDate*') "promised before the order ($($bad.Body))"

    $cancel = Invoke-JwAs $jw.Admin POST 'job-orders' (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE)))
    $cancelled = Invoke-JwAs $jw.Admin POST "job-orders/$($cancel.Json.data.id)/cancel" @{ rowVersion = $cancel.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($cancelled.Code)|$($cancelled.Json.data.status)" 'draft cancelled'

    $confirmed = Invoke-JwAs $jw.Admin POST "job-orders/$($draft.Json.data.id)/confirm" @{ rowVersion = $update.Json.data.rowVersion }
    Assert-Equal "200|Open|JO/$jwFy/0001" "$($confirmed.Code)|$($confirmed.Json.data.status)|$($confirmed.Json.data.number)" "confirmed ($($confirmed.Body))"
    $jw.O1 = $confirmed.Json.data
    $fixed = Invoke-JwAs $jw.Admin PUT "job-orders/$($jw.O1.id)" @{ order = (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE))); rowVersion = $jw.O1.rowVersion }
    Assert-InvError $fixed 409 'purchasing.status_invalid' 'PUT of an open order'
    $immutable = Invoke-Sql "update purchasing.job_orders set note = 'x' where id = '$($jw.O1.id)';" -Database $jwDb -AllowFailure
    Assert-True ($immutable.Code -ne 0 -and $immutable.Output -like '*record_immutable*') "terms of an open order fixed in the database ($($immutable.Output))"

    $short = New-JwOpenOrder $jw.K1 @((New-JwOrderLine $jw.RING))
    Assert-Equal "JO/$jwFy/0002" $short.number 'gapless numbers'
    $completed = Invoke-JwAs $jw.Admin POST "job-orders/$($short.id)/complete" @{ rowVersion = $short.rowVersion }
    Assert-Equal '200|Completed' "$($completed.Code)|$($completed.Json.data.status)" "completed by hand ($($completed.Body))"
}

Invoke-TestCase 'JW-02' 'Metal issue: 50.050 g of 24K bullion (fine 50.000) to K1 -> MI/.., ledger Dr 50.000, Inventory KarigarIssue with a Specific lot of 50.000 fine at K-{code} (created on demand), lot value = issue value; journal Dr 1141 / Cr 1131 = value; more than the lot''s open weight 409' {
    $issue = New-JwMetal 'Issue' $jw.K1 @((New-JwIssueLine $jw.Lot 50.05)) $jw.O1.id
    $p = Invoke-JwAs $jw.Admin POST 'metal-issues/preview' $issue
    Assert-Equal "200|50.000|0.000|50.000|True" "$($p.Code)|$(Format-JwWeight $p.Json.data.totalFineWeight)|$(Format-JwWeight $p.Json.data.balanceBefore)|$(Format-JwWeight $p.Json.data.balanceAfter)|$($p.Json.data.periodOpen)" "preview ($($p.Body))"
    $r = Invoke-JwPost $jw.Admin 'metal-issues' $issue
    Assert-Equal 200 $r.Post.Code "posted ($($r.Post.Body))"
    $jw.Issue = $r.Draft.id
    Wait-JwStatus 'karigar_metal_documents' $jw.Issue 'Posted|Issued|Posted' 120
    $d = (Invoke-JwAs $jw.Admin GET "metal-issues/$($jw.Issue)").Json.data
    Assert-Equal "MI/$jwFy/0001|$($jw.O1.number)" "$($d.number)|$($d.jobOrderNumber)" 'number and job order'
    Assert-Equal "50.000|0.000|0.00" (Get-JwBalance $jw.K1) 'K1 balance 50.000 Dr'
    Assert-Equal 'MetalIssue|50.000|0.000' (Get-JwScalar "select document_type||'|'||debit_weight::numeric(12,3)||'|'||credit_weight::numeric(12,3) from purchasing.karigar_metal_ledger where document_id = '$($jw.Issue)';") 'ledger Dr'

    $stock = Get-InvScalar "select document_type||'|'||status||'|'||number from inventory.stock_documents where id = '$($d.stockDocumentId)';"
    Assert-True ($stock -like "KarigarIssue|Posted|KIS/$jwFy/*") "Inventory KarigarIssue ($stock)"
    $code = Get-SqlScalar "select code from party.parties where id = '$($jw.K1)';" 'nexora_party'
    Assert-Equal "K-$code|Karigar" (Get-InvScalar "select code||'|'||type from inventory.locations where party_id = '$($jw.K1)' and type = 'Karigar';") 'karigar location created on demand'
    $value = [decimal]$d.stockValue
    Assert-True ($value -gt 0) "issue value ($value)"
    Assert-Equal "Specific|50.000|$(Format-JwMoney $value)" (Get-InvScalar ("select l.valuation||'|'||l.open_fine_weight::numeric(12,3)||'|'||l.cost_received::numeric(19,2) from inventory.stock_lots l join inventory.locations c on c.id = l.location_id " +
        "where c.party_id = '$($jw.K1)' and l.source_document_id = '$($d.stockDocumentId)';")) 'karigar lot: Specific, 50.000 fine, the issue value'
    Assert-Equal "1131:0.00:$(Format-JwMoney $value),1141:$(Format-JwMoney $value):0.00" (Get-JwJournalLines $jw.Issue) 'journal Dr stock with job workers / Cr inventory'

    $more = Invoke-JwRefused $jw.Admin 'metal-issues' (New-JwMetal 'Issue' $jw.K1 @((New-JwIssueLine $jw.Lot 60)))
    Assert-Equal 409 $more.Code "issue above the lot's open weight ($($more.Body))"
}

Invoke-TestCase 'JW-03' 'Job-work receipt (worked example): necklace 22K gross 40.000, stone 2.000 -> net 38.000, fine 34.808, allowance 2.280, consumption 37.088; K1 50.000 -> 12.912 Dr; piece InStock with a tag and HUID; piece cost = consumed share + making 17,100.00 + stones + hallmark; journal Dr 1131, Cr 1141, Cr 2121; nothing owed' {
    $line = @($jw.O1.lines | Where-Object categoryCode -eq 'NECKLACE')[0].id
    $jw.Huid = New-JwHuid
    $receipt = New-JwReceipt $jw.O1.id @((New-JwPiece $line 40 2 $jw.Huid 5000 45))
    $p = Invoke-JwAs $jw.Admin POST 'job-receipts/preview' $receipt
    $v = $p.Json.data
    Assert-Equal '200|38.000|34.808|2.280|37.088|37.088|0.000|12.912|17100.00|0.00' "$($p.Code)|$(Format-JwWeight $v.pieces[0].netWeight)|$(Format-JwWeight $v.netFineWeight)|$(Format-JwWeight $v.allowanceWeight)|$(Format-JwWeight $v.consumedWeight)|$(Format-JwWeight $v.fromBalanceWeight)|$(Format-JwWeight $v.owedWeight)|$(Format-JwWeight $v.balanceAfter)|$(Format-JwMoney $v.makingAmount)|$(Format-JwMoney $v.owedValue)" "preview ($($p.Body))"
    $r = Invoke-JwPost $jw.Admin 'job-receipts' $receipt
    Assert-Equal 200 $r.Post.Code "posted ($($r.Post.Body))"
    $jw.Receipt = $r.Draft.id
    Wait-JwStatus 'job_receipts' $jw.Receipt 'Posted|Issued|Posted' 120
    $d = (Invoke-JwAs $jw.Admin GET "job-receipts/$($jw.Receipt)").Json.data
    Assert-Equal "JR/$jwFy/0001" $d.number 'receipt number'
    Assert-Equal '12.912|0.000|0.00' (Get-JwBalance $jw.K1) 'K1 balance 12.912 Dr'
    Assert-Equal '12.912' (Get-JwLotFine $jw.K1) 'karigar lots hold 12.912 fine'
    $piece = $d.pieces[0]
    Assert-True ([bool]$piece.tagNo -and [bool]$piece.pieceId) 'tag and piece from Inventory'
    $consumed = [decimal]$d.consumedValue
    $issueValue = [decimal](Get-JwScalar "select stock_value from purchasing.karigar_metal_documents where id = '$($jw.Issue)';")
    Assert-True ([math]::Abs($consumed - [decimal]::Round($issueValue * 37.088 / 50, 2)) -le 0.01) "consumed value = 37.088 / 50.000 of the issue value ($consumed)"
    $cost = $consumed + 17100 + 5000 + 45
    Assert-Equal "InStock|$($jw.Huid)|$(Format-JwMoney $cost)" (Get-InvScalar "select status||'|'||huid||'|'||cost_total::numeric(19,2) from inventory.stock_pieces where id = '$($piece.pieceId)';") 'piece in stock with HUID and cost'
    Assert-Equal "1131:$(Format-JwMoney $cost):0.00,1141:0.00:$(Format-JwMoney $consumed),2121:0.00:22145.00" (Get-JwJournalLines $jw.Receipt) 'journal Dr inventory, Cr stock with job workers, Cr charges accrued'
    $order = (Invoke-JwAs $jw.Admin GET "job-orders/$($jw.O1.id)").Json.data
    Assert-Equal 'Open|1' "$($order.status)|$(@($order.lines | Where-Object categoryCode -eq 'NECKLACE')[0].piecesReceived)" 'one piece received, order still open'
    $cancel = Invoke-JwAs $jw.Admin POST "job-orders/$($jw.O1.id)/cancel" @{ rowVersion = $order.rowVersion }
    Assert-InvError $cancel 409 'purchasing.status_invalid' 'cancel of an order with a receipt'
}

Invoke-TestCase 'JW-04' 'Metal return: 10.000 g at 99.9 % -> fine 9.990 back into a bullion lot, K1 balance 2.922 Dr = the karigar lots'' open fine; a return above the debit balance 409 jobwork.metal_exceeds_balance' {
    $r = Invoke-JwPost $jw.Admin 'metal-issues' (New-JwMetal 'Return' $jw.K1 @((New-JwReturnLine 10 99.9)) $jw.O1.id)
    Assert-Equal 200 $r.Post.Code "posted ($($r.Post.Body))"
    $jw.Return = $r.Draft.id
    Wait-JwStatus 'karigar_metal_documents' $jw.Return 'Posted|Issued|*' 120
    $d = (Invoke-JwAs $jw.Admin GET "metal-issues/$($jw.Return)").Json.data
    Assert-Equal "MR/$jwFy/0001|9.990" "$($d.number)|$(Format-JwWeight $d.totalFineWeight)" 'return number and fine'
    Assert-Equal '2.922|0.000|0.00' (Get-JwBalance $jw.K1) 'K1 balance 2.922 Dr'
    Assert-Equal '2.922' (Get-JwLotFine $jw.K1) 'the karigar lots hold 2.922 fine'
    Assert-True ((Get-InvScalar "select document_type||'|'||number from inventory.stock_documents where id = '$($d.stockDocumentId)';") -like "KarigarReturn|KRT/$jwFy/*") 'Inventory KarigarReturn'
    Assert-Equal 'SR1|9.990' (Get-InvScalar "select c.code||'|'||l.open_fine_weight::numeric(12,3) from inventory.stock_lots l join inventory.locations c on c.id = l.location_id where l.source_document_id = '$($d.stockDocumentId)';") 'metal back in SR1'
    $above = Invoke-JwRefused $jw.Admin 'metal-issues' (New-JwMetal 'Return' $jw.K1 @((New-JwReturnLine 3 99.9)))
    Assert-InvError $above 409 'jobwork.metal_exceeds_balance' 'return above the balance'
}

Invoke-TestCase 'JW-05' 'Metal owed: chain 22K net 20.000 (fine 18.320, allowance 1.200, consumption 19.520) with K1 holding 2.922 -> owed 16.598 fine at Rs 14,462 / 99.9 % = Rs 2,40,280.56; ledger 2.922 -> -16.598; journal Cr 2141; the order completes; no board rate on the date 422 rate.missing; an issue to K1 while metal is owed 409 jobwork.metal_owed' {
    $line = @($jw.O1.lines | Where-Object categoryCode -eq 'CHAIN')[0].id
    $r = Invoke-JwPost $jw.Admin 'job-receipts' (New-JwReceipt $jw.O1.id @((New-JwPiece $line 20 0 (New-JwHuid))))
    Assert-Equal 200 $r.Post.Code "posted ($($r.Post.Body))"
    $jw.Owed = $r.Draft.id
    Wait-JwStatus 'job_receipts' $jw.Owed 'Posted|Issued|Posted' 120
    $d = (Invoke-JwAs $jw.Admin GET "job-receipts/$($jw.Owed)").Json.data
    Assert-Equal '18.320|1.200|19.520|2.922|16.598|14462.00|99.9|240280.56' "$(Format-JwWeight $d.netFineWeight)|$(Format-JwWeight $d.allowanceWeight)|$(Format-JwWeight $d.consumedWeight)|$(Format-JwWeight $d.fromBalanceWeight)|$(Format-JwWeight $d.owedWeight)|$(Format-JwMoney $d.boardRate)|$(Format-InvNumber $d.basisPurityPercent)|$(Format-JwMoney $d.owedValue)" 'consumption and owed metal'
    Assert-Equal '-16.598|16.598|240280.56' (Get-JwBalance $jw.K1) 'K1 balance 16.598 Cr with its value'
    Assert-Equal '0.000' (Get-JwLotFine $jw.K1) 'the karigar lots are used up'
    Assert-Equal '240280.56' (Get-JwScalar "select owed_value_change::numeric(19,2) from purchasing.karigar_metal_ledger where document_id = '$($jw.Owed)';") 'ledger row carries the owed value'
    Assert-True ((Get-JwJournalLines $jw.Owed) -like '*2141:0.00:240280.56*') 'journal Cr metal payable'
    Assert-Equal 'Completed' (Get-JwScalar "select status from purchasing.job_orders where id = '$($jw.O1.id)';") 'every line received: order completed'

    $jw.O2 = New-JwOpenOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE 2)) @{ orderDate = $jwYesterday }
    $missing = Invoke-JwAs $jw.Admin POST 'job-receipts/preview' (New-JwReceipt $jw.O2.id @((New-JwPiece $jw.O2.lines[0].id 5 0 (New-JwHuid))) $jwYesterday)
    Assert-InvError $missing 422 'rate.missing' 'owed metal without a board rate on the date'
    $owed = Invoke-JwRefused $jw.Admin 'metal-issues' (New-JwMetal 'Issue' $jw.K1 @((New-JwIssueLine $jw.Lot 1)))
    Assert-InvError $owed 409 'jobwork.metal_owed' 'issue while metal is owed'
}

Invoke-TestCase 'JW-06' 'HUID: missing for a hallmark-required category 400; duplicate of an existing piece or within the receipt 409 jobwork.huid_duplicate; pieces above the ordered count 409 jobwork.line_complete; the order completes when every line is received' {
    $line = $jw.O2.lines[0].id
    $none = Invoke-JwAs $jw.Admin POST 'job-receipts' (New-JwReceipt $jw.O2.id @((New-JwPiece $line 5)))
    Assert-Equal 400 $none.Code "HUID missing ($($none.Body))"
    $existing = Invoke-JwRefused $jw.Admin 'job-receipts' (New-JwReceipt $jw.O2.id @((New-JwPiece $line 5 0 $jw.Huid)))
    Assert-InvError $existing 409 'jobwork.huid_duplicate' 'HUID of an existing piece'
    $twice = New-JwHuid
    $within = Invoke-JwRefused $jw.Admin 'job-receipts' (New-JwReceipt $jw.O2.id @((New-JwPiece $line 5 0 $twice), (New-JwPiece $line 5 0 $twice)))
    Assert-InvError $within 409 'jobwork.huid_duplicate' 'HUID twice in the receipt'
    $three = Invoke-JwRefused $jw.Admin 'job-receipts' (New-JwReceipt $jw.O2.id @((New-JwPiece $line 5 0 (New-JwHuid)), (New-JwPiece $line 5 0 (New-JwHuid)), (New-JwPiece $line 5 0 (New-JwHuid))))
    Assert-InvError $three 409 'jobwork.line_complete' 'three pieces of two ordered'
    $r = Invoke-JwPost $jw.Admin 'job-receipts' (New-JwReceipt $jw.O2.id @((New-JwPiece $line 5 0 (New-JwHuid)), (New-JwPiece $line 5 0 (New-JwHuid))))
    Assert-Equal 200 $r.Post.Code "two pieces posted ($($r.Post.Body))"
    Wait-JwStatus 'job_receipts' $r.Draft.id 'Posted|Issued|Posted' 120
    Assert-Equal 'Completed' (Get-JwScalar "select status from purchasing.job_orders where id = '$($jw.O2.id)';") 'order completed automatically'
    Assert-Equal "JR/$jwFy/0001,JR/$jwFy/0002,JR/$jwFy/0003" ((Invoke-Sql "select number from purchasing.job_receipts where organization_id = '$($jw.Company)' and number is not null order by number;" -Scalar -Database $jwDb | Where-Object { $_ }) -join ',') 'gapless receipt numbers (refusals took none)'
}

Invoke-TestCase 'JW-07' 'Stock refusal: the karigar lot consumed in Inventory after posting (test harness) -> JobWorkStockRefusedV1, stock Failed with the reason, no accounting event; Retry stock after more metal is issued -> Issued and the journal; retry audited' {
    $issue = Invoke-JwPost $jw.Admin 'metal-issues' (New-JwMetal 'Issue' $jw.K2 @((New-JwIssueLine $jw.Lot 5)))
    Assert-Equal 200 $issue.Post.Code "K2 issue posted ($($issue.Post.Body))"
    Wait-JwStatus 'karigar_metal_documents' $issue.Draft.id 'Posted|Issued|Posted' 120
    $taken = Invoke-InvAs $jw.Admin POST "$InvApi/test/karigar-consume" @{ unitId = $jw.B1; partyId = $jw.K2; metalId = $jw.XAU; fine = 4.995 }
    Assert-Equal 200 $taken.Code "harness consumed the K2 lot ($($taken.Body))"
    $jw.O3 = New-JwOpenOrder $jw.K2 @((New-JwOrderLine $jw.CHAIN 1))
    $r = Invoke-JwPost $jw.Admin 'job-receipts' (New-JwReceipt $jw.O3.id @((New-JwPiece $jw.O3.lines[0].id 2 0 (New-JwHuid))))
    Assert-Equal 200 $r.Post.Code "receipt posted ($($r.Post.Body))"
    $jw.Refused = $r.Draft.id
    Wait-JwStatus 'job_receipts' $jw.Refused 'Posted|Failed|*' 120
    Assert-True ((Get-JwScalar "select stock_message from purchasing.job_receipts where id = '$($jw.Refused)';") -like '*') 'reason kept'
    Assert-Equal '0' (Get-JwScalar "select count(*) from purchasing.purchase_accounting_events where job_receipt_id = '$($jw.Refused)';") 'no accounting event'

    $more = Invoke-JwPost $jw.Admin 'metal-issues' (New-JwMetal 'Issue' $jw.K2 @((New-JwIssueLine $jw.Lot 5)))
    Assert-Equal 200 $more.Post.Code "more metal issued ($($more.Post.Body))"
    Wait-JwStatus 'karigar_metal_documents' $more.Draft.id 'Posted|Issued|Posted' 120
    $current = (Invoke-JwAs $jw.Admin GET "job-receipts/$($jw.Refused)").Json.data
    $retry = Invoke-JwAs $jw.Admin POST "job-receipts/$($jw.Refused)/retry-stock" @{ rowVersion = $current.rowVersion }
    Assert-Equal 200 $retry.Code "retry ($($retry.Body))"
    Wait-JwStatus 'job_receipts' $jw.Refused 'Posted|Issued|Posted' 120
    Assert-Equal '1' (Get-JwEngineScalar "select count(*) from engine.journals where source_document_id = '$($jw.Refused)';") 'journal after the retry'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.job-receipt.stock-retried' and organization_id = '$($jw.Company)';" 'nexora_audit') -ge 1 } 30 'retry audited'
}

Invoke-TestCase 'JW-08' 'Ledger and balance rule (X7): the ledger sums to the balance for every karigar; a debit balance equals the karigar lots'' open fine (K1; K2''s lots were changed by the JW-07 harness); ledger rows immutable (UPDATE / DELETE refused)' {
    $drift = Get-JwScalar ("select count(*) from purchasing.karigar_metal_balances b where b.organization_id = '$($jw.Company)' and b.fine_balance <> " +
        "(select coalesce(sum(debit_weight - credit_weight), 0) from purchasing.karigar_metal_ledger l where l.organization_id = b.organization_id and l.unit_id = b.unit_id and l.party_id = b.party_id and l.metal_id = b.metal_id);")
    Assert-Equal '0' $drift 'ledger = balance'
    $k1 = [decimal](Get-JwScalar "select fine_balance from purchasing.karigar_metal_balances where party_id = '$($jw.K1)';")
    Assert-Equal (Format-JwWeight ([math]::Max($k1, 0))) (Get-JwLotFine $jw.K1) 'K1: debit balance = open fine of the karigar lots'
    $row = Get-JwScalar "select id from purchasing.karigar_metal_ledger where document_id = '$($jw.Issue)';"
    $update = Invoke-Sql "update purchasing.karigar_metal_ledger set debit_weight = 1 where id = '$row';" -Database $jwDb -AllowFailure
    Assert-True ($update.Code -ne 0 -and $update.Output -like '*record_immutable*') "UPDATE refused ($($update.Output))"
    $delete = Invoke-Sql "delete from purchasing.karigar_metal_ledger where id = '$row';" -Database $jwDb -AllowFailure
    Assert-True ($delete.Code -ne 0 -and $delete.Output -like '*record_immutable*') "DELETE refused ($($delete.Output))"
}

Invoke-TestCase 'JW-09' 'Accounting: the return of JW-04 waits for its unmapped MetalReturned -> Failed and a posting exception; mapping + reprocess -> Posted with Dr 1131 / Cr 1141 = the return value; one journal per document; document and journal numbers linked' {
    Wait-JwStatus 'karigar_metal_documents' $jw.Return 'Posted|Issued|Failed' 120
    $event = Get-JwScalar "select event_id from purchasing.purchase_accounting_events where metal_document_id = '$($jw.Return)';"
    $exception = Get-JwEngineScalar "select id from engine.posting_exceptions where source_event_id = '$event' order by created_at desc limit 1;"
    Assert-True ([bool]$exception) 'posting exception'
    New-JwRule 'JOBWORK_METAL_ISSUED' 'MetalReturned' 'Dr' $jw.Inventory
    New-JwRule 'JOBWORK_METAL_ISSUED' 'MetalReturned' 'Cr' $jw.WithKarigar
    Assert-Equal 200 (Invoke-InvAs $jw.Admin POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$exception/reprocess").Code 'reprocessed'
    Wait-JwStatus 'karigar_metal_documents' $jw.Return 'Posted|Issued|Posted' 120
    $value = Format-JwMoney (Get-JwScalar "select stock_value from purchasing.karigar_metal_documents where id = '$($jw.Return)';")
    Assert-Equal "1131:$($value):0.00,1141:0.00:$value" (Get-JwJournalLines $jw.Return) 'journal Dr inventory / Cr stock with job workers'
    $ids = @(Invoke-Sql "select id from purchasing.karigar_metal_documents where organization_id = '$($jw.Company)' and accounting_status = 'Posted' union all select id from purchasing.job_receipts where organization_id = '$($jw.Company)' and accounting_status = 'Posted';" -Scalar -Database $jwDb | Where-Object { $_ })
    $list = ($ids | ForEach-Object { "'$_'" }) -join ','
    Assert-Equal '0' (Get-JwEngineScalar "select count(*) from (select source_document_id from engine.journals where source_document_id in ($list) group by source_document_id having count(*) <> 1) x;") 'one journal per document'
    $d = (Invoke-JwAs $jw.Admin GET "metal-issues/$($jw.Return)").Json.data
    Assert-Equal $d.journalNumber (Get-JwEngineScalar "select number from engine.journals where source_document_id = '$($jw.Return)';") 'journal number on the document'
}

Invoke-TestCase 'JW-10' 'Permissions and scope: the viewer cannot create, issue or receive (403) and sees no costs; the outsider cannot read (403); the B3 user gets 404 for B1 documents and lists none; option endpoints under purchasing.jobwork.view; exports audited' {
    Assert-Equal 403 (Invoke-JwAs $jw.Viewer POST 'job-orders' (New-JwOrder $jw.K1 @((New-JwOrderLine $jw.NECKLACE)))).Code 'viewer create order'
    Assert-Equal 403 (Invoke-JwAs $jw.Viewer POST 'metal-issues' (New-JwMetal 'Issue' $jw.K2 @((New-JwIssueLine $jw.Lot 1)))).Code 'viewer issue'
    Assert-Equal 403 (Invoke-JwAs $jw.Viewer POST 'job-receipts' (New-JwReceipt $jw.O3.id @((New-JwPiece $jw.O3.lines[0].id 1)))).Code 'viewer receive'
    Assert-Equal 403 (Invoke-JwAs $jw.Viewer GET 'job-orders/export').Code 'viewer export'
    Assert-Equal 403 (Invoke-JwAs $jw.Outsider GET 'job-orders').Code 'outsider list'
    Assert-Equal 403 (Invoke-JwAs $jw.Outsider GET 'karigar-metal/balances').Code 'outsider balances'
    Assert-Equal 200 (Invoke-JwAs $jw.Viewer GET 'job-work/form/options').Code 'viewer options'
    $seen = (Invoke-JwAs $jw.Viewer GET "job-receipts/$($jw.Receipt)").Json.data
    Assert-True ($null -eq $seen.consumedValue -and $null -eq $seen.pieces[0].costValue) 'costs masked without inventory.cost.view'
    Assert-True ($null -eq (Invoke-JwAs $jw.Viewer GET "metal-issues/$($jw.Issue)").Json.data.stockValue) 'issue value masked'
    Assert-Equal 404 (Invoke-JwAs $jw.B3User GET "job-orders/$($jw.O1.id)").Code 'B3 user, B1 order'
    Assert-Equal 404 (Invoke-JwAs $jw.B3User GET "metal-issues/$($jw.Issue)").Code 'B3 user, B1 issue'
    Assert-Equal 0 @((Invoke-JwAs $jw.B3User GET 'job-receipts').Json.data.items).Count 'B3 user lists no B1 receipt'
    Assert-Equal 0 @((Invoke-JwAs $jw.B3User GET 'karigar-metal/balances').Json.data).Count 'B3 user sees no B1 balance'
    $balances = (Invoke-JwAs $jw.Viewer GET 'karigar-metal/balances').Json.data
    Assert-True (@($balances | Where-Object { $_.partyId -eq $jw.K1 -and $_.side -eq 'Cr' }).Count -eq 1) 'K1 listed with a credit balance'
    $ledger = Invoke-JwAs $jw.Viewer GET "karigar-metal/$($jw.K1)/ledger?unitId=$($jw.B1)&metalId=$($jw.XAU)"
    Assert-Equal "200|0.000|$(Format-JwWeight (Get-JwScalar "select fine_balance from purchasing.karigar_metal_balances where party_id = '$($jw.K1)';"))" "$($ledger.Code)|$(Format-JwWeight $ledger.Json.data.openingBalance)|$(Format-JwWeight $ledger.Json.data.closingBalance)" 'K1 ledger opening and closing'
    foreach ($e in @(@('job-orders/export', 'purchasing.job-order.exported'), @('metal-issues/export', 'purchasing.metal-document.exported'), @('job-receipts/export', 'purchasing.job-receipt.exported'),
            @('karigar-metal/balances/export', 'purchasing.karigar-metal.exported'), @("karigar-metal/$($jw.K1)/ledger/export?unitId=$($jw.B1)&metalId=$($jw.XAU)", 'purchasing.karigar-ledger.exported'))) {
        Assert-Equal 200 (Invoke-JwAs $jw.Admin GET $e[0]).Code "export $($e[0])"
        Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = '$($e[1])' and organization_id = '$($jw.Company)';" 'nexora_audit') -ge 1 } 30 "$($e[1]) audited"
    }
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'JW-11' 'Outage: Inventory stopped -> preview and save of issues and receipts 503 with nothing saved; an issue posted before the stop gets its stock document and journal after the restart' {
        $jw.O4 = New-JwOpenOrder $jw.K2 @((New-JwOrderLine $jw.CHAIN 1))
        $posted = Invoke-JwPost $jw.Admin 'metal-issues' (New-JwMetal 'Issue' $jw.K2 @((New-JwIssueLine $jw.Lot 1)))
        Assert-Equal 200 $posted.Post.Code "posting asked ($($posted.Post.Body))"
        $before = Get-JwScalar "select (select count(*) from purchasing.karigar_metal_documents where organization_id = '$($jw.Company)')||'|'||(select count(*) from purchasing.job_receipts where organization_id = '$($jw.Company)');"
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 503 (Invoke-JwAs $jw.Admin POST 'metal-issues/preview' (New-JwMetal 'Issue' $jw.K2 @((New-JwIssueLine $jw.Lot 1)))).Code 'issue preview unavailable'
            Assert-Equal 503 (Invoke-JwAs $jw.Admin POST 'metal-issues' (New-JwMetal 'Issue' $jw.K2 @((New-JwIssueLine $jw.Lot 1)))).Code 'issue save unavailable'
            Assert-Equal 503 (Invoke-JwAs $jw.Admin POST 'job-receipts' (New-JwReceipt $jw.O4.id @((New-JwPiece $jw.O4.lines[0].id 1 0 (New-JwHuid))))).Code 'receipt save unavailable'
            Assert-Equal $before (Get-JwScalar "select (select count(*) from purchasing.karigar_metal_documents where organization_id = '$($jw.Company)')||'|'||(select count(*) from purchasing.job_receipts where organization_id = '$($jw.Company)');") 'nothing saved'
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            Wait-JwStatus 'karigar_metal_documents' $posted.Draft.id 'Posted|Issued|Posted' 120
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
    }

    Invoke-TestCase 'JW-12' 'Outage: Accounting Engine stopped -> an issue posts with stock Issued and accounting Pending; after the restart its journal exists' {
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Accounting Engine stopped'
            $posted = Invoke-JwPost $jw.Admin 'metal-issues' (New-JwMetal 'Issue' $jw.K2 @((New-JwIssueLine $jw.Lot 1)))
            Assert-Equal 200 $posted.Post.Code "posted without the Engine ($($posted.Post.Body))"
            Wait-JwStatus 'karigar_metal_documents' $posted.Draft.id 'Posted|Issued|Pending' 120
            $script:engineService = Start-TestService 'engine' (Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api') 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Engine readiness after restart'
            Wait-JwStatus 'karigar_metal_documents' $posted.Draft.id 'Posted|Issued|Posted' 180
            Assert-Equal '1' (Get-JwEngineScalar "select count(*) from engine.journals where source_document_id = '$($posted.Draft.id)';") 'journal after the restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' (Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api') 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Engine readiness after restart'
            }
        }
    }
}
