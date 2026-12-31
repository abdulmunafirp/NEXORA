<#
.SYNOPSIS
    Sales order runtime tests (Phase 4, Sprints 21 / 22, C8a / C8b). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    SO-00..SO-07 (SalesOrders.md s6, Phase4_C8_Task_Plan.md s5): schema and set-up of the Sales service (ports 7241 / 7242); the price
    engine through POST /sales/price/preview (SI-CALC-01 = 1,83,664.66, inter-state IGST, making Fixed / PercentOfMetal, midpoint
    rounding, rate.missing, validation); drafts (customer and karigar rules, dates, category defaults, the pricing override, update and
    cancel, estimate = preview with WO-1 = 6,42,593.32); confirmation of rate-fixed orders (gapless SO numbers, Inventory rate locks
    with the tolerance, a later board rate leaves the order unchanged, booking date = today); unfixed and repair orders, frozen terms,
    reschedule, mark ready and the guard triggers; design photos through the Document service (owner type sales.order-line);
    permissions, branch scope, GSTIN masking and export; and with -IncludeOutageTests the Inventory and Accounting Configuration outages.

    SO-08..SO-12 (C8b): booking advances AR/… and their journals and Advance open items; the job order drafted in Purchasing for a
    karigar order (InProduction / Ready from its answers, refusal and retry); stock reservation by tag (Inventory reservation and
    release); cancellation without and with an advance (refund / forfeit split, Workflow approve / reject, SALES_ORDER_CANCELLED
    settling the advances, job order cancelled or kept); and with -IncludeOutageTests the Accounting Engine and Purchasing outages.

    One company with branches B1 / B2 (Kerala 32, the company's registration) and B3 (Karnataka 29) runs the whole story, so the
    tests run in order. GSTINs are generated per run with a valid check character and never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')
Add-Type -AssemblyName System.Net.Http

$soTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$so = @{}
$soApi = "$GatewayUrl/api/v1/sales"
$soDb = 'nexora_sales'
$soAcctDb = 'nexora_acct_config'
$soNow = (Get-Date).ToUniversalTime()
$soFyStart = if ($soNow.Month -ge 4) { $soNow.Year } else { $soNow.Year - 1 }
$soFy = '{0:00}-{1:00}' -f ($soFyStart % 100), (($soFyStart + 1) % 100)
$soPng = [byte[]](@(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A) + @(0) * 56)
$soOrderKeys = 'sales.order.advance,sales.order.cancel,sales.order.confirm,sales.order.create,sales.order.edit,sales.order.export,sales.order.override-pricing,sales.order.print,sales.order.view'

function Get-SoScalar([string] $Sql) { Get-SqlScalar $Sql $soDb }

function Invoke-SoAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$soApi/$Path" $Body }

function Get-SoAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($so.Company)' and code = '$Code';" $soAcctDb }

# A date as yyyy-MM-dd (PowerShell 7 turns ISO strings of a JSON answer into DateTime).
function Format-SoDate($Value) { if ($Value -is [DateTime]) { $Value.ToString('yyyy-MM-dd') } else { "$Value" } }

function Add-SoDays([string] $Date, [int] $Days) { [DateTime]::ParseExact($Date, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays($Days).ToString('yyyy-MM-dd') }

function New-SoGstin([string] $State, [int] $N) {
    $letters = ($soTag.ToUpper() -replace '[^A-Z]', '') + 'KLMNOPQR'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (4000 + $N * 23))S"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

# An order line; $Values sets the fields used (empty making / wastage / karat take the category's defaults).
function New-SoLine([hashtable] $Values) {
    $line = [ordered]@{ id = $null; description = $null; categoryId = $null; purityId = $null; estGrossWeight = $null; estNetWeight = $null; pieces = $null
        makingValue = $null; wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

# An order of branch B1, booked today, rate fixed, promised in 30 days; $Values replaces header fields.
function New-SoOrder([string] $Customer, $Lines, [hashtable] $Values = @{}) {
    $order = [ordered]@{ unitId = $so.B1; customerId = $Customer; orderType = 'Custom'; bookingDate = $so.Today; promisedDate = (Add-SoDays $so.Today 30)
        karigarId = $null; rateOption = 'Fixed'; note = $null; lines = @($Lines) }
    foreach ($k in $Values.Keys) { $order[$k] = $Values[$k] }
    $order
}

# The WO-1 line (SalesOrders.md s1.5): 22K necklace, gross 42.5 g, net 40.000 g, 1 piece, stones 25,000.
function New-SoWo1Line { New-SoLine @{ categoryId = $so.NECKLACE; estGrossWeight = 42.5; estNetWeight = 40; pieces = 1; estStoneValue = 25000; stoneDetails = 'RT rubies'; designRef = 'D-101' } }

function Get-SoOrder([string] $Id) {
    $r = Invoke-SoAs $so.Admin GET "orders/$Id"
    Assert-Equal 200 $r.Code "order $Id ($($r.Body))"
    $r.Json.data
}

function New-SoDraft($User, $Order) {
    $r = Invoke-SoAs $User POST 'orders' $Order
    Assert-Equal 201 $r.Code "draft ($($r.Body))"
    $r.Json.data
}

function Invoke-SoConfirm($User, [string] $Id) { Invoke-SoAs $User POST "orders/$Id/confirm" @{ rowVersion = (Get-SoOrder $Id).rowVersion } }

function Get-SoNumberCount { [int](Get-SoScalar "select count(*) from sales.sales_orders where organization_id = '$($so.Company)' and number is not null;") }

# Changes a template category of the company (the defaults the price engine reads).
function Set-SoCategory([string] $Code, [hashtable] $Changes) {
    Wait-Until {
        $c = @((Invoke-InvAs $so.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $Code)[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder }
        foreach ($k in $Changes.Keys) { $body[$k] = $Changes[$k] }
        (Invoke-InvAs $so.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200
    } 30 "category $Code"
}

function Set-SoBoardRate([decimal] $Rate24) {
    $r = Invoke-InvAs $so.Admin POST "$InvApi/board-rates" @{ metalId = $so.XAU; effectiveAt = $null; entries = @(@{ purityId = $so.P24; ratePerGram = $Rate24 }); note = "RT SO $Rate24" }
    Assert-Equal 201 $r.Code "board rate 24K $Rate24 ($($r.Body))"
}

function Send-SoUpload($User, [string] $LineId, [string] $Name = 'design.png') {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $User.Token)
        $form = New-Object System.Net.Http.MultipartFormDataContent
        $form.Add((New-Object System.Net.Http.StringContent('sales.order-line')), 'ownerType')
        $form.Add((New-Object System.Net.Http.StringContent($LineId)), 'ownerId')
        $form.Add((New-Object System.Net.Http.ByteArrayContent(, $soPng)), 'file', $Name)
        $response = $client.PostAsync("$GatewayUrl/api/v1/documents", $form).Result
        $body = $response.Content.ReadAsStringAsync().Result
        $json = $null; try { $json = $body | ConvertFrom-Json } catch { }
        [pscustomobject]@{ Code = [int]$response.StatusCode; Body = $body; Json = $json }
    }
    finally { $client.Dispose() }
}

function Get-SoDownloadCode($User, [string] $DocumentId) {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $User.Token)
        [int]$client.GetAsync("$GatewayUrl/api/v1/documents/$DocumentId/content").Result.StatusCode
    }
    finally { $client.Dispose() }
}

function Get-SoPhotoCount([string] $LineId) { Get-SoScalar "select photo_count from sales.sales_order_lines where id = '$LineId';" }

$so += New-InvCompany "RT-SO-$soTag" "RT sales $soTag" @('B1', 'B2', 'B3')

Invoke-TestCase 'SO-00' 'Schema and set-up: tables, checks, indexes, guard triggers, runtime grants; sales.order.* keys, five settings and the menu; Document owner prefix sales.; company with B1 / B2 (Kerala) and B3 (Karnataka), registration, categories, board rate, customers, karigars, users' {
    Assert-Equal 200 (Invoke-Api GET "$SalesUrl/health/ready" -NoAuth).Code 'Sales readiness'
    # C9a adds sales_invoices, sales_invoice_lines and sales_invoice_tenders (SalesInvoices.Tests.ps1 SI-00); C10a the customer receipt and refund tables (CustomerReceipts.Tests.ps1 CR-00); C10b the sales return tables (SalesReturns.Tests.ps1 SR-00); C14a the old-gold receipt and customer metal tables (OldGold.Tests.ps1 OG-00); C14b the old-gold return tables (OG-00).
    Assert-Equal 'customer_metal_balances,customer_metal_ledger,customer_receipt_allocations,customer_receipts,customer_refund_allocations,customer_refunds,document_sequences,old_gold_receipt_lines,old_gold_receipts,old_gold_return_lines,old_gold_returns,organizations,processed_integration_events,sales_accounting_events,sales_invoice_lines,sales_invoice_tenders,sales_invoices,sales_order_advances,sales_order_lines,sales_order_rate_locks,sales_orders,sales_return_lines,sales_return_tenders,sales_returns' `
        ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'sales' order by table_name;" -Scalar -Database $soDb) -join ',') 'sales tables'
    Assert-Equal '3' (Get-SoScalar "select count(*) from pg_indexes where schemaname = 'sales' and indexname in ('ux_sales_orders_number','ux_sales_order_rate_locks_purity','ux_sales_order_advances_number');") 'unique indexes'
    Assert-Equal '1' (Get-SoScalar "select count(*) from pg_constraint where conname = 'ux_sales_order_lines_no' and condeferrable;") 'deferrable line-number constraint'
    Assert-Equal '3' (Get-SoScalar "select count(distinct tgname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'sales' and not t.tgisinternal and c.relname in ('sales_orders','sales_order_lines','sales_order_advances');") 'guard triggers'
    Assert-True ([int](Get-SoScalar "select count(*) from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'sales' and c.contype = 'c';") -ge 5) 'check constraints'
    Assert-Equal 'false|true|false|false|false|false' (Get-SoScalar "select has_table_privilege('nexora_sales_app','sales.sales_orders','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_order_lines','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_order_rate_locks','UPDATE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_order_rate_locks','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_order_advances','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_accounting_events','DELETE');") 'runtime grants (DELETE only on draft lines; locks, advances and accounting events never removed)'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'sales.order.%' and owner_service = 'nexora-sales' and active;" 'nexora_useradmin') -eq $soOrderKeys } 60 'nine sales.order.* permissions (C9b: print)'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-sales' and key in ('numbering.sales-order.format','numbering.sales-advance.format','sales.order.suggested-advance-percent','sales.order.rate-lock-tolerance-percent','sales.invoice.round-off') and active;" 'nexora_config') -eq '5' } 60 'five settings registered'
    Assert-Equal 'Sales|Orders|/sales/orders|sales.order.view' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route||'|'||coalesce(i.permission_key,'') from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'sales.orders';" 'nexora_useradmin') 'menu Sales -> Orders'
    Wait-Until { (Get-SoScalar "select count(*) from sales.organizations where id in ('$($so.Company)','$($so.B1)','$($so.B2)','$($so.B3)');") -eq '4' } 60 'units known to Sales'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($so.Company)','$($so.B1)','$($so.B3)');") -eq '3' } 60 'units known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.organizations where id in ('$($so.Company)','$($so.B3)');" $soAcctDb) -eq '2' } 60 'units known to Accounting Configuration'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.tax.view', 'accounts.tax.configure',
        'inventory.master.view', 'inventory.master.configure', 'inventory.rate.view', 'inventory.rate.configure', 'config.setting.view', 'config.setting.configure')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.party.deactivate'))
    $orders = @('sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm', 'sales.order.export', 'sales.order.override-pricing')
    $so.Admin = New-InvUser $soTag $so.Company 'admin' ($setup + $parties + $orders)
    $so.Clerk = New-InvUser $soTag $so.Company 'clerk' @('sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm')
    $so.Viewer = New-InvUser $soTag $so.Company 'viewer' @('sales.order.view')
    $so.Outsider = New-InvUser $soTag $so.Company 'outsider' @('inventory.master.view')
    $so.B3User = New-InvUser $soTag $so.Company 'branch3' @('sales.order.view', 'sales.order.create', 'sales.order.edit')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($so.B3User.Id)/data-scopes?organizationId=$($so.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $so.B3; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B3 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $so.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $so.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$soFyStart"; startDate = "$soFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $so.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $so.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }

    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $so.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $codes = @((Invoke-InvAs $so.Admin GET "$tax/codes").Json.data)
    $so.GST3 = @($codes | Where-Object code -eq 'GST3')[0].id
    $so.GST18 = @($codes | Where-Object code -eq 'GST18')[0].id
    foreach ($reg in @(@($so.Company, '32', 1), @($so.B3, '29', 2))) {
        $r = Invoke-InvAs $so.Admin POST "$tax/registrations" @{ unitId = $reg[0]; gstin = (New-SoGstin $reg[1] $reg[2]); registrationType = 'Regular'; legalName = "RT sales $soTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
        Assert-Equal 201 $r.Code "registration $($reg[1]) ($($r.Body))"
    }

    Assert-Equal 200 (Invoke-InvAs $so.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($c in 'NECKLACE', 'CHAIN', 'RING', 'BANGLE', 'EARRING', 'SILVER', 'REPAIR') { $so[$c] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($so.Company)' and code = '$c';" }
    $so.P22 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($so.Company)' and m.code = 'XAU' and p.code = '22K';"
    $so.P24 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($so.Company)' and m.code = 'XAU' and p.code = '24K';"
    $so.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($so.Company)' and code = 'XAU';"
    # SI-CALC-01 needs making 450 / g and wastage 5 % (BANGLE); WO-1 keeps the template necklace (650 / g, 8 %, hallmark 45).
    Set-SoCategory 'NECKLACE' @{ taxCodeId = $so.GST3 }
    Set-SoCategory 'CHAIN' @{ taxCodeId = $so.GST3 }
    Set-SoCategory 'BANGLE' @{ makingBasis = 'PerGram'; makingValue = 450; wastagePercent = 5; hallmarkCharge = 45; taxCodeId = $so.GST3 }
    Set-SoCategory 'RING' @{ makingBasis = 'Fixed'; makingValue = 1500; taxCodeId = $so.GST3 }
    Set-SoCategory 'EARRING' @{ makingBasis = 'PercentOfMetal'; makingValue = 12; taxCodeId = $so.GST3 }
    Set-SoCategory 'SILVER' @{ taxCodeId = $so.GST3 }
    Set-SoCategory 'REPAIR' @{ taxCodeId = $so.GST18 }
    Set-SoBoardRate 14462

    $receivable = Get-SoAccount '1121'; $payable = Get-SoAccount '2111'
    Assert-True ([bool]$receivable -and [bool]$payable) 'standard chart accounts found'
    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 9'; city = 'Bengaluru'; region = 'Karnataka'; postalCode = '560001'; countryCode = 'IN' })
    $customers = @(
        @{ key = 'C1'; body = @{ partyType = 'Customer'; receivableAccountId = $receivable } },
        @{ key = 'C2'; body = @{ partyType = 'Customer'; registrationType = 'Registered'; gstin = (New-SoGstin '29' 11); stateCode = $null; receivableAccountId = $receivable; addresses = $address } },
        @{ key = 'C3'; body = @{ partyType = 'Customer'; receivableAccountId = $receivable } })
    foreach ($c in $customers) {
        $body = $c.body; $body.code = "$($c.key)-$soTag"; $body.name = "RT customer $($c.key) $soTag"
        $r = New-RtParty $so.Admin $body
        Assert-Equal 201 $r.Code "customer $($c.key) ($($r.Body))"
        $so[$c.key] = $r.Json.data.id
        $so["$($c.key)Version"] = $r.Json.data.rowVersion
    }
    $d = Invoke-RtPartyApi $so.Admin POST "$GatewayUrl/api/v1/parties/$($so.C3)/deactivate" @{ rowVersion = $so.C3Version }
    Assert-Equal 200 $d.Code "C3 deactivated ($($d.Body))"
    $walkIn = Invoke-RtPartyApi $so.Admin POST "$GatewayUrl/api/v1/parties/walk-in" @{ unitId = $null; receivableAccountId = $receivable }
    Assert-Equal 201 $walkIn.Code "walk-in customer ($($walkIn.Body))"
    $so.WalkIn = $walkIn.Json.data.id
    foreach ($k in @(@('K1', 'JobWorker'), @('S1', 'Trade'))) {
        $r = New-RtParty $so.Admin @{ code = "$($k[0])-$soTag"; name = "RT supplier $($k[0]) $soTag"; partyType = 'Supplier'; supplierType = $k[1]; payableAccountId = $payable }
        Assert-Equal 201 $r.Code "supplier $($k[0]) ($($r.Body))"
        $so[$k[0]] = $r.Json.data.id
    }

    $options = Invoke-SoAs $so.Viewer GET 'form/options'
    Assert-Equal 200 $options.Code "form options ($($options.Body))"
    $so.Today = Format-SoDate $options.Json.data.today
    # Rates are not carried forward (BR-04): the drafts booked one and two days ago need a 22K rate on those days. History rows are
    # inserted as BR-03 does (board_rates is append-only); 05:00 UTC lies inside the local day of the company's time zone.
    foreach ($days in 1, 2) {
        $day = Add-SoDays $so.Today (-$days)
        Invoke-Sql "insert into inventory.board_rates (id, organization_id, metal_id, purity_id, rate_per_gram, rate_date, effective_at, source, basis_rate_id, entry_id, status, note, created_at, created_by) values (gen_random_uuid(), '$($so.Company)', '$($so.XAU)', '$($so.P22)', 13260, '$day', '$($day)T05:00:00Z', 'Manual', null, gen_random_uuid(), 'Active', 'RT SO history', now(), 'rt-so00');" -Database $InvDb | Out-Null
    }
    Assert-Equal '25|10' "$(Format-InvNumber $options.Json.data.suggestedAdvancePercent)|$(Format-InvNumber $options.Json.data.rateLockTolerancePercent)" 'settings defaults in the form options'
    Assert-True (@($options.Json.data.categories | Where-Object id -eq $so.NECKLACE).Count -eq 1) 'categories in the form options'
    Wait-Until { (Format-InvNumber @((Invoke-SoAs $so.Viewer GET 'form/rates').Json.data | Where-Object purityId -eq $so.P22)[0].ratePerGram) -eq '13260' } 30 '22K at 13,260 for Sales'
    Assert-Equal 404 (Invoke-InvAs $so.Admin GET "$GatewayUrl/api/v1/documents?ownerType=unknown.order-line&ownerId=$([guid]::NewGuid())").Code 'unknown owner prefix'
}

Invoke-TestCase 'SO-01' 'Price engine: SI-CALC-01 = 1,83,664.66 (in-state CGST = SGST), inter-state IGST 5,349.46; making Fixed / PercentOfMetal; midpoint rounding; rate.missing 422; validation 400' {
    $siCalc = @((New-SoLine @{ categoryId = $so.BANGLE; purityId = $so.P22; estNetWeight = 12.4; pieces = 2 }))
    $p = Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; customerId = $so.C1; date = $null; orderId = $null; lines = $siCalc }
    Assert-Equal 200 $p.Code "preview ($($p.Body))"
    $l = $p.Json.data.lines[0]
    Assert-Equal '11.358|13260|164424|8221.2|5580|90|178315.2' "$(Format-InvNumber $l.fineWeight)|$(Format-InvNumber $l.ratePerGram)|$(Format-InvNumber $l.metalValue)|$(Format-InvNumber $l.valueAddition)|$(Format-InvNumber $l.making)|$(Format-InvNumber $l.hallmarking)|$(Format-InvNumber $l.lineValue)" 'SI-CALC-01 line'
    $t = $p.Json.data
    Assert-Equal 'False|178315.2|2674.73|2674.73|0|183664.66' "$($t.interState)|$(Format-InvNumber $t.taxable)|$(Format-InvNumber $t.cgst)|$(Format-InvNumber $t.sgst)|$(Format-InvNumber $t.igst)|$(Format-InvNumber $t.total)" 'SI-CALC-01 total 1,83,664.66'
    Assert-Equal '45916.17' (Format-InvNumber $t.suggestedAdvance) 'suggested advance 25 %'
    $i = (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; customerId = $so.C2; lines = $siCalc }).Json.data
    Assert-Equal 'True|0|0|5349.46|183664.66' "$($i.interState)|$(Format-InvNumber $i.cgst)|$(Format-InvNumber $i.sgst)|$(Format-InvNumber $i.igst)|$(Format-InvNumber $i.total)" 'inter-state IGST 5,349.46'

    $bases = (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; lines = @(
                (New-SoLine @{ categoryId = $so.RING; estNetWeight = 5; pieces = 2 }),
                (New-SoLine @{ categoryId = $so.EARRING; estNetWeight = 3.333 }),
                (New-SoLine @{ categoryId = $so.CHAIN; estNetWeight = 2.125; wastagePercent = 3 })) }).Json.data.lines
    Assert-Equal 'Fixed|66300|3000|90' "$($bases[0].makingBasis)|$(Format-InvNumber $bases[0].metalValue)|$(Format-InvNumber $bases[0].making)|$(Format-InvNumber $bases[0].hallmarking)" 'making Fixed 1,500 x 2 pieces'
    Assert-Equal 'PercentOfMetal|44195.58|5303.47' "$($bases[1].makingBasis)|$(Format-InvNumber $bases[1].metalValue)|$(Format-InvNumber $bases[1].making)" 'making 12 % of the metal value'
    Assert-Equal '1.947|28177.5|845.33' "$(Format-InvNumber $bases[2].fineWeight)|$(Format-InvNumber $bases[2].metalValue)|$(Format-InvNumber $bases[2].valueAddition)" 'midpoint away from zero (1.9465 g, 845.325)'

    Assert-InvError (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; lines = @((New-SoLine @{ categoryId = $so.SILVER; estNetWeight = 10 })) }) 422 'rate.missing' 'silver without a board rate'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $null; lines = $siCalc }) 400 'sales.unit_invalid' 'no branch'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; lines = @((New-SoLine @{ estNetWeight = 1 })) }) 400 'sales.order.line_invalid' 'line without category'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; lines = @((New-SoLine @{ categoryId = $so.BANGLE; estNetWeight = 1.2345 })) }) 400 'sales.order.line_invalid' 'four weight decimals'
    Assert-Equal 403 (Invoke-SoAs $so.Viewer POST 'price/preview' @{ unitId = $so.B1; lines = $siCalc }).Code 'preview needs create or edit'
}

Invoke-TestCase 'SO-02' 'Drafts: customer rules (walk-in, supplier-only, inactive), dates, karigar rules, type, net <= gross, category defaults, override 403 / allowed and audited, update / stale row version, cancel with a reason, estimate = preview (WO-1 6,42,593.32)' {
    $line = @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 10 }))
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.WalkIn $line)) 400 'sales.customer_invalid' 'walk-in customer'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.S1 $line)) 400 'sales.customer_invalid' 'supplier only'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C3 $line)) 400 'sales.customer_invalid' 'inactive customer'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 $line @{ promisedDate = (Add-SoDays $so.Today -1) })) 400 'sales.order.dates_invalid' 'promised before booking'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 $line @{ bookingDate = (Add-SoDays $so.Today 1); promisedDate = (Add-SoDays $so.Today 5) })) 400 'sales.order.dates_invalid' 'booking in the future'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 $line @{ karigarId = $so.S1 })) 400 'sales.karigar_invalid' 'trade supplier as karigar'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 $line @{ karigarId = $so.C2 })) 400 'sales.karigar_invalid' 'customer as karigar'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.REPAIR; serviceCharge = 500 })) @{ orderType = 'Repair'; karigarId = $so.K1 })) 400 'sales.karigar_invalid' 'karigar on a repair'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 $line @{ orderType = 'StockReservation' })) 400 'sales.order.line_invalid' 'a stock reservation line names a tag'
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estGrossWeight = 9; estNetWeight = 10 })))) 400 'sales.order.line_invalid' 'net above gross'

    $d = New-SoDraft $so.Clerk (New-SoOrder $so.C1 $line)
    $l = $d.lines[0]
    Assert-Equal 'Draft|PerGram|650|650|8|8|22K|False|Necklaces' "$($d.status)|$($l.makingBasis)|$(Format-InvNumber $l.makingValue)|$(Format-InvNumber $l.defaultMakingValue)|$(Format-InvNumber $l.wastagePercent)|$(Format-InvNumber $l.defaultWastagePercent)|$($l.purityCode)|$($l.pricingOverridden)|$($l.description)" 'category defaults'
    Assert-True ($null -eq $d.number -and $d.draftRef) 'no number on a draft, a draft reference'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($d.id)' and action = 'sales.order.created';" 'nexora_audit') -eq '1' } 30 'draft audited'

    $override = @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 10; makingValue = 600 }))
    Assert-InvError (Invoke-SoAs $so.Clerk POST 'orders' (New-SoOrder $so.C1 $override)) 403 'sales.pricing_override_denied' 'override without the key'
    $o = New-SoDraft $so.Admin (New-SoOrder $so.C1 $override)
    Assert-Equal 'True|600' "$($o.lines[0].pricingOverridden)|$(Format-InvNumber $o.lines[0].makingValue)" 'override with sales.order.override-pricing'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($o.id)' and action = 'sales.order.created' and lower(new_values::text) like '%pricingoverridden`": true%';" 'nexora_audit') -eq '1' } 30 'override visible in the audit'
    Assert-InvError (Invoke-SoAs $so.Clerk PUT "orders/$($o.id)" @{ order = (New-SoOrder $so.C1 @((New-SoLine @{ id = $o.lines[0].id; categoryId = $so.NECKLACE; estNetWeight = 10; makingValue = 620 }))); rowVersion = $o.rowVersion }) 403 'sales.pricing_override_denied' 'clerk changes an overridden value only with the key'
    Assert-Equal 400 (Invoke-SoAs $so.Clerk POST "orders/$($o.id)/cancel" @{ reason = ''; rowVersion = $o.rowVersion }).Code 'cancel needs a reason'
    $c = Invoke-SoAs $so.Clerk POST "orders/$($o.id)/cancel" @{ reason = 'RT customer changed mind'; rowVersion = $o.rowVersion }
    Assert-Equal '200|Cancelled|RT customer changed mind' "$($c.Code)|$($c.Json.data.status)|$($c.Json.data.cancelReason)" "draft cancelled ($($c.Body))"
    Assert-InvError (Invoke-SoAs $so.Clerk POST "orders/$($o.id)/cancel" @{ reason = 'RT again'; rowVersion = $c.Json.data.rowVersion }) 409 'sales.status_invalid' 'cancel twice'

    $wo1 = New-SoOrder $so.C1 @(New-SoWo1Line) @{ karigarId = $so.K1; note = 'RT WO-1' }
    $w = New-SoDraft $so.Clerk $wo1
    Assert-Equal '623877|642593.32|160648.33|False' "$(Format-InvNumber $w.estTaxable)|$(Format-InvNumber $w.estTotal)|$(Format-InvNumber $w.suggestedAdvance)|$($w.interState)" 'WO-1 estimate 6,42,593.32, suggested 1,60,648.33'
    $p = (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; customerId = $so.C1; lines = @(New-SoWo1Line) }).Json.data
    Assert-Equal "$(Format-InvNumber $w.estTotal)|$(Format-InvNumber $w.suggestedAdvance)" "$(Format-InvNumber $p.total)|$(Format-InvNumber $p.suggestedAdvance)" 'estimate = preview'
    $wo1.note = 'RT WO-1 changed'
    $wo1.lines = @((New-SoWo1Line)); $wo1.lines[0].id = $w.lines[0].id
    $u = Invoke-SoAs $so.Clerk PUT "orders/$($w.id)" @{ order = $wo1; rowVersion = $w.rowVersion }
    Assert-Equal '200|RT WO-1 changed' "$($u.Code)|$($u.Json.data.note)" "draft updated ($($u.Body))"
    Assert-Equal $w.lines[0].id $u.Json.data.lines[0].id 'line id kept'
    Assert-Equal 409 (Invoke-SoAs $so.Clerk PUT "orders/$($w.id)" @{ order = $wo1; rowVersion = $w.rowVersion }).Code 'stale row version'
    # AB-C9a-13 (fixed in C9b): a save that changes only a line still gives the order a new row version, so the version before it is stale.
    $lineOnly = New-SoOrder $so.C1 @(New-SoWo1Line) @{ karigarId = $so.K1; note = 'RT WO-1 changed' }
    $lineOnly.lines[0].id = $w.lines[0].id
    $lineOnly.lines[0].stoneDetails = 'RT rubies and pearls'
    $l = Invoke-SoAs $so.Clerk PUT "orders/$($w.id)" @{ order = $lineOnly; rowVersion = $u.Json.data.rowVersion }
    Assert-Equal '200|RT rubies and pearls' "$($l.Code)|$($l.Json.data.lines[0].stoneDetails)" "lines-only save ($($l.Body))"
    Assert-True ($l.Json.data.rowVersion -ne $u.Json.data.rowVersion) 'a lines-only save gives the order a new row version'
    Assert-InvError (Invoke-SoAs $so.Clerk PUT "orders/$($w.id)" @{ order = $lineOnly; rowVersion = $u.Json.data.rowVersion }) 409 'concurrency_conflict' 'the version before the lines-only save is refused'
    $so.Wo1 = $w.id
    $so.Wo1Line = $w.lines[0].id
}

Invoke-TestCase 'SO-03' 'Confirm rate-fixed: SO number gapless, Inventory lock per purity (owner sales.order) at 13,260, locked net 44.000 g; a later board rate leaves the order unchanged; booking date not today refused; confirm twice 409' {
    $before = Get-SoNumberCount
    $old = New-SoDraft $so.Clerk (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 5 })) @{ bookingDate = (Add-SoDays $so.Today -1) })
    Assert-InvError (Invoke-SoConfirm $so.Clerk $old.id) 400 'sales.order.lock_date' 'rate fixed booked yesterday'
    Assert-Equal "Draft|$before" "$((Get-SoOrder $old.id).status)|$(Get-SoNumberCount)" 'nothing numbered'
    Assert-Equal 403 (Invoke-SoConfirm $so.Viewer $so.Wo1).Code 'viewer cannot confirm'

    $c = Invoke-SoConfirm $so.Clerk $so.Wo1
    Assert-Equal 200 $c.Code "WO-1 confirmed ($($c.Body))"
    $o = $c.Json.data
    Assert-Equal ('Confirmed|SO/{0}/{1:0000}' -f $soFy, ($before + 1)) "$($o.status)|$($o.number)" 'first SO number'
    Assert-Equal 1 @($o.rateLocks).Count 'one lock per purity'
    $lock = $o.rateLocks[0]
    Assert-Equal "$($so.P22)|13260|40|44|10" "$($lock.purityId)|$(Format-InvNumber $lock.ratePerGram)|$(Format-InvNumber $lock.estNetWeight)|$(Format-InvNumber $lock.lockedNetWeight)|$(Format-InvNumber $lock.tolerancePercent)" 'locked 13,260 for 44.000 g'
    Assert-Equal '642593.32' (Format-InvNumber $o.estTotal) 'estimate unchanged at confirmation'
    Assert-Equal "1|$($lock.lockId)" (Get-InvScalar "select count(*)||'|'||max(id::text) from inventory.rate_locks where owner_type = 'sales.order' and owner_id = '$($so.Wo1)';") 'Inventory lock owned by the order'
    # WO-1 has a karigar: Purchasing's job-order answer changes the order asynchronously (C8b). Wait for it, so the second confirm meets a
    # settled row version and the status rule answers (R-C14a-a: the answer landing between the read and the confirm gave concurrency_conflict).
    Wait-Until { (Get-SoOrder $so.Wo1).jobOrderStatus -ne 'Pending' } 90 'WO-1 job-order answer received'
    Assert-InvError (Invoke-SoConfirm $so.Clerk $so.Wo1) 409 'sales.status_invalid' 'confirm twice'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($so.Wo1)' and action = 'sales.order.confirmed';" 'nexora_audit') -eq '1' } 30 'confirmation audited'

    Set-SoBoardRate 15000
    try {
        Wait-Until { (Format-InvNumber @((Invoke-SoAs $so.Viewer GET 'form/rates').Json.data | Where-Object purityId -eq $so.P22)[0].ratePerGram) -ne '13260' } 30 'new board rate in force'
        $after = Get-SoOrder $so.Wo1
        Assert-Equal '642593.32|13260' "$(Format-InvNumber $after.estTotal)|$(Format-InvNumber $after.rateLocks[0].ratePerGram)" 'order unchanged by the new board rate'
        $locked = (Invoke-SoAs $so.Clerk POST 'price/preview' @{ unitId = $so.B1; customerId = $so.C1; orderId = $so.Wo1; lines = @(New-SoWo1Line) }).Json.data
        Assert-Equal 'True|642593.32' "$($locked.ratesLocked)|$(Format-InvNumber $locked.total)" 'preview at the locked rate'
    }
    finally { Set-SoBoardRate 14462 }
    Wait-Until { (Format-InvNumber @((Invoke-SoAs $so.Viewer GET 'form/rates').Json.data | Where-Object purityId -eq $so.P22)[0].ratePerGram) -eq '13260' } 30 'board rate restored'
}

Invoke-TestCase 'SO-04' 'Unfixed and repair orders; confirmed terms frozen; reschedule audited; mark ready; confirmed cancel needs sales.order.cancel; guard triggers refuse direct SQL' {
    $before = Get-SoNumberCount
    $unfixed = New-SoDraft $so.Clerk (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 10 })) @{ rateOption = 'Unfixed'; bookingDate = (Add-SoDays $so.Today -2) })
    $c = Invoke-SoConfirm $so.Clerk $unfixed.id
    Assert-Equal 200 $c.Code "unfixed confirmed ($($c.Body))"
    Assert-Equal ('Confirmed|Unfixed|SO/{0}/{1:0000}|0' -f $soFy, ($before + 1)) "$($c.Json.data.status)|$($c.Json.data.rateOption)|$($c.Json.data.number)|$(@($c.Json.data.rateLocks).Count)" 'unfixed: next number, no lock, any booking date'

    $repair = New-SoDraft $so.Clerk (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.REPAIR; serviceCharge = 1500; customerPiece = 'RT customer ring, resize to 14' })) @{ orderType = 'Repair'; rateOption = $null })
    Assert-Equal 'NotApplicable|1500|1770' "$($repair.rateOption)|$(Format-InvNumber $repair.estTaxable)|$(Format-InvNumber $repair.estTotal)" 'repair: service charge with GST 18 %'
    $r = Invoke-SoConfirm $so.Clerk $repair.id
    Assert-Equal ('200|SO/{0}/{1:0000}' -f $soFy, ($before + 2)) "$($r.Code)|$($r.Json.data.number)" "repair confirmed ($($r.Body))"

    $wo1 = Get-SoOrder $so.Wo1
    $frozen = New-SoOrder $so.C1 @((New-SoWo1Line)) @{ karigarId = $so.K1 }
    $frozen.lines[0].id = $so.Wo1Line
    Assert-InvError (Invoke-SoAs $so.Clerk PUT "orders/$($so.Wo1)" @{ order = $frozen; rowVersion = $wo1.rowVersion }) 409 'sales.status_invalid' 'confirmed order not editable'
    Assert-Equal 403 (Invoke-SoAs $so.Clerk POST "orders/$($so.Wo1)/cancel" @{ reason = 'RT'; rowVersion = $wo1.rowVersion }).Code 'a confirmed order is cancelled only with sales.order.cancel'
    Assert-InvError (Invoke-SoAs $so.Clerk PUT "orders/$($so.Wo1)/schedule" @{ promisedDate = (Add-SoDays $so.Today -5); note = $null; rowVersion = $wo1.rowVersion }) 400 'sales.order.dates_invalid' 'promised before booking'
    $s = Invoke-SoAs $so.Clerk PUT "orders/$($so.Wo1)/schedule" @{ promisedDate = (Add-SoDays $so.Today 45); note = 'RT customer travels'; rowVersion = $wo1.rowVersion }
    Assert-Equal "200|$(Add-SoDays $so.Today 45)|RT customer travels|642593.32" "$($s.Code)|$(Format-SoDate $s.Json.data.promisedDate)|$($s.Json.data.note)|$(Format-InvNumber $s.Json.data.estTotal)" "rescheduled ($($s.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($so.Wo1)' and action = 'sales.order.rescheduled' and previous_values is not null;" 'nexora_audit') -eq '1' } 30 'reschedule audited with the previous values'

    $ready = Invoke-SoAs $so.Clerk POST "orders/$($repair.id)/ready" @{ rowVersion = $r.Json.data.rowVersion }
    Assert-Equal '200|Ready' "$($ready.Code)|$($ready.Json.data.status)" "repair ready ($($ready.Body))"
    Assert-InvError (Invoke-SoAs $so.Clerk POST "orders/$($repair.id)/ready" @{ rowVersion = $ready.Json.data.rowVersion }) 409 'sales.status_invalid' 'ready twice'
    $so.Repair = $repair.id

    $cancelled = Get-SoScalar "select id from sales.sales_orders where organization_id = '$($so.Company)' and status = 'Cancelled' limit 1;"
    $del = Invoke-Sql "delete from sales.sales_orders where id = '$($so.Wo1)';" -Database $soDb -AllowFailure
    Assert-True ($del.Code -ne 0 -and $del.Output -like '*record_immutable*') "trigger refuses delete ($($del.Output))"
    $upd = Invoke-Sql "update sales.sales_orders set note = 'RT tampered' where id = '$cancelled';" -Database $soDb -AllowFailure
    Assert-True ($upd.Code -ne 0 -and $upd.Output -like '*cancelled*') "trigger refuses a change of a cancelled order ($($upd.Output))"
    $total = Invoke-Sql "update sales.sales_orders set est_total = 1 where id = '$($so.Wo1)';" -Database $soDb -AllowFailure
    Assert-True ($total.Code -ne 0 -and $total.Output -like '*record_immutable*') "trigger refuses an estimate change of a confirmed order ($($total.Output))"
    $line = Invoke-Sql "update sales.sales_order_lines set est_net_weight = 1 where id = '$($so.Wo1Line)';" -Database $soDb -AllowFailure
    Assert-True ($line.Code -ne 0 -and $line.Output -like '*record_immutable*') "trigger refuses a confirmed line change ($($line.Output))"
    $lineDelete = Invoke-Sql "delete from sales.sales_order_lines where id = '$($so.Wo1Line)';" -Database $soDb -AllowFailure
    Assert-True ($lineDelete.Code -ne 0 -and $lineDelete.Output -like '*record_immutable*') "trigger refuses a confirmed line delete ($($lineDelete.Output))"
    Assert-Equal '642593.32|40' (Get-SoScalar "select trim_scale(o.est_total)::text||'|'||trim_scale(l.est_net_weight)::text from sales.sales_orders o join sales.sales_order_lines l on l.order_id = o.id where o.id = '$($so.Wo1)';") 'rows unchanged'
}

Invoke-TestCase 'SO-05' 'Design photos: upload to a draft line and to a confirmed line through the Document service; list / download with view; refused without permission and for another branch; a line with photos is not removable' {
    $draft = New-SoDraft $so.Clerk (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 8 }), (New-SoLine @{ categoryId = $so.CHAIN; estNetWeight = 6 })))
    $lineId = $draft.lines[0].id
    Assert-Equal 403 (Send-SoUpload $so.Viewer $lineId).Code 'viewer cannot attach'
    Assert-True ((Send-SoUpload $so.B3User $lineId).Code -in 403, 404) 'B3 user cannot attach to a B1 order'
    $up = Send-SoUpload $so.Clerk $lineId
    Assert-Equal 201 $up.Code "photo on the draft line ($($up.Body))"
    Wait-Until { (Get-SoPhotoCount $lineId) -eq '1' } 30 'photo counted on the line'
    Assert-Equal 1 (Get-SoOrder $draft.id).lines[0].photoCount 'photo count on the order'

    $keepSecond = New-SoOrder $so.C1 @((New-SoLine @{ id = $draft.lines[1].id; categoryId = $so.CHAIN; estNetWeight = 6 }))
    Assert-InvError (Invoke-SoAs $so.Clerk PUT "orders/$($draft.id)" @{ order = $keepSecond; rowVersion = (Get-SoOrder $draft.id).rowVersion }) 409 'sales.order.line_has_photos' 'line with photos not removable'
    Assert-Equal 200 (Invoke-InvAs $so.Clerk DELETE "$GatewayUrl/api/v1/documents/$($up.Json.data.id)" @{ reason = 'RT wrong sketch' }).Code 'draft photo removed'
    Wait-Until { (Get-SoPhotoCount $lineId) -eq '0' } 30 'count back to zero'
    $u = Invoke-SoAs $so.Clerk PUT "orders/$($draft.id)" @{ order = $keepSecond; rowVersion = (Get-SoOrder $draft.id).rowVersion }
    Assert-Equal '200|1' "$($u.Code)|$(@($u.Json.data.lines).Count)" "line removed without photos ($($u.Body))"

    $photo = Send-SoUpload $so.Clerk $so.Wo1Line 'wo1-design.png'
    Assert-Equal 201 $photo.Code "photo on the confirmed WO-1 line ($($photo.Body))"
    Wait-Until { (Get-SoPhotoCount $so.Wo1Line) -eq '1' } 30 'photo counted on the confirmed line'
    $list = Invoke-InvAs $so.Viewer GET "$GatewayUrl/api/v1/documents?ownerType=sales.order-line&ownerId=$($so.Wo1Line)"
    Assert-Equal '200|1' "$($list.Code)|$(@($list.Json.data).Count)" 'listed for the viewer'
    Wait-Until { (Get-SoDownloadCode $so.Viewer $photo.Json.data.id) -eq 200 } 60 'viewer downloads the photo'
    Assert-Equal 403 (Invoke-InvAs $so.Outsider GET "$GatewayUrl/api/v1/documents?ownerType=sales.order-line&ownerId=$($so.Wo1Line)").Code 'outsider cannot list'
    Assert-True ((Invoke-InvAs $so.B3User GET "$GatewayUrl/api/v1/documents?ownerType=sales.order-line&ownerId=$($so.Wo1Line)").Code -in 403, 404) 'B3 user cannot list B1 photos'
    Assert-Equal 'Confirmed|642593.32' "$((Get-SoOrder $so.Wo1).status)|$(Format-InvNumber (Get-SoOrder $so.Wo1).estTotal)" 'the photo changes nothing else'
}

Invoke-TestCase 'SO-06' 'Permissions on every endpoint, branch scope (404), GSTIN masking in detail / export / audit, export columns and audit' {
    $wo1 = Get-SoOrder $so.Wo1
    $body = New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 3 }))
    Assert-Equal 403 (Invoke-SoAs $so.Viewer POST 'orders' $body).Code 'viewer create'
    Assert-Equal 403 (Invoke-SoAs $so.Viewer PUT "orders/$($so.Wo1)" @{ order = $body; rowVersion = $wo1.rowVersion }).Code 'viewer update'
    Assert-Equal 403 (Invoke-SoAs $so.Viewer POST "orders/$($so.Wo1)/cancel" @{ reason = 'RT'; rowVersion = $wo1.rowVersion }).Code 'viewer cancel'
    Assert-Equal 403 (Invoke-SoAs $so.Viewer PUT "orders/$($so.Wo1)/schedule" @{ promisedDate = $so.Today; rowVersion = $wo1.rowVersion }).Code 'viewer schedule'
    Assert-Equal 403 (Invoke-SoAs $so.Viewer POST "orders/$($so.Wo1)/ready" @{ rowVersion = $wo1.rowVersion }).Code 'viewer ready'
    Assert-Equal 403 (Invoke-SoAs $so.Viewer GET 'orders/export').Code 'viewer export'
    Assert-Equal 403 (Invoke-SoAs $so.Clerk GET 'orders/export').Code 'clerk export'
    foreach ($path in 'orders', "orders/$($so.Wo1)", 'form/options', 'form/customers?q=RT', 'form/karigars?q=RT', 'form/rates') {
        Assert-Equal 403 (Invoke-SoAs $so.Outsider GET $path).Code "outsider $path"
    }
    Assert-Equal 200 (Invoke-SoAs $so.Viewer GET "form/customers?q=RT&unitId=$($so.B1)").Code 'customers'
    $karigars = Invoke-SoAs $so.Viewer GET "form/karigars?q=RT&unitId=$($so.B1)"
    Assert-Equal "200|$($so.K1)" "$($karigars.Code)|$((@($karigars.Json.data) | ForEach-Object { $_.id }) -join ',')" 'only job workers are karigars'

    Assert-Equal 404 (Invoke-SoAs $so.B3User GET "orders/$($so.Wo1)").Code 'B3 user, B1 order'
    Assert-Equal 0 @((Invoke-SoAs $so.B3User GET 'orders').Json.data.items).Count 'B3 user lists nothing of B1'
    Assert-True ((Invoke-SoAs $so.B3User POST 'orders' $body).Code -in 400, 403, 404) 'B3 user cannot book on B1'
    $b3 = Invoke-SoAs $so.B3User POST 'orders' (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 3 })) @{ unitId = $so.B3 })
    Assert-Equal 201 $b3.Code "B3 user books on B3 ($($b3.Body))"
    Assert-Equal 'True' "$($b3.Json.data.interState)" 'B3 (Karnataka) to a Kerala customer is inter-state'

    $gst = New-SoDraft $so.Admin (New-SoOrder $so.C2 @((New-SoLine @{ categoryId = $so.BANGLE; estNetWeight = 12.4; pieces = 2 })))
    Assert-Equal 'True|183664.66' "$($gst.interState)|$(Format-InvNumber $gst.estTotal)" 'SI-CALC-01 as an order to the Karnataka customer'
    Assert-True ((Get-SoOrder $gst.id).customerGstin.Length -eq 15) 'GSTIN in full with parties.taxid.reveal'
    $masked = (Invoke-SoAs $so.Viewer GET "orders/$($gst.id)").Json.data.customerGstin
    Assert-True ($masked -and $masked -ne (Get-SoOrder $gst.id).customerGstin) 'GSTIN masked for the viewer'
    $export = Invoke-SoAs $so.Admin GET 'orders/export'
    Assert-Equal 200 $export.Code "export ($($export.Body))"
    $row = @($export.Json.data.rows | Where-Object id -eq $so.Wo1)[0]
    Assert-Equal ('SO/{0}/0001|Confirmed|Custom|Fixed|642593.32|13260' -f $soFy) "$($row.number)|$($row.status)|$($row.orderType)|$($row.rateOption)|$(Format-InvNumber $row.estTotal)|$(Format-InvNumber $row.lockedRatePerGram)" 'export columns'
    Assert-True (-not ($export.Body -match 'customerGstin')) 'no GSTIN in the export'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'sales.order.exported' and organization_id = '$($so.Company)';" 'nexora_audit') -ge '1' } 30 'export audited'
    $gstin = (Get-SoOrder $gst.id).customerGstin
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($so.Company)' and coalesce(new_values::text,'')||coalesce(previous_values::text,'') like '%$gstin%';" 'nexora_audit') 'no GSTIN in the audit'
}

# ---- C8b: advances, job orders, stock reservations, cancellation (SalesOrders.md s3 / s4) ------------------------------------

function Get-SoEngineScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_acct_engine' }

function Invoke-SoAdvance($User, [string] $Id, [decimal] $Amount, [string] $Mode, [string] $Account, [string] $Reference = $null) {
    Invoke-SoAs $User POST "orders/$Id/advance" @{ amount = $Amount; mode = $Mode; bankAccountId = $Account; reference = $Reference; rowVersion = (Get-SoOrder $Id).rowVersion }
}

function Invoke-SoCancel($User, [string] $Id, [string] $Reason, [hashtable] $Split = @{}) {
    $body = [ordered]@{ reason = $Reason; rowVersion = (Get-SoOrder $Id).rowVersion; refundAmount = $null; forfeitAmount = $null; refundMode = $null; refundBankAccountId = $null }
    foreach ($k in $Split.Keys) { $body[$k] = $Split[$k] }
    Invoke-SoAs $User POST "orders/$Id/cancel" $body
}

# Its own loop: a scriptblock handed to Wait-Until would see Wait-Until's $Condition (dynamic scope) and call itself.
function Wait-SoOrder([string] $Id, [scriptblock] $Test, [string] $What, [int] $Seconds = 90) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Test (Get-SoOrder $Id)) { return }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $Seconds s waiting for $What"
}

# Receivable Dr | receivable Cr | bank Dr | bank Cr | forfeited Cr of a journal of the company.
function Get-SoJournal([string] $Number) {
    Get-SoEngineScalar ("select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($so.Receivable)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($so.Receivable)'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(l.debit) filter (where l.ledger_account_id in ('$($so.BankLedger)','$($so.CashLedger)')), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id in ('$($so.BankLedger)','$($so.CashLedger)')), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($so.Forfeited)'), 0)::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($so.Company)' and j.number = '$Number';")
}

function Get-SoAdvanceItem([string] $Ref) {
    Get-SoEngineScalar "select kind||'|'||side||'|'||open_amount::numeric(19,2)||'|'||status from engine.open_items where party_id = '$($so.C1)' and document_ref = '$Ref';"
}

function Get-SoActiveReservations([string] $OrderId) { Get-InvScalar "select count(*) from inventory.stock_reservations where owner_type = 'sales.order' and owner_id = '$OrderId' and released_at is null;" }

function Get-SoAuditCount([string] $Id, [string] $Action) { Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$Id' and action = '$Action';" 'nexora_audit' }

function Invoke-SoDecision($User, [string] $OrderId, [string] $Decision) {
    $sql = "select id from workflow.approval_instances where transaction_id = '$OrderId' and status = 'Pending' order by created_at desc limit 1;"
    Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 60 "approval instance of $OrderId"
    $instance = Get-SqlScalar $sql 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

Invoke-TestCase 'SO-08' 'Advances (C8b, SalesOrders.md s3): bank / cash accounts of the branch (number masked); draft 409, zero 400, mode / account rule 400, sales.order.advance 403; first advance at confirmation and a later one -> AR/yy-yy/0001, 0002, advance held 60,000; CUSTOMER_ADVANCE_RECEIVED -> journal Dr bank / Cr customer, Advance open items with the AR refs, accounting Posted, audited; advances immutable in the database' {
    $so.Manager = New-InvUser $soTag $so.Company 'manager' @('sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm', 'sales.order.cancel', 'sales.order.advance',
        'accounts.bank.view', 'accounts.bank.configure', 'accounts.event.view', 'accounts.event.configure', 'workflow.rule.view', 'workflow.rule.configure',
        'inventory.master.view', 'inventory.master.configure', 'inventory.stock.view', 'inventory.receipt.create', 'inventory.rate.view', 'inventory.rate.configure',
        'purchasing.jobwork.view', 'purchasing.jobwork.create')
    $so.Approver = New-InvUser $soTag $so.Company 'approver' @('sales.order.view', 'workflow.approval.view', 'workflow.approval.decide')
    $so.Receivable = Get-SoAccount '1121'; $so.BankLedger = Get-SoAccount '1112'; $so.CashLedger = Get-SoAccount '1111'; $so.Forfeited = Get-SoAccount '4910'
    Assert-True ([bool]$so.BankLedger -and [bool]$so.CashLedger -and [bool]$so.Forfeited) 'bank, cash and other-income accounts in the standard chart'
    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $so.Manager POST $banks @{ kind = 'Bank'; ledgerAccountId = $so.BankLedger; name = "RT bank $soTag"; bankName = 'RT Bank'; accountNumber = '004455667788'; routingCode = 'RTBK0004455' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $so.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $so.Manager POST $banks @{ kind = 'Cash'; ledgerAccountId = $so.CashLedger; name = "RT cash $soTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $so.Cash = $cash.Json.data.id
    $rules = @(@('CUSTOMER_ADVANCE_RECEIVED', 'Amount', 'Dr', 'BankAccount'), @('CUSTOMER_ADVANCE_RECEIVED', 'Amount', 'Cr', 'PartyControl'),
        @('SALES_ORDER_CANCELLED', 'AdvanceRefunded', 'Dr', 'PartyControl'), @('SALES_ORDER_CANCELLED', 'AdvanceRefunded', 'Cr', 'BankAccount'),
        @('SALES_ORDER_CANCELLED', 'AdvanceForfeited', 'Dr', 'PartyControl'), @('SALES_ORDER_CANCELLED', 'AdvanceForfeited', 'Cr', ''))
    foreach ($rule in $rules) {
        $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Role'; accountRole = $rule[3] }
        if (-not $rule[3]) { $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $so.Forfeited } }
        $r = Invoke-InvAs $so.Manager POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[2]) ($($r.Body))"
    }

    $accounts = Invoke-SoAs $so.Viewer GET "form/bank-accounts?unitId=$($so.B1)"
    Assert-Equal 200 $accounts.Code "bank accounts for the form ($($accounts.Body))"
    Assert-Equal 'Bank|Cash' ((@($accounts.Json.data | Where-Object { $_.id -in $so.Bank, $so.Cash }) | Sort-Object kind | ForEach-Object { $_.kind }) -join '|') 'bank and cash account of the branch'
    Assert-True (-not ($accounts.Body -match '004455667788')) 'bank number masked'

    $draft = New-SoDraft $so.Manager (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 20 })))
    Assert-InvError (Invoke-SoAdvance $so.Manager $draft.id 1000 'Upi' $so.Bank) 409 'sales.status_invalid' 'advance on a draft'
    $refused = Invoke-SoAs $so.Manager POST "orders/$($draft.id)/confirm" @{ rowVersion = $draft.rowVersion; advance = @{ amount = 40000; mode = 'Cash'; bankAccountId = $so.Bank; reference = $null } }
    Assert-InvError $refused 400 'sales.advance.account_invalid' 'cash into a bank account'
    Assert-Equal 'Draft' (Get-SoOrder $draft.id).status 'nothing confirmed with a refused advance'
    $withAdvance = @{ rowVersion = $draft.rowVersion; advance = @{ amount = 40000; mode = 'Upi'; bankAccountId = $so.Bank; reference = 'UPI-RT-1' } }
    Assert-Equal 403 (Invoke-SoAs $so.Clerk POST "orders/$($draft.id)/confirm" $withAdvance).Code 'advance at confirmation needs sales.order.advance'
    $confirm = Invoke-SoAs $so.Manager POST "orders/$($draft.id)/confirm" $withAdvance
    Assert-Equal 200 $confirm.Code "confirmed with the first advance ($($confirm.Body))"
    $o = $confirm.Json.data
    Assert-Equal "Confirmed|40000|1|AR/$soFy/0001|Upi|UPI-RT-1" "$($o.status)|$(Format-InvNumber $o.advanceHeld)|$(@($o.advances).Count)|$($o.advances[0].number)|$($o.advances[0].mode)|$($o.advances[0].reference)" 'first advance AR/0001'
    $so.Adv = $o.id

    Assert-Equal 403 (Invoke-SoAdvance $so.Clerk $so.Adv 1000 'Upi' $so.Bank).Code 'clerk without sales.order.advance'
    Assert-Equal 400 (Invoke-SoAdvance $so.Manager $so.Adv 0 'Upi' $so.Bank).Code 'zero advance'
    Assert-InvError (Invoke-SoAdvance $so.Manager $so.Adv 1000 'Card' $so.Cash) 400 'sales.advance.account_invalid' 'card into the cash account'
    Assert-InvError (Invoke-SoAdvance $so.Manager $so.Adv 1000 'Upi' ([guid]::NewGuid().ToString())) 400 'sales.advance.account_invalid' 'unknown account'
    $second = Invoke-SoAdvance $so.Manager $so.Adv 20000 'BankTransfer' $so.Bank 'NEFT-RT-2'
    Assert-Equal 200 $second.Code "second advance ($($second.Body))"
    Assert-Equal "60000|AR/$soFy/0002" "$(Format-InvNumber $second.Json.data.advanceHeld)|$(@($second.Json.data.advances | Sort-Object number)[1].number)" 'advance held 60,000, AR/0002'

    Wait-SoOrder $so.Adv { param($x) @($x.advances | Where-Object accountingStatus -eq 'Posted').Count -eq 2 } 'both advances posted'
    $first = @((Get-SoOrder $so.Adv).advances | Sort-Object number)[0]
    Assert-True ([bool]$first.journalNumber) 'journal number on the advance'
    Assert-Equal '0.00|40000.00|40000.00|0.00|0.00' (Get-SoJournal $first.journalNumber) 'journal Dr bank 40,000 / Cr customer 40,000'
    Assert-Equal 'Sales|SalesAdvance' (Get-SoEngineScalar "select source_module||'|'||source_document_type from engine.journals where organization_id = '$($so.Company)' and number = '$($first.journalNumber)';") 'journal from Sales'
    Assert-Equal 'Advance|Cr|40000.00|Open' (Get-SoAdvanceItem "AR/$soFy/0001") 'Advance open item with the AR ref'
    Assert-Equal 'Advance|Cr|20000.00|Open' (Get-SoAdvanceItem "AR/$soFy/0002") 'second Advance open item'
    Wait-Until { (Get-SoAuditCount $so.Adv 'sales.order.advance-received') -eq '2' } 30 'advances audited'

    $upd = Invoke-Sql "update sales.sales_order_advances set amount = 1 where order_id = '$($so.Adv)';" -Database $soDb -AllowFailure
    Assert-True ($upd.Code -ne 0 -and $upd.Output -like '*record_immutable*') "trigger refuses an advance change ($($upd.Output))"
    $del = Invoke-Sql "delete from sales.sales_order_advances where order_id = '$($so.Adv)';" -Database $soDb -AllowFailure
    Assert-True ($del.Code -ne 0) "advance delete refused ($($del.Output))"
}

Invoke-TestCase 'SO-09' 'Job order (C8b, SalesOrders.md s2.4): the confirmed WO-1 with karigar K1 -> Draft job order in Purchasing (category terms, the sales order line); confirmed there -> InProduction; completed -> Ready; a refusal (two metals) -> Failed with the reason, Retry job order asks again; retry of a created job order 409, viewer 403' {
    Wait-SoOrder $so.Wo1 { param($x) $x.jobOrderStatus -eq 'Created' -and $x.jobOrderId } 'WO-1 job order created'
    $wo1 = Get-SoOrder $so.Wo1
    $jo = Invoke-InvAs $so.Manager GET "$GatewayUrl/api/v1/purchasing/job-orders/$($wo1.jobOrderId)"
    Assert-Equal 200 $jo.Code "job order ($($jo.Body))"
    $j = $jo.Json.data
    $lineLink = Get-SqlScalar "select sales_order_line_id from purchasing.job_order_lines where job_order_id = '$($j.id)';" 'nexora_purchasing'
    Assert-Equal "Draft|$($wo1.number)|$($so.K1)|1|8|650|40|$($so.Wo1Line)" "$($j.status)|$($j.salesOrderNumber)|$($j.partyId)|$(@($j.lines).Count)|$(Format-InvNumber $j.lines[0].wastagePercent)|$(Format-InvNumber $j.lines[0].makingPerGram)|$(Format-InvNumber $j.lines[0].estNetWeight)|$lineLink" 'Draft job order with the category terms'
    Assert-True ($j.note -like "For $($wo1.number)*") "note names the sales order ($($j.note))"
    Assert-InvError (Invoke-SoAs $so.Manager POST "orders/$($so.Wo1)/retry-job-order" @{ rowVersion = $wo1.rowVersion }) 409 'sales.order.job_order_not_failed' 'retry of a created job order'

    $c = Invoke-InvAs $so.Manager POST "$GatewayUrl/api/v1/purchasing/job-orders/$($j.id)/confirm" @{ rowVersion = $j.rowVersion }
    Assert-Equal 200 $c.Code "job order confirmed ($($c.Body))"
    Wait-SoOrder $so.Wo1 { param($x) $x.status -eq 'InProduction' -and $x.jobOrderStatus -eq 'Open' } 'WO-1 in production'
    Assert-Equal $c.Json.data.number (Get-SoOrder $so.Wo1).jobOrderNumber 'JO number on the order'
    $done = Invoke-InvAs $so.Manager POST "$GatewayUrl/api/v1/purchasing/job-orders/$($j.id)/complete" @{ rowVersion = $c.Json.data.rowVersion }
    Assert-Equal 200 $done.Code "job order completed ($($done.Body))"
    Wait-SoOrder $so.Wo1 { param($x) $x.status -eq 'Ready' -and $x.jobOrderStatus -eq 'Completed' } 'WO-1 ready'
    Wait-Until { [int](Get-SoAuditCount $so.Wo1 'sales.order.job-order-changed') -ge 3 } 30 'job order answers audited'

    # One job order is of one metal: Purchasing refuses, the order shows Failed and can ask again.
    $xag = Get-InvScalar "select id from inventory.metals where organization_id = '$($so.Company)' and code = 'XAG';"
    $p999 = Get-InvScalar "select id from inventory.purities where metal_id = '$xag' and code = '999';"
    Assert-Equal 201 (Invoke-InvAs $so.Admin POST "$InvApi/board-rates" @{ metalId = $xag; effectiveAt = $null; entries = @(@{ purityId = $p999; ratePerGram = 95 }); note = 'RT SO silver' }).Code 'silver board rate'
    $mixed = New-SoDraft $so.Manager (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 5 }), (New-SoLine @{ categoryId = $so.SILVER; estNetWeight = 50 })) @{ karigarId = $so.K1; rateOption = 'Unfixed' })
    Assert-Equal 200 (Invoke-SoConfirm $so.Manager $mixed.id).Code 'two-metal order confirmed'
    Wait-SoOrder $mixed.id { param($x) $x.jobOrderStatus -eq 'Failed' } 'job order refused'
    Assert-True ((Get-SoOrder $mixed.id).jobOrderMessage -like 'jobwork.metal_mixed*') 'refusal reason on the order'
    Assert-Equal 403 (Invoke-SoAs $so.Viewer POST "orders/$($mixed.id)/retry-job-order" @{ rowVersion = (Get-SoOrder $mixed.id).rowVersion }).Code 'viewer cannot retry'
    $retry = Invoke-SoAs $so.Manager POST "orders/$($mixed.id)/retry-job-order" @{ rowVersion = (Get-SoOrder $mixed.id).rowVersion }
    Assert-Equal '200|Pending' "$($retry.Code)|$($retry.Json.data.jobOrderStatus)" "retry job order ($($retry.Body))"
    Wait-SoOrder $mixed.id { param($x) $x.jobOrderStatus -eq 'Failed' } 'refused again'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from purchasing.job_orders where sales_order_id = '$($mixed.id)';" 'nexora_purchasing') 'no job order for the refused requests'
}

Invoke-TestCase 'SO-10' 'Stock Reservation (C8b, SalesOrders.md s2.2): lines name tags of pieces of the branch (category, karat and weights from the piece); confirmation reserves them in Inventory (owner sales.order, no expiry); a reserved tag on another order -> 409 stock.piece_reserved; no tag / unknown tag 400; cancelled at once without advance (sales.order.cancel) -> pieces released and reservable again' {
    $w1 = Invoke-InvAs $so.Manager POST "$InvApi/warehouses" @{ unitId = $so.B1; code = "SOW$soTag"; name = 'RT sales B1' }
    Assert-Equal 201 $w1.Code "B1 warehouse ($($w1.Body))"
    $sr = Invoke-InvAs $so.Manager POST "$InvApi/locations" @{ warehouseId = $w1.Json.data.id; code = 'SR1'; name = 'RT showroom'; type = 'Showroom'; partyId = $null }
    Assert-Equal 201 $sr.Code "showroom ($($sr.Body))"
    $lines = foreach ($n in 1, 2) {
        [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $so.NECKLACE; designId = $null; purityId = $null; description = "RT stock necklace $n"
            stoneDetails = $null; purityPercent = $null; grossWeight = 12; stoneWeight = 0; huid = ('s{0}{1}' -f $soTag.Substring(0, 4), $n); costMetal = 150000; costMaking = $null; costStone = $null
            costHallmark = $null; costValue = $null; locationId = $sr.Json.data.id }
    }
    $receipt = Invoke-InvAs $so.Manager POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $so.B1; documentDate = $null; reason = $null; note = 'RT SO pieces'; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null; lines = @($lines) })
    Assert-Equal 201 $receipt.Code "receipt draft ($($receipt.Body))"
    $post = Invoke-InvAs $so.Manager POST "$InvApi/stock/receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "receipt posted ($($post.Body))"
    $tags = @($post.Json.data.lines | Sort-Object lineNo | ForEach-Object { Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($_.pieceId)';" })
    $piece = Invoke-SoAs $so.Viewer GET "form/pieces?unitId=$($so.B1)&tagNo=$($tags[0])"
    Assert-Equal "200|$($tags[0])|True|12" "$($piece.Code)|$($piece.Json.data.tagNo)|$($piece.Json.data.available)|$(Format-InvNumber $piece.Json.data.netWeight)" "piece for the form ($($piece.Body))"
    Assert-Equal 404 (Invoke-SoAs $so.Viewer GET "form/pieces?unitId=$($so.B1)&tagNo=NOPE-$soTag").Code 'unknown tag'

    $reserve = { param([string] $Tag) New-SoOrder $so.C1 @((New-SoLine @{ tagNo = $Tag })) @{ orderType = 'StockReservation' } }
    Assert-InvError (Invoke-SoAs $so.Manager POST 'orders' (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 5 })) @{ orderType = 'StockReservation' })) 400 'sales.order.line_invalid' 'stock reservation line without a tag'
    Assert-Equal 400 (Invoke-SoAs $so.Manager POST 'orders' (& $reserve "NOPE-$soTag")).Code 'unknown tag'
    Assert-InvError (Invoke-SoAs $so.Manager POST 'orders' (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 5; tagNo = $tags[1] })))) 400 'sales.order.line_invalid' 'a custom order names no tag'
    $d = New-SoDraft $so.Manager (& $reserve $tags[0])
    Assert-Equal "StockReservation|$($tags[0])|12|$($so.P22)" "$($d.orderType)|$($d.lines[0].tagNo)|$(Format-InvNumber $d.lines[0].estNetWeight)|$($d.lines[0].purityId)" 'line from the piece'
    $c = Invoke-SoConfirm $so.Manager $d.id
    Assert-Equal '200|Confirmed' "$($c.Code)|$($c.Json.data.status)" "reservation confirmed ($($c.Body))"
    Assert-Equal '1|' (Get-InvScalar "select count(*)||'|'||coalesce(max(expires_at)::text,'') from inventory.stock_reservations where owner_type = 'sales.order' and owner_id = '$($d.id)' and released_at is null;") 'piece reserved for the order, no expiry'
    Assert-InvError (Invoke-SoAs $so.Manager POST 'orders' (& $reserve $tags[0])) 409 'stock.piece_reserved' 'the reserved piece on another order'
    Assert-Equal 'False' "$((Invoke-SoAs $so.Viewer GET "form/pieces?unitId=$($so.B1)&tagNo=$($tags[0])").Json.data.available)" 'piece no longer available'

    Assert-Equal 403 (Invoke-SoCancel $so.Clerk $d.id 'RT clerk').Code 'cancelling a confirmed order needs sales.order.cancel'
    $x = Invoke-SoCancel $so.Manager $d.id 'RT customer bought elsewhere'
    Assert-Equal '200|Cancelled' "$($x.Code)|$($x.Json.data.status)" "cancelled at once without advance ($($x.Body))"
    Wait-Until { (Get-SoActiveReservations $d.id) -eq '0' } 60 'piece released'
    Wait-Until { (Get-SoAuditCount $d.id 'sales.order.cancelled') -eq '1' } 30 'cancellation audited'
    $again = New-SoDraft $so.Manager (& $reserve $tags[0])
    Assert-Equal 200 (Invoke-SoConfirm $so.Manager $again.id).Code 'the released piece reserved again'
    Assert-Equal '1' (Get-SoActiveReservations $again.id) 'reserved for the new order'
}

Invoke-TestCase 'SO-11' 'Cancellation (C8b, SalesOrders.md s4): split not equal to the advance 400, refund without its account 400; refund 45,000 + forfeit 15,000 of 60,000 without a rule -> Cancelled, SALES_ORDER_CANCELLED journal (Dr customer 60,000 / Cr bank 45,000 / Cr forfeited 15,000), both AR advances settled; with a Workflow rule: rejected -> previous status, approved -> Cancelled and posted; the linked job order is cancelled while a draft and kept with a message once completed' {
    Assert-InvError (Invoke-SoCancel $so.Manager $so.Adv 'RT' @{ refundAmount = 45000; forfeitAmount = 10000; refundMode = 'BankTransfer'; refundBankAccountId = $so.Bank }) 400 'sales.order.cancel_split_invalid' 'split short of the advance'
    Assert-InvError (Invoke-SoCancel $so.Manager $so.Adv 'RT' @{ refundAmount = 45000; forfeitAmount = 15000 }) 400 'sales.advance.account_invalid' 'refund without its account'
    Assert-InvError (Invoke-SoCancel $so.Manager $so.Adv 'RT' @{ refundAmount = 45000; forfeitAmount = 15000; refundMode = 'Cash'; refundBankAccountId = $so.Bank }) 400 'sales.advance.account_invalid' 'cash refund from the bank account'
    $x = Invoke-SoCancel $so.Manager $so.Adv 'RT customer cancelled the wedding' @{ refundAmount = 45000; forfeitAmount = 15000; refundMode = 'BankTransfer'; refundBankAccountId = $so.Bank }
    Assert-Equal '200|45000|15000' "$($x.Code)|$(Format-InvNumber $x.Json.data.refundAmount)|$(Format-InvNumber $x.Json.data.forfeitAmount)" "cancellation requested ($($x.Body))"
    Wait-SoOrder $so.Adv { param($o) $o.status -eq 'Cancelled' -and $o.accountingStatus -eq 'Posted' } 'approved without a rule and posted'
    $o = Get-SoOrder $so.Adv
    Assert-Equal '0' (Format-InvNumber $o.advanceHeld) 'no advance held after the cancellation'
    Assert-Equal '60000.00|0.00|0.00|45000.00|15000.00' (Get-SoJournal $o.journalNumber) 'Dr customer 60,000 / Cr bank 45,000 / Cr forfeited advances 15,000'
    Assert-Equal 'Sales|SalesOrderCancellation' (Get-SoEngineScalar "select source_module||'|'||source_document_type from engine.journals where organization_id = '$($so.Company)' and number = '$($o.journalNumber)';") 'journal from Sales'
    Assert-Equal 'Advance|Cr|0.00|Settled' (Get-SoAdvanceItem "AR/$soFy/0001") 'first advance settled'
    Assert-Equal 'Advance|Cr|0.00|Settled' (Get-SoAdvanceItem "AR/$soFy/0002") 'second advance settled'
    Wait-Until { (Get-SoAuditCount $so.Adv 'sales.order.cancel-requested') -eq '1' -and (Get-SoAuditCount $so.Adv 'sales.order.cancelled') -eq '1' } 30 'request and cancellation audited'
    $upd = Invoke-Sql "update sales.sales_orders set refund_amount = 1 where id = '$($so.Adv)';" -Database $soDb -AllowFailure
    Assert-True ($upd.Code -ne 0 -and $upd.Output -like '*cancelled*') "trigger refuses a change of the cancelled split ($($upd.Output))"

    # With a Workflow rule: a rejection keeps the order, an approval cancels it.
    $rule = Invoke-InvAs $so.Manager POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'sales.order.cancel'; name = "RT cancellations $soTag"; organizationUnitId = $null; amountFrom = 1; amountTo = $null
        requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $so.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    try {
        $held = New-SoDraft $so.Manager (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.CHAIN; estNetWeight = 8 })))
        $c = Invoke-SoAs $so.Manager POST "orders/$($held.id)/confirm" @{ rowVersion = $held.rowVersion; advance = @{ amount = 10000; mode = 'Cash'; bankAccountId = $so.Cash; reference = $null } }
        Assert-Equal 200 $c.Code "confirmed with a cash advance ($($c.Body))"
        Wait-SoOrder $held.id { param($x) $x.advances[0].accountingStatus -eq 'Posted' } 'cash advance posted'
        $r = Invoke-SoCancel $so.Manager $held.id 'RT first try' @{ refundAmount = 10000; forfeitAmount = 0; refundMode = 'Cash'; refundBankAccountId = $so.Cash }
        Assert-Equal '200|CancelPending' "$($r.Code)|$($r.Json.data.status)" "cancellation waits for approval ($($r.Body))"
        Assert-Equal 200 (Invoke-SoDecision $so.Approver $held.id 'reject').Code 'rejected'
        Wait-SoOrder $held.id { param($x) $x.status -eq 'Confirmed' } 'back to Confirmed'
        $back = Get-SoOrder $held.id
        Assert-Equal 'RT reject|10000' "$($back.rejectionReason)|$(Format-InvNumber $back.advanceHeld)" 'rejection keeps the advance'
        $r = Invoke-SoCancel $so.Manager $held.id 'RT second try' @{ refundAmount = 4000; forfeitAmount = 6000; refundMode = 'Cash'; refundBankAccountId = $so.Cash }
        Assert-Equal 'CancelPending' "$($r.Json.data.status)" "second request ($($r.Body))"
        Assert-Equal 200 (Invoke-SoDecision $so.Approver $held.id 'approve').Code 'approved'
        Wait-SoOrder $held.id { param($x) $x.status -eq 'Cancelled' -and $x.accountingStatus -eq 'Posted' } 'cancelled after approval and posted'
        Assert-Equal '10000.00|0.00|0.00|4000.00|6000.00' (Get-SoJournal (Get-SoOrder $held.id).journalNumber) 'cash refund 4,000, forfeit 6,000'
    }
    finally {
        $current = Invoke-InvAs $so.Manager GET "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)"
        Assert-Equal 200 (Invoke-InvAs $so.Manager POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $current.Json.data.rowVersion }).Code 'rule deactivated'
    }

    # Linked job orders: kept with a message once completed (WO-1), cancelled while a draft.
    $w = Invoke-SoCancel $so.Manager $so.Wo1 'RT design changed'
    Assert-Equal '200|Cancelled' "$($w.Code)|$($w.Json.data.status)" "WO-1 cancelled ($($w.Body))"
    Wait-SoOrder $so.Wo1 { param($x) "$($x.jobOrderMessage)" -like '*kept*' } 'completed job order kept, with a message'
    Assert-Equal 'Completed' (Get-SoOrder $so.Wo1).jobOrderStatus 'job order still completed'
    $k = New-SoDraft $so.Manager (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.CHAIN; estNetWeight = 4 })) @{ karigarId = $so.K1 })
    Assert-Equal 200 (Invoke-SoConfirm $so.Manager $k.id).Code 'karigar order confirmed'
    Wait-SoOrder $k.id { param($x) $x.jobOrderStatus -eq 'Created' } 'job order created'
    Assert-Equal 200 (Invoke-SoCancel $so.Manager $k.id 'RT no longer needed').Code 'karigar order cancelled'
    Wait-SoOrder $k.id { param($x) $x.jobOrderStatus -eq 'Cancelled' } 'draft job order cancelled'
    Assert-Equal 'Cancelled' (Get-SqlScalar "select status from purchasing.job_orders where sales_order_id = '$($k.id)';" 'nexora_purchasing') 'Purchasing cancelled it'
}

if ($IncludeOutageTests) {
    $soAcctCfgProject = Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api'

    Invoke-TestCase 'SO-07' 'Outage: Inventory stopped -> preview and confirm 503, nothing numbered, no lock; Accounting Configuration stopped -> preview 503; after the restarts the order confirms with the next number' {
        $draft = New-SoDraft $so.Clerk (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 7 })))
        $before = Get-SoNumberCount
        $preview = @{ unitId = $so.B1; customerId = $so.C1; lines = @((New-SoLine @{ categoryId = $so.NECKLACE; estNetWeight = 7 })) }
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 503 (Invoke-SoAs $so.Clerk POST 'price/preview' $preview).Code 'preview unavailable'
            Assert-Equal 503 (Invoke-SoConfirm $so.Clerk $draft.id).Code 'confirm unavailable'
            Assert-Equal "Draft|$before|0" "$((Get-SoOrder $draft.id).status)|$(Get-SoNumberCount)|$(Get-SoScalar "select count(*) from sales.sales_order_rate_locks where order_id = '$($draft.id)';")" 'nothing numbered, no lock'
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
        Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.rate_locks where owner_type = 'sales.order' and owner_id = '$($draft.id)';") 'no Inventory lock for the refused confirmation'

        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7151) -and -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
            Assert-Equal 503 (Invoke-SoAs $so.Clerk POST 'price/preview' $preview).Code 'preview unavailable without tax'
            $script:acctCfgService = Start-TestService 'acctcfg' $soAcctCfgProject 7151 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' $soAcctCfgProject 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
        Wait-Until { (Invoke-SoConfirm $so.Clerk $draft.id).Code -eq 200 } 60 'confirmed after the restarts'
        Assert-Equal ('SO/{0}/{1:0000}' -f $soFy, ($before + 1)) (Get-SoOrder $draft.id).number 'next number, no gap'
    }

    Invoke-TestCase 'SO-12' 'Outage (C8b): Accounting Engine stopped -> advance 503 (bank account unknown), nothing saved; after the restart the advance is saved and posted; Purchasing stopped -> the confirmed karigar order waits (job order Pending) and the job order is created after the restart' {
        $engineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
        $order = New-SoDraft $so.Manager (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.CHAIN; estNetWeight = 6 })))
        Assert-Equal 200 (Invoke-SoConfirm $so.Manager $order.id).Code 'order confirmed'
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Assert-Equal 503 (Invoke-SoAdvance $so.Manager $order.id 5000 'Upi' $so.Bank).Code 'advance needs the bank accounts of the Engine'
            Assert-Equal '0' (Get-SoScalar "select count(*) from sales.sales_order_advances where order_id = '$($order.id)';") 'nothing saved'
            $script:engineService = Start-TestService 'engine' $engineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $engineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
        Wait-Until { (Invoke-SoAdvance $so.Manager $order.id 5000 'Upi' $so.Bank).Code -eq 200 } 60 'advance after the restart'
        Wait-SoOrder $order.id { param($x) $x.advances[0].accountingStatus -eq 'Posted' } 'advance posted' 120

        $stopped = $false
        try {
            Stop-TestService $script:purchasingService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7231) -and -not (Test-NexoraPortInUse 7232) } 30 'Purchasing stopped'
            $k = New-SoDraft $so.Manager (New-SoOrder $so.C1 @((New-SoLine @{ categoryId = $so.CHAIN; estNetWeight = 3 })) @{ karigarId = $so.K1 })
            Assert-Equal 200 (Invoke-SoConfirm $so.Manager $k.id).Code 'confirmed while Purchasing is down'
            Start-Sleep -Seconds 3
            Assert-Equal 'Pending' (Get-SoOrder $k.id).jobOrderStatus 'job order waits'
            $script:purchasingService = Start-TestService 'purchasing' $PurchasingProject 7231 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Purchasing readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:purchasingService = Start-TestService 'purchasing' $PurchasingProject 7231 $testRetries
                Wait-Until { (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Purchasing readiness after restart'
            }
        }
        Wait-SoOrder $k.id { param($x) $x.jobOrderStatus -eq 'Created' } 'job order created after the restart' 120
    }
}
