<#
.SYNOPSIS
    Operational reports runtime tests (Phase 4, Sprint 28, C12a and C12b). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    OR-00..OR-10 a parts (OperationalReports.md s5, Phase4_C12_Task_Plan.md s5): the Reporting projections of the Sales and Purchasing
    documents and the sales orders - schema, keys, menu items and the service-only ReportingFeed RPCs; the lazy operational load of a
    company whose documents were posted while Reporting was stopped (503 during the load, the Development-only seam
    Reporting:Testing:OperationalLoadPauseSeconds = 8 for that restart); the sales register with the client invoice SI-CALC-01, an
    inter-state invoice and a sales return; the purchase register; the GST summary against both registers; the order book with locked
    rates, advances, karigar / job order and overdue days; order changes followed by snapshot version; idempotency and the older
    snapshot ignored (harness re-delivery with new event ids); permissions, branch scope, export-log and the sensitive-data scan;
    reconciliation drift repaired by re-read, a fabricated row removed by an operational rebuild (409 while running, audited);
    OR-10 with -IncludeOutageTests stops Sales.
    C12b (b parts and OR-11..OR-17): the stock, karigar-metal, board-rate and Inventory reference projections - schema, keys, menu items and
    the Inventory / karigar feed kinds (OR-00b); the stock ledger against the Inventory piece and lot histories after tagging, transfer,
    adjustment and melt (OR-11); the stock summary against Inventory Stock -> Summary (OR-12); karigar balances, FIFO ageing and entries
    against Purchasing (OR-13); board-rate history with an approved and a pending rate (OR-14); the Inventory reference re-read and a category
    rename (OR-15); the dashboard Operations tiles (OR-16); OperationalStock / KarigarMetal / BoardRate drift repaired (OR-17); permissions,
    scope, export-log and the sensitive-data scan (OR-08b); a fabricated movement removed by an operational rebuild (OR-09b); OR-10b with
    -IncludeOutageTests stops Inventory.
    C13 (E-C13-3): OR-18 - a reconciliation stopped by an unexpected error ends Failed (reconciliation.unexpected_error), never Running.
    Test simulations: OR-17 changes projected rows; OR-09b inserts a fabricated stock movement (removed by the rebuild); OR-18 renames
    reporting.board_rates for one run (restored in finally).
    Test simulations: OR-09 changes a projected total and inserts a fabricated projection row (removed by the rebuild).

    Companies: M (branches B1, B2; the document chain), N (OR-10, created while Sales is stopped), the empty companies of OR-00 / OR-00b,
    Z (OR-16, operational data pending) and the OR-10b company (created while Inventory is stopped).

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$orTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$or = @{ Huid = 0; Pieces = @{} }
$orApi = "$GatewayUrl/api/v1/reports"
$orDb = 'nexora_reporting'
$orReportingProject = Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api'
$orMobile = '9876543210'
$orReportKeys = @('reports.sales.view', 'reports.sales.export', 'reports.sales.print', 'reports.purchases.view', 'reports.purchases.export', 'reports.purchases.print',
    'reports.gst.view', 'reports.gst.export', 'reports.gst.print')
$orFyStart = if ((Get-Date).ToUniversalTime().Month -ge 4) { (Get-Date).ToUniversalTime().Year } else { (Get-Date).ToUniversalTime().Year - 1 }
$orGstinPattern = '[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]'

function Get-OrScalar([string] $Sql) { Get-SqlScalar $Sql $orDb }

function Invoke-OrSales([string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $or.Admin $Method "$GatewayUrl/api/v1/sales/$Path" $Body }

function Invoke-OrPurchasing([string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $or.Admin $Method "$GatewayUrl/api/v1/purchasing/$Path" $Body }

function Get-OrReport($User, [string] $Report, [string] $Query = '') { Invoke-InvAs $User GET "$orApi/$($Report)?$Query" }

# Waits until the report answers 200 and $Test accepts its data; returns the data. Its own loop (Wait-Until's dynamic scope).
function Wait-OrReport($User, [string] $Report, [string] $Query, [scriptblock] $Test, [string] $What, [int] $Seconds = 90) {
    $orDeadline = (Get-Date).AddSeconds($Seconds)
    $orLast = $null
    while ((Get-Date) -lt $orDeadline) {
        $orResponse = Get-OrReport $User $Report $Query
        $orLast = "$($orResponse.Code) $($orResponse.Body)"
        if ($orResponse.Code -eq 200 -and (& $Test $orResponse.Json.data)) { return $orResponse.Json.data }
        Start-Sleep -Milliseconds 1000
    }
    if ($orLast.Length -gt 600) { $orLast = $orLast.Substring(0, 600) }
    throw "Timed out after $Seconds s waiting for $What (last $orLast)"
}

function Format-OrAmount($Value) { ([decimal]$Value).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

function Get-OrRange { "from=$($or.Today)&to=$($or.Today)" }

# A valid GSTIN of the state for this run (check character computed; never printed).
function New-OrGstin([string] $State, [int] $N) {
    $letters = ($orTag.ToUpper() -replace '[^A-Z]', '') + 'MNOPQRST'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (6000 + $N * 31))R"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function Set-OrCategory([string] $Code, [hashtable] $Changes) {
    Wait-Until {
        $c = @((Invoke-InvAs $or.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $Code)[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder; mainCategoryId = $c.mainCategoryId }
        foreach ($k in $Changes.Keys) { $body[$k] = $Changes[$k] }
        (Invoke-InvAs $or.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200
    } 30 "category $Code"
}

# A showroom of the branch (created once per branch).
function Get-OrLocation([string] $Branch) {
    if ($or["Loc$Branch"]) { return $or["Loc$Branch"] }
    $w = Invoke-InvAs $or.Admin POST "$InvApi/warehouses" @{ unitId = $or[$Branch]; code = "ORW$Branch$orTag"; name = "RT op reports $Branch" }
    Assert-Equal 201 $w.Code "warehouse $Branch ($($w.Body))"
    $l = Invoke-InvAs $or.Admin POST "$InvApi/locations" @{ warehouseId = $w.Json.data.id; code = 'SR1'; name = "RT op showroom $Branch"; type = 'Showroom'; partyId = $null }
    Assert-Equal 201 $l.Code "showroom $Branch ($($l.Body))"
    $or["Loc$Branch"] = $l.Json.data.id
    $or["Loc$Branch"]
}

# Receives tagged pieces into the branch's showroom; returns their tags.
function New-OrPieces([string] $Branch, [string] $Category, [int] $Count, [decimal] $Gross) {
    $location = Get-OrLocation $Branch
    $lines = foreach ($n in 1..$Count) {
        $or.Huid++
        [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $or[$Category]; designId = $null; purityId = $null
            description = "RT $Category $n"; stoneDetails = $null; purityPercent = $null; grossWeight = $Gross; stoneWeight = 0; huid = ('{0}{1:D3}' -f $orTag.Substring(0, 3), $or.Huid).ToUpper()
            costMetal = 75000; costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $location }
    }
    $receipt = Invoke-InvAs $or.Admin POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $or[$Branch]; documentDate = $null; reason = $null; note = "RT OR $Category"; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = @($lines) })
    Assert-Equal 201 $receipt.Code "receipt draft ($($receipt.Body))"
    $post = Invoke-InvAs $or.Admin POST "$InvApi/stock/receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "receipt posted ($($post.Body))"
    foreach ($line in @($post.Json.data.lines | Sort-Object lineNo)) { Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($line.pieceId)';" }
}

function New-OrLine([string] $Tag, [hashtable] $Values = @{}) {
    $line = [ordered]@{ tagNo = $Tag; rate = $null; discount = $null; stoneValue = $null; description = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

function New-OrTender([string] $Mode, [decimal] $Amount, $Account = $null) { [ordered]@{ mode = $Mode; amount = $Amount; bankAccountId = $Account; reference = $null; advanceNumber = $null } }

# Posts an invoice (preview total -> tenders built by $Tenders from the total) and waits for Posted; returns the invoice.
function New-OrInvoice([hashtable] $Header, $Lines, [scriptblock] $Tenders) {
    $invoice = [ordered]@{ unitId = $or.B1; customerId = $null; walkInName = $null; walkInMobile = $null; lines = @($Lines); tenders = @() }
    foreach ($k in $Header.Keys) { $invoice[$k] = $Header[$k] }
    $preview = Invoke-OrSales POST 'invoices/preview' @{ invoice = $invoice; invoiceId = $null }
    Assert-Equal 200 $preview.Code "invoice preview ($($preview.Body))"
    $invoice.tenders = @(& $Tenders ([decimal]$preview.Json.data.total))
    $d = Invoke-OrSales POST 'invoices' $invoice
    Assert-Equal 201 $d.Code "invoice draft ($($d.Body))"
    $p = Invoke-OrSales POST "invoices/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }
    Assert-Equal 200 $p.Code "invoice posted ($($p.Body))"
    $p.Json.data
}

function Get-OrOrder([string] $Id) { (Invoke-OrSales GET "orders/$Id").Json.data }

function New-OrOrderLine([hashtable] $Values) {
    $line = [ordered]@{ id = $null; description = $null; categoryId = $null; purityId = $null; estGrossWeight = $null; estNetWeight = $null; pieces = $null
        makingValue = $null; wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

# Confirms an order of branch B1 for C1 (promised in $Days days); returns the confirmed order.
function New-OrOrder($Lines, [int] $Days, [hashtable] $Values = @{}, $Advance = $null) {
    $promised = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays($Days).ToString('yyyy-MM-dd')
    $body = [ordered]@{ unitId = $or.B1; customerId = $or.C1; orderType = 'Custom'; bookingDate = $or.Today; promisedDate = $promised; karigarId = $null; rateOption = 'Fixed'
        note = "RT OR order $orTag"; lines = @($Lines) }
    foreach ($k in $Values.Keys) { $body[$k] = $Values[$k] }
    $d = Invoke-OrSales POST 'orders' $body
    Assert-Equal 201 $d.Code "order draft ($($d.Body))"
    $c = Invoke-OrSales POST "orders/$($d.Json.data.id)/confirm" @{ rowVersion = $d.Json.data.rowVersion; advance = $Advance }
    Assert-Equal 200 $c.Code "order confirmed ($($c.Body))"
    $c.Json.data
}

function Get-OrSalesVersion([string] $OrderId) { Get-SqlScalar "select status||'|'||snapshot_version from sales.sales_orders where id = '$OrderId';" 'nexora_sales' }

# Waits until the projected order has the Sales status and snapshot version.
function Wait-OrOrderProjected([string] $OrderId, [string] $What) {
    $expected = Get-OrSalesVersion $OrderId
    Wait-Until { (Get-OrScalar "select status||'|'||snapshot_version from reporting.sales_orders where order_id = '$OrderId';") -eq $expected } 60 "$What projected ($expected)"
    $expected
}

# The order-book row of the order (all statuses).
function Get-OrBookRow([string] $OrderId, [string] $AsOf = $or.Today) {
    $r = Get-OrReport $or.Viewer 'order-book' "asOf=$AsOf&statuses=Confirmed&statuses=InProduction&statuses=Ready&statuses=CancelPending&statuses=Cancelled&statuses=PartlyInvoiced&statuses=Invoiced&pageSize=100"
    Assert-Equal 200 $r.Code "order book ($($r.Body))"
    @($r.Json.data.orders.items | Where-Object orderId -eq $OrderId)[0]
}

function Invoke-OrDecision($User, [string] $OrderId, [string] $Decision) {
    $sql = "select id from workflow.approval_instances where transaction_id = '$OrderId' and status = 'Pending' order by created_at desc limit 1;"
    Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 60 "approval instance of $OrderId"
    $instance = Get-SqlScalar $sql 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

# The Reporting service's own token (client nexora-reporting; the secret from configure-secrets.ps1, never printed).
function Get-OrServiceToken {
    $secret = Get-NexoraCredential 'ReportingServiceClientSecret'
    Assert-True ([bool]$secret) 'ReportingServiceClientSecret provisioned by configure-secrets.ps1'
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-reporting'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of nexora-reporting ($($t.Json.message))"
    $t.Json.data.accessToken
}

function Restart-OrReporting([hashtable] $Settings, [string] $Name = 'reporting') {
    Stop-TestService $script:reportingService
    Wait-Until { -not (Test-NexoraPortInUse 7181) } 30 'Reporting stopped'
    $script:reportingService = Start-TestService $Name $orReportingProject 7181 $Settings
    Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 "Reporting ready ($Name)"
}

function Get-OrOperationalStatus([string] $Company = $or.Company) { Get-OrScalar "select operational_status from reporting.reporting_companies where organization_id = '$Company';" }

# Reconciliation (POST projections/reconcile) until a final status; returns the run detail.
function Invoke-OrReconcile {
    $r = Invoke-InvAs $or.Admin POST "$orApi/projections/reconcile"
    Assert-Equal 202 $r.Code "reconcile requested ($($r.Body))"
    $id = $r.Json.data.runId
    Wait-Until { (Get-OrScalar "select status from reporting.reconciliation_runs where id = '$id';") -in 'Matched', 'Drift', 'Failed' } 120 'reconciliation finished'
    (Invoke-InvAs $or.Admin GET "$orApi/projections/reconciliation-runs/$($id)?pageSize=100").Json.data
}

# ---- OR-00 (part a): schema, catalogues, menu and the service-only feeds ------------------------------------------------
Invoke-TestCase 'OR-00' 'Schema and catalogues (part a): document and order projection tables, operational_status, the operational run kinds and their one-Running index; the nine reports.sales / purchases / gst keys and the two service-only feed keys registered, the nexora-reporting client keys; the four menu items; the ReportingFeed RPCs answer only the Reporting service token' {
    $tables = 'purchase_document_lines,purchase_documents,sales_document_lines,sales_document_tenders,sales_documents,sales_order_lines,sales_order_rate_locks,sales_orders,tax_regions'
    Assert-Equal $tables ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'reporting' and table_name in ('purchase_document_lines','purchase_documents','sales_document_lines','sales_document_tenders','sales_documents','sales_order_lines','sales_order_rate_locks','sales_orders','tax_regions') order by table_name;" -Scalar -Database $orDb) -join ',') 'projection tables (DB design s26)'
    Assert-True ((Get-OrScalar "select column_default from information_schema.columns where table_schema = 'reporting' and table_name = 'reporting_companies' and column_name = 'operational_status';") -like '*NotLoaded*') 'operational_status with default NotLoaded'
    Assert-Equal '1' (Get-OrScalar "select count(*) from pg_constraint where conname = 'ck_reporting_companies_operational_status';") 'status check'
    Assert-Equal '1|1' (Get-OrScalar "select count(*) filter (where indexname = 'ux_rebuild_runs_operational_running' and indexdef like '%OperationalLoad%')||'|'||count(*) filter (where indexname = 'ux_rebuild_runs_running' and indexdef like '%InitialLoad%' and indexdef not like '%OperationalLoad%') from pg_indexes where schemaname = 'reporting';") 'one running operational run and one running ledger run per company'
    Assert-Equal '1' (Get-OrScalar "select count(*) from pg_constraint where conname = 'ck_rebuild_runs_kind' and pg_get_constraintdef(oid) like '%OperationalRebuild%';") 'operational run kinds'
    Assert-Equal '1' (Get-OrScalar "select count(*) from pg_constraint where conname = 'ck_reconciliation_differences_kind' and pg_get_constraintdef(oid) like '%OperationalOrder%';") 'operational difference kinds'
    Assert-Equal 'CASCADE' (Get-OrScalar "select upper(rc.delete_rule) from information_schema.referential_constraints rc where rc.constraint_name like 'fk_sales_document_lines%';") 'lines deleted with their document'
    foreach ($key in $orReportKeys) {
        Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where key = '$key' and owner_service = 'nexora-reporting' and active;" 'nexora_useradmin') -eq '1' } 60 "$key registered by nexora-reporting"
    }
    foreach ($k in @('sales.reporting.feed:nexora-sales', 'purchasing.reporting.feed:nexora-purchasing')) {
        $key, $owner = $k.Split(':')
        Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where key = '$key' and owner_service = '$owner' and active;" 'nexora_useradmin') -eq '1' } 60 "$key registered by $owner"
    }
    $menu = (Invoke-Sql "select m.code||'|'||m.route||'|'||m.permission_key||'|'||m.sort_order||'|'||p.code from useradmin.menu_items m join useradmin.menu_items p on p.id = m.parent_id where m.code in ('reports.sales-register','reports.purchase-register','reports.gst-summary','reports.order-book') and m.active order by m.sort_order;" -Scalar -Database 'nexora_useradmin') -join ','
    Assert-Equal 'reports.sales-register|/reports/sales-register|reports.sales.view|100|reports,reports.purchase-register|/reports/purchase-register|reports.purchases.view|110|reports,reports.gst-summary|/reports/gst-summary|reports.gst.view|120|reports,reports.order-book|/reports/order-book|reports.sales.view|130|reports' $menu 'Reports menu items 100..130'

    $c = New-InvCompany "RT-OR0-$orTag" "RT op reports zero $orTag"
    $admin = New-InvUser "$($orTag)z" $c.Company 'admin' @('accounts.coa.view')
    $service = Get-OrServiceToken
    foreach ($feed in @(@('http://localhost:7242', 'SalesDocuments'), @('http://localhost:7242', 'SalesOrders'), @('http://localhost:7232', 'PurchaseDocuments'))) {
        $u = Invoke-InvProbe 'opfeed' $admin.Token @($c.Company, $feed[0], $feed[1], '50')
        Assert-Equal 'PermissionDenied|PermissionDenied|PermissionDenied' "$($u['records'])|$($u['totals'])|$($u['ids'])" "$($feed[1]) refuses a user token"
        $s = Invoke-InvProbe 'opfeed' $service @($c.Company, $feed[0], $feed[1], '50')
        Assert-Equal 'OK:0|1|True|True|OK:0|OK:0|0|0.00|0.00|0.00|OK:0|InvalidArgument|Unauthenticated' "$($s['records'])|$($s['ids'])|$($s['totals'])|$($s['other-org'])|$($s['unknown-kind'])|$($s['anonymous'])" "$($feed[1]) answers the Reporting token (empty company)"
    }
}

# ---- OR-01: the lazy load of documents posted while Reporting was stopped ------------------------------------------------
Invoke-TestCase 'OR-01' 'Load: with Reporting stopped a company posts the client invoice, an inter-state invoice, a B2 invoice, a sales return, a bill, a purchase return and confirms three orders; Reporting started -> the first report answers 503, the company becomes operational Live and every report shows the documents, each once' {
    $c = New-InvCompany "RT-OR-$orTag" "RT op reports $orTag" @('B1', 'B2')
    $or.Company = $c.Company; $or.B1 = $c.B1; $or.B2 = $c.B2
    Wait-Until { (Get-SqlScalar "select count(*) from sales.organizations where id in ('$($or.Company)','$($or.B1)','$($or.B2)');" 'nexora_sales') -eq '3' } 60 'units known to Sales'
    Wait-Until { (Get-SqlScalar "select count(*) from purchasing.organizations where id in ('$($or.Company)','$($or.B1)','$($or.B2)');" 'nexora_purchasing') -eq '3' } 60 'units known to Purchasing'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($or.Company)','$($or.B1)','$($or.B2)');") -eq '3' } 60 'units known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($or.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view', 'accounts.event.apply-template',
        'accounts.tax.view', 'accounts.tax.configure', 'accounts.bank.view', 'accounts.bank.configure', 'inventory.master.view', 'inventory.master.configure', 'inventory.rate.view',
        'inventory.rate.configure', 'inventory.stock.view', 'inventory.receipt.create', 'inventory.cost.view', 'config.setting.view', 'config.setting.configure', 'workflow.rule.view',
        'workflow.rule.configure', 'reports.projection.view', 'reports.projection.rebuild', 'parties.kyc.view', 'parties.kyc.edit')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit'))
    $documents = @('purchasing.bill.view', 'purchasing.bill.create', 'purchasing.bill.post', 'purchasing.return.view', 'purchasing.return.create', 'purchasing.return.post',
        'sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm', 'sales.order.advance', 'sales.order.cancel', 'sales.invoice.view', 'sales.invoice.create',
        'sales.invoice.post', 'sales.invoice.credit', 'sales.return.view', 'sales.return.create', 'sales.return.post')
    $or.Admin = New-InvUser "$($orTag)a" $or.Company 'admin' ($setup + $parties + $documents + $orReportKeys)
    $or.Viewer = New-InvUser "$($orTag)v" $or.Company 'viewer' @('reports.sales.view', 'reports.purchases.view', 'reports.gst.view')

    Assert-Equal 200 (Invoke-InvAs $or.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IND-AS' }).Code 'chart STANDARD-IND-AS'
    # Reporting tracks a company from its first chart / calendar / party event.
    Wait-Until { (Get-OrScalar "select count(*) from reporting.reporting_companies where organization_id = '$($or.Company)';") -eq '1' } 60 'company known to Reporting'
    $applied = Invoke-InvAs $or.Admin POST "$GatewayUrl/api/v1/accounts/events/mapping-sets/JEWELLERY-RETAIL-IND-AS/apply" @{ version = $null }
    Assert-Equal 200 $applied.Code "mapping set applied ($($applied.Body))"
    $year = Invoke-InvAs $or.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$orFyStart"; startDate = "$orFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $or.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $or.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $or.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $codes = (Invoke-InvAs $or.Admin GET "$tax/codes").Json.data
    $or.GST3 = @($codes | Where-Object code -eq 'GST3')[0].id
    $or.GST18 = @($codes | Where-Object code -eq 'GST18')[0].id
    $or.SellerGstin = New-OrGstin '32' 1
    $reg = Invoke-InvAs $or.Admin POST "$tax/registrations" @{ unitId = $or.Company; gstin = $or.SellerGstin; registrationType = 'Regular'; legalName = "RT op reports $orTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $reg.Code "registration ($($reg.Body))"
    $or.Registration = $reg.Json.data.id

    Assert-Equal 200 (Invoke-InvAs $or.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($code in 'BULLION', 'CHAIN', 'NECKLACE', 'JOBWORK') { $or[$code] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($or.Company)' and code = '$code';" }
    # SI-CALC-01: making 450 / g, wastage 5 %, hallmark 45 (CHAIN), GST 3 %; job work at GST 18 %.
    Set-OrCategory 'CHAIN' @{ makingBasis = 'PerGram'; makingValue = 450; wastagePercent = 5; hallmarkCharge = 45; taxCodeId = $or.GST3 }
    Set-OrCategory 'NECKLACE' @{ taxCodeId = $or.GST3 }
    Set-OrCategory 'BULLION' @{ taxCodeId = $or.GST3 }
    Set-OrCategory 'JOBWORK' @{ taxCodeId = $or.GST18 }
    $or.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($or.Company)' and code = 'XAU';"
    $or.P24 = Get-InvScalar "select id from inventory.purities where metal_id = '$($or.XAU)' and code = '24K';"
    $or.P22 = Get-InvScalar "select id from inventory.purities where metal_id = '$($or.XAU)' and code = '22K';"

    foreach ($a in @(@('Receivable', '1131'), @('Payable', '2122'), @('BankLedger', '1142'), @('CashLedger', '1141'))) {
        $or[$a[0]] = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($or.Company)' and code = '$($a[1])';" 'nexora_acct_config'
        Assert-True ([bool]$or[$a[0]]) "Ind AS chart account $($a[1])"
    }
    $kerala = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 12'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    $karnataka = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 14'; city = 'Bengaluru'; region = 'Karnataka'; postalCode = '560001'; countryCode = 'IN' })
    $or.SupplierGstin = New-OrGstin '32' 11
    $or.CustomerGstin = New-OrGstin '29' 12
    foreach ($p in @(@{ key = 'S1'; body = @{ partyType = 'Supplier'; supplierType = 'Trade'; registrationType = 'Registered'; gstin = $or.SupplierGstin; stateCode = $null; payableAccountId = $or.Payable; addresses = $kerala } },
            @{ key = 'K1'; body = @{ partyType = 'Supplier'; supplierType = 'JobWorker'; registrationType = 'Unregistered'; gstin = $null; stateCode = '32'; payableAccountId = $or.Payable; addresses = $kerala } },
            @{ key = 'C1'; body = @{ partyType = 'Customer'; creditDays = 30; receivableAccountId = $or.Receivable } },
            @{ key = 'C2'; body = @{ partyType = 'Customer'; registrationType = 'Registered'; gstin = $or.CustomerGstin; stateCode = $null; creditDays = 30; receivableAccountId = $or.Receivable; addresses = $karnataka } })) {
        $body = $p.body; $body.code = "$($p.key)-$orTag"; $body.name = "RT op party $($p.key) $orTag"
        $r = New-RtParty $or.Admin $body
        Assert-Equal 201 $r.Code "party $($p.key) ($($r.Body))"
        $or[$p.key] = $r.Json.data.id
    }
    $walkIn = Invoke-RtPartyApi $or.Admin POST "$GatewayUrl/api/v1/parties/walk-in" @{ unitId = $null; receivableAccountId = $or.Receivable }
    Assert-Equal 201 $walkIn.Code "walk-in customer ($($walkIn.Body))"
    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $or.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $or.BankLedger; name = "RT op bank $orTag"; bankName = 'RT Bank'; accountNumber = '006677889900'; routingCode = 'RTBK0006677' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $or.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $or.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $or.CashLedger; name = "RT op cash $orTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $or.Cash = $cash.Json.data.id
    Assert-Equal 200 (Set-InvSetting $or.Admin 'purchasing.bill.attachment-required' $false).Code 'bills without attachments'
    Assert-True ((Set-InvSetting $or.Admin 'sales.cash.limit-amount' 0).Code -in 200, 201, 204) 'cash limit off'
    $or.Today = "$((Invoke-OrSales GET 'form/options').Json.data.today)".Substring(0, 10)
    Start-Sleep -Seconds 3   # settings caches of Purchasing and Sales are invalidated by the settings events
    # C12b: stock movements and board rates are operational events too (any of them starts the load), so the rate and the pieces are
    # entered while Reporting is stopped, like the documents.
    Assert-Equal 'NotLoaded' (Get-OrOperationalStatus) 'operational data not loaded before any operational event'

    $paused = $reportingSettings.Clone()
    $paused['Reporting__Testing__OperationalLoadPauseSeconds'] = '8'
    try {
        Stop-TestService $script:reportingService
        Wait-Until { -not (Test-NexoraPortInUse 7181) } 30 'Reporting stopped'
        Assert-Equal 201 (Invoke-InvAs $or.Admin POST "$InvApi/board-rates" @{ metalId = $or.XAU; effectiveAt = $null; entries = @(@{ purityId = $or.P24; ratePerGram = 14462 }); note = 'RT OR 14462' }).Code 'board rate 24K 14,462 -> 22K 13,260'
        Wait-Until { (Format-InvNumber @((Invoke-OrSales GET 'form/rates').Json.data | Where-Object purityCode -eq '22K')[0].ratePerGram) -eq '13260' } 30 '22K at 13,260 for Sales'
        $or.Chains = @(New-OrPieces 'B1' 'CHAIN' 8 6.2)
        $or.B2Chain = @(New-OrPieces 'B2' 'CHAIN' 1 6.2)[0]

        # SI-1, the client invoice (SI-CALC-01): two 6.200 g 22K chains to a walk-in, card and cash tenders.
        $si1 = New-OrInvoice @{ walkInName = "RT walk-in $orTag"; walkInMobile = $orMobile } @((New-OrLine $or.Chains[0]), (New-OrLine $or.Chains[1])) { param($t) (New-OrTender 'Card' 100000 $or.Bank), (New-OrTender 'Cash' ($t - 100000) $or.Cash) }
        Assert-Equal '178315.20|2674.73|2674.73|183664.66' "$(Format-OrAmount $si1.taxable)|$(Format-OrAmount $si1.cgst)|$(Format-OrAmount $si1.sgst)|$(Format-OrAmount $si1.total)" 'SI-1 = SI-CALC-01'
        $or.Si1 = $si1.id; $or.Si1Number = $si1.number
        # SI-2, inter-state B2B to the Karnataka customer on credit.
        $si2 = New-OrInvoice @{ customerId = $or.C2 } @((New-OrLine $or.Chains[2])) { param($t) (New-OrTender 'Credit' $t) }
        Assert-True ([decimal]$si2.igst -gt 0 -and [decimal]$si2.cgst -eq 0) "SI-2 inter-state IGST ($($si2.igst))"
        $or.Si2 = $si2.id
        # SI-B2, a walk-in invoice of branch B2 (scope test).
        $sib2 = New-OrInvoice @{ unitId = $or.B2; walkInName = "RT walk-in B2 $orTag" } @((New-OrLine $or.B2Chain)) { param($t) (New-OrTender 'Cash' $t $or.Cash) }
        $or.SiB2 = $sib2.id
        Wait-Until { "$((Invoke-OrSales GET "invoices/$($or.Si2)").Json.data.stockStatus)" -eq 'Issued' } 90 'SI-2 stock issued'
        # SR-1, a return of SI-2 credited to the customer.
        $si2Doc = (Invoke-OrSales GET "invoices/$($or.Si2)").Json.data
        $rp = Invoke-OrSales POST 'returns/preview' @{ invoiceId = $or.Si2; invoiceLineIds = @(@($si2Doc.lines)[0].id); returnId = $null }
        Assert-Equal 200 $rp.Code "return preview ($($rp.Body))"
        $tenders = @()
        if ([decimal]$rp.Json.data.refundableMax -gt 0) { $tenders += [ordered]@{ mode = 'BankTransfer'; amount = [decimal]$rp.Json.data.refundableMax; bankAccountId = $or.Bank; reference = $null } }
        $rest = [decimal]$rp.Json.data.total - [decimal]$rp.Json.data.refundableMax
        if ($rest -gt 0) { $tenders += [ordered]@{ mode = 'Credit'; amount = $rest; bankAccountId = $null; reference = $null } }
        $sr = Invoke-OrSales POST 'returns' ([ordered]@{ invoiceId = $or.Si2; reason = 'RT op reports customer returned the chain'; invoiceLineIds = @(@($si2Doc.lines)[0].id); tenders = @($tenders) })
        Assert-Equal 201 $sr.Code "return draft ($($sr.Body))"
        Assert-Equal 200 (Invoke-OrSales POST "returns/$($sr.Json.data.id)/post" @{ rowVersion = $sr.Json.data.rowVersion }).Code 'return posted'
        $or.Sr1 = $sr.Json.data.id

        # PB-1: Metal (100 g bullion), Jewellery (a 50 g necklace) and Service (job work) lines.
        $lines = @([ordered]@{ categoryId = $or.BULLION; description = $null; purityId = $or.P24; purityPercent = $null; grossWeight = 100; stoneWeight = $null; amount = 1446200; useBoardRate = $false; taxCodeId = $null },
            [ordered]@{ categoryId = $or.NECKLACE; description = $null; purityId = $or.P22; purityPercent = $null; grossWeight = 50; stoneWeight = 2; amount = 300000; useBoardRate = $false; taxCodeId = $null },
            [ordered]@{ categoryId = $or.JOBWORK; description = 'RT polishing'; purityId = $null; purityPercent = $null; grossWeight = $null; stoneWeight = $null; amount = 2500; useBoardRate = $false; taxCodeId = $null })
        $bill = Invoke-OrPurchasing POST 'bills' ([ordered]@{ unitId = $or.B1; partyId = $or.S1; supplierBillNo = "SUP-OR-$orTag"; billDate = $or.Today; dueDate = $null; locationId = (Get-OrLocation 'B1')
                roundOff = 0; taxCodeId = $null; note = $null; lines = $lines })
        Assert-Equal 201 $bill.Code "bill draft ($($bill.Body))"
        Assert-Equal 200 (Invoke-OrPurchasing POST "bills/$($bill.Json.data.id)/post" @{ rowVersion = $bill.Json.data.rowVersion }).Code 'bill posted'
        $or.Bill = $bill.Json.data.id
        Wait-Until { (Get-SqlScalar "select status||'|'||stock_status from purchasing.purchase_bills where id = '$($or.Bill)';" 'nexora_purchasing') -eq 'Posted|Received' } 90 'bill Posted, stock Received'
        # PR-1: 40 g of the bullion returned.
        $billLine = @((Invoke-OrPurchasing GET "bills/$($or.Bill)").Json.data.lines | Sort-Object lineNo)[0].id
        $pr = Invoke-OrPurchasing POST 'returns' ([ordered]@{ billId = $or.Bill; returnDate = $null; reason = 'RT op reports metal returned'; roundOff = 0; lines = @([ordered]@{ billLineId = $billLine; grossWeight = 40; tagNumbers = $null; amount = $null }) })
        Assert-Equal 201 $pr.Code "purchase return draft ($($pr.Body))"
        Assert-Equal 200 (Invoke-OrPurchasing POST "returns/$($pr.Json.data.id)/post" @{ rowVersion = $pr.Json.data.rowVersion }).Code 'purchase return posted'
        $or.Pr1 = $pr.Json.data.id

        # Orders: SO-A rate fixed with an advance (promised in 30 days); SO-B unfixed with the karigar (promised in 2 days); SO-C unfixed (OR-06).
        $a = New-OrOrder @((New-OrOrderLine @{ categoryId = $or.NECKLACE; estNetWeight = 10 })) 30 @{} @{ amount = 10000; mode = 'Upi'; bankAccountId = $or.Bank; reference = "UPI-OR-$orTag" }
        $or.SoA = $a.id
        $b = New-OrOrder @((New-OrOrderLine @{ categoryId = $or.NECKLACE; estNetWeight = 5 })) 2 @{ rateOption = 'Unfixed'; karigarId = $or.K1 }
        $or.SoB = $b.id
        $cOrder = New-OrOrder @((New-OrOrderLine @{ categoryId = $or.CHAIN; estNetWeight = 6.2 }), (New-OrOrderLine @{ categoryId = $or.CHAIN; estNetWeight = 6.2 })) 20 @{ rateOption = 'Unfixed' }
        $or.SoC = $cOrder.id
        Wait-Until { (Get-SqlScalar "select count(*) from sales.sales_orders where id = '$($or.SoB)' and job_order_number is not null;" 'nexora_sales') -eq '1' } 90 'job order of SO-B created in Purchasing'

        $script:reportingService = Start-TestService 'reporting-or01' $orReportingProject 7181 $paused
        Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Reporting ready (operational load pause 8 s)'
        $first = Get-OrReport $or.Viewer 'sales-register' (Get-OrRange)
        Assert-Equal 503 $first.Code "first report request while the operational data loads ($($first.Body))"
        Assert-True ((Get-OrOperationalStatus) -in 'Loading') "company Loading after the request ($(Get-OrOperationalStatus))"
        $register = Wait-OrReport $or.Viewer 'sales-register' (Get-OrRange) { param($d) @($d.documents.items).Count -eq 4 } 'four sales documents after the load' 120
        Assert-Equal 'Live' (Get-OrOperationalStatus) 'company operational Live'
        Assert-Equal 'Live' "$($register.meta.operationalStatus)" 'meta shows Live'
    }
    finally {
        Restart-OrReporting $reportingSettings
    }
    Assert-Equal '1|Completed' (Get-OrScalar "select count(*)||'|'||max(status) from reporting.rebuild_runs where organization_id = '$($or.Company)' and kind = 'OperationalLoad';") 'one completed operational load run'
    Assert-Equal '4|2|3' (Get-OrScalar "select (select count(*) from reporting.sales_documents where organization_id = '$($or.Company)')||'|'||(select count(*) from reporting.purchase_documents where organization_id = '$($or.Company)')||'|'||(select count(*) from reporting.sales_orders where organization_id = '$($or.Company)');") 'four sales documents, two purchase documents, three orders - no event lost or doubled'
    Assert-Equal 2 @((Wait-OrReport $or.Viewer 'purchase-register' (Get-OrRange) { param($d) $true } 'purchase register').documents.items).Count 'purchase register shows the bill and the return'
    Assert-Equal 3 @((Wait-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)" { param($d) $true } 'order book').orders.items).Count 'order book shows the three open orders'
    Assert-True (@((Wait-OrReport $or.Viewer 'gst-summary' (Get-OrRange) { param($d) $true } 'GST summary').output).Count -ge 2) 'GST summary has output rows'
}

# ---- OR-02: sales register ------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-02' 'Sales register: SI-1 = SI-CALC-01 (taxable 1,78,315.20, CGST / SGST 2,674.73, total 1,83,664.66) with two tenders, the inter-state IGST invoice, the return negative; line rows with weights, components and tax per line (sum of lines = header); totals; equal to the Sales documents' {
    $d = (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&pageSize=50").Json.data
    $si1 = @($d.documents.items | Where-Object documentId -eq $or.Si1)[0]
    Assert-Equal "Invoice|$($or.Si1Number)|True|False|False|2|12.4|178315.20|2674.73|2674.73|0.00|183664.66" "$($si1.type)|$($si1.number)|$($si1.isWalkIn)|$($si1.b2b)|$($si1.interState)|$($si1.pieces)|$(Format-InvNumber $si1.netWeight)|$(Format-OrAmount $si1.taxable)|$(Format-OrAmount $si1.cgst)|$(Format-OrAmount $si1.sgst)|$(Format-OrAmount $si1.igst)|$(Format-OrAmount $si1.total)" 'SI-1 row'
    Assert-Equal '164424.00|8221.20|5580.00|90.00' "$(Format-OrAmount $si1.metalValue)|$(Format-OrAmount $si1.valueAddition)|$(Format-OrAmount $si1.making)|$(Format-OrAmount $si1.hallmarking)" 'SI-1 components'
    Assert-True ("$($si1.tenderSummary)" -like '*Card*' -and "$($si1.tenderSummary)" -like '*Cash*') "two tenders summarised ($($si1.tenderSummary))"
    $si2 = @($d.documents.items | Where-Object documentId -eq $or.Si2)[0]
    Assert-Equal 'True|True|29|0.00' "$($si2.interState)|$($si2.b2b)|$($si2.stateCode)|$(Format-OrAmount $si2.cgst)" 'SI-2 inter-state B2B, place of supply 29'
    $sr = @($d.documents.items | Where-Object documentId -eq $or.Sr1)[0]
    $owner = Get-SqlScalar "select number||'|'||total::numeric(19,2) from sales.sales_returns where id = '$($or.Sr1)';" 'nexora_sales'
    Assert-Equal "Return|$($owner.Split('|')[0])|-$($owner.Split('|')[1])" "$($sr.type)|$($sr.number)|$(Format-OrAmount $sr.total)" 'the return negative'
    Assert-Equal "$($si2.number)" "$($sr.originalDocumentNumber)" 'return names its invoice'

    $lines = (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=line&pageSize=50").Json.data
    $si1Lines = @($lines.lines.items | Where-Object documentId -eq $or.Si1)
    Assert-Equal 2 $si1Lines.Count 'two lines of SI-1'
    $sum = { param($Items, [string] $Field) Format-OrAmount ((@($Items | ForEach-Object { [decimal]$_.$Field }) | Measure-Object -Sum).Sum) }
    Assert-Equal '178315.20|2674.73|2674.73' "$(& $sum $si1Lines 'taxable')|$(& $sum $si1Lines 'cgst')|$(& $sum $si1Lines 'sgst')" 'sum of the lines = header'
    $l1 = @($si1Lines | Sort-Object lineNo)[0]
    Assert-Equal "CHAIN|22K|6.2|13260|3" "$($l1.categoryCode)|$($l1.purityCode)|$(Format-InvNumber $l1.netWeight)|$(Format-InvNumber $l1.ratePerGram)|$(Format-InvNumber $l1.taxRatePercent)" 'line weights, rate and tax rate'
    Assert-True ([bool]$l1.tagNumber -and [bool]$l1.hsnCode) 'tag and HSN on the line'

    $owner = Get-SqlScalar "select (select count(*) from sales.sales_invoices where organization_id = '$($or.Company)' and status = 'Posted') + (select count(*) from sales.sales_returns where organization_id = '$($or.Company)' and status = 'Posted')||'|'||((select coalesce(sum(total), 0) from sales.sales_invoices where organization_id = '$($or.Company)' and status = 'Posted') - (select coalesce(sum(total), 0) from sales.sales_returns where organization_id = '$($or.Company)' and status = 'Posted'))::numeric(19,2)||'|'||((select coalesce(sum(taxable), 0) from sales.sales_invoices where organization_id = '$($or.Company)' and status = 'Posted') - (select coalesce(sum(taxable), 0) from sales.sales_returns where organization_id = '$($or.Company)' and status = 'Posted'))::numeric(19,2);" 'nexora_sales'
    Assert-Equal $owner "$($d.totals.documents)|$(Format-OrAmount $d.totals.total)|$(Format-OrAmount $d.totals.taxable)" 'totals equal to the Sales documents'
    Assert-Equal "$(Format-OrAmount $d.totals.total)" "$(Format-OrAmount $lines.totals.total)" 'line level total = document level total (no round-off)'
    Assert-Equal 1 @((Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&types=Return").Json.data.documents.items).Count 'type filter'
    Assert-Equal 2 @((Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&customerId=$($or.C2)").Json.data.documents.items).Count 'customer filter (invoice and return)'
    Assert-InvError (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=x") 400 'report.level_invalid' 'unknown level'
}

# ---- OR-03: purchase register -----------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-03' 'Purchase register: the bill with Metal, Jewellery and Service lines and the purchase return (negative); supplier bill no.; totals equal to the Purchasing documents; no GSTIN in the answer' {
    $r = Get-OrReport $or.Viewer 'purchase-register' "$(Get-OrRange)&pageSize=50"
    $d = $r.Json.data
    $bill = @($d.documents.items | Where-Object documentId -eq $or.Bill)[0]
    $owner = Get-SqlScalar "select number||'|'||taxable_amount::numeric(19,2)||'|'||tax_amount::numeric(19,2)||'|'||total_amount::numeric(19,2) from purchasing.purchase_bills where id = '$($or.Bill)';" 'nexora_purchasing'
    Assert-Equal "Bill|$owner|SUP-OR-$orTag|False" "$($bill.type)|$($bill.number)|$(Format-OrAmount $bill.taxable)|$(Format-OrAmount $bill.tax)|$(Format-OrAmount $bill.total)|$($bill.supplierBillNo)|$($bill.interState)" 'bill row'
    $ret = @($d.documents.items | Where-Object documentId -eq $or.Pr1)[0]
    $ownerReturn = Get-SqlScalar "select total_amount::numeric(19,2) from purchasing.purchase_returns where id = '$($or.Pr1)';" 'nexora_purchasing'
    Assert-Equal "Return|-$ownerReturn|$($bill.number)" "$($ret.type)|$(Format-OrAmount $ret.total)|$($ret.originalDocumentNumber)" 'purchase return negative, names its bill'
    $lines = (Get-OrReport $or.Viewer 'purchase-register' "$(Get-OrRange)&level=line&pageSize=50").Json.data.lines.items
    Assert-Equal 'Jewellery,Metal,Service' ((@($lines | Where-Object documentId -eq $or.Bill | ForEach-Object { $_.lineKind } | Sort-Object -Unique)) -join ',') 'line kinds of the bill'
    Assert-Equal 1 @((Get-OrReport $or.Viewer 'purchase-register' "$(Get-OrRange)&level=line&kinds=Service").Json.data.lines.items).Count 'kind filter'
    $sums = Get-SqlScalar "select ((select sum(total_amount) from purchasing.purchase_bills where organization_id = '$($or.Company)' and status = 'Posted') - (select coalesce(sum(total_amount), 0) from purchasing.purchase_returns where organization_id = '$($or.Company)' and status = 'Posted'))::numeric(19,2)||'|'||((select sum(tax_amount) from purchasing.purchase_bills where organization_id = '$($or.Company)' and status = 'Posted') - (select coalesce(sum(tax_amount), 0) from purchasing.purchase_returns where organization_id = '$($or.Company)' and status = 'Posted'))::numeric(19,2);" 'nexora_purchasing'
    Assert-Equal $sums "$(Format-OrAmount $d.totals.total)|$(Format-OrAmount $d.totals.tax)" 'totals equal to the Purchasing documents'
    Assert-True ($r.Body -notmatch $orGstinPattern) 'no GSTIN in the answer'
}

# ---- OR-04: GST summary -------------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-04' 'GST summary: output by rate with B2B / B2C and intra / inter split (SI-1 3 % intra B2C), the credit note listed, input from the bill less the return; output tax = sales-register tax, input tax = purchase-register tax; by HSN and by state' {
    $g = (Get-OrReport $or.Viewer 'gst-summary' (Get-OrRange)).Json.data
    $intra = @($g.output | Where-Object { [decimal]$_.ratePercent -eq 3 -and -not $_.b2b -and -not $_.interState })[0]
    Assert-True ([decimal]$intra.cgst -ge 2674.73 -and [decimal]$intra.cgst -eq [decimal]$intra.sgst) "3 % intra-state B2C row with CGST = SGST ($($intra.cgst))"
    $inter = @($g.output | Where-Object { [decimal]$_.ratePercent -eq 3 -and $_.b2b -and $_.interState })[0]
    Assert-True ($null -ne $inter -and [decimal]$inter.igst -ge 0) '3 % inter-state B2B row'
    Assert-Equal 'CreditNotes' "$(@($g.notes)[0].section)" 'credit note listed'
    $sales = (Get-OrReport $or.Viewer 'sales-register' (Get-OrRange)).Json.data.totals
    $purchases = (Get-OrReport $or.Viewer 'purchase-register' (Get-OrRange)).Json.data.totals
    $salesTax = [decimal]$sales.cgst + [decimal]$sales.sgst + [decimal]$sales.utgst + [decimal]$sales.igst + [decimal]$sales.cess
    Assert-Equal (Format-OrAmount $salesTax) (Format-OrAmount $g.outputTotal.tax) 'output tax = sales-register tax'
    Assert-Equal (Format-OrAmount $purchases.tax) (Format-OrAmount $g.inputTotal.tax) 'input tax = purchase-register tax'
    Assert-Equal (Format-OrAmount ([decimal]$g.outputTotal.tax - [decimal]$g.inputTotal.tax)) (Format-OrAmount $g.net.tax) 'net = output - input'
    Assert-True (@($g.input | Where-Object { [decimal]$_.ratePercent -eq 18 }).Count -eq 1) 'job work input at 18 %'
    $hsn = (Get-OrReport $or.Viewer 'gst-summary' "$(Get-OrRange)&groupBy=hsn").Json.data
    Assert-True (@($hsn.output | Where-Object { -not $_.hsnCode }).Count -eq 0) 'every output row has its HSN'
    $state = (Get-OrReport $or.Viewer 'gst-summary' "$(Get-OrRange)&groupBy=state").Json.data
    Assert-Equal '29,32' ((@($state.output | ForEach-Object { $_.stateCode } | Sort-Object -Unique)) -join ',') 'places of supply 29 (Karnataka) and 32 (own state for walk-ins)'
    Assert-True ([bool]@($state.output | Where-Object stateCode -eq '29')[0].stateName) 'state name from the tax regions'
    Assert-InvError (Get-OrReport $or.Viewer 'gst-summary' "$(Get-OrRange)&groupBy=x") 400 'report.group_invalid' 'unknown grouping'
}

# ---- OR-04b: place of supply of a walk-in invoice (R22) --------------------------------------------------------------------------
Invoke-TestCase 'OR-04b' 'Place of supply (R22): with the company GST registration deactivated a walk-in invoice cannot be previewed or posted (422 tax.registration_missing; still Draft, no number, no place of supply, no projection); registration reactivated -> the same draft posts with place of supply 32 (the branch registration state) in Sales and in Reporting, CGST / SGST (intra-state)' {
    $regUrl = "$GatewayUrl/api/v1/accounts/tax/registrations/$($or.Registration)"
    $invoice = [ordered]@{ unitId = $or.B1; customerId = $null; walkInName = "RT walk-in nr $orTag"; walkInMobile = $null; lines = @((New-OrLine $or.Chains[6])); tenders = @() }
    $preview = Invoke-OrSales POST 'invoices/preview' @{ invoice = $invoice; invoiceId = $null }
    Assert-Equal 200 $preview.Code "preview while registered ($($preview.Body))"
    $invoice.tenders = @(New-OrTender 'Cash' ([decimal]$preview.Json.data.total) $or.Cash)
    $draft = Invoke-OrSales POST 'invoices' $invoice
    Assert-Equal 201 $draft.Code "walk-in draft ($($draft.Body))"
    $id = $draft.Json.data.id
    $state = "select status||'|'||coalesce(number, '-')||'|'||coalesce(place_of_supply, '-') from sales.sales_invoices where id = '$id';"
    $deactivated = Invoke-InvAs $or.Admin POST "$regUrl/deactivate" @{ rowVersion = (Invoke-InvAs $or.Admin GET $regUrl).Json.data.rowVersion }
    Assert-Equal 200 $deactivated.Code "registration deactivated ($($deactivated.Body))"
    try {
        Assert-InvError (Invoke-OrSales POST 'invoices/preview' @{ invoice = $invoice; invoiceId = $id }) 422 'tax.registration_missing' 'preview without a registration in force'
        Assert-InvError (Invoke-OrSales POST "invoices/$id/post" @{ rowVersion = $draft.Json.data.rowVersion }) 422 'tax.registration_missing' 'posting without a registration in force'
        Assert-Equal 'Draft|-|-' (Get-SqlScalar $state 'nexora_sales') 'still a draft: no number, no place of supply'
        Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.sales_documents where document_id = '$id';") 'nothing projected'
    }
    finally {
        $reactivated = Invoke-InvAs $or.Admin POST "$regUrl/reactivate" @{ rowVersion = (Invoke-InvAs $or.Admin GET $regUrl).Json.data.rowVersion }
        Assert-Equal 200 $reactivated.Code "registration reactivated ($($reactivated.Body))"
    }
    $current = Invoke-OrSales GET "invoices/$id"
    $posted = Invoke-OrSales POST "invoices/$id/post" @{ rowVersion = $current.Json.data.rowVersion }
    Assert-Equal 200 $posted.Code "posted after the reactivation ($($posted.Body))"
    Assert-Equal "Posted|$($posted.Json.data.number)|32" (Get-SqlScalar $state 'nexora_sales') 'place of supply = the branch registration state'
    Assert-Equal 'False|0.00' "$($posted.Json.data.interState)|$(Format-OrAmount $posted.Json.data.igst)" 'intra-state: CGST / SGST, no IGST'
    Assert-True ([decimal]$posted.Json.data.cgst -gt 0 -and [decimal]$posted.Json.data.cgst -eq [decimal]$posted.Json.data.sgst) 'CGST = SGST > 0'
    Wait-Until { (Get-OrScalar "select coalesce(state_code, '-')||'|'||inter_state from reporting.sales_documents where document_id = '$id';") -eq '32|false' } 60 'projected with state 32, intra-state'
}

# ---- OR-05: order book -------------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-05' 'Order book: SO-A rate fixed with the locked 22K rate and weight and the advance held; SO-B unfixed with the karigar and its job order; as of 5 days later SO-B is overdue by 3 days; overdueOnly; equal to the Sales orders' {
    $book = (Get-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)").Json.data
    $a = @($book.orders.items | Where-Object orderId -eq $or.SoA)[0]
    $lock = @($a.rateLocks)[0]
    # The locked weight is the estimate plus the configured tolerance (Sales PriceEngine.Covered): compared with the Sales row, not a constant.
    $lockedWeight = Get-SqlScalar "select trim_scale(locked_net_weight)::text from sales.sales_order_rate_locks where order_id = '$($or.SoA)';" 'nexora_sales'
    Assert-Equal 'Fixed|22K|13260|' "$($a.rateOption)|$($lock.purityCode)|$(Format-InvNumber $lock.ratePerGram)|" 'SO-A rate option, purity and locked rate'
    Assert-True ([decimal]$lockedWeight -gt 10) "SO-A locked weight $lockedWeight covers the 10 g estimate plus tolerance"
    Assert-Equal "$(Format-InvNumber $lockedWeight)|10000.00|False" "$(Format-InvNumber $lock.lockedNetWeight)|$(Format-OrAmount $a.advanceHeld)|$($a.overdue)" 'SO-A locked rate, weight and advance'
    $b = @($book.orders.items | Where-Object orderId -eq $or.SoB)[0]
    $job = Get-SqlScalar "select job_order_number from sales.sales_orders where id = '$($or.SoB)';" 'nexora_sales'
    Assert-Equal "Unfixed|$($or.K1)|$job|0|2" "$($b.rateOption)|$($b.karigarId)|$($b.jobOrderNumber)|$(@($b.rateLocks).Count)|$($b.daysToPromise)" 'SO-B karigar, job order, no lock'
    $later = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(5).ToString('yyyy-MM-dd')
    $late = (Get-OrReport $or.Viewer 'order-book' "asOf=$later").Json.data
    $lb = @($late.orders.items | Where-Object orderId -eq $or.SoB)[0]
    Assert-Equal 'True|3|-3' "$($lb.overdue)|$($lb.daysOverdue)|$($lb.daysToPromise)" 'SO-B overdue by 3 days'
    $only = (Get-OrReport $or.Viewer 'order-book' "asOf=$later&overdueOnly=true").Json.data
    Assert-Equal "$($or.SoB)" ((@($only.orders.items | ForEach-Object { $_.orderId })) -join ',') 'overdueOnly lists SO-B only'
    Assert-Equal '1' "$($only.totals.overdue)" 'one overdue order in the totals'
    $owner = Get-SqlScalar "select count(*)||'|'||coalesce(sum(advance_held), 0)::numeric(19,2) from sales.sales_orders where organization_id = '$($or.Company)' and status in ('Confirmed','InProduction','Ready','PartlyInvoiced','CancelPending');" 'nexora_sales'
    Assert-Equal $owner "$($book.totals.orders)|$(Format-OrAmount $book.totals.advanceHeld)" 'equal to the open Sales orders'
    Assert-Equal 1 @((Get-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)&karigarId=$($or.K1)").Json.data.orders.items).Count 'karigar filter'
    Assert-InvError (Get-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)&statuses=Nope") 400 'report.statuses_invalid' 'unknown status'
}

# ---- OR-06: order changes follow the snapshot version ----------------------------------------------------------------------
Invoke-TestCase 'OR-06' 'Order changes follow: reschedule, Mark ready, partly invoiced, invoiced (leaves the open book), cancel requested and approved; the projection version equals the Sales snapshot_version at every step' {
    $c = Get-OrOrder $or.SoC
    $promised = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(25).ToString('yyyy-MM-dd')
    $s = Invoke-OrSales PUT "orders/$($or.SoC)/schedule" @{ promisedDate = $promised; note = 'RT OR reschedule'; rowVersion = $c.rowVersion }
    Assert-Equal 200 $s.Code "rescheduled ($($s.Body))"
    Wait-OrOrderProjected $or.SoC 'reschedule' | Out-Null
    Assert-Equal $promised "$((Get-OrBookRow $or.SoC).promisedDate)".Substring(0, 10) 'new promised date in the book'
    $r = Invoke-OrSales POST "orders/$($or.SoC)/ready" @{ rowVersion = (Get-OrOrder $or.SoC).rowVersion }
    Assert-Equal '200|Ready' "$($r.Code)|$($r.Json.data.status)" "Mark ready ($($r.Body))"
    Assert-Equal 'Ready' (Wait-OrOrderProjected $or.SoC 'ready').Split('|')[0] 'Ready projected'
    Assert-True ([bool](Get-OrBookRow $or.SoC).readyAt) 'ready time in the book'

    $ol = @((Get-OrOrder $or.SoC).lines | Sort-Object lineNo)
    New-OrInvoice @{ customerId = $or.C1; orderId = $or.SoC } @((New-OrLine $or.Chains[3] @{ orderLineId = $ol[0].id })) { param($t) (New-OrTender 'Cash' $t $or.Cash) } | Out-Null
    Assert-Equal 'PartlyInvoiced' (Wait-OrOrderProjected $or.SoC 'partly invoiced').Split('|')[0] 'PartlyInvoiced projected'
    New-OrInvoice @{ customerId = $or.C1; orderId = $or.SoC } @((New-OrLine $or.Chains[4] @{ orderLineId = $ol[1].id })) { param($t) (New-OrTender 'Cash' $t $or.Cash) } | Out-Null
    Assert-Equal 'Invoiced' (Wait-OrOrderProjected $or.SoC 'invoiced').Split('|')[0] 'Invoiced projected'
    $open = (Get-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)").Json.data
    Assert-Equal 0 @($open.orders.items | Where-Object orderId -eq $or.SoC).Count 'an invoiced order leaves the open book'
    Assert-Equal 'Invoiced' "$((Get-OrBookRow $or.SoC).status)" 'listed with the Invoiced status'
    Assert-Equal 2 @((Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&pageSize=50").Json.data.documents.items | Where-Object { $_.orderNumber -eq $c.number }).Count 'both order invoices in the sales register with the order number'

    # Cancellation through Workflow: CancelPending in the book, then Cancelled after the approval.
    $approver = New-InvUser "$($orTag)p" $or.Company 'approver' @('sales.order.view', 'workflow.approval.view', 'workflow.approval.decide')
    $rule = Invoke-InvAs $or.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'sales.order.cancel'; name = "RT OR cancellations $orTag"; organizationUnitId = $null; amountFrom = 1; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    try {
        $d = New-OrOrder @((New-OrOrderLine @{ categoryId = $or.NECKLACE; estNetWeight = 4 })) 15 @{} @{ amount = 5000; mode = 'Cash'; bankAccountId = $or.Cash; reference = $null }
        $or.SoD = $d.id
        Wait-Until { "$(@((Get-OrOrder $or.SoD).advances)[0].accountingStatus)" -eq 'Posted' } 90 'SO-D advance posted'
        $body = [ordered]@{ reason = 'RT OR customer cancelled'; rowVersion = (Get-OrOrder $or.SoD).rowVersion; refundAmount = 5000; forfeitAmount = 0; refundMode = 'Cash'; refundBankAccountId = $or.Cash }
        $x = Invoke-OrSales POST "orders/$($or.SoD)/cancel" $body
        Assert-Equal '200|CancelPending' "$($x.Code)|$($x.Json.data.status)" "cancellation waits for approval ($($x.Body))"
        Assert-Equal 'CancelPending' (Wait-OrOrderProjected $or.SoD 'cancel requested').Split('|')[0] 'CancelPending projected'
        Assert-Equal 1 @((Get-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)").Json.data.orders.items | Where-Object orderId -eq $or.SoD).Count 'CancelPending stays in the open book'
        Assert-Equal 200 (Invoke-OrDecision $approver $or.SoD 'approve').Code 'approved'
        Wait-Until { (Get-SqlScalar "select status from sales.sales_orders where id = '$($or.SoD)';" 'nexora_sales') -eq 'Cancelled' } 90 'SO-D cancelled'
        Assert-Equal 'Cancelled' (Wait-OrOrderProjected $or.SoD 'cancelled').Split('|')[0] 'Cancelled projected'
        Assert-Equal '0.00' (Format-OrAmount (Get-OrBookRow $or.SoD).advanceHeld) 'no advance held after the cancellation'
    }
    finally {
        $current = Invoke-InvAs $or.Admin GET "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)"
        Invoke-InvAs $or.Admin POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $current.Json.data.rowVersion } | Out-Null
    }
}

# ---- OR-07: idempotency and order ----------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-07' 'Idempotency and order: a recorded document snapshot re-delivered with a new event id changes nothing; an older order snapshot delivered after a newer one is ignored' {
    $docExchange = 'Nexora.Contracts.IntegrationEvents.Sales.SalesDocumentRecordedV1'
    $orderExchange = 'Nexora.Contracts.IntegrationEvents.Sales.SalesOrderSnapshotV1'
    $docCapture = "rt-capture-or-doc-$orTag"
    $orderCapture = "rt-capture-or-order-$orTag"
    foreach ($e in $docExchange, $orderExchange) { Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $e)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null }
    New-CaptureQueue $docCapture $docExchange
    New-CaptureQueue $orderCapture $orderExchange
    try {
        $e = New-OrOrder @((New-OrOrderLine @{ categoryId = $or.NECKLACE; estNetWeight = 3 })) 40 @{ rateOption = 'Unfixed' }
        $or.SoE = $e.id
        $v1 = Wait-OrOrderProjected $or.SoE 'SO-E confirmed'
        $inv = New-OrInvoice @{ walkInName = "RT walk-in 7 $orTag" } @((New-OrLine $or.Chains[5])) { param($t) (New-OrTender 'Cash' $t $or.Cash) }
        Wait-Until { (Get-OrScalar "select count(*) from reporting.sales_documents where document_id = '$($inv.id)';") -eq '1' } 60 'invoice projected'
        Wait-Until { $script:OrDoc = @(Get-CapturedMessages $docCapture | Where-Object { $_.Text -like "*$($inv.id)*" }); $script:OrDoc.Count -ge 1 } 30 'captured the document event'
        Wait-Until { $script:OrOrder = @(Get-CapturedMessages $orderCapture | Where-Object { $_.Text -like "*$($or.SoE)*" }); $script:OrOrder.Count -ge 1 } 30 'captured the order snapshot'
        $digest = "select count(*)||'|'||md5(string_agg(row_to_json(d)::text, ',' order by d.document_id)) from (select document_id, total, taxable, document_number, tender_summary from reporting.sales_documents where organization_id = '$($or.Company)') d;"
        $lineDigest = "select count(*)||'|'||coalesce(sum(line_value), 0) from reporting.sales_document_lines l join reporting.sales_documents d on d.document_id = l.document_id where d.organization_id = '$($or.Company)';"
        $before = "$(Get-OrScalar $digest)|$(Get-OrScalar $lineDigest)"

        $payload = $script:OrDoc[0].Text | ConvertFrom-Json
        $payload.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $script:OrDoc[0] ([guid]::NewGuid().ToString()) ($payload | ConvertTo-Json -Compress -Depth 10) "nexora-reporting.$docExchange"
        Wait-Until { (Get-OrScalar "select count(*) from reporting.processed_integration_events where event_id = '$($payload.eventId)';") -eq '1' } 30 'redelivered document event processed'
        Assert-Equal $before "$(Get-OrScalar $digest)|$(Get-OrScalar $lineDigest)" 'document snapshot redelivered: nothing changed'

        # A newer order snapshot (reschedule), then the older captured one under a new event id: the projection keeps the newer.
        $s = Invoke-OrSales PUT "orders/$($or.SoE)/schedule" @{ promisedDate = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(45).ToString('yyyy-MM-dd'); note = 'RT OR newer'; rowVersion = (Get-OrOrder $or.SoE).rowVersion }
        Assert-Equal 200 $s.Code "rescheduled ($($s.Body))"
        $v2 = Wait-OrOrderProjected $or.SoE 'newer snapshot'
        Assert-True ([long]$v2.Split('|')[1] -gt [long]$v1.Split('|')[1]) "version increased ($v1 -> $v2)"
        $old = $script:OrOrder[0].Text | ConvertFrom-Json
        $old.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $script:OrOrder[0] ([guid]::NewGuid().ToString()) ($old | ConvertTo-Json -Compress -Depth 10) "nexora-reporting.$orderExchange"
        Wait-Until { (Get-OrScalar "select count(*) from reporting.processed_integration_events where event_id = '$($old.eventId)';") -eq '1' } 30 'older snapshot processed'
        Assert-Equal $v2 (Get-OrScalar "select status||'|'||snapshot_version from reporting.sales_orders where order_id = '$($or.SoE)';") 'older snapshot ignored'
        Assert-Equal ([DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(45).ToString('yyyy-MM-dd')) (Get-OrScalar "select promised_date::text from reporting.sales_orders where order_id = '$($or.SoE)';") 'the newer promised date kept'
    }
    finally {
        Remove-CaptureQueue $docCapture
        Remove-CaptureQueue $orderCapture
    }
}

# ---- OR-08 (part a): permissions, scope, export-log, sensitive data ----------------------------------------------------------
Invoke-TestCase 'OR-08' 'Permissions and scope (part a): each report 403 without its view key; export-log 403 without .export / .print and audited when allowed; a B1 user sees B1 only and a foreign unitIds is 403 data_scope.denied; no GSTIN, PAN or mobile in any projection table or answer' {
    $outsider = New-InvUser "$($orTag)o" $or.Company 'outsider' @('reports.registers.view')
    foreach ($report in 'sales-register', 'purchase-register', 'gst-summary', 'order-book') {
        Assert-Equal 403 (Get-OrReport $outsider $report (Get-OrRange)).Code "$report without its view key"
    }
    $salesOnly = New-InvUser "$($orTag)s" $or.Company 'salesonly' @('reports.sales.view', 'reports.sales.export')
    Assert-Equal 403 (Get-OrReport $salesOnly 'purchase-register' (Get-OrRange)).Code 'sales keys do not open the purchase register'
    Assert-Equal 403 (Get-OrReport $salesOnly 'gst-summary' (Get-OrRange)).Code 'sales keys do not open the GST summary'
    $log = { param($User, [string] $Report, [string] $Format) Invoke-InvAs $User POST "$orApi/$Report/export-log" @{ format = $Format; parameters = @{ from = $or.Today; to = $or.Today }; rowCount = 3; unitIds = @() } }
    Assert-Equal 200 (& $log $salesOnly 'sales-register' 'csv').Code 'sales register csv with reports.sales.export'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where user_id = '$($salesOnly.Id)' and action = 'reports.exported' and entity_id = 'sales-register';" 'nexora_audit') -eq '1' } 30 'export audited'
    Assert-Equal 200 (& $log $salesOnly 'order-book' 'csv').Code 'order book csv (sales family)'
    Assert-Equal 403 (& $log $salesOnly 'sales-register' 'pdf').Code 'pdf without reports.sales.print'
    Assert-Equal 403 (& $log $salesOnly 'purchase-register' 'csv').Code 'purchase register csv without reports.purchases.export'
    Assert-Equal 403 (& $log $or.Viewer 'gst-summary' 'csv').Code 'view-only user cannot export'

    $branch = New-InvUser "$($orTag)b" $or.Company 'branch1' @('reports.sales.view', 'reports.purchases.view', 'reports.gst.view')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branch.Id)/data-scopes?organizationId=$($or.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $or.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B1 user ($($scope.Body))"
    $b = Wait-OrReport $branch 'sales-register' "$(Get-OrRange)&pageSize=50" { param($d) $d.meta.branchFiltered } 'branch-filtered register' 30
    Assert-Equal 0 @($b.documents.items | Where-Object unitId -eq $or.B2).Count 'no B2 document for the B1 user'
    Assert-True (@($b.documents.items).Count -ge 1) 'B1 documents listed'
    Assert-InvError (Get-OrReport $branch 'sales-register' "$(Get-OrRange)&unitIds=$($or.B2)") 403 'data_scope.denied' 'foreign unit'
    Assert-InvError (Get-OrReport $branch 'order-book' "asOf=$($or.Today)&unitIds=$($or.B2)") 403 'data_scope.denied' 'foreign unit in the order book'
    Assert-Equal 1 @((Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&unitIds=$($or.B2)").Json.data.documents.items).Count 'company user filters B2'

    $patterns = @($orGstinPattern, $orMobile)
    foreach ($table in 'sales_documents', 'sales_document_lines', 'sales_document_tenders', 'purchase_documents', 'purchase_document_lines', 'sales_orders', 'sales_order_lines', 'sales_order_rate_locks', 'tax_regions') {
        foreach ($p in $patterns) {
            Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.$table t where row_to_json(t)::text ~ '$p';") "no GSTIN / mobile in reporting.$table"
        }
    }
    foreach ($report in @(@('sales-register', "$(Get-OrRange)&level=line&pageSize=100"), @('sales-register', "$(Get-OrRange)&pageSize=100"), @('purchase-register', "$(Get-OrRange)&level=line&pageSize=100"),
            @('gst-summary', "$(Get-OrRange)&groupBy=state"), @('order-book', "asOf=$($or.Today)"))) {
        $body = (Get-OrReport $or.Admin $report[0] $report[1]).Body
        Assert-True ($body -notmatch $orGstinPattern -and $body -notlike "*$orMobile*") "no GSTIN or mobile in $($report[0])"
    }
}

# ---- OR-09 (part a): reconciliation, repair and the operational rebuild -------------------------------------------------------
Invoke-TestCase 'OR-09' 'Reconciliation and repair (part a): a changed projected total -> OperationalDocument drift -> the re-read repairs it and the next run is Matched; a fabricated projection row is reported until an operational rebuild removes it; the rebuild is audited, reports answer during it, a second request is 409' {
    $first = Invoke-OrReconcile
    Assert-Equal 'Matched' "$($first.run.status)" "first reconciliation Matched ($(@($first.differences.items | ForEach-Object { "$($_.kind):$($_.detail)" }) -join '; '))"
    Invoke-Sql "update reporting.sales_documents set total = total + 1 where document_id = '$($or.Si1)';" -Database $orDb | Out-Null
    $drift = Invoke-OrReconcile
    Assert-Equal 'Drift' "$($drift.run.status)" 'changed total detected'
    Assert-Equal 'OperationalDocument' ((@($drift.differences.items | ForEach-Object { $_.kind } | Sort-Object -Unique)) -join ',') 'OperationalDocument difference'
    Wait-Until { (Get-OrScalar "select total::numeric(19,2) from reporting.sales_documents where document_id = '$($or.Si1)';") -eq '183664.66' } 90 're-read repaired the total'
    Wait-Until { [string]::IsNullOrEmpty((Get-OrScalar "select coalesce(operational_resync_requested, '') from reporting.reporting_companies where organization_id = '$($or.Company)';")) } 60 'resync request cleared'
    Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'next run Matched'

    $fake = [guid]::NewGuid().ToString()
    Invoke-Sql "insert into reporting.sales_documents select (jsonb_populate_record(null::reporting.sales_documents, to_jsonb(d) || jsonb_build_object('document_id', '$fake', 'document_number', 'RT-FAKE-$orTag', 'party_name', 'RT fabricated', 'taxable', 10, 'cgst', 0, 'sgst', 0, 'total', 10))).* from reporting.sales_documents d where d.document_id = '$($or.Si1)';" -Database $orDb | Out-Null
    Assert-Equal '1' (Get-OrScalar "select count(*) from reporting.sales_documents where document_id = '$fake';") 'fabricated row inserted'
    Assert-Equal 'Drift' "$((Invoke-OrReconcile).run.status)" 'fabricated row reported'
    Start-Sleep -Seconds 5
    Assert-Equal '1' (Get-OrScalar "select count(*) from reporting.sales_documents where document_id = '$fake';") 'a re-read does not remove a row the owner does not know'

    $paused = $reportingSettings.Clone()
    $paused['Reporting__Testing__OperationalLoadPauseSeconds'] = '10'
    try {
        Restart-OrReporting $paused 'reporting-or09'
        Assert-Equal 400 (Invoke-InvAs $or.Admin POST "$orApi/projections/operational-rebuild" @{ reason = 'short' }).Code 'reason of 10..500 characters'
        $r = Invoke-InvAs $or.Admin POST "$orApi/projections/operational-rebuild" @{ reason = 'RT OR fabricated row removed by a rebuild' }
        Assert-Equal 202 $r.Code "operational rebuild requested ($($r.Body))"
        Assert-Equal 409 (Invoke-InvAs $or.Admin POST "$orApi/projections/operational-rebuild" @{ reason = 'RT OR second rebuild request' }).Code 'second request while running'
        Wait-Until { (Get-OrScalar "select count(*) from reporting.rebuild_runs where organization_id = '$($or.Company)' and kind = 'OperationalRebuild' and status = 'Running';") -eq '1' } 30 'rebuild running'
        $during = Get-OrReport $or.Viewer 'sales-register' (Get-OrRange)
        Assert-Equal '200|Rebuilding' "$($during.Code)|$($during.Json.data.meta.operationalStatus)" 'reports answer during the rebuild'
        Wait-Until { (Get-OrScalar "select status from reporting.rebuild_runs where organization_id = '$($or.Company)' and kind = 'OperationalRebuild' order by requested_at desc limit 1;") -eq 'Completed' } 120 'rebuild completed'
    }
    finally {
        Restart-OrReporting $reportingSettings
    }
    Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.sales_documents where document_id = '$fake';") 'the rebuild removed the fabricated row'
    Assert-Equal 'Live' (Get-OrOperationalStatus) 'company Live after the rebuild'
    $run = Get-OrScalar "select id from reporting.rebuild_runs where organization_id = '$($or.Company)' and kind = 'OperationalRebuild' order by requested_at desc limit 1;"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'reports.projection.operational-rebuilt' and entity_id = '$run';" 'nexora_audit') -eq '1' } 30 'rebuild audited'
    Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'Matched after the rebuild'
}

# ==== C12b (OperationalReports.md s2.5..s2.8, s3, s5; Phase4_C12_Task_Plan.md S7) ==========================================================
# Stock, karigar metal and board-rate projections of company M: OR-11 runs the stock documents (tagging, transfer, adjustment, melt next to
# the receipts, sales, return, bill and purchase return of OR-01), OR-13 the karigar documents, OR-14 the rate entries.

function Get-OrInvRows([string] $Sql) { @(Invoke-Sql $Sql -Scalar -Database $InvDb | Where-Object { $_ }) }

function Format-OrWeight($Value) { ([decimal]$Value).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture) }

function Invoke-OrStock([string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $or.Ops $Method "$InvApi/stock/$Path" $Body }

function New-OrStockLine([hashtable] $Values) {
    $line = [ordered]@{ kind = $null; direction = 'Out'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $null; designId = $null; purityId = $null; description = $null
        stoneDetails = $null; purityPercent = $null; grossWeight = $null; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null; costStone = $null
        costHallmark = $null; costValue = $null; locationId = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

# Creates a stock document of branch B1 and runs its action (post / dispatch / submit); waits until it is Posted; returns the document.
function Invoke-OrStockDocument([string] $Route, [object[]] $Lines, [string] $Action, [hashtable] $Extra = @{}) {
    $doc = [ordered]@{ unitId = $or.B1; documentDate = $null; reason = "RT OR $Route"; note = $null; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $doc[$k] = $Extra[$k] }
    $created = Invoke-OrStock POST $Route $doc
    Assert-Equal 201 $created.Code "$Route draft ($($created.Body))"
    $done = Invoke-OrStock POST "$Route/$($created.Json.data.id)/$Action" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $done.Code "$Route $Action ($($done.Body))"
    Wait-Until { (Get-InvScalar "select status from inventory.stock_documents where id = '$($created.Json.data.id)';") -eq 'Posted' } 90 "$Route posted"
    (Invoke-OrStock GET "$Route/$($created.Json.data.id)").Json.data
}

# Waits until Reporting holds every movement Inventory recorded for the company (count and fine weight).
function Wait-OrMovementsProjected([string] $What) {
    $owner = Get-InvScalar "select count(*)||'|'||coalesce(sum(fine_weight), 0)::numeric(19,3) from inventory.stock_movements where organization_id = '$($or.Company)';"
    Wait-Until { (Get-OrScalar "select count(*)||'|'||coalesce(sum(fine_weight), 0)::numeric(19,3) from reporting.stock_movements where organization_id = '$($or.Company)';") -eq $owner } 90 "movements projected ($What, $owner)"
}

# "type:gross:fine" per movement of an Inventory history, oldest first, and the same from the ledger rows (legs of one movement summed by movement id).
function Format-OrHistory($History) { (@($History | Sort-Object occurredAt, lineNo | ForEach-Object { "$($_.movementType):$(Format-OrWeight $_.grossWeight):$(Format-OrWeight $_.fineWeight)" })) -join ',' }

function Format-OrLedgerMovements($Rows) {
    (@($Rows | Group-Object movementId | ForEach-Object { $_.Group[0] } | Sort-Object occurredAt, lineNo | ForEach-Object { "$($_.movementType):$(Format-OrWeight ([math]::Abs([decimal]$_.grossWeight))):$(Format-OrWeight ([math]::Abs([decimal]$_.fineWeight)))" })) -join ','
}

function Get-OrLedger($User, [string] $Query) {
    $r = Get-OrReport $User 'stock-ledger' "from=$($or.Today)&to=$($or.Today)&pageSize=100&$Query"
    Assert-Equal 200 $r.Code "stock ledger $Query ($($r.Body))"
    $r.Json.data
}

function Get-OrPurchasingBalance([string] $Unit) {
    Get-SqlScalar "select coalesce(max(fine_balance), 0)::numeric(14,3)||'|'||coalesce(max(owed_fine), 0)::numeric(14,3)||'|'||coalesce(max(owed_value), 0)::numeric(19,2) from purchasing.karigar_metal_balances where organization_id = '$($or.Company)' and unit_id = '$Unit' and party_id = '$($or.K1)' and metal_id = '$($or.XAU)';" 'nexora_purchasing'
}

# Saves and posts a Purchasing job-work document (metal-issues, job-receipts, metal-settlements); waits until its stock is recorded.
function Invoke-OrKarigarDocument([string] $Route, $Document, [string] $Table) {
    $created = Invoke-InvAs $or.Ops POST "$GatewayUrl/api/v1/purchasing/$Route" $Document
    Assert-Equal 201 $created.Code "$Route draft ($($created.Body))"
    $post = Invoke-InvAs $or.Ops POST "$GatewayUrl/api/v1/purchasing/$Route/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "$Route posted ($($post.Body))"
    Wait-Until { (Get-SqlScalar "select status||'|'||stock_status from purchasing.$Table where id = '$($created.Json.data.id)';" 'nexora_purchasing') -in 'Posted|Issued', 'Posted|Received', 'Posted|Recorded' } 120 "$Route stock recorded"
    $created.Json.data.id
}

function New-OrMetalDocument([string] $Kind, [string] $Unit, [object[]] $Lines, $JobOrder = $null) {
    [ordered]@{ kind = $Kind; unitId = $Unit; partyId = $or.K1; documentDate = $or.Today; jobOrderId = $JobOrder; note = "RT OR $Kind"; lines = @($Lines) }
}

# A bullion lot of the branch's showroom (24K, cost at 14,462 / g); returns the lot id.
function New-OrBullionLot([string] $Branch, [decimal] $Gross) {
    $doc = [ordered]@{ unitId = $or[$Branch]; documentDate = $null; reason = $null; note = "RT OR bullion $Branch"; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null
        lines = @((New-OrStockLine @{ kind = 'Lot'; direction = 'In'; categoryId = $or.BULLION; grossWeight = $Gross; costValue = $Gross * 14462; locationId = (Get-OrLocation $Branch) })) }
    $created = Invoke-InvAs $or.Ops POST "$InvApi/stock/receipts" $doc
    Assert-Equal 201 $created.Code "bullion receipt $Branch ($($created.Body))"
    Assert-Equal 200 (Invoke-InvAs $or.Ops POST "$InvApi/stock/receipts/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }).Code "bullion receipt $Branch posted"
    Get-InvScalar "select id from inventory.stock_lots where source_document_id = '$($created.Json.data.id)';"
}

function Get-OrDashboard($User, [string] $Query = '') {
    $r = Invoke-InvAs $User GET "$orApi/dashboard?from=$($or.Today)&to=$($or.Today)$Query"
    Assert-Equal 200 $r.Code "dashboard ($($r.Body))"
    $r.Json.data
}

# ---- OR-00b: schema and catalogues (part b) -----------------------------------------------------------------------------------
Invoke-TestCase 'OR-00b' 'Schema and catalogues (part b): stock, karigar, rate and Inventory reference tables, the widened difference kinds; reports.stock.view / export / print, inventory.reporting.feed (nexora-inventory) and the nexora-reporting client key; menu items 140..170; the Inventory and karigar ReportingFeed kinds answer only the Reporting service token' {
    $tables = 'board_rates,inventory_categories,inventory_locations,inventory_metals,inventory_purities,karigar_metal_entries,stock_movements'
    Assert-Equal $tables ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'reporting' and table_name in ('board_rates','inventory_categories','inventory_locations','inventory_metals','inventory_purities','karigar_metal_entries','stock_movements') order by table_name;" -Scalar -Database $orDb) -join ',') 'C12b projection tables (DB design s26.6..s26.9)'
    Assert-Equal '1' (Get-OrScalar "select count(*) from pg_constraint where conname = 'ck_reconciliation_differences_kind' and pg_get_constraintdef(oid) like '%OperationalStock%' and pg_get_constraintdef(oid) like '%KarigarMetal%' and pg_get_constraintdef(oid) like '%BoardRate%';") 'C12b difference kinds'
    Assert-Equal '1' (Get-OrScalar "select count(*) from pg_constraint where conname = 'ck_stock_movements_valuation';") 'valuation method check'
    Assert-Equal '0' (Get-OrScalar "select count(*) from information_schema.columns where table_schema = 'reporting' and table_name = 'karigar_metal_entries' and column_name = 'owed_fine_change';") 'owed fine derived per branch, not stored'
    foreach ($key in 'reports.stock.view', 'reports.stock.export', 'reports.stock.print') {
        Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where key = '$key' and owner_service = 'nexora-reporting' and active;" 'nexora_useradmin') -eq '1' } 60 "$key registered by nexora-reporting"
    }
    Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where key = 'inventory.reporting.feed' and owner_service = 'nexora-inventory' and active;" 'nexora_useradmin') -eq '1' } 60 'inventory.reporting.feed registered by nexora-inventory'
    $identity = Get-Content (Join-Path $NexoraApiRoot 'src\Services\Identity\Nexora.Identity.Api\appsettings.json') -Raw | ConvertFrom-Json
    Assert-True (@($identity.ServiceTokens.Clients.'nexora-reporting'.Permissions) -contains 'inventory.reporting.feed') 'the nexora-reporting client holds inventory.reporting.feed'
    $menu = (Invoke-Sql "select m.code||'|'||m.route||'|'||m.permission_key||'|'||m.sort_order||'|'||p.code from useradmin.menu_items m join useradmin.menu_items p on p.id = m.parent_id where m.code in ('reports.stock-summary','reports.stock-ledger','reports.karigar-metal','reports.board-rate-history') and m.active order by m.sort_order;" -Scalar -Database 'nexora_useradmin') -join ','
    Assert-Equal 'reports.stock-summary|/reports/stock-summary|reports.stock.view|140|reports,reports.stock-ledger|/reports/stock-ledger|reports.stock.view|150|reports,reports.karigar-metal|/reports/karigar-metal|reports.purchases.view|160|reports,reports.board-rate-history|/reports/board-rate-history|reports.stock.view|170|reports' $menu 'Reports menu items 140..170'

    $c = New-InvCompany "RT-OR0B-$orTag" "RT op reports zero b $orTag"
    $admin = New-InvUser "$($orTag)y" $c.Company 'admin' @('accounts.coa.view')
    $service = Get-OrServiceToken
    foreach ($feed in @(@('http://localhost:7222', 'StockMovements'), @('http://localhost:7222', 'BoardRates'), @('http://localhost:7222', 'Metals'), @('http://localhost:7222', 'Purities'),
            @('http://localhost:7222', 'Categories'), @('http://localhost:7222', 'Locations'), @('http://localhost:7232', 'KarigarEntries'))) {
        $u = Invoke-InvProbe 'opfeed' $admin.Token @($c.Company, $feed[0], $feed[1], '50')
        Assert-Equal 'PermissionDenied|PermissionDenied|PermissionDenied' "$($u['records'])|$($u['totals'])|$($u['ids'])" "$($feed[1]) refuses a user token"
        $s = Invoke-InvProbe 'opfeed' $service @($c.Company, $feed[0], $feed[1], '50')
        Assert-True ("$($s['records'])" -like 'OK:*|True|True') "$($feed[1]) answers the Reporting token, ordered records of the company ($($s['records']))"
        Assert-Equal 'OK:0|InvalidArgument|Unauthenticated' "$($s['other-org'])|$($s['unknown-kind'])|$($s['anonymous'])" "$($feed[1]) other organisation, unknown kind, anonymous"
        Assert-True ("$($s['totals'])" -like 'OK:*') "$($feed[1]) totals ($($s['totals']))"
        if ($feed[1] -in 'StockMovements', 'BoardRates', 'KarigarEntries') { Assert-True ("$($s['records'])" -like 'OK:0|*') "$($feed[1]) empty for a new company" }
    }
}

# ---- OR-11: stock ledger ----------------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-11' 'Stock ledger: receipt, tagging, transfer, sale, sales return, adjustment, melt - the rows, running and closing weights / values equal the Inventory piece and lot histories; filters by location, category, purity, tag and lot; opening of the next day = closing' {
    $ops = @('inventory.stock.view', 'inventory.cost.view', 'inventory.receipt.create', 'inventory.tag.create', 'inventory.transfer.create', 'inventory.transfer.receive', 'inventory.adjustment.create',
        'inventory.adjustment.post', 'inventory.melt.create', 'inventory.melt.post', 'inventory.master.view', 'inventory.master.configure', 'inventory.rate.view', 'inventory.rate.configure',
        'purchasing.jobwork.view', 'purchasing.jobwork.create', 'purchasing.jobwork.issue', 'purchasing.jobwork.receive', 'purchasing.metal.view', 'purchasing.metal.settle',
        'reports.stock.view', 'reports.stock.export', 'reports.stock.print', 'reports.purchases.view', 'reports.sales.view', 'reports.dashboard.view', 'workflow.rule.view', 'workflow.rule.configure',
        'config.setting.view', 'config.setting.configure')
    $or.Ops = New-InvUser "$($orTag)k" $or.Company 'operations' $ops
    $or.OLDGOLD = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($or.Company)' and code = 'OLDGOLD';"
    Assert-True ([bool]$or.OLDGOLD) 'OLDGOLD category of the template'
    $warehouse = Get-InvScalar "select warehouse_id from inventory.locations where id = '$(Get-OrLocation 'B1')';"
    $safe = Invoke-InvAs $or.Ops POST "$InvApi/locations" @{ warehouseId = $warehouse; code = 'SF1'; name = "RT op safe B1"; type = 'Safe'; partyId = $null }
    Assert-Equal 201 $safe.Code "safe B1 ($($safe.Body))"
    $or.SafeB1 = $safe.Json.data.id

    # Tagging a 10 g piece from the bill's necklace lot, moved to the safe; 1 g of the bullion pool adjusted out; chain 8 melted into old gold.
    $or.NecklaceLot = Get-InvScalar "select id from inventory.stock_lots where organization_id = '$($or.Company)' and category_id = '$($or.NECKLACE)' and open_gross_weight > 0 order by created_at limit 1;"
    $or.BullionLot = Get-InvScalar "select id from inventory.stock_lots where organization_id = '$($or.Company)' and category_id = '$($or.BULLION)' and open_gross_weight > 0 order by created_at limit 1;"
    $tagging = Invoke-OrStockDocument 'taggings' @((New-OrStockLine @{ direction = 'In'; kind = 'Piece'; description = 'RT OR tagged necklace'; grossWeight = 10; stoneWeight = 0; locationId = (Get-OrLocation 'B1') })) 'post' @{ sourceLotId = $or.NecklaceLot }
    $or.TaggedPiece = @($tagging.lines)[0].pieceId
    $or.TaggedTag = Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($or.TaggedPiece)';"
    Invoke-OrStockDocument 'transfers' @((New-OrStockLine @{ pieceId = $or.TaggedPiece })) 'dispatch' @{ targetLocationId = $or.SafeB1 } | Out-Null
    Invoke-OrStockDocument 'adjustments' @((New-OrStockLine @{ lotId = $or.BullionLot; grossWeight = 1 })) 'submit' | Out-Null
    $melted = Get-InvScalar "select id from inventory.stock_pieces where tag_no = '$($or.Chains[7])' and organization_id = '$($or.Company)';"
    $melt = Invoke-OrStockDocument 'melts' @((New-OrStockLine @{ pieceId = $melted }), (New-OrStockLine @{ direction = 'In'; kind = 'Lot'; categoryId = $or.OLDGOLD; purityId = $or.P22; purityPercent = 91.6; grossWeight = 6.1; locationId = (Get-OrLocation 'B1') })) 'submit'
    $or.OldGoldLot = Get-InvScalar "select id from inventory.stock_lots where organization_id = '$($or.Company)' and category_id = '$($or.OLDGOLD)' and source_document_id = '$($melt.id)';"
    Wait-OrMovementsProjected 'after tagging, transfer, adjustment and melt'

    # The returned chain (receipt, sale, return) and the tagged piece (tagging, transfer) against the Inventory piece histories.
    foreach ($tag in @($or.Chains[2], $or.TaggedTag)) {
        $detail = (Invoke-OrStock GET "pieces/by-tag/$tag").Json.data
        $ledger = Get-OrLedger $or.Ops "tag=$tag"
        Assert-Equal (Format-OrHistory $detail.history) (Format-OrLedgerMovements $ledger.rows.items) "ledger of $tag = the piece history"
        $inStock = [int]("$($detail.piece.status)" -eq 'InStock')
        Assert-Equal "$inStock|$(Format-OrWeight ($inStock * [decimal]$detail.piece.fineWeight))" "$($ledger.closing.pieces)|$(Format-OrWeight $ledger.closing.fineWeight)" "closing of $tag"
        $last = @($ledger.rows.items)[-1]
        Assert-Equal "$($ledger.closing.pieces)|$(Format-OrWeight $ledger.closing.fineWeight)" "$($last.runningPieces)|$(Format-OrWeight $last.runningFine)" "running balance of $tag ends at the closing"
        foreach ($h in $detail.history) {
            $to = @($ledger.rows.items | Where-Object { $_.movementId -eq $h.id -and [int]$_.direction -eq 1 })[0]
            if ($to -and $null -ne $h.costValue) { Assert-Equal (Format-OrAmount $h.costValue) (Format-OrAmount $to.value) "value of $($h.movementType) of $tag" }
        }
    }
    # The bullion pool lot (bill, purchase return, adjustment) and the melt output lot against the Inventory lot histories.
    foreach ($lotId in @($or.BullionLot, $or.OldGoldLot)) {
        $detail = (Invoke-OrStock GET "lots/$lotId").Json.data
        $ledger = Get-OrLedger $or.Ops "lot=$($detail.lot.lotNo)"
        Assert-Equal (Format-OrHistory $detail.history) (Format-OrLedgerMovements $ledger.rows.items) "ledger of lot $($detail.lot.lotNo) = the lot history"
        Assert-Equal "$(Format-OrWeight $detail.lot.openGrossWeight)|$(Format-OrWeight $detail.lot.openFineWeight)" "$(Format-OrWeight $ledger.closing.grossWeight)|$(Format-OrWeight $ledger.closing.fineWeight)" "closing of lot $($detail.lot.lotNo) = its open weights"
        $next = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(1).ToString('yyyy-MM-dd')
        $tomorrow = (Get-OrReport $or.Ops 'stock-ledger' "from=$next&to=$next&lot=$($detail.lot.lotNo)").Json.data
        Assert-Equal "$(Format-OrWeight $ledger.closing.fineWeight)|0|$(Format-OrWeight $ledger.closing.fineWeight)" "$(Format-OrWeight $tomorrow.opening.fineWeight)|$(@($tomorrow.rows.items).Count)|$(Format-OrWeight $tomorrow.closing.fineWeight)" "opening of the next day = closing ($($detail.lot.lotNo))"
    }
    $safeLedger = Get-OrLedger $or.Ops "locationIds=$($or.SafeB1)"
    $moveType = Get-InvScalar "select movement_type from inventory.stock_movements where piece_id = '$($or.TaggedPiece)' and to_location_id = '$($or.SafeB1)';"
    Assert-Equal "1|$moveType|$($or.TaggedTag)|1" "$(@($safeLedger.rows.items).Count)|$(@($safeLedger.rows.items)[0].movementType)|$(@($safeLedger.rows.items)[0].tagNumber)|$($safeLedger.closing.pieces)" 'location filter: the safe holds the tagged piece'
    $oldGold = Get-OrLedger $or.Ops "categoryIds=$($or.OLDGOLD)"
    $meltType = Get-InvScalar "select movement_type from inventory.stock_movements where lot_id = '$($or.OldGoldLot)' and to_location_id is not null order by occurred_at limit 1;"
    Assert-Equal "$meltType|6.100" "$(((@($oldGold.rows.items | ForEach-Object { $_.movementType } | Sort-Object -Unique)) -join ','))|$(Format-OrWeight $oldGold.closing.grossWeight)" 'category filter: the melt output'
    $p24 = Get-OrLedger $or.Ops "purityIds=$($or.P24)"
    Assert-Equal 0 @($p24.rows.items | Where-Object { $_.purityId -ne $or.P24 }).Count 'purity filter'
    $ownerFine = Get-InvScalar "select coalesce(sum(case when l.to_location_id is not null then l.fine_weight else 0 end) - sum(case when l.from_location_id is not null then l.fine_weight else 0 end), 0)::numeric(19,3) from inventory.stock_movements l left join inventory.stock_pieces sp on sp.id = l.piece_id left join inventory.stock_lots sl on sl.id = l.lot_id where l.organization_id = '$($or.Company)' and coalesce(sp.purity_id, sl.purity_id) = '$($or.P24)';"
    Assert-Equal $ownerFine (Format-OrWeight $p24.closing.fineWeight) '24K closing fine = the Inventory movements'
    Assert-InvError (Get-OrReport $or.Ops 'stock-ledger' "from=$($or.Today)&to=$($or.Today)&tag=X&lot=Y") 400 'report.parameter_invalid' 'a tag and a lot'
}

# ---- OR-12: stock summary -------------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-12' 'Stock summary: as of today equal to Inventory Stock -> Summary row by row (pieces, gross, net, fine, value) with specific pieces and the average pool; as of yesterday empty; value null and costHidden without inventory.cost.view; grouping by purity; sub-totals' {
    $owner = @{}
    foreach ($row in @((Invoke-OrStock GET 'summary').Json.data)) {
        $owner["$($row.locationId)|$($row.categoryId)|$($row.purityId)"] = "$($row.pieces)|$(Format-OrWeight $row.grossWeight)|$(Format-OrWeight $row.netWeight)|$(Format-OrWeight $row.fineWeight)|$(Format-OrAmount $row.value)"
    }
    $summary = (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)").Json.data
    $mine = @{}
    foreach ($row in @($summary.rows)) {
        $mine["$($row.locationId)|$($row.categoryId)|$($row.purityId)"] = "$($row.pieces)|$(Format-OrWeight $row.grossWeight)|$(Format-OrWeight $row.netWeight)|$(Format-OrWeight $row.fineWeight)|$(Format-OrAmount $row.value)"
    }
    Assert-True ($owner.Count -ge 4) "Inventory summary rows ($($owner.Count))"
    Assert-Equal (@($owner.Keys | Sort-Object) -join ',') (@($mine.Keys | Sort-Object) -join ',') 'the same location / category / purity rows'
    foreach ($k in $owner.Keys) { Assert-Equal $owner[$k] $mine[$k] "row $k" }
    Assert-True ([bool]@($summary.rows | Where-Object { $_.categoryId -eq $or.BULLION })[0].locationName) 'location names from the Inventory reference'
    $sum = { param($Field) Format-OrWeight ((@($summary.rows | ForEach-Object { [decimal]$_.$Field }) | Measure-Object -Sum).Sum) }
    Assert-Equal "$(& $sum 'fineWeight')" (Format-OrWeight $summary.total.fineWeight) 'total = sum of the rows'
    Assert-Equal @($summary.rows | ForEach-Object { $_.unitId } | Sort-Object -Unique).Count @($summary.subtotals).Count 'one sub-total per branch holding stock (first grouping)'

    $yesterday = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(-1).ToString('yyyy-MM-dd')
    Assert-Equal 0 @((Get-OrReport $or.Ops 'stock-summary' "asOf=$yesterday").Json.data.rows).Count 'as of yesterday: every movement is of today'
    $byPurity = (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)&groupBy=purity").Json.data
    Assert-Equal '' ((@($byPurity.rows | Where-Object { $_.locationId -or $_.categoryId -or $_.unitId })) -join ',') 'grouped by purity only'
    Assert-Equal (Format-OrWeight $summary.total.fineWeight) (Format-OrWeight $byPurity.total.fineWeight) 'same total by purity'
    $noCost = New-InvUser "$($orTag)c" $or.Company 'stocknocost' @('reports.stock.view')
    $hidden = (Get-OrReport $noCost 'stock-summary' "asOf=$($or.Today)").Json.data
    Assert-Equal "True|0|$(@($summary.rows).Count)" "$($hidden.meta.costHidden)|$(@($hidden.rows | Where-Object { $null -ne $_.value }).Count)|$(@($hidden.rows).Count)" 'value null without inventory.cost.view'
    Assert-InvError (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)&groupBy=x") 400 'report.parameter_invalid' 'unknown grouping'
}

# ---- OR-13: karigar metal balances ------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-13' 'Karigar metal balances: a B2 issue, then at B1 issue, return, job receipt with owed metal and a fine-gold settlement - fine balance, owed fine and value equal the Purchasing balances (owed counted per branch, not netted); FIFO ageing in the configured buckets; entries equal the Purchasing ledger' {
    $or.B2Lot = New-OrBullionLot 'B2' 15
    Invoke-OrKarigarDocument 'metal-issues' (New-OrMetalDocument 'Issue' $or.B2 @([ordered]@{ lotId = $or.B2Lot; categoryId = $null; purityId = $null; purityPercent = $null; grossWeight = 10.010; locationId = $null })) 'karigar_metal_documents' | Out-Null
    Invoke-OrKarigarDocument 'metal-issues' (New-OrMetalDocument 'Issue' $or.B1 @([ordered]@{ lotId = $or.BullionLot; categoryId = $null; purityId = $null; purityPercent = $null; grossWeight = 20.020; locationId = $null })) 'karigar_metal_documents' | Out-Null
    Invoke-OrKarigarDocument 'metal-issues' (New-OrMetalDocument 'Return' $or.B1 @([ordered]@{ lotId = $null; categoryId = $or.BULLION; purityId = $or.P24; purityPercent = 99.9; grossWeight = 2; locationId = (Get-OrLocation 'B1') })) 'karigar_metal_documents' | Out-Null
    $jo = Invoke-InvAs $or.Ops POST "$GatewayUrl/api/v1/purchasing/job-orders" ([ordered]@{ unitId = $or.B1; partyId = $or.K1; orderDate = $or.Today; promisedDate = $null; note = 'RT OR job order'
            lines = @([ordered]@{ categoryId = $or.CHAIN; purityId = $null; description = 'RT OR chain'; piecesOrdered = 1; estGrossWeight = $null; estNetWeight = $null; wastagePercent = $null; makingPerGram = $null; stoneDetails = $null }) })
    Assert-Equal 201 $jo.Code "job order draft ($($jo.Body))"
    $joc = Invoke-InvAs $or.Ops POST "$GatewayUrl/api/v1/purchasing/job-orders/$($jo.Json.data.id)/confirm" @{ rowVersion = $jo.Json.data.rowVersion }
    Assert-Equal 200 $joc.Code "job order confirmed ($($joc.Body))"
    $receipt = [ordered]@{ jobOrderId = $jo.Json.data.id; receiptDate = $or.Today; locationId = (Get-OrLocation 'B1'); karigarRef = 'RT-OR-KR'; note = $null
        pieces = @([ordered]@{ jobOrderLineId = @($joc.Json.data.lines)[0].id; description = 'RT OR chain'; grossWeight = 25; stoneWeight = 0; stoneDetails = $null; stoneValue = 0; hallmarkCharge = 0; huid = ('{0}K01' -f $orTag.Substring(0, 3)).ToUpper() }) }
    Invoke-OrKarigarDocument 'job-receipts' $receipt 'job_receipts' | Out-Null
    $afterReceipt = Get-OrPurchasingBalance $or.B1
    Assert-True ([decimal]$afterReceipt.Split('|')[1] -gt 0) "K1 owes metal at B1 after the receipt ($afterReceipt)"
    $settle = [ordered]@{ unitId = $or.B1; partyId = $or.K1; metalId = $or.XAU; settlementDate = $or.Today; note = 'RT OR settlement'; lines = @([ordered]@{ lotId = $or.BullionLot; grossWeight = 1.001 }) }
    Invoke-OrKarigarDocument 'metal-settlements' $settle 'metal_settlements' | Out-Null

    $b1 = Get-OrPurchasingBalance $or.B1
    $b2 = Get-OrPurchasingBalance $or.B2
    $ledgerRows = Get-SqlScalar "select count(*) from purchasing.karigar_metal_ledger where organization_id = '$($or.Company)' and party_id = '$($or.K1)';" 'nexora_purchasing'
    Wait-Until { (Get-OrScalar "select count(*) from reporting.karigar_metal_entries where organization_id = '$($or.Company)' and party_id = '$($or.K1)';") -eq $ledgerRows } 90 "karigar entries projected ($ledgerRows)"
    $k = (Get-OrReport $or.Ops 'karigar-metal' "asOf=$($or.Today)").Json.data
    $row = @($k.rows | Where-Object { $_.partyId -eq $or.K1 -and $_.metalId -eq $or.XAU })[0]
    $fine = [decimal]$b1.Split('|')[0] + [decimal]$b2.Split('|')[0]
    $owed = [decimal]$b1.Split('|')[1] + [decimal]$b2.Split('|')[1]
    $value = [decimal]$b1.Split('|')[2] + [decimal]$b2.Split('|')[2]
    Assert-Equal "$(Format-OrWeight $fine)|$(Format-OrWeight $owed)|$(Format-OrAmount $value)" "$(Format-OrWeight $row.fineBalance)|$(Format-OrWeight $row.owedFine)|$(Format-OrAmount $row.owedValue)" "K1 = the Purchasing balances of B1 ($b1) and B2 ($b2)"
    Assert-True ([decimal]$b2.Split('|')[0] -gt 0 -and [decimal]$row.owedFine -eq [decimal]$b1.Split('|')[1]) 'owed fine of B1 not netted with the metal held for B2'
    Assert-Equal '0' "$($k.bucketLabels[0])" 'first bucket: issued on the as-of date'
    Assert-Equal (Format-OrWeight $b2.Split('|')[0]) (Format-OrWeight @($row.buckets)[0]) 'the open B2 issue in the first bucket'
    $total = @($k.totals | Where-Object metalId -eq $or.XAU)[0]
    Assert-Equal (Format-OrWeight $b2.Split('|')[0]) (Format-OrWeight $total.drBalance) 'Dr balance total = the B2 holding'

    # FIFO ageing 40 days later: the open B2 debit in the bucket of 40 days.
    $later = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(40).ToString('yyyy-MM-dd')
    $aged = (Get-OrReport $or.Ops 'karigar-metal' "asOf=$later&partyId=$($or.K1)").Json.data
    $agedRow = @($aged.rows | Where-Object metalId -eq $or.XAU)[0]
    $index = -1
    for ($i = 1; $i -lt @($aged.bucketLabels).Count; $i++) {
        if ("$($aged.bucketLabels[$i])" -match '^(\d+)-(\d+)$' -and [int]$Matches[1] -le 40 -and [int]$Matches[2] -ge 40) { $index = $i }
    }
    Assert-True ($index -gt 0) "a bucket holds 40 days ($(@($aged.bucketLabels) -join ','))"
    Assert-Equal "$(Format-OrWeight $b2.Split('|')[0])|40" "$(Format-OrWeight @($agedRow.buckets)[$index])|$($agedRow.oldestOpenDays)" "aged into $($aged.bucketLabels[$index])"

    $entries = (Invoke-InvAs $or.Ops GET "$orApi/karigar-metal/$($or.K1)/entries?from=$($or.Today)&to=$($or.Today)").Json.data
    $metal = @($entries.metals | Where-Object metalId -eq $or.XAU)[0]
    $owner = (Invoke-Sql "select entry_date::text||'|'||debit_weight::numeric(14,3)||'|'||credit_weight::numeric(14,3) from purchasing.karigar_metal_ledger where organization_id = '$($or.Company)' and party_id = '$($or.K1)' order by entry_date, created_at, id;" -Scalar -Database 'nexora_purchasing') -join ','
    $mine = (@($metal.entries | ForEach-Object { "$("$($_.date)".Substring(0, 10))|$(Format-OrWeight $_.debit)|$(Format-OrWeight $_.credit)" })) -join ','
    Assert-Equal (@($owner.Split(',') | Sort-Object) -join ',') (@($mine.Split(',') | Sort-Object) -join ',') 'entries = the Purchasing ledger'
    Assert-Equal "0.000|$(Format-OrWeight $fine)" "$(Format-OrWeight $metal.opening)|$(Format-OrWeight $metal.closing)" 'opening and closing of the entries'
    Assert-Equal 404 (Invoke-InvAs $or.Ops GET "$orApi/karigar-metal/$([guid]::NewGuid())/entries?from=$($or.Today)&to=$($or.Today)").Code 'unknown karigar'
}

# ---- OR-14: board-rate history -------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-14' 'Board-rate history: entered and derived rates, an approved rate (approver name) appear, a pending rate does not; end-of-day rate and carried days; equal to the Inventory history' {
    Assert-Equal 201 (Invoke-InvAs $or.Ops POST "$InvApi/board-rates" @{ metalId = $or.XAU; effectiveAt = $null; entries = @(@{ purityId = $or.P24; ratePerGram = 14500 }); note = 'RT OR 14500' }).Code 'second 24K entry of the day'
    $approver = New-InvUser "$($orTag)r" $or.Company 'rateapprover' @('inventory.rate.view', 'inventory.rate.approve', 'workflow.approval.view', 'workflow.approval.decide')
    $rule = Invoke-InvAs $or.Ops POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'inventory.board-rate'; name = "RT OR board rate $orTag"; organizationUnitId = $null; amountFrom = 0; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $approver.RoleId }) })
    Assert-Equal 201 $rule.Code "board-rate rule ($($rule.Body))"
    Assert-Equal 200 (Set-InvSetting $or.Ops 'inventory.rate.approval-required' $true).Code 'rate approval required'
    try {
        Wait-Until { (Invoke-InvAs $or.Ops POST "$InvApi/board-rates/preview" @{ metalId = $or.XAU; effectiveAt = $null; entries = @(@{ purityId = $or.P24; ratePerGram = 14550 }); note = $null }).Json.data.status -eq 'PendingApproval' } 30 'the setting reaches Inventory'
        $approved = Invoke-InvAs $or.Ops POST "$InvApi/board-rates" @{ metalId = $or.XAU; effectiveAt = $null; entries = @(@{ purityId = $or.P24; ratePerGram = 14550 }); note = 'RT OR approved' }
        Assert-Equal 'PendingApproval' "$($approved.Json.data.status)" "pending ($($approved.Body))"
        Assert-Equal 200 (Invoke-OrDecision $approver $approved.Json.data.entryId 'approve').Code 'approved'
        Wait-Until { (Get-InvScalar "select string_agg(distinct status, ',') from inventory.board_rates where entry_id = '$($approved.Json.data.entryId)';") -eq 'Active' } 60 'approved rows active'
        $pending = Invoke-InvAs $or.Ops POST "$InvApi/board-rates" @{ metalId = $or.XAU; effectiveAt = $null; entries = @(@{ purityId = $or.P24; ratePerGram = 14999 }); note = 'RT OR pending' }
        Assert-Equal 'PendingApproval' "$($pending.Json.data.status)" "left pending ($($pending.Body))"
    }
    finally {
        Set-InvSetting $or.Ops 'inventory.rate.approval-required' $null | Out-Null
        $current = Invoke-InvAs $or.Ops GET "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)"
        Invoke-InvAs $or.Ops POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $current.Json.data.rowVersion } | Out-Null
    }
    $active = Get-InvScalar "select count(*) from inventory.board_rates where organization_id = '$($or.Company)' and status = 'Active';"
    Wait-Until { (Get-OrScalar "select count(*) from reporting.board_rates where organization_id = '$($or.Company)';") -eq $active } 60 "active rates projected ($active)"
    $to = [DateTime]::ParseExact($or.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(2).ToString('yyyy-MM-dd')
    $h = (Get-OrReport $or.Ops 'board-rate-history' "from=$($or.Today)&to=$to&metalId=$($or.XAU)").Json.data
    $owner = (@((Invoke-InvAs $or.Ops GET "$InvApi/board-rates?metalId=$($or.XAU)&from=$($or.Today)&to=$($or.Today)").Json.data | Where-Object status -eq 'Active' | ForEach-Object { "$($_.purityCode)|$(Format-OrAmount $_.ratePerGram)|$($_.source)" } | Sort-Object)) -join ','
    $mine = (@($h.changes | ForEach-Object { "$($_.purityCode)|$(Format-OrAmount $_.ratePerGram)|$($_.source)" } | Sort-Object)) -join ','
    Assert-Equal $owner $mine 'changes = the active Inventory history'
    Assert-True (@($h.changes | ForEach-Object { $_.source } | Sort-Object -Unique).Count -ge 2) 'entered and derived rates'
    Assert-Equal 0 @($h.changes | Where-Object { [decimal]$_.ratePerGram -eq 14999 }).Count 'the pending rate is not listed'
    $byApprover = @($h.changes | Where-Object { [decimal]$_.ratePerGram -eq 14550 })[0]
    Assert-True ([bool]$byApprover.approvedBy -and "$($byApprover.approvedBy)" -ne $approver.Id -and "$($byApprover.approvedBy)" -notmatch '^[0-9a-f]{8}-') "approver shown by name ($($byApprover.approvedBy))"
    $s24 = @($h.series | Where-Object purityId -eq $or.P24)[0]
    Assert-Equal 'True|14550.00|False|True|True' "$($s24.isBasis)|$(Format-OrAmount $s24.days[0].rate)|$($s24.days[0].carried)|$($s24.days[1].carried)|$($s24.days[2].carried)" 'basis first; end-of-day rate; the next days carried'
    Assert-Equal "$($or.P24)" "$(@($h.series)[0].purityId)" 'the basis purity first'
    Assert-Equal '14462.00|14550.00|14462.00|14550.00' "$(Format-OrAmount $s24.first)|$(Format-OrAmount $s24.last)|$(Format-OrAmount $s24.min)|$(Format-OrAmount $s24.max)" 'first, last, lowest, highest'
    Assert-InvError (Get-OrReport $or.Ops 'board-rate-history' "from=$($or.Today)&to=$to") 400 'report.parameter_invalid' 'metal required'
    Assert-Equal 404 (Get-OrReport $or.Ops 'board-rate-history' "from=$($or.Today)&to=$to&metalId=$([guid]::NewGuid())").Code 'unknown metal'
}

# ---- OR-15: Inventory reference ----------------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-15' 'Inventory reference: a new category and location used by a movement before Reporting knows them -> named after the re-read; ItemCategoryChangedV1 renames the category' {
    $warehouse = Get-InvScalar "select warehouse_id from inventory.locations where id = '$(Get-OrLocation 'B1')';"
    $chain = @((Invoke-InvAs $or.Ops GET "$InvApi/categories").Json.data | Where-Object code -eq 'CHAIN')[0]
    $cat = Invoke-InvAs $or.Ops POST "$InvApi/categories" @{ code = "RTC$($orTag.Substring(0, 3).ToUpper())"; name = "RT op bangle $orTag"; kind = $chain.kind; metalId = $chain.metalId; purityId = $chain.purityId; makingBasis = $chain.makingBasis
        makingValue = $chain.makingValue; wastagePercent = $chain.wastagePercent; hallmarkCharge = $chain.hallmarkCharge; huidRequired = $false; hsnCode = $chain.hsnCode; taxCodeId = $chain.taxCodeId; sortOrder = 99 }
    Assert-Equal 201 $cat.Code "category ($($cat.Body))"
    # The category change requests a reference re-read; once it is done the location is created (no event announces a location), so only
    # the receipt's movement can make it known.
    Wait-Until { (Get-OrScalar "select count(*) from reporting.inventory_categories where id = '$($cat.Json.data.id)';") -eq '1' } 60 'the new category known to Reporting'
    Wait-Until { [string]::IsNullOrEmpty((Get-OrScalar "select coalesce(operational_resync_requested, '') from reporting.reporting_companies where organization_id = '$($or.Company)';")) } 60 'reference re-read done'
    $loc = Invoke-InvAs $or.Ops POST "$InvApi/locations" @{ warehouseId = $warehouse; code = 'CT9'; name = "RT op counter $orTag"; type = 'Counter'; partyId = $null }
    Assert-Equal 201 $loc.Code "counter ($($loc.Body))"
    Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.inventory_locations where id = '$($loc.Json.data.id)';") 'the new location is unknown to Reporting'
    $doc = [ordered]@{ unitId = $or.B1; documentDate = $null; reason = $null; note = 'RT OR reference'; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null
        lines = @((New-OrStockLine @{ kind = 'Piece'; direction = 'In'; categoryId = $cat.Json.data.id; description = 'RT OR bangle'; grossWeight = 8; stoneWeight = 0; costMetal = 70000; locationId = $loc.Json.data.id })) }
    $r = Invoke-InvAs $or.Ops POST "$InvApi/stock/receipts" $doc
    Assert-Equal 201 $r.Code "receipt draft ($($r.Body))"
    Assert-Equal 200 (Invoke-InvAs $or.Ops POST "$InvApi/stock/receipts/$($r.Json.data.id)/post" @{ rowVersion = $r.Json.data.rowVersion }).Code 'receipt posted'
    $row = { @((Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)&locationIds=$($loc.Json.data.id)").Json.data.rows)[0] }
    Wait-Until { $x = & $row; $x -and "$($x.locationName)" -eq "RT op counter $orTag" -and "$($x.categoryName)" -eq "RT op bangle $orTag" } 90 'location and category named after the re-read'
    $current = @((Invoke-InvAs $or.Ops GET "$InvApi/categories").Json.data | Where-Object id -eq $cat.Json.data.id)[0]
    $body = [ordered]@{ code = $current.code; name = "RT op bangle renamed $orTag"; kind = $current.kind; metalId = $current.metalId; purityId = $current.purityId; makingBasis = $current.makingBasis; makingValue = $current.makingValue
        wastagePercent = $current.wastagePercent; hallmarkCharge = $current.hallmarkCharge; huidRequired = $current.huidRequired; hsnCode = $current.hsnCode; taxCodeId = $current.taxCodeId; sortOrder = $current.sortOrder }
    Assert-Equal 200 (Invoke-InvAs $or.Ops PUT "$InvApi/categories/$($current.id)" @{ category = $body; rowVersion = $current.rowVersion }).Code 'category renamed'
    Wait-Until { "$((& $row).categoryName)" -eq "RT op bangle renamed $orTag" } 60 'ItemCategoryChangedV1 renames'
}

# ---- OR-19: main category filters and totals ---------------------------------------------------------------------------------------------
Invoke-TestCase 'OR-19' 'Main categories: filters by main category, subcategory and both on sales / purchase register, order book, stock summary and stock ledger; totals by category = the report totals; stock grouped by main category with Not grouped last; names on the form; a renamed main category and a moved subcategory follow' {
    $sumOf = { param($Items, [scriptblock] $Value) (@($Items | ForEach-Object { [decimal](& $Value $_) }) | Measure-Object -Sum).Sum }
    $mains = @{}
    foreach ($m in @((Invoke-InvAs $or.Ops GET "$InvApi/main-categories").Json.data)) { $mains[$m.code] = $m }
    $gold = $mains['GOLD'].id; $metal = $mains['METAL'].id

    # Sales register
    $all = (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=line&pageSize=50").Json.data
    Assert-Equal (Format-OrAmount $all.totals.taxable) (Format-OrAmount (& $sumOf $all.categoryTotals { $args[0].figures.taxable })) 'sales: main categories add up to the taxable total'
    Assert-Equal "$(Format-OrAmount $all.totals.total)|$(Format-OrAmount $all.totals.tax)" "$(Format-OrAmount (& $sumOf $all.categoryTotals { $args[0].figures.total }))|$(Format-OrAmount (& $sumOf $all.categoryTotals { $args[0].figures.tax }))" 'sales: total and tax'
    $g = @($all.categoryTotals | Where-Object id -eq $gold)[0]
    Assert-Equal "Gold|$(Format-OrAmount $g.figures.taxable)|$(Format-OrWeight $g.figures.netWeight)" "$($g.name)|$(Format-OrAmount (& $sumOf $g.subcategories { $args[0].figures.taxable }))|$(Format-OrWeight (& $sumOf $g.subcategories { $args[0].figures.netWeight }))" 'Gold = the sum of its subcategories'
    Assert-True (@($g.subcategories | Where-Object id -eq $or.CHAIN).Count -eq 1) 'CHAIN is a subcategory of Gold'
    Assert-Equal 'Gold' "$(@($all.lines.items | Where-Object categoryCode -eq 'CHAIN')[0].mainCategoryName)" 'main category on the line'
    $onlyGold = (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=line&pageSize=50&mainCategoryIds=$gold").Json.data
    Assert-Equal "$(Format-OrAmount $g.figures.taxable)|$($g.figures.lines)|1" "$(Format-OrAmount $onlyGold.totals.taxable)|$($onlyGold.totals.lines)|$(@($onlyGold.categoryTotals).Count)" 'sales filtered by Gold'
    $chain = @($g.subcategories | Where-Object id -eq $or.CHAIN)[0]
    $both = (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=line&mainCategoryIds=$gold&categoryIds=$($or.CHAIN)").Json.data
    Assert-Equal "$(Format-OrAmount $chain.figures.taxable)|$($chain.figures.lines)" "$(Format-OrAmount $both.totals.taxable)|$($both.totals.lines)" 'Gold and CHAIN'
    Assert-Equal '0|0' "$((Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=line&mainCategoryIds=$metal&categoryIds=$($or.CHAIN)").Json.data.totals.lines)|$((Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&mainCategoryIds=$([guid]::NewGuid())").Json.data.totals.documents)" 'a subcategory outside the main category and an unknown main category match nothing (never everything)'
    $docs = (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&pageSize=50").Json.data
    Assert-Equal (($all.categoryTotals | ConvertTo-Json -Depth 6 -Compress)) (($docs.categoryTotals | ConvertTo-Json -Depth 6 -Compress)) 'the same category totals at document level'

    # Purchase register
    $buy = (Get-OrReport $or.Viewer 'purchase-register' "$(Get-OrRange)&level=line&pageSize=50").Json.data
    Assert-Equal "$(Format-OrAmount $buy.totals.taxable)|$(Format-OrAmount $buy.totals.total)" "$(Format-OrAmount (& $sumOf $buy.categoryTotals { $args[0].figures.taxable }))|$(Format-OrAmount (& $sumOf $buy.categoryTotals { $args[0].figures.total }))" 'purchases: main categories add up'
    $bm = @($buy.categoryTotals | Where-Object id -eq $metal)[0]
    $onlyMetal = (Get-OrReport $or.Viewer 'purchase-register' "$(Get-OrRange)&level=line&mainCategoryIds=$metal").Json.data
    Assert-Equal "$(Format-OrAmount $bm.figures.taxable)|$($bm.figures.lines)" "$(Format-OrAmount $onlyMetal.totals.taxable)|$($onlyMetal.totals.lines)" 'purchases filtered by bullion'
    Assert-Equal 0 (Get-OrReport $or.Viewer 'purchase-register' "$(Get-OrRange)&kinds=Service&categoryIds=$($or.BULLION)").Json.data.totals.documents 'kind and category must hold on the same line'

    # Order book
    Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.sales_order_lines l join reporting.sales_orders o on o.order_id = l.order_id where o.organization_id = '$($or.Company)' and l.category_id is null;") 'order lines carry their category'
    $statuses = 'statuses=Confirmed&statuses=InProduction&statuses=Ready&statuses=PartlyInvoiced&statuses=Invoiced&statuses=CancelPending&statuses=Cancelled'
    $book = (Get-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)&$statuses&pageSize=50&mainCategoryIds=$gold").Json.data
    Assert-True (@($book.orders.items | Where-Object orderId -eq $or.SoA).Count -eq 1) 'SO-A in the Gold order book'
    $lines = Get-OrScalar "select count(*)||'|'||coalesce(sum(l.est_net_weight), 0)::numeric(19,3) from reporting.sales_order_lines l join reporting.sales_orders o on o.order_id = l.order_id join reporting.inventory_categories c on c.id = l.category_id where o.organization_id = '$($or.Company)' and c.main_category_id = '$gold';"
    Assert-Equal $lines "$($book.categoryTotals[0].figures.lines)|$(Format-OrWeight $book.categoryTotals[0].figures.netWeight)" 'order lines and estimated weight of Gold'
    Assert-Equal 0 (Get-OrReport $or.Viewer 'order-book' "asOf=$($or.Today)&$statuses&mainCategoryIds=$metal").Json.data.totals.orders 'no order for bullion'

    # Stock summary and ledger
    $plain = (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)").Json.data
    $stock = (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)&groupBy=mainCategory&groupBy=category").Json.data
    Assert-Equal "$(Format-OrWeight $plain.total.fineWeight)|$(Format-OrAmount $plain.total.value)" "$(Format-OrWeight $stock.total.fineWeight)|$(Format-OrAmount $stock.total.value)" 'the same stock in total'
    Assert-Equal 'Gold' "$($stock.subtotals[0].label)" 'Gold first (display order)'
    Assert-Equal 'Not grouped|' "$($stock.subtotals[-1].label)|$($stock.subtotals[-1].id)" 'categories without a main category last'
    Assert-Equal (Format-OrWeight $stock.total.fineWeight) (Format-OrWeight (& $sumOf $stock.subtotals { $args[0].fineWeight })) 'sub-totals add up'
    $goldStock = (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)&mainCategoryIds=$gold").Json.data.total
    Assert-Equal "$($stock.subtotals[0].pieces)|$(Format-OrWeight $stock.subtotals[0].fineWeight)|$(Format-OrAmount $stock.subtotals[0].value)" "$($goldStock.pieces)|$(Format-OrWeight $goldStock.fineWeight)|$(Format-OrAmount $goldStock.value)" 'stock filtered by Gold = its sub-total'
    $ledger = (Get-OrReport $or.Ops 'stock-ledger' "$(Get-OrRange)&mainCategoryIds=$gold&pageSize=50").Json.data
    Assert-Equal "$($goldStock.pieces)|$(Format-OrWeight $goldStock.fineWeight)|" "$($ledger.closing.pieces)|$(Format-OrWeight $ledger.closing.fineWeight)|$((@($ledger.rows.items | Where-Object mainCategoryName -ne 'Gold')).Count | Where-Object { $_ })" 'ledger of Gold closes at the summary and holds Gold only'

    # Form lists
    foreach ($f in @(@($or.Viewer, 'sales-register'), @($or.Viewer, 'order-book'))) {
        $c = @((Invoke-InvAs $f[0] GET "$orApi/form?report=$($f[1])").Json.data.categories | Where-Object id -eq $or.CHAIN)[0]
        Assert-Equal "$gold|Gold|True" "$($c.mainCategoryId)|$($c.mainCategoryName)|$([bool]$c.name)" "names on the form of $($f[1])"
    }
    Assert-Equal 'Gold' "$(@((Invoke-InvAs $or.Ops GET "$orApi/form?report=stock-summary").Json.data.inventory.categories | Where-Object id -eq $or.CHAIN)[0].mainCategoryName)" 'names on the stock form'

    # Changes in Inventory follow
    $m = $mains['GOLD']
    Assert-Equal 200 (Invoke-InvAs $or.Ops PUT "$InvApi/main-categories/$gold" @{ category = @{ code = 'GOLD'; name = 'RT Gold'; sortOrder = $m.sortOrder }; rowVersion = $m.rowVersion }).Code 'Gold renamed'
    Wait-Until { "$((Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)&groupBy=mainCategory").Json.data.subtotals[0].label)" -eq 'RT Gold' } 60 'MainCategoryChangedV1 renames'
    $move = { param($Main)
        $x = @((Invoke-InvAs $or.Ops GET "$InvApi/categories").Json.data | Where-Object id -eq $or.CHAIN)[0]
        $body = [ordered]@{ code = $x.code; name = $x.name; kind = $x.kind; metalId = $x.metalId; purityId = $x.purityId; makingBasis = $x.makingBasis; makingValue = $x.makingValue; wastagePercent = $x.wastagePercent
            hallmarkCharge = $x.hallmarkCharge; huidRequired = $x.huidRequired; hsnCode = $x.hsnCode; taxCodeId = $x.taxCodeId; sortOrder = $x.sortOrder; mainCategoryId = $Main }
        (Invoke-InvAs $or.Ops PUT "$InvApi/categories/$($x.id)" @{ category = $body; rowVersion = $x.rowVersion }).Code }
    Assert-Equal 200 (& $move $mains['DIAMOND'].id) 'CHAIN moved to Diamond'
    Wait-Until { (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=line&mainCategoryIds=$($mains['DIAMOND'].id)").Json.data.totals.lines -eq $chain.figures.lines } 60 'sales of CHAIN now below Diamond'
    Assert-Equal 200 (& $move $gold) 'CHAIN back below Gold'
    Wait-Until { (Get-OrReport $or.Viewer 'sales-register' "$(Get-OrRange)&level=line&mainCategoryIds=$gold").Json.data.totals.lines -eq $g.figures.lines } 60 'and back'
}

# ---- OR-16: dashboard tiles ----
Invoke-TestCase 'OR-16' 'Dashboard tiles: sales = the sales-register totals; boardRates = the history at to; overdueOrders = the order book; stockByKarat = the stock summary by purity; metalWithKarigars = the karigar totals; each hidden without its key, value null without the cost permission, branch scope; pending operational data -> tiles absent, financial widgets unchanged' {
    $d = Get-OrDashboard $or.Ops
    Assert-Equal 0 @($d.hiddenWidgets | Where-Object { $_ -in 'sales', 'boardRates', 'overdueOrders', 'stockByKarat', 'metalWithKarigars' }).Count 'every operational widget visible with the keys'
    $register = (Get-OrReport $or.Ops 'sales-register' (Get-OrRange)).Json.data.totals
    Assert-Equal "$(Format-OrAmount $register.total)|$(Format-OrAmount $register.taxable)" "$(Format-OrAmount $d.sales.total)|$(Format-OrAmount $d.sales.taxable)" 'sales = the sales-register totals'
    $h = (Get-OrReport $or.Ops 'board-rate-history' "from=$($or.Today)&to=$($or.Today)&metalId=$($or.XAU)").Json.data
    Assert-Equal "$($or.XAU)" "$($d.boardRates.metalId)" 'basis metal XAU'
    foreach ($tile in $d.boardRates.rates) {
        $series = @($h.series | Where-Object purityId -eq $tile.purityId)[0]
        Assert-Equal (Format-OrAmount $series.days[0].rate) (Format-OrAmount $tile.rate) "rate of $($tile.purityCode) at to"
    }
    $book = (Get-OrReport $or.Ops 'order-book' "asOf=$($or.Today)&overdueOnly=true").Json.data
    Assert-Equal "$($book.totals.orders)" "$($d.overdueOrders.count)" 'overdue orders = the order book'
    $byPurity = (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)&groupBy=purity").Json.data
    $mine = (@($d.stockByKarat | ForEach-Object { "$($_.purityId)|$(Format-OrWeight $_.netWeight)|$(Format-OrAmount $_.value)" } | Sort-Object)) -join ','
    Assert-Equal ((@($byPurity.rows | ForEach-Object { "$($_.purityId)|$(Format-OrWeight $_.netWeight)|$(Format-OrAmount $_.value)" } | Sort-Object)) -join ',') $mine 'stock by karat = the summary by purity'
    $k = (Get-OrReport $or.Ops 'karigar-metal' "asOf=$($or.Today)").Json.data
    $kt = @($k.totals | Where-Object metalId -eq $or.XAU)[0]
    $dk = @($d.metalWithKarigars | Where-Object metalId -eq $or.XAU)[0]
    Assert-Equal "$(Format-OrWeight $kt.drBalance)|$(Format-OrWeight $kt.owedFine)" "$(Format-OrWeight $dk.drFineBalance)|$(Format-OrWeight $dk.owedFine)" 'karigar metal = the karigar totals'

    $dashOnly = New-InvUser "$($orTag)d" $or.Company 'dashonly' @('reports.dashboard.view')
    $none = Get-OrDashboard $dashOnly
    Assert-Equal 'boardRates,metalWithKarigars,overdueOrders,sales,stockByKarat' ((@($none.hiddenWidgets | Where-Object { $_ -in 'sales', 'boardRates', 'overdueOrders', 'stockByKarat', 'metalWithKarigars' } | Sort-Object)) -join ',') 'hidden without their keys'
    Assert-True ($null -eq $none.sales -and $null -eq $none.stockByKarat -and $null -eq $none.boardRates) 'hidden widgets null'
    $noCost = New-InvUser "$($orTag)e" $or.Company 'dashnocost' @('reports.dashboard.view', 'reports.stock.view')
    $nc = Get-OrDashboard $noCost
    Assert-Equal "True|0" "$($nc.costHidden)|$(@($nc.stockByKarat | Where-Object { $null -ne $_.value }).Count)" 'stock value null without inventory.cost.view'
    $branch = New-InvUser "$($orTag)f" $or.Company 'dashbranch' @('reports.dashboard.view', 'reports.sales.view')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branch.Id)/data-scopes?organizationId=$($or.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $or.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B1 user ($($scope.Body))"
    $b1Total = (Get-OrReport $or.Ops 'sales-register' "$(Get-OrRange)&unitIds=$($or.B1)").Json.data.totals.total
    Wait-Until { (Format-OrAmount (Get-OrDashboard $branch).sales.total) -eq (Format-OrAmount $b1Total) } 30 'B1 user: the sales of B1'

    $z = New-InvCompany "RT-ORZ-$orTag" "RT op reports pending $orTag"
    $zUser = New-InvUser "$($orTag)g" $z.Company 'zdash' @('reports.dashboard.view', 'reports.sales.view', 'reports.stock.view', 'accounts.coa.apply-template', 'accounts.coa.view')
    Wait-Until { (Invoke-InvAs $zUser POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IND-AS' }).Code -eq 200 } 60 'chart for Z'
    Wait-Until { (Get-OrScalar "select count(*) from reporting.reporting_companies where organization_id = '$($z.Company)';") -eq '1' } 60 'company Z known to Reporting'
    Assert-Equal 'NotLoaded' (Get-OrOperationalStatus $z.Company) 'Z operational data not loaded'
    # The first answer once Z's ledger data is loaded (503 before); its operational data was never requested, so the tiles are pending.
    Wait-Until { $script:OrZd = Invoke-InvAs $zUser GET "$orApi/dashboard?from=$($or.Today)&to=$($or.Today)"; $script:OrZd.Code -eq 200 } 90 'Z dashboard answers once its ledger data is loaded'
    $zd = $script:OrZd
    Assert-Equal 'True|True|True' "$($zd.Json.data.operationalDataPending)|$($null -eq $zd.Json.data.sales)|$($null -eq $zd.Json.data.stockByKarat)" 'pending: operational tiles absent'
}

# ---- OR-17: reconciliation of the stock, karigar and rate projections ---------------------------------------------------------------
Invoke-TestCase 'OR-17' 'Operational reconciliation kinds OperationalStock, KarigarMetal, BoardRate: drift by test SQL, re-read repair, Matched' {
    Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'Matched before the change'
    $movement = Get-OrScalar "select movement_id from reporting.stock_movements where organization_id = '$($or.Company)' and category_id = '$($or.BULLION)' order by applied_at limit 1;"
    $entry = Get-OrScalar "select entry_id from reporting.karigar_metal_entries where organization_id = '$($or.Company)' order by applied_at limit 1;"
    $rate = Get-OrScalar "select rate_id from reporting.board_rates where organization_id = '$($or.Company)' order by applied_at limit 1;"
    $before = "$(Get-OrScalar "select fine_weight from reporting.stock_movements where movement_id = '$movement';")|$(Get-OrScalar "select debit_weight from reporting.karigar_metal_entries where entry_id = '$entry';")|$(Get-OrScalar "select rate_per_gram from reporting.board_rates where rate_id = '$rate';")"
    Invoke-Sql "update reporting.stock_movements set fine_weight = fine_weight + 1 where movement_id = '$movement'; update reporting.karigar_metal_entries set debit_weight = debit_weight + 1 where entry_id = '$entry'; update reporting.board_rates set rate_per_gram = rate_per_gram + 1 where rate_id = '$rate';" -Database $orDb | Out-Null
    $drift = Invoke-OrReconcile
    Assert-Equal 'Drift' "$($drift.run.status)" 'changes detected'
    Assert-Equal 'BoardRate,KarigarMetal,OperationalStock' ((@($drift.differences.items | ForEach-Object { $_.kind } | Sort-Object -Unique)) -join ',') 'the three C12b difference kinds'
    Wait-Until { "$(Get-OrScalar "select fine_weight from reporting.stock_movements where movement_id = '$movement';")|$(Get-OrScalar "select debit_weight from reporting.karigar_metal_entries where entry_id = '$entry';")|$(Get-OrScalar "select rate_per_gram from reporting.board_rates where rate_id = '$rate';")" -eq $before } 90 're-read repaired the three rows'
    Wait-Until { [string]::IsNullOrEmpty((Get-OrScalar "select coalesce(operational_resync_requested, '') from reporting.reporting_companies where organization_id = '$($or.Company)';")) } 60 'resync request cleared'
    Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'next run Matched'
}

# ---- OR-08b: permissions, scope and sensitive data (part b) ---------------------------------------------------------------------------
Invoke-TestCase 'OR-08b' 'Permissions and scope (part b): stock reports 403 without reports.stock.view, karigar metal without reports.purchases.view; stock export-log 403 without .export / .print, audited when allowed; a B1 user sees B1 stock only, foreign unitIds 403; no GSTIN, PAN or mobile in the C12b tables or answers' {
    $outsider = New-InvUser "$($orTag)h" $or.Company 'stockoutsider' @('reports.sales.view')
    foreach ($q in @(@('stock-summary', "asOf=$($or.Today)"), @('stock-ledger', (Get-OrRange)), @('board-rate-history', "$(Get-OrRange)&metalId=$($or.XAU)"), @('karigar-metal', "asOf=$($or.Today)"))) {
        Assert-Equal 403 (Get-OrReport $outsider $q[0] $q[1]).Code "$($q[0]) without its view key"
    }
    Assert-Equal 403 (Invoke-InvAs $outsider GET "$orApi/karigar-metal/$($or.K1)/entries?$(Get-OrRange)").Code 'karigar entries without reports.purchases.view'
    $stockOnly = New-InvUser "$($orTag)i" $or.Company 'stockonly' @('reports.stock.view', 'reports.stock.export')
    $log = { param($User, [string] $Report, [string] $Format) Invoke-InvAs $User POST "$orApi/$Report/export-log" @{ format = $Format; parameters = @{ asOf = $or.Today }; rowCount = 3; unitIds = @() } }
    Assert-Equal 200 (& $log $stockOnly 'stock-summary' 'csv').Code 'stock summary csv with reports.stock.export'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where user_id = '$($stockOnly.Id)' and action = 'reports.exported' and entity_id = 'stock-summary';" 'nexora_audit') -eq '1' } 30 'export audited'
    Assert-Equal 200 (& $log $stockOnly 'board-rate-history' 'csv').Code 'board-rate history csv (stock family)'
    Assert-Equal 403 (& $log $stockOnly 'stock-ledger' 'pdf').Code 'pdf without reports.stock.print'
    Assert-Equal 403 (& $log $stockOnly 'karigar-metal' 'csv').Code 'karigar metal csv needs reports.purchases.export'

    $branch = New-InvUser "$($orTag)j" $or.Company 'stockbranch1' @('reports.stock.view', 'reports.purchases.view')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branch.Id)/data-scopes?organizationId=$($or.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $or.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B1 user ($($scope.Body))"
    $s = Wait-OrReport $branch 'stock-summary' "asOf=$($or.Today)" { param($d) $d.meta.branchFiltered } 'branch-filtered stock summary' 30
    Assert-Equal 0 @($s.rows | Where-Object { $_.unitId -and $_.unitId -ne $or.B1 }).Count 'no B2 stock for the B1 user'
    Assert-InvError (Get-OrReport $branch 'stock-summary' "asOf=$($or.Today)&unitIds=$($or.B2)") 403 'data_scope.denied' 'foreign unit in the stock summary'
    Assert-InvError (Get-OrReport $branch 'karigar-metal' "asOf=$($or.Today)&unitIds=$($or.B2)") 403 'data_scope.denied' 'foreign unit in the karigar balances'
    $k = (Get-OrReport $branch 'karigar-metal' "asOf=$($or.Today)").Json.data
    Assert-Equal "$(Format-OrWeight (Get-OrPurchasingBalance $or.B1).Split('|')[0])" (Format-OrWeight @($k.rows | Where-Object { $_.partyId -eq $or.K1 -and $_.metalId -eq $or.XAU })[0].fineBalance) 'B1 user: the B1 karigar balance only'

    foreach ($table in 'stock_movements', 'karigar_metal_entries', 'board_rates', 'inventory_metals', 'inventory_purities', 'inventory_categories', 'inventory_locations') {
        foreach ($p in @($orGstinPattern, $orMobile)) {
            Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.$table t where row_to_json(t)::text ~ '$p';") "no GSTIN / mobile in reporting.$table"
        }
    }
    foreach ($q in @(@('stock-summary', "asOf=$($or.Today)"), @('stock-ledger', "$(Get-OrRange)&pageSize=100"), @('karigar-metal', "asOf=$($or.Today)"), @('board-rate-history', "$(Get-OrRange)&metalId=$($or.XAU)"))) {
        $body = (Get-OrReport $or.Ops $q[0] $q[1]).Body
        Assert-True ($body -notmatch $orGstinPattern -and $body -notlike "*$orMobile*") "no GSTIN or mobile in $($q[0])"
    }
}

# ---- OR-09b: fabricated stock row removed by the operational rebuild -------------------------------------------------------------------
Invoke-TestCase 'OR-09b' 'Reconciliation and repair (part b): a fabricated stock movement is reported (OperationalStock) until an operational rebuild removes it; after the rebuild every C12b projection equals its owner and the run is Matched' {
    $fake = [guid]::NewGuid().ToString()
    Invoke-Sql "insert into reporting.stock_movements select (jsonb_populate_record(null::reporting.stock_movements, to_jsonb(m) || jsonb_build_object('movement_id', '$fake', 'document_id', '$([guid]::NewGuid())', 'document_number', 'RT-FAKE-$orTag'))).* from reporting.stock_movements m where m.organization_id = '$($or.Company)' order by m.applied_at limit 1;" -Database $orDb | Out-Null
    Assert-Equal '1' (Get-OrScalar "select count(*) from reporting.stock_movements where movement_id = '$fake';") 'fabricated movement inserted'
    $drift = Invoke-OrReconcile
    Assert-Equal 'Drift' "$($drift.run.status)" 'fabricated movement reported'
    Assert-True (@($drift.differences.items | Where-Object kind -eq 'OperationalStock').Count -ge 1) 'as an OperationalStock difference'
    $r = Invoke-InvAs $or.Admin POST "$orApi/projections/operational-rebuild" @{ reason = 'RT OR fabricated stock movement removed by a rebuild' }
    Assert-Equal 202 $r.Code "operational rebuild requested ($($r.Body))"
    Wait-Until { (Get-OrScalar "select status from reporting.rebuild_runs where organization_id = '$($or.Company)' and kind = 'OperationalRebuild' order by requested_at desc limit 1;") -eq 'Completed' } 180 'rebuild completed'
    Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.stock_movements where movement_id = '$fake';") 'the rebuild removed the fabricated movement'
    Wait-OrMovementsProjected 'after the rebuild'
    Assert-Equal (Get-InvScalar "select count(*) from inventory.board_rates where organization_id = '$($or.Company)' and status = 'Active';") (Get-OrScalar "select count(*) from reporting.board_rates where organization_id = '$($or.Company)';") 'rates after the rebuild'
    Assert-Equal (Get-SqlScalar "select count(*) from purchasing.karigar_metal_ledger where organization_id = '$($or.Company)';" 'nexora_purchasing') (Get-OrScalar "select count(*) from reporting.karigar_metal_entries where organization_id = '$($or.Company)';") 'karigar entries after the rebuild'
    Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'Matched after the rebuild'
}

Invoke-TestCase 'OR-18' 'Reconciliation failure handling (C13, E-C13-3): an error other than an unavailable dependency (the board-rate projection table renamed by test SQL) ends the run Failed with reconciliation.unexpected_error, not Running; after the restore the next run is Matched' {
    Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'Matched before the simulation'
    # Test simulation (C13 plan E-C13-3): the table read by the BoardRate comparison is renamed for the duration of one run and restored in finally.
    Invoke-Sql 'alter table reporting.board_rates rename to board_rates_rt_hold;' -Database $orDb | Out-Null
    try {
        $r = Invoke-InvAs $or.Admin POST "$orApi/projections/reconcile"
        Assert-Equal 202 $r.Code "reconcile requested ($($r.Body))"
        $id = $r.Json.data.runId
        Wait-Until { (Get-OrScalar "select status from reporting.reconciliation_runs where id = '$id';") -ne 'Running' } 120 'run left Running'
        Assert-Equal 'Failed' (Get-OrScalar "select status from reporting.reconciliation_runs where id = '$id';") 'the run failed'
        $message = Get-OrScalar "select message from reporting.reconciliation_runs where id = '$id';"
        Assert-True ($message -like 'reconciliation.unexpected_error:*') "reason code recorded ($message)"
        Assert-Equal '0' (Get-OrScalar "select count(*) from reporting.reconciliation_differences where run_id = '$id';") 'no difference recorded'
    }
    finally {
        Invoke-Sql 'alter table reporting.board_rates_rt_hold rename to board_rates;' -Database $orDb | Out-Null
    }
    Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'the next run is accepted and Matched'
}

# ---- OR-10 (part a): Sales outage ----------------------------------------------------------------------------------------------
if ($IncludeOutageTests) {
    Invoke-TestCase 'OR-10' 'Outage (part a): Sales stopped -> the loaded company keeps answering; a new company stays Loading with 503 and loads after Sales is back; the reconciliation fails without drift' {
        $n = New-InvCompany "RT-ORN-$orTag" "RT op reports outage $orTag"
        $nViewer = New-InvUser "$($orTag)n" $n.Company 'viewer' @('reports.sales.view', 'reports.projection.view', 'reports.projection.rebuild')
        $nAdmin = New-InvUser "$($orTag)na" $n.Company 'admin' @('accounts.coa.apply-template', 'accounts.coa.view')
        # Reporting tracks a company from its first chart / calendar / party event (as in OR-01); retried until Accounting Configuration knows N.
        Wait-Until { (Invoke-InvAs $nAdmin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IND-AS' }).Code -eq 200 } 60 'chart STANDARD-IND-AS for N'
        Wait-Until { (Get-OrScalar "select count(*) from reporting.reporting_companies where organization_id = '$($n.Company)';") -eq '1' } 60 'company N known to Reporting'
        try {
            Stop-TestService $script:salesService
            Wait-Until { -not (Test-NexoraPortInUse 7241) } 30 'Sales stopped'
            Assert-Equal 200 (Get-OrReport $or.Viewer 'sales-register' (Get-OrRange)).Code 'the loaded company keeps answering'
            Assert-Equal 503 (Get-OrReport $nViewer 'sales-register' (Get-OrRange)).Code 'a new company answers 503'
            Start-Sleep -Seconds 12
            Assert-Equal 'Loading' (Get-OrOperationalStatus $n.Company) 'company N stays Loading while Sales is down'
            Assert-True ([int](Get-OrScalar "select count(*) from reporting.rebuild_runs where organization_id = '$($n.Company)' and kind = 'OperationalLoad' and status = 'Failed';") -ge 1) 'failed load runs while Sales is down'
            Assert-Equal 503 (Get-OrReport $nViewer 'sales-register' (Get-OrRange)).Code 'still 503'
            $rec = Invoke-OrReconcile
            Assert-Equal 'Failed|0' "$($rec.run.status)|$(@($rec.differences.items).Count)" 'reconciliation Failed without drift'
        }
        finally {
            if (-not (Test-NexoraPortInUse 7241)) {
                $script:salesService = Start-TestService 'sales' $SalesProject 7241 $testRetries
                Wait-Until { (Invoke-Api GET "http://localhost:7241/health/ready" -NoAuth).Code -eq 200 } 90 'Sales ready'
            }
        }
        Wait-OrReport $nViewer 'sales-register' (Get-OrRange) { param($d) $d.meta.operationalStatus -eq 'Live' } 'company N loads after Sales is back' 120 | Out-Null
        Assert-Equal 'Live' (Get-OrOperationalStatus $n.Company) 'company N Live'
        Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'reconciliation Matched after the restart'
    }

    # ---- OR-10 (part b): Inventory outage --------------------------------------------------------------------------------------------
    Invoke-TestCase 'OR-10b' 'Outage (part b): Inventory stopped -> the loaded company keeps answering the stock reports; a new company stays Loading with 503 and loads after Inventory is back; the reconciliation fails without drift' {
        $n = New-InvCompany "RT-ORI-$orTag" "RT op reports inventory outage $orTag"
        $nViewer = New-InvUser "$($orTag)m" $n.Company 'viewer' @('reports.stock.view', 'reports.projection.view')
        $nAdmin = New-InvUser "$($orTag)ma" $n.Company 'admin' @('accounts.coa.apply-template', 'accounts.coa.view')
        Wait-Until { (Invoke-InvAs $nAdmin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IND-AS' }).Code -eq 200 } 60 'chart STANDARD-IND-AS for the company'
        Wait-Until { (Get-OrScalar "select count(*) from reporting.reporting_companies where organization_id = '$($n.Company)';") -eq '1' } 60 'company known to Reporting'
        try {
            Stop-TestService $script:inventoryService
            Wait-Until { -not (Test-NexoraPortInUse 7221) } 30 'Inventory stopped'
            Assert-Equal 200 (Get-OrReport $or.Ops 'stock-summary' "asOf=$($or.Today)").Code 'the loaded company keeps answering'
            Assert-Equal 503 (Get-OrReport $nViewer 'stock-summary' "asOf=$($or.Today)").Code 'a new company answers 503'
            Start-Sleep -Seconds 12
            Assert-Equal 'Loading' (Get-OrOperationalStatus $n.Company) 'the new company stays Loading while Inventory is down'
            Assert-True ([int](Get-OrScalar "select count(*) from reporting.rebuild_runs where organization_id = '$($n.Company)' and kind = 'OperationalLoad' and status = 'Failed';") -ge 1) 'failed load runs while Inventory is down'
            Assert-Equal 503 (Get-OrReport $nViewer 'stock-summary' "asOf=$($or.Today)").Code 'still 503'
            $rec = Invoke-OrReconcile
            Assert-Equal 'Failed|0' "$($rec.run.status)|$(@($rec.differences.items).Count)" 'reconciliation Failed without drift'
        }
        finally {
            if (-not (Test-NexoraPortInUse 7221)) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "http://localhost:7221/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory ready'
            }
        }
        Wait-OrReport $nViewer 'stock-summary' "asOf=$($or.Today)" { param($d) $d.meta.operationalStatus -eq 'Live' } 'the company loads after Inventory is back' 120 | Out-Null
        Assert-Equal 'Live' (Get-OrOperationalStatus $n.Company) 'company Live'
        Assert-Equal 'Matched' "$((Invoke-OrReconcile).run.status)" 'reconciliation Matched after the restart'
    }
}

# ---- OR-FORM: opening an operational report starts the load (OP-R7) --------------------------------------------------------
Invoke-TestCase 'OR-FORM' 'Form: the parameter form of all eight operational reports answers 200; opening the board-rate history of a company without operational data starts its load (the metal list comes from it) and answers operationalStatus; the form becomes Live; a ledger report form has no operationalStatus' {
    $f = New-InvCompany "RT-ORF-$orTag" "RT op reports form $orTag"
    $fViewer = New-InvUser "$($orTag)f" $f.Company 'viewer' @('reports.stock.view', 'reports.sales.view', 'reports.purchases.view', 'reports.gst.view', 'reports.statements.view')
    Wait-Until { (Invoke-InvAs $fViewer GET "$orApi/form?report=trial-balance").Code -eq 200 } 60 'form answers for the new company'
    Assert-True (-not (Invoke-InvAs $fViewer GET "$orApi/form?report=trial-balance").Json.data.operationalStatus) 'ledger form without operationalStatus'
    Assert-Equal 'NotLoaded' (Get-OrOperationalStatus $f.Company) 'a ledger form does not start the operational load'
    $form = Invoke-InvAs $fViewer GET "$orApi/form?report=board-rate-history"
    Assert-Equal '200|Loading' "$($form.Code)|$($form.Json.data.operationalStatus)" 'the first form request starts the load'
    Wait-Until { (Invoke-InvAs $fViewer GET "$orApi/form?report=board-rate-history").Json.data.operationalStatus -eq 'Live' } 60 'the form becomes Live without a report request'
    foreach ($report in 'sales-register', 'purchase-register', 'gst-summary', 'order-book', 'stock-summary', 'stock-ledger', 'karigar-metal', 'board-rate-history') {
        $answer = Invoke-InvAs $fViewer GET "$orApi/form?report=$report"
        Assert-Equal '200|Live' "$($answer.Code)|$($answer.Json.data.operationalStatus)" "form of $report"
    }
    foreach ($q in "sales-register?from=$($or.Today)&to=$($or.Today)", "purchase-register?from=$($or.Today)&to=$($or.Today)", "gst-summary?from=$($or.Today)&to=$($or.Today)", "order-book?asOf=$($or.Today)",
        "stock-summary?asOf=$($or.Today)", "stock-ledger?from=$($or.Today)&to=$($or.Today)", "karigar-metal?asOf=$($or.Today)") {
        Assert-Equal 200 (Invoke-InvAs $fViewer GET "$orApi/$q").Code "$q of a company without data"
    }
}
