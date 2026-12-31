<#
.SYNOPSIS
    Sales invoice runtime tests (Phase 4, Sprints 23 / 24, C9a / C9b). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    SI-00..SI-09 (SalesInvoices.md s6, Phase4_C9_Task_Plan.md s5): schema and set-up; the SI-1 walk-in invoice posted at the board rate
    (figures = preview = 1,83,664.66, gapless SI numbers per branch, the revenue journal with the card tender settling the invoice item,
    the pieces Sold through Inventory's Sale document SL/... and the COGS journal at cost); drafts holding their pieces with expiry
    (release on removal and cancel, a lapsed hold re-reserved at posting, a piece taken meanwhile refused with nothing numbered);
    validation (walk-in name, customer rules, branch, sold piece, HUID, rate.missing, tenders and accounts); rate override and discount
    with their keys and the company's limits (approval through Workflow, rejection back to Draft); split tenders, inter-state IGST and
    round-off; immutability and print data; permissions, branch scope, masking and cost visibility; idempotent redelivery; and with
    -IncludeOutageTests the Inventory and Accounting Engine outages.
    SI-10..SI-14 (C9b): order invoicing (SI-3 locked rate with the excess at the board rate, unfixed orders, PartlyInvoiced / Invoiced,
    line mismatch and double invoicing); Stock Reservation pieces taken over from the order (and handed back on cancel), repairs as
    service lines; SI-2 advance adjustment with Exact allocations; credit sales with the due date; and with -IncludeOutageTests the
    Engine stopped with an advance adjustment and Inventory stopped at the take-over.

    One company with branches B1 / B2 (Kerala 32, the company's registration) and B3 (Karnataka 29) runs the whole story, so the tests
    run in order. GSTINs and HUIDs are generated per run; GSTINs and mobile numbers are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$siTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$si = @{ Huid = 0 }
$siApi = "$GatewayUrl/api/v1/sales"
$siDb = 'nexora_sales'
$siEngineDb = 'nexora_acct_engine'
$siNow = (Get-Date).ToUniversalTime()
$siFyStart = if ($siNow.Month -ge 4) { $siNow.Year } else { $siNow.Year - 1 }
$siFy = '{0:00}-{1:00}' -f ($siFyStart % 100), (($siFyStart + 1) % 100)
$siHarness = "$SampleUrl/api/v1/dev/accounting-events"
$siInvoiceKeys = 'sales.invoice.create,sales.invoice.credit,sales.invoice.discount,sales.invoice.export,sales.invoice.override-rate,sales.invoice.post,sales.invoice.print,sales.invoice.view'
$siMobile = '98' + ('{0:D8}' -f (Get-Random -Minimum 10000000 -Maximum 99999999))

function Get-SiScalar([string] $Sql) { Get-SqlScalar $Sql $siDb }

function Get-SiEngineScalar([string] $Sql) { Get-SqlScalar $Sql $siEngineDb }

function Invoke-SiAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$siApi/$Path" $Body }

function Get-SiAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($si.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-SiGstin([string] $State, [int] $N) {
    $letters = ($siTag.ToUpper() -replace '[^A-Z]', '') + 'KLMNOPQR'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (5000 + $N * 31))S"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

# An invoice line: the tag, optionally a rate (override), a discount, a stone value or a description.
function New-SiLine([string] $Tag, [hashtable] $Values = @{}) {
    $line = [ordered]@{ tagNo = $Tag; rate = $null; discount = $null; stoneValue = $null; description = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

function New-SiTender([string] $Mode, [decimal] $Amount, [string] $Account, $Reference = $null) {
    [ordered]@{ mode = $Mode; amount = $Amount; bankAccountId = $Account; reference = $Reference }
}

# A walk-in invoice of branch B1 with the lines and tenders; $Values replaces header fields.
function New-SiInvoice($Lines, $Tenders = @(), [hashtable] $Values = @{}) {
    $invoice = [ordered]@{ unitId = $si.B1; customerId = $null; walkInName = "RT walk-in $siTag"; walkInMobile = $null; lines = @($Lines); tenders = @($Tenders) }
    foreach ($k in $Values.Keys) { $invoice[$k] = $Values[$k] }
    $invoice
}

function Get-SiInvoice([string] $Id, $User = $null) {
    if (-not $User) { $User = $si.Admin }
    $r = Invoke-SiAs $User GET "invoices/$Id"
    Assert-Equal 200 $r.Code "invoice $Id ($($r.Body))"
    $r.Json.data
}

function New-SiDraft($User, $Invoice) {
    $r = Invoke-SiAs $User POST 'invoices' $Invoice
    Assert-Equal 201 $r.Code "draft ($($r.Body))"
    $r.Json.data
}

function Invoke-SiPost($User, [string] $Id) { Invoke-SiAs $User POST "invoices/$Id/post" @{ rowVersion = (Get-SiInvoice $Id).rowVersion } }

function Get-SiNumberCount { [int](Get-SiScalar "select count(*) from sales.sales_invoices where organization_id = '$($si.Company)' and number is not null;") }

function Format-SiNumber([int] $Sequence) { 'SI/{0}/{1}/{2:0000}' -f $si.B1Code, $siFy, $Sequence }

# Its own loop: a scriptblock handed to Wait-Until would see Wait-Until's $Condition (dynamic scope) and call itself.
function Wait-SiInvoice([string] $Id, [scriptblock] $Test, [string] $What, [int] $Seconds = 90) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Test (Get-SiInvoice $Id)) { return }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $Seconds s waiting for $What"
}

# A showroom of the branch for the pieces of the run (created once per branch).
function Get-SiLocation([string] $Branch) {
    if ($si["Loc$Branch"]) { return $si["Loc$Branch"] }
    $w = Invoke-InvAs $si.Admin POST "$InvApi/warehouses" @{ unitId = $si[$Branch]; code = "SIW$Branch$siTag"; name = "RT invoices $Branch" }
    Assert-Equal 201 $w.Code "warehouse $Branch ($($w.Body))"
    $l = Invoke-InvAs $si.Admin POST "$InvApi/locations" @{ warehouseId = $w.Json.data.id; code = 'SR1'; name = "RT showroom $Branch"; type = 'Showroom'; partyId = $null }
    Assert-Equal 201 $l.Code "showroom $Branch ($($l.Body))"
    $si["Loc$Branch"] = $l.Json.data.id
    $si["Loc$Branch"]
}

# Receives tagged pieces into the branch's showroom; returns their tags (piece ids in $si.Pieces[tag]).
function New-SiPieces([string] $Branch, [string] $Category, [int] $Count, [decimal] $Gross, [decimal] $Cost = 75000, [switch] $NoHuid, $PurityId = $null) {
    $location = Get-SiLocation $Branch
    $lines = foreach ($n in 1..$Count) {
        $si.Huid++
        $huid = if ($NoHuid) { $null } else { ('{0}{1:D3}' -f $siTag.Substring(0, 3), $si.Huid).ToUpper() }
        [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $si[$Category]; designId = $null; purityId = $PurityId
            description = "RT $Category $n"; stoneDetails = $null; purityPercent = $null; grossWeight = $Gross; stoneWeight = 0; huid = $huid; costMetal = $Cost; costMaking = $null
            costStone = $null; costHallmark = $null; costValue = $null; locationId = $location }
    }
    $receipt = Invoke-InvAs $si.Admin POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $si[$Branch]; documentDate = $null; reason = $null; note = "RT SI $Category"; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = @($lines) })
    Assert-Equal 201 $receipt.Code "receipt draft ($($receipt.Body))"
    $post = Invoke-InvAs $si.Admin POST "$InvApi/stock/receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "receipt posted ($($post.Body))"
    foreach ($line in @($post.Json.data.lines | Sort-Object lineNo)) {
        $tag = Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($line.pieceId)';"
        $si.Pieces[$tag] = $line.pieceId
        $tag
    }
}

function Get-SiReservations([string] $InvoiceId) {
    Get-InvScalar "select count(*)||'|'||count(expires_at) from inventory.stock_reservations where owner_type = 'sales.invoice' and owner_id = '$InvoiceId' and released_at is null;"
}

function Get-SiPieceStatus([string] $Tag) { Get-InvScalar "select status from inventory.stock_pieces where id = '$($si.Pieces[$Tag])';" }

function Get-SiAuditCount([string] $Id, [string] $Action) { Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$Id' and action = '$Action';" 'nexora_audit' }

# Receivable Dr | receivable Cr | bank + cash Dr | sales Cr | output tax Cr | round-off (Cr - Dr) | lines of a journal of the company.
function Get-SiJournal([string] $Number) {
    $s = { param([string] $Accounts, [string] $Side) "coalesce(sum(l.$Side) filter (where l.ledger_account_id in ($Accounts)), 0)::numeric(19,2)" }
    Get-SiEngineScalar ("select " + (& $s "'$($si.Receivable)'" 'debit') + "||'|'||" + (& $s "'$($si.Receivable)'" 'credit') + "||'|'||" + (& $s "'$($si.BankLedger)','$($si.CashLedger)'" 'debit') +
        "||'|'||" + (& $s "'$($si.Sales)'" 'credit') + "||'|'||" + (& $s "'$($si.Tax)'" 'credit') + "||'|'||(" + (& $s "'$($si.RoundOff)'" 'credit') + " - " + (& $s "'$($si.RoundOff)'" 'debit') +
        ")::numeric(19,2)||'|'||count(*) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($si.Company)' and j.number = '$Number';")
}

function Invoke-SiDecision($User, [string] $InvoiceId, [string] $Decision) {
    $sql = "select id from workflow.approval_instances where transaction_id = '$InvoiceId' and status = 'Pending' order by created_at desc limit 1;"
    Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 60 "approval instance of $InvoiceId"
    $instance = Get-SqlScalar $sql 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

function Set-SiCategory([string] $Code, [hashtable] $Changes) {
    Wait-Until {
        $c = @((Invoke-InvAs $si.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $Code)[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder }
        foreach ($k in $Changes.Keys) { $body[$k] = $Changes[$k] }
        (Invoke-InvAs $si.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200
    } 30 "category $Code"
}

# C9b: a date as yyyy-MM-dd (PowerShell 7 turns ISO strings of a JSON answer into DateTime).
function Format-SiDate($Value) { if ($Value -is [DateTime]) { $Value.ToString('yyyy-MM-dd') } else { "$Value".Substring(0, 10) } }

function Add-SiDays([string] $Date, [int] $Days) { [DateTime]::ParseExact($Date, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays($Days).ToString('yyyy-MM-dd') }

# C9b: an order line; $Values sets the fields used (empty making / wastage / karat take the category's defaults).
function New-SiOrderLine([hashtable] $Values) {
    $line = [ordered]@{ id = $null; description = $null; categoryId = $null; purityId = $null; estGrossWeight = $null; estNetWeight = $null; pieces = $null
        makingValue = $null; wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

function Get-SiOrder([string] $Id) {
    $r = Invoke-SiAs $si.Admin GET "orders/$Id"
    Assert-Equal 200 $r.Code "order $Id ($($r.Body))"
    $r.Json.data
}

# C9b: an order of branch B1 for $Customer, booked today, confirmed (with $Advance received at confirmation) and marked ready.
function New-SiOrder([string] $Customer, [string] $Type, $Lines, $RateOption = 'Fixed', $Advance = $null) {
    if (-not $si.Today) { $si.Today = Format-SiDate (Invoke-SiAs $si.Admin GET 'form/options').Json.data.today }
    $body = [ordered]@{ unitId = $si.B1; customerId = $Customer; orderType = $Type; bookingDate = $si.Today; promisedDate = (Add-SiDays $si.Today 30); karigarId = $null
        rateOption = $RateOption; note = "RT SI $Type"; lines = @($Lines) }
    $d = Invoke-SiAs $si.Admin POST 'orders' $body
    Assert-Equal 201 $d.Code "order draft ($($d.Body))"
    $c = Invoke-SiAs $si.Admin POST "orders/$($d.Json.data.id)/confirm" @{ rowVersion = $d.Json.data.rowVersion; advance = $Advance }
    Assert-Equal 200 $c.Code "order confirmed ($($c.Body))"
    $r = Invoke-SiAs $si.Admin POST "orders/$($d.Json.data.id)/ready" @{ rowVersion = $c.Json.data.rowVersion }
    Assert-Equal '200|Ready' "$($r.Code)|$($r.Json.data.status)" "order ready ($($r.Body))"
    $r.Json.data
}

# C9b: the invoice of an order (its customer); lines name the order lines.
function New-SiOrderInvoice([string] $OrderId, $Lines, $Tenders = @(), $Customer = $null) {
    if (-not $Customer) { $Customer = $si.C1 }
    New-SiInvoice $Lines $Tenders @{ customerId = $Customer; walkInName = $null; orderId = $OrderId }
}

function New-SiAdvanceTender([string] $Number, [decimal] $Amount) { [ordered]@{ mode = 'Advance'; amount = $Amount; bankAccountId = $null; reference = $null; advanceNumber = $Number } }

function New-SiCreditTender([decimal] $Amount) { [ordered]@{ mode = 'Credit'; amount = $Amount; bankAccountId = $null; reference = $null; advanceNumber = $null } }

# C9b: saves the draft again with one tender of its total ($Mode into $Account) and posts it; returns the posting answer.
function Submit-SiDraft($User, $Draft, $Invoice, [string] $Mode, [string] $Account) {
    $Invoice.tenders = @((New-SiTender $Mode ([decimal]$Draft.total) $Account))
    $u = Invoke-SiAs $User PUT "invoices/$($Draft.id)" @{ invoice = $Invoice; rowVersion = $Draft.rowVersion }
    Assert-Equal 200 $u.Code "draft with its tender ($($u.Body))"
    Invoke-SiPost $User $Draft.id
}

# C9b: the active holds of a piece as count|owner types.
function Get-SiHolds([string] $Tag) {
    Get-InvScalar "select count(*)||'|'||coalesce(string_agg(owner_type, ','), '') from inventory.stock_reservations where piece_id = '$($si.Pieces[$Tag])' and released_at is null;"
}

function Set-SiBoardRate([decimal] $Rate24, [string] $Rate22) {
    $r = Invoke-InvAs $si.Admin POST "$InvApi/board-rates" @{ metalId = $si.XAU; effectiveAt = $null; entries = @(@{ purityId = $si.P24; ratePerGram = $Rate24 }); note = "RT SI $Rate24" }
    Assert-Equal 201 $r.Code "board rate 24K $Rate24 ($($r.Body))"
    Wait-Until { (Format-InvNumber @((Invoke-SiAs $si.Admin GET 'form/rates').Json.data | Where-Object purityCode -eq '22K')[0].ratePerGram) -eq $Rate22 } 30 "22K at $Rate22 for Sales"
}

$si += New-InvCompany "RT-SI-$siTag" "RT invoices $siTag" @('B1', 'B2', 'B3')
$si.Pieces = @{}

Invoke-TestCase 'SI-00' 'Schema and set-up: invoice tables, checks, deferrable line numbers, guard triggers, runtime grants; sales.invoice.* keys, three settings, menu Invoices, Workflow type sales.invoice; catalogue 15 events, Inventory Sale document type; company, registration, categories, board rate, walk-in and customers, bank and cash accounts, mappings, users' {
    Assert-Equal 200 (Invoke-Api GET "$SalesUrl/health/ready" -NoAuth).Code 'Sales readiness'
    Assert-Equal 'sales_invoice_lines,sales_invoice_tenders,sales_invoices' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'sales' and table_name like 'sales_invoice%' order by table_name;" -Scalar -Database $siDb) -join ',') 'invoice tables'
    Assert-Equal '1' (Get-SiScalar "select count(*) from pg_indexes where schemaname = 'sales' and indexname = 'ux_sales_invoices_number';") 'unique invoice number index'
    # C10b: the unique sold-piece index became a check in the line guard that ignores lines taken back by a posted sales return (SR-07).
    Assert-Equal '1|1' (Get-SiScalar "select (select count(*) from pg_indexes where schemaname = 'sales' and indexname = 'ix_sales_invoice_lines_piece')||'|'||(select count(*) from pg_proc where proname = 'guard_sales_invoice_line' and prosrc like '%sales_return_lines%' and prosrc like '%stock.piece_reserved%');") 'piece sold once at a time (index and guard check)'
    Assert-Equal '1' (Get-SiScalar "select count(*) from pg_constraint where conname = 'ux_sales_invoice_lines_no' and condeferrable;") 'deferrable line-number constraint'
    Assert-Equal '3' (Get-SiScalar "select count(distinct tgname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'sales' and not t.tgisinternal and c.relname in ('sales_invoices','sales_invoice_lines','sales_invoice_tenders');") 'guard triggers'
    Assert-True ([int](Get-SiScalar "select count(*) from pg_constraint c join pg_class t on t.oid = c.conrelid where t.relname like 'sales_invoice%' and c.contype = 'c';") -ge 10) 'check constraints'
    Assert-Equal '1' (Get-SiScalar "select count(*) from pg_constraint where conname = 'ck_sales_accounting_events_owner' and pg_get_constraintdef(oid) like '%invoice_id%';") 'accounting events owned by an invoice'
    Assert-Equal 'false|true|true|true|true' (Get-SiScalar "select has_table_privilege('nexora_sales_app','sales.sales_invoices','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_invoice_lines','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_invoice_tenders','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_invoices','UPDATE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_invoice_lines','INSERT');") 'runtime grants (invoices never deleted; draft lines and tenders replaced)'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'sales.invoice.%' and owner_service = 'nexora-sales' and active;" 'nexora_useradmin') -eq $siInvoiceKeys } 60 'eight sales.invoice.* permissions (C9b: credit)'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-sales' and key in ('numbering.sales-invoice.format','sales.invoice.max-discount-percent','sales.invoice.rate-override-tolerance-percent') and active;" 'nexora_config') -eq '3' } 60 'three invoice settings registered'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-inventory' and key = 'numbering.stock-sale.format' and active;" 'nexora_config') -eq '1' } 60 'stock-sale numbering registered by Inventory'
    Assert-Equal 'Sales|Invoices|/sales/invoices|sales.invoice.view|FileDoneOutlined|20' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route||'|'||coalesce(i.permission_key,'')||'|'||i.icon||'|'||i.sort_order from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'sales.invoices';" 'nexora_useradmin') 'menu Sales -> Invoices'
    # Workflow type sales.invoice: a rule of the type is accepted in SI-04 (an unknown type is 400 workflow.rule_invalid).
    # 15 since C9a; 17 since C10a (CUSTOMER_RECEIPT_RECEIVED, CUSTOMER_REFUND_PAID); 19 since C10b (SALES_RETURN_POSTED, STOCK_RETURNED_FROM_SALE).
    Assert-Equal '21' (Get-SqlScalar "select count(*) from acctcfg.accounting_event_definitions where active;" 'nexora_acct_config') 'catalogue of 21 accounting events (C14a: OLD_GOLD_RECEIVED, OLD_GOLD_BALANCE_RETURNED)'
    Assert-Equal '1' (Get-InvScalar "select count(*) from pg_constraint where conname = 'ck_stock_documents_type' and pg_get_constraintdef(oid) like '%Sale''%';") 'Inventory Sale document type'
    Wait-Until { (Get-SiScalar "select count(*) from sales.organizations where id in ('$($si.Company)','$($si.B1)','$($si.B2)','$($si.B3)');") -eq '4' } 60 'units known to Sales'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($si.Company)','$($si.B1)','$($si.B2)');") -eq '3' } 60 'units known to Inventory'
    $si.B1Code = Get-SiScalar "select code from sales.organizations where id = '$($si.B1)';"

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.tax.view', 'accounts.tax.configure',
        'accounts.bank.view', 'accounts.bank.configure', 'accounts.event.view', 'accounts.event.configure', 'workflow.rule.view', 'workflow.rule.configure',
        'inventory.master.view', 'inventory.master.configure', 'inventory.rate.view', 'inventory.rate.configure', 'inventory.stock.view', 'inventory.receipt.create', 'inventory.cost.view',
        'config.setting.view', 'config.setting.configure', 'sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm', 'sales.order.advance',
        'sales.order.cancel', 'sales.order.print', 'parties.kyc.view', 'parties.kyc.edit')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.party.deactivate'))
    $si.Admin = New-InvUser $siTag $si.Company 'admin' ($setup + $parties + @($siInvoiceKeys -split ','))
    $si.Clerk = New-InvUser $siTag $si.Company 'clerk' @('sales.invoice.view', 'sales.invoice.create', 'sales.invoice.post')
    $si.Senior = New-InvUser $siTag $si.Company 'senior' @('sales.invoice.view', 'sales.invoice.create', 'sales.invoice.post', 'sales.invoice.override-rate', 'sales.invoice.discount')
    $si.Viewer = New-InvUser $siTag $si.Company 'viewer' @('sales.invoice.view')
    $si.Outsider = New-InvUser $siTag $si.Company 'outsider' @('inventory.master.view')
    $si.Approver = New-InvUser $siTag $si.Company 'approver' @('sales.invoice.view', 'workflow.approval.view', 'workflow.approval.decide')
    $si.B3User = New-InvUser $siTag $si.Company 'branch3' @('sales.invoice.view', 'sales.invoice.create', 'sales.invoice.post')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($si.B3User.Id)/data-scopes?organizationId=$($si.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $si.B3; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B3 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $si.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $si.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$siFyStart"; startDate = "$siFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $si.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $si.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $si.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $si.GST3 = @((Invoke-InvAs $si.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST3')[0].id
    foreach ($reg in @(@($si.Company, '32', 1), @($si.B3, '29', 2))) {
        $gstin = New-SiGstin $reg[1] $reg[2]
        if ($reg[1] -eq '32') { $si.SellerGstin = $gstin }
        $r = Invoke-InvAs $si.Admin POST "$tax/registrations" @{ unitId = $reg[0]; gstin = $gstin; registrationType = 'Regular'; legalName = "RT invoices $siTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
        Assert-Equal 201 $r.Code "registration $($reg[1]) ($($r.Body))"
    }

    Assert-Equal 200 (Invoke-InvAs $si.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($c in 'NECKLACE', 'CHAIN', 'RING', 'SILVER', 'REPAIR') { $si[$c] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($si.Company)' and code = '$c';" }
    $si.GST18 = @((Invoke-InvAs $si.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST18')[0].id
    $si.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($si.Company)' and code = 'XAU';"
    $si.P24 = Get-InvScalar "select p.id from inventory.purities p where p.metal_id = '$($si.XAU)' and p.code = '24K';"
    # SI-1: making 450 / g, wastage 5 %, hallmark 45 (CHAIN); RING without the HUID rule while its pieces are received (SI-03 turns it on).
    Set-SiCategory 'CHAIN' @{ makingBasis = 'PerGram'; makingValue = 450; wastagePercent = 5; hallmarkCharge = 45; taxCodeId = $si.GST3 }
    Set-SiCategory 'NECKLACE' @{ taxCodeId = $si.GST3 }
    Set-SiCategory 'RING' @{ huidRequired = $false; taxCodeId = $si.GST3 }
    Set-SiCategory 'SILVER' @{ taxCodeId = $si.GST3 }
    Set-SiCategory 'REPAIR' @{ taxCodeId = $si.GST18 }
    $rate = Invoke-InvAs $si.Admin POST "$InvApi/board-rates" @{ metalId = $si.XAU; effectiveAt = $null; entries = @(@{ purityId = $si.P24; ratePerGram = 14462 }); note = 'RT SI 14462' }
    Assert-Equal 201 $rate.Code "board rate 24K 14,462 -> 22K 13,260 ($($rate.Body))"

    foreach ($a in @(@('Receivable', '1121'), @('Payable', '2111'), @('BankLedger', '1112'), @('CashLedger', '1111'), @('Sales', '4100'), @('Tax', '2131'), @('RoundOff', '4910'), @('Cogs', '5100'), @('Stock', '1131'))) {
        $si[$a[0]] = Get-SiAccount $a[1]
        Assert-True ([bool]$si[$a[0]]) "standard chart account $($a[1])"
    }
    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 9'; city = 'Bengaluru'; region = 'Karnataka'; postalCode = '560001'; countryCode = 'IN' })
    $si.C2Gstin = New-SiGstin '29' 11
    foreach ($c in @(@{ key = 'C1'; body = @{ partyType = 'Customer'; creditDays = 30; receivableAccountId = $si.Receivable } },
            @{ key = 'C2'; body = @{ partyType = 'Customer'; registrationType = 'Registered'; gstin = $si.C2Gstin; stateCode = $null; receivableAccountId = $si.Receivable; addresses = $address } },
            @{ key = 'C3'; body = @{ partyType = 'Customer'; receivableAccountId = $si.Receivable } },
            @{ key = 'S1'; body = @{ partyType = 'Supplier'; supplierType = 'Trade'; payableAccountId = $si.Payable } })) {
        $body = $c.body; $body.code = "$($c.key)-$siTag"; $body.name = "RT party $($c.key) $siTag"
        $r = New-RtParty $si.Admin $body
        Assert-Equal 201 $r.Code "party $($c.key) ($($r.Body))"
        $si[$c.key] = $r.Json.data.id
        $si["$($c.key)Version"] = $r.Json.data.rowVersion
    }
    Assert-Equal 200 (Invoke-RtPartyApi $si.Admin POST "$GatewayUrl/api/v1/parties/$($si.C3)/deactivate" @{ rowVersion = $si.C3Version }).Code 'C3 deactivated'
    # C10a: invoices of 2,00,000 and more need a named customer with verified KYC (sales.kyc.threshold-amount, CustomerReceipts CR-07); C1 buys the SI-3 order.
    $kycTypes = @{}
    foreach ($t in (Invoke-RtPartyApi $si.Admin GET "$GatewayUrl/api/v1/parties/form-options").Json.data.kycTypes) { $kycTypes[$t.code] = $t.id }
    $kyc = Invoke-RtPartyApi $si.Admin POST "$GatewayUrl/api/v1/parties/$($si.C1)/kyc" @{ kycTypeId = $kycTypes['AADHAAR']; number = '345678901234'; documentId = $null }
    Assert-Equal 201 $kyc.Code "C1 KYC recorded ($($kyc.Body))"
    Assert-Equal 200 (Invoke-RtPartyApi $si.Admin POST "$GatewayUrl/api/v1/parties/$($si.C1)/kyc/$($kyc.Json.data.id)/verify").Code 'C1 KYC verified'
    $walkIn = Invoke-RtPartyApi $si.Admin POST "$GatewayUrl/api/v1/parties/walk-in" @{ unitId = $null; receivableAccountId = $si.Receivable }
    Assert-Equal 201 $walkIn.Code "walk-in customer ($($walkIn.Body))"
    $si.WalkIn = $walkIn.Json.data.id

    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $si.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $si.BankLedger; name = "RT card bank $siTag"; bankName = 'RT Bank'; accountNumber = '005566778899'; routingCode = 'RTBK0005566' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $si.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $si.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $si.CashLedger; name = "RT counter cash $siTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $si.Cash = $cash.Json.data.id
    $rules = @(@('SALES_TAX_INVOICE_POSTED', 'MetalValue', 'Cr', $si.Sales), @('SALES_TAX_INVOICE_POSTED', 'ValueAddition', 'Cr', $si.Sales),
        @('SALES_TAX_INVOICE_POSTED', 'MakingCharges', 'Cr', $si.Sales), @('SALES_TAX_INVOICE_POSTED', 'StoneValue', 'Cr', $si.Sales),
        @('SALES_TAX_INVOICE_POSTED', 'HallmarkCharges', 'Cr', $si.Sales), @('SALES_TAX_INVOICE_POSTED', 'ServiceCharges', 'Cr', $si.Sales), @('SALES_TAX_INVOICE_POSTED', 'Discount', 'Dr', $si.Sales),
        @('CUSTOMER_ADVANCE_RECEIVED', 'Amount', 'Dr', 'BankAccount'), @('CUSTOMER_ADVANCE_RECEIVED', 'Amount', 'Cr', 'PartyControl'),
        @('SALES_TAX_INVOICE_POSTED', 'CGST', 'Cr', $si.Tax), @('SALES_TAX_INVOICE_POSTED', 'SGST', 'Cr', $si.Tax), @('SALES_TAX_INVOICE_POSTED', 'IGST', 'Cr', $si.Tax),
        @('SALES_TAX_INVOICE_POSTED', 'RoundOffCredit', 'Cr', $si.RoundOff), @('SALES_TAX_INVOICE_POSTED', 'RoundOffDebit', 'Dr', $si.RoundOff),
        @('SALES_TAX_INVOICE_POSTED', 'Gross', 'Dr', 'PartyControl'), @('SALES_TAX_INVOICE_POSTED', 'Tendered', 'Dr', 'BankAccount'), @('SALES_TAX_INVOICE_POSTED', 'Tendered', 'Cr', 'PartyControl'),
        @('STOCK_ISSUED_FOR_SALE', 'CostOfSales', 'Dr', $si.Cogs), @('STOCK_ISSUED_FOR_SALE', 'InventoryIssued', 'Cr', $si.Stock))
    foreach ($rule in $rules) {
        $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Role'; accountRole = $rule[3] }
        if ($rule[3] -notin 'PartyControl', 'BankAccount') { $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $rule[3] } }
        $r = Invoke-InvAs $si.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[2]) ($($r.Body))"
    }

    $options = Invoke-SiAs $si.Viewer GET 'form/options'
    Assert-Equal 200 $options.Code "form options for an invoice user ($($options.Body))"
    $o = $options.Json.data
    Assert-Equal 'False|False|10|2' "$($o.canOverrideRate)|$($o.canDiscount)|$(Format-InvNumber $o.maxDiscountPercent)|$(Format-InvNumber $o.rateOverrideTolerancePercent)" 'invoice limits in the form options'
    Assert-Equal 'True|True' "$((Invoke-SiAs $si.Senior GET 'form/options').Json.data.canOverrideRate)|$((Invoke-SiAs $si.Senior GET 'form/options').Json.data.canDiscount)" 'keys of the senior clerk'
    $w = Invoke-SiAs $si.Viewer GET "form/walk-in?unitId=$($si.B1)"
    Assert-Equal "200|$($si.WalkIn)" "$($w.Code)|$($w.Json.data.id)" "walk-in of the branch ($($w.Body))"
    Assert-Equal 403 (Invoke-SiAs $si.Outsider GET 'form/options').Code 'form options need sales.order.view or sales.invoice.view'
    Wait-Until { (Format-InvNumber @((Invoke-SiAs $si.Viewer GET 'form/rates').Json.data | Where-Object purityCode -eq '22K')[0].ratePerGram) -eq '13260' } 30 '22K at 13,260 for Sales'

    # C10a: the cash limit (sales.cash.limit-amount, default 2,00,000; CustomerReceipts CR-08) is off for this company: the SI stories take more cash from C1 in a day.
    Assert-True ((Set-InvSetting $si.Admin 'sales.cash.limit-amount' 0).Code -in 200, 201, 204) 'cash limit off for the invoice stories'
    $si.Chains = @(New-SiPieces 'B1' 'CHAIN' 12 6.2)
    $si.Rings = @(New-SiPieces 'B1' 'RING' 2 4 -NoHuid)
    $si.B2Chain = @(New-SiPieces 'B2' 'CHAIN' 1 6.2)[0]
    $p925 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($si.Company)' and m.code = 'XAG' and p.code = '925';"
    $si.Silver = @(New-SiPieces 'B1' 'SILVER' 1 20 -Cost 1500 -PurityId $p925)[0]
    Assert-Equal 'InStock' (Get-SiPieceStatus $si.Chains[0]) 'pieces in stock'
}

Invoke-TestCase 'SI-01' 'SI-1 posted (X1): preview = draft = 1,83,664.66; SI/B1/yy-yy/0001 then 0002 gapless; revenue journal Dr customer / Cr components and CGST = SGST, the card tender Dr bank / Cr customer settling the Invoice item; pieces Sold, stock document SL/..., COGS journal at cost; statuses Posted / Issued / Posted; cost only with inventory.cost.view' {
    $lines = @((New-SiLine $si.Chains[0]), (New-SiLine $si.Chains[1]))
    $p = Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = (New-SiInvoice $lines @() @{ walkInName = $null }); invoiceId = $null }
    Assert-Equal 200 $p.Code "preview ($($p.Body))"
    $t = $p.Json.data
    Assert-Equal 'False|164424|8221.2|5580|0|90|178315.2|2674.73|2674.73|0|183664.66' "$($t.interState)|$(Format-InvNumber $t.metalValue)|$(Format-InvNumber $t.valueAddition)|$(Format-InvNumber $t.making)|$(Format-InvNumber $t.discount)|$(Format-InvNumber $t.hallmarking)|$(Format-InvNumber $t.taxable)|$(Format-InvNumber $t.cgst)|$(Format-InvNumber $t.sgst)|$(Format-InvNumber $t.igst)|$(Format-InvNumber $t.total)" 'SI-1 preview 1,83,664.66'
    Assert-Equal "Board|13260|$(@($t.lines)[0].huid)" "$(@($t.lines)[0].rateSource)|$(Format-InvNumber @($t.lines)[0].rate)|$((Invoke-SiAs $si.Viewer GET "form/invoice-piece?unitId=$($si.B1)&tagNo=$($si.Chains[0])").Json.data.huid)" 'board rate and the HUID of the piece'
    Assert-Equal 0 @($t.approvalReasons).Count 'no approval reason'

    $before = Get-SiNumberCount
    $d = New-SiDraft $si.Clerk (New-SiInvoice $lines @((New-SiTender 'Card' 183664.66 $si.Bank 'CARD-RT-1')) @{ walkInMobile = $siMobile })
    Assert-Equal "Draft|183664.66|$(Format-InvNumber $t.taxable)|True|$($si.WalkIn)" "$($d.status)|$(Format-InvNumber $d.total)|$(Format-InvNumber $d.taxable)|$($d.isWalkIn)|$($d.customerId)" 'draft = preview, booked to the walk-in'
    Assert-True ($null -eq $d.number -and $d.draftRef) 'no number on a draft'
    Assert-Equal '2|2' (Get-SiReservations $d.id) 'pieces held for the draft with expiry'
    $r = Invoke-SiPost $si.Clerk $d.id
    Assert-Equal 200 $r.Code "posted ($($r.Body))"
    $i = $r.Json.data
    Assert-Equal "Posted|$(Format-SiNumber ($before + 1))|Pending" "$($i.status)|$($i.number)|$($i.stockStatus)" 'first SI number'
    # Inventory may issue the pieces (reservations released as Issued) before this check: count the holds made without expiry.
    Assert-Equal '2' (Get-InvScalar "select count(*) from inventory.stock_reservations where owner_type = 'sales.invoice' and owner_id = '$($d.id)' and expires_at is null and coalesce(release_reason, 'Issued') = 'Issued';") 'pieces reserved without expiry at posting'
    $si.Si1 = $i.id

    Wait-SiInvoice $si.Si1 { param($x) $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Posted' } 'stock issued and accounting posted' 120
    $i = Get-SiInvoice $si.Si1
    Assert-True ($i.stockDocumentNumber -like "SL/$siFy/*") "stock document $($i.stockDocumentNumber)"
    Assert-Equal 'Sold|Sold' "$(Get-SiPieceStatus $si.Chains[0])|$(Get-SiPieceStatus $si.Chains[1])" 'pieces Sold'
    Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.stock_reservations where owner_id = '$($si.Si1)' and released_at is null;") 'reservations closed by the issue'
    Assert-Equal '183664.66|183664.66|183664.66|178315.20|5349.46|0.00|9' (Get-SiJournal $i.journalNumber) 'revenue journal: Dr customer 1,83,664.66, Cr sales 1,78,315.20 and tax 5,349.46; card Dr bank / Cr customer'
    Assert-Equal 'Sales|SalesInvoice' (Get-SiEngineScalar "select source_module||'|'||source_document_type from engine.journals where organization_id = '$($si.Company)' and number = '$($i.journalNumber)';") 'journal from Sales'
    Assert-Equal "Invoice|Dr|0.00|Settled" (Get-SiEngineScalar "select o.kind||'|'||o.side||'|'||o.open_amount::numeric(19,2)||'|'||o.status from engine.open_items o join engine.journals j on j.id = o.journal_id where j.number = '$($i.journalNumber)' and j.organization_id = '$($si.Company)' and o.side = 'Dr';") 'the Invoice item settled by the card tender'
    $cost = Get-InvScalar "select sum(cost_total)::numeric(19,2) from inventory.stock_pieces where id in ('$($si.Pieces[$si.Chains[0]])','$($si.Pieces[$si.Chains[1]])');"
    $cogs = Get-SiEngineScalar "select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($si.Cogs)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($si.Stock)'), 0)::numeric(19,2)||'|'||max(j.source_document_type)||'|'||count(l.party_id) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($si.Company)' and j.source_module = 'Inventory' and j.source_document_id::text = '$(Get-InvScalar "select id from inventory.stock_documents where source_document_id = '$($i.id)';")';"
    Assert-Equal "$cost|$cost|StockSale|0" $cogs 'COGS journal Dr cost of sales / Cr inventory at the pieces'' cost'
    Assert-Equal "$cost" ('{0:0.00}' -f (@($i.lines | ForEach-Object { [decimal]$_.cost }) | Measure-Object -Sum).Sum) 'line cost from Inventory'
    Assert-True (@((Get-SiInvoice $si.Si1 $si.Viewer).lines | Where-Object { $null -ne $_.cost }).Count -eq 0) 'no cost without inventory.cost.view'
    Wait-Until { (Get-SiAuditCount $si.Si1 'sales.invoice.posted') -eq '1' } 30 'posting audited'

    $second = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $si.Chains[2])) @())
    $total = [decimal]$second.total
    $u = Invoke-SiAs $si.Clerk PUT "invoices/$($second.id)" @{ invoice = (New-SiInvoice @((New-SiLine $si.Chains[2])) @((New-SiTender 'Cash' $total $si.Cash))); rowVersion = $second.rowVersion }
    Assert-Equal 200 $u.Code "draft with a cash tender ($($u.Body))"
    $s = Invoke-SiPost $si.Clerk $second.id
    Assert-Equal "200|$(Format-SiNumber ($before + 2))" "$($s.Code)|$($s.Json.data.number)" "second number, no gap ($($s.Body))"
    $si.Si2 = $second.id
}

Invoke-TestCase 'SI-02' 'Drafts: tag reserved with expiry (owner sales.invoice); the same tag on another draft 409; removing a line and cancelling the draft release; a lapsed hold is re-reserved at posting; a piece taken meanwhile 409 with nothing numbered' {
    $a = $si.Chains[3]; $b = $si.Chains[4]
    $d = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $a)))
    Assert-Equal '1|1' (Get-SiReservations $d.id) 'held with expiry'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $a)))) 409 'stock.piece_reserved' 'the held tag on another draft'
    Assert-Equal 'False' "$((Invoke-SiAs $si.Viewer GET "form/invoice-piece?unitId=$($si.B1)&tagNo=$a").Json.data.available)" 'not available to another counter'
    Assert-Equal 'True' "$((Invoke-SiAs $si.Viewer GET "form/invoice-piece?unitId=$($si.B1)&tagNo=$a&invoiceId=$($d.id)").Json.data.available)" 'available to its own draft'
    $u = Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice @((New-SiLine $b))); rowVersion = $d.rowVersion }
    Assert-Equal 200 $u.Code "line replaced ($($u.Body))"
    Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.stock_reservations where piece_id = '$($si.Pieces[$a])' and released_at is null;") 'removed line released'
    Assert-Equal '1|1' (Get-SiReservations $d.id) 'the new line held'
    Assert-Equal 409 (Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice @((New-SiLine $b))); rowVersion = $d.rowVersion }).Code 'stale row version'
    $c = Invoke-SiAs $si.Clerk POST "invoices/$($d.id)/cancel" @{ rowVersion = $u.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($c.Code)|$($c.Json.data.status)" "draft cancelled ($($c.Body))"
    Assert-Equal '0|0' (Get-SiReservations $d.id) 'cancel releases'
    Assert-InvError (Invoke-SiAs $si.Clerk POST "invoices/$($d.id)/cancel" @{ rowVersion = $c.Json.data.rowVersion }) 409 'sales.status_invalid' 'cancel twice'

    # Lapsed holds (reservations are immutable, so the company's hold time is cut to a minute and Inventory's expiry job releases them):
    # one draft per piece, each saved again with its tender (renewing the hold), then both lapse.
    Assert-Equal 200 (Set-InvSetting $si.Admin 'inventory.reservation.minutes' 1).Code 'holds expire after a minute'
    try {
        $l = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $a)))
        Assert-Equal 200 (Invoke-SiAs $si.Clerk PUT "invoices/$($l.id)" @{ invoice = (New-SiInvoice @((New-SiLine $a)) @((New-SiTender 'Upi' ([decimal]$l.total) $si.Bank 'UPI-RT'))); rowVersion = $l.rowVersion }).Code 'tender added'
        $m = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $b)))
        Assert-Equal 200 (Invoke-SiAs $si.Clerk PUT "invoices/$($m.id)" @{ invoice = (New-SiInvoice @((New-SiLine $b)) @((New-SiTender 'Cash' ([decimal]$m.total) $si.Cash))); rowVersion = $m.rowVersion }).Code 'tender added'
        Assert-Equal '1|1' (Get-SiReservations $l.id) 'renewed hold with expiry'
        Wait-Until { (Get-SiReservations $l.id) -eq '0|0' -and (Get-SiReservations $m.id) -eq '0|0' } 180 'holds lapsed'
    }
    finally { Set-InvSetting $si.Admin 'inventory.reservation.minutes' $null | Out-Null }
    Assert-Equal 'Expired' (Get-InvScalar "select string_agg(distinct release_reason, ',') from inventory.stock_reservations where owner_type = 'sales.invoice' and owner_id = '$($l.id)' and expires_at is not null and release_reason <> 'Owner';") 'released by the expiry job'

    # A lapsed hold is reserved again without expiry at posting.
    $p = Invoke-SiPost $si.Clerk $l.id
    Assert-Equal '200|Posted' "$($p.Code)|$($p.Json.data.status)" "lapsed hold re-reserved at posting ($($p.Body))"

    # A lapsed hold taken by another draft: the posting is refused and nothing is numbered.
    $other = New-SiDraft $si.Senior (New-SiInvoice @((New-SiLine $b)))
    $before = Get-SiNumberCount
    Assert-InvError (Invoke-SiPost $si.Clerk $m.id) 409 'stock.piece_reserved' 'the piece taken by another draft'
    Assert-Equal "Draft|$before" "$((Get-SiInvoice $m.id).status)|$(Get-SiNumberCount)" 'nothing numbered'
    $null = Invoke-SiAs $si.Senior POST "invoices/$($other.id)/cancel" @{ rowVersion = $other.rowVersion }
    $null = Invoke-SiAs $si.Clerk POST "invoices/$($m.id)/cancel" @{ rowVersion = (Get-SiInvoice $m.id).rowVersion }
}

Invoke-TestCase 'SI-03' 'Validation: walk-in name, mobile digits, customer rules (supplier, inactive), piece of another branch / unknown tag 400, sold piece 409, HUID missing 422, rate.missing 422, tender sum and account rule 400, no tender at posting; field names in the 400 answers' {
    $one = @((New-SiLine $si.Chains[5]))
    $r = Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice $one @() @{ walkInName = '' })
    Assert-InvError $r 400 'sales.invoice.customer_invalid' 'walk-in without a name'
    Assert-True ($r.Body -match 'walkInName') "field walkInName in the answer ($($r.Body))"
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice $one @() @{ walkInMobile = '98765' })) 400 'sales.invoice.customer_invalid' 'mobile of five digits'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice $one @() @{ customerId = $si.S1; walkInName = $null })) 400 'sales.invoice.customer_invalid' 'supplier only'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice $one @() @{ customerId = $si.C3; walkInName = $null })) 400 'sales.invoice.customer_invalid' 'inactive customer'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $si.B2Chain)))) 400 'sales.invoice.line_invalid' 'piece of branch B2 on a B1 invoice'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine "NOPE-$siTag")))) 400 'sales.invoice.line_invalid' 'unknown tag'
    Assert-Equal 404 (Invoke-SiAs $si.Viewer GET "form/invoice-piece?unitId=$($si.B1)&tagNo=NOPE-$siTag").Code 'unknown tag in the lookup'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $si.Chains[0])))) 409 'stock.piece_reserved' 'sold piece'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $si.Chains[5]), (New-SiLine $si.Chains[5])))) 400 'sales.invoice.line_invalid' 'the same tag twice'
    Set-SiCategory 'RING' @{ huidRequired = $true }
    Assert-Equal 'True|' "$((Invoke-SiAs $si.Viewer GET "form/invoice-piece?unitId=$($si.B1)&tagNo=$($si.Rings[0])").Json.data.huidRequired)|$((Invoke-SiAs $si.Viewer GET "form/invoice-piece?unitId=$($si.B1)&tagNo=$($si.Rings[0])").Json.data.huid)" 'lookup shows the HUID rule'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $si.Rings[0])))) 422 'piece.huid_missing' 'ring without HUID'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = (New-SiInvoice @((New-SiLine $si.Silver))); invoiceId = $null }) 422 'rate.missing' 'silver without a board rate'

    $d = New-SiDraft $si.Clerk (New-SiInvoice $one)
    Assert-InvError (Invoke-SiPost $si.Clerk $d.id) 400 'sales.invoice.tender_mismatch' 'no tender at posting'
    $short = [decimal]$d.total - 1
    Assert-Equal 200 (Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice $one @((New-SiTender 'Card' $short $si.Bank))); rowVersion = $d.rowVersion }).Code 'short tender saved on the draft'
    $r = Invoke-SiPost $si.Clerk $d.id
    Assert-InvError $r 400 'sales.invoice.tender_mismatch' 'tenders below the total'
    Assert-InvError (Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice $one @((New-SiTender 'Cash' ([decimal]$d.total) $si.Bank))); rowVersion = (Get-SiInvoice $d.id).rowVersion }) 400 'sales.invoice.account_invalid' 'cash into a bank account'
    Assert-InvError (Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice $one @((New-SiTender 'Card' ([decimal]$d.total) $si.Cash))); rowVersion = (Get-SiInvoice $d.id).rowVersion }) 400 'sales.invoice.account_invalid' 'card into the cash account'
    Assert-InvError (Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice $one @((New-SiTender 'Card' 0 $si.Bank))); rowVersion = (Get-SiInvoice $d.id).rowVersion }) 400 'sales.invoice.tender_mismatch' 'zero tender'
    Assert-Equal 'Draft' (Get-SiInvoice $d.id).status 'still a draft'
    $null = Invoke-SiAs $si.Clerk POST "invoices/$($d.id)/cancel" @{ rowVersion = (Get-SiInvoice $d.id).rowVersion }
}

Invoke-TestCase 'SI-04' 'Rate override and discount: 403 without the keys; discount above making 400; within the limits posted at once and audited; beyond the limits PendingApproval -> no rule: approved automatically; with a Workflow rule: approved -> Posted, rejected -> Draft with the reason' {
    $tag = $si.Chains[5]
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $tag @{ rate = 13100 })))) 403 'sales.invoice.override_denied' 'rate without sales.invoice.override-rate'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $tag @{ discount = 100 })))) 403 'sales.invoice.override_denied' 'discount without sales.invoice.discount'
    Assert-InvError (Invoke-SiAs $si.Senior POST 'invoices' (New-SiInvoice @((New-SiLine $tag @{ discount = 5000 })))) 400 'sales.invoice.discount_invalid' 'discount above the making (2,790)'

    # Within the limits (making 2,790: 10 % = 279; board 13,260: 2 % = 13,004.80): posted at once.
    $p = (Invoke-SiAs $si.Senior POST 'invoices/preview' @{ invoice = (New-SiInvoice @((New-SiLine $tag @{ rate = 13100; discount = 200 }))); invoiceId = $null }).Json.data
    Assert-Equal 'Override|13100|200|0' "$(@($p.lines)[0].rateSource)|$(Format-InvNumber @($p.lines)[0].rate)|$(Format-InvNumber @($p.lines)[0].discount)|$(@($p.approvalReasons).Count)" 'override and discount within the limits'
    $d = New-SiDraft $si.Senior (New-SiInvoice @((New-SiLine $tag @{ rate = 13100; discount = 200 })) @((New-SiTender 'Card' ([decimal]$p.total) $si.Bank)))
    Assert-Equal "$(Format-InvNumber $p.total)" (Format-InvNumber $d.total) 'draft = preview'
    $r = Invoke-SiPost $si.Senior $d.id
    Assert-Equal '200|Posted' "$($r.Code)|$($r.Json.data.status)" "posted at once ($($r.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($d.id)' and action = 'sales.invoice.created' and new_values::text like '%13260%' and new_values::text like '%13100%';" 'nexora_audit') -eq '1' } 30 'board and new rate in the audit'
    Wait-SiInvoice $d.id { param($x) $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Posted' } 'override invoice issued and accounted'
    Assert-InvError (Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice @((New-SiLine $tag))); rowVersion = (Get-SiInvoice $d.id).rowVersion }) 409 'sales.status_invalid' 'a posted invoice cannot change'

    # Beyond the limits without a rule: PendingApproval, then approved automatically.
    $over = New-SiDraft $si.Senior (New-SiInvoice @((New-SiLine $si.Chains[6] @{ discount = 500 })))
    $p2 = (Invoke-SiAs $si.Senior POST 'invoices/preview' @{ invoice = (New-SiInvoice @((New-SiLine $si.Chains[6] @{ discount = 500 }))); invoiceId = $over.id }).Json.data
    Assert-Equal 'Discount line 1: 17.92% of making (limit 10%)' (@($p2.approvalReasons) -join ',') 'preview names the reason, the line and the limit'
    Assert-Equal 200 (Invoke-SiAs $si.Senior PUT "invoices/$($over.id)" @{ invoice = (New-SiInvoice @((New-SiLine $si.Chains[6] @{ discount = 500 })) @((New-SiTender 'Card' ([decimal]$over.total) $si.Bank))); rowVersion = $over.rowVersion }).Code 'tender'
    $r = Invoke-SiPost $si.Senior $over.id
    Assert-Equal '200|PendingApproval|Discount line 1' "$($r.Code)|$($r.Json.data.status)|$(($r.Json.data.approvalReasons -split ':')[0])" "sent for approval ($($r.Body))"
    Wait-SiInvoice $over.id { param($x) $x.status -eq 'Posted' -and $x.number } 'approved without a rule and posted'

    $rule = Invoke-InvAs $si.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'sales.invoice'; name = "RT invoices $siTag"; organizationUnitId = $null; amountFrom = 1; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $si.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    try {
        $low = New-SiDraft $si.Senior (New-SiInvoice @((New-SiLine $si.Chains[7] @{ rate = 12500 })))
        Assert-Equal 200 (Invoke-SiAs $si.Senior PUT "invoices/$($low.id)" @{ invoice = (New-SiInvoice @((New-SiLine $si.Chains[7] @{ rate = 12500 })) @((New-SiTender 'Card' ([decimal]$low.total) $si.Bank))); rowVersion = $low.rowVersion }).Code 'tender'
        $before = Get-SiNumberCount
        $r = Invoke-SiPost $si.Senior $low.id
        Assert-Equal '200|PendingApproval|RateOverride line 1' "$($r.Code)|$($r.Json.data.status)|$(($r.Json.data.approvalReasons -split ':')[0])" "rate 5.7 % below the board waits ($($r.Body))"
        Assert-Equal "$before" "$(Get-SiNumberCount)" 'not numbered while pending'
        Assert-InvError (Invoke-SiAs $si.Senior POST "invoices/$($low.id)/cancel" @{ rowVersion = $r.Json.data.rowVersion }) 409 'sales.status_invalid' 'a pending invoice is not cancelled by the counter'
        Assert-Equal 200 (Invoke-SiDecision $si.Approver $low.id 'reject').Code 'rejected'
        Wait-SiInvoice $low.id { param($x) $x.status -eq 'Draft' -and $x.rejectionReason } 'back to Draft with the reason'
        Assert-Equal '1|1' (Get-SiReservations $low.id) 'the pieces held again with expiry'
        $r = Invoke-SiPost $si.Senior $low.id
        Assert-Equal 'PendingApproval' $r.Json.data.status "sent again ($($r.Body))"
        Assert-Equal 200 (Invoke-SiDecision $si.Approver $low.id 'approve').Code 'approved'
        Wait-SiInvoice $low.id { param($x) $x.status -eq 'Posted' -and $x.number } 'posted after approval'
        Assert-Equal 'Sold' (Get-SiPieceStatus $si.Chains[7]) 'piece sold'
    }
    finally {
        $current = Invoke-InvAs $si.Admin GET "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)"
        $null = Invoke-InvAs $si.Admin POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $current.Json.data.rowVersion }
    }
}

Invoke-TestCase 'SI-05' 'Split tenders card + cash (two Tendered lines to two accounts), named B2B customer of Karnataka from a Kerala branch -> IGST, round-off on -> RoundOff component in the journal' {
    $tag = $si.Chains[8]
    $p = (Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = (New-SiInvoice @((New-SiLine $tag)) @() @{ customerId = $si.C2; walkInName = $null }); invoiceId = $null }).Json.data
    Assert-Equal 'True|0|0' "$($p.interState)|$(Format-InvNumber $p.cgst)|$(Format-InvNumber $p.sgst)" 'inter-state: no CGST / SGST'
    Assert-True ([decimal]$p.igst -gt 0) 'IGST'
    $card = [decimal]50000
    $cash = [decimal]$p.total - $card
    $d = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $tag)) @((New-SiTender 'Card' $card $si.Bank), (New-SiTender 'Cash' $cash $si.Cash)) @{ customerId = $si.C2; walkInName = $null })
    $r = Invoke-SiPost $si.Clerk $d.id
    Assert-Equal '200|Posted|False' "$($r.Code)|$($r.Json.data.status)|$($r.Json.data.isWalkIn)" "B2B invoice posted ($($r.Body))"
    Wait-SiInvoice $d.id { param($x) $x.accountingStatus -eq 'Posted' } 'B2B accounting posted' 120
    $i = Get-SiInvoice $d.id
    $j = (Get-SiJournal $i.journalNumber) -split '\|'
    Assert-Equal "$('{0:0.00}' -f [decimal]$p.total)|$('{0:0.00}' -f [decimal]$p.igst)" "$($j[2])|$($j[4])" 'Dr bank + cash = total; Cr IGST'
    Assert-Equal '2' (Get-SiEngineScalar "select count(*) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($si.Company)' and j.number = '$($i.journalNumber)' and l.debit > 0 and l.ledger_account_id in ('$($si.BankLedger)','$($si.CashLedger)');") 'one bank line per tender account'
    Assert-Equal 'Invoice|0.00|Settled' (Get-SiEngineScalar "select o.kind||'|'||o.open_amount::numeric(19,2)||'|'||o.status from engine.open_items o join engine.journals j on j.id = o.journal_id where j.number = '$($i.journalNumber)' and j.organization_id = '$($si.Company)' and o.side = 'Dr';") 'B2B invoice item settled'

    Assert-True ((Set-InvSetting $si.Admin 'sales.invoice.round-off' $true).Code -in 200, 201, 204) 'round-off on'
    try {
        $tag2 = $si.Chains[9]
        Wait-Until { [decimal](Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = (New-SiInvoice @((New-SiLine $tag2))); invoiceId = $null }).Json.data.roundOff -ne 0 } 60 'round-off applied by the preview'
        $q = (Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = (New-SiInvoice @((New-SiLine $tag2))); invoiceId = $null }).Json.data
        Assert-Equal '0' (Format-InvNumber ([decimal]$q.total % 1)) 'whole rupees'
        $d2 = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $tag2)) @((New-SiTender 'Upi' ([decimal]$q.total) $si.Bank 'UPI-RT-RO')))
        Assert-Equal '200' "$((Invoke-SiPost $si.Clerk $d2.id).Code)" 'round-off invoice posted'
        Wait-SiInvoice $d2.id { param($x) $x.accountingStatus -eq 'Posted' } 'round-off accounting posted' 120
        $j2 = (Get-SiJournal (Get-SiInvoice $d2.id).journalNumber) -split '\|'
        Assert-Equal ('{0:0.00}' -f [decimal]$q.roundOff) $j2[5] 'RoundOff component in the journal'
    }
    finally { $null = Set-InvSetting $si.Admin 'sales.invoice.round-off' $null }
}

Invoke-TestCase 'SI-06' 'Immutability: direct SQL on a posted invoice, its lines and tenders is refused by the guards, deletes are refused; print data of the posted SI-1 (seller GSTIN, HUID, HSN, mobile, total for the amount in words); a draft is not printed' {
    foreach ($sql in @("update sales.sales_invoices set total = 1 where id = '$($si.Si1)';", "update sales.sales_invoice_lines set discount = 1 where invoice_id = '$($si.Si1)';",
            "update sales.sales_invoice_tenders set amount = 1 where invoice_id = '$($si.Si1)';", "delete from sales.sales_invoice_tenders where invoice_id = '$($si.Si1)';",
            "delete from sales.sales_invoice_lines where invoice_id = '$($si.Si1)';", "delete from sales.sales_invoices where id = '$($si.Si1)';",
            "insert into sales.sales_invoice_lines select (gen_random_uuid()), invoice_id, 99, kind, null, null, huid, description, category_id, category_code, purity_id, purity_code, purity_percent, gross_weight, stone_weight, net_weight, fine_weight, rate_source, board_rate, rate, wastage_percent, making_basis, making_value, metal_value, value_addition, making, discount, stones, hallmarking, service_charge, taxable, tax, line_value, tax_code_id, tax_code, tax_rate_percent, hsn_code, cost, false from sales.sales_invoice_lines where invoice_id = '$($si.Si1)' limit 1;")) {
        $r = Invoke-Sql $sql -Database $siDb -AllowFailure
        Assert-True ($r.Code -ne 0) "refused: $($sql.Substring(0, [Math]::Min(60, $sql.Length))) ($($r.Output))"
    }
    $upd = Invoke-Sql "update sales.sales_invoices set total = 1 where id = '$($si.Si1)';" -Database $siDb -AllowFailure
    Assert-True ($upd.Output -like '*record_immutable*') "guard message ($($upd.Output))"
    Assert-Equal '183664.66' (Get-SiScalar "select total::numeric(19,2) from sales.sales_invoices where id = '$($si.Si1)';") 'unchanged'

    $p = Invoke-SiAs $si.Admin GET "invoices/$($si.Si1)/print"
    Assert-Equal 200 $p.Code "print data ($($p.Body))"
    $d = $p.Json.data
    Assert-Equal "$($si.SellerGstin)|32|$siMobile|183664.66|2" "$($d.seller.gstin)|$($d.seller.stateCode)|$($d.invoice.walkInMobile)|$(Format-InvNumber $d.invoice.total)|$(@($d.invoice.lines | Where-Object { $_.huid }).Count)" 'seller GSTIN, mobile in full, total, HUIDs'
    Assert-True ([bool]@($d.invoice.lines)[0].hsnCode) 'HSN on the lines'
    Assert-Equal "RT invoices $siTag" $d.companyName 'company name'
    $draft = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $si.Chains[10])))
    Assert-InvError (Invoke-SiAs $si.Admin GET "invoices/$($draft.id)/print") 409 'sales.status_invalid' 'a draft is not a tax invoice'
    $si.OpenDraft = $draft.id
}

Invoke-TestCase 'SI-07' 'Permissions on every endpoint, branch scope (404), walk-in mobile masked in the list, export and audit, the B2B GSTIN masked without parties.taxid.reveal, cost never without inventory.cost.view' {
    $id = $si.Si1
    foreach ($call in @(@('POST', 'invoices', (New-SiInvoice @((New-SiLine $si.Chains[11])))), @('POST', 'invoices/preview', @{ invoice = (New-SiInvoice @((New-SiLine $si.Chains[11]))) }),
            @('PUT', "invoices/$($si.OpenDraft)", @{ invoice = (New-SiInvoice @((New-SiLine $si.Chains[10]))); rowVersion = 1 }), @('POST', "invoices/$($si.OpenDraft)/cancel", @{ rowVersion = 1 }),
            @('POST', "invoices/$($si.OpenDraft)/post", @{ rowVersion = 1 }), @('POST', "invoices/$id/retry-stock", @{ rowVersion = 1 }), @('GET', "invoices/$id/print", $null),
            @('GET', 'invoices/export', $null))) {
        Assert-Equal 403 (Invoke-SiAs $si.Viewer $call[0] $call[1] $call[2]).Code "viewer: $($call[0]) $($call[1])"
    }
    foreach ($path in @('invoices', "invoices/$id", "form/walk-in?unitId=$($si.B1)", "form/invoice-piece?unitId=$($si.B1)&tagNo=$($si.Chains[11])")) {
        Assert-Equal 403 (Invoke-SiAs $si.Outsider GET $path).Code "outsider: $path"
    }
    Assert-Equal 404 (Invoke-SiAs $si.B3User GET "invoices/$id").Code 'B1 invoice outside the B3 scope'
    Assert-True (@((Invoke-SiAs $si.B3User GET 'invoices').Json.data.items | Where-Object id -eq $id).Count -eq 0) 'not in the B3 list'
    Assert-Equal 403 (Invoke-SiAs $si.B3User POST 'invoices' (New-SiInvoice @((New-SiLine $si.Chains[11])))).Code 'B3 user cannot invoice in B1'

    $list = Invoke-SiAs $si.Viewer GET "invoices?search=$([uri]::EscapeDataString($si.Chains[0]))"
    Assert-Equal 200 $list.Code "list by tag ($($list.Body))"
    $row = @($list.Json.data.items | Where-Object id -eq $id)[0]
    Assert-True ($row -and $row.walkInMobile -and $row.walkInMobile -ne $siMobile -and -not ($list.Body -match $siMobile)) 'mobile masked in the list'
    Assert-Equal $siMobile (Get-SiInvoice $id $si.Viewer).walkInMobile 'mobile in full on the invoice screen'
    $export = Invoke-SiAs $si.Admin GET "invoices/export?status=Posted"
    Assert-Equal 200 $export.Code "export ($($export.Body.Substring(0, [Math]::Min(200, $export.Body.Length))))"
    Assert-True (-not ($export.Body -match $siMobile)) 'mobile masked in the export'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'sales.invoice.exported' and organization_id = '$($si.Company)';" 'nexora_audit') -ge '1' } 30 'export audited'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$id' and (coalesce(new_values::text, '') like '%$siMobile%' or coalesce(previous_values::text, '') like '%$siMobile%');" 'nexora_audit') 'mobile masked in the audit'

    $b2b = Get-SiScalar "select id from sales.sales_invoices where organization_id = '$($si.Company)' and customer_id = '$($si.C2)' and status = 'Posted' limit 1;"
    $v = Get-SiInvoice $b2b $si.Viewer
    Assert-True ($v.customerGstin -and $v.customerGstin -ne $si.C2Gstin) 'GSTIN masked without parties.taxid.reveal'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$b2b' and coalesce(new_values::text, '') like '%$($si.C2Gstin)%';" 'nexora_audit') 'no GSTIN in the audit'
    Assert-True (@($v.lines | Where-Object { $null -ne $_.cost }).Count -eq 0) 'no cost for the viewer'
    Assert-True (-not ((Invoke-SiAs $si.Viewer GET "form/invoice-piece?unitId=$($si.B1)&tagNo=$($si.Chains[11])").Body -match '"cost')) 'no cost in the piece lookup'
}

Invoke-TestCase 'SI-08' 'Idempotency (X4): SalesTaxInvoicePostedV1 redelivered (new event id) -> still one stock document and one COGS journal; the accounting event redelivered with its id -> still one revenue journal; retry-stock of an issued invoice 409' {
    $i = Get-SiInvoice $si.Si1
    $pieces = @($i.lines | ForEach-Object { @{ lineId = $_.id; lineNo = $_.lineNo; pieceId = $_.pieceId; tagNumber = $_.tagNo } })
    $payload = @{ organizationId = $si.Company; invoiceId = $i.id; invoiceNumber = $i.number; unitId = $si.B1; invoiceDate = $i.invoiceDate; pieces = @($pieces) }
    $r = Invoke-Api POST $siHarness (@{ contract = 'SalesTaxInvoicePostedV1'; payload = $payload; eventId = $null } | ConvertTo-Json -Compress -Depth 8)
    Assert-Equal 200 $r.Code "redelivered stock event ($($r.Body))"
    Start-Sleep -Seconds 5
    Assert-Equal '1' (Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($i.id)';") 'one Sale document'
    Assert-Equal '1' (Get-SiEngineScalar "select count(*) from engine.journals where organization_id = '$($si.Company)' and source_module = 'Inventory' and source_document_id::text = '$(Get-InvScalar "select id from inventory.stock_documents where source_document_id = '$($i.id)';")';") 'one COGS journal'

    $event = Get-SiScalar "select event_id from sales.sales_accounting_events where invoice_id = '$($i.id)' limit 1;"
    $doc = @{ organizationUnitId = $si.B1; sourceModule = 'Sales'; sourceDocumentType = 'SalesInvoice'; sourceDocumentId = $i.id; documentNumber = $i.number; documentDate = $i.invoiceDate
        narration = 'RT redelivery'; partyId = $si.WalkIn; bankAccountId = $si.Bank; paymentMethod = 'Card'; dueDate = $null }
    $a = Invoke-Api POST $siHarness (@{ contract = 'SalesTaxInvoiceAccountingPostedV1'; payload = @{ organizationId = $si.Company; document = $doc; lines = @(@{ component = 'Gross'; amount = 1; itemCategory = $null }); allocations = @() }; eventId = $event } | ConvertTo-Json -Compress -Depth 8)
    Assert-Equal 200 $a.Code "redelivered accounting event ($($a.Body))"
    Start-Sleep -Seconds 5
    Assert-Equal '1' (Get-SiEngineScalar "select count(*) from engine.journals where organization_id = '$($si.Company)' and source_module = 'Sales' and source_document_id::text = '$($i.id)';") 'one revenue journal'
    Assert-InvError (Invoke-SiAs $si.Clerk POST "invoices/$($i.id)/retry-stock" @{ rowVersion = $i.rowVersion }) 409 'sales.invoice.stock_not_failed' 'retry of an issued invoice'
}

Invoke-TestCase 'SI-10' 'Custom orders (C9b, SalesInvoices.md 1.5 X2): SI-3 rate-fixed WO-1 -> 44.000 g at the locked 13,260 + 1.500 g at the board 13,400 = metal 6,03,540.00, lock consumed, order Invoiced; an unfixed order at the board rate, PartlyInvoiced then Invoiced; a piece of another category 400 order_line_mismatch, another customer 400, a line invoiced twice 409, a rate on a locked line 400, an invoiced order not cancelled' {
    $wo1 = New-SiOrder $si.C1 'Custom' @((New-SiOrderLine @{ categoryId = $si.NECKLACE; estGrossWeight = 42.5; estNetWeight = 40; pieces = 1; estStoneValue = 25000; stoneDetails = 'RT rubies'; designRef = 'D-101' }))
    $lock = @($wo1.rateLocks)[0]
    Assert-Equal '13260|44|0' "$(Format-InvNumber $lock.ratePerGram)|$(Format-InvNumber $lock.lockedNetWeight)|$(Format-InvNumber $lock.invoicedWeight)" 'WO-1: 44.000 g of 22K locked at 13,260'
    $unfixed = New-SiOrder $si.C1 'Custom' @((New-SiOrderLine @{ categoryId = $si.CHAIN; estNetWeight = 6.2; pieces = 1 }), (New-SiOrderLine @{ categoryId = $si.CHAIN; estNetWeight = 6.2; pieces = 1 })) 'Unfixed'
    $necklace = @(New-SiPieces 'B1' 'NECKLACE' 1 45.5)[0]
    $chains = @(New-SiPieces 'B1' 'CHAIN' 2 6.2)
    $wl = @($wo1.lines)[0].id
    try {
        Set-SiBoardRate 14614 '13400'
        Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = (New-SiOrderInvoice $wo1.id @((New-SiLine $chains[0] @{ orderLineId = $wl }))); invoiceId = $null }) 400 'sales.invoice.order_line_mismatch' 'a chain on the necklace line'
        Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiOrderInvoice $wo1.id @((New-SiLine $necklace @{ orderLineId = $wl })) @() $si.C2)) 400 'sales.invoice.customer_invalid' 'the invoice of an order is for its customer'
        Assert-InvError (Invoke-SiAs $si.Senior POST 'invoices/preview' @{ invoice = (New-SiOrderInvoice $wo1.id @((New-SiLine $necklace @{ orderLineId = $wl; rate = 13000 }))); invoiceId = $null }) 400 'sales.invoice.line_invalid' 'no rate on a locked line'
        $p = Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = (New-SiOrderInvoice $wo1.id @((New-SiLine $necklace @{ orderLineId = $wl }))); invoiceId = $null }
        Assert-Equal 200 $p.Code "preview of WO-1 ($($p.Body))"
        $l = @($p.Json.data.lines)[0]
        Assert-Equal 'OrderPiece|Locked|13260|44|13400|603540|25000' "$($l.kind)|$($l.rateSource)|$(Format-InvNumber $l.lockedRate)|$(Format-InvNumber $l.lockedWeight)|$(Format-InvNumber $l.rate)|$(Format-InvNumber $l.metalValue)|$(Format-InvNumber $l.stones)" 'SI-3: 44.000 x 13,260 + 1.500 x 13,400 = 6,03,540.00, stones from the order line'
        $invoice = New-SiOrderInvoice $wo1.id @((New-SiLine $necklace @{ orderLineId = $wl }))
        $d = New-SiDraft $si.Clerk $invoice
        Assert-Equal "1|0|$($wo1.number)" "$(Get-SiReservations $d.id)|$($d.orderNumber)" 'order piece held without expiry; the draft names the order'
        $r = Submit-SiDraft $si.Clerk $d $invoice 'Card' $si.Bank
        Assert-Equal '200|Posted' "$($r.Code)|$($r.Json.data.status)" "WO-1 invoice posted ($($r.Body))"
        $after = Get-SiOrder $wo1.id
        Assert-Equal "Invoiced|44|$($d.id)" "$($after.status)|$(Format-InvNumber @($after.rateLocks)[0].invoicedWeight)|$(@($after.lines)[0].invoicedInvoiceId)" 'order Invoiced, lock consumed, line invoiced'
        Assert-Equal '44.000' (Get-SiScalar "select invoiced_weight::numeric(12,3) from sales.sales_order_rate_locks where order_id = '$($wo1.id)';") 'invoiced weight stored'
        Wait-SiInvoice $d.id { param($x) $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Posted' } 'WO-1 invoice issued and posted' 120
        Assert-InvError (Invoke-SiAs $si.Admin POST "orders/$($wo1.id)/cancel" @{ reason = 'RT'; rowVersion = $after.rowVersion }) 409 'sales.status_invalid' 'an invoiced order is not cancelled'
        Wait-Until { (Get-SiAuditCount $wo1.id 'sales.order.invoiced') -eq '1' } 30 'order invoicing audited'

        $ul = @($unfixed.lines | Sort-Object lineNo)
        $first = New-SiOrderInvoice $unfixed.id @((New-SiLine $chains[0] @{ orderLineId = $ul[0].id }))
        $d1 = New-SiDraft $si.Clerk $first
        $l1 = @($d1.lines)[0]
        Assert-Equal 'OrderPiece|Board|13400|83080' "$($l1.kind)|$($l1.rateSource)|$(Format-InvNumber $l1.rate)|$(Format-InvNumber $l1.metalValue)" 'unfixed order at the board rate (6.200 x 13,400)'
        Assert-Equal 200 (Submit-SiDraft $si.Clerk $d1 $first 'Cash' $si.Cash).Code 'first line invoiced'
        Assert-Equal 'PartlyInvoiced' (Get-SiOrder $unfixed.id).status 'order partly invoiced'
        Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiOrderInvoice $unfixed.id @((New-SiLine $chains[1] @{ orderLineId = $ul[0].id })))) 409 'sales.invoice.order_line_invoiced' 'a line invoiced twice'
        $second = New-SiOrderInvoice $unfixed.id @((New-SiLine $chains[1] @{ orderLineId = $ul[1].id }))
        $d2 = New-SiDraft $si.Clerk $second
        Assert-Equal 200 (Submit-SiDraft $si.Clerk $d2 $second 'Cash' $si.Cash).Code 'second line invoiced'
        Assert-Equal 'Invoiced' (Get-SiOrder $unfixed.id).status 'order invoiced'
        Assert-Equal '1' (Get-SiScalar "select count(*) from pg_indexes where schemaname = 'sales' and indexname = 'ux_sales_invoice_lines_order_line';") 'one posted invoice line per order line (unique index)'
    }
    finally { Set-SiBoardRate 14462 '13260' }
}

Invoke-TestCase 'SI-11' 'Stock Reservation and Repair orders (C9b, E-C9-5): the reserved piece is taken over by the invoice (one active hold throughout, the order''s released TakenOver, no expiry), cannot go on another invoice, goes back to the order when the draft is cancelled, and is Sold when posted; a repair is a service line at its charge with GST 18 %, no piece and no stock issue' {
    $tags = @(New-SiPieces 'B1' 'CHAIN' 1 6.2)
    $o = New-SiOrder $si.C1 'StockReservation' @((New-SiOrderLine @{ tagNo = $tags[0] }))
    Assert-Equal '1|sales.order' (Get-SiHolds $tags[0]) 'piece held by the order'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $tags[0])))) 409 'stock.piece_reserved' 'the reserved piece on a plain invoice'
    $line = @($o.lines)[0].id
    $invoice = New-SiOrderInvoice $o.id @((New-SiLine $tags[0] @{ orderLineId = $line }))
    $d = New-SiDraft $si.Clerk $invoice
    Assert-Equal '1|sales.invoice' (Get-SiHolds $tags[0]) 'taken over by the invoice: one active hold'
    Assert-Equal '1|0' (Get-SiReservations $d.id) 'held for the invoice without expiry'
    Assert-Equal '1' (Get-InvScalar "select count(*) from inventory.stock_reservations where owner_type = 'sales.order' and owner_id = '$($o.id)' and release_reason = 'TakenOver';") 'the order''s hold released as TakenOver'
    $x = Invoke-SiAs $si.Clerk POST "invoices/$($d.id)/cancel" @{ rowVersion = (Get-SiInvoice $d.id).rowVersion }
    Assert-Equal 200 $x.Code "draft cancelled ($($x.Body))"
    Assert-Equal '1|sales.order' (Get-SiHolds $tags[0]) 'the cancelled draft hands the piece back to the order'
    $d2 = New-SiDraft $si.Clerk $invoice
    $r = Submit-SiDraft $si.Clerk $d2 $invoice 'Cash' $si.Cash
    Assert-Equal '200|Posted' "$($r.Code)|$($r.Json.data.status)" "reservation invoice posted ($($r.Body))"
    Wait-SiInvoice $d2.id { param($i) $i.stockStatus -eq 'Issued' -and $i.accountingStatus -eq 'Posted' } 'reserved piece issued' 120
    Assert-Equal 'Sold|Invoiced' "$(Get-SiPieceStatus $tags[0])|$((Get-SiOrder $o.id).status)" 'piece Sold, order Invoiced'

    $repair = New-SiOrder $si.C1 'Repair' @((New-SiOrderLine @{ categoryId = $si.REPAIR; serviceCharge = 1500; customerPiece = 'RT customer ring, resize to 14' })) $null
    $rl = @($repair.lines)[0].id
    $service = New-SiOrderInvoice $repair.id @((New-SiLine $null @{ orderLineId = $rl; tagNo = $null }))
    $p = Invoke-SiAs $si.Clerk POST 'invoices/preview' @{ invoice = $service; invoiceId = $null }
    Assert-Equal 200 $p.Code "repair preview ($($p.Body))"
    $sl = @($p.Json.data.lines)[0]
    Assert-Equal 'Service|1500|1500|270|18|1770' "$($sl.kind)|$(Format-InvNumber $sl.serviceCharge)|$(Format-InvNumber $sl.taxable)|$(Format-InvNumber $sl.tax)|$(Format-InvNumber $sl.taxRatePercent)|$(Format-InvNumber $p.Json.data.total)" 'repair: service charge 1,500 + GST 18 % = 1,770'
    $d3 = New-SiDraft $si.Clerk $service
    Assert-Equal '0|0' (Get-SiReservations $d3.id) 'no piece held for a repair'
    $r3 = Submit-SiDraft $si.Clerk $d3 $service 'Cash' $si.Cash
    Assert-Equal '200|Posted|None' "$($r3.Code)|$($r3.Json.data.status)|$($r3.Json.data.stockStatus)" "repair invoice posted, no stock issue ($($r3.Body))"
    Wait-SiInvoice $d3.id { param($i) $i.accountingStatus -eq 'Posted' } 'repair invoice posted to accounting' 120
    $j = (Get-SiJournal (Get-SiInvoice $d3.id).journalNumber) -split '\|'
    Assert-Equal '1770.00|1500.00|270.00' "$($j[0])|$($j[3])|$($j[4])" 'journal: Dr customer 1,770, Cr service charges 1,500 and GST 270'
    Assert-Equal 'Invoiced' (Get-SiOrder $repair.id).status 'repair order invoiced'
}

Invoke-TestCase 'SI-12' 'SI-2 advance adjustment (C9b, X8): open advances of the customer from the Engine (AR/0001 40,000 and AR/0002 20,000 of its order); above the open amount, a walk-in and another customer''s AR 400; tenders Advance 60,000 + card 1,00,000 + cash 23,664.66 -> Exact allocations settle both advances and the invoice item, advance held 0 with the adjusted amounts, open advances empty' {
    $tags = @(New-SiPieces 'B1' 'CHAIN' 2 6.2)
    $order = New-SiOrder $si.C1 'Custom' @((New-SiOrderLine @{ categoryId = $si.CHAIN; estNetWeight = 6.2; pieces = 1 }), (New-SiOrderLine @{ categoryId = $si.CHAIN; estNetWeight = 6.2; pieces = 1 })) 'Unfixed' @{ amount = 40000; mode = 'Upi'; bankAccountId = $si.Bank; reference = 'UPI-RT-SI2' }
    $second = Invoke-SiAs $si.Admin POST "orders/$($order.id)/advance" @{ amount = 20000; mode = 'BankTransfer'; bankAccountId = $si.Bank; reference = 'NEFT-RT-SI2'; rowVersion = (Get-SiOrder $order.id).rowVersion }
    Assert-Equal 200 $second.Code "second advance ($($second.Body))"
    Wait-Until { @((Get-SiOrder $order.id).advances | Where-Object accountingStatus -eq 'Posted').Count -eq 2 } 120 'both advances posted'
    $ars = @((Get-SiOrder $order.id).advances | Sort-Object number | ForEach-Object { $_.number })
    $open = Invoke-SiAs $si.Viewer GET "form/open-advances?customerId=$($si.C1)&unitId=$($si.B1)"
    Assert-Equal 200 $open.Code "open advances ($($open.Body))"
    Assert-Equal "$($ars[0])|40000|$($order.number)|$($ars[1])|20000" "$(@($open.Json.data)[0].number)|$(Format-InvNumber @($open.Json.data)[0].openAmount)|$(@($open.Json.data)[0].orderNumber)|$(@($open.Json.data)[1].number)|$(Format-InvNumber @($open.Json.data)[1].openAmount)" 'both ARs open, with their order'
    Assert-Equal 400 (Invoke-SiAs $si.Viewer GET "form/open-advances?customerId=$($si.WalkIn)&unitId=$($si.B1)").Code 'no advances of the walk-in customer'
    Assert-Equal 403 (Invoke-SiAs $si.Outsider GET "form/open-advances?customerId=$($si.C1)&unitId=$($si.B1)").Code 'open advances need sales.invoice.view'

    $ol = @($order.lines | Sort-Object lineNo)
    $lines = @((New-SiLine $tags[0] @{ orderLineId = $ol[0].id }), (New-SiLine $tags[1] @{ orderLineId = $ol[1].id }))
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiOrderInvoice $order.id $lines @((New-SiAdvanceTender $ars[0] 40000.01)))) 400 'sales.invoice.advance_invalid' 'more than the open amount'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $tags[0])) @((New-SiAdvanceTender $ars[0] 1000)))) 400 'sales.invoice.advance_invalid' 'an advance on a walk-in invoice'
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $tags[0])) @((New-SiAdvanceTender $ars[0] 1000)) @{ customerId = $si.C2; walkInName = $null })) 400 'sales.invoice.advance_invalid' 'another customer''s advance'
    $tenders = @((New-SiAdvanceTender $ars[0] 40000), (New-SiAdvanceTender $ars[1] 20000), (New-SiTender 'Card' 100000 $si.Bank 'CARD-RT-SI2'), (New-SiTender 'Cash' 23664.66 $si.Cash))
    $d = New-SiDraft $si.Clerk (New-SiOrderInvoice $order.id $lines $tenders)
    Assert-Equal '183664.66|Advance|' "$(Format-InvNumber $d.total)|$(@($d.tenders)[0].mode)|$(@($d.tenders)[0].bankAccountId)" 'SI-2 total 1,83,664.66; the advance tender has no account'
    $r = Invoke-SiPost $si.Clerk $d.id
    Assert-Equal '200|Posted' "$($r.Code)|$($r.Json.data.status)" "SI-2 posted ($($r.Body))"
    Wait-SiInvoice $d.id { param($i) $i.accountingStatus -eq 'Posted' -and $i.stockStatus -eq 'Issued' } 'SI-2 posted to accounting' 120
    $i = Get-SiInvoice $d.id
    Assert-Equal '183664.66|123664.66|123664.66|178315.20|5349.46|0.00|10' (Get-SiJournal $i.journalNumber) 'journal: Dr customer 1,83,664.66; card and cash Dr bank / cash, one Cr customer 1,23,664.66; the advances are settled by allocations, not journal lines'
    Assert-Equal 'Invoice|0.00|Settled' (Get-SiEngineScalar "select o.kind||'|'||o.open_amount::numeric(19,2)||'|'||o.status from engine.open_items o join engine.journals j on j.id = o.journal_id where j.number = '$($i.journalNumber)' and j.organization_id = '$($si.Company)' and o.side = 'Dr';") 'invoice item settled by the tenders and the advances'
    Assert-Equal '0.00|Settled|0.00|Settled' (Get-SiEngineScalar "select string_agg(open_amount::numeric(19,2)||'|'||status, '|' order by document_ref) from engine.open_items where organization_id = '$($si.Company)' and kind = 'Advance' and document_ref in ('$($ars[0])','$($ars[1])');") 'both advances settled exactly'
    $after = Get-SiOrder $order.id
    Assert-Equal 'Invoiced|0|40000|20000' "$($after.status)|$(Format-InvNumber $after.advanceHeld)|$(Format-InvNumber @($after.advances | Sort-Object number)[0].adjustedAmount)|$(Format-InvNumber @($after.advances | Sort-Object number)[1].adjustedAmount)" 'advance held 0, both adjusted'
    Assert-Equal 0 @((Invoke-SiAs $si.Viewer GET "form/open-advances?customerId=$($si.C1)&unitId=$($si.B1)").Json.data).Count 'no open advance left'
    $print = Invoke-SiAs $si.Admin GET "orders/$($order.id)/advances/$(@($after.advances | Sort-Object number)[0].id)/print"
    Assert-Equal "200|$($ars[0])|$($order.number)" "$($print.Code)|$($print.Json.data.advance.number)|$($print.Json.data.order.number)" "advance receipt print data ($($print.Body))"
    Assert-Equal "200|$($order.number)" "$((Invoke-SiAs $si.Admin GET "orders/$($order.id)/print").Code)|$((Invoke-SiAs $si.Admin GET "orders/$($order.id)/print").Json.data.order.number)" 'order print data'
    Assert-Equal 403 (Invoke-SiAs $si.Viewer GET "orders/$($order.id)/print").Code 'order print needs sales.order.print'
}

Invoke-TestCase 'SI-13' 'Credit (C9b): a credit tender needs a registered customer (walk-in 400 credit_invalid) and sales.invoice.credit (403 credit_denied); a draft saved with the key posts by a clerk; due date = invoice date + the customer''s 30 credit days; the rest stays an open Invoice item with that due date' {
    $tags = @(New-SiPieces 'B1' 'CHAIN' 1 6.2)
    $lines = @((New-SiLine $tags[0]))
    Assert-InvError (Invoke-SiAs $si.Admin POST 'invoices' (New-SiInvoice $lines @((New-SiCreditTender 1000)))) 400 'sales.invoice.credit_invalid' 'credit to a walk-in'
    $named = @{ customerId = $si.C1; walkInName = $null }
    Assert-InvError (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice $lines @((New-SiCreditTender 1000)) $named)) 403 'sales.invoice.credit_denied' 'credit without sales.invoice.credit'
    $d = New-SiDraft $si.Admin (New-SiInvoice $lines @() $named)
    $credit = [decimal]$d.total - 10000
    $u = Invoke-SiAs $si.Admin PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice $lines @((New-SiTender 'Cash' 10000 $si.Cash), (New-SiCreditTender $credit)) $named); rowVersion = $d.rowVersion }
    Assert-Equal 200 $u.Code "credit draft ($($u.Body))"
    $due = Add-SiDays (Format-SiDate $u.Json.data.invoiceDate) 30
    Assert-Equal $due (Format-SiDate @($u.Json.data.tenders | Where-Object mode -eq 'Credit')[0].dueDate) 'due after 30 credit days'
    $r = Invoke-SiPost $si.Clerk $d.id
    Assert-Equal '200|Posted' "$($r.Code)|$($r.Json.data.status)" "the clerk posts the saved credit draft ($($r.Body))"
    Assert-Equal $due (Format-SiDate $r.Json.data.dueDate) 'due date on the invoice'
    Wait-SiInvoice $d.id { param($i) $i.accountingStatus -eq 'Posted' } 'credit invoice posted to accounting' 120
    $i = Get-SiInvoice $d.id
    Assert-Equal "Invoice|$('{0:0.00}' -f $credit)|PartlyAllocated|$due" (Get-SiEngineScalar "select o.kind||'|'||o.open_amount::numeric(19,2)||'|'||o.status||'|'||o.due_date from engine.open_items o join engine.journals j on j.id = o.journal_id where j.number = '$($i.journalNumber)' and j.organization_id = '$($si.Company)' and o.side = 'Dr';") 'the cash part allocated; the credit stays open in receivables until the due date'
}

if ($IncludeOutageTests) {
    $siEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'

    Invoke-TestCase 'SI-09' 'Outage: Inventory stopped -> new draft and posting 503, nothing numbered; Engine stopped -> the invoice posts (tenders as the draft saved them), accounting Pending -> Posted after the restart; Inventory stopped after posting -> stock Pending -> Issued after the restart' {
        $tag = $si.Chains[11]
        $draft = Get-SiInvoice $si.OpenDraft
        $total = [decimal]$draft.total
        Assert-Equal 200 (Invoke-SiAs $si.Clerk PUT "invoices/$($draft.id)" @{ invoice = (New-SiInvoice @((New-SiLine $si.Chains[10])) @((New-SiTender 'Card' $total $si.Bank))); rowVersion = $draft.rowVersion }).Code 'open draft with its tender'
        $before = Get-SiNumberCount
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 503 (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiInvoice @((New-SiLine $tag)))).Code 'new draft unavailable'
            Assert-Equal 503 (Invoke-SiPost $si.Clerk $draft.id).Code 'posting unavailable'
            Assert-Equal "Draft|$before" "$((Get-SiInvoice $draft.id).status)|$(Get-SiNumberCount)" 'nothing numbered'
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }

        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            # The tenders' accounts were checked against the Engine when the draft was saved: the posting does not need it.
            $r = Invoke-SiPost $si.Clerk $draft.id
            Assert-Equal '200|Posted|Pending' "$($r.Code)|$($r.Json.data.status)|$($r.Json.data.accountingStatus)" "posted while the Engine is down ($($r.Body))"
            Start-Sleep -Seconds 3
            Assert-Equal 'Pending' (Get-SiInvoice $draft.id).accountingStatus 'accounting waits'
            $script:engineService = Start-TestService 'engine' $siEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $siEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
        Wait-SiInvoice $draft.id { param($x) $x.accountingStatus -eq 'Posted' } 'accounting posted after the Engine restart' 180
        Assert-Equal (Format-SiNumber ($before + 1)) (Get-SiInvoice $draft.id).number 'next number, no gap'

        # Inventory stopped after posting: the stock issue waits in the outbox and completes after the restart.
        $d = New-SiDraft $si.Clerk (New-SiInvoice @((New-SiLine $tag)))
        Assert-Equal 200 (Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiInvoice @((New-SiLine $tag)) @((New-SiTender 'Cash' ([decimal]$d.total) $si.Cash))); rowVersion = $d.rowVersion }).Code 'tender'
        Assert-Equal 200 (Invoke-SiPost $si.Clerk $d.id).Code 'posted'
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Start-Sleep -Seconds 2
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
        Wait-SiInvoice $d.id { param($x) $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Posted' } 'stock issued and accounting posted after the restart' 180
    }

    Invoke-TestCase 'SI-14' 'Outage (C9b): Engine stopped -> an invoice with an advance adjustment saved before posts (tenders as saved), accounting Pending -> Posted with its allocation after the restart; Inventory stopped -> invoicing a Stock Reservation order 503, nothing saved, the piece still held by the order' {
        $tags = @(New-SiPieces 'B1' 'CHAIN' 2 6.2)
        $order = New-SiOrder $si.C1 'Custom' @((New-SiOrderLine @{ categoryId = $si.CHAIN; estNetWeight = 6.2; pieces = 1 })) 'Unfixed' @{ amount = 5000; mode = 'Cash'; bankAccountId = $si.Cash; reference = $null }
        Wait-Until { @((Get-SiOrder $order.id).advances | Where-Object accountingStatus -eq 'Posted').Count -eq 1 } 120 'advance posted'
        $ar = @((Get-SiOrder $order.id).advances)[0].number
        $lines = @((New-SiLine $tags[0] @{ orderLineId = @($order.lines)[0].id }))
        $d = New-SiDraft $si.Clerk (New-SiOrderInvoice $order.id $lines)
        $u = Invoke-SiAs $si.Clerk PUT "invoices/$($d.id)" @{ invoice = (New-SiOrderInvoice $order.id $lines @((New-SiAdvanceTender $ar 5000), (New-SiTender 'Cash' ([decimal]$d.total - 5000) $si.Cash))); rowVersion = $d.rowVersion }
        Assert-Equal 200 $u.Code "draft with the advance ($($u.Body))"
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $r = Invoke-SiPost $si.Clerk $d.id
            Assert-Equal '200|Posted|Pending' "$($r.Code)|$($r.Json.data.status)|$($r.Json.data.accountingStatus)" "posted while the Engine is down ($($r.Body))"
            $script:engineService = Start-TestService 'engine' $siEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $siEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
        Wait-SiInvoice $d.id { param($x) $x.accountingStatus -eq 'Posted' } 'accounting posted after the Engine restart' 180
        Assert-Equal '0.00|Settled' (Get-SiEngineScalar "select open_amount::numeric(19,2)||'|'||status from engine.open_items where organization_id = '$($si.Company)' and kind = 'Advance' and document_ref = '$ar';") 'the advance settled by the allocation'
        Assert-Equal '0' (Format-InvNumber (Get-SiOrder $order.id).advanceHeld) 'advance held 0'

        $reserved = New-SiOrder $si.C1 'StockReservation' @((New-SiOrderLine @{ tagNo = $tags[1] }))
        $count = [int](Get-SiScalar "select count(*) from sales.sales_invoices where organization_id = '$($si.Company)';")
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 503 (Invoke-SiAs $si.Clerk POST 'invoices' (New-SiOrderInvoice $reserved.id @((New-SiLine $tags[1] @{ orderLineId = @($reserved.lines)[0].id })))).Code 'take-over unavailable'
            Assert-Equal "$count" (Get-SiScalar "select count(*) from sales.sales_invoices where organization_id = '$($si.Company)';") 'nothing saved'
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
        Assert-Equal '1|sales.order' (Get-SiHolds $tags[1]) 'the piece is still held by the order'
    }
}
