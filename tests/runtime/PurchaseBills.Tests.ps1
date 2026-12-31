<#
.SYNOPSIS
    Supplier bill runtime tests (Phase 4, Sprint 20 C5). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    PB-00..PB-14 (SupplierBills.md s1.12, Phase4_C5_Task_Plan.md s5): schema and set-up; drafts (fine weights, validation codes,
    row versions); tax through Accounting Configuration (in-state, out-of-state, mixed codes, composition, override, a changed
    rate); board-rate help; the supplier's bill number; scanned-bill attachments through the Document service (owner type
    purchasing.bill); posting without and with a Workflow rule (gapless numbers, party snapshot, immutable rows); the
    PURCHASE_BILL_POSTED journal and the payable open item; the stock receipt in Inventory; permissions, branch scope and GSTIN
    masking; and with -IncludeOutageTests the Accounting Engine, Inventory, Accounting Configuration and Purchasing outages.

    One company with branches B1 and B2 (Kerala 32, the company's registration) and B3 (Karnataka 29, its own) runs the whole
    story, so the tests run in order. GSTINs are generated per run with a valid check character and never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')
Add-Type -AssemblyName System.Net.Http

$pbTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$pb = @{}
$pbApi = "$GatewayUrl/api/v1/purchasing"
$pbDb = 'nexora_purchasing'
$pbAcctDb = 'nexora_acct_config'
$pbEngineDb = 'nexora_acct_engine'
$pbToday = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$pbFyStart = if ((Get-Date).ToUniversalTime().Month -ge 4) { (Get-Date).ToUniversalTime().Year } else { (Get-Date).ToUniversalTime().Year - 1 }
$pbFy = '{0:00}-{1:00}' -f ($pbFyStart % 100), (($pbFyStart + 1) % 100)
$pbPdf = [Text.Encoding]::ASCII.GetBytes("%PDF-1.4`n1 0 obj<<>>endobj`ntrailer<<>>`n%%EOF`n")
$pbBillKeys = 'purchasing.bill.approve,purchasing.bill.create,purchasing.bill.export,purchasing.bill.override-tax,purchasing.bill.post,purchasing.bill.view'

function Get-PbScalar([string] $Sql) { Get-SqlScalar $Sql $pbDb }

function Invoke-PbAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$pbApi/$Path" $Body }

function Get-PbAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($pb.Company)' and code = '$Code';" $pbAcctDb }

function New-PbGstin([string] $State, [int] $N) {
    $letters = ($pbTag.ToUpper() -replace '[^A-Z]', '') + 'PQRSTUVW'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (3000 + $N * 17))P"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

# A bill line; $Values sets the fields used.
function New-PbLine([hashtable] $Values) {
    $line = [ordered]@{ categoryId = $null; description = $null; purityId = $null; purityPercent = $null; grossWeight = $null; stoneWeight = $null; amount = $null; useBoardRate = $false; taxCodeId = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

function New-PbBill([string] $Unit, [string] $Party, [string] $SupplierBillNo, [object[]] $Lines, [hashtable] $Extra = @{}) {
    $bill = [ordered]@{ unitId = $Unit; partyId = $Party; supplierBillNo = $SupplierBillNo; billDate = $pbToday; dueDate = $null; locationId = $null; roundOff = 0; taxCodeId = $null; note = $null; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $bill[$k] = $Extra[$k] }
    $bill
}

# The standard B1 stock bill: bullion 100 g 24K and a necklace 50 g (2 g stones) 22K, received into SR1.
function New-PbStockBill([string] $Party, [string] $SupplierBillNo, [hashtable] $Extra = @{}) {
    $values = @{ locationId = $pb.SR1 }
    foreach ($k in $Extra.Keys) { $values[$k] = $Extra[$k] }
    New-PbBill $pb.B1 $Party $SupplierBillNo @(
        (New-PbLine @{ categoryId = $pb.BULLION; purityId = $pb.P24; grossWeight = 100; amount = 1446200 }),
        (New-PbLine @{ categoryId = $pb.NECKLACE; purityId = $pb.P22; grossWeight = 50; stoneWeight = 2; amount = 300000 })) $values
}

# Saves the draft and asks to post it; returns @{ Draft; Post }.
function Invoke-PbPost($User, $Bill) {
    $created = Invoke-PbAs $User POST 'bills' $Bill
    Assert-Equal 201 $created.Code "draft ($($created.Body))"
    $post = Invoke-PbAs $User POST "bills/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    @{ Draft = $created.Json.data; Post = $post }
}

function Get-PbStatus([string] $Id) { Get-PbScalar "select status||'|'||accounting_status||'|'||stock_status from purchasing.purchase_bills where id = '$Id';" }

function Wait-PbStatus([string] $Id, [string] $Pattern, [int] $Seconds = 90) { Wait-Until { (Get-PbStatus $Id) -like $Pattern } $Seconds "bill $Id $Pattern" }

function Get-PbBill([string] $Id, $User = $pb.Admin) { (Invoke-PbAs $User GET "bills/$Id").Json.data }

function Format-PbMoney($Value) { ([decimal]$Value).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

function New-PbRule([string] $Component, [string] $Side, $Account, $Category = $null) {
    $body = @{ eventCode = 'PURCHASE_BILL_POSTED'; component = $Component; side = $Side; itemCategory = $Category }
    if ($null -eq $Account) { $body.accountSource = 'Role'; $body.accountRole = 'PartyControl' } else { $body.accountSource = 'Fixed'; $body.ledgerAccountId = $Account }
    $r = Invoke-InvAs $pb.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
    Assert-Equal 201 $r.Code "mapping $Component $Side $Category ($($r.Body))"
}

function Send-PbUpload($User, [string] $BillId, [string] $Name = 'bill.pdf', [string] $OwnerType = 'purchasing.bill') {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $User.Token)
        $form = New-Object System.Net.Http.MultipartFormDataContent
        $form.Add((New-Object System.Net.Http.StringContent($OwnerType)), 'ownerType')
        $form.Add((New-Object System.Net.Http.StringContent($BillId)), 'ownerId')
        $form.Add((New-Object System.Net.Http.ByteArrayContent(, $pbPdf)), 'file', $Name)
        $response = $client.PostAsync("$GatewayUrl/api/v1/documents", $form).Result
        $body = $response.Content.ReadAsStringAsync().Result
        $json = $null; try { $json = $body | ConvertFrom-Json } catch { }
        [pscustomobject]@{ Code = [int]$response.StatusCode; Body = $body; Json = $json }
    }
    finally { $client.Dispose() }
}

function Get-PbJournalLines([string] $BillId) {
    $codes = @{ "$($pb.Inventory)" = '1131'; "$($pb.NecklaceInventory)" = '1141'; "$($pb.InputTax)" = '2131'; "$($pb.Expense)" = '6300'; "$($pb.Payable)" = '2111' }
    $rows = foreach ($row in (Invoke-Sql "select l.ledger_account_id||'|'||l.debit::numeric(19,2)||'|'||l.credit::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id = '$BillId';" -Scalar -Database $pbEngineDb)) {
        if ($row) { $p = "$row".Split('|'); [pscustomobject]@{ Code = $codes[$p[0]]; Debit = [decimal]$p[1]; Credit = [decimal]$p[2] } }
    }
    (@($rows) | Sort-Object Code, Debit, Credit | ForEach-Object { "$($_.Code):$(Format-PbMoney $_.Debit):$(Format-PbMoney $_.Credit)" }) -join ','
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$pb += New-InvCompany "RT-PB-$pbTag" "RT purchasing $pbTag" @('B1', 'B2', 'B3')

Write-Host "`n[PB] Supplier bills (Purchasing service)" -ForegroundColor Cyan

Invoke-TestCase 'PB-00' 'Schema and set-up: tables, checks, indexes, guard triggers, runtime grants; purchasing.bill.* keys, three settings and the menu; company with B1 / B2 (Kerala) and B3 (Karnataka), registrations, tax codes on categories, locations, board rate, suppliers (in-state, out-of-state, composition, karigar), mappings, open periods, users' {
    Assert-Equal 200 (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code 'Purchasing readiness'
    Assert-Equal 'document_sequences,job_order_lines,job_orders,job_receipt_pieces,job_receipts,karigar_metal_balances,karigar_metal_document_lines,karigar_metal_documents,karigar_metal_ledger,metal_settlement_lines,metal_settlements,organizations,processed_integration_events,purchase_accounting_events,purchase_bill_lines,purchase_bills,purchase_return_lines,purchase_returns,supplier_payment_allocations,supplier_payments' `
        ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'purchasing' order by table_name;" -Scalar -Database $pbDb) -join ',') 'purchasing tables'
    Assert-Equal '3' (Get-PbScalar "select count(*) from pg_indexes where schemaname = 'purchasing' and indexname in ('ux_purchase_bills_supplier_no','ux_purchase_bills_number','ix_purchase_bills_org_date');") 'indexes'
    Assert-Equal '2' (Get-PbScalar "select count(distinct tgname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'purchasing' and not t.tgisinternal and c.relname in ('purchase_bills','purchase_bill_lines');") 'guard triggers'
    Assert-True ([int](Get-PbScalar "select count(*) from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'purchasing' and c.contype = 'c';") -ge 5) 'check constraints'
    Assert-Equal 'false|true|false' (Get-PbScalar "select has_table_privilege('nexora_purchasing_app','purchasing.purchase_bills','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.purchase_bill_lines','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.purchase_accounting_events','DELETE');") 'runtime grants (DELETE only on draft lines)'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'purchasing.bill.%' and owner_service = 'nexora-purchasing' and active;" 'nexora_useradmin') -eq $pbBillKeys } 60 'six purchasing.bill.* permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-purchasing' and key in ('numbering.purchase-bill.format','purchasing.bill.attachment-required','purchasing.bill.max-round-off') and active;" 'nexora_config') -eq '3' } 60 'three settings registered'
    Assert-Equal 'Purchasing|Supplier bills|/purchasing/bills' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'purchasing.bills';" 'nexora_useradmin') 'menu Purchasing -> Supplier bills'
    Wait-Until { (Get-PbScalar "select count(*) from purchasing.organizations where id in ('$($pb.Company)','$($pb.B1)','$($pb.B2)','$($pb.B3)');") -eq '4' } 60 'units known to Purchasing'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($pb.Company)','$($pb.B1)','$($pb.B3)');") -eq '3' } 60 'units known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($pb.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.organizations where id in ('$($pb.Company)','$($pb.B3)');" $pbAcctDb) -eq '2' } 60 'units known to Accounting Configuration'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view', 'accounts.event.configure',
        'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.journal.view', 'accounts.tax.view', 'accounts.tax.configure', 'inventory.master.view',
        'inventory.master.configure', 'inventory.rate.view', 'inventory.rate.configure', 'inventory.stock.view', 'inventory.cost.view', 'config.setting.view', 'config.setting.configure',
        'workflow.rule.view', 'workflow.rule.configure', 'workflow.approval.view')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.party.deactivate'))
    $bills = @('purchasing.bill.view', 'purchasing.bill.create', 'purchasing.bill.post', 'purchasing.bill.export', 'purchasing.bill.override-tax')
    $pb.Admin = New-InvUser $pbTag $pb.Company 'admin' ($setup + $parties + $bills)
    $pb.Approver = New-InvUser $pbTag $pb.Company 'approver' @('purchasing.bill.view', 'purchasing.bill.approve', 'workflow.approval.view', 'workflow.approval.decide')
    $pb.Clerk = New-InvUser $pbTag $pb.Company 'clerk' @('purchasing.bill.view', 'purchasing.bill.create', 'purchasing.bill.post')
    $pb.Viewer = New-InvUser $pbTag $pb.Company 'viewer' @('purchasing.bill.view')
    $pb.Outsider = New-InvUser $pbTag $pb.Company 'outsider' @('inventory.master.view')
    $pb.B3User = New-InvUser $pbTag $pb.Company 'branch3' @('purchasing.bill.view', 'purchasing.bill.create')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($pb.B3User.Id)/data-scopes?organizationId=$($pb.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $pb.B3; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B3 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $pb.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $pb.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$pbFyStart"; startDate = "$pbFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $pb.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $pb.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }

    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $pb.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $codes = @((Invoke-InvAs $pb.Admin GET "$tax/codes").Json.data)
    $pb.GST3 = @($codes | Where-Object code -eq 'GST3')[0].id
    $pb.GST5 = @($codes | Where-Object code -eq 'GST5')[0].id
    foreach ($reg in @(@($pb.Company, '32', 1), @($pb.B3, '29', 2))) {
        $r = Invoke-InvAs $pb.Admin POST "$tax/registrations" @{ unitId = $reg[0]; gstin = (New-PbGstin $reg[1] $reg[2]); registrationType = 'Regular'; legalName = "RT purchasing $pbTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
        Assert-Equal 201 $r.Code "registration $($reg[1]) ($($r.Body))"
    }

    Assert-Equal 200 (Invoke-InvAs $pb.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($c in 'BULLION', 'NECKLACE', 'STONE', 'JOBWORK', 'SILVER') { $pb[$c] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($pb.Company)' and code = '$c';" }
    $pb.P22 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($pb.Company)' and m.code = 'XAU' and p.code = '22K';"
    $pb.P24 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($pb.Company)' and m.code = 'XAU' and p.code = '24K';"
    $pb.S999 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($pb.Company)' and m.code = 'XAG' and p.code = '999';"
    $pb.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($pb.Company)' and code = 'XAU';"
    foreach ($pair in @(@('BULLION', $pb.GST3), @('NECKLACE', $pb.GST3), @('STONE', $pb.GST3), @('JOBWORK', $pb.GST5))) {
        $c = @((Invoke-InvAs $pb.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $pair[0])[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $pair[1]; sortOrder = $c.sortOrder }
        Wait-Until { (Invoke-InvAs $pb.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200 } 30 "tax code of $($pair[0])"
    }

    $w1 = Invoke-InvAs $pb.Admin POST "$InvApi/warehouses" @{ unitId = $pb.B1; code = "PW1$pbTag"; name = 'RT purchasing B1' }
    Assert-Equal 201 $w1.Code "B1 warehouse ($($w1.Body))"
    $w3 = Invoke-InvAs $pb.Admin POST "$InvApi/warehouses" @{ unitId = $pb.B3; code = "PW3$pbTag"; name = 'RT purchasing B3' }
    Assert-Equal 201 $w3.Code "B3 warehouse ($($w3.Body))"
    foreach ($l in @(@('SR1', $w1), @('SR3', $w3))) {
        $r = Invoke-InvAs $pb.Admin POST "$InvApi/locations" @{ warehouseId = $l[1].Json.data.id; code = $l[0]; name = "RT $($l[0])"; type = 'Showroom'; partyId = $null }
        Assert-Equal 201 $r.Code "location $($l[0]) ($($r.Body))"
        $pb[$l[0]] = $r.Json.data.id
    }
    $rate = Invoke-InvAs $pb.Admin POST "$InvApi/board-rates" @{ metalId = $pb.XAU; effectiveAt = $null; entries = @(@{ purityId = $pb.P24; ratePerGram = 14462 }); note = 'RT PB' }
    Assert-Equal 201 $rate.Code "board rate 24K 14462 ($($rate.Body))"

    $pb.Payable = Get-PbAccount '2111'; $pb.Inventory = Get-PbAccount '1131'; $pb.NecklaceInventory = Get-PbAccount '1141'; $pb.InputTax = Get-PbAccount '2131'; $pb.Expense = Get-PbAccount '6300'
    foreach ($a in @($pb.Payable, $pb.Inventory, $pb.NecklaceInventory, $pb.InputTax, $pb.Expense)) { Assert-True ([bool]$a) 'standard chart accounts found' }
    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 1'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    $suppliers = @(
        @('S1', 'Registered', (New-PbGstin '32' 11), 'Trade'), @('S2', 'Registered', (New-PbGstin '29' 12), 'Trade'),
        @('S3', 'Composition', (New-PbGstin '32' 13), 'Trade'), @('S4', 'Registered', (New-PbGstin '32' 14), 'JobWorker'))
    foreach ($s in $suppliers) {
        $r = New-RtParty $pb.Admin @{ code = "$($s[0])-$pbTag"; name = "RT supplier $($s[0]) $pbTag"; partyType = 'Supplier'; supplierType = $s[3]; registrationType = $s[1]; gstin = $s[2]
            stateCode = $null; creditDays = 45; payableAccountId = $pb.Payable; addresses = $address }
        Assert-Equal 201 $r.Code "supplier $($s[0]) ($($r.Body))"
        $pb[$s[0]] = $r.Json.data.id
    }
    $customer = New-RtParty $pb.Admin @{ code = "C1-$pbTag"; name = "RT customer $pbTag"; partyType = 'Customer'; receivableAccountId = (Get-PbAccount '1121') }
    Assert-Equal 201 $customer.Code "customer ($($customer.Body))"
    $pb.C1 = $customer.Json.data.id

    # StoneValue stays unmapped until PB-08 (missing mapping, then reprocess).
    New-PbRule 'MetalValue' 'Dr' $pb.Inventory
    New-PbRule 'JewelleryValue' 'Dr' $pb.Inventory
    New-PbRule 'JewelleryValue' 'Dr' $pb.NecklaceInventory 'NECKLACE'
    New-PbRule 'ServiceCharges' 'Dr' $pb.Expense
    foreach ($component in 'CGST', 'SGST', 'IGST') { New-PbRule $component 'Dr' $pb.InputTax }
    New-PbRule 'RoundOffDebit' 'Dr' $pb.Expense
    New-PbRule 'RoundOffCredit' 'Cr' $pb.Expense
    New-PbRule 'Gross' 'Cr' $null
    Assert-Equal 200 (Set-InvSetting $pb.Admin 'purchasing.bill.attachment-required' $false).Code 'attachments not required until PB-05'
}

Invoke-TestCase 'PB-01' 'Draft: create / update / cancel; fine weights (99.9 % of 100 g = 99.900 g; necklace net 48 g and fine); validation codes with field names; draft reference; stale row version 409' {
    $created = Invoke-PbAs $pb.Clerk POST 'bills' (New-PbStockBill $pb.S1 "INV-A-$pbTag")
    Assert-Equal 201 $created.Code "draft ($($created.Body))"
    $d = $created.Json.data
    $pb.Draft = $d
    Assert-True ($d.draftRef -like 'DRAFT-*' -and $null -eq $d.number) 'draft reference, no number'
    $lines = @($d.lines | Sort-Object lineNo)
    Assert-Equal 'Metal|99.9|Jewellery|48|43.968' "$($lines[0].lineKind)|$(Format-InvNumber $lines[0].fineWeight)|$($lines[1].lineKind)|$(Format-InvNumber $lines[1].netWeight)|$(Format-InvNumber $lines[1].fineWeight)" 'kinds and weights'
    Assert-Equal "Draft|$(Get-Date ([datetime]$pbToday).AddDays(45) -Format 'yyyy-MM-dd')" "$($d.status)|$($d.dueDate)" 'status and due date from the credit days'

    Assert-InvError (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbStockBill $pb.C1 "INV-X-$pbTag")) 400 'purchasing.supplier_invalid' 'a customer as supplier'
    Assert-InvError (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-X-$pbTag" @((New-PbLine @{ categoryId = $pb.BULLION; purityId = $pb.S999; grossWeight = 10; amount = 1000 })) @{ locationId = $pb.SR1 })) 400 'purchasing.line_invalid' 'silver purity on a gold category'
    Assert-InvError (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-X-$pbTag" @((New-PbLine @{ categoryId = $pb.BULLION; purityId = $pb.P24; grossWeight = 1.2345; amount = 1000 })) @{ locationId = $pb.SR1 })) 400 'purchasing.line_invalid' 'four decimals of weight'
    Assert-InvError (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbStockBill $pb.S1 "INV-X-$pbTag" @{ locationId = $pb.SR3 })) 400 'purchasing.location_invalid' 'location of another branch'
    Assert-InvError (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbStockBill $pb.S1 "INV-X-$pbTag" @{ roundOff = 5 })) 400 'purchasing.round_off_invalid' 'round-off above the limit'
    Assert-Equal 400 (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-X-$pbTag" @())).Code 'no lines'
    $many = @(1..201 | ForEach-Object { New-PbLine @{ categoryId = $pb.JOBWORK; amount = 10 } })
    Assert-Equal 400 (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-X-$pbTag" $many)).Code '201 lines'
    Assert-Equal '0' (Get-PbScalar "select count(*) from purchasing.purchase_bills where supplier_bill_no = 'INV-X-$pbTag';") 'nothing saved'

    $update = New-PbStockBill $pb.S1 "INV-A-$pbTag" @{ note = 'RT updated' }
    $u = Invoke-PbAs $pb.Clerk PUT "bills/$($d.id)" @{ bill = $update; rowVersion = $d.rowVersion }
    Assert-Equal '200|RT updated' "$($u.Code)|$($u.Json.data.note)" "updated ($($u.Body))"
    $pb.Draft = $u.Json.data
    Assert-InvError (Invoke-PbAs $pb.Clerk PUT "bills/$($d.id)" @{ bill = $update; rowVersion = $d.rowVersion }) 409 'concurrency_conflict' 'stale row version'

    $other = Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-C-$pbTag" @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 2500 })))
    Assert-Equal 201 $other.Code "service-only draft ($($other.Body))"
    $cancel = Invoke-PbAs $pb.Clerk POST "bills/$($other.Json.data.id)/cancel" @{ rowVersion = $other.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($cancel.Code)|$($cancel.Json.data.status)" "cancelled ($($cancel.Body))"
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($d.id)' and action in ('purchasing.bill.created','purchasing.bill.updated');" 'nexora_audit') -eq 2 } 30 'created and updated audited'
}

Invoke-TestCase 'PB-02' 'Tax: in-state CGST 1.5 + SGST 1.5; out-of-state IGST 3; GST3 + GST5 lines -> Mixed; composition supplier -> no GST; override 403 without the key, audited with it; a changed rate version -> 409 tax.changed, re-save posts' {
    $line = New-PbLine @{ categoryId = $pb.JOBWORK; amount = 100000 }
    $gold = New-PbLine @{ categoryId = $pb.STONE; amount = 100000 }
    $in = (Invoke-PbAs $pb.Viewer POST 'bills/preview' (New-PbBill $pb.B1 $pb.S1 'P' @($gold))).Json.data
    Assert-Equal 'False|1500|1500|0|3|103000' "$($in.interState)|$(Format-InvNumber $in.lines[0].cgstAmount)|$(Format-InvNumber $in.lines[0].sgstAmount)|$(Format-InvNumber $in.lines[0].igstAmount)|$($in.gstLabel)|$(Format-InvNumber $in.totalAmount)" 'in-state split'
    $out = (Invoke-PbAs $pb.Viewer POST 'bills/preview' (New-PbBill $pb.B1 $pb.S2 'P' @($gold))).Json.data
    Assert-Equal 'True|0|3000' "$($out.interState)|$(Format-InvNumber $out.lines[0].cgstAmount)|$(Format-InvNumber $out.lines[0].igstAmount)" 'out-of-state IGST'
    $mixed = (Invoke-PbAs $pb.Viewer POST 'bills/preview' (New-PbBill $pb.B1 $pb.S1 'P' @($gold, $line))).Json.data
    Assert-Equal 'Mixed|8000' "$($mixed.gstLabel)|$(Format-InvNumber $mixed.taxAmount)" 'mixed codes'
    $composition = (Invoke-PbAs $pb.Viewer POST 'bills/preview' (New-PbBill $pb.B1 $pb.S3 'P' @($gold))).Json.data
    Assert-Equal 'NotCharged|0|100000' "$($composition.taxTreatment)|$(Format-InvNumber $composition.taxAmount)|$(Format-InvNumber $composition.totalAmount)" 'composition supplier charges no GST'

    $override = New-PbBill $pb.B1 $pb.S1 "INV-T-$pbTag" @((New-PbLine @{ categoryId = $pb.STONE; amount = 100000; taxCodeId = $pb.GST5 }))
    Assert-Equal 403 (Invoke-PbAs $pb.Clerk POST 'bills' $override).Code 'override without purchasing.bill.override-tax'
    $o = Invoke-PbAs $pb.Admin POST 'bills' $override
    Assert-Equal '201|True|5000' "$($o.Code)|$($o.Json.data.taxOverridden)|$(Format-InvNumber $o.Json.data.taxAmount)" "override saved ($($o.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($o.Json.data.id)' and action = 'purchasing.bill.tax-overridden';" 'nexora_audit') -eq '1' } 30 'override audited'
    $c = Invoke-PbAs $pb.Admin POST "bills/$($o.Json.data.id)/cancel" @{ rowVersion = $o.Json.data.rowVersion }
    Assert-Equal 200 $c.Code 'override draft cancelled'

    # A rate version that changed after the save: the stored version no longer matches the one Accounting Configuration resolves.
    $t = Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-R-$pbTag" @($gold))
    Assert-Equal 201 $t.Code "draft ($($t.Body))"
    Invoke-Sql "update purchasing.purchase_bill_lines set rate_version_id = '$([guid]::NewGuid())' where bill_id = '$($t.Json.data.id)';" -Database $pbDb | Out-Null
    $fresh = Get-PbBill $t.Json.data.id
    Assert-InvError (Invoke-PbAs $pb.Clerk POST "bills/$($t.Json.data.id)/post" @{ rowVersion = $fresh.rowVersion }) 409 'tax.changed' 'stored tax no longer current'
    $resaved = Invoke-PbAs $pb.Clerk PUT "bills/$($t.Json.data.id)" @{ bill = (New-PbBill $pb.B1 $pb.S1 "INV-R-$pbTag" @($gold)); rowVersion = $fresh.rowVersion }
    Assert-Equal 200 $resaved.Code "re-saved ($($resaved.Body))"
    $posted = Invoke-PbAs $pb.Clerk POST "bills/$($t.Json.data.id)/post" @{ rowVersion = $resaved.Json.data.rowVersion }
    Assert-Equal 200 $posted.Code "submitted after the re-save ($($posted.Body))"
    $pb.StoneBill = $t.Json.data.id
    Wait-PbStatus $pb.StoneBill 'Posted|*'
}

Invoke-TestCase 'PB-03' 'Board rate: the hint shows the 24K board rate of the bill date; Use board rate -> amount = fine x rate (preview); a metal without a rate -> no rate, amount unchanged' {
    $p = Invoke-PbAs $pb.Viewer POST 'bills/preview' (New-PbBill $pb.B1 $pb.S1 'P' @((New-PbLine @{ categoryId = $pb.BULLION; purityId = $pb.P24; grossWeight = 10; amount = 1; useBoardRate = $true })))
    Assert-Equal 200 $p.Code "preview ($($p.Body))"
    $hint = @($p.Json.data.boardRates | Where-Object metalCode -eq 'XAU')[0]
    Assert-Equal "14462|$(Format-InvNumber ([decimal]::Round(9.99d * 14462d, 2)))" "$(Format-InvNumber $hint.ratePerGram)|$(Format-InvNumber $p.Json.data.lines[0].amount)" 'hint and board-rate amount'
    $silver = Invoke-PbAs $pb.Viewer POST 'bills/preview' (New-PbBill $pb.B1 $pb.S1 'P' @((New-PbLine @{ categoryId = $pb.SILVER; purityId = $pb.S999; grossWeight = 10; amount = 900; useBoardRate = $true })))
    Assert-Equal 200 $silver.Code "silver preview ($($silver.Body))"
    Assert-Equal '900' (Format-InvNumber $silver.Json.data.lines[0].amount) 'no silver rate: amount as entered'
    Assert-True ($null -eq (@($silver.Json.data.boardRates | Where-Object metalCode -eq 'XAG')[0]).ratePerGram) 'no silver rate in the hint'
}

Invoke-TestCase 'PB-04' 'Supplier bill no.: duplicate for the same supplier and year 409 (case and spaces ignored); another supplier allowed; a cancelled bill''s number reusable' {
    $no = "DUP-$pbTag"
    $first = Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 $no @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })))
    Assert-Equal 201 $first.Code "first ($($first.Body))"
    Assert-InvError (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 " dup - $($pbTag.ToLower()) " @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })))) 409 'purchasing.supplier_bill_duplicate' 'same number, other case and spaces'
    Assert-Equal 201 (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S2 $no @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })))).Code 'same number for another supplier'
    Assert-Equal 200 (Invoke-PbAs $pb.Clerk POST "bills/$($first.Json.data.id)/cancel" @{ rowVersion = $first.Json.data.rowVersion }).Code 'first cancelled'
    Assert-Equal 201 (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 $no @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })))).Code 'number reusable after the cancel'
}

Invoke-TestCase 'PB-05' 'Attachment: upload / list / remove through the gateway with owner type purchasing.bill (Document asks Purchasing); view / attach permissions; post without attachment 422 when required; remove after posting refused; an unknown owner prefix 404' {
    Assert-Equal 200 (Set-InvSetting $pb.Admin 'purchasing.bill.attachment-required' $true).Code 'attachments required'
    Start-Sleep -Seconds 3   # the settings cache of Purchasing is invalidated by the settings event
    try {
        $bill = $pb.Draft
        Assert-InvError (Invoke-PbAs $pb.Clerk POST "bills/$($bill.id)/post" @{ rowVersion = $bill.rowVersion }) 422 'purchasing.attachment_required' 'no attachment'
        Assert-Equal 403 (Send-PbUpload $pb.Viewer $bill.id).Code 'viewer cannot attach'
        $up = Send-PbUpload $pb.Clerk $bill.id
        Assert-Equal 201 $up.Code "uploaded ($($up.Body))"
        $doc = $up.Json.data.id
        Wait-Until { (Get-PbScalar "select attachment_count from purchasing.purchase_bills where id = '$($bill.id)';") -eq '1' } 30 'attachment counted'
        $list = Invoke-InvAs $pb.Viewer GET "$GatewayUrl/api/v1/documents?ownerType=purchasing.bill&ownerId=$($bill.id)"
        Assert-Equal "200|1" "$($list.Code)|$(@($list.Json.data).Count)" 'listed for the viewer'
        $second = Send-PbUpload $pb.Clerk $bill.id 'second.pdf'
        Assert-Equal 201 $second.Code 'second file'
        Wait-Until { (Get-PbScalar "select attachment_count from purchasing.purchase_bills where id = '$($bill.id)';") -eq '2' } 30 'two attachments'
        Assert-Equal 200 (Invoke-InvAs $pb.Clerk DELETE "$GatewayUrl/api/v1/documents/$($second.Json.data.id)" @{ reason = 'RT wrong file' }).Code 'draft attachment removed'
        Wait-Until { (Get-PbScalar "select attachment_count from purchasing.purchase_bills where id = '$($bill.id)';") -eq '1' } 30 'count back to one'
        Assert-Equal 404 (Invoke-InvAs $pb.Clerk GET "$GatewayUrl/api/v1/documents?ownerType=unknown.bill&ownerId=$($bill.id)").Code 'unknown owner prefix'

        $fresh = Get-PbBill $bill.id
        $post = Invoke-PbAs $pb.Clerk POST "bills/$($bill.id)/post" @{ rowVersion = $fresh.rowVersion }
        Assert-Equal 200 $post.Code "submitted with the attachment ($($post.Body))"
        Wait-PbStatus $bill.id 'Posted|*'
        $pb.Posted = $bill.id
        $removed = Invoke-InvAs $pb.Clerk DELETE "$GatewayUrl/api/v1/documents/$doc" @{ reason = 'RT after posting' }
        Assert-True ($removed.Code -eq 409 -and $removed.Body -match 'document.owner_status') "remove after posting refused by the owner's status ($($removed.Body))"
    }
    finally {
        Set-InvSetting $pb.Admin 'purchasing.bill.attachment-required' $false | Out-Null   # attachments optional again for the later cases
        Start-Sleep -Seconds 3
    }
}

Invoke-TestCase 'PB-06' 'Posting without a Workflow rule: approved automatically and posted; numbers PB/yy-yy/0001.. gapless (also after a refused posting); supplier snapshot stored; posted rows immutable in the database; no financial year 422' {
    $numbers = @(Invoke-Sql "select number from purchasing.purchase_bills where organization_id = '$($pb.Company)' and number is not null order by number;" -Scalar -Database $pbDb)
    Assert-Equal "PB/$pbFy/0001,PB/$pbFy/0002" ($numbers -join ',') 'two posted bills numbered gaplessly (PB-02, PB-05)'
    Assert-Equal 'system:workflow' (Get-PbScalar "select coalesce(approved_by, 'system:workflow') from purchasing.purchase_bills where id = '$($pb.Posted)';") 'approved automatically (no rule)'
    $snapshot = Get-PbScalar "select (party_gstin is not null)::text||'|'||coalesce(party_state_code,'')||'|'||coalesce(party_registration_type,'') from purchasing.purchase_bills where id = '$($pb.Posted)';"
    Assert-Equal 'true|32|Registered' $snapshot 'supplier snapshot'
    $update = Invoke-Sql "update purchasing.purchase_bills set supplier_bill_no = 'X' where id = '$($pb.Posted)';" -Database $pbDb -AllowFailure
    Assert-True ($update.Code -ne 0 -and $update.Output -like '*record_immutable*') "posted bill UPDATE refused ($($update.Output))"
    $line = Invoke-Sql "update purchasing.purchase_bill_lines set amount = 1 where bill_id = '$($pb.Posted)';" -Database $pbDb -AllowFailure
    Assert-True ($line.Code -ne 0 -and $line.Output -like '*record_immutable*') "posted line UPDATE refused ($($line.Output))"
    $delete = Invoke-Sql "delete from purchasing.purchase_bills where id = '$($pb.Posted)';" -Database $pbDb -AllowFailure
    Assert-True ($delete.Code -ne 0) "DELETE refused ($($delete.Output))"
    Assert-InvError (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-Y-$pbTag" @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })) @{ billDate = "$($pbFyStart - 3)-05-01" })) 422 'period.not_found' 'no financial year'
    $third = Invoke-PbPost $pb.Clerk (New-PbBill $pb.B1 $pb.S1 "INV-3-$pbTag" @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 2500 })) @{ roundOff = -0.5 })
    Assert-Equal 200 $third.Post.Code "third submitted ($($third.Post.Body))"
    Wait-PbStatus $third.Draft.id 'Posted|*'
    Assert-Equal "PB/$pbFy/0003" (Get-PbBill $third.Draft.id).number 'next number'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($third.Draft.id)' and action in ('purchasing.bill.submitted','purchasing.bill.posted');" 'nexora_audit') -eq '2' } 30 'submitted and posted audited'
}

Invoke-TestCase 'PB-07' 'Approval: an amount rule -> Submitted; the approver posts it; a rejection -> Rejected with nothing posted; a supplier deactivated before the approval -> Rejected party.inactive' {
    $rule = Invoke-InvAs $pb.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'purchasing.bill'; name = "RT bills $pbTag"; organizationUnitId = $null; amountFrom = 1000000; amountTo = $null
        requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $pb.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    $big = Invoke-PbPost $pb.Clerk (New-PbStockBill $pb.S1 "INV-B1-$pbTag")
    Assert-Equal '200|Submitted' "$($big.Post.Code)|$($big.Post.Json.data.status)" "submitted ($($big.Post.Body))"
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$($big.Draft.id)';" 'nexora_workflow') } 60 'approval instance'
    $id = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$($big.Draft.id)';" 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$id';" 'nexora_workflow')
    Assert-Equal 200 (Invoke-InvAs $pb.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$id/approve" @{ comment = 'RT approve'; rowVersion = $version }).Code 'approved'
    Wait-PbStatus $big.Draft.id 'Posted|*'
    $pb.BigBill = $big.Draft.id

    $rejected = Invoke-PbPost $pb.Clerk (New-PbStockBill $pb.S1 "INV-B2-$pbTag")
    Assert-Equal 'Submitted' $rejected.Post.Json.data.status 'second submitted'
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$($rejected.Draft.id)';" 'nexora_workflow') } 60 'approval instance'
    $id = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$($rejected.Draft.id)';" 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$id';" 'nexora_workflow')
    Assert-Equal 200 (Invoke-InvAs $pb.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$id/reject" @{ comment = 'RT not ours'; rowVersion = $version }).Code 'rejected'
    Wait-PbStatus $rejected.Draft.id 'Rejected|*'
    Assert-Equal '|' (Get-PbScalar "select coalesce(number,'')||'|'||coalesce(journal_number,'') from purchasing.purchase_bills where id = '$($rejected.Draft.id)';") 'nothing numbered or posted'

    $late = Invoke-PbPost $pb.Clerk (New-PbStockBill $pb.S4 "INV-B3-$pbTag")
    Assert-Equal 'Submitted' $late.Post.Json.data.status 'karigar bill submitted'
    Assert-Equal 200 (Set-RtPartyStatus $pb.Admin $pb.S4 $false).Code 'supplier deactivated'
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$($late.Draft.id)';" 'nexora_workflow') } 60 'approval instance'
    $id = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$($late.Draft.id)';" 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$id';" 'nexora_workflow')
    Assert-Equal 200 (Invoke-InvAs $pb.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$id/approve" @{ comment = 'RT approve'; rowVersion = $version }).Code 'approved'
    Wait-PbStatus $late.Draft.id 'Rejected|*'
    Assert-True ((Get-PbScalar "select rejection_reason from purchasing.purchase_bills where id = '$($late.Draft.id)';") -like 'party.inactive*') 'rejected with party.inactive'
    Assert-Equal 200 (Set-RtPartyStatus $pb.Admin $pb.S4 $true).Code 'supplier reactivated'
    # Later cases post without approval again.
    Assert-Equal 200 (Invoke-InvAs $pb.Admin POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $rule.Json.data.rowVersion }).Code 'rule deactivated'
}

Invoke-TestCase 'PB-08' 'Accounting: one Auto journal per bill - Dr inventory per category (bullion, necklace), Dr input CGST / SGST, Cr supplier control = total; payable Invoice open item with the bill number and due date; the bill shows Posted and the journal; an unmapped component -> Failed and a posting exception; reprocess -> Posted' {
    Wait-PbStatus $pb.Posted 'Posted|Posted|*'
    $bill = Get-PbBill $pb.Posted
    Assert-True ([bool]$bill.journalNumber) 'journal number on the bill'
    Assert-Equal '1131:1446200.00:0.00,1141:300000.00:0.00,2111:0.00:1798586.00,2131:26193.00:0.00,2131:26193.00:0.00' (Get-PbJournalLines $pb.Posted) 'journal lines'
    Assert-Equal "1|Invoice|Cr|1798586.00|$($bill.number)|$($bill.dueDate)|$($pb.S1)" (Get-SqlScalar "select count(*)||'|'||max(kind)||'|'||max(side)||'|'||max(original_amount)::numeric(19,2)||'|'||max(document_ref)||'|'||max(due_date)||'|'||max(party_id::text) from engine.open_items where journal_id = '$($bill.journalId)';" $pbEngineDb) 'payable open item'

    # PB-02's stone bill used StoneValue, which is not mapped: Failed with a posting exception until the mapping exists.
    Wait-PbStatus $pb.StoneBill 'Posted|Failed|*'
    $event = Get-PbScalar "select event_id from purchasing.purchase_accounting_events where bill_id = '$($pb.StoneBill)';"
    $exception = Get-SqlScalar "select id from engine.posting_exceptions where source_event_id = '$event' order by created_at desc limit 1;" $pbEngineDb
    Assert-True ([bool]$exception) 'posting exception'
    New-PbRule 'StoneValue' 'Dr' $pb.Inventory
    Assert-Equal 200 (Invoke-InvAs $pb.Admin POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$exception/reprocess").Code 'reprocessed'
    Wait-PbStatus $pb.StoneBill 'Posted|Posted|*'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from engine.journals where source_document_id = '$($pb.StoneBill)';" $pbEngineDb) 'one journal for the stone bill'
}

Invoke-TestCase 'PB-09' 'Stock receipt: metal lot (fine 99.900 g, cost = amount into the average pool) and untagged jewellery lot (specific cost; 48 g of metal: gross less stones, F-C5-3); a posted Receipt SR/.. with the bill as source; the bill shows the receipt and a lot per stock line; no stock for service lines' {
    Wait-PbStatus $pb.Posted 'Posted|*|Received'
    $bill = Get-PbBill $pb.Posted
    Assert-True ($bill.stockDocumentNumber -like "SR/$pbFy/*") "receipt number ($($bill.stockDocumentNumber))"
    Assert-Equal "Receipt|Posted|Purchasing|$($bill.number)|NotRequired" (Get-InvScalar "select document_type||'|'||status||'|'||source_module||'|'||source_document_number||'|'||accounting_status from inventory.stock_documents where id = '$($bill.stockDocumentId)';") 'receipt with the bill as source'
    $lines = @($bill.lines | Sort-Object lineNo)
    Assert-True ([bool]$lines[0].lotNumber -and [bool]$lines[1].lotNumber) 'a lot per stock line'
    Assert-Equal 'Average|99.900|0.0000' (Get-InvScalar "select valuation||'|'||fine_weight||'|'||cost_received from inventory.stock_lots where id = '$($lines[0].lotId)';") 'metal lot (average pool valuation: no lot cost, C4 W4)'
    Assert-Equal '1446200.0000' (Get-InvScalar "select cost_value from inventory.stock_movements where lot_id = '$($lines[0].lotId)' and document_id = '$($bill.stockDocumentId)';") 'metal receipt movement carries the bill amount into the average pool'
    Assert-Equal 'Specific|300000.0000' (Get-InvScalar "select valuation||'|'||cost_received from inventory.stock_lots where id = '$($lines[1].lotId)';") 'untagged jewellery lot'
    Assert-Equal '48.000|43.968' (Get-InvScalar "select gross_weight::numeric(12,3)||'|'||fine_weight::numeric(12,3) from inventory.stock_lots where id = '$($lines[1].lotId)';") 'jewellery lot holds the metal weight: 50 g less 2 g stones, fine from the net (F-C5-3, C6b)'
    Assert-Equal 'NotRequired' (Get-PbScalar "select stock_status from purchasing.purchase_bills where number = 'PB/$pbFy/0003' and organization_id = '$($pb.Company)';") 'a service-only bill has no stock'
    Assert-Equal '1' (Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($pb.Posted)';") 'one receipt per bill'
}

Invoke-TestCase 'PB-10' 'Permissions and scope: viewer cannot create (403); outsider cannot read (403); the B3 user gets 404 for a B1 bill; GSTIN masked without parties.taxid.reveal; export with purchasing.bill.export; options under view' {
    Assert-Equal 403 (Invoke-PbAs $pb.Viewer POST 'bills' (New-PbStockBill $pb.S1 "INV-V-$pbTag")).Code 'viewer create'
    Assert-Equal 403 (Invoke-PbAs $pb.Viewer POST "bills/$($pb.Posted)/post" @{ rowVersion = 1 }).Code 'viewer post'
    Assert-Equal 403 (Invoke-PbAs $pb.Outsider GET 'bills').Code 'outsider list'
    Assert-Equal 403 (Invoke-PbAs $pb.Viewer GET 'bills/export').Code 'viewer export'
    Assert-Equal 404 (Invoke-PbAs $pb.B3User GET "bills/$($pb.Posted)").Code 'B3 user, B1 bill'
    Assert-Equal 0 @((Invoke-PbAs $pb.B3User GET 'bills').Json.data.items).Count 'B3 user lists nothing of B1'
    $masked = (Invoke-PbAs $pb.Viewer GET "bills/$($pb.Posted)").Json.data.partyGstin
    Assert-True ($masked -like '*1234' -or $masked -match '^\W+\w{4}$') "GSTIN masked for the viewer"
    Assert-True ((Invoke-PbAs $pb.Admin GET "bills/$($pb.Posted)").Json.data.partyGstin.Length -eq 15) 'GSTIN in full with parties.taxid.reveal'
    $export = Invoke-PbAs $pb.Admin GET 'bills/export'
    Assert-Equal 200 $export.Code "export ($($export.Body))"
    Assert-Equal 200 (Invoke-PbAs $pb.Viewer GET 'form/options').Code 'options'
    Assert-Equal 200 (Invoke-PbAs $pb.Viewer GET "form/suppliers?q=RT&unitId=$($pb.B1)").Code 'suppliers'
    Assert-Equal 200 (Invoke-PbAs $pb.Viewer GET "form/locations?unitId=$($pb.B1)").Code 'locations'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.bill.exported' and organization_id = '$($pb.Company)';" 'nexora_audit') -ge '1' } 30 'export audited'

    # gRPC: DocumentOwner answers user tokens only; Purchasing's service token reads the Inventory lookups.
    Assert-Equal 'OK:True||Posted' (Invoke-InvProbe 'purchasing' $pb.Viewer.Token @($pb.Posted, 'View'))['owner'] 'DocumentOwner view with a user token'
    Assert-Equal 'OK:False|status|Posted' (Invoke-InvProbe 'purchasing' $pb.Clerk.Token @($pb.Posted, 'Remove'))['owner'] 'remove after posting refused by status'
    Assert-Equal 'OK:False|not_found|' (Invoke-InvProbe 'purchasing' $pb.Viewer.Token @([guid]::NewGuid().ToString(), 'View'))['owner'] 'unknown bill'
    $secret = Get-NexoraCredential 'PurchasingServiceClientSecret'
    Assert-True ([bool]$secret) 'PurchasingServiceClientSecret provisioned by configure-secrets.ps1'
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-purchasing'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of nexora-purchasing ($($t.Json.message))"
    Assert-True ((Invoke-InvProbe 'purchasing' $t.Json.data.accessToken @($pb.Posted, 'View'))['owner'] -like 'Unauthenticated:*') "DocumentOwner refuses a service token at authentication, as user-token services do (EM-02) ($((Invoke-InvProbe 'purchasing' $t.Json.data.accessToken @($pb.Posted, 'View'))['owner']))"
    $lookups = Invoke-InvProbe 'purchasing-lookups' $t.Json.data.accessToken @($pb.Company, $pb.B1)
    Assert-True ($lookups['purities'] -like 'OK:*' -and $lookups['purities'] -ne 'OK:0' -and $lookups['locations'] -like 'OK:*' -and $lookups['locations'] -ne 'OK:0') "Inventory lookups with the Purchasing service token ($($lookups['purities']) / $($lookups['locations']))"
}

if ($IncludeOutageTests) {
    $pbEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
    $pbAcctCfgProject = Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api'

    Invoke-TestCase 'PB-11' 'Outage: Accounting Engine stopped -> a bill posts with accounting status Pending; after the restart the journal exists and the bill shows Posted' {
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $r = Invoke-PbPost $pb.Clerk (New-PbBill $pb.B1 $pb.S1 "INV-O1-$pbTag" @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })))
            Assert-Equal 200 $r.Post.Code "submitted ($($r.Post.Body))"
            Wait-PbStatus $r.Draft.id 'Posted|Pending|*'
            $script:engineService = Start-TestService 'engine' $pbEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            Wait-PbStatus $r.Draft.id 'Posted|Posted|*' 120
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $pbEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
    }

    Invoke-TestCase 'PB-12' 'Outage: Inventory stopped -> preview and save answer 503 with nothing saved; a bill posted during the stop gets its receipt after the restart' {
        $posted = Invoke-PbPost $pb.Clerk (New-PbStockBill $pb.S1 "INV-O2-$pbTag")
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 503 (Invoke-PbAs $pb.Clerk POST 'bills/preview' (New-PbStockBill $pb.S1 'P')).Code 'preview unavailable'
            Assert-Equal 503 (Invoke-PbAs $pb.Clerk POST 'bills' (New-PbStockBill $pb.S1 "INV-O3-$pbTag")).Code 'save unavailable'
            Assert-Equal '0' (Get-PbScalar "select count(*) from purchasing.purchase_bills where supplier_bill_no = 'INV-O3-$pbTag';") 'nothing saved'
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            Wait-PbStatus $posted.Draft.id 'Posted|*|Received' 120
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
    }

    Invoke-TestCase 'PB-13' 'Outage: Accounting Configuration stopped -> preview, save and post answer 503, nothing numbered; after the restart the posting succeeds with the next number' {
        $draft = Invoke-PbAs $pb.Clerk POST 'bills' (New-PbBill $pb.B1 $pb.S1 "INV-O4-$pbTag" @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })))
        Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
        $before = Get-PbScalar "select count(*) from purchasing.purchase_bills where organization_id = '$($pb.Company)' and number is not null;"
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7151) -and -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
            Assert-Equal 503 (Invoke-PbAs $pb.Clerk POST 'bills/preview' (New-PbBill $pb.B1 $pb.S1 'P' @((New-PbLine @{ categoryId = $pb.JOBWORK; amount = 1000 })))).Code 'preview unavailable'
            Assert-Equal 503 (Invoke-PbAs $pb.Clerk POST "bills/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'post unavailable'
            Assert-Equal "Draft|$before" "$((Get-PbStatus $draft.Json.data.id).Split('|')[0])|$(Get-PbScalar "select count(*) from purchasing.purchase_bills where organization_id = '$($pb.Company)' and number is not null;")" 'nothing numbered'
            $script:acctCfgService = Start-TestService 'acctcfg' $pbAcctCfgProject 7151 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            $again = Invoke-PbAs $pb.Clerk POST "bills/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }
            Assert-Equal 200 $again.Code "submitted after the restart ($($again.Body))"
            Wait-PbStatus $draft.Json.data.id 'Posted|*'
            Assert-Equal ('PB/{0}/{1:0000}' -f $pbFy, ([int]$before + 1)) (Get-PbBill $draft.Json.data.id).number 'next number, no gap'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' $pbAcctCfgProject 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
    }

    Invoke-TestCase 'PB-14' 'Outage: Purchasing stopped -> its endpoints answer 502 / 503 through the gateway; the Engine and Inventory answers wait in the queue and are applied after the restart' {
        $posted = Invoke-PbPost $pb.Clerk (New-PbStockBill $pb.S1 "INV-O5-$pbTag")
        Wait-PbStatus $posted.Draft.id 'Posted|*' 60
        $stopped = $false
        try {
            Stop-TestService $script:purchasingService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7231) -and -not (Test-NexoraPortInUse 7232) } 30 'Purchasing stopped'
            Assert-True ((Invoke-PbAs $pb.Viewer GET 'bills').Code -in 502, 503) 'gateway answers 502 / 503'
            Wait-Until { [bool](Get-SqlScalar "select id from engine.journals where source_document_id = '$($posted.Draft.id)';" $pbEngineDb) } 90 'the Engine posts while Purchasing is down'
            $script:purchasingService = Start-TestService 'purchasing' $PurchasingProject 7231 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Purchasing readiness after restart'
            Wait-PbStatus $posted.Draft.id 'Posted|Posted|Received' 120
        }
        finally {
            if ($stopped) {
                $script:purchasingService = Start-TestService 'purchasing' $PurchasingProject 7231 $testRetries
                Wait-Until { (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Purchasing readiness after restart'
            }
        }
    }
}
