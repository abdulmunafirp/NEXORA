<#
.SYNOPSIS
    Purchase return (debit note) runtime tests (Phase 4, Sprint 19 C6b). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    PR-00..PR-10 (SupplierBills.md s2.6, Phase4_C6_Task_Plan.md s5): schema and set-up; drafts against a posted bill (what
    is left per line, proportional amount, tax shares at the bill's rates, validation codes); a metal return (lot issued
    from the average pool, PRS/.. stock document, PURCHASE_RETURN_POSTED with price variance, the bill's payable settled
    UpToOpen, gapless DN/.. numbers); a jewellery return by tag numbers (pieces ReturnedToSupplier, specific cost, no
    variance); a value-only service return; a debit note of a bill already paid (open CreditNote item, untouched by a later
    payment, allocated by hand); two returns of the same line (the second limited to the rest, parallel saves); stock gone
    after the draft (return.stock_unavailable); Workflow approval, rejection and the re-check at the answer; permissions,
    branch scope and the additive StockService gRPC fields; and with -IncludeOutageTests an Inventory outage.

    Note: the ids PR-xx are also used by the Phase 3 PasswordReset suite; the suite heading tells them apart.

    One company with branches B1 (Kerala 32, the company's registration) and B3 (branch scope tests) runs the whole story,
    so the tests run in order. Bills come from the Purchasing bill API: bullion 100 g 24K (GST 3 %), a necklace 50 g with
    2 g stones 22K (GST 3 %) and a service line (GST 5 %), received into showroom SR1. GSTINs are generated per run with a
    valid check character and never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$prTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$pr = @{}
$prApi = "$GatewayUrl/api/v1/purchasing"
$prStockApi = "$InvApi/stock"
$prDb = 'nexora_purchasing'
$prEngineDb = 'nexora_acct_engine'
$prToday = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$prFyStart = if ((Get-Date).ToUniversalTime().Month -ge 4) { (Get-Date).ToUniversalTime().Year } else { (Get-Date).ToUniversalTime().Year - 1 }
$prFy = '{0:00}-{1:00}' -f ($prFyStart % 100), (($prFyStart + 1) % 100)
$prReturnKeys = 'purchasing.return.approve,purchasing.return.create,purchasing.return.export,purchasing.return.post,purchasing.return.view'

function Get-PrScalar([string] $Sql) { Get-SqlScalar $Sql $prDb }

function Get-PrEngineScalar([string] $Sql) { Get-SqlScalar $Sql $prEngineDb }

function Invoke-PrAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$prApi/$Path" $Body }

function Get-PrAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($pr.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-PrGstin([string] $State, [int] $N) {
    $letters = ($prTag.ToUpper() -replace '[^A-Z]', '') + 'PQRSTUVW'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (5000 + $N * 17))P"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function Format-PrMoney($Value) { ([decimal]$Value).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

function New-PrBillLine([hashtable] $Values) {
    $line = [ordered]@{ categoryId = $null; description = $null; purityId = $null; purityPercent = $null; grossWeight = $null; stoneWeight = $null; amount = $null; useBoardRate = $false; taxCodeId = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

# Saves and posts a B1 bill of the admin (stock received into SR1) and waits for its journal and receipt.
# Returns @{ Id; Number; Total; Lines (by line no: bill line id); Lots (by line no: lot id); OpenItem }.
function New-PrBill([string] $Party, [object[]] $Lines, [string] $Unit = $pr.B1, $Location = $pr.SR1) {
    $bill = [ordered]@{ unitId = $Unit; partyId = $Party; supplierBillNo = "SB-$([guid]::NewGuid().ToString('N').Substring(0, 8))"; billDate = $prToday; dueDate = $null; locationId = $Location
        roundOff = 0; taxCodeId = $null; note = $null; lines = @($Lines) }
    $created = Invoke-PrAs $pr.Admin POST 'bills' $bill
    Assert-Equal 201 $created.Code "bill draft ($($created.Body))"
    $id = $created.Json.data.id
    $post = Invoke-PrAs $pr.Admin POST "bills/$id/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "bill posted ($($post.Body))"
    Wait-Until { (Get-PrScalar "select status||'|'||accounting_status||'|'||stock_status from purchasing.purchase_bills where id = '$id';") -in 'Posted|Posted|Received', 'Posted|Posted|NotRequired' } 120 "bill $id posted, accounted and received"
    $b = (Invoke-PrAs $pr.Admin GET "bills/$id").Json.data
    $lineIds = @{}; $lots = @{}
    foreach ($l in $b.lines) { $lineIds[[int]$l.lineNo] = $l.id; $lots[[int]$l.lineNo] = $l.lotId }
    $item = Get-PrEngineScalar "select id from engine.open_items where organization_id = '$($pr.Company)' and party_id = '$Party' and document_ref = '$($b.number)' and side = 'Cr';"
    @{ Id = $id; Number = $b.number; Total = [decimal]$b.totalAmount; Lines = $lineIds; Lots = $lots; OpenItem = $item }
}

function New-PrLine([string] $BillLine, $Gross = $null, $Tags = $null, $Amount = $null) {
    [ordered]@{ billLineId = $BillLine; grossWeight = $Gross; tagNumbers = $Tags; amount = $Amount }
}

function New-PrReturn([string] $Bill, [object[]] $Lines, [hashtable] $Extra = @{}) {
    $r = [ordered]@{ billId = $Bill; returnDate = $null; reason = 'RT goods not as ordered'; roundOff = 0; lines = @($Lines) }
    foreach ($k in $Extra.Keys) { $r[$k] = $Extra[$k] }
    $r
}

# Saves the draft and asks to post it; returns @{ Draft; Post }.
function Invoke-PrPost($User, $Return) {
    $created = Invoke-PrAs $User POST 'returns' $Return
    Assert-Equal 201 $created.Code "return draft ($($created.Body))"
    $post = Invoke-PrAs $User POST "returns/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    @{ Draft = $created.Json.data; Post = $post }
}

function Get-PrStatus([string] $Id) { Get-PrScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.purchase_returns where id = '$Id';" }

function Wait-PrStatus([string] $Id, [string] $Pattern, [int] $Seconds = 90) { Wait-Until { (Get-PrStatus $Id) -like $Pattern } $Seconds "return $Id $Pattern" }

function Get-PrReturn([string] $Id, $User = $pr.Admin) { (Invoke-PrAs $User GET "returns/$Id").Json.data }

function Get-PrReturnable([string] $Bill, $User = $pr.Admin) { (Invoke-PrAs $User GET "bills/$Bill/returnable").Json.data }

# Sums of the return's Auto journal: debit|payable Dr|inventory Cr|variance Cr (other income)|variance Dr (expense)|input tax Cr|expense Cr.
function Get-PrJournal([string] $ReturnId) {
    $journal = Get-PrEngineScalar "select id from engine.journals where source_document_id = '$ReturnId';"
    Get-PrEngineScalar ("select sum(debit)::numeric(19,2)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$($pr.Payable)'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(credit) filter (where ledger_account_id = '$($pr.Inventory)'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($pr.OtherIncome)'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(debit) filter (where ledger_account_id = '$($pr.Expense)'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($pr.InputTax)'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(credit) filter (where ledger_account_id = '$($pr.Expense)'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';")
}

# kind|side|original|open|status of the debit note's open item.
function Get-PrNoteItem([string] $ReturnId) {
    Get-PrEngineScalar "select i.kind||'|'||i.side||'|'||i.original_amount::numeric(19,2)||'|'||i.open_amount::numeric(19,2)||'|'||i.status from engine.open_items i join engine.journals j on j.id = i.journal_id where j.source_document_id = '$ReturnId';"
}

function Get-PrOpen([string] $Item) { Get-PrEngineScalar "select open_amount::numeric(19,2)||'|'||status from engine.open_items where id = '$Item';" }

function Get-PrApproval([string] $ReturnId) {
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$ReturnId';" 'nexora_workflow') } 60 'approval instance'
    $id = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$ReturnId';" 'nexora_workflow'
    @{ Id = $id; Version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$id';" 'nexora_workflow') }
}

function New-PrRule([string] $EventCode, [string] $Component, [string] $Side, [string] $Role, $Account = $null) {
    $body = @{ eventCode = $EventCode; component = $Component; side = $Side }
    if ($Role) { $body.accountSource = 'Role'; $body.accountRole = $Role } else { $body.accountSource = 'Fixed'; $body.ledgerAccountId = $Account }
    $r = Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
    Assert-Equal 201 $r.Code "mapping $EventCode $Component $Side ($($r.Body))"
}

# Tags the whole open weight of a jewellery lot into pieces of the given gross weights (stone 0) in SR1; returns the piece ids.
function New-PrTagging([string] $Lot, [decimal[]] $Weights) {
    $lines = foreach ($w in $Weights) {
        [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $null; designId = $null; purityId = $null; description = "RT piece $w g"
            stoneDetails = $null; purityPercent = $null; grossWeight = $w; stoneWeight = 0; huid = $null; costMetal = $null; costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $pr.SR1 }
    }
    $document = [ordered]@{ unitId = $pr.B1; documentDate = $null; reason = $null; note = $null; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $Lot; lines = @($lines) }
    $created = Invoke-InvAs $pr.Admin POST "$prStockApi/taggings" $document
    Assert-Equal 201 $created.Code "tagging draft ($($created.Body))"
    $posted = Invoke-InvAs $pr.Admin POST "$prStockApi/taggings/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $posted.Code "tagging posted ($($posted.Body))"
    @($posted.Json.data.lines | Sort-Object lineNo | ForEach-Object { $_.pieceId })
}

function Get-PrPiece([string] $Id) { (Invoke-InvAs $pr.Admin GET "$prStockApi/pieces/$Id").Json.data.piece }

# Sends the requests at the same time (Windows PowerShell 5.1: System.Net.Http) and returns codes and bodies.
function Invoke-PrParallel($User, [object[]] $Requests) {
    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    try {
        $tasks = foreach ($r in $Requests) {
            $message = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Post), $r.Url
            $message.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue 'Bearer', $User.Token
            $message.Content = New-Object System.Net.Http.StringContent ($r.Body | ConvertTo-Json -Compress -Depth 8), ([Text.Encoding]::UTF8), 'application/json'
            $client.SendAsync($message)
        }
        [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]@($tasks))
        foreach ($t in $tasks) {
            $text = $t.Result.Content.ReadAsStringAsync().Result
            [pscustomobject]@{ Code = [int]$t.Result.StatusCode; Body = $text; Json = $(try { $text | ConvertFrom-Json } catch { $null }) }
        }
    }
    finally { $client.Dispose() }
}

$prField = { param($r) @($r.Json.errors | ForEach-Object { "$($_.code)@$($_.field)" }) -join ';' }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$pr += New-InvCompany "RT-PR-$prTag" "RT returns $prTag" @('B1', 'B3')

Write-Host "`n[PR] Purchase returns / debit notes (Purchasing service)" -ForegroundColor Cyan

Invoke-TestCase 'PR-00' 'Schema and set-up: return tables, checks, indexes, guard triggers, grants, the accounting-event owner; purchasing.return.* keys, the numbering settings and the menu; Inventory type PurchaseReturn and piece status ReturnedToSupplier; company, GST, stock masters, suppliers, bank account, bill / return / payment mappings, open periods, users, the stock bill' {
    Assert-Equal 200 (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code 'Purchasing readiness'
    Assert-Equal 'purchase_return_lines,purchase_returns' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'purchasing' and table_name like 'purchase_return%' order by table_name;" -Scalar -Database $prDb) -join ',') 'return tables'
    Assert-Equal '8' (Get-PrScalar "select count(*) from pg_indexes where schemaname = 'purchasing' and indexname in ('ix_purchase_returns_unit_id','ix_purchase_returns_bill_id','ix_purchase_returns_org_date','ux_purchase_returns_number','ix_purchase_returns_approval_submission_id','ux_purchase_return_lines_no','ix_purchase_return_lines_bill_line_id','ix_purchase_accounting_events_return_id');") 'indexes'
    Assert-Equal '2' (Get-PrScalar "select count(distinct tgname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'purchasing' and not t.tgisinternal and c.relname in ('purchase_returns','purchase_return_lines');") 'guard triggers'
    Assert-Equal '10' (Get-PrScalar "select count(*) from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'purchasing' and c.contype = 'c' and c.conname like 'ck_purchase_return%';") 'check constraints'
    Assert-True ((Get-PrScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_purchase_accounting_events_owner';") -like '*return_id*') 'an accounting event belongs to a bill, a payment or a return'
    Assert-Equal 'false|true|true' (Get-PrScalar "select has_table_privilege('nexora_purchasing_app','purchasing.purchase_returns','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.purchase_return_lines','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.purchase_returns','UPDATE');") 'runtime grants (DELETE only on draft lines)'
    Assert-True ((Get-InvScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_stock_documents_type';") -like "*PurchaseReturn*") 'Inventory document type PurchaseReturn'
    Assert-True ((Get-InvScalar "select pg_get_constraintdef(oid) from pg_constraint where conname = 'ck_stock_pieces_status';") -like "*ReturnedToSupplier*") 'Inventory piece status ReturnedToSupplier'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'purchasing.return.%' and owner_service = 'nexora-purchasing' and active;" 'nexora_useradmin') -eq $prReturnKeys } 60 'five purchasing.return.* permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where key in ('numbering.purchase-return.format','numbering.stock-purchase-return.format') and active;" 'nexora_config') -eq '2' } 60 'two numbering settings registered'
    Assert-Equal 'Purchasing|Purchase returns|/purchasing/returns|purchasing.return.view' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route||'|'||i.permission_key from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'purchasing.returns';" 'nexora_useradmin') 'menu Purchasing -> Purchase returns'
    Wait-Until { (Get-PrScalar "select count(*) from purchasing.organizations where id in ('$($pr.Company)','$($pr.B1)','$($pr.B3)');") -eq '3' } 60 'units known to Purchasing'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id = '$($pr.Company)';") -eq '1' } 60 'company known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($pr.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.organizations where id = '$($pr.Company)';" 'nexora_acct_config') -eq '1' } 60 'company known to Accounting Configuration'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view', 'accounts.event.configure',
        'accounts.posting-exception.view', 'accounts.journal.view', 'accounts.bank.view', 'accounts.bank.configure', 'accounts.allocation.manage', 'accounts.tax.view', 'accounts.tax.configure',
        'inventory.master.view', 'inventory.master.configure', 'inventory.stock.view', 'inventory.cost.view', 'inventory.tag.create', 'config.setting.view', 'config.setting.configure',
        'workflow.rule.view', 'workflow.rule.configure', 'workflow.approval.view')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit'))
    $bills = @('purchasing.bill.view', 'purchasing.bill.create', 'purchasing.bill.post', 'purchasing.payment.view', 'purchasing.payment.create', 'purchasing.payment.post')
    $returns = @('purchasing.return.view', 'purchasing.return.create', 'purchasing.return.post', 'purchasing.return.export')
    $pr.Admin = New-InvUser $prTag $pr.Company 'admin' ($setup + $parties + $bills + $returns)
    $pr.Approver = New-InvUser $prTag $pr.Company 'approver' @('purchasing.return.view', 'purchasing.return.approve', 'workflow.approval.view', 'workflow.approval.decide')
    $pr.Clerk = New-InvUser $prTag $pr.Company 'clerk' @('purchasing.bill.view', 'purchasing.return.view', 'purchasing.return.create', 'purchasing.return.post')
    $pr.Viewer = New-InvUser $prTag $pr.Company 'viewer' @('purchasing.return.view')
    $pr.Outsider = New-InvUser $prTag $pr.Company 'outsider' @('inventory.master.view')
    $pr.B3User = New-InvUser $prTag $pr.Company 'branch3' @('purchasing.return.view', 'purchasing.return.create')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($pr.B3User.Id)/data-scopes?organizationId=$($pr.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $pr.B3; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B3 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$prFyStart"; startDate = "$prFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $pr.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }

    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $pr.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $codes = @((Invoke-InvAs $pr.Admin GET "$tax/codes").Json.data)
    $gst3 = @($codes | Where-Object code -eq 'GST3')[0].id
    $gst5 = @($codes | Where-Object code -eq 'GST5')[0].id
    $r = Invoke-InvAs $pr.Admin POST "$tax/registrations" @{ unitId = $pr.Company; gstin = (New-PrGstin '32' 1); registrationType = 'Regular'; legalName = "RT returns $prTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $r.Code "registration ($($r.Body))"

    Assert-Equal 200 (Invoke-InvAs $pr.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($c in 'BULLION', 'NECKLACE', 'JOBWORK') { $pr[$c] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($pr.Company)' and code = '$c';" }
    $pr.P22 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($pr.Company)' and m.code = 'XAU' and p.code = '22K';"
    $pr.P24 = Get-InvScalar "select p.id from inventory.purities p join inventory.metals m on m.id = p.metal_id where m.organization_id = '$($pr.Company)' and m.code = 'XAU' and p.code = '24K';"
    foreach ($pair in @(@('BULLION', $gst3), @('NECKLACE', $gst3), @('JOBWORK', $gst5))) {
        $c = @((Invoke-InvAs $pr.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $pair[0])[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $pair[1]; sortOrder = $c.sortOrder }
        Wait-Until { (Invoke-InvAs $pr.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200 } 30 "tax code of $($pair[0])"
    }
    $w1 = Invoke-InvAs $pr.Admin POST "$InvApi/warehouses" @{ unitId = $pr.B1; code = "RW1$prTag"; name = 'RT returns B1' }
    Assert-Equal 201 $w1.Code "B1 warehouse ($($w1.Body))"
    $l1 = Invoke-InvAs $pr.Admin POST "$InvApi/locations" @{ warehouseId = $w1.Json.data.id; code = 'SR1'; name = 'RT SR1'; type = 'Showroom'; partyId = $null }
    Assert-Equal 201 $l1.Code "location SR1 ($($l1.Body))"
    $pr.SR1 = $l1.Json.data.id

    foreach ($a in @(@('BankLedger', '1112'), @('Inventory', '1131'), @('Payable', '2111'), @('InputTax', '2131'), @('OtherIncome', '4910'), @('Expense', '6300'))) {
        $pr[$a[0]] = Get-PrAccount $a[1]
        Assert-True ([bool]$pr[$a[0]]) "standard chart account $($a[1])"
    }
    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 1'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    # S1: the stock supplier; S3: service bills paid in full (PR-05).
    foreach ($s in @(@('S1', 11), @('S3', 13))) {
        $r = New-RtParty $pr.Admin @{ code = "$($s[0])-$prTag"; name = "RT return supplier $($s[0]) $prTag"; partyType = 'Supplier'; supplierType = 'Trade'; registrationType = 'Registered'
            gstin = (New-PrGstin '32' $s[1]); stateCode = $null; creditDays = 45; payableAccountId = $pr.Payable; addresses = $address }
        Assert-Equal 201 $r.Code "supplier $($s[0]) ($($r.Body))"
        $pr[$s[0]] = $r.Json.data.id
    }
    $bank = Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/accounts/bank-accounts" @{ kind = 'Bank'; ledgerAccountId = $pr.BankLedger; name = "RT bank $prTag"; bankName = 'RT Bank'; accountNumber = '007654321098'; routingCode = 'rtbk0007654' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $pr.Bank = $bank.Json.data.id

    foreach ($component in 'MetalValue', 'JewelleryValue') { New-PrRule 'PURCHASE_BILL_POSTED' $component 'Dr' $null $pr.Inventory }
    New-PrRule 'PURCHASE_BILL_POSTED' 'ServiceCharges' 'Dr' $null $pr.Expense
    foreach ($component in 'CGST', 'SGST', 'IGST') { New-PrRule 'PURCHASE_BILL_POSTED' $component 'Dr' $null $pr.InputTax }
    New-PrRule 'PURCHASE_BILL_POSTED' 'Gross' 'Cr' 'PartyControl'
    New-PrRule 'PURCHASE_RETURN_POSTED' 'Gross' 'Dr' 'PartyControl'
    foreach ($component in 'MetalValue', 'JewelleryValue') { New-PrRule 'PURCHASE_RETURN_POSTED' $component 'Cr' $null $pr.Inventory }
    New-PrRule 'PURCHASE_RETURN_POSTED' 'ServiceCharges' 'Cr' $null $pr.Expense
    New-PrRule 'PURCHASE_RETURN_POSTED' 'PriceVarianceDebit' 'Dr' $null $pr.Expense
    New-PrRule 'PURCHASE_RETURN_POSTED' 'PriceVarianceCredit' 'Cr' $null $pr.OtherIncome
    foreach ($component in 'CGST', 'SGST', 'IGST') { New-PrRule 'PURCHASE_RETURN_POSTED' $component 'Cr' $null $pr.InputTax }
    New-PrRule 'PURCHASE_RETURN_POSTED' 'RoundOffDebit' 'Dr' $null $pr.Expense
    New-PrRule 'PURCHASE_RETURN_POSTED' 'RoundOffCredit' 'Cr' $null $pr.Expense
    New-PrRule 'SUPPLIER_PAYMENT_MADE' 'Paid' 'Dr' 'PartyControl'
    New-PrRule 'SUPPLIER_PAYMENT_MADE' 'Paid' 'Cr' 'BankAccount'
    Assert-Equal 200 (Set-InvSetting $pr.Admin 'purchasing.bill.attachment-required' $false).Code 'bills without attachments'

    # Bill M: bullion 100 g 24K, necklace 50 g (2 g stones) 22K, a service line; CGST + SGST.
    $pr.M = New-PrBill $pr.S1 @(
        (New-PrBillLine @{ categoryId = $pr.BULLION; purityId = $pr.P24; grossWeight = 100; amount = 1446200 }),
        (New-PrBillLine @{ categoryId = $pr.NECKLACE; purityId = $pr.P22; grossWeight = 50; stoneWeight = 2; amount = 300000 }),
        (New-PrBillLine @{ categoryId = $pr.JOBWORK; description = 'RT hallmarking'; amount = 10000 }))
    Assert-Equal '1809086.00' (Format-PrMoney $pr.M.Total) 'bill total (1 756 200 + CGST / SGST 21 693, 4 500 and 250 each)'
    Assert-True ([bool]$pr.M.Lots[1] -and [bool]$pr.M.Lots[2] -and -not $pr.M.Lots[3]) 'a lot per stock line'
    Assert-True ([bool]$pr.M.OpenItem) 'payable open item with the bill number'
}

Invoke-TestCase 'PR-01' 'Draft against a posted bill: what each line can still return; preview with the proportional amount and the tax shares at the bill''s rates; save / update / cancel; more than is left 422 return.exceeds_bill; a bill that is not posted 422 return.bill_invalid; validation codes with field names; stale row version 409' {
    $able = Get-PrReturnable $pr.M.Id
    $lines = @($able.lines | Sort-Object lineNo)
    Assert-Equal "Posted|True|3|Metal:100:1446200|Jewellery:50:300000|Service::10000" "$($able.status)|$($able.stockAvailable)|$($lines.Count)|$((($lines | ForEach-Object { "$($_.lineKind):$(if ($null -ne $_.remainingGrossWeight) { Format-InvNumber $_.remainingGrossWeight }):$(Format-InvNumber $_.remainingAmount)" }) -join '|'))" 'returnable lines'
    Assert-Equal '100|48' "$(Format-InvNumber $lines[0].lotOpenWeight)|$(Format-InvNumber $lines[1].lotOpenWeight)" 'open weight of the lots (the necklace lot holds 48 g of metal)'

    $p = Invoke-PrAs $pr.Clerk POST 'returns/preview' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 40)))
    Assert-Equal 200 $p.Code "preview ($($p.Body))"
    $l = $p.Json.data.lines[0]
    Assert-Equal '40|40|39.96|578480.00|8677.20|8677.20|595834.40|True' "$(Format-InvNumber $l.grossWeight)|$(Format-InvNumber $l.netWeight)|$(Format-InvNumber $l.fineWeight)|$(Format-PrMoney $l.amount)|$(Format-PrMoney $l.cgstAmount)|$(Format-PrMoney $l.sgstAmount)|$(Format-PrMoney $p.Json.data.totalAmount)|$($p.Json.data.periodOpen)" 'proportional amount and tax shares'

    $created = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 40 $null 580000)))
    Assert-Equal 201 $created.Code "draft ($($created.Body))"
    $d = $created.Json.data
    Assert-True ($d.draftRef -like 'DRAFT-*' -and $null -eq $d.number) 'draft reference, no number'
    Assert-Equal "Draft|$($pr.M.Number)|580000.00|17400.00|597400.00|NotRequired" "$($d.status)|$($d.billNumber)|$(Format-PrMoney $d.taxableAmount)|$(Format-PrMoney $d.taxAmount)|$(Format-PrMoney $d.totalAmount)|$($d.stockStatus)" 'draft with the amount entered and its tax share'
    $pr.Metal = $d.id

    $updated = Invoke-PrAs $pr.Clerk PUT "returns/$($d.id)" @{ return = (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 40 $null 580000)) @{ reason = 'RT purity below the order' }); rowVersion = $d.rowVersion }
    Assert-Equal 200 $updated.Code "update ($($updated.Body))"
    Assert-Equal 'RT purity below the order' $updated.Json.data.reason 'reason updated'
    Assert-Equal 409 (Invoke-PrAs $pr.Clerk PUT "returns/$($d.id)" @{ return = (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 40 $null 580000))); rowVersion = $d.rowVersion }).Code 'stale row version'
    Assert-Equal '60' (Format-InvNumber @((Get-PrReturnable $pr.M.Id).lines | Sort-Object lineNo)[0].remainingGrossWeight) 'the draft counts against the bill line'

    Assert-InvError (Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 61)))) 422 'return.exceeds_bill' 'more weight than is left'
    Assert-InvError (Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[3] $null $null 10001)))) 422 'return.exceeds_bill' 'more value than is left'
    $draftBill = Invoke-PrAs $pr.Admin POST 'bills' ([ordered]@{ unitId = $pr.B1; partyId = $pr.S1; supplierBillNo = "SB-D-$prTag"; billDate = $prToday; dueDate = $null; locationId = $null; roundOff = 0; taxCodeId = $null; note = $null
        lines = @((New-PrBillLine @{ categoryId = $pr.JOBWORK; description = 'RT draft'; amount = 100 })) })
    Assert-Equal 201 $draftBill.Code "draft bill ($($draftBill.Body))"
    Assert-InvError (Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $draftBill.Json.data.id @((New-PrLine $draftBill.Json.data.lines[0].id $null $null 10)))) 422 'return.bill_invalid' 'a bill that is not posted'

    $bad = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[3] $null $null 10)) @{ reason = 'x' })
    Assert-True ($bad.Code -eq 400 -and (& $prField $bad) -like 'return.reason_invalid@*reason') "reason too short ($($bad.Body))"
    $bad = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @())
    Assert-True ($bad.Code -eq 400 -and (& $prField $bad) -like 'return.line_invalid@*lines') "no line ($($bad.Body))"
    $bad = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 1 @('RT-NOPE'))))
    Assert-True ($bad.Code -eq 400 -and (& $prField $bad) -like 'return.line_invalid@*lines`[0`].tagNumbers') "tags on a metal line ($($bad.Body))"
    $bad = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[3] 1 $null 10)))
    Assert-True ($bad.Code -eq 400 -and (& $prField $bad) -like 'return.line_invalid@*lines`[0`]') "weight on a service line ($($bad.Body))"
    $future = (Get-Date $prToday).AddDays(2).ToString('yyyy-MM-dd')
    $bad = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[3] $null $null 10)) @{ returnDate = $future })
    Assert-True ($bad.Code -eq 400 -and (& $prField $bad) -like 'purchasing.date_invalid@*returnDate') "return date in the future ($($bad.Body))"
    Assert-Equal '1' (Get-PrScalar "select count(*) from purchasing.purchase_returns where organization_id = '$($pr.Company)';") 'nothing saved on errors'

    $extra = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[3] $null $null 100)))
    Assert-Equal 201 $extra.Code "second draft ($($extra.Body))"
    $cancelled = Invoke-PrAs $pr.Clerk POST "returns/$($extra.Json.data.id)/cancel" @{ rowVersion = $extra.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($cancelled.Code)|$($cancelled.Json.data.status)" "cancel ($($cancelled.Body))"
    Assert-Equal '10000' (Format-InvNumber @((Get-PrReturnable $pr.M.Id).lines | Sort-Object lineNo)[2].remainingAmount) 'a cancelled return does not count'
}

Invoke-TestCase 'PR-02' 'Metal return: posted with DN/yy-yy/0001; the lot issued from the average pool by a posted PRS/.. document with the return as source; PURCHASE_RETURN_POSTED Dr payable 597 400 / Cr inventory 578 480 at stock value / Cr price variance 1 520 / Cr input CGST + SGST 17 400; the bill''s open item allocated (UpToOpen) and the debit note settled; audited' {
    $r = Get-PrReturn $pr.Metal
    $post = Invoke-PrAs $pr.Clerk POST "returns/$($pr.Metal)/post" @{ rowVersion = $r.rowVersion }
    # Posting goes through Workflow (no rule: approved at once); the answer posts, numbers and publishes the stock issue.
    Assert-Equal '200|Submitted' "$($post.Code)|$($post.Json.data.status)" "posting asked ($($post.Body))"
    Wait-PrStatus $pr.Metal 'Posted|Issued|Posted' 120
    $r = Get-PrReturn $pr.Metal
    Assert-Equal "DN/$prFy/0001" $r.number 'first debit note number'
    Assert-True ($r.stockDocumentNumber -like "PRS/$prFy/*") "stock document number ($($r.stockDocumentNumber))"
    Assert-Equal "PurchaseReturn|Posted|Purchasing|$($r.number)" (Get-InvScalar "select document_type||'|'||status||'|'||source_module||'|'||source_document_number from inventory.stock_documents where id = '$($r.stockDocumentId)';") 'Inventory document with the return as source'
    Assert-Equal 'PurchaseReturn|Out|40.000|578480.00' (Get-InvScalar "select movement_type||'|'||(case when to_location_id is null and from_location_id is not null then 'Out' else 'In' end)||'|'||abs(gross_weight)::numeric(12,3)||'|'||abs(cost_value)::numeric(19,2) from inventory.stock_movements where document_id = '$($r.stockDocumentId)';") 'one Out movement at the pool average'
    Assert-Equal '60' (Format-InvNumber (Get-InvScalar "select open_gross_weight from inventory.stock_lots where id = '$($pr.M.Lots[1])';")) 'lot open weight'
    Assert-Equal '578480.00|578480.00' "$(Format-PrMoney $r.stockValue)|$(Format-PrMoney $r.lines[0].stockValue)" 'stock value on the return and its line'
    Assert-True ($r.journalNumber -and $r.accountingStatus -eq 'Posted') 'journal number'
    Assert-Equal '597400.00|597400.00|578480.00|1520.00|0.00|17400.00|0.00' (Get-PrJournal $pr.Metal) 'Dr payable / Cr inventory, price variance and input tax'
    Assert-Equal 'CreditNote|Dr|597400.00|0.00|Settled' (Get-PrNoteItem $pr.Metal) 'the debit note is a CreditNote item, settled against the bill'
    Assert-Equal '1211686.00|PartlyAllocated' (Get-PrOpen $pr.M.OpenItem) 'the bill''s payable reduced by the debit note'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.return.posted' and entity_id = '$($pr.Metal)';" 'nexora_audit') -eq 1 } 30 'posting audited'
}

Invoke-TestCase 'PR-03' 'Jewellery return by tag numbers of pieces tagged from the bill''s lot: the piece ReturnedToSupplier at its specific cost, no price variance; a tag that is not from the bill''s lot 422 return.stock_unavailable' {
    $pieces = New-PrTagging $pr.M.Lots[2] @(30, 18)
    $piece = Get-PrPiece $pieces[0]
    $pr.Tag = $piece.tagNo
    $cost = [decimal]$piece.costTotal
    Assert-True ($cost -gt 0) "piece cost ($cost)"
    Assert-InvError (Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[2] $null @("RT-NOPE-$prTag"))))) 422 'return.stock_unavailable' 'unknown tag'
    $j = Invoke-PrPost $pr.Clerk (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[2] $null @($pr.Tag.ToLowerInvariant()) $cost)))
    Assert-Equal 200 $j.Post.Code "posted ($($j.Post.Body))"
    $pr.Jewel = $j.Draft.id
    $l = $j.Draft.lines[0]
    Assert-Equal "$($pr.Tag)|30|30|$($pieces[0])" "$(@($l.tagNumbers) -join ',')|$(Format-InvNumber $l.grossWeight)|$(Format-InvNumber $l.netWeight)|$(@($l.pieceIds) -join ',')" 'the piece by its tag (any case), weights from the piece'
    Wait-PrStatus $pr.Jewel 'Posted|Issued|Posted' 120
    Assert-Equal 'ReturnedToSupplier' (Get-PrPiece $pieces[0]).status 'piece returned to the supplier'
    Assert-Equal 'InStock' (Get-PrPiece $pieces[1]).status 'the other piece stays'
    $r = Get-PrReturn $pr.Jewel
    Assert-Equal "$(Format-PrMoney $cost)|$(Format-PrMoney $cost)" "$(Format-PrMoney $r.stockValue)|$(Format-PrMoney $r.taxableAmount)" 'stock value = specific cost = amount'
    $tax = [decimal]$r.taxAmount
    Assert-Equal "$(Format-PrMoney ($cost + $tax))|$(Format-PrMoney ($cost + $tax))|$(Format-PrMoney $cost)|0.00|0.00|$(Format-PrMoney $tax)|0.00" (Get-PrJournal $pr.Jewel) 'no price variance'
    Assert-Equal "DN/$prFy/0002" $r.number 'second number'
}

Invoke-TestCase 'PR-04' 'Value-only return of a service line: no stock document (NotRequired), accounting at once: Dr payable / Cr the service expense and the input tax' {
    $s = Invoke-PrPost $pr.Clerk (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[3] $null $null 4000)))
    Assert-Equal 200 $s.Post.Code "posted ($($s.Post.Body))"
    Assert-Equal '4000.00|100.00|100.00|4200.00' "$(Format-PrMoney $s.Draft.taxableAmount)|$(Format-PrMoney $s.Draft.lines[0].cgstAmount)|$(Format-PrMoney $s.Draft.lines[0].sgstAmount)|$(Format-PrMoney $s.Draft.totalAmount)" 'tax share at 5 %'
    Wait-PrStatus $s.Draft.id 'Posted|NotRequired|Posted'
    Assert-Equal '|0.00' (Get-PrScalar "select coalesce(stock_document_id::text,'')||'|'||stock_value::numeric(19,2) from purchasing.purchase_returns where id = '$($s.Draft.id)';") 'no stock document, stock value 0'
    Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($s.Draft.id)';") 'nothing in Inventory'
    Assert-Equal '4200.00|4200.00|0.00|0.00|0.00|200.00|4000.00' (Get-PrJournal $s.Draft.id) 'Dr payable / Cr expense and input tax'
    Assert-Equal "DN/$prFy/0003" (Get-PrReturn $s.Draft.id).number 'third number'
}

Invoke-TestCase 'PR-05' 'Bill already paid in full: the debit note stays an open CreditNote item; a later supplier payment of another bill does not touch it; a manual allocation settles it against a third bill' {
    $service = { param([decimal] $Amount) New-PrBill $pr.S3 @((New-PrBillLine @{ categoryId = $pr.JOBWORK; description = 'RT service'; amount = $Amount })) $pr.B1 $null }
    $pay = {
        param($Bill)
        $p = [ordered]@{ unitId = $pr.B1; partyId = $pr.S3; paymentDate = $prToday; mode = 'BankTransfer'; bankAccountId = $pr.Bank; instrumentNo = $null; instrumentDate = $null
            paidAmount = $null; note = $null; allocations = @([ordered]@{ documentRef = $Bill.Number; amount = $null; discount = $null }) }
        $created = Invoke-PrAs $pr.Admin POST 'payments' $p
        Assert-Equal 201 $created.Code "payment draft ($($created.Body))"
        $post = Invoke-PrAs $pr.Admin POST "payments/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
        Assert-Equal 200 $post.Code "payment posted ($($post.Body))"
        Wait-Until { (Get-PrScalar "select status||'|'||accounting_status from purchasing.supplier_payments where id = '$($created.Json.data.id)';") -eq 'Posted|Posted' } 90 'payment posted with its journal'
    }
    $paid = & $service 2000
    & $pay $paid
    Assert-Equal '0.00|Settled' (Get-PrOpen $paid.OpenItem) 'bill paid in full'

    $n = Invoke-PrPost $pr.Clerk (New-PrReturn $paid.Id @((New-PrLine $paid.Lines[1] $null $null 500)))
    Assert-Equal 200 $n.Post.Code "posted ($($n.Post.Body))"
    Wait-PrStatus $n.Draft.id 'Posted|NotRequired|Posted'
    Assert-Equal 'CreditNote|Dr|525.00|525.00|Open' (Get-PrNoteItem $n.Draft.id) 'nothing to settle: the debit note stays open'
    Assert-Equal '0' (Get-PrEngineScalar "select count(*) from engine.posting_exceptions p join engine.journals j on j.source_event_id = p.source_event_id where j.source_document_id = '$($n.Draft.id)';") 'no posting exception'

    $other = & $service 1000
    & $pay $other
    Assert-Equal '0.00|Settled' (Get-PrOpen $other.OpenItem) 'the other bill paid by its ref'
    Assert-Equal 'CreditNote|Dr|525.00|525.00|Open' (Get-PrNoteItem $n.Draft.id) 'the debit note is untouched by the payment'

    $third = & $service 400
    $note = Get-PrEngineScalar "select i.id from engine.open_items i join engine.journals j on j.id = i.journal_id where j.source_document_id = '$($n.Draft.id)';"
    $a = Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/accounts/allocations" @{ partyId = $pr.S3; items = @(@{ debitOpenItemId = $note; creditOpenItemId = $third.OpenItem; amount = 420 }) }
    Assert-Equal 201 $a.Code "manual allocation ($($a.Body))"
    Assert-Equal 'CreditNote|Dr|525.00|105.00|PartlyAllocated' (Get-PrNoteItem $n.Draft.id) 'the debit note allocated by hand'
    Assert-Equal '0.00|Settled' (Get-PrOpen $third.OpenItem) 'the third bill settled by the debit note'
}

Invoke-TestCase 'PR-06' 'Two returns of the same line: the second is limited to the rest (422 return.exceeds_bill above it); two saves at the same time for more than is left together -> exactly one 201, the other 422 return.exceeds_bill' {
    $first = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 50)))
    Assert-Equal 201 $first.Code "first draft ($($first.Body))"
    Assert-InvError (Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 20)))) 422 'return.exceeds_bill' 'second above the rest'
    $second = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 10)))
    Assert-Equal 201 $second.Code "second draft limited to the rest ($($second.Body))"
    $line = @((Get-PrReturnable $pr.M.Id).lines | Sort-Object lineNo)[0]
    Assert-Equal '0|0' "$(Format-InvNumber $line.remainingGrossWeight)|$(Format-InvNumber $line.remainingAmount)" 'nothing left on the bullion line'
    foreach ($d in @($first.Json.data, $second.Json.data)) { Assert-Equal 200 (Invoke-PrAs $pr.Clerk POST "returns/$($d.id)/cancel" @{ rowVersion = $d.rowVersion }).Code 'draft cancelled' }

    $body = New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 40))
    $answers = @(Invoke-PrParallel $pr.Clerk @(@{ Url = "$prApi/returns"; Body = $body }, @{ Url = "$prApi/returns"; Body = $body }))
    Assert-Equal '201,422' ((@($answers | ForEach-Object { $_.Code }) | Sort-Object) -join ',') "one save wins ($(@($answers | ForEach-Object { $_.Body }) -join ' / '))"
    $lost = @($answers | Where-Object Code -eq 422)[0]
    Assert-True (@($lost.Json.errors | ForEach-Object { $_.code }) -contains 'return.exceeds_bill') "the other return.exceeds_bill ($($lost.Body))"
    $won = @($answers | Where-Object Code -eq 201)[0].Json.data
    Assert-Equal 200 (Invoke-PrAs $pr.Clerk POST "returns/$($won.id)/post" @{ rowVersion = $won.rowVersion }).Code 'the winner posted'
    Wait-PrStatus $won.id 'Posted|Issued|Posted' 120
    Assert-Equal '20' (Format-InvNumber (Get-InvScalar "select open_gross_weight from inventory.stock_lots where id = '$($pr.M.Lots[1])';")) 'lot open weight'
}

Invoke-TestCase 'PR-07' 'Stock no longer available: the lot tagged away after the draft -> posting refused 422 return.stock_unavailable, the return stays a draft without a number' {
    $pr.J = New-PrBill $pr.S1 @((New-PrBillLine @{ categoryId = $pr.NECKLACE; purityId = $pr.P22; grossWeight = 20; amount = 100000 }))
    $draft = Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.J.Id @((New-PrLine $pr.J.Lines[1] 10)))
    Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
    New-PrTagging $pr.J.Lots[1] @(20) | Out-Null
    Assert-InvError (Invoke-PrAs $pr.Clerk POST "returns/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }) 422 'return.stock_unavailable' 'posting after the lot was tagged'
    Assert-Equal 'Draft|' (Get-PrScalar "select status||'|'||coalesce(number,'') from purchasing.purchase_returns where id = '$($draft.Json.data.id)';") 'still a draft, nothing numbered'
    Assert-Equal 'False' "$((Get-PrReturnable $pr.J.Id).lines[0].lotOpenWeight -gt 0)" 'the lot holds nothing'
}

Invoke-TestCase 'PR-08' 'Approval (type purchasing.return): an amount rule -> Submitted, the approver posts it; a rejection -> Rejected with nothing numbered; stock gone before the answer -> Rejected with return.stock_unavailable; DN numbers gapless' {
    $rule = Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'purchasing.return'; name = "RT returns $prTag"; organizationUnitId = $null; amountFrom = 40000; amountTo = $null
        requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $pr.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    try {
        $big = Invoke-PrPost $pr.Clerk (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 10)))
        Assert-Equal '200|Submitted' "$($big.Post.Code)|$($big.Post.Json.data.status)" "submitted ($($big.Post.Body))"
        $approval = Get-PrApproval $big.Draft.id
        Assert-Equal 200 (Invoke-InvAs $pr.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$($approval.Id)/approve" @{ comment = 'RT approve'; rowVersion = $approval.Version }).Code 'approved'
        Wait-PrStatus $big.Draft.id 'Posted|Issued|Posted' 120
        Assert-True ([bool](Get-PrReturn $big.Draft.id).approvedBy) 'approver recorded'

        $rejected = Invoke-PrPost $pr.Clerk (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 5)))
        Assert-Equal 'Submitted' $rejected.Post.Json.data.status 'second submitted'
        $approval = Get-PrApproval $rejected.Draft.id
        Assert-Equal 200 (Invoke-InvAs $pr.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$($approval.Id)/reject" @{ comment = 'RT keep it'; rowVersion = $approval.Version }).Code 'rejected'
        Wait-PrStatus $rejected.Draft.id 'Rejected|*'
        Assert-Equal '' (Get-PrScalar "select coalesce(number,'') from purchasing.purchase_returns where id = '$($rejected.Draft.id)';") 'nothing numbered'
        Assert-Equal '10' (Format-InvNumber @((Get-PrReturnable $pr.M.Id).lines | Sort-Object lineNo)[0].remainingGrossWeight) 'a rejected return does not count'

        $k = New-PrBill $pr.S1 @((New-PrBillLine @{ categoryId = $pr.NECKLACE; purityId = $pr.P22; grossWeight = 10; amount = 50000 }))
        $late = Invoke-PrPost $pr.Clerk (New-PrReturn $k.Id @((New-PrLine $k.Lines[1])))
        Assert-Equal 'Submitted' $late.Post.Json.data.status "whole lot submitted ($($late.Post.Body))"
        New-PrTagging $k.Lots[1] @(10) | Out-Null
        $approval = Get-PrApproval $late.Draft.id
        Assert-Equal 200 (Invoke-InvAs $pr.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$($approval.Id)/approve" @{ comment = 'RT approve'; rowVersion = $approval.Version }).Code 'approved'
        Wait-PrStatus $late.Draft.id 'Rejected|*'
        Assert-True ((Get-PrScalar "select rejection_reason from purchasing.purchase_returns where id = '$($late.Draft.id)';") -like 'return.stock_unavailable*') 'rejected with return.stock_unavailable'
        Assert-Equal '' (Get-PrScalar "select coalesce(number,'') from purchasing.purchase_returns where id = '$($late.Draft.id)';") 'nothing numbered'
    }
    finally {
        Assert-Equal 200 (Invoke-InvAs $pr.Admin POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $rule.Json.data.rowVersion }).Code 'rule deactivated'
    }

    $numbers = @(Invoke-Sql "select number from purchasing.purchase_returns where organization_id = '$($pr.Company)' and number is not null order by number;" -Scalar -Database $prDb | Where-Object { $_ })
    $expected = @(1..$numbers.Count | ForEach-Object { "DN/$prFy/{0:0000}" -f $_ })
    Assert-Equal ($expected -join ',') ($numbers -join ',') 'gapless numbers (refusals, rejections and drafts took none)'
}

Invoke-TestCase 'PR-09' 'Permissions and scope: viewer cannot create or post (403); outsider cannot read (403); the B3 user gets 404 for a B1 return and lists none; GSTIN masked; the bill view lists the bill''s returns; export audited; StockService GetPieces / GetLots by lot ids with the Purchasing service token (source lot, open weight)' {
    Assert-Equal 403 (Invoke-PrAs $pr.Viewer POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[3] $null $null 10)))).Code 'viewer create'
    Assert-Equal 403 (Invoke-PrAs $pr.Viewer POST "returns/$($pr.Metal)/post" @{ rowVersion = 1 }).Code 'viewer post'
    Assert-Equal 403 (Invoke-PrAs $pr.Outsider GET 'returns').Code 'outsider list'
    Assert-Equal 403 (Invoke-PrAs $pr.Outsider GET "bills/$($pr.M.Id)/returnable").Code 'outsider returnable'
    Assert-Equal 403 (Invoke-PrAs $pr.Viewer GET 'returns/export').Code 'viewer export'
    Assert-Equal 404 (Invoke-PrAs $pr.B3User GET "returns/$($pr.Metal)").Code 'B3 user, B1 return'
    Assert-Equal 0 @((Invoke-PrAs $pr.B3User GET 'returns').Json.data.items).Count 'B3 user lists nothing of B1'
    $viewed = Get-PrReturn $pr.Metal $pr.Viewer
    Assert-True ($viewed.partyGstin.Length -eq 8 -and $viewed.partyGstin -notmatch '^[0-9]{2}[A-Z]') "GSTIN masked without parties.taxid.reveal (length $($viewed.partyGstin.Length))"
    $list = Invoke-PrAs $pr.Viewer GET "returns?billId=$($pr.M.Id)"
    Assert-Equal 200 $list.Code "viewer list ($($list.Body))"
    Assert-True (@($list.Json.data.items | Where-Object id -eq $pr.Metal).Count -eq 1) 'the viewer lists the posted return'
    $bill = Get-PrReturnable $pr.M.Id $pr.Viewer
    Assert-True (@($bill.returns | Where-Object { $_.id -eq $pr.Metal -and $_.number -eq "DN/$prFy/0001" }).Count -eq 1) 'the bill view lists its returns'
    $export = Invoke-PrAs $pr.Admin GET 'returns/export'
    Assert-Equal 200 $export.Code "export ($($export.Body))"
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.return.exported' and organization_id = '$($pr.Company)';" 'nexora_audit') -ge 1 } 30 'export audited'

    $secret = Get-NexoraCredential 'PurchasingServiceClientSecret'
    Assert-True ([bool]$secret) 'PurchasingServiceClientSecret provisioned by configure-secrets.ps1'
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-purchasing'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of nexora-purchasing ($($t.Json.message))"
    $open = Format-InvNumber (Get-InvScalar "select open_gross_weight from inventory.stock_lots where id = '$($pr.M.Lots[1])';")
    $probe = Invoke-InvProbe 'stock-return' $t.Json.data.accessToken @($pr.Company, $pr.Tag, $pr.M.Lots[1])
    Assert-Equal "OK:$($pr.Tag):ReturnedToSupplier:$($pr.M.Lots[2])" $probe['pieces'] 'GetPieces: status and source lot of the returned piece'
    Assert-Equal "OK:$($pr.M.Lots[1]):$open" $probe['lots'] 'GetLots by lot id: only that lot with its open weight'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'PR-10' 'Outage: Inventory stopped -> saving a stock return answers 503 with nothing saved and the bill view says the stock is unknown; a return posted before the stop is issued and accounted after the restart' {
        $posted = Invoke-PrPost $pr.Clerk (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 1)))
        Assert-Equal 200 $posted.Post.Code "posting asked ($($posted.Post.Body))"
        $before = Get-PrScalar "select count(*) from purchasing.purchase_returns where organization_id = '$($pr.Company)';"
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 503 (Invoke-PrAs $pr.Clerk POST 'returns' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 1)))).Code 'save unavailable'
            Assert-Equal 503 (Invoke-PrAs $pr.Clerk POST 'returns/preview' (New-PrReturn $pr.M.Id @((New-PrLine $pr.M.Lines[1] 1)))).Code 'preview unavailable'
            Assert-Equal $before (Get-PrScalar "select count(*) from purchasing.purchase_returns where organization_id = '$($pr.Company)';") 'nothing saved'
            $able = Invoke-PrAs $pr.Clerk GET "bills/$($pr.M.Id)/returnable"
            Assert-Equal '200|False' "$($able.Code)|$($able.Json.data.stockAvailable)" "the bill view without Inventory ($($able.Body))"
            $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            Wait-PrStatus $posted.Draft.id 'Posted|Issued|Posted' 120
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
    }
}
