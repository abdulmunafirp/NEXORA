<#
.SYNOPSIS
    Supplier payment runtime tests (Phase 4, Sprint 21 C6a). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    SP-00..SP-11 (SupplierPayments.md s1.8, Phase4_C6_Task_Plan.md s5): schema and set-up; drafts with validation codes and
    field names; the supplier's open items and the bank / cash accounts through Purchasing (branch scope, inactive accounts
    hidden, balance); the early payment discount (proposal, override permission, audit); posting that settles bills by
    document ref in the Accounting Engine (SUPPLIER_PAYMENT_MADE, Voucher allocations, advance, gapless PP numbers);
    advance-only payments and an opening item by its ref; over-allocation refused at posting (409) and found by the Engine
    when the posting is delayed (posting exception, reprocess); the cash limit per supplier and day; Workflow approval;
    permissions, branch scope and the Engine's payables gRPC; and with -IncludeOutageTests the Accounting Engine and
    Purchasing outages.

    One company with branches B1 (Kerala 32, the company's registration) and B3 (branch scope tests) runs the whole story,
    so the tests run in order. Bills come from the Purchasing bill API (service lines, GST 5 %). GSTINs are generated per
    run with a valid check character and never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$spTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$sp = @{}
$spApi = "$GatewayUrl/api/v1/purchasing"
$spDb = 'nexora_purchasing'
$spEngineDb = 'nexora_acct_engine'
$spToday = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$spFyStart = if ((Get-Date).ToUniversalTime().Month -ge 4) { (Get-Date).ToUniversalTime().Year } else { (Get-Date).ToUniversalTime().Year - 1 }
$spFy = '{0:00}-{1:00}' -f ($spFyStart % 100), (($spFyStart + 1) % 100)
$spPaymentKeys = 'purchasing.payment.approve,purchasing.payment.create,purchasing.payment.discount,purchasing.payment.export,purchasing.payment.post,purchasing.payment.view'

function Get-SpScalar([string] $Sql) { Get-SqlScalar $Sql $spDb }

function Get-SpEngineScalar([string] $Sql) { Get-SqlScalar $Sql $spEngineDb }

function Invoke-SpAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$spApi/$Path" $Body }

function Get-SpAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($sp.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-SpGstin([string] $State, [int] $N) {
    $letters = ($spTag.ToUpper() -replace '[^A-Z]', '') + 'PQRSTUVW'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (4000 + $N * 19))P"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function Format-SpMoney($Value) { ([decimal]$Value).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

# A posted B1 service bill (JOBWORK, GST 5 %) of the admin; returns @{ Id; Number; Total; OpenItem }.
function New-SpBill([string] $Party, [decimal] $Amount, [string] $Date = $spToday) {
    $line = [ordered]@{ categoryId = $sp.JOBWORK; description = 'RT service'; purityId = $null; purityPercent = $null; grossWeight = $null; stoneWeight = $null; amount = $Amount; useBoardRate = $false; taxCodeId = $null }
    $bill = [ordered]@{ unitId = $sp.B1; partyId = $Party; supplierBillNo = "SB-$([guid]::NewGuid().ToString('N').Substring(0, 8))"; billDate = $Date; dueDate = $null; locationId = $null
        roundOff = 0; taxCodeId = $null; note = $null; lines = @($line) }
    $created = Invoke-InvAs $sp.Admin POST "$spApi/bills" $bill
    Assert-Equal 201 $created.Code "bill draft ($($created.Body))"
    $post = Invoke-InvAs $sp.Admin POST "$spApi/bills/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "bill posted ($($post.Body))"
    $id = $created.Json.data.id
    Wait-Until { (Get-SpScalar "select status||'|'||accounting_status from purchasing.purchase_bills where id = '$id';") -eq 'Posted|Posted' } 90 "bill $id posted with its journal"
    $b = (Invoke-InvAs $sp.Admin GET "$spApi/bills/$id").Json.data
    $item = Get-SpEngineScalar "select id from engine.open_items where organization_id = '$($sp.Company)' and party_id = '$Party' and document_ref = '$($b.number)' and side = 'Cr';"
    @{ Id = $id; Number = $b.number; Total = [decimal]$b.totalAmount; OpenItem = $item }
}

function New-SpAllocation([string] $Ref, $Amount = $null, $Discount = $null) { [ordered]@{ documentRef = $Ref; amount = $Amount; discount = $Discount } }

function New-SpPayment([string] $Party, [object[]] $Allocations = @(), [hashtable] $Extra = @{}) {
    $p = [ordered]@{ unitId = $sp.B1; partyId = $Party; paymentDate = $spToday; mode = 'BankTransfer'; bankAccountId = $sp.Bank; instrumentNo = $null; instrumentDate = $null
        paidAmount = $null; note = $null; allocations = @($Allocations) }
    foreach ($k in $Extra.Keys) { $p[$k] = $Extra[$k] }
    $p
}

# Saves the draft and asks to post it; returns @{ Draft; Post }.
function Invoke-SpPost($User, $Payment) {
    $created = Invoke-SpAs $User POST 'payments' $Payment
    Assert-Equal 201 $created.Code "payment draft ($($created.Body))"
    $post = Invoke-SpAs $User POST "payments/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    @{ Draft = $created.Json.data; Post = $post }
}

function Get-SpStatus([string] $Id) { Get-SpScalar "select status||'|'||accounting_status from purchasing.supplier_payments where id = '$Id';" }

function Wait-SpStatus([string] $Id, [string] $Pattern, [int] $Seconds = 90) { Wait-Until { (Get-SpStatus $Id) -like $Pattern } $Seconds "payment $Id $Pattern" }

function Get-SpPayment([string] $Id, $User = $sp.Admin) { (Invoke-SpAs $User GET "payments/$Id").Json.data }

# Open amount and status of the supplier's payable item with this ref.
function Get-SpOpen([string] $Party, [string] $Ref) {
    Get-SpEngineScalar "select sum(open_amount)::numeric(19,2)||'|'||max(status) from engine.open_items where organization_id = '$($sp.Company)' and party_id = '$Party' and document_ref = '$Ref' and side = 'Cr';"
}

# An Engine allocation of the supplier's advance against an open item (reduces its outstanding outside Purchasing).
function New-SpManualAllocation([string] $Party, [string] $Debit, [string] $Credit, [decimal] $Amount) {
    $a = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/allocations" @{ partyId = $Party; items = @(@{ debitOpenItemId = $Debit; creditOpenItemId = $Credit; amount = $Amount }) }
    Assert-Equal 201 $a.Code "manual allocation ($($a.Body))"
    $a.Json.data[0].id
}

function Undo-SpManualAllocation([string] $Id) {
    $r = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/allocations/$Id/reverse" @{ reason = 'RT supplier payment test' }
    Assert-Equal 200 $r.Code "allocation reversed ($($r.Body))"
}

function Get-SpException([string] $PaymentId) {
    $event = Get-SpScalar "select event_id from purchasing.purchase_accounting_events where payment_id = '$PaymentId' limit 1;"
    Get-SpEngineScalar "select id from engine.posting_exceptions where source_event_id = '$event' order by created_at desc limit 1;"
}

function Get-SpApproval([string] $PaymentId) {
    Wait-Until { [bool](Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$PaymentId';" 'nexora_workflow') } 60 'approval instance'
    $id = Get-SqlScalar "select id from workflow.approval_instances where transaction_id = '$PaymentId';" 'nexora_workflow'
    @{ Id = $id; Version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$id';" 'nexora_workflow') }
}

function New-SpRule([string] $EventCode, [string] $Component, [string] $Side, [string] $Role, $Account = $null) {
    $body = @{ eventCode = $EventCode; component = $Component; side = $Side }
    if ($Role) { $body.accountSource = 'Role'; $body.accountRole = $Role } else { $body.accountSource = 'Fixed'; $body.ledgerAccountId = $Account }
    $r = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
    Assert-Equal 201 $r.Code "mapping $EventCode $Component $Side ($($r.Body))"
    $r.Json.data
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$sp += New-InvCompany "RT-SP-$spTag" "RT payments $spTag" @('B1', 'B3')

Write-Host "`n[SP] Supplier payments (Purchasing service)" -ForegroundColor Cyan

Invoke-TestCase 'SP-00' 'Schema and set-up: payment tables, checks, indexes, guard triggers, grants, the document_sequences rename; purchasing.payment.* keys, three settings and the menu; Engine ix_open_items_document_ref; company, GST, suppliers with early-discount terms, bank and cash accounts, bill and payment mappings, open periods, users' {
    Assert-Equal 200 (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code 'Purchasing readiness'
    Assert-Equal 'document_sequences,supplier_payment_allocations,supplier_payments' `
        ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'purchasing' and table_name in ('document_sequences','purchase_bill_sequences','supplier_payments','supplier_payment_allocations') order by table_name;" -Scalar -Database $spDb) -join ',') 'payment tables; purchase_bill_sequences renamed'
    Assert-Equal 'character varying|1' (Get-SpScalar "select max(data_type)||'|'||count(*) from information_schema.columns where table_schema = 'purchasing' and table_name = 'document_sequences' and column_name = 'document_type';") 'document_sequences keyed by document type'
    Assert-Equal '7' (Get-SpScalar "select count(*) from pg_indexes where schemaname = 'purchasing' and indexname in ('ux_supplier_payments_number','ix_supplier_payments_org_date','ix_supplier_payments_party_date','ix_supplier_payments_unit_id','ux_supplier_payment_allocations_no','ux_supplier_payment_allocations_ref','ix_purchase_accounting_events_payment_id');") 'indexes'
    Assert-Equal '2' (Get-SpScalar "select count(distinct tgname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'purchasing' and not t.tgisinternal and c.relname in ('supplier_payments','supplier_payment_allocations');") 'guard triggers'
    Assert-Equal '10' (Get-SpScalar "select count(*) from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'purchasing' and c.contype = 'c' and (c.conname like 'ck_supplier_payment%' or c.conname = 'ck_purchase_accounting_events_owner');") 'check constraints'
    Assert-Equal 'false|true|true' (Get-SpScalar "select has_table_privilege('nexora_purchasing_app','purchasing.supplier_payments','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.supplier_payment_allocations','DELETE')||'|'||has_table_privilege('nexora_purchasing_app','purchasing.supplier_payments','UPDATE');") 'runtime grants (DELETE only on draft allocations)'
    Assert-Equal '1' (Get-SpEngineScalar "select count(*) from pg_indexes where schemaname = 'engine' and indexname = 'ix_open_items_document_ref';") 'Engine index on the document ref'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'purchasing.payment.%' and owner_service = 'nexora-purchasing' and active;" 'nexora_useradmin') -eq $spPaymentKeys } 60 'six purchasing.payment.* permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-purchasing' and key in ('numbering.supplier-payment.format','purchasing.payment.cash-limit','purchasing.payment.max-cheque-days') and active;" 'nexora_config') -eq '3' } 60 'three settings registered'
    Assert-Equal 'Purchasing|Supplier payments|/purchasing/payments|purchasing.payment.view' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route||'|'||i.permission_key from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'purchasing.payments';" 'nexora_useradmin') 'menu Purchasing -> Supplier payments'
    Wait-Until { (Get-SpScalar "select count(*) from purchasing.organizations where id in ('$($sp.Company)','$($sp.B1)','$($sp.B3)');") -eq '3' } 60 'units known to Purchasing'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id = '$($sp.Company)';") -eq '1' } 60 'company known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($sp.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.organizations where id = '$($sp.Company)';" 'nexora_acct_config') -eq '1' } 60 'company known to Accounting Configuration'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.create', 'accounts.coa.edit', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view',
        'accounts.event.configure', 'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.journal.view', 'accounts.journal.submit', 'accounts.journal.post',
        'accounts.opening.view', 'accounts.opening.edit', 'accounts.opening.finalise', 'accounts.bank.view', 'accounts.bank.configure', 'accounts.allocation.manage', 'accounts.tax.view',
        'accounts.tax.configure', 'inventory.master.view', 'inventory.master.configure', 'config.setting.view', 'config.setting.configure', 'workflow.rule.view', 'workflow.rule.configure',
        'workflow.approval.view')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.party.deactivate'))
    $bills = @('purchasing.bill.view', 'purchasing.bill.create', 'purchasing.bill.post')
    $payments = @('purchasing.payment.view', 'purchasing.payment.create', 'purchasing.payment.post', 'purchasing.payment.discount', 'purchasing.payment.export')
    $sp.Admin = New-InvUser $spTag $sp.Company 'admin' ($setup + $parties + $bills + $payments)
    $sp.Approver = New-InvUser $spTag $sp.Company 'approver' @('purchasing.payment.view', 'purchasing.payment.approve', 'workflow.approval.view', 'workflow.approval.decide')
    $sp.Clerk = New-InvUser $spTag $sp.Company 'clerk' @('purchasing.payment.view', 'purchasing.payment.create', 'purchasing.payment.post')
    $sp.Viewer = New-InvUser $spTag $sp.Company 'viewer' @('purchasing.payment.view')
    $sp.Outsider = New-InvUser $spTag $sp.Company 'outsider' @('inventory.master.view')
    $sp.B3User = New-InvUser $spTag $sp.Company 'branch3' @('purchasing.payment.view', 'purchasing.payment.create')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($sp.B3User.Id)/data-scopes?organizationId=$($sp.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $sp.B3; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B3 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$spFyStart"; startDate = "$spFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $sp.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }

    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $gst5 = @((Invoke-InvAs $sp.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST5')[0].id
    $r = Invoke-InvAs $sp.Admin POST "$tax/registrations" @{ unitId = $sp.Company; gstin = (New-SpGstin '32' 1); registrationType = 'Regular'; legalName = "RT payments $spTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $r.Code "registration ($($r.Body))"
    Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$InvApi/apply-template").Code 'inventory template'
    $c = @((Invoke-InvAs $sp.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq 'JOBWORK')[0]
    $sp.JOBWORK = $c.id
    $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
        wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $gst5; sortOrder = $c.sortOrder }
    Wait-Until { (Invoke-InvAs $sp.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200 } 30 'tax code of JOBWORK'

    foreach ($a in @(@('Cash', '1111'), @('BankLedger', '1112'), @('Inventory', '1131'), @('Payable', '2111'), @('InputTax', '2131'), @('Capital', '3100'), @('OtherIncome', '4910'), @('Expense', '6300'))) {
        $sp[$a[0]] = Get-SpAccount $a[1]
        Assert-True ([bool]$sp[$a[0]]) "standard chart account $($a[1])"
    }
    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 1'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    # S1: in-state, 2 % early discount within 10 days; S2: out-of-state, no discount; S3: in-state (cash).
    $suppliers = @(@('S1', '32', 11, 2, 10), @('S2', '29', 12, $null, $null), @('S3', '32', 13, $null, $null))
    foreach ($s in $suppliers) {
        $terms = [ordered]@{ creditDays = 45; creditLimit = $null; defaultPaymentMode = 'BankTransfer'; earlyDiscountPercent = $s[3]; earlyDiscountDays = $s[4] }
        $r = New-RtParty $sp.Admin @{ code = "$($s[0])-$spTag"; name = "RT payee $($s[0]) $spTag"; partyType = 'Supplier'; supplierType = 'Trade'; registrationType = 'Registered'
            gstin = (New-SpGstin $s[1] $s[2]); stateCode = $null; terms = $terms; payableAccountId = $sp.Payable; addresses = $address }
        Assert-Equal 201 $r.Code "supplier $($s[0]) ($($r.Body))"
        $sp[$s[0]] = $r.Json.data.id
    }

    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $sp.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $sp.BankLedger; name = "RT bank $spTag"; bankName = 'RT Bank'; accountNumber = '009876543210'; routingCode = 'rtbk0009876' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $sp.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $sp.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $sp.Cash; name = "RT cash $spTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $sp.CashAccount = $cash.Json.data.id
    # A ledger account holds one bank / cash account: the old bank gets its own (1113, control Bank).
    $group = (Invoke-InvAs $sp.Admin GET "$GatewayUrl/api/v1/accounts/chart/accounts/$($sp.BankLedger)").Json.data.groupId
    $ledger = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/chart/accounts" ([ordered]@{ groupId = $group; code = '1113'; name = 'RT old bank'; description = $null; isContra = $false
        statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = 'Cash'; isPostingAllowed = $true; controlKind = 'Bank'; sortOrder = 99 })
    Assert-Equal 201 $ledger.Code "old bank ledger account ($($ledger.Body))"
    $old = Invoke-InvAs $sp.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $ledger.Json.data.id; name = "RT old bank $spTag"; bankName = 'RT Bank'; accountNumber = '001111222233'; routingCode = 'rtbk0001111' }
    Assert-Equal 201 $old.Code "old bank account ($($old.Body))"
    $sp.OldBank = $old.Json.data.id
    Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$banks/$($sp.OldBank)/deactivate" @{ rowVersion = $old.Json.data.rowVersion }).Code 'old bank account deactivated'

    New-SpRule 'PURCHASE_BILL_POSTED' 'ServiceCharges' 'Dr' $null $sp.Expense | Out-Null
    foreach ($component in 'CGST', 'SGST', 'IGST') { New-SpRule 'PURCHASE_BILL_POSTED' $component 'Dr' $null $sp.InputTax | Out-Null }
    New-SpRule 'PURCHASE_BILL_POSTED' 'Gross' 'Cr' 'PartyControl' | Out-Null
    New-SpRule 'SUPPLIER_PAYMENT_MADE' 'Paid' 'Dr' 'PartyControl' | Out-Null
    $sp.PaidCredit = New-SpRule 'SUPPLIER_PAYMENT_MADE' 'Paid' 'Cr' 'BankAccount'
    New-SpRule 'SUPPLIER_PAYMENT_MADE' 'EarlyDiscount' 'Dr' 'PartyControl' | Out-Null
    New-SpRule 'SUPPLIER_PAYMENT_MADE' 'EarlyDiscount' 'Cr' $null $sp.OtherIncome | Out-Null
    Assert-Equal 200 (Set-InvSetting $sp.Admin 'purchasing.bill.attachment-required' $false).Code 'bills without attachments'

    # S1: two bills of today (discount window) and one of 20 days ago (outside it).
    $sp.A = New-SpBill $sp.S1 10000
    $sp.B = New-SpBill $sp.S1 5000
    $sp.C = New-SpBill $sp.S1 2000 ((Get-Date $spToday).AddDays(-20).ToString('yyyy-MM-dd'))
    Assert-Equal '10500.00|5250.00|2100.00' "$(Format-SpMoney $sp.A.Total)|$(Format-SpMoney $sp.B.Total)|$(Format-SpMoney $sp.C.Total)" 'bill totals with CGST + SGST 5 %'
    Assert-True ([bool]$sp.A.OpenItem -and [bool]$sp.B.OpenItem -and [bool]$sp.C.OpenItem) 'payable open items with the bill numbers'
}

Invoke-TestCase 'SP-01' 'Draft: create / update / cancel; validation codes with field names (mode / account, cheque number and date, unknown allocation, allocation + discount above the outstanding, mode); nothing saved on errors; stale row version 409' {
    $created = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 1000)))
    Assert-Equal 201 $created.Code "draft ($($created.Body))"
    $d = $created.Json.data
    Assert-True ($d.draftRef -like 'DRAFT-*' -and $null -eq $d.number) 'draft reference, no number'
    Assert-Equal "Draft|1000.00|0.00|1|$($sp.B.Number)|5250.00" "$($d.status)|$(Format-SpMoney $d.paidAmount)|$(Format-SpMoney $d.advanceAmount)|$(@($d.allocations).Count)|$($d.allocations[0].documentRef)|$(Format-SpMoney $d.allocations[0].outstandingAmount)" 'draft with one allocation, paid = allocated'
    Assert-Equal "RT bank $spTag|Bank" "$($d.bankAccountName)|$($d.bankAccountKind)" 'bank account name and kind (no number stored)'

    $field = { param($r) @($r.Json.errors | ForEach-Object { "$($_.code)@$($_.field)" }) -join ';' }
    $bad = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 100)) @{ mode = 'Cash' })
    Assert-Equal '400|payment.mode_account_mismatch@bankAccountId' "$($bad.Code)|$(& $field $bad)" "cash mode with a bank account ($($bad.Body))"
    $bad = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 100)) @{ mode = 'Cheque' })
    Assert-Equal '400|payment.instrument_required@instrumentNo' "$($bad.Code)|$(& $field $bad)" "cheque without a number ($($bad.Body))"
    $bad = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 100)) @{ mode = 'Cheque'; instrumentNo = '000123' })
    Assert-Equal '400|payment.instrument_required@instrumentDate' "$($bad.Code)|$(& $field $bad)" "cheque without a date ($($bad.Body))"
    $late = (Get-Date $spToday).AddDays(100).ToString('yyyy-MM-dd')
    $bad = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 100)) @{ mode = 'Cheque'; instrumentNo = '000123'; instrumentDate = $late })
    Assert-Equal '400|payment.instrument_date_invalid@instrumentDate' "$($bad.Code)|$(& $field $bad)" "cheque dated beyond the maximum days ($($bad.Body))"
    $bad = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation "NOPE-$spTag" 100)))
    Assert-Equal '400|payment.allocation_unknown@allocations[0].documentRef' "$($bad.Code)|$(& $field $bad)" "unknown ref ($($bad.Body))"
    $bad = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 5250 0.01)))
    Assert-InvError $bad 400 'allocation.exceeds_open' 'allocation + discount above the outstanding'
    Assert-InvError (Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @() @{ mode = 'Barter'; paidAmount = 10 })) 400 'payment.mode_invalid' 'unknown mode'
    Assert-InvError (Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 2000)) @{ paidAmount = 1000 })) 400 'payment.amount_invalid' 'paid below the allocated money'
    Assert-Equal '1' (Get-SpScalar "select count(*) from purchasing.supplier_payments where organization_id = '$($sp.Company)';") 'nothing saved on errors'

    $update = New-SpPayment $sp.S1 @((New-SpAllocation $sp.B.Number 1500)) @{ note = 'RT updated' }
    $u = Invoke-SpAs $sp.Clerk PUT "payments/$($d.id)" @{ payment = $update; rowVersion = $d.rowVersion }
    Assert-Equal '200|RT updated|1500.00' "$($u.Code)|$($u.Json.data.note)|$(Format-SpMoney $u.Json.data.paidAmount)" "updated ($($u.Body))"
    Assert-InvError (Invoke-SpAs $sp.Clerk PUT "payments/$($d.id)" @{ payment = $update; rowVersion = $d.rowVersion }) 409 'concurrency_conflict' 'stale row version'
    $x = Invoke-SpAs $sp.Clerk POST "payments/$($d.id)/cancel" @{ rowVersion = $u.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($x.Code)|$($x.Json.data.status)" "cancelled ($($x.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($d.id)' and action in ('purchasing.payment.created','purchasing.payment.updated','purchasing.payment.cancelled');" 'nexora_audit') -eq '3' } 30 'created, updated and cancelled audited'
}

Invoke-TestCase 'SP-02' 'Open items and bank accounts through Purchasing: the supplier''s open payables of the user''s branches with the balance; none for the B3 user; active bank and cash accounts with masked numbers, the inactive one hidden; form options' {
    $o = Invoke-SpAs $sp.Clerk GET "form/open-items?partyId=$($sp.S1)&unitId=$($sp.B1)&date=$spToday"
    Assert-Equal 200 $o.Code "open items ($($o.Body))"
    $refs = @($o.Json.data.payables | ForEach-Object documentRef | Sort-Object) -join ','
    Assert-Equal ((@($sp.A.Number, $sp.B.Number, $sp.C.Number) | Sort-Object) -join ',') $refs 'the three bills of S1'
    Assert-Equal '17850.00|17850.00|0.00|2|10' "$(Format-SpMoney $o.Json.data.balance)|$(Format-SpMoney $o.Json.data.openCredit)|$(Format-SpMoney $o.Json.data.openDebit)|$([int]$o.Json.data.earlyDiscountPercent)|$($o.Json.data.earlyDiscountDays)" 'balance and discount terms'
    $a = @($o.Json.data.payables | Where-Object documentRef -eq $sp.A.Number)[0]
    $c = @($o.Json.data.payables | Where-Object documentRef -eq $sp.C.Number)[0]
    Assert-Equal "210.00|0.00|$($sp.A.Id)" "$(Format-SpMoney $a.proposedDiscount)|$(Format-SpMoney $c.proposedDiscount)|$($a.billId)" 'proposal within the discount days only; the bill linked'
    $b3 = Invoke-SpAs $sp.B3User GET "form/open-items?partyId=$($sp.S1)&unitId=$($sp.B3)"
    Assert-Equal '200|0' "$($b3.Code)|$(@($b3.Json.data.payables).Count)" "the B3 user sees no B1 items ($($b3.Body))"

    $banks = Invoke-SpAs $sp.Clerk GET "form/bank-accounts?unitId=$($sp.B1)"
    Assert-Equal 200 $banks.Code "bank accounts ($($banks.Body))"
    $names = @($banks.Json.data | ForEach-Object name)
    Assert-True ($names -contains "RT bank $spTag" -and $names -contains "RT cash $spTag" -and -not ($names -contains "RT old bank $spTag")) "active bank and cash accounts, inactive hidden ($($names -join ', '))"
    $masked = @($banks.Json.data | Where-Object name -eq "RT bank $spTag")[0].maskedNumber
    Assert-True ($masked -like '*3210' -and $masked -notlike '*009876*') "account number masked to the last four ($masked)"
    $opts = Invoke-SpAs $sp.Viewer GET 'form/payment-options'
    Assert-Equal '200|BankTransfer,Cash,Cheque,Upi|10000|90|False' "$($opts.Code)|$((@($opts.Json.data.modes) | Sort-Object) -join ',')|$([int]$opts.Json.data.cashLimit)|$($opts.Json.data.maxChequeDays)|$($opts.Json.data.canChangeDiscount)" "options with the setting defaults ($($opts.Body))"
    Assert-Equal 'True' "$((Invoke-SpAs $sp.Admin GET 'form/payment-options').Json.data.canChangeDiscount)" 'the admin may change the discount'
    Assert-Equal 200 (Invoke-SpAs $sp.Viewer GET "form/payment-suppliers?q=RT&unitId=$($sp.B1)").Code 'suppliers'
}

Invoke-TestCase 'SP-03' 'Early discount: proposed (2 % = 210.00) for a full settlement within the days, none for a part payment or an older bill; changing it 403 without purchasing.payment.discount, saved and audited with it' {
    $full = Invoke-SpAs $sp.Clerk POST 'payments/preview' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.A.Number)))
    Assert-Equal 200 $full.Code "preview ($($full.Body))"
    $l = $full.Json.data.lines[0]
    Assert-Equal '210.00|210.00|10290.00|10290.00|10500.00' "$(Format-SpMoney $l.proposedDiscount)|$(Format-SpMoney $l.discountAmount)|$(Format-SpMoney $l.amount)|$(Format-SpMoney $full.Json.data.paidAmount)|$(Format-SpMoney $full.Json.data.allocatedAmount)" 'full settlement: 210 discount, 10 290 paid'
    $part = (Invoke-SpAs $sp.Clerk POST 'payments/preview' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.A.Number 5000)))).Json.data.lines[0]
    Assert-Equal '210.00|0.00|5000.00' "$(Format-SpMoney $part.proposedDiscount)|$(Format-SpMoney $part.discountAmount)|$(Format-SpMoney $part.amount)" 'part payment: no discount'
    $older = (Invoke-SpAs $sp.Clerk POST 'payments/preview' (New-SpPayment $sp.S1 @((New-SpAllocation $sp.C.Number)))).Json.data.lines[0]
    Assert-Equal '0.00|0.00|2100.00' "$(Format-SpMoney $older.proposedDiscount)|$(Format-SpMoney $older.discountAmount)|$(Format-SpMoney $older.amount)" 'bill older than the discount days: none'

    $changed = New-SpPayment $sp.S1 @((New-SpAllocation $sp.A.Number 10400 100))
    Assert-Equal 403 (Invoke-SpAs $sp.Clerk POST 'payments' $changed).Code 'changed discount without purchasing.payment.discount'
    $saved = Invoke-SpAs $sp.Admin POST 'payments' $changed
    Assert-Equal '201|100.00|True' "$($saved.Code)|$(Format-SpMoney $saved.Json.data.discountAmount)|$($saved.Json.data.allocations[0].discountOverridden)" "changed discount saved ($($saved.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($saved.Json.data.id)' and action = 'purchasing.payment.discount-overridden';" 'nexora_audit') -eq '1' } 30 'discount change audited'
    Assert-Equal 200 (Invoke-SpAs $sp.Admin POST "payments/$($saved.Json.data.id)/cancel" @{ rowVersion = $saved.Json.data.rowVersion }).Code 'cancelled'
}

Invoke-TestCase 'SP-04' 'Posting settles two bills (A in full with the early discount, B partly) and leaves an advance: PP/yy-yy/0001; one Auto journal Dr payable / Cr bank / Cr discount received; Voucher allocations with the Auto journal; A Settled, B PartlyAllocated, the advance open; audited' {
    $r = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S1 @((New-SpAllocation $sp.A.Number), (New-SpAllocation $sp.B.Number 2000)) @{ paidAmount = 15000 })
    Assert-Equal 200 $r.Post.Code "posting asked ($($r.Post.Body))"
    Assert-Equal '15000.00|210.00|12500.00|2710.00' "$(Format-SpMoney $r.Draft.paidAmount)|$(Format-SpMoney $r.Draft.discountAmount)|$(Format-SpMoney $r.Draft.allocatedAmount)|$(Format-SpMoney $r.Draft.advanceAmount)" 'totals: 12 290 money + 210 discount allocated, 2 710 advance'
    Wait-SpStatus $r.Draft.id 'Posted|Posted'
    $p = Get-SpPayment $r.Draft.id
    $sp.First = $p
    Assert-Equal "PP/$spFy/0001" $p.number 'first number of the year'
    Assert-True ([bool]$p.journalNumber -and [bool]$p.postedBy) 'journal number and poster on the payment'
    $journal = $p.journalId
    Assert-Equal "1|Auto|Purchasing|SupplierPayment|$($r.Draft.id)" (Get-SpEngineScalar "select count(*)||'|'||max(journal_type)||'|'||max(source_module)||'|'||max(source_document_type)||'|'||max(source_document_id::text) from engine.journals where id = '$journal';") 'one Auto journal of the payment'
    Assert-Equal '4|15210.00|15210.00|15000.00|210.00|15210.00' (Get-SpEngineScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($sp.BankLedger)'), 0)::numeric(19,2)||'|'||coalesce(sum(credit) filter (where ledger_account_id = '$($sp.OtherIncome)'), 0)::numeric(19,2)||'|'||coalesce(sum(debit) filter (where ledger_account_id = '$($sp.Payable)'), 0)::numeric(19,2) from engine.journal_lines where journal_id = '$journal';") 'Dr payable 15 210, Cr bank 15 000, Cr discount received 210'
    Assert-Equal '2|12500.00|Voucher' (Get-SpEngineScalar "select count(*)||'|'||sum(amount)::numeric(19,2)||'|'||max(source) from engine.allocations where journal_id = '$journal' and reversed_at is null;") 'Voucher allocations with the Auto journal'
    Assert-Equal '0.00|Settled' (Get-SpOpen $sp.S1 $sp.A.Number) 'bill A settled'
    Assert-Equal '3250.00|PartlyAllocated' (Get-SpOpen $sp.S1 $sp.B.Number) 'bill B partly allocated'
    Assert-Equal '2710.00' (Get-SpEngineScalar "select sum(open_amount)::numeric(19,2) from engine.open_items where journal_id = '$journal' and side = 'Dr';") 'the advance stays open'
    $balance = (Invoke-SpAs $sp.Clerk GET "form/open-items?partyId=$($sp.S1)&unitId=$($sp.B1)").Json.data
    Assert-Equal '2640.00|5350.00|2710.00' "$(Format-SpMoney $balance.balance)|$(Format-SpMoney $balance.openCredit)|$(Format-SpMoney $balance.openDebit)" 'supplier balance after the payment (payables less the advance)'
    Assert-Equal '2710.00' (Format-SpMoney ((@($balance.availableCredit) | Measure-Object openAmount -Sum).Sum)) 'the advance offered as available credit'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($r.Draft.id)' and action = 'purchasing.payment.posted';" 'nexora_audit') -eq '1' } 30 'posting audited'
}

Invoke-TestCase 'SP-05' 'A payment with no allocation is an advance only (PP/yy-yy/0002, Dr payable / Cr bank, a debit open item); a supplier opening item is paid by its ref' {
    $r = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S2 @() @{ paidAmount = 1000 })
    Assert-Equal 200 $r.Post.Code "posting asked ($($r.Post.Body))"
    Wait-SpStatus $r.Draft.id 'Posted|Posted'
    $p = Get-SpPayment $r.Draft.id
    Assert-Equal "PP/$spFy/0002|1000.00|0" "$($p.number)|$(Format-SpMoney $p.advanceAmount)|$(@($p.allocations).Count)" 'advance-only payment, next number'
    Assert-Equal '2|1000.00|1000.00' (Get-SpEngineScalar "select count(*)||'|'||sum(debit)::numeric(19,2)||'|'||sum(credit)::numeric(19,2) from engine.journal_lines where journal_id = '$($p.journalId)';") 'two journal lines'
    $sp.Advance = Get-SpEngineScalar "select id from engine.open_items where journal_id = '$($p.journalId)' and side = 'Dr';"
    Assert-Equal '1000.00|Open' (Get-SpEngineScalar "select open_amount::numeric(19,2)||'|'||status from engine.open_items where id = '$($sp.Advance)';") 'advance open item'

    # Opening balance: S2 owes 3 000 from before the year (ref OB-S2-<tag>).
    $acc = "$GatewayUrl/api/v1/accounts"
    $a = (Invoke-InvAs $sp.Admin GET "$acc/chart/accounts/$($sp.Capital)").Json.data
    $flag = [ordered]@{ groupId = $a.groupId; code = $a.code; name = $a.name; description = $a.description; isContra = $a.isContra; statementClassificationCode = $a.statementClassificationCode
        cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $a.isPostingAllowed; controlKind = $a.controlKind; sortOrder = $a.sortOrder; isOpeningDifference = $true }
    Assert-Equal 200 (Invoke-InvAs $sp.Admin PUT "$acc/chart/accounts/$($sp.Capital)" @{ account = $flag; rowVersion = $a.rowVersion }).Code 'opening-difference flag'
    $ref = "OB-S2-$spTag"
    $lines = @(
        [ordered]@{ ledgerAccountId = $sp.Inventory; debit = 3000; credit = 0; description = 'RT opening stock' },
        [ordered]@{ ledgerAccountId = $sp.Payable; debit = 0; credit = 3000; description = 'RT opening payable'; partyId = $sp.S2; documentRef = $ref; documentDate = "$($spFyStart)-03-15" })
    $saved = Invoke-InvAs $sp.Admin PUT "$acc/opening-balances" @{ narration = "RT opening $spTag"; lines = $lines }
    Assert-Equal 200 $saved.Code "opening saved ($($saved.Body))"
    $journal = (Invoke-InvAs $sp.Admin GET "$acc/opening-balances").Json.data.journal
    Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$acc/opening-balances/finalise" @{ rowVersion = $journal.rowVersion }).Code 'opening finalised'
    Wait-Until { (Invoke-InvAs $sp.Admin GET "$acc/journals/$($journal.id)").Json.data.status -eq 'Approved' } 30 'opening approved'
    Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$acc/journals/$($journal.id)/post").Code 'opening posted'
    Assert-Equal '3000.00|Open' (Get-SpOpen $sp.S2 $ref) 'opening payable item'

    $ob = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S2 @((New-SpAllocation $ref)))
    Assert-Equal 200 $ob.Post.Code "posting asked ($($ob.Post.Body))"
    Assert-Equal '|3000.00' "$($ob.Draft.allocations[0].billId)|$(Format-SpMoney $ob.Draft.allocations[0].amount)" 'opening item: no bill, 3 000'
    Wait-SpStatus $ob.Draft.id 'Posted|Posted'
    Assert-Equal '0.00|Settled' (Get-SpOpen $sp.S2 $ref) 'opening item settled by its ref'
}

Invoke-TestCase 'SP-06' 'Over-allocation: the outstanding reduced in the Engine after the draft -> posting refused 409 allocation.exceeds_open with nothing numbered; reduced while the posting waits in the Engine (event delayed by a missing mapping) -> posting exception allocation.exceeds_open, payment Failed; reprocess after the cause is fixed posts it' {
    $d = New-SpBill $sp.S2 3000
    Assert-Equal '3150.00' (Format-SpMoney $d.Total) 'out-of-state bill with IGST 5 %'
    $draft = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S2 @((New-SpAllocation $d.Number)))
    Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
    $id = $draft.Json.data.id

    $manual = New-SpManualAllocation $sp.S2 $sp.Advance $d.OpenItem 500
    Assert-Equal '2650.00|PartlyAllocated' (Get-SpOpen $sp.S2 $d.Number) 'outstanding reduced in the Engine'
    Assert-InvError (Invoke-SpAs $sp.Clerk POST "payments/$id/post" @{ rowVersion = $draft.Json.data.rowVersion }) 409 'allocation.exceeds_open' 'posting refused'
    Assert-Equal 'Draft||' (Get-SpScalar "select status||'|'||coalesce(number,'')||'|'||coalesce(journal_number,'') from purchasing.supplier_payments where id = '$id';") 'nothing numbered'
    Undo-SpManualAllocation $manual

    # The Engine cannot post while the Paid credit mapping is inactive: the event waits as a posting exception.
    $off = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings/$($sp.PaidCredit.id)/deactivate" @{ rowVersion = $sp.PaidCredit.rowVersion }
    Assert-Equal 200 $off.Code "Paid credit mapping deactivated ($($off.Body))"
    try {
        $p = Get-SpPayment $id
        Assert-Equal 200 (Invoke-SpAs $sp.Clerk POST "payments/$id/post" @{ rowVersion = $p.rowVersion }).Code 'posting asked'
        Wait-SpStatus $id 'Posted|Failed'
        $exception = Get-SpException $id
        Assert-Equal 'Open|mapping.missing' (Get-SpEngineScalar "select status||'|'||reason_code from engine.posting_exceptions where id = '$exception';") 'waiting as a posting exception'
        $manual = New-SpManualAllocation $sp.S2 $sp.Advance $d.OpenItem 500
    }
    finally {
        $on = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings/$($sp.PaidCredit.id)/reactivate" @{ rowVersion = $off.Json.data.rowVersion }
        Assert-Equal 200 $on.Code "Paid credit mapping reactivated ($($on.Body))"
        $sp.PaidCredit = $on.Json.data
    }
    Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$exception/reprocess" | Out-Null
    Assert-Equal 'Open|allocation.exceeds_open|0' (Get-SpEngineScalar "select status||'|'||reason_code||'|'||(select count(*) from engine.journals where source_document_id = '$id') from engine.posting_exceptions where id = '$exception';") 'reprocess finds the outstanding reduced: allocation.exceeds_open, nothing posted'
    Assert-Equal 'Posted|Failed' (Get-SpStatus $id) 'payment Failed'
    Assert-True ([bool](Get-SpPayment $id).accountingMessage) 'the reason shown on the payment'

    Undo-SpManualAllocation $manual
    $again = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$exception/reprocess"
    Assert-Equal '200|True|Reprocessed' "$($again.Code)|$($again.Json.data.posted)|$($again.Json.data.status)" "reprocess after the cause is fixed ($($again.Body))"
    Wait-SpStatus $id 'Posted|Posted'
    Assert-Equal '0.00|Settled' (Get-SpOpen $sp.S2 $d.Number) 'bill settled'
}

Invoke-TestCase 'SP-07' 'Cash limit per supplier and day (setting 5 000): over it 422 payment.cash_limit_exceeded, audited, nothing saved; under it posts; a second cash payment over the day''s total 422; limit 0 = none' {
    Assert-Equal 200 (Set-InvSetting $sp.Admin 'purchasing.payment.cash-limit' 5000).Code 'cash limit 5 000'
    try {
        $cash = @{ mode = 'Cash'; bankAccountId = $sp.CashAccount }
        Assert-InvError (Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S3 @() ($cash + @{ paidAmount = 6000 }))) 422 'payment.cash_limit_exceeded' 'cash above the limit'
        Assert-Equal '0' (Get-SpScalar "select count(*) from purchasing.supplier_payments where party_id = '$($sp.S3)';") 'nothing saved'
        Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($sp.Company)' and action = 'purchasing.payment.cash-limit-refused';" 'nexora_audit') -ge 1 } 30 'refusal audited'

        $ok = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S3 @() ($cash + @{ paidAmount = 4000 }))
        Assert-Equal 200 $ok.Post.Code "cash under the limit ($($ok.Post.Body))"
        Wait-SpStatus $ok.Draft.id 'Posted|Posted'
        Assert-Equal "1|4000.00|$($sp.Cash)" (Get-SpEngineScalar "select count(*)||'|'||sum(credit)::numeric(19,2)||'|'||max(ledger_account_id::text) from engine.journal_lines where journal_id = '$((Get-SpPayment $ok.Draft.id).journalId)' and credit > 0;") 'Cr cash account'
        Assert-InvError (Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S3 @() ($cash + @{ paidAmount = 2000 }))) 422 'payment.cash_limit_exceeded' 'the day''s cash total above the limit'

        Assert-Equal 200 (Set-InvSetting $sp.Admin 'purchasing.payment.cash-limit' 0).Code 'cash limit 0 (none)'
        $none = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S3 @() ($cash + @{ paidAmount = 2000 }))
        Assert-Equal 201 $none.Code "no limit ($($none.Body))"
        Assert-Equal 200 (Invoke-SpAs $sp.Clerk POST "payments/$($none.Json.data.id)/post" @{ rowVersion = $none.Json.data.rowVersion }).Code 'posting asked'
        Wait-SpStatus $none.Json.data.id 'Posted|Posted'
    }
    finally { Set-InvSetting $sp.Admin 'purchasing.payment.cash-limit' $null | Out-Null }
}

Invoke-TestCase 'SP-08' 'Approval: an amount rule -> Submitted; the approver posts it; a rejection -> Rejected with nothing posted; the outstanding reduced before the answer -> Rejected with allocation.exceeds_open' {
    $rule = Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = 'purchasing.payment'; name = "RT payments $spTag"; organizationUnitId = $null; amountFrom = 1000000; amountTo = $null
        requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $sp.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule ($($rule.Body))"
    try {
        $big = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S2 @() @{ paidAmount = 1000000 })
        Assert-Equal '200|Submitted' "$($big.Post.Code)|$($big.Post.Json.data.status)" "submitted ($($big.Post.Body))"
        $approval = Get-SpApproval $big.Draft.id
        Assert-Equal 200 (Invoke-InvAs $sp.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$($approval.Id)/approve" @{ comment = 'RT approve'; rowVersion = $approval.Version }).Code 'approved'
        Wait-SpStatus $big.Draft.id 'Posted|Posted'
        Assert-True ([bool](Get-SpPayment $big.Draft.id).approvedBy) 'approver recorded'

        $rejected = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S2 @() @{ paidAmount = 1000000 })
        Assert-Equal 'Submitted' $rejected.Post.Json.data.status 'second submitted'
        $approval = Get-SpApproval $rejected.Draft.id
        Assert-Equal 200 (Invoke-InvAs $sp.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$($approval.Id)/reject" @{ comment = 'RT not ours'; rowVersion = $approval.Version }).Code 'rejected'
        Wait-SpStatus $rejected.Draft.id 'Rejected|*'
        Assert-Equal '|' (Get-SpScalar "select coalesce(number,'')||'|'||coalesce(journal_number,'') from purchasing.supplier_payments where id = '$($rejected.Draft.id)';") 'nothing numbered or posted'

        $e = New-SpBill $sp.S2 1000000
        $late = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S2 @((New-SpAllocation $e.Number)))
        Assert-Equal 'Submitted' $late.Post.Json.data.status "bill payment submitted ($($late.Post.Body))"
        $manual = New-SpManualAllocation $sp.S2 $sp.Advance $e.OpenItem 500
        try {
            $approval = Get-SpApproval $late.Draft.id
            Assert-Equal 200 (Invoke-InvAs $sp.Approver POST "$GatewayUrl/api/v1/workflow/approvals/$($approval.Id)/approve" @{ comment = 'RT approve'; rowVersion = $approval.Version }).Code 'approved'
            Wait-SpStatus $late.Draft.id 'Rejected|*'
            Assert-True ((Get-SpScalar "select rejection_reason from purchasing.supplier_payments where id = '$($late.Draft.id)';") -like 'allocation.exceeds_open*') 'rejected with allocation.exceeds_open'
            Assert-Equal '' (Get-SpScalar "select coalesce(number,'') from purchasing.supplier_payments where id = '$($late.Draft.id)';") 'nothing numbered'
        }
        finally { Undo-SpManualAllocation $manual }
    }
    finally {
        # Later cases post without approval again.
        Assert-Equal 200 (Invoke-InvAs $sp.Admin POST "$GatewayUrl/api/v1/workflow/rules/$($rule.Json.data.id)/deactivate" @{ rowVersion = $rule.Json.data.rowVersion }).Code 'rule deactivated'
    }

    $numbers = @(Invoke-Sql "select number from purchasing.supplier_payments where organization_id = '$($sp.Company)' and number is not null order by number;" -Scalar -Database $spDb | Where-Object { $_ })
    $expected = @(1..$numbers.Count | ForEach-Object { "PP/$spFy/{0:0000}" -f $_ })
    Assert-Equal ($expected -join ',') ($numbers -join ',') 'gapless numbers (refusals, rejections and drafts took none)'
}

Invoke-TestCase 'SP-09' 'Permissions and scope: viewer cannot create or post (403); outsider cannot read (403); the B3 user gets 404 for a B1 payment and lists none; export with purchasing.payment.export (audited); OpenItems / BankAccountLookup refuse a user token and a service token without accounts.payables.lookup, answer the Purchasing service token' {
    Assert-Equal 403 (Invoke-SpAs $sp.Viewer POST 'payments' (New-SpPayment $sp.S2 @() @{ paidAmount = 10 })).Code 'viewer create'
    Assert-Equal 403 (Invoke-SpAs $sp.Viewer POST "payments/$($sp.First.id)/post" @{ rowVersion = 1 }).Code 'viewer post'
    Assert-Equal 403 (Invoke-SpAs $sp.Outsider GET 'payments').Code 'outsider list'
    Assert-Equal 403 (Invoke-SpAs $sp.Outsider GET "form/open-items?partyId=$($sp.S1)&unitId=$($sp.B1)").Code 'outsider open items'
    Assert-Equal 403 (Invoke-SpAs $sp.Viewer GET 'payments/export').Code 'viewer export'
    Assert-Equal 404 (Invoke-SpAs $sp.B3User GET "payments/$($sp.First.id)").Code 'B3 user, B1 payment'
    Assert-Equal 0 @((Invoke-SpAs $sp.B3User GET 'payments').Json.data.items).Count 'B3 user lists nothing of B1'
    $list = Invoke-SpAs $sp.Viewer GET "payments?partyId=$($sp.S1)"
    Assert-Equal 200 $list.Code "viewer list ($($list.Body))"
    Assert-True (@($list.Json.data.items | Where-Object id -eq $sp.First.id).Count -eq 1) 'the viewer lists the posted payment'
    $export = Invoke-SpAs $sp.Admin GET 'payments/export'
    Assert-Equal 200 $export.Code "export ($($export.Body))"
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'purchasing.payment.exported' and organization_id = '$($sp.Company)';" 'nexora_audit') -ge 1 } 30 'export audited'

    $user = Invoke-InvProbe 'payables' $sp.Admin.Token @($sp.Company, $sp.S1)
    Assert-True ($user['open-items'] -notlike 'OK:*' -and $user['bank-accounts'] -notlike 'OK:*') "a user token is refused ($($user['open-items']) / $($user['bank-accounts']))"
    $other = Invoke-InvProbe 'payables' (Get-InvServiceToken) @($sp.Company, $sp.S1)
    Assert-True ($other['open-items'] -notlike 'OK:*' -and $other['bank-accounts'] -notlike 'OK:*') "the Inventory service token is refused ($($other['open-items']) / $($other['bank-accounts']))"
    $secret = Get-NexoraCredential 'PurchasingServiceClientSecret'
    Assert-True ([bool]$secret) 'PurchasingServiceClientSecret provisioned by configure-secrets.ps1'
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-purchasing'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of nexora-purchasing ($($t.Json.message))"
    $own = Invoke-InvProbe 'payables' $t.Json.data.accessToken @($sp.Company, $sp.S1)
    Assert-Equal 'OK:True:2:5350' "$($own['open-items'] -replace '\.0+$', '')" 'S1 open payables through OpenItems (bills B and C)'
    Assert-Equal 'OK:2' $own['bank-accounts'] 'active bank and cash accounts through BankAccountLookup'
}

if ($IncludeOutageTests) {
    $spEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'

    Invoke-TestCase 'SP-10' 'Outage: Accounting Engine stopped -> the open items and the posting answer 503 with nothing numbered; a payment posted before the stop is Posted with its journal after the restart' {
        $posted = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S2 @() @{ paidAmount = 100 })
        Assert-Equal 200 $posted.Post.Code "posting asked ($($posted.Post.Body))"
        Wait-SpStatus $posted.Draft.id 'Posted|*'
        $draft = Invoke-SpAs $sp.Clerk POST 'payments' (New-SpPayment $sp.S2 @() @{ paidAmount = 50 })
        Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Assert-Equal 503 (Invoke-SpAs $sp.Clerk GET "form/open-items?partyId=$($sp.S1)&unitId=$($sp.B1)").Code 'open items 503'
            Assert-Equal 503 (Invoke-SpAs $sp.Clerk POST "payments/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'posting 503'
            Assert-Equal 'Draft|' (Get-SpScalar "select status||'|'||coalesce(number,'') from purchasing.supplier_payments where id = '$($draft.Json.data.id)';") 'nothing numbered'
            $script:engineService = Start-TestService 'engine' $spEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            Wait-SpStatus $posted.Draft.id 'Posted|Posted' 120
            $p = Get-SpPayment $draft.Json.data.id
            Assert-Equal 200 (Invoke-SpAs $sp.Clerk POST "payments/$($p.id)/post" @{ rowVersion = $p.rowVersion }).Code 'posting after the restart'
            Wait-SpStatus $p.id 'Posted|Posted' 120
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $spEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
    }

    Invoke-TestCase 'SP-11' 'Outage: Purchasing stopped -> the payment endpoints answer 502 / 503 through the gateway; the Engine''s answer waits in the queue and is applied after the restart' {
        $posted = Invoke-SpPost $sp.Clerk (New-SpPayment $sp.S2 @() @{ paidAmount = 75 })
        Assert-Equal 200 $posted.Post.Code "posting asked ($($posted.Post.Body))"
        Wait-SpStatus $posted.Draft.id 'Posted|*' 60
        $stopped = $false
        try {
            Stop-TestService $script:purchasingService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7231) -and -not (Test-NexoraPortInUse 7232) } 30 'Purchasing stopped'
            Assert-True ((Invoke-SpAs $sp.Viewer GET 'payments').Code -in 502, 503) 'gateway answers 502 / 503'
            Wait-Until { [bool](Get-SpEngineScalar "select id from engine.journals where source_document_id = '$($posted.Draft.id)';") } 90 'the Engine posts while Purchasing is down'
            $script:purchasingService = Start-TestService 'purchasing' $PurchasingProject 7231 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Purchasing readiness after restart'
            Wait-SpStatus $posted.Draft.id 'Posted|Posted' 120
        }
        finally {
            if ($stopped) {
                $script:purchasingService = Start-TestService 'purchasing' $PurchasingProject 7231 $testRetries
                Wait-Until { (Invoke-Api GET "$PurchasingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Purchasing readiness after restart'
            }
        }
    }
}
