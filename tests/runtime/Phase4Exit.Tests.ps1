<#
.SYNOPSIS
    Phase 4 exit criteria (Phase4_Implementation_Plan.md s14, Phase4_C13_Task_Plan.md s5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    One named test per exit criterion (P4-EX-01..P4-EX-11) after the set-up P4-EX-00. The suite stands on its own: company A (place
    of business Kerala, branches B1 and B2) gets the STANDARD-IND-AS chart and the mapping set JEWELLERY-RETAIL-IND-AS only (no rule
    is created by hand), its financial year, GST codes and registration, the Inventory template, a showroom per branch, today's
    board rate (24K 14,462 -> 22K 13,260, the SI-CALC-01 input), a supplier with early-discount terms, a karigar, a Kerala customer, a
    registered Karnataka customer, bank and cash accounts and its own users. Each test repeats the minimal assertion of its criterion
    on this data; the deep test of the checkpoint suites is named in each title.

    Order (C13 plan s2.1): 00, 01, 02, 03, 08, 05, 07, 04, 06, 09, 10, 11 - X6 runs after every money and stock document of company A,
    X10 after X6, X11 last (it migrates its own Engine-mode company L).
    Test simulations: P4-EX-04 deactivates one rule of the set for one stock adjustment and restores it (the RC-10 pattern); P4-EX-04
    re-sends accounting events with their original event ids through the Development harness of the Sample service.
    P4-EX-10 signs in as each service's runtime role with its own credential from the local credential store (never printed).
    Board rates are entered for "now": a run crossing midnight of the company day can fail P4-EX-02 (R-C3-d) - run again.
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$p4Tag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$p4 = @{ Huid = 0 }
$p4Engine = 'nexora_acct_engine'
$p4Cfg = 'nexora_acct_config'
$p4Sales = 'nexora_sales'
$p4Purchasing = 'nexora_purchasing'
$p4Harness = "$SampleUrl/api/v1/dev/accounting-events"
$p4Events = "$GatewayUrl/api/v1/accounts/events"
$p4Recon = "$GatewayUrl/api/v1/reports/operational-reconciliation"
$p4FyStart = if ((Get-Date).ToUniversalTime().Month -ge 4) { (Get-Date).ToUniversalTime().Year } else { (Get-Date).ToUniversalTime().Year - 1 }
$p4Inv = [Globalization.CultureInfo]::InvariantCulture

function Get-P4xEngine([string] $Sql) { Get-SqlScalar $Sql $p4Engine }

function Get-P4xSales([string] $Sql) { Get-SqlScalar $Sql $p4Sales }

function Get-P4xPurchasing([string] $Sql) { Get-SqlScalar $Sql $p4Purchasing }

function Get-P4xAccount([string] $Code, [string] $Company = $p4.Company) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$Company' and code = '$Code';" $p4Cfg }

function Format-P4xAmount($Value) { ([decimal]$Value).ToString('0.00', $p4Inv) }

function Invoke-P4xSales([string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $p4.Admin $Method "$GatewayUrl/api/v1/sales/$Path" $Body }

function Invoke-P4xPurchasing([string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $p4.Admin $Method "$GatewayUrl/api/v1/purchasing/$Path" $Body }

# A valid GSTIN of the state for this run (check character computed; never printed).
function New-P4xGstin([string] $State, [int] $N) {
    $letters = ($p4Tag.ToUpper() -replace '[^A-Z]', '') + 'MNOPQRST'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (6000 + $N * 31))P"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function New-P4xHuid { $p4.Huid++; ('{0}{1:D3}' -f $p4Tag.Substring(0, 3), $p4.Huid).ToUpper() }

function Set-P4xCategory([string] $Code, [hashtable] $Changes) {
    Wait-Until {
        $p4c = @((Invoke-InvAs $p4.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $Code)[0]
        $p4b = [ordered]@{ code = $p4c.code; name = $p4c.name; kind = $p4c.kind; metalId = $p4c.metalId; purityId = $p4c.purityId; makingBasis = $p4c.makingBasis; makingValue = $p4c.makingValue
            wastagePercent = $p4c.wastagePercent; hallmarkCharge = $p4c.hallmarkCharge; huidRequired = $p4c.huidRequired; hsnCode = $p4c.hsnCode; taxCodeId = $p4c.taxCodeId; sortOrder = $p4c.sortOrder }
        foreach ($k in $Changes.Keys) { $p4b[$k] = $Changes[$k] }
        (Invoke-InvAs $p4.Admin PUT "$InvApi/categories/$($p4c.id)" @{ category = $p4b; rowVersion = $p4c.rowVersion }).Code -eq 200
    } 30 "category $Code"
}

# Enters a 24K board rate now and waits until Sales prices 22K at the expected rate.
function Set-P4xBoardRate([decimal] $Rate24, [string] $Expected22) {
    $r = Invoke-InvAs $p4.Admin POST "$InvApi/board-rates" @{ metalId = $p4.XAU; effectiveAt = $null; entries = @(@{ purityId = $p4.P24; ratePerGram = $Rate24 }); note = "RT exit $Rate24" }
    Assert-Equal 201 $r.Code "board rate 24K $Rate24 ($($r.Body))"
    Wait-Until { (Format-InvNumber @((Invoke-P4xSales GET 'form/rates').Json.data | Where-Object purityCode -eq '22K')[0].ratePerGram) -eq $Expected22 } 30 "22K at $Expected22 for Sales"
}

# Opening stock receipt of tagged pieces in the branch showroom (cost 75,000 each); returns the tag numbers.
function New-P4xPieces([string] $Branch, [string] $Category, [int] $Count, [decimal] $Gross, [switch] $NoHuid) {
    $location = if ($Branch -eq 'B2') { $p4.SR2 } else { $p4.SR1 }
    $lines = @(1..$Count | ForEach-Object {
            [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $p4[$Category]; designId = $null; purityId = $null
                description = "RT exit $Category $_"; stoneDetails = $null; purityPercent = $null; grossWeight = $Gross; stoneWeight = 0; huid = $(if ($NoHuid) { $null } else { New-P4xHuid })
                costMetal = 75000; costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $location }
        })
    $d = Invoke-InvAs $p4.Admin POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $p4[$Branch]; documentDate = $null; reason = $null; note = "RT exit $Category"; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = $lines })
    Assert-Equal 201 $d.Code "stock receipt draft ($($d.Body))"
    $posted = Invoke-InvAs $p4.Admin POST "$InvApi/stock/receipts/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }
    Assert-Equal 200 $posted.Code "stock receipt posted ($($posted.Body))"
    @($posted.Json.data.lines | ForEach-Object { Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($_.pieceId)';" })
}

function New-P4xLine([string] $Tag, [string] $OrderLine = $null) {
    $l = [ordered]@{ tagNo = $Tag; rate = $null; discount = $null; stoneValue = $null; description = $null }
    if ($OrderLine) { $l.orderLineId = $OrderLine }
    $l
}

function New-P4xTender([string] $Mode, [decimal] $Amount, $Account = $null, [string] $Advance = $null) {
    [ordered]@{ mode = $Mode; amount = $Amount; bankAccountId = $Account; reference = $(if ($Mode -eq 'Card') { "CARD-P4X-$p4Tag" } else { $null }); advanceNumber = $Advance }
}

# Invoice body of the branch: a named customer (credit tender for the rest of the total) or a walk-in.
function New-P4xInvoiceBody([string] $Customer, [object[]] $Lines, [string] $OrderId = $null, [string] $Branch = 'B1') {
    $b = [ordered]@{ unitId = $p4[$Branch]; customerId = $(if ($Customer) { $Customer } else { $null }); walkInName = $(if ($Customer) { $null } else { "RT exit walk-in $p4Tag" }); walkInMobile = $null
        lines = @($Lines); tenders = @() }
    if ($OrderId) { $b.orderId = $OrderId }
    $b
}

function Get-P4xPreview($Body) {
    $p = Invoke-P4xSales POST 'invoices/preview' @{ invoice = $Body; invoiceId = $null }
    Assert-Equal 200 $p.Code "invoice preview ($($p.Body))"
    $p.Json.data
}

# Saves the draft with the tenders given, or (named customer) one credit tender of the previewed total.
function New-P4xInvoiceDraft($Body, [object[]] $Tenders = $null) {
    if ($null -eq $Tenders) { $Tenders = @(New-P4xTender 'Credit' ([decimal](Get-P4xPreview $Body).total)) }
    $Body.tenders = @($Tenders)
    $d = Invoke-P4xSales POST 'invoices' $Body
    Assert-Equal 201 $d.Code "invoice draft ($($d.Body))"
    $d.Json.data
}

# Posts a draft and waits until it is Posted with its stock issued and its accounting Posted; returns the invoice.
function Publish-P4xInvoice($Draft) {
    $r = Invoke-P4xSales POST "invoices/$($Draft.id)/post" @{ rowVersion = $Draft.rowVersion }
    Assert-Equal 200 $r.Code "invoice posted ($($r.Body))"
    $p4Id = $Draft.id
    Wait-Until { $p4x = (Invoke-P4xSales GET "invoices/$p4Id").Json.data; "$($p4x.status)|$($p4x.stockStatus)|$($p4x.accountingStatus)" -eq 'Posted|Issued|Posted' } 150 'invoice Posted, stock Issued, accounting Posted'
    (Invoke-P4xSales GET "invoices/$p4Id").Json.data
}

function New-P4xOrderLine([hashtable] $Values) {
    $l = [ordered]@{ id = $null; description = $null; categoryId = $null; purityId = $null; estGrossWeight = $null; estNetWeight = $null; pieces = $null; makingValue = $null; wastagePercent = $null
        stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    foreach ($k in $Values.Keys) { $l[$k] = $Values[$k] }
    $l
}

# A custom order of customer C1 confirmed (with an optional advance) and marked ready; returns the order.
function New-P4xOrder([object[]] $Lines, [string] $RateOption, $Advance = $null) {
    $promised = [DateTime]::ParseExact($p4.Today, 'yyyy-MM-dd', $p4Inv).AddDays(30).ToString('yyyy-MM-dd')
    $d = Invoke-P4xSales POST 'orders' ([ordered]@{ unitId = $p4.B1; customerId = $p4.C1; orderType = 'Custom'; bookingDate = $p4.Today; promisedDate = $promised; karigarId = $null
            rateOption = $RateOption; note = "RT exit $RateOption"; lines = @($Lines) })
    Assert-Equal 201 $d.Code "order draft ($($d.Body))"
    $c = Invoke-P4xSales POST "orders/$($d.Json.data.id)/confirm" @{ rowVersion = $d.Json.data.rowVersion; advance = $Advance }
    Assert-Equal 200 $c.Code "order confirmed ($($c.Body))"
    $r = Invoke-P4xSales POST "orders/$($d.Json.data.id)/ready" @{ rowVersion = $c.Json.data.rowVersion }
    Assert-Equal 200 $r.Code "order ready ($($r.Body))"
    (Invoke-P4xSales GET "orders/$($d.Json.data.id)").Json.data
}

# A supplier bill of S1 for 24K bullion received into SR1, posted; returns the bill.
function New-P4xBill([decimal] $Grams, [decimal] $Amount, [string] $No) {
    $line = [ordered]@{ categoryId = $p4.BULLION; description = $null; purityId = $p4.P24; purityPercent = $null; grossWeight = $Grams; stoneWeight = $null; amount = $Amount; useBoardRate = $false; taxCodeId = $null }
    $d = Invoke-P4xPurchasing POST 'bills' ([ordered]@{ unitId = $p4.B1; partyId = $p4.S1; supplierBillNo = "$No-$p4Tag"; billDate = $p4.Today; dueDate = $null; locationId = $p4.SR1
            roundOff = 0; taxCodeId = $null; note = $null; lines = @($line) })
    Assert-Equal 201 $d.Code "bill draft $No ($($d.Body))"
    Assert-Equal 200 (Invoke-P4xPurchasing POST "bills/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }).Code "bill $No posted"
    $p4Id = $d.Json.data.id
    Wait-Until { (Get-P4xPurchasing "select status||'|'||accounting_status||'|'||stock_status from purchasing.purchase_bills where id = '$p4Id';") -eq 'Posted|Posted|Received' } 150 "bill $No Posted, stock Received"
    (Invoke-P4xPurchasing GET "bills/$p4Id").Json.data
}

# Engine open item of a document of a party (sum of open amounts | max status) on the given side.
function Get-P4xOpen([string] $Party, [string] $Ref, [string] $Side) {
    Get-P4xEngine "select coalesce(sum(open_amount), 0)::numeric(19,2)||'|'||coalesce(max(status), '') from engine.open_items where organization_id = '$($p4.Company)' and party_id = '$Party' and document_ref = '$Ref' and side = '$Side';"
}

function Get-P4xBalance([string] $Party) {
    Get-P4xPurchasing "select fine_balance::numeric(14,3)||'|'||owed_fine::numeric(14,3)||'|'||owed_value::numeric(19,2) from purchasing.karigar_metal_balances where organization_id = '$($p4.Company)' and unit_id = '$($p4.B1)' and party_id = '$Party' and metal_id = '$($p4.XAU)';"
}

# Sends an accounting event through the Sample harness with the given event id (the Engine deduplicates by that id).
function Send-P4xEvent([string] $Contract, $Payload, [string] $EventId) {
    $Payload.organizationId = $p4.Company
    $r = Invoke-Api POST $p4Harness (@{ contract = $Contract; payload = $Payload; eventId = $EventId } | ConvertTo-Json -Compress -Depth 8)
    Assert-Equal 200 $r.Code "$Contract sent ($($r.Body))"
}

# Runs SQL logged in as the service's runtime role (its own credential from the local credential store; never printed).
function Invoke-P4xAppSql([string] $Service, [string] $Sql) {
    $map = @{ sales = @('nexora_sales_app', 'SalesAppPostgresPassword', 'nexora_sales'); purchasing = @('nexora_purchasing_app', 'PurchasingAppPostgresPassword', 'nexora_purchasing')
        inventory = @('nexora_inventory_app', 'InventoryAppPostgresPassword', 'nexora_inventory') }
    $role, $credential, $database = $map[$Service]
    $secret = Get-NexoraCredential $credential
    Assert-True ([bool]$secret) "$credential provisioned by setup-postgres.ps1"
    $env:PGPASSWORD = $secret
    try {
        $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $out = $Sql | & $script:Psql -h localhost -p "$NexoraPostgresPort" -U $role -d $database -X -q -v ON_ERROR_STOP=1 2>&1
        $code = $LASTEXITCODE; $ErrorActionPreference = $prev
        [pscustomobject]@{ Code = $code; Output = (($out | ForEach-Object { "$_" }) -join ' ') }
    }
    finally { Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue }
}

Write-Host "`n[P4-EX] Phase 4 exit criteria" -ForegroundColor Cyan

Invoke-TestCase 'P4-EX-00' 'Set-up: company A (B1, B2) with the STANDARD-IND-AS chart and the JEWELLERY-RETAIL-IND-AS mapping set only, FY, GST, Inventory template, showrooms, board rate 24K 14,462 (22K 13,260), supplier, karigar, customers, bank / cash accounts, users' {
    $c = New-InvCompany "RT-P4X-$p4Tag" "RT exit 4 $p4Tag" @('B1', 'B2')
    $p4.Company = $c.Company; $p4.B1 = $c.B1; $p4.B2 = $c.B2
    $units = "'$($p4.Company)','$($p4.B1)','$($p4.B2)'"
    Wait-Until { (Get-P4xPurchasing "select count(*) from purchasing.organizations where id in ($units);") -eq '3' } 60 'units known to Purchasing'
    Wait-Until { (Get-P4xSales "select count(*) from sales.organizations where id in ($units);") -eq '3' } 60 'units known to Sales'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ($units);") -eq '3' } 60 'units known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($p4.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.organizations where id = '$($p4.Company)';" $p4Cfg) -eq '1' } 60 'company known to Accounting Configuration'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view', 'accounts.event.configure',
        'accounts.event.apply-template', 'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit',
        'accounts.journal.post', 'accounts.tax.view', 'accounts.tax.configure', 'accounts.bank.view', 'accounts.bank.configure', 'inventory.master.view', 'inventory.master.configure',
        'inventory.rate.view', 'inventory.rate.configure', 'inventory.stock.view', 'inventory.cost.view', 'inventory.receipt.create', 'inventory.adjustment.create', 'inventory.adjustment.post',
        'config.setting.view', 'config.setting.configure', 'workflow.rule.view', 'workflow.approval.view', 'reports.reconciliation.view', 'reports.reconciliation.run', 'reports.sales.view')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit'))
    $documents = @('purchasing.bill.view', 'purchasing.bill.create', 'purchasing.bill.post', 'purchasing.payment.view', 'purchasing.payment.create', 'purchasing.payment.post',
        'purchasing.payment.discount', 'purchasing.jobwork.view', 'purchasing.jobwork.create', 'purchasing.jobwork.issue', 'purchasing.jobwork.receive', 'purchasing.metal.view',
        'purchasing.metal.settle', 'sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm', 'sales.order.advance', 'sales.invoice.view', 'sales.invoice.create',
        'sales.invoice.post', 'sales.invoice.credit', 'sales.receipt.view', 'sales.receipt.create', 'sales.receipt.post', 'sales.return.view', 'sales.return.create', 'sales.return.post')
    $p4.Admin = New-InvUser "$($p4Tag)x" $p4.Company 'admin' ($setup + $parties + $documents)

    # The chart and the mapping set only: no mapping rule is created by hand on this company (Z3).
    # The first permission-checked call after the services start may meet a cold permission service (fail-closed 503);
    # only that answer is retried, any other answer is asserted.
    Wait-Until { $script:p4Chart = Invoke-InvAs $p4.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IND-AS' }; $script:p4Chart.Code -ne 503 } 60 'permission service ready'
    $chart = $script:p4Chart
    Assert-Equal 200 $chart.Code "chart STANDARD-IND-AS ($($chart.Body))"
    $applied = Invoke-InvAs $p4.Admin POST "$p4Events/mapping-sets/JEWELLERY-RETAIL-IND-AS/apply" @{ version = $null }
    Assert-Equal 200 $applied.Code "mapping set applied ($($applied.Body))"
    # 108 since C14a (v2 adds the OLD_GOLD_RECEIVED and OLD_GOLD_BALANCE_RETURNED rules; v1 had 100); 112 since C14b (v3 adds the invoice's four old-gold rules).
    Assert-Equal '112|0' (Get-SqlScalar "select count(*) filter (where specificity = 0 and active)||'|'||count(*) filter (where specificity > 0) from acctcfg.accounting_event_mappings where organization_id = '$($p4.Company)';" $p4Cfg) 'only the 112 company-wide rules of the set (v3)'

    $year = Invoke-InvAs $p4.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$p4FyStart"; startDate = "$p4FyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $p4.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $p4.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $p4.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $gst3 = @((Invoke-InvAs $p4.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST3')[0].id
    $reg = Invoke-InvAs $p4.Admin POST "$tax/registrations" @{ unitId = $p4.Company; gstin = (New-P4xGstin '32' 1); registrationType = 'Regular'; legalName = "RT exit 4 $p4Tag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $reg.Code "registration Kerala ($($reg.Body))"

    Assert-Equal 200 (Invoke-InvAs $p4.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($code in 'BULLION', 'CHAIN', 'NECKLACE', 'RING') { $p4[$code] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($p4.Company)' and code = '$code';" }
    Set-P4xCategory 'CHAIN' @{ makingBasis = 'PerGram'; makingValue = 450; wastagePercent = 5; hallmarkCharge = 45; taxCodeId = $gst3 }
    Set-P4xCategory 'NECKLACE' @{ taxCodeId = $gst3 }
    Set-P4xCategory 'BULLION' @{ taxCodeId = $gst3 }
    Set-P4xCategory 'RING' @{ huidRequired = $false; taxCodeId = $gst3 }
    $p4.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($p4.Company)' and code = 'XAU';"
    $p4.P24 = Get-InvScalar "select id from inventory.purities where metal_id = '$($p4.XAU)' and code = '24K';"
    $p4.P22 = Get-InvScalar "select id from inventory.purities where metal_id = '$($p4.XAU)' and code = '22K';"
    foreach ($b in 'B1', 'B2') {
        $w = Invoke-InvAs $p4.Admin POST "$InvApi/warehouses" @{ unitId = $p4[$b]; code = "P4X$b$p4Tag"; name = "RT exit $b" }
        Assert-Equal 201 $w.Code "warehouse $b ($($w.Body))"
        $l = Invoke-InvAs $p4.Admin POST "$InvApi/locations" @{ warehouseId = $w.Json.data.id; code = "SR$b"; name = "RT exit showroom $b"; type = 'Showroom'; partyId = $null }
        Assert-Equal 201 $l.Code "showroom $b ($($l.Body))"
        $p4["SR$($b.Substring(1))"] = $l.Json.data.id
    }

    foreach ($a in @(@('Receivable', '1131'), @('Payable', '2122'), @('BankLedger', '1142'), @('CashLedger', '1141'))) {
        $p4[$a[0]] = Get-P4xAccount $a[1]
        Assert-True ([bool]$p4[$a[0]]) "Ind AS chart account $($a[1])"
    }
    $kerala = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 4'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    $karnataka = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 9'; city = 'Bengaluru'; region = 'Karnataka'; postalCode = '560001'; countryCode = 'IN' })
    $terms = [ordered]@{ creditDays = 45; creditLimit = $null; defaultPaymentMode = 'BankTransfer'; earlyDiscountPercent = 2; earlyDiscountDays = 10 }
    $p4.S1Gstin = New-P4xGstin '32' 11
    $s1 = New-RtParty $p4.Admin @{ code = "S1-$p4Tag"; name = "RT exit supplier $p4Tag"; partyType = 'Supplier'; supplierType = 'Trade'; registrationType = 'Registered'; gstin = $p4.S1Gstin
        stateCode = $null; terms = $terms; payableAccountId = $p4.Payable; addresses = $kerala }
    Assert-Equal 201 $s1.Code "supplier S1 ($($s1.Body))"
    $p4.S1 = $s1.Json.data.id
    $k1 = New-RtParty $p4.Admin @{ code = "K1-$p4Tag"; name = "RT exit karigar $p4Tag"; partyType = 'Supplier'; supplierType = 'JobWorker'; registrationType = 'Unregistered'; gstin = $null
        stateCode = '32'; creditDays = 30; payableAccountId = $p4.Payable; addresses = $kerala }
    Assert-Equal 201 $k1.Code "karigar K1 ($($k1.Body))"
    $p4.K1 = $k1.Json.data.id
    $c1 = New-RtParty $p4.Admin @{ code = "C1-$p4Tag"; name = "RT exit customer $p4Tag"; partyType = 'Customer'; creditDays = 30; receivableAccountId = $p4.Receivable; addresses = $kerala }
    Assert-Equal 201 $c1.Code "customer C1 ($($c1.Body))"
    $p4.C1 = $c1.Json.data.id
    $p4.C2Gstin = New-P4xGstin '29' 12
    $c2 = New-RtParty $p4.Admin @{ code = "C2-$p4Tag"; name = "RT exit B2B customer $p4Tag"; partyType = 'Customer'; registrationType = 'Registered'; gstin = $p4.C2Gstin; stateCode = $null
        creditDays = 30; receivableAccountId = $p4.Receivable; addresses = $karnataka }
    Assert-Equal 201 $c2.Code "customer C2 Karnataka ($($c2.Body))"
    $p4.C2 = $c2.Json.data.id
    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $p4.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $p4.BankLedger; name = "RT exit bank $p4Tag"; bankName = 'RT Bank'; accountNumber = '004455667788'; routingCode = 'RTBK0004455' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $p4.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $p4.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $p4.CashLedger; name = "RT exit cash $p4Tag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    Assert-Equal 200 (Set-InvSetting $p4.Admin 'purchasing.bill.attachment-required' $false).Code 'bills without attachments'
    Assert-Equal 200 (Set-InvSetting $p4.Admin 'sales.kyc.threshold-amount' 0).Code 'KYC threshold off (the X2 invoice is above 2,00,000)'
    Start-Sleep -Seconds 3   # the settings cache of Purchasing is invalidated by the settings event

    Set-P4xBoardRate 14462 '13260'
    $p4.Today = "$((Invoke-P4xSales GET 'form/options').Json.data.today)".Substring(0, 10)

    # Users for X9: B2 only (data scope), operating keys without cost / tax-id reveal, and a member without any permission.
    $p4.B2User = New-InvUser "$($p4Tag)x" $p4.Company 'b2' @('sales.invoice.view', 'sales.order.view', 'purchasing.bill.view', 'inventory.stock.view', 'reports.sales.view')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($p4.B2User.Id)/data-scopes?organizationId=$($p4.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $p4.B2; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B2 ($($scope.Body))"
    $p4.NoCost = New-InvUser "$($p4Tag)x" $p4.Company 'nocost' @('sales.invoice.view', 'inventory.stock.view', 'parties.customer.view', 'parties.supplier.view', 'accounts.party.view')
    $p4.Outsider = New-InvUser "$($p4Tag)x" $p4.Company 'outsider' @()
}

Invoke-TestCase 'P4-EX-01' 'X1 (deep: SO-01, SI-01, RC-04): the client invoice (Kerala customer, B2C) prices to 1,83,664.66 (metal 1,64,424.00, wastage 8,221.20, making 5,580.00, hallmarking 90.00, CGST / SGST 2,674.73) and posts a balanced journal on the set accounts; inter-state supply gives IGST 5,349.46' {
    $tags = New-P4xPieces 'B1' 'CHAIN' 2 6.2
    $body = New-P4xInvoiceBody $p4.C1 @($tags | ForEach-Object { New-P4xLine $_ })
    $t = Get-P4xPreview $body
    Assert-Equal 'False|164424|8221.2|5580|90|178315.2|2674.73|2674.73|0|183664.66' "$($t.interState)|$(Format-InvNumber $t.metalValue)|$(Format-InvNumber $t.valueAddition)|$(Format-InvNumber $t.making)|$(Format-InvNumber $t.hallmarking)|$(Format-InvNumber $t.taxable)|$(Format-InvNumber $t.cgst)|$(Format-InvNumber $t.sgst)|$(Format-InvNumber $t.igst)|$(Format-InvNumber $t.total)" 'SI-CALC-01 preview'
    $inv = Publish-P4xInvoice (New-P4xInvoiceDraft $body @(New-P4xTender 'Card' 183664.66 $p4.Bank))
    Assert-Equal '183664.66' (Format-P4xAmount $inv.total) 'posted total = preview'
    $p4.Si1 = $inv.id; $p4.Si1Number = $inv.number
    $j = Get-P4xEngine "select sum(l.debit)::numeric(19,2)||'|'||sum(l.credit)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$(Get-P4xAccount '2131')'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$(Get-P4xAccount '2132')'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$(Get-P4xAccount '4100')'), 0)::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($p4.Company)' and j.number = '$($inv.journalNumber)';"
    Assert-Equal '367329.32|367329.32|2674.73|2674.73|178315.20' $j 'revenue journal balanced: Cr CGST 2131 / SGST 2132, Cr sales 4100 1,78,315.20 (party Dr and the card tender)'

    $line = New-P4xOrderLine @{ categoryId = $p4.CHAIN; purityId = $p4.P22; estNetWeight = 12.4; pieces = 2 }
    $i = Invoke-P4xSales POST 'price/preview' @{ unitId = $p4.B1; customerId = $p4.C2; date = $null; orderId = $null; lines = @($line) }
    Assert-Equal 200 $i.Code "inter-state price preview ($($i.Body))"
    Assert-Equal 'True|0|0|5349.46|183664.66' "$($i.Json.data.interState)|$(Format-InvNumber $i.Json.data.cgst)|$(Format-InvNumber $i.Json.data.sgst)|$(Format-InvNumber $i.Json.data.igst)|$(Format-InvNumber $i.Json.data.total)" 'Karnataka customer from the Kerala branch: IGST 5,349.46 instead of CGST / SGST'
}

Invoke-TestCase 'P4-EX-02' 'X2 (deep: SO-03, SI-10): a rate-fixed order invoiced after the board rate rose uses the locked 13,260 for the locked 44.000 g (tolerance 10 %) and the board rate for the rest; an unfixed order uses the invoice-date rate' {
    $fixed = New-P4xOrder @((New-P4xOrderLine @{ categoryId = $p4.NECKLACE; estGrossWeight = 42.5; estNetWeight = 40; pieces = 1; estStoneValue = 25000; stoneDetails = 'RT rubies' })) 'Fixed'
    $lock = @($fixed.rateLocks)[0]
    Assert-Equal '13260|44' "$(Format-InvNumber $lock.ratePerGram)|$(Format-InvNumber $lock.lockedNetWeight)" '44.000 g of 22K locked at 13,260 (40 g + 10 % tolerance)'
    $unfixed = New-P4xOrder @((New-P4xOrderLine @{ categoryId = $p4.CHAIN; estNetWeight = 6.2; pieces = 1 })) 'Unfixed'
    $necklace = @(New-P4xPieces 'B1' 'NECKLACE' 1 45.5)[0]
    $chain = @(New-P4xPieces 'B1' 'CHAIN' 1 6.2)[0]
    Set-P4xBoardRate 14614 '13400'
    try {
        $a = Publish-P4xInvoice (New-P4xInvoiceDraft (New-P4xInvoiceBody $p4.C1 @(New-P4xLine $necklace @($fixed.lines)[0].id) $fixed.id))
        $l = @($a.lines)[0]
        Assert-Equal 'OrderPiece|Locked|13260|44|13400|603540' "$($l.kind)|$($l.rateSource)|$(Format-InvNumber $l.lockedRate)|$(Format-InvNumber $l.lockedWeight)|$(Format-InvNumber $l.rate)|$(Format-InvNumber $l.metalValue)" 'locked line: 44.000 x 13,260 + 1.500 x 13,400 = 6,03,540'
        Assert-Equal 'Invoiced|44' "$((Invoke-P4xSales GET "orders/$($fixed.id)").Json.data.status)|$(Format-InvNumber @((Invoke-P4xSales GET "orders/$($fixed.id)").Json.data.rateLocks)[0].invoicedWeight)" 'fixed order invoiced, lock used'
        $b = Publish-P4xInvoice (New-P4xInvoiceDraft (New-P4xInvoiceBody $p4.C1 @(New-P4xLine $chain @($unfixed.lines)[0].id) $unfixed.id))
        $l = @($b.lines)[0]
        Assert-Equal 'OrderPiece|Board|13400|83080' "$($l.kind)|$($l.rateSource)|$(Format-InvNumber $l.rate)|$(Format-InvNumber $l.metalValue)" 'unfixed order at the invoice-date board rate (6.200 x 13,400)'
    }
    finally { Set-P4xBoardRate 14462 '13260' }
}

Invoke-TestCase 'P4-EX-03' 'X3 (deep: SI-02, SI-11, ST-03, SI-08): a tag on a draft cannot be sold on another (409 stock.piece_reserved); a piece of a HUID-required category without HUID cannot be sold (422 piece.huid_missing); the sale posts one COGS journal, also after the stock event is redelivered' {
    $tag = @(New-P4xPieces 'B1' 'CHAIN' 1 6.2)[0]
    $draft = New-P4xInvoiceDraft (New-P4xInvoiceBody $p4.C1 @(New-P4xLine $tag))
    $second = New-P4xInvoiceBody $p4.C2 @(New-P4xLine $tag)
    $second.tenders = @(New-P4xTender 'Credit' 1000)
    Assert-InvError (Invoke-P4xSales POST 'invoices' $second) 409 'stock.piece_reserved' 'the held tag on another draft'

    $ring = @(New-P4xPieces 'B1' 'RING' 1 4 -NoHuid)[0]
    Set-P4xCategory 'RING' @{ huidRequired = $true }
    $ringBody = New-P4xInvoiceBody $p4.C1 @(New-P4xLine $ring)
    $ringBody.tenders = @(New-P4xTender 'Credit' 1000)
    Wait-Until { $p4r = Invoke-P4xSales POST 'invoices' $ringBody; $p4r.Code -eq 422 -and (@($p4r.Json.errors | ForEach-Object { $_.code }) -contains 'piece.huid_missing') } 30 'ring without HUID refused (422 piece.huid_missing)'

    $inv = Publish-P4xInvoice $draft
    $p4.Si3 = $inv.id
    Wait-Until { (Get-InvScalar "select status||'|'||accounting_status from inventory.stock_documents where source_document_id = '$($inv.id)';") -eq 'Posted|Posted' } 120 'Sale stock document Posted with its COGS'
    $sale = Get-InvScalar "select id from inventory.stock_documents where source_document_id = '$($inv.id)';"
    $p4.Sale = $sale
    $cogs = { Get-P4xEngine "select count(*) from engine.journals where organization_id = '$($p4.Company)' and source_module = 'Inventory' and source_document_id::text = '$sale';" }
    Assert-Equal '1' (& $cogs) 'one COGS journal'
    $pieces = @($inv.lines | ForEach-Object { @{ lineId = $_.id; lineNo = $_.lineNo; pieceId = $_.pieceId; tagNumber = $_.tagNo } })
    $payload = @{ organizationId = $p4.Company; invoiceId = $inv.id; invoiceNumber = $inv.number; unitId = $p4.B1; invoiceDate = $inv.invoiceDate; pieces = @($pieces) }
    $r = Invoke-Api POST $p4Harness (@{ contract = 'SalesTaxInvoicePostedV1'; payload = $payload; eventId = $null } | ConvertTo-Json -Compress -Depth 8)
    Assert-Equal 200 $r.Code "stock event redelivered ($($r.Body))"
    Start-Sleep -Seconds 5
    Assert-Equal '1|1' "$(Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($inv.id)';")|$(& $cogs)" 'still one Sale document and one COGS journal'
}

Invoke-TestCase 'P4-EX-08' 'X8 (deep: SO-08, SI-12, SI-14): a booking advance received on an order is adjusted on its invoice; the advance open item is fully allocated (0.00, Settled) and the order holds no advance' {
    $order = New-P4xOrder @((New-P4xOrderLine @{ categoryId = $p4.CHAIN; estNetWeight = 6.2; pieces = 1 })) 'Unfixed' @{ amount = 10000; mode = 'Upi'; bankAccountId = $p4.Bank; reference = "UPI-P4X-$p4Tag" }
    $p4Order = $order.id
    Wait-Until { $p4o = (Invoke-P4xSales GET "orders/$p4Order").Json.data; "$(@($p4o.advances).Count)|$(@($p4o.advances)[0].accountingStatus)" -eq '1|Posted' } 120 'order advance Posted'
    $advance = @((Invoke-P4xSales GET "orders/$p4Order").Json.data.advances)[0]
    Assert-Equal '10000.00|Open' (Get-P4xOpen $p4.C1 $advance.number 'Cr') 'advance open item 10,000 before the invoice'
    $chain = @(New-P4xPieces 'B1' 'CHAIN' 1 6.2)[0]
    $body = New-P4xInvoiceBody $p4.C1 @(New-P4xLine $chain @($order.lines)[0].id) $order.id
    $total = [decimal](Get-P4xPreview $body).total
    $inv = Publish-P4xInvoice (New-P4xInvoiceDraft $body @((New-P4xTender 'Advance' 10000 $null $advance.number), (New-P4xTender 'Credit' ($total - 10000))))
    Assert-Equal '0.00|Settled' (Get-P4xOpen $p4.C1 $advance.number 'Cr') 'advance open item fully allocated'
    $after = (Invoke-P4xSales GET "orders/$p4Order").Json.data
    Assert-Equal 'Invoiced|0|10000' "$($after.status)|$(Format-InvNumber $after.advanceHeld)|$(Format-InvNumber @($after.advances)[0].adjustedAmount)" 'order invoiced, advance adjusted, nothing held'
    Assert-Equal "$(Format-P4xAmount ($total - 10000))|PartlyAllocated" (Get-P4xOpen $p4.C1 $inv.number 'Dr') 'invoice open item reduced by the advance (partly allocated)'
}

Invoke-TestCase 'P4-EX-05' 'X5 (deep: SP-03, SP-04, AP-12, RC-05): one supplier payment allocating two bills within the discount days settles both open items with the early discount in its journal; an over-allocation is refused (400 allocation.exceeds_open) and nothing is saved' {
    $a = New-P4xBill 30 433860 'P4XA'
    $b = New-P4xBill 5 72310 'P4XB'
    $p4.Lot = @($a.lines)[0].lotId
    Assert-True ([bool]$p4.Lot) 'bill A received a bullion lot'
    $body = [ordered]@{ unitId = $p4.B1; partyId = $p4.S1; paymentDate = $p4.Today; mode = 'BankTransfer'; bankAccountId = $p4.Bank; instrumentNo = $null; instrumentDate = $null; paidAmount = $null; note = $null
        allocations = @([ordered]@{ documentRef = $a.number; amount = $null; discount = $null }, [ordered]@{ documentRef = $b.number; amount = $null; discount = $null }) }
    $d = Invoke-P4xPurchasing POST 'payments' $body
    Assert-Equal 201 $d.Code "payment draft ($($d.Body))"
    $discount = [decimal]$d.Json.data.discountAmount
    Assert-True ($discount -gt 0) "early discount proposed for the full settlement ($discount)"
    Assert-Equal 200 (Invoke-P4xPurchasing POST "payments/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }).Code 'payment posted'
    $p4.Payment = $d.Json.data.id
    Wait-Until { (Get-P4xPurchasing "select status||'|'||accounting_status from purchasing.supplier_payments where id = '$($p4.Payment)';") -eq 'Posted|Posted' } 150 'payment Posted'
    Assert-Equal '0.00|Settled' (Get-P4xOpen $p4.S1 $a.number 'Cr') 'bill A settled'
    Assert-Equal '0.00|Settled' (Get-P4xOpen $p4.S1 $b.number 'Cr') 'bill B settled'
    $journal = Get-P4xEngine "select id from engine.journals where organization_id = '$($p4.Company)' and source_document_id::text = '$($p4.Payment)';"
    $billsTotal = Get-P4xEngine "select sum(original_amount)::numeric(19,2) from engine.open_items where organization_id = '$($p4.Company)' and party_id = '$($p4.S1)' and side = 'Cr' and document_ref in ('$($a.number)','$($b.number)');"
    Assert-Equal $billsTotal (Get-P4xEngine "select sum(amount)::numeric(19,2) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'the payment journal allocates both bills in full (paid part and early-discount part)'
    $j = Get-P4xEngine "select sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';"
    $paid = [decimal](Invoke-P4xPurchasing GET "payments/$($p4.Payment)").Json.data.paidAmount
    Assert-Equal "$(Format-P4xAmount ($paid + $discount))|$(Format-P4xAmount ($paid + $discount))" $j 'payment journal: Dr payable = Cr bank + Cr early discount'

    $c = New-P4xBill 1 14462 'P4XC'
    $body.allocations = @([ordered]@{ documentRef = $c.number; amount = 20000; discount = $null })
    Assert-InvError (Invoke-P4xPurchasing POST 'payments' $body) 400 'allocation.exceeds_open' 'allocation above the outstanding'
    Assert-Equal '1' (Get-P4xPurchasing "select count(*) from purchasing.supplier_payments where organization_id = '$($p4.Company)';") 'nothing saved'
}

Invoke-TestCase 'P4-EX-07' 'X7 (deep: JW-03, MS-02, MS-05, AP-15): metal issued - (net fine received + allowed wastage) = karigar metal balance; a fine-gold settlement reduces the owed metal by its fine weight and posts the gain / loss (relieved - cost)' {
    $order = Invoke-P4xPurchasing POST 'job-orders' ([ordered]@{ unitId = $p4.B1; partyId = $p4.K1; orderDate = $p4.Today; promisedDate = $null; note = $null; lines = @(
                [ordered]@{ categoryId = $p4.CHAIN; purityId = $null; description = 'RT exit chain'; piecesOrdered = 1; estGrossWeight = $null; estNetWeight = $null; wastagePercent = 6; makingPerGram = $null; stoneDetails = $null }) })
    Assert-Equal 201 $order.Code "job order draft ($($order.Body))"
    $jo = Invoke-P4xPurchasing POST "job-orders/$($order.Json.data.id)/confirm" @{ rowVersion = $order.Json.data.rowVersion }
    Assert-Equal 200 $jo.Code "job order confirmed ($($jo.Body))"
    $issue = Invoke-P4xPurchasing POST 'metal-issues' ([ordered]@{ kind = 'Issue'; unitId = $p4.B1; partyId = $p4.K1; documentDate = $p4.Today; jobOrderId = $jo.Json.data.id; note = $null
            lines = @([ordered]@{ lotId = $p4.Lot; categoryId = $null; purityId = $null; purityPercent = $null; grossWeight = 10.01; locationId = $null }) })
    Assert-Equal 201 $issue.Code "metal issue draft ($($issue.Body))"
    Assert-Equal 200 (Invoke-P4xPurchasing POST "metal-issues/$($issue.Json.data.id)/post" @{ rowVersion = $issue.Json.data.rowVersion }).Code 'metal issue posted'
    $issueId = $issue.Json.data.id
    Wait-Until { (Get-P4xPurchasing "select status||'|'||stock_status||'|'||accounting_status from purchasing.karigar_metal_documents where id = '$issueId';") -eq 'Posted|Issued|Posted' } 150 'metal issue Posted'
    $issued = [decimal](Get-P4xPurchasing "select sum(debit_weight)::numeric(14,3) from purchasing.karigar_metal_ledger where document_id = '$issueId';")
    Assert-True ($issued -gt 0) "fine issued ($issued)"

    $receipt = [ordered]@{ jobOrderId = $jo.Json.data.id; receiptDate = $p4.Today; locationId = $p4.SR1; karigarRef = 'RT-P4X'; note = $null; pieces = @(
            [ordered]@{ jobOrderLineId = @($jo.Json.data.lines)[0].id; description = 'RT exit chain'; grossWeight = 20; stoneWeight = 0; stoneDetails = $null; stoneValue = 0; hallmarkCharge = 0; huid = (New-P4xHuid) }) }
    $p = Invoke-P4xPurchasing POST 'job-receipts/preview' $receipt
    Assert-Equal 200 $p.Code "job receipt preview ($($p.Body))"
    $pv = $p.Json.data
    $netFine = [decimal]$pv.netFineWeight; $allowance = [decimal]$pv.allowanceWeight
    Assert-Equal (($netFine + $allowance).ToString('0.000', $p4Inv)) (([decimal]$pv.consumedWeight).ToString('0.000', $p4Inv)) 'consumed = net fine received + allowed wastage'
    $d = Invoke-P4xPurchasing POST 'job-receipts' $receipt
    Assert-Equal 201 $d.Code "job receipt draft ($($d.Body))"
    Assert-Equal 200 (Invoke-P4xPurchasing POST "job-receipts/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }).Code 'job receipt posted'
    $p4.JobReceipt = $d.Json.data.id
    Wait-Until { (Get-P4xPurchasing "select status||'|'||stock_status||'|'||accounting_status from purchasing.job_receipts where id = '$($p4.JobReceipt)';") -eq 'Posted|Issued|Posted' } 150 'job receipt Posted'
    $fine, $owed, $owedValue = (Get-P4xBalance $p4.K1).Split('|')
    $expected = $issued - ($netFine + $allowance)
    Assert-Equal ($expected.ToString('0.000', $p4Inv)) $fine "karigar metal balance $fine = issued $issued - (net fine $netFine + allowance $allowance)"
    Assert-True ([decimal]$owed -gt 0 -and [decimal]$owedValue -gt 0) "consumption above the metal held is owed ($owed g, $owedValue)"

    $s = Invoke-P4xPurchasing POST 'metal-settlements' ([ordered]@{ unitId = $p4.B1; partyId = $p4.K1; metalId = $p4.XAU; settlementDate = $p4.Today; note = $null; lines = @([ordered]@{ lotId = $p4.Lot; grossWeight = 5.005 }) })
    Assert-Equal 201 $s.Code "settlement draft ($($s.Body))"
    Assert-Equal 200 (Invoke-P4xPurchasing POST "metal-settlements/$($s.Json.data.id)/post" @{ rowVersion = $s.Json.data.rowVersion }).Code 'settlement posted'
    $p4.Settlement = $s.Json.data.id
    Wait-Until { (Get-P4xPurchasing "select status||'|'||stock_status||'|'||accounting_status from purchasing.metal_settlements where id = '$($p4.Settlement)';") -eq 'Posted|Issued|Posted' } 150 'settlement Posted'
    $settledFine, $relieved, $cost, $gainLoss = (Get-P4xPurchasing "select total_fine_weight::numeric(14,3)||'|'||payable_relieved::numeric(19,2)||'|'||inventory_cost::numeric(19,2)||'|'||gain_loss::numeric(19,2) from purchasing.metal_settlements where id = '$($p4.Settlement)';").Split('|')
    $owedAfter = (Get-P4xBalance $p4.K1).Split('|')[1]
    Assert-Equal (([decimal]$owed - [decimal]$settledFine).ToString('0.000', $p4Inv)) $owedAfter "owed metal reduced by the settled fine weight ($settledFine)"
    Assert-Equal (Format-P4xAmount ([decimal]$relieved - [decimal]$cost)) $gainLoss 'gain / loss = payable relieved - inventory cost'
    $journal = Get-P4xEngine "select count(*)||'|'||coalesce(sum(l.debit), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit), 0)::numeric(19,2)||'|'||count(*) filter (where $([decimal]$gainLoss) <> 0 and (l.debit = abs($([decimal]$gainLoss)) or l.credit = abs($([decimal]$gainLoss)))) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id::text = '$($p4.Settlement)';"
    $count, $dr, $cr, $glLines = $journal.Split('|')
    Assert-True ([int]$count -ge 2 -and $dr -eq $cr) "settlement journal balanced ($journal)"
    if ([decimal]$gainLoss -ne 0) { Assert-True ([int]$glLines -ge 1) "gain / loss line of $gainLoss in the settlement journal ($journal)" }
}

Invoke-TestCase 'P4-EX-04' 'X4 (deep: SI-08, AP-02, RC-10, P2B-EX-02): accounting events of an invoice, a bill, a payment, a job receipt, a settlement and a sale issue delivered 3 times with their ids -> one journal each; every posted source event of company A has exactly one journal; a missing mapping gives a posting exception that is reprocessed after the fix' {
    $doc = { param($Type, $Id, $Number, $Party, $Module) @{ organizationUnitId = $p4.B1; sourceModule = $Module; sourceDocumentType = $Type; sourceDocumentId = $Id; documentNumber = $Number; documentDate = $p4.Today
            narration = 'RT exit redelivery'; partyId = $Party; bankAccountId = $null; paymentMethod = $null; dueDate = $null } }
    $bill = Get-P4xPurchasing "select id from purchasing.purchase_bills where organization_id = '$($p4.Company)' order by created_at limit 1;"
    $events = @(
        @('SalesTaxInvoiceAccountingPostedV1', (Get-P4xSales "select event_id from sales.sales_accounting_events where invoice_id = '$($p4.Si3)' and event_code = 'SALES_TAX_INVOICE_POSTED';"), (& $doc 'SalesInvoice' $p4.Si3 'RT' $p4.C1 'Sales')),
        @('PurchaseBillAccountingPostedV1', (Get-P4xPurchasing "select event_id from purchasing.purchase_accounting_events where bill_id = '$bill';"), (& $doc 'SupplierBill' $bill 'RT' $p4.S1 'Purchasing')),
        @('SupplierPaymentAccountingPostedV1', (Get-P4xPurchasing "select event_id from purchasing.purchase_accounting_events where payment_id = '$($p4.Payment)';"), (& $doc 'SupplierPayment' $p4.Payment 'RT' $p4.S1 'Purchasing')),
        @('JobWorkReceiptAccountingPostedV1', (Get-P4xPurchasing "select event_id from purchasing.purchase_accounting_events where job_receipt_id = '$($p4.JobReceipt)';"), (& $doc 'JobReceipt' $p4.JobReceipt 'RT' $p4.K1 'Purchasing')),
        @('MetalSettlementAccountingPostedV1', (Get-P4xPurchasing "select event_id from purchasing.purchase_accounting_events where settlement_id = '$($p4.Settlement)';"), (& $doc 'MetalSettlement' $p4.Settlement 'RT' $p4.K1 'Purchasing')),
        @('StockIssuedForSaleV1', (Get-InvScalar "select event_id from inventory.stock_accounting_events where document_id = '$($p4.Sale)';"), (& $doc 'StockIssue' $p4.Sale 'RT' $null 'Inventory')))
    foreach ($e in $events) {
        Assert-True ([bool]$e[1]) "source event of $($e[0])"
        foreach ($n in 1..2) { Send-P4xEvent $e[0] @{ document = $e[2]; lines = @(@{ component = 'Gross'; amount = 1; itemCategory = $null }); allocations = @() } $e[1] }
    }
    Start-Sleep -Seconds 5
    foreach ($e in $events) {
        Assert-Equal '1|1' (Get-P4xEngine "select (select count(*) from engine.journals where source_event_id = '$($e[1])')||'|'||(select count(*) from engine.processed_accounting_events where source_event_id = '$($e[1])');") "$($e[0]) delivered 3 times: one journal, processed once"
    }
    Assert-Equal '0' (Get-P4xEngine "select count(*) from (select source_event_id from engine.journals where organization_id = '$($p4.Company)' and source_event_id is not null group by source_event_id having count(*) > 1) d;") 'no source event of company A has two journals'
    $ids = @(Invoke-Sql "select event_id from sales.sales_accounting_events where organization_id = '$($p4.Company)' and status = 'Posted';" -Scalar -Database $p4Sales) +
        @(Invoke-Sql "select event_id from purchasing.purchase_accounting_events where organization_id = '$($p4.Company)' and status = 'Posted';" -Scalar -Database $p4Purchasing) +
        @(Invoke-Sql "select event_id from inventory.stock_accounting_events where organization_id = '$($p4.Company)' and status = 'Posted';" -Scalar -Database $InvDb) | Where-Object { $_ }
    Assert-True ($ids.Count -ge 12) "posted source events of company A ($($ids.Count))"
    $list = ($ids | ForEach-Object { "'$_'" }) -join ','
    Assert-Equal "$($ids.Count)" (Get-P4xEngine "select count(distinct source_event_id) from engine.journals where source_event_id in ($list);") 'every posted source event has its journal'

    # Missing mapping (RC-10 pattern): the set rule for a stock increase deactivated, an adjustment -> exception; rule back + reprocess -> journal.
    $rule = @((Invoke-InvAs $p4.Admin GET "$p4Events/mappings?eventCode=STOCK_ADJUSTMENT_POSTED").Json.data | Where-Object { $_.component -eq 'Increase' -and $_.side -eq 'Dr' -and $_.active })[0]
    Assert-True ([bool]$rule) 'the set rule STOCK_ADJUSTMENT_POSTED Increase Dr'
    $off = Invoke-InvAs $p4.Admin POST "$p4Events/mappings/$($rule.id)/deactivate" @{ rowVersion = $rule.rowVersion }
    Assert-Equal 200 $off.Code "rule deactivated ($($off.Body))"
    $exception = $null
    try {
        $adj = Invoke-InvAs $p4.Admin POST "$InvApi/stock/adjustments" ([ordered]@{ unitId = $p4.B1; documentDate = $null; reason = 'RT exit unmapped'; note = $null; targetLocationId = $null; sourceLocationId = $null
                sourceLotId = $null; lines = @([ordered]@{ kind = $null; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $p4.Lot; categoryId = $null; designId = $null; purityId = $null; description = $null
                        stoneDetails = $null; purityPercent = $null; grossWeight = 0.5; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $null }) })
        Assert-Equal 201 $adj.Code "adjustment draft ($($adj.Body))"
        Assert-Equal 200 (Invoke-InvAs $p4.Admin POST "$InvApi/stock/adjustments/$($adj.Json.data.id)/submit" @{ rowVersion = $adj.Json.data.rowVersion }).Code 'adjustment submitted'
        $p4.Adjustment = $adj.Json.data.id
        Wait-Until { (Get-InvScalar "select status||'|'||accounting_status from inventory.stock_documents where id = '$($p4.Adjustment)';") -eq 'Posted|Failed' } 90 'adjustment Posted, accounting Failed'
        $exception = Get-P4xEngine "select id from engine.posting_exceptions where organization_id = '$($p4.Company)' and status = 'Open' and event_code = 'STOCK_ADJUSTMENT_POSTED';"
        Assert-True ([bool]$exception) 'an open posting exception'
        Assert-Equal 'mapping.missing|0' (Get-P4xEngine "select reason_code||'|'||(select count(*) from engine.journals j where j.source_event_id = e.source_event_id) from engine.posting_exceptions e where id = '$exception';") 'reason mapping.missing, no journal'
    }
    finally {
        $on = Invoke-InvAs $p4.Admin POST "$p4Events/mappings/$($rule.id)/reactivate" @{ rowVersion = $off.Json.data.rowVersion }
        Assert-Equal 200 $on.Code "rule reactivated ($($on.Body))"
    }
    $r = Invoke-InvAs $p4.Admin POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$exception/reprocess"
    Assert-Equal "200|True|Reprocessed" "$($r.Code)|$($r.Json.data.posted)|$($r.Json.data.status)" "exception reprocessed ($($r.Body))"
    Wait-Until { (Get-InvScalar "select accounting_status from inventory.stock_documents where id = '$($p4.Adjustment)';") -eq 'Posted' } 90 'adjustment accounting Posted after the reprocess'
    Assert-Equal '1' (Get-P4xEngine "select count(*) from engine.journals j join engine.posting_exceptions e on e.source_event_id = j.source_event_id where e.id = '$exception';") 'one journal after the reprocess'
}

Invoke-TestCase 'P4-EX-06' 'X6 (deep: RC-05b, RC-07..RC-09): after the opening stock is booked, the operational reconciliation is Matched in D, S, M, O, K; stock value = GL 1114 + 1116; karigar owed value (Purchasing) = GL 2139; no open item differs from its control account' {
    $p4.Recon = $p4.Admin
    $opening = Get-InvScalar "select coalesce(sum(p.cost_total), 0)::numeric(19,2) from inventory.stock_pieces p join inventory.stock_documents d on d.id = p.source_document_id where p.organization_id = '$($p4.Company)' and d.document_type = 'Receipt';"
    Assert-True ([decimal]$opening -gt 0) "opening receipts of company A ($opening; opening receipts publish no accounting event, W5)"
    $lines = @([ordered]@{ ledgerAccountId = (Get-P4xAccount '1114'); debit = [decimal]$opening; credit = 0; description = 'RT exit opening stock' }, [ordered]@{ ledgerAccountId = (Get-P4xAccount '3230'); debit = 0; credit = [decimal]$opening; description = 'RT exit opening stock' })
    $d = Invoke-InvAs $p4.Admin POST "$GatewayUrl/api/v1/accounts/journals" ([ordered]@{ journalDate = $p4.Today; narration = 'RT exit opening stock'; lines = $lines })
    Assert-Equal 201 $d.Code "opening journal draft ($($d.Body))"
    $jid = $d.Json.data.id
    Assert-Equal 200 (Invoke-InvAs $p4.Admin POST "$GatewayUrl/api/v1/accounts/journals/$jid/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'journal submitted'
    Wait-Until { (Invoke-InvAs $p4.Admin GET "$GatewayUrl/api/v1/accounts/journals/$jid").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-InvAs $p4.Admin POST "$GatewayUrl/api/v1/accounts/journals/$jid/post").Code 'opening journal posted'

    $start = Invoke-InvAs $p4.Admin POST "$p4Recon/runs" @{ from = "$p4FyStart-04-01"; to = $p4.Today }
    Assert-Equal 202 $start.Code "operational reconciliation requested ($($start.Body))"
    $runId = $start.Json.data.runId
    Wait-Until { (Invoke-InvAs $p4.Admin GET "$p4Recon/runs/$($runId)?pageSize=100").Json.data.run.outcome -ne 'Running' } 180 'reconciliation finished'
    $detail = (Invoke-InvAs $p4.Admin GET "$p4Recon/runs/$($runId)?pageSize=100").Json.data
    $run = $detail.run
    $drift = (@($detail.differences.items | Where-Object { -not $_.information } | ForEach-Object { "$($_.check):$($_.kind):$($_.documentType)" }) | Sort-Object) -join ','
    # C14b: check C (customer old-gold payable) added after M.
    Assert-Equal 'Matched|0|0|0|0|0|0' "$($run.outcome)|$($run.differencesDocuments)|$($run.differencesStock)|$($run.differencesPayable)|$($run.differencesCustomerMetal)|$($run.differencesOpenItems)|$($run.differencesStockLegs)" "Matched in every check (drift: $drift; reason: $($run.failureReason))"
    Assert-Equal '0|0' "$($run.openExceptions)|$($run.pendingEvents)" 'no open exception or pending event'
    $gl = { param([string] $Codes, [string] $Sign) Get-P4xEngine "select coalesce(sum($Sign), 0)::numeric(19,2) from engine.gl_entries g where g.organization_id = '$($p4.Company)' and g.ledger_account_id in (select unnest(array[$Codes]::uuid[]));" }
    $stockGl = & $gl "'$(Get-P4xAccount '1114')','$(Get-P4xAccount '1116')'" 'g.base_debit - g.base_credit'
    $payableGl = & $gl "'$(Get-P4xAccount '2139')'" 'g.base_credit - g.base_debit'
    Assert-Equal "$stockGl|$stockGl" "$(Format-P4xAmount $run.stockExpected)|$(Format-P4xAmount $run.stockGl)" 'Inventory valuation = GL inventory accounts 1114 + 1116'
    $owed = Get-P4xPurchasing "select coalesce(sum(owed_value), 0)::numeric(19,2) from purchasing.karigar_metal_balances where organization_id = '$($p4.Company)';"
    Assert-Equal "$payableGl|$payableGl" "$owed|$(Format-P4xAmount $run.payableExpected)" 'karigar owed value in Purchasing = GL metal payable 2139'
    Assert-True ([decimal]$stockGl -gt 0 -and [decimal]$payableGl -gt 0) "stock ($stockGl) and owed metal ($payableGl) are not zero"
}

Invoke-TestCase 'P4-EX-09' 'X9 (deep: SO-06, SI-07, ST-11, ST-12, MS-06, OR-08): every operation of the Party, Inventory, Purchasing, Sales and Reporting OpenAPI documents refuses a member without permission (403); a B2 user sees no B1 stock, document or report row; cost null and GSTIN masked without the keys' {
    $services = [ordered]@{ Party = $PartyUrl; Inventory = $InventoryUrl; Purchasing = $PurchasingUrl; Sales = $SalesUrl; Reporting = $ReportingUrl }
    $auth = @{ Authorization = "Bearer $($p4.Outsider.Token)" }
    # Operations whose permission is checked inside the use case validate their input (and find the record) first, so a
    # random id or an empty body answers 400 / 404 before the permission check. They are probed with a real record of
    # company A and a valid body, as a member with the key would send them; the answer must then be 403.
    $c1 = Get-RtPartyInput $p4.Admin $p4.C1
    $c1State = { Get-SqlScalar "select count(*)||'|'||max(snapshot_version)||'|'||bool_and(active) from party.parties where id = '$($p4.C1)';" 'nexora_party' }
    $c1Before = & $c1State
    $kycType = @((Invoke-InvAs $p4.Admin GET "$GatewayUrl/api/v1/parties/form-options").Json.data.kycTypes | Where-Object code -eq 'AADHAAR')[0].id
    $newParty = ConvertTo-RtPartyInput @{ code = "C9-$p4Tag"; name = "RT exit probe $p4Tag"; partyType = 'Customer'; creditDays = 30; receivableAccountId = $p4.Receivable
        addresses = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 9'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' }) }
    $previewLine = [ordered]@{ id = $null; description = $null; categoryId = $p4.CHAIN; purityId = $p4.P22; estGrossWeight = $null; estNetWeight = 6.2; pieces = 1
        makingValue = $null; wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    $probe = @{
        'Party POST /api/v1/parties'                  = @{ Body = $newParty }
        'Party PUT /api/v1/parties/{id}'              = @{ Body = @{ party = $c1.Input; rowVersion = $c1.RowVersion } }
        'Party POST /api/v1/parties/walk-in'          = @{ Body = @{ unitId = $p4.B2; receivableAccountId = $p4.Receivable } }
        'Party POST /api/v1/parties/{id}/deactivate'  = @{ Body = @{ rowVersion = $c1.RowVersion } }
        'Party POST /api/v1/parties/{id}/reactivate'  = @{ Body = @{ rowVersion = $c1.RowVersion } }
        'Party POST /api/v1/parties/{id}/kyc'         = @{ Body = @{ kycTypeId = $kycType; number = '234567890123'; documentId = $null } }
        'Sales POST /api/v1/sales/price/preview'      = @{ Body = @{ unitId = $p4.B1; customerId = $p4.C1; date = $null; orderId = $null; lines = @($previewLine) } }
        'Reporting POST /api/v1/reports/{report}/export-log' = @{ Body = @{ format = 'csv'; parameters = @{ from = $p4.Today; to = $p4.Today }; rowCount = 1; unitIds = @() } }
        'Reporting GET /api/v1/reports/form'          = @{ Query = '?report=sales-register' }
        'Reporting GET /api/v1/reports/form/parties'  = @{ Query = '?report=sales-register&partyType=Customer' }
    }
    # Exceptions by design, named here and in Phase4_Operational_Services.md section 3: the Development harness routes
    # (/test/, /dev/; refused by their own keys or 404 outside their use), and GET parties/migration/mode, which any
    # signed-in member of the company may ask (the Masters screens need it); it answers only whether the company is migrated.
    $byDesign = @{ 'Party GET /api/v1/parties/migration/mode' = 200 }
    $mismatch = [Collections.Generic.List[string]]::new()
    $checked = 0
    foreach ($svc in $services.Keys) {
        $doc = Invoke-Api GET "$($services[$svc])/openapi/v1.json" -NoAuth
        Assert-Equal 200 $doc.Code "$svc OpenAPI document (Development)"
        foreach ($path in $doc.Json.paths.PSObject.Properties) {
            $route = $path.Name -replace '\{report\}', 'sales-register'
            $route = if ($svc -eq 'Party') { $route -replace '\{[^}]+\}', $p4.C1 } else { $route -replace '\{[^}]+\}', ([guid]::NewGuid().ToString()) }
            foreach ($op in $path.Value.PSObject.Properties | Where-Object { $_.Name -in 'get', 'post', 'put', 'delete', 'patch' }) {
                $method = $op.Name.ToUpper()
                $key = "$svc $method $($path.Name)"
                $p = $probe[$key]
                $url = $services[$svc] + $route + $(if ($p -and $p.Query) { $p.Query } else { '' })
                $body = if ($p -and $p.Body) { $p.Body | ConvertTo-Json -Compress -Depth 8 } elseif ($method -in 'POST', 'PUT', 'PATCH') { '{}' } else { $null }
                $r = Invoke-Api $method $url $body $auth -NoAuth
                $checked++
                $ok = if ($byDesign.ContainsKey($key)) { $r.Code -eq $byDesign[$key] } else { $r.Code -eq 403 -or ($path.Name -match '/(test|dev)/' -and $r.Code -in 403, 404) }
                if (-not $ok) { $mismatch.Add("$key -> $($r.Code)") }
            }
        }
    }
    $mode = Invoke-Api GET "$PartyUrl/api/v1/parties/migration/mode" $null $auth -NoAuth
    Assert-Equal "migrated,organizationId,state|$($p4.Company)" "$((@($mode.Json.data.PSObject.Properties.Name) | Sort-Object) -join ',')|$($mode.Json.data.organizationId)" "migration/mode answers only the migration state of the caller's own company ($($mode.Body))"
    Assert-Equal $c1Before (& $c1State) 'C1 unchanged by the refused probes'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from party.parties where organization_id = '$($p4.Company)' and (code = 'C9-$p4Tag' or (is_walk_in and walk_in_unit_id = '$($p4.B2)'));" 'nexora_party') 'no party created by the refused probes'
    Write-Host "      $checked operations checked" -ForegroundColor DarkGray
    Assert-True ($checked -ge 200) "operations found in the OpenAPI documents ($checked)"
    Assert-Equal '' ($mismatch -join '; ') 'every operation refuses a member without permission (403)'

    # Branch scope: the B2 user sees nothing of B1.
    Assert-Equal 404 (Invoke-InvAs $p4.B2User GET "$GatewayUrl/api/v1/sales/invoices/$($p4.Si1)").Code 'B1 invoice not visible to the B2 user'
    $list = Invoke-InvAs $p4.B2User GET "$GatewayUrl/api/v1/sales/invoices?pageSize=100"
    Assert-Equal 200 $list.Code "B2 invoice list ($($list.Body))"
    Assert-True ($list.Body -notlike "*$($p4.Si1)*") 'B1 invoice absent from the B2 list'
    $billId = Get-P4xPurchasing "select id from purchasing.purchase_bills where organization_id = '$($p4.Company)' order by created_at limit 1;"
    Assert-Equal 404 (Invoke-InvAs $p4.B2User GET "$GatewayUrl/api/v1/purchasing/bills/$billId").Code 'B1 bill not visible to the B2 user'
    $piece = Get-InvScalar "select id from inventory.stock_pieces where organization_id = '$($p4.Company)' and unit_id = '$($p4.B1)' limit 1;"
    Assert-Equal 404 (Invoke-InvAs $p4.B2User GET "$InvApi/stock/pieces/$piece").Code 'B1 piece not visible to the B2 user'
    Wait-Until { (Invoke-InvAs $p4.B2User GET "$GatewayUrl/api/v1/reports/sales-register?from=$($p4.Today)&to=$($p4.Today)&pageSize=50").Code -eq 200 } 120 'sales register answers the B2 user'
    $report = Invoke-InvAs $p4.B2User GET "$GatewayUrl/api/v1/reports/sales-register?from=$($p4.Today)&to=$($p4.Today)&pageSize=50"
    Assert-Equal 0 @($report.Json.data.documents.items | Where-Object documentId -eq $p4.Si1).Count 'no B1 row in the B2 sales register'

    # Masking: cost and GSTIN without inventory.cost.view / parties.taxid.reveal.
    $detail = (Invoke-InvAs $p4.NoCost GET "$InvApi/stock/pieces/$piece").Json.data
    Assert-True ($null -eq $detail.piece.costTotal -and $null -eq $detail.piece.costMetal) 'piece detail without cost'
    $inv = (Invoke-InvAs $p4.NoCost GET "$GatewayUrl/api/v1/sales/invoices/$($p4.Si1)").Json.data
    Assert-True (@($inv.lines | Where-Object { $null -ne $_.cost }).Count -eq 0) 'invoice lines without cost'
    $party = Invoke-InvAs $p4.NoCost GET "$GatewayUrl/api/v1/parties/$($p4.C2)"
    Assert-Equal 200 $party.Code "party detail ($($party.Body))"
    Assert-True ($party.Body -notlike "*$($p4.C2Gstin)*" -and $party.Json.data.gstinMasked -and $party.Json.data.gstinMasked -ne $p4.C2Gstin) 'GSTIN masked without parties.taxid.reveal'
}

Invoke-TestCase 'P4-EX-10' 'X10 (deep: SI-06, CR-09, BR-05, ST-02, PB-06, MS-05): posted invoices, receipts, returns, bills, payments, job receipts, settlements, stock documents, stock movements and active board rates cannot be updated or deleted, even signed in as the service runtime role' {
    # A customer receipt and a sales return of the X3 invoice complete the posted document kinds.
    $si3 = (Invoke-P4xSales GET "invoices/$($p4.Si3)").Json.data
    $item = @((Invoke-P4xSales GET "form/open-debits?customerId=$($p4.C1)&unitId=$($p4.B1)").Json.data | Where-Object documentRef -eq $si3.number)[0]
    Assert-True ([bool]$item) 'the X3 invoice is open on the customer'
    $cr = Invoke-P4xSales POST 'receipts' ([ordered]@{ unitId = $p4.B1; customerId = $p4.C1; mode = 'BankTransfer'; bankAccountId = $p4.Bank; amount = [decimal]$item.openAmount; reference = "NEFT-P4X-$p4Tag"
            chequeNumber = $null; chequeDate = $null; notes = $null; allocations = @(@{ openItemId = $item.id; amount = [decimal]$item.openAmount; discount = $null }) })
    Assert-Equal 201 $cr.Code "receipt draft ($($cr.Body))"
    Assert-Equal 200 (Invoke-P4xSales POST "receipts/$($cr.Json.data.id)/post" @{ rowVersion = $cr.Json.data.rowVersion }).Code 'receipt posted'
    $receipt = $cr.Json.data.id
    Wait-Until { $p4x = (Invoke-P4xSales GET "receipts/$receipt").Json.data; "$($p4x.status)|$($p4x.accountingStatus)" -eq 'Posted|Posted' } 120 'receipt Posted'
    $line = @($si3.lines)[0].id
    $rp = Invoke-P4xSales POST 'returns/preview' @{ invoiceId = $p4.Si3; invoiceLineIds = @($line); returnId = $null }
    Assert-Equal 200 $rp.Code "return preview ($($rp.Body))"
    $refund = [decimal]$rp.Json.data.refundableMax
    $tenders = @([ordered]@{ mode = 'BankTransfer'; amount = $refund; bankAccountId = $p4.Bank; reference = $null })
    if ([decimal]$rp.Json.data.total -gt $refund) { $tenders += [ordered]@{ mode = 'Credit'; amount = [decimal]$rp.Json.data.total - $refund; bankAccountId = $null; reference = $null } }
    $sr = Invoke-P4xSales POST 'returns' ([ordered]@{ invoiceId = $p4.Si3; reason = 'RT exit returned'; invoiceLineIds = @($line); tenders = @($tenders) })
    Assert-Equal 201 $sr.Code "return draft ($($sr.Body))"
    Assert-Equal 200 (Invoke-P4xSales POST "returns/$($sr.Json.data.id)/post" @{ rowVersion = $sr.Json.data.rowVersion }).Code 'return posted'
    $return = $sr.Json.data.id
    Wait-Until { $p4x = (Invoke-P4xSales GET "returns/$return").Json.data; "$($p4x.status)|$($p4x.stockStatus)|$($p4x.accountingStatus)" -eq 'Posted|Returned|Posted' } 150 'return Posted'

    $bill = Get-P4xPurchasing "select id from purchasing.purchase_bills where organization_id = '$($p4.Company)' order by created_at limit 1;"
    $rate = Get-InvScalar "select id from inventory.board_rates where organization_id = '$($p4.Company)' and status = 'Active' order by effective_at desc limit 1;"
    $targets = @(
        @('sales', 'sales.sales_invoices', "id = '$($p4.Si1)'"), @('sales', 'sales.sales_invoice_lines', "invoice_id = '$($p4.Si1)'"), @('sales', 'sales.sales_invoice_tenders', "invoice_id = '$($p4.Si1)'"),
        @('sales', 'sales.customer_receipts', "id = '$receipt'"), @('sales', 'sales.customer_receipt_allocations', "receipt_id = '$receipt'"),
        @('sales', 'sales.sales_returns', "id = '$return'"), @('sales', 'sales.sales_return_lines', "return_id = '$return'"),
        @('purchasing', 'purchasing.purchase_bills', "id = '$bill'"), @('purchasing', 'purchasing.purchase_bill_lines', "bill_id = '$bill'"),
        @('purchasing', 'purchasing.supplier_payments', "id = '$($p4.Payment)'"), @('purchasing', 'purchasing.supplier_payment_allocations', "payment_id = '$($p4.Payment)'"),
        @('purchasing', 'purchasing.job_receipts', "id = '$($p4.JobReceipt)'"), @('purchasing', 'purchasing.job_receipt_pieces', "receipt_id = '$($p4.JobReceipt)'"),
        @('purchasing', 'purchasing.metal_settlements', "id = '$($p4.Settlement)'"), @('purchasing', 'purchasing.karigar_metal_ledger', "organization_id = '$($p4.Company)'"),
        @('inventory', 'inventory.stock_documents', "id = '$($p4.Sale)'"), @('inventory', 'inventory.stock_movements', "document_id = '$($p4.Sale)'"), @('inventory', 'inventory.board_rates', "id = '$rate'"))
    $refusedBy = [Collections.Generic.List[string]]::new()
    foreach ($t in $targets) {
        $db = @{ sales = $p4Sales; purchasing = $p4Purchasing; inventory = $InvDb }[$t[0]]
        $before = Get-SqlScalar "select count(*)||'|'||md5(coalesce(string_agg(x::text, ',' order by x::text), '')) from $($t[1]) x where $($t[2]);" $db
        Assert-True (-not $before.StartsWith('0|')) "rows to test in $($t[1])"
        # A real change (a new id) - the guards let an update that changes nothing pass, by design.
        foreach ($sql in "update $($t[1]) set id = gen_random_uuid() where $($t[2]);", "delete from $($t[1]) where $($t[2]);") {
            $r = Invoke-P4xAppSql $t[0] $sql
            Assert-True ($r.Code -ne 0) "$($t[1]) refused as the runtime role: $($sql.Split(' ')[0]) ($($r.Output))"
            Assert-True ($r.Output -match 'record_immutable|permission denied') "$($t[1]) $($sql.Split(' ')[0]) refused by the guard or the grants ($($r.Output))"
            $refusedBy.Add($(if ($r.Output -match 'record_immutable') { 'guard' } else { 'grant' }))
        }
        Assert-Equal $before (Get-SqlScalar "select count(*)||'|'||md5(coalesce(string_agg(x::text, ',' order by x::text), '')) from $($t[1]) x where $($t[2]);" $db) "$($t[1]) unchanged"
    }
    Write-Host "      $($targets.Count) tables: $(@($refusedBy | Where-Object { $_ -eq 'guard' }).Count) refusals by guard triggers, $(@($refusedBy | Where-Object { $_ -eq 'grant' }).Count) by missing grants" -ForegroundColor DarkGray
}

Invoke-TestCase 'P4-EX-11' 'X11 (deep: PM-12, PM-13, RG-0x): an Engine-mode company with a Phase 2B party and its open item migrated to the Party master keeps the party id (checksum equal); the open item is unchanged and the Reporting ageing and party statement still equal it' {
    $c = New-InvCompany "RT-P4XL-$p4Tag" "RT exit 4 legacy $p4Tag"
    $p4.Legacy = $c.Company
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.organizations where id = '$($p4.Legacy)';" $p4Cfg) -eq '1' } 60 'company known to Accounting Configuration'
    $setup = New-InvUser "$($p4Tag)l" $p4.Legacy 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.party.migrate', 'parties.migration.run')
    Assert-Equal 200 (Invoke-InvAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart STANDARD-IFRS'
    Assert-Equal 201 (Invoke-InvAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026'
    Set-RtEngineOwnedParties $setup
    $old = New-InvUser "$($p4Tag)l" $p4.Legacy 'legacy' @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit',
        'accounts.journal.post', 'parties.migration.run', 'parties.customer.view', 'parties.customer.create', 'parties.taxid.reveal', 'reports.receivables.view', 'reports.statements.view')
    $receivable = Get-P4xAccount '1121' $p4.Legacy
    $sales = Get-P4xAccount '4100' $p4.Legacy
    $l1 = Invoke-InvAs $old POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "L1-$p4Tag"; name = 'RT exit legacy customer'; partyType = 'Customer'; creditDays = 15; receivableAccountId = $receivable; taxId = 'VAT-778899'; phone = $null }
    Assert-Equal 201 $l1.Code "Phase 2B party ($($l1.Body))"
    $party = $l1.Json.data.id
    # A new FY2026 opens its first period only (later periods are Future), as in PM-12.
    $journalDate = '2026-01-15'
    $jl = @([ordered]@{ ledgerAccountId = $receivable; debit = 700; credit = 0; partyId = $party; description = 'RT exit legacy' }, [ordered]@{ ledgerAccountId = $sales; debit = 0; credit = 700; partyId = $null; description = 'RT exit legacy' })
    $d = Invoke-InvAs $old POST "$GatewayUrl/api/v1/accounts/journals" ([ordered]@{ journalDate = $journalDate; narration = 'RT exit legacy invoice'; lines = $jl })
    Assert-Equal 201 $d.Code "legacy journal draft ($($d.Body))"
    $jid = $d.Json.data.id
    $sub = Invoke-InvAs $old POST "$GatewayUrl/api/v1/accounts/journals/$jid/submit" @{ rowVersion = $d.Json.data.rowVersion }
    Assert-Equal 200 $sub.Code "journal submitted ($($sub.Body))"
    Wait-Until { (Invoke-InvAs $old GET "$GatewayUrl/api/v1/accounts/journals/$jid").Json.data.status -eq 'Approved' } 30 'automatic approval'
    Assert-Equal 200 (Invoke-InvAs $old POST "$GatewayUrl/api/v1/accounts/journals/$jid/post").Code 'journal posted'
    $openBefore = Get-P4xEngine "select string_agg(id::text||':'||open_amount::numeric(19,2)::text, ',' order by id) from engine.open_items where party_id = '$party';"
    Assert-True ($openBefore -like '*:700.00') "open item of the legacy party ($openBefore)"

    $run = Invoke-InvAs $old POST "$GatewayUrl/api/v1/parties/migration/run" @{ organizationId = $p4.Legacy }
    Assert-Equal 200 $run.Code "migration run ($($run.Body))"
    $row = @($run.Json.data.companies | Where-Object organizationId -eq $p4.Legacy)[0]
    Assert-Equal 'Migrated|1|1|True' "$($row.state)|$($row.sourceCount)|$($row.importedCount)|$($row.checksumMatches)" 'company migrated, checksum equal'
    Assert-Equal 'PartyService' (Get-P4xEngine "select mode from engine.party_master_modes where organization_id = '$($p4.Legacy)';") 'Engine switched to the Party master'
    Assert-Equal "1|L1-$p4Tag" (Get-SqlScalar "select count(*)||'|'||max(code) from party.parties where id = '$party';" 'nexora_party') 'same party id in the Party master'
    Wait-Until { [int](Get-P4xEngine "select coalesce(min(snapshot_version), 0) from engine.parties where id = '$party';") -ge 1 } 30 'snapshot applied to the Engine'
    Assert-Equal $openBefore (Get-P4xEngine "select string_agg(id::text||':'||open_amount::numeric(19,2)::text, ',' order by id) from engine.open_items where party_id = '$party';") 'open item unchanged'

    $ageingUrl = "$GatewayUrl/api/v1/reports/receivables/ageing?includeItems=true&partyIds=$party"
    Wait-Until { $p4a = Invoke-InvAs $old GET $ageingUrl; $p4a.Code -eq 200 -and @($p4a.Json.data.rows).Count -eq 1 } 120 'ageing of the migrated party'
    $ageing = (Invoke-InvAs $old GET $ageingUrl).Json.data
    $item = @($ageing.rows | ForEach-Object { $_.items } | ForEach-Object { "$($_.id):$(Format-P4xAmount $_.openAmount)" }) -join ','
    Assert-Equal $openBefore $item 'Reporting ageing = Engine open item'
    $st = Invoke-InvAs $old GET "$GatewayUrl/api/v1/reports/receivables/party-statement?partyId=$party&from=2026-01-01&to=$journalDate"
    Assert-Equal 200 $st.Code "party statement ($($st.Body))"
    Assert-Equal '700.00|700.00|False' "$(Format-P4xAmount $st.Json.data.closingBalance)|$(Format-P4xAmount $st.Json.data.openItemsTotal)|$($st.Json.data.flagged)" 'party statement closing = open items'
}
