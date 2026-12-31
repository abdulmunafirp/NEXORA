<#
.SYNOPSIS
    Customer receipts, refunds and the sales controls runtime tests (Phase 4, Sprint 25, C10a). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    CR-00..CR-10 (+ CR-11 with -IncludeOutageTests) (SalesReturnsAndReceipts.md s7.1, Phase4_C10_Task_Plan.md): schema and set-up; CR-1 a
    receipt allocating two credit invoices with a settlement discount and an on-account rest (journal, settled items, gapless CR numbers);
    drafts and validation; approval through Workflow with rejection and the re-check at the answer; the over-allocation race ending in the
    Engine's allocation.exceeds_open posting exception; CR-2 the refund of an order's unused advance and of an on-account receipt; the credit
    limit (Warn / Block / Approve), the KYC rule and the cash limit with their audited refusals; immutability and print data; permissions,
    branch scope, masking and idempotency; and with -IncludeOutageTests the Accounting Engine stopped.

    One company with branches B1 / B2 runs the whole story, so the tests run in order. Company settings changed by a test are put back in
    its finally block. Cheque numbers, GSTINs and mobile numbers are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$crTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$cr = @{ Huid = 0; Pieces = @{} }
$crApi = "$GatewayUrl/api/v1/sales"
$crDb = 'nexora_sales'
$crEngineDb = 'nexora_acct_engine'
$crNow = (Get-Date).ToUniversalTime()
$crFyStart = if ($crNow.Month -ge 4) { $crNow.Year } else { $crNow.Year - 1 }
$crFy = '{0:00}-{1:00}' -f ($crFyStart % 100), (($crFyStart + 1) % 100)
$crReceiptKeys = 'sales.receipt.create,sales.receipt.discount,sales.receipt.export,sales.receipt.post,sales.receipt.print,sales.receipt.refund,sales.receipt.view'
$crMobile = '97' + ('{0:D8}' -f (Get-Random -Minimum 10000000 -Maximum 99999999))
$crCheque = '{0:D6}' -f (Get-Random -Minimum 100000 -Maximum 999999)

function Get-CrScalar([string] $Sql) { Get-SqlScalar $Sql $crDb }

function Get-CrEngineScalar([string] $Sql) { Get-SqlScalar $Sql $crEngineDb }

function Invoke-CrAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$crApi/$Path" $Body }

# A valid GSTIN of the state for this run (check digit computed; never printed).
function New-CrGstin([string] $State, [int] $N) {
    $letters = ($crTag.ToUpper() -replace '[^A-Z]', '') + 'KLMNOPQR'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (6000 + $N * 37))C"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function Format-CrScalarNumber([string] $Value) { Format-InvNumber ([decimal]::Parse($Value, [Globalization.CultureInfo]::InvariantCulture)) }

function Get-CrAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($cr.Company)' and code = '$Code';" 'nexora_acct_config' }

function Get-CrAuditCount([string] $Id, [string] $Action) { Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$Id' and action = '$Action';" 'nexora_audit' }

function Get-CrOrgAuditCount([string] $Action) { [int](Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($cr.Company)' and action = '$Action';" 'nexora_audit') }

# A receipt of branch B1 for C1 by bank transfer; $Values replaces fields.
function New-CrReceipt([decimal] $Amount, $Allocations = @(), [hashtable] $Values = @{}) {
    $r = [ordered]@{ unitId = $cr.B1; customerId = $cr.C1; mode = 'BankTransfer'; bankAccountId = $cr.Bank; amount = $Amount; reference = "NEFT-$crTag"; chequeNumber = $null
        chequeDate = $null; notes = $null; allocations = @($Allocations) }
    foreach ($k in $Values.Keys) { $r[$k] = $Values[$k] }
    $r
}

# A refund of branch B1 for C1 by bank transfer.
function New-CrRefund([decimal] $Amount, $Allocations, [hashtable] $Values = @{}) {
    $r = [ordered]@{ unitId = $cr.B1; customerId = $cr.C1; mode = 'BankTransfer'; bankAccountId = $cr.Bank; amount = $Amount; reason = 'RT customer asked for the money back'
        reference = $null; chequeNumber = $null; chequeDate = $null; allocations = @($Allocations) }
    foreach ($k in $Values.Keys) { $r[$k] = $Values[$k] }
    $r
}

function Get-CrDoc([string] $Kind, [string] $Id, $User = $null) {
    if (-not $User) { $User = $cr.Admin }
    $r = Invoke-CrAs $User GET "$Kind/$Id"
    Assert-Equal 200 $r.Code "$Kind $Id ($($r.Body))"
    $r.Json.data
}

function New-CrDraft($User, [string] $Kind, $Body) {
    $r = Invoke-CrAs $User POST $Kind $Body
    Assert-Equal 201 $r.Code "$Kind draft ($($r.Body))"
    $r.Json.data
}

function Invoke-CrPost($User, [string] $Kind, [string] $Id) { Invoke-CrAs $User POST "$Kind/$Id/post" @{ rowVersion = (Get-CrDoc $Kind $Id).rowVersion } }

# Its own loop: a scriptblock handed to Wait-Until would see Wait-Until's $Condition (dynamic scope) and call itself.
function Wait-CrDoc([string] $Kind, [string] $Id, [scriptblock] $Test, [string] $What, [int] $Seconds = 90) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Test (Get-CrDoc $Kind $Id)) { return }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $Seconds s waiting for $What"
}

# Draft, post (Workflow approves at once without a rule) and wait until numbered and journalled; returns the document.
function Complete-CrDoc($User, [string] $Kind, $Body) {
    $d = New-CrDraft $User $Kind $Body
    $p = Invoke-CrPost $User $Kind $d.id
    Assert-Equal 200 $p.Code "$Kind submitted ($($p.Body))"
    Wait-CrDoc $Kind $d.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } "$Kind posted and journalled" 120
    Get-CrDoc $Kind $d.id
}

# The customer's open item of a document ref from the Sales lookup (receipts: debits; refunds: credits).
function Get-CrOpenItem([string] $Side, [string] $Ref, $Customer = $null) {
    if (-not $Customer) { $Customer = $cr.C1 }
    $r = Invoke-CrAs $cr.Admin GET "form/open-$Side`?customerId=$Customer&unitId=$($cr.B1)"
    Assert-Equal 200 $r.Code "open $Side ($($r.Body))"
    @($r.Json.data | Where-Object documentRef -eq $Ref | Sort-Object { [decimal]$_.openAmount } -Descending)[0]
}

# Kind | open amount | status of a document ref; a receipt's on-account rest may be one Advance item per party line (Received, Discount): summed.
function Get-CrOpen([string] $Ref) { Get-CrEngineScalar "select max(kind)||'|'||sum(open_amount)::numeric(19,2)||'|'||string_agg(distinct status, ',') from engine.open_items where organization_id = '$($cr.Company)' and document_ref = '$Ref';" }

function Get-CrOpenTotal([string] $Ref) { Get-CrEngineScalar "select sum(open_amount)::numeric(19,2) from engine.open_items where organization_id = '$($cr.Company)' and document_ref = '$Ref';" }

function Invoke-CrDecision($User, [string] $Id, [string] $Decision) {
    $sql = "select id from workflow.approval_instances where transaction_id = '$Id' and status = 'Pending' order by created_at desc limit 1;"
    Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 60 "approval instance of $Id"
    $instance = Get-SqlScalar $sql 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

function Set-CrCategory([string] $Code, [hashtable] $Changes) {
    Wait-Until {
        $c = @((Invoke-InvAs $cr.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $Code)[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder }
        foreach ($k in $Changes.Keys) { $body[$k] = $Changes[$k] }
        (Invoke-InvAs $cr.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200
    } 30 "category $Code"
}

# Receives $Count tagged CHAIN pieces of $Gross g into a showroom of B1; returns their tags.
function New-CrPieces([int] $Count, [decimal] $Gross) {
    if (-not $cr.Location) {
        $w = Invoke-InvAs $cr.Admin POST "$InvApi/warehouses" @{ unitId = $cr.B1; code = "CRW$crTag"; name = 'RT receipts B1' }
        Assert-Equal 201 $w.Code "warehouse ($($w.Body))"
        $l = Invoke-InvAs $cr.Admin POST "$InvApi/locations" @{ warehouseId = $w.Json.data.id; code = 'SR1'; name = 'RT showroom'; type = 'Showroom'; partyId = $null }
        Assert-Equal 201 $l.Code "showroom ($($l.Body))"
        $cr.Location = $l.Json.data.id
    }
    $lines = foreach ($n in 1..$Count) {
        $cr.Huid++
        [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $cr.CHAIN; designId = $null; purityId = $null; description = "RT chain $n"
            stoneDetails = $null; purityPercent = $null; grossWeight = $Gross; stoneWeight = 0; huid = ('{0}{1:D3}' -f $crTag.Substring(0, 3), $cr.Huid).ToUpper(); costMetal = 20000
            costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $cr.Location }
    }
    $receipt = Invoke-InvAs $cr.Admin POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $cr.B1; documentDate = $null; reason = $null; note = 'RT CR chains'; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = @($lines) })
    Assert-Equal 201 $receipt.Code "stock receipt draft ($($receipt.Body))"
    $post = Invoke-InvAs $cr.Admin POST "$InvApi/stock/receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "stock receipt posted ($($post.Body))"
    foreach ($line in @($post.Json.data.lines | Sort-Object lineNo)) { Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($line.pieceId)';" }
}

function Get-CrTag { $tag = $cr.Tags[$cr.NextTag]; $cr.NextTag++; $tag }

# An invoice body of B1: a named customer (or a walk-in when $Customer is $null) with one tag and the tenders.
function New-CrInvoice([string] $Tag, $Customer, $Tenders = @(), $Mobile = $null) {
    [ordered]@{ unitId = $cr.B1; customerId = $Customer; walkInName = $(if ($Customer) { $null } else { "RT walk-in $crTag" }); walkInMobile = $Mobile
        lines = @([ordered]@{ tagNo = $Tag; rate = $null; discount = $null; stoneValue = $null; description = $null }); tenders = @($Tenders) }
}

function New-CrTender([string] $Mode, [decimal] $Amount) {
    $account = switch ($Mode) { 'Cash' { $cr.Cash } 'Credit' { $null } default { $cr.Bank } }
    [ordered]@{ mode = $Mode; amount = $Amount; bankAccountId = $account; reference = $null; advanceNumber = $null }
}

# The total of a one-tag invoice for the customer (server preview).
function Get-CrInvoiceTotal([string] $Tag, $Customer, $Mobile = $null) {
    $p = Invoke-CrAs $cr.Admin POST 'invoices/preview' @{ invoice = (New-CrInvoice $Tag $Customer @() $Mobile); invoiceId = $null }
    Assert-Equal 200 $p.Code "preview ($($p.Body))"
    [decimal]$p.Json.data.total
}

# Saves an invoice paid by one tender of $Mode for its whole total; returns the raw create answer.
function Save-CrInvoice($User, [string] $Tag, $Customer, [string] $Mode, $Mobile = $null) {
    $total = Get-CrInvoiceTotal $Tag $Customer $Mobile
    Invoke-CrAs $User POST 'invoices' (New-CrInvoice $Tag $Customer @((New-CrTender $Mode $total)) $Mobile)
}

# A posted invoice paid in full by $Mode (Credit = on the customer's account), journalled; returns the invoice.
function Complete-CrInvoice([string] $Tag, $Customer, [string] $Mode = 'Credit', $Mobile = $null) {
    $d = Save-CrInvoice $cr.Admin $Tag $Customer $Mode $Mobile
    Assert-Equal 201 $d.Code "invoice draft ($($d.Body))"
    $p = Invoke-CrAs $cr.Admin POST "invoices/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }
    Assert-Equal 200 $p.Code "invoice posted ($($p.Body))"
    Wait-Until { (Invoke-CrAs $cr.Admin GET "invoices/$($d.Json.data.id)").Json.data.accountingStatus -eq 'Posted' } 120 'invoice journalled'
    (Invoke-CrAs $cr.Admin GET "invoices/$($d.Json.data.id)").Json.data
}

# Waits until a changed setting reaches Sales: saves the document until it is refused with 422; a draft saved meanwhile is cancelled.
function Wait-CrRefusal([string] $Kind, [scriptblock] $Save, [string] $What) {
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        $r = & $Save
        if ($r.Code -eq 422) { return }
        if ($r.Code -eq 201) { $null = Invoke-CrAs $cr.Admin POST "$Kind/$($r.Json.data.id)/cancel" @{ rowVersion = $r.Json.data.rowVersion } }
        Start-Sleep -Seconds 1
    }
    throw "Timed out waiting for $What"
}

function Set-CrRule([string] $Type) {
    $rule = Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = $Type; name = "RT $Type $crTag"; organizationUnitId = $null; amountFrom = 1; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $cr.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule $Type ($($rule.Body))"
    $rule.Json.data.id
}

function Remove-CrRule([string] $Id) {
    $current = Invoke-InvAs $cr.Admin GET "$GatewayUrl/api/v1/workflow/rules/$Id"
    $null = Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/workflow/rules/$Id/deactivate" @{ rowVersion = $current.Json.data.rowVersion }
}

$cr += New-InvCompany "RT-CR-$crTag" "RT receipts $crTag" @('B1', 'B2')
$cr.Pieces = @{}

Write-Host "`n[CR] Customer receipts, refunds and sales controls" -ForegroundColor Cyan

Invoke-TestCase 'CR-00' 'Schema and set-up: receipt / refund tables, checks, guard triggers, grants; sales.receipt.* keys, five settings, menu Receipts; catalogue 17 events (19 since C10b); company, GST, chain pieces, customers, accounts, mappings, users' {
    Assert-Equal 200 (Invoke-Api GET "$SalesUrl/health/ready" -NoAuth).Code 'Sales readiness'
    Assert-Equal 'customer_receipt_allocations,customer_receipts,customer_refund_allocations,customer_refunds' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'sales' and table_name like 'customer_re%' order by table_name;" -Scalar -Database $crDb) -join ',') 'receipt and refund tables'
    Assert-Equal '4' (Get-CrScalar "select count(distinct c.relname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'sales' and not t.tgisinternal and c.relname like 'customer_re%';") 'guard triggers on the four tables'
    Assert-True ([int](Get-CrScalar "select count(*) from pg_constraint c join pg_class t on t.oid = c.conrelid where t.relname like 'customer_re%' and c.contype = 'c';") -ge 10) 'check constraints'
    Assert-Equal '1' (Get-CrScalar "select count(*) from pg_constraint where conname = 'ck_sales_accounting_events_owner' and pg_get_constraintdef(oid) like '%receipt_id%' and pg_get_constraintdef(oid) like '%refund_id%';") 'accounting events owned by a receipt or refund'
    Assert-Equal 'false|false|true|true|true' (Get-CrScalar "select has_table_privilege('nexora_sales_app','sales.customer_receipts','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.customer_refunds','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.customer_receipt_allocations','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.customer_refund_allocations','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.customer_receipts','UPDATE');") 'runtime grants (documents never deleted; draft allocations replaced)'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'sales.receipt.%' and owner_service = 'nexora-sales' and active;" 'nexora_useradmin') -eq $crReceiptKeys } 60 'seven sales.receipt.* permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-sales' and key in ('numbering.customer-receipt.format','numbering.customer-refund.format','sales.credit.limit-action','sales.kyc.threshold-amount','sales.cash.limit-amount') and active;" 'nexora_config') -eq '5' } 60 'five C10a settings registered'
    Assert-Equal 'Sales|Receipts|/sales/receipts|sales.receipt.view|WalletOutlined|30' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route||'|'||coalesce(i.permission_key,'')||'|'||i.icon||'|'||i.sort_order from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'sales.receipts';" 'nexora_useradmin') 'menu Sales -> Receipts'
    # 17 since C10a; 19 since C10b (SALES_RETURN_POSTED, STOCK_RETURNED_FROM_SALE).
    Assert-Equal '21' (Get-SqlScalar "select count(*) from acctcfg.accounting_event_definitions where active;" 'nexora_acct_config') 'catalogue of 21 accounting events (C14a: OLD_GOLD_RECEIVED, OLD_GOLD_BALANCE_RETURNED)'
    Wait-Until { (Get-CrScalar "select count(*) from sales.organizations where id in ('$($cr.Company)','$($cr.B1)','$($cr.B2)');") -eq '3' } 60 'units known to Sales'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($cr.Company)','$($cr.B1)');") -eq '2' } 60 'units known to Inventory'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.tax.view', 'accounts.tax.configure',
        'accounts.bank.view', 'accounts.bank.configure', 'accounts.event.view', 'accounts.event.configure', 'accounts.allocation.manage', 'accounts.posting-exception.view',
        'accounts.posting-exception.reprocess', 'workflow.rule.view', 'workflow.rule.configure', 'inventory.master.view', 'inventory.master.configure', 'inventory.rate.view',
        'inventory.rate.configure', 'inventory.stock.view', 'inventory.receipt.create', 'config.setting.view', 'config.setting.configure', 'sales.order.view', 'sales.order.create',
        'sales.order.edit', 'sales.order.confirm', 'sales.order.advance', 'sales.invoice.view', 'sales.invoice.create', 'sales.invoice.post', 'sales.invoice.credit',
        'parties.kyc.view', 'parties.kyc.edit')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.party.deactivate'))
    $cr.Admin = New-InvUser $crTag $cr.Company 'admin' ($setup + $parties + @($crReceiptKeys -split ','))
    $cr.Clerk = New-InvUser $crTag $cr.Company 'clerk' @('sales.receipt.view', 'sales.receipt.create', 'sales.receipt.post')
    $cr.Viewer = New-InvUser $crTag $cr.Company 'viewer' @('sales.receipt.view')
    $cr.Outsider = New-InvUser $crTag $cr.Company 'outsider' @('sales.invoice.view')
    $cr.Approver = New-InvUser $crTag $cr.Company 'approver' @('sales.receipt.view', 'workflow.approval.view', 'workflow.approval.decide')
    $cr.B2User = New-InvUser $crTag $cr.Company 'branch2' @('sales.receipt.view', 'sales.receipt.create', 'sales.receipt.post', 'sales.receipt.refund')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($cr.B2User.Id)/data-scopes?organizationId=$($cr.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $cr.B2; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B2 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$crFyStart"; startDate = "$crFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $cr.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $cr.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $gst3 = @((Invoke-InvAs $cr.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST3')[0].id
    $reg = Invoke-InvAs $cr.Admin POST "$tax/registrations" @{ unitId = $cr.Company; gstin = (New-CrGstin '32' 1); registrationType = 'Regular'; legalName = "RT receipts $crTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $reg.Code "registration ($($reg.Body))"
    Assert-Equal 200 (Invoke-InvAs $cr.Admin POST "$InvApi/apply-template").Code 'inventory template'
    $cr.CHAIN = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($cr.Company)' and code = 'CHAIN';"
    $xau = Get-InvScalar "select id from inventory.metals where organization_id = '$($cr.Company)' and code = 'XAU';"
    $p24 = Get-InvScalar "select p.id from inventory.purities p where p.metal_id = '$xau' and p.code = '24K';"
    Set-CrCategory 'CHAIN' @{ makingBasis = 'PerGram'; makingValue = 450; wastagePercent = 5; hallmarkCharge = 45; taxCodeId = $gst3 }
    Assert-Equal 201 (Invoke-InvAs $cr.Admin POST "$InvApi/board-rates" @{ metalId = $xau; effectiveAt = $null; entries = @(@{ purityId = $p24; ratePerGram = 14462 }); note = 'RT CR 14462' }).Code 'board rate'

    foreach ($a in @(@('Receivable', '1121'), @('BankLedger', '1112'), @('CashLedger', '1111'), @('Sales', '4100'), @('Tax', '2131'), @('Discount', '4910'), @('Cogs', '5100'), @('Stock', '1131'))) {
        $cr[$a[0]] = Get-CrAccount $a[1]
        Assert-True ([bool]$cr[$a[0]]) "standard chart account $($a[1])"
    }
    foreach ($c in @(@{ key = 'C1'; body = @{ partyType = 'Customer'; creditDays = 30; receivableAccountId = $cr.Receivable } },
            @{ key = 'C2'; body = @{ partyType = 'Customer'; creditDays = 30; receivableAccountId = $cr.Receivable } },
            @{ key = 'C3'; body = @{ partyType = 'Customer'; receivableAccountId = $cr.Receivable } })) {
        $body = $c.body; $body.code = "$($c.key)-$crTag"; $body.name = "RT party $($c.key) $crTag"
        $r = New-RtParty $cr.Admin $body
        Assert-Equal 201 $r.Code "party $($c.key) ($($r.Body))"
        $cr[$c.key] = $r.Json.data.id
        $cr["$($c.key)Code"] = $r.Json.data.code
    }
    Assert-Equal 200 (Set-RtPartyStatus $cr.Admin $cr.C3 $false).Code 'C3 deactivated'
    $walkIn = Invoke-RtPartyApi $cr.Admin POST "$GatewayUrl/api/v1/parties/walk-in" @{ unitId = $null; receivableAccountId = $cr.Receivable }
    Assert-Equal 201 $walkIn.Code "walk-in customer ($($walkIn.Body))"
    $cr.WalkIn = $walkIn.Json.data.id

    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $cr.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $cr.BankLedger; name = "RT bank $crTag"; bankName = 'RT Bank'; accountNumber = '007788990011'; routingCode = 'RTBK0007788' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $cr.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $cr.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $cr.CashLedger; name = "RT cash $crTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $cr.Cash = $cash.Json.data.id
    $rules = @(@('SALES_TAX_INVOICE_POSTED', 'MetalValue', 'Cr', $cr.Sales), @('SALES_TAX_INVOICE_POSTED', 'ValueAddition', 'Cr', $cr.Sales),
        @('SALES_TAX_INVOICE_POSTED', 'MakingCharges', 'Cr', $cr.Sales), @('SALES_TAX_INVOICE_POSTED', 'HallmarkCharges', 'Cr', $cr.Sales), @('SALES_TAX_INVOICE_POSTED', 'Discount', 'Dr', $cr.Sales),
        @('SALES_TAX_INVOICE_POSTED', 'CGST', 'Cr', $cr.Tax), @('SALES_TAX_INVOICE_POSTED', 'SGST', 'Cr', $cr.Tax), @('SALES_TAX_INVOICE_POSTED', 'Gross', 'Dr', 'PartyControl'),
        @('SALES_TAX_INVOICE_POSTED', 'Tendered', 'Dr', 'BankAccount'), @('SALES_TAX_INVOICE_POSTED', 'Tendered', 'Cr', 'PartyControl'),
        @('CUSTOMER_ADVANCE_RECEIVED', 'Amount', 'Dr', 'BankAccount'), @('CUSTOMER_ADVANCE_RECEIVED', 'Amount', 'Cr', 'PartyControl'),
        @('CUSTOMER_RECEIPT_RECEIVED', 'Received', 'Dr', 'BankAccount'), @('CUSTOMER_RECEIPT_RECEIVED', 'Received', 'Cr', 'PartyControl'),
        @('CUSTOMER_RECEIPT_RECEIVED', 'Discount', 'Dr', $cr.Discount), @('CUSTOMER_RECEIPT_RECEIVED', 'Discount', 'Cr', 'PartyControl'),
        @('CUSTOMER_REFUND_PAID', 'Refunded', 'Dr', 'PartyControl'), @('CUSTOMER_REFUND_PAID', 'Refunded', 'Cr', 'BankAccount'),
        @('STOCK_ISSUED_FOR_SALE', 'CostOfSales', 'Dr', $cr.Cogs), @('STOCK_ISSUED_FOR_SALE', 'InventoryIssued', 'Cr', $cr.Stock))
    foreach ($rule in $rules) {
        $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Role'; accountRole = $rule[3] }
        if ($rule[3] -notin 'PartyControl', 'BankAccount') { $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $rule[3] } }
        $r = Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[2]) ($($r.Body))"
        if ($rule[0] -eq 'CUSTOMER_RECEIPT_RECEIVED' -and $rule[1] -eq 'Received' -and $rule[2] -eq 'Dr') { $cr.ReceivedRule = $r.Json.data }
    }
    Wait-Until { (Format-InvNumber @((Invoke-CrAs $cr.Admin GET 'form/rates').Json.data | Where-Object purityCode -eq '22K')[0].ratePerGram) -eq '13260' } 30 '22K at 13,260 for Sales'
    $cr.Tags = @(New-CrPieces 12 2)
    $cr.NextTag = 0
    $cr.Today = "$((Invoke-CrAs $cr.Admin GET 'form/options').Json.data.today)".Substring(0, 10)
}

Invoke-TestCase 'CR-01' 'CR-1: a receipt allocating two credit invoices (one in full with a settlement discount, one partly) with an on-account rest -> journal Dr bank + Dr discount / Cr customer, the first invoice settled, the second partly, the rest an Advance item with the receipt number; CR numbers gapless; audited' {
    $cr.I1 = Complete-CrInvoice (Get-CrTag) $cr.C1
    $cr.I2 = Complete-CrInvoice (Get-CrTag) $cr.C1
    $i1 = Get-CrOpenItem 'debits' $cr.I1.number
    $i2 = Get-CrOpenItem 'debits' $cr.I2.number
    Assert-Equal "Invoice|$(Format-InvNumber $cr.I1.total)|Invoice|$(Format-InvNumber $cr.I2.total)" "$($i1.kind)|$(Format-InvNumber $i1.openAmount)|$($i2.kind)|$(Format-InvNumber $i2.openAmount)" 'both credit invoices open for their totals'
    $cr.I2Item = $i2.id
    $money1 = [decimal]$cr.I1.total - 100
    $amount = $money1 + 1000 + 2500
    $d = New-CrDraft $cr.Admin 'receipts' (New-CrReceipt $amount @(@{ openItemId = $i1.id; amount = $money1; discount = 100 }, @{ openItemId = $i2.id; amount = 1000; discount = $null }))
    Assert-Equal "Draft|$(Format-InvNumber ($money1 + 1000))|100|2500|2" "$($d.status)|$(Format-InvNumber $d.allocated)|$(Format-InvNumber $d.discount)|$(Format-InvNumber $d.onAccount)|$(@($d.allocations).Count)" 'draft: allocated, discount and on account'
    Assert-True ($null -eq $d.number -and $d.draftRef -like 'RCPT-*') 'no number on a draft'
    $p = Invoke-CrPost $cr.Admin 'receipts' $d.id
    Assert-Equal 200 $p.Code "posted ($($p.Body))"
    Wait-CrDoc 'receipts' $d.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } 'receipt posted and journalled' 120
    $r = Get-CrDoc 'receipts' $d.id
    Assert-Equal "CR/$crFy/0001" $r.number 'first receipt number'
    $cr.R1 = $r
    $j = Get-CrEngineScalar ("select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($cr.BankLedger)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($cr.Discount)'), 0)::numeric(19,2)||'|'||" +
        "coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($cr.Receivable)'), 0)::numeric(19,2)||'|'||max(j.source_document_type) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($cr.Company)' and j.number = '$($r.journalNumber)';")
    Assert-Equal ('{0:0.00}|100.00|{1:0.00}|CustomerReceipt' -f $amount, ($amount + 100)) $j 'journal Dr bank + Dr discount 100 / Cr customer'
    Assert-Equal 'Invoice|0.00|Settled' (Get-CrOpen $cr.I1.number) 'first invoice settled (money + discount)'
    Assert-Equal ('Invoice|{0:0.00}|PartlyAllocated' -f ([decimal]$cr.I2.total - 1000)) (Get-CrOpen $cr.I2.number) 'second invoice partly allocated'
    Assert-Equal 'Advance|2500.00' ((Get-CrOpen $r.number) -replace '\|[^|]*$', '') 'the rest stays open as Advance items with the receipt number (2,500 in all)'
    Wait-Until { (Get-CrAuditCount $r.id 'sales.receipt.posted') -eq '1' } 30 'posting audited'
    Assert-Equal '1' (Get-CrAuditCount $r.id 'sales.receipt.discount-given') 'discount audited'

    $cr.R2 = Complete-CrDoc $cr.Clerk 'receipts' (New-CrReceipt 1000)
    Assert-Equal "CR/$crFy/0002|0|1000" "$($cr.R2.number)|$(Format-InvNumber $cr.R2.allocated)|$(Format-InvNumber $cr.R2.onAccount)" 'second number, no gap; all on account'
}

Invoke-TestCase 'CR-02' 'Drafts and validation: walk-in / inactive customer, account rule, cheque number, unknown item, over-allocation, allocation above open, discount without sales.receipt.discount (403); cancel a draft; stale row version 409' {
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 100 @() @{ customerId = $cr.WalkIn })) 400 'sales.receipt.customer_invalid' 'walk-in customer'
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 100 @() @{ customerId = $cr.C3 })) 400 'sales.receipt.customer_invalid' 'inactive customer'
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 100 @() @{ mode = 'Cash' })) 400 'sales.receipt.account_invalid' 'cash into the bank account'
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 100 @() @{ mode = 'Card'; bankAccountId = $cr.Cash })) 400 'sales.receipt.account_invalid' 'card into the cash account'
    $cheque = Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 100 @() @{ mode = 'Cheque' })
    Assert-True ($cheque.Code -eq 400 -and $cheque.Body -like '*cheque*') "cheque without its number ($($cheque.Body))"
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 100 @(@{ openItemId = [guid]::NewGuid().ToString(); amount = 100; discount = $null }))) 400 'sales.receipt.allocation_invalid' 'unknown open item'
    $open = [decimal](Get-CrOpenItem 'debits' $cr.I2.number).openAmount
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 500 @(@{ openItemId = $cr.I2Item; amount = 600; discount = $null }))) 400 'sales.receipt.over_allocated' 'allocated above the amount'
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt ($open + 10) @(@{ openItemId = $cr.I2Item; amount = $open + 10; discount = $null }))) 400 'sales.receipt.allocation_invalid' 'allocated above the open amount'
    Assert-Equal 403 (Invoke-CrAs $cr.Clerk POST 'receipts' (New-CrReceipt 100 @(@{ openItemId = $cr.I2Item; amount = 100; discount = 5 }))).Code 'discount without sales.receipt.discount'

    $d = New-CrDraft $cr.Clerk 'receipts' (New-CrReceipt 300 @(@{ openItemId = $cr.I2Item; amount = 300; discount = $null }))
    $u = Invoke-CrAs $cr.Clerk PUT "receipts/$($d.id)" @{ receipt = (New-CrReceipt 400 @(@{ openItemId = $cr.I2Item; amount = 400; discount = $null })); rowVersion = $d.rowVersion }
    Assert-Equal '200|400|0' "$($u.Code)|$(Format-InvNumber $u.Json.data.amount)|$(Format-InvNumber $u.Json.data.onAccount)" "draft changed ($($u.Body))"
    Assert-Equal 409 (Invoke-CrAs $cr.Clerk PUT "receipts/$($d.id)" @{ receipt = (New-CrReceipt 500); rowVersion = $d.rowVersion }).Code 'stale row version'
    $c = Invoke-CrAs $cr.Clerk POST "receipts/$($d.id)/cancel" @{ rowVersion = $u.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($c.Code)|$($c.Json.data.status)" "draft cancelled ($($c.Body))"
    Assert-InvError (Invoke-CrAs $cr.Clerk POST "receipts/$($d.id)/post" @{ rowVersion = $c.Json.data.rowVersion }) 409 'sales.status_invalid' 'a cancelled receipt is not posted'
}

Invoke-TestCase 'CR-03' 'Approval (rule of type sales.receipt): Submitted, not numbered, the approver posts it; a rejection -> Rejected with the reason; the item settled meanwhile -> re-check at the answer -> Rejected with allocation.exceeds_open' {
    $rule = Set-CrRule 'sales.receipt'
    try {
        $d = New-CrDraft $cr.Clerk 'receipts' (New-CrReceipt 700)
        $p = Invoke-CrPost $cr.Clerk 'receipts' $d.id
        Assert-Equal '200|Submitted' "$($p.Code)|$($p.Json.data.status)" "submitted ($($p.Body))"
        Start-Sleep -Seconds 2
        Assert-True ($null -eq (Get-CrDoc 'receipts' $d.id).number) 'not numbered while waiting'
        Assert-Equal 200 (Invoke-CrDecision $cr.Approver $d.id 'approve').Code 'approved'
        Wait-CrDoc 'receipts' $d.id { param($x) $x.status -eq 'Posted' -and $x.number } 'posted after approval'

        $n = New-CrDraft $cr.Clerk 'receipts' (New-CrReceipt 800)
        $null = Invoke-CrPost $cr.Clerk 'receipts' $n.id
        Assert-Equal 200 (Invoke-CrDecision $cr.Approver $n.id 'reject').Code 'rejected'
        Wait-CrDoc 'receipts' $n.id { param($x) $x.status -eq 'Rejected' -and $x.rejectionReason } 'Rejected with the reason'
        Assert-True ($null -eq (Get-CrDoc 'receipts' $n.id).number) 'a rejected receipt is not numbered'

        $open = [decimal](Get-CrOpenItem 'debits' $cr.I2.number).openAmount
        $a = New-CrDraft $cr.Clerk 'receipts' (New-CrReceipt $open @(@{ openItemId = $cr.I2Item; amount = $open; discount = $null }))
        $b = New-CrDraft $cr.Clerk 'receipts' (New-CrReceipt $open @(@{ openItemId = $cr.I2Item; amount = $open; discount = $null }))
        Assert-Equal 'Submitted|Submitted' "$((Invoke-CrPost $cr.Clerk 'receipts' $a.id).Json.data.status)|$((Invoke-CrPost $cr.Clerk 'receipts' $b.id).Json.data.status)" 'both submitted (the item is still open)'
        Assert-Equal 200 (Invoke-CrDecision $cr.Approver $b.id 'approve').Code 'second approved first'
        Wait-CrDoc 'receipts' $b.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } 'second posted and journalled' 120
        Assert-Equal 'Invoice|0.00|Settled' (Get-CrOpen $cr.I2.number) 'the invoice settled by the second receipt'
        Assert-Equal 200 (Invoke-CrDecision $cr.Approver $a.id 'approve').Code 'first approved'
        Wait-CrDoc 'receipts' $a.id { param($x) $x.status -eq 'Rejected' } 'first rejected at the re-check'
        Assert-True ((Get-CrDoc 'receipts' $a.id).rejectionReason -like 'allocation.exceeds_open*') "reason names allocation.exceeds_open ($((Get-CrDoc 'receipts' $a.id).rejectionReason))"
    }
    finally { Remove-CrRule $rule }
}

Invoke-TestCase 'CR-04' 'Over-allocation race: the receipt passes the re-check, its journal waits (mapping deactivated), the invoice is reduced in the Engine meanwhile -> after the mapping returns the reprocess ends in the posting exception allocation.exceeds_open, nothing posted' {
    $i3 = Complete-CrInvoice (Get-CrTag) $cr.C1
    $item = Get-CrOpenItem 'debits' $i3.number
    $events = "$GatewayUrl/api/v1/accounts/events/mappings"
    $off = Invoke-InvAs $cr.Admin POST "$events/$($cr.ReceivedRule.id)/deactivate" @{ rowVersion = $cr.ReceivedRule.rowVersion }
    Assert-Equal 200 $off.Code "Received Dr mapping deactivated ($($off.Body))"
    $on = $false
    try {
        $r = New-CrDraft $cr.Admin 'receipts' (New-CrReceipt ([decimal]$i3.total) @(@{ openItemId = $item.id; amount = [decimal]$i3.total; discount = $null }))
        Assert-Equal 200 (Invoke-CrPost $cr.Admin 'receipts' $r.id).Code 'receipt submitted'
        Wait-CrDoc 'receipts' $r.id { param($x) $x.status -eq 'Posted' } 'receipt numbered'
        Wait-Until { (Get-CrEngineScalar "select reason_code from engine.posting_exceptions where source_document_id = '$($r.id)' and status = 'Open';") -eq 'mapping.missing' } 60 'journal waits: mapping.missing'
        # The invoice is reduced in the Engine: 500 of the on-account receipt CR-0002 applied to it by hand.
        $advance = Get-CrEngineScalar "select id from engine.open_items where organization_id = '$($cr.Company)' and document_ref = '$($cr.R2.number)' order by open_amount desc limit 1;"
        $a = Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/accounts/allocations" @{ partyId = $cr.C1; items = @(@{ debitOpenItemId = $item.id; creditOpenItemId = $advance; amount = 500 }) }
        Assert-True ($a.Code -in 200, 201) "manual allocation of 500 ($($a.Body))"
        $back = Invoke-InvAs $cr.Admin POST "$events/$($cr.ReceivedRule.id)/reactivate" @{ rowVersion = $off.Json.data.rowVersion }
        Assert-Equal 200 $back.Code "mapping reactivated ($($back.Body))"
        $cr.ReceivedRule = $back.Json.data
        $on = $true
        $ex = Get-CrEngineScalar "select id from engine.posting_exceptions where source_document_id = '$($r.id)' and status = 'Open';"
        $re = Invoke-InvAs $cr.Admin POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$ex/reprocess"
        Assert-Equal 200 $re.Code "reprocess answered ($($re.Body))"
        Wait-Until { (Get-CrEngineScalar "select reason_code from engine.posting_exceptions where source_document_id = '$($r.id)' and status = 'Open';") -eq 'allocation.exceeds_open' } 60 'exception allocation.exceeds_open'
        Assert-Equal '0' (Get-CrEngineScalar "select count(*) from engine.journals where organization_id = '$($cr.Company)' and source_document_id = '$($r.id)';") 'nothing posted'
        Assert-Equal ('Invoice|{0:0.00}|PartlyAllocated' -f ([decimal]$i3.total - 500)) (Get-CrOpen $i3.number) 'the invoice keeps only the manual allocation'
    }
    finally {
        if (-not $on) {
            $cur = @((Invoke-InvAs $cr.Admin GET "$events`?eventCode=CUSTOMER_RECEIPT_RECEIVED").Json.data | Where-Object id -eq $cr.ReceivedRule.id)[0]
            if ($cur) { $null = Invoke-InvAs $cr.Admin POST "$events/$($cr.ReceivedRule.id)/reactivate" @{ rowVersion = $cur.rowVersion } }
        }
    }
}

Invoke-TestCase 'CR-05' 'CR-2: refund of an order''s unused advance (the AR item settled for the refund, advance refunded, advance held reduced, audited); refund of an on-account receipt; refund above open, amounts not adding up, no reason -> 400' {
    $line = [ordered]@{ id = $null; description = 'RT bangle'; categoryId = $cr.CHAIN; purityId = $null; estGrossWeight = 10; estNetWeight = 10; pieces = 1; makingValue = $null
        wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    $o = Invoke-CrAs $cr.Admin POST 'orders' ([ordered]@{ unitId = $cr.B1; customerId = $cr.C1; orderType = 'Custom'; bookingDate = $cr.Today
            promisedDate = ([DateTime]::ParseExact($cr.Today, 'yyyy-MM-dd', $null).AddDays(30).ToString('yyyy-MM-dd')); karigarId = $null; rateOption = 'Unfixed'; note = 'RT CR'; lines = @($line) })
    Assert-Equal 201 $o.Code "order draft ($($o.Body))"
    $c = Invoke-CrAs $cr.Admin POST "orders/$($o.Json.data.id)/confirm" @{ rowVersion = $o.Json.data.rowVersion; advance = @{ amount = 20000; mode = 'Upi'; bankAccountId = $cr.Bank; reference = 'UPI-CR' } }
    Assert-Equal 200 $c.Code "order confirmed with an advance ($($c.Body))"
    $cr.Order = $c.Json.data.id
    $ar = $c.Json.data.advances[0].number
    Wait-Until { (Invoke-CrAs $cr.Admin GET "orders/$($cr.Order)").Json.data.advances[0].accountingStatus -eq 'Posted' } 90 'advance journalled'
    $item = Get-CrOpenItem 'credits' $ar
    Assert-Equal "Advance|20000|$($cr.Order)" "$($item.kind)|$(Format-InvNumber $item.openAmount)|$($item.orderId)" 'AR advance with its order in the refund grid'

    Assert-InvError (Invoke-CrAs $cr.Admin POST 'refunds' (New-CrRefund 25000 @(@{ openItemId = $item.id; amount = 25000 }))) 400 'sales.refund.allocation_invalid' 'refund above the open advance'
    Assert-InvError (Invoke-CrAs $cr.Admin POST 'refunds' (New-CrRefund 6000 @(@{ openItemId = $item.id; amount = 5000 }))) 400 'sales.refund.amount_mismatch' 'amounts not adding up'
    Assert-Equal 400 (Invoke-CrAs $cr.Admin POST 'refunds' (New-CrRefund 5000 @(@{ openItemId = $item.id; amount = 5000 }) @{ reason = '' })).Code 'reason required'
    Assert-Equal 403 (Invoke-CrAs $cr.Clerk POST 'refunds' (New-CrRefund 5000 @(@{ openItemId = $item.id; amount = 5000 }))).Code 'refund needs sales.receipt.refund'

    $f = Complete-CrDoc $cr.Admin 'refunds' (New-CrRefund 5000 @(@{ openItemId = $item.id; amount = 5000 }))
    Assert-Equal "RF/$crFy/0001" $f.number 'first refund number'
    $cr.F1 = $f
    $order = (Invoke-CrAs $cr.Admin GET "orders/$($cr.Order)").Json.data
    Assert-Equal '15000|5000' "$(Format-InvNumber $order.advanceHeld)|$(Format-CrScalarNumber (Get-CrScalar "select refunded_amount from sales.sales_order_advances where number = '$ar' and organization_id = '$($cr.Company)';"))" 'advance held 15,000; 5,000 refunded'
    Assert-Equal 'Advance|15000.00|PartlyAllocated' (Get-CrOpen $ar) 'AR item settled for the refund'
    $j = Get-CrEngineScalar "select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($cr.Receivable)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($cr.BankLedger)'), 0)::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($cr.Company)' and j.number = '$($f.journalNumber)';"
    Assert-Equal '5000.00|5000.00' $j 'journal Dr customer / Cr bank'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($cr.Company)' and action = 'sales.order.advance-refunded';" 'nexora_audit') -eq '1' } 30 'advance refund audited'

    $onAccount = Get-CrOpenItem 'credits' $cr.R1.number
    $g = Complete-CrDoc $cr.Admin 'refunds' (New-CrRefund 1000 @(@{ openItemId = $onAccount.id; amount = 1000 }))
    Assert-Equal "RF/$crFy/0002" $g.number 'second refund number'
    Assert-Equal '1500.00' (Get-CrOpenTotal $cr.R1.number) 'on-account receipt partly refunded (2,500 - 1,000)'
}

Invoke-TestCase 'CR-06' 'Credit limit: no limit = unlimited; Warn -> posted with the warning, audited; Block -> 422 sales.credit_limit_exceeded; Approve -> PendingApproval with the CreditLimit reason, posted after approval; limit 0 = no credit; the credit status shows limit, exposure and action' {
    Assert-Equal 'True|30' "$($null -eq (Invoke-CrAs $cr.Admin GET "form/credit-status?customerId=$($cr.C1)").Json.data.creditLimit)|$((Invoke-CrAs $cr.Admin GET "form/credit-status?customerId=$($cr.C1)").Json.data.creditDays)" 'C1 without a limit'
    Assert-Equal 200 (Set-RtParty $cr.Admin $cr.C2 @{ creditLimit = 10000 }).Code 'C2 limit 10,000'
    $warnings = Get-CrOrgAuditCount 'sales.invoice.credit-limit-warned'
    $w = Complete-CrInvoice (Get-CrTag) $cr.C2
    Assert-True ($w.creditWarning -like 'Credit limit exceeded: exposure*') "posted with the warning ($($w.creditWarning))"
    Wait-Until { (Get-CrOrgAuditCount 'sales.invoice.credit-limit-warned') -eq ($warnings + 1) } 30 'warning audited'
    $s = (Invoke-CrAs $cr.Admin GET "form/credit-status?customerId=$($cr.C2)").Json.data
    Assert-Equal "10000|$(Format-InvNumber $w.total)|Warn" "$(Format-InvNumber $s.creditLimit)|$(Format-InvNumber $s.exposure)|$($s.action)" 'credit status: limit, exposure = the posted credit, action'
    Assert-Equal 403 (Invoke-CrAs $cr.Viewer GET "form/credit-status?customerId=$($cr.C2)").Code 'credit status needs sales.invoice.view'

    try {
        Assert-True ((Set-InvSetting $cr.Admin 'sales.credit.limit-action' 'Block').Code -in 200, 201, 204) 'action Block'
        Wait-Until { (Invoke-CrAs $cr.Admin GET "form/credit-status?customerId=$($cr.C2)").Json.data.action -eq 'Block' } 30 'Block in effect'
        Assert-InvError (Save-CrInvoice $cr.Admin (Get-CrTag) $cr.C2 'Credit') 422 'sales.credit_limit_exceeded' 'credit above the limit blocked'
        Assert-True ((Set-InvSetting $cr.Admin 'sales.credit.limit-action' 'Approve').Code -in 200, 201, 204) 'action Approve'
        Wait-Until { (Invoke-CrAs $cr.Admin GET "form/credit-status?customerId=$($cr.C2)").Json.data.action -eq 'Approve' } 30 'Approve in effect'
        $d = Save-CrInvoice $cr.Admin $cr.Tags[$cr.NextTag - 1] $cr.C2 'Credit'
        Assert-Equal 201 $d.Code "draft under Approve ($($d.Body))"
        $p = Invoke-CrAs $cr.Admin POST "invoices/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }
        Assert-Equal '200|PendingApproval' "$($p.Code)|$($p.Json.data.status)" "sent for approval ($($p.Body))"
        Assert-True ($p.Json.data.approvalReasons -like '*CreditLimit*') "reason CreditLimit ($($p.Json.data.approvalReasons))"
        Wait-Until { (Invoke-CrAs $cr.Admin GET "invoices/$($d.Json.data.id)").Json.data.status -eq 'Posted' } 90 'approved without a rule and posted'
        Assert-Equal 200 (Set-RtParty $cr.Admin $cr.C2 @{ creditLimit = 0 }).Code 'C2 limit 0'
        Assert-True ((Set-InvSetting $cr.Admin 'sales.credit.limit-action' 'Block').Code -in 200, 201, 204) 'action Block again'
        Wait-Until { (Invoke-CrAs $cr.Admin GET "form/credit-status?customerId=$($cr.C2)").Json.data.action -eq 'Block' } 30 'Block in effect'
        Assert-InvError (Save-CrInvoice $cr.Admin (Get-CrTag) $cr.C2 'Credit') 422 'sales.credit_limit_exceeded' 'limit 0 = no credit'
    }
    finally { $null = Set-InvSetting $cr.Admin 'sales.credit.limit-action' $null }
}

Invoke-TestCase 'CR-07' 'KYC: an invoice reaching the threshold for a walk-in -> 422, for a named customer without verified KYC -> 422 (refusals audited); with verified KYC posted; an advance reaching the threshold -> 422; threshold 0 = off' {
    $tag = Get-CrTag
    $refusals = Get-CrOrgAuditCount 'sales.kyc-refused'
    try {
        Assert-True ((Set-InvSetting $cr.Admin 'sales.kyc.threshold-amount' 10000).Code -in 200, 201, 204) 'threshold 10,000'
        Wait-CrRefusal 'invoices' { Save-CrInvoice $cr.Admin $tag $null 'Card' } 'the KYC threshold in effect'
        Assert-InvError (Save-CrInvoice $cr.Admin $tag $null 'Card') 422 'sales.kyc_required' 'walk-in at the threshold'
        Assert-InvError (Save-CrInvoice $cr.Admin $tag $cr.C1 'Card') 422 'sales.kyc_required' 'named customer without verified KYC'
        Assert-InvError (Invoke-CrAs $cr.Admin POST "orders/$($cr.Order)/advance" @{ amount = 15000; mode = 'Upi'; bankAccountId = $cr.Bank; reference = $null; rowVersion = (Invoke-CrAs $cr.Admin GET "orders/$($cr.Order)").Json.data.rowVersion }) 422 'sales.kyc_required' 'advance at the threshold'
        Wait-Until { (Get-CrOrgAuditCount 'sales.kyc-refused') -ge ($refusals + 4) } 30 'refusals audited'

        $types = @{}
        foreach ($t in (Invoke-RtPartyApi $cr.Admin GET "$GatewayUrl/api/v1/parties/form-options").Json.data.kycTypes) { $types[$t.code] = $t.id }
        $k = Invoke-RtPartyApi $cr.Admin POST "$GatewayUrl/api/v1/parties/$($cr.C1)/kyc" @{ kycTypeId = $types['AADHAAR']; number = '234567890123'; documentId = $null }
        Assert-Equal 201 $k.Code "KYC recorded ($($k.Body))"
        Assert-Equal 200 (Invoke-RtPartyApi $cr.Admin POST "$GatewayUrl/api/v1/parties/$($cr.C1)/kyc/$($k.Json.data.id)/verify").Code 'KYC verified'
        Wait-Until { (Save-CrInvoice $cr.Admin $tag $cr.C1 'Card').Code -eq 201 } 30 'named customer with verified KYC saved'

        # From 10,000 straight to 0: the same walk-in invoice refused a moment ago is saved.
        Assert-True ((Set-InvSetting $cr.Admin 'sales.kyc.threshold-amount' 0).Code -in 200, 201, 204) 'threshold 0'
        $offTag = Get-CrTag
        Wait-Until { (Save-CrInvoice $cr.Admin $offTag $null 'Card').Code -eq 201 } 60 'threshold 0 = off: walk-in saved'
    }
    finally { $null = Set-InvSetting $cr.Admin 'sales.kyc.threshold-amount' $null }
}

Invoke-TestCase 'CR-08' 'Cash limit: cash receipts and cash advances of one customer on one day reaching the limit -> 422 with the total (audited); under the limit posted; the cash of every branch counts (B1 cash refuses B2 cash, G3-C14b); a walk-in counted per mobile; limit 0 = off' {
    $refusals = Get-CrOrgAuditCount 'sales.cash-limit-refused'
    try {
        Assert-True ((Set-InvSetting $cr.Admin 'sales.cash.limit-amount' 50000).Code -in 200, 201, 204) 'cash limit 50,000'
        Assert-True ((Set-InvSetting $cr.Admin 'sales.kyc.threshold-amount' 0).Code -in 200, 201, 204) 'KYC off for this case'
        Wait-CrRefusal 'receipts' { Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 60000 @() @{ mode = 'Cash'; bankAccountId = $cr.Cash; customerId = $cr.C2 }) } 'the cash limit in effect'
        $first = Complete-CrDoc $cr.Admin 'receipts' (New-CrReceipt 30000 @() @{ mode = 'Cash'; bankAccountId = $cr.Cash; customerId = $cr.C2 })
        Assert-Equal 'Posted' $first.status 'cash 30,000 under the limit posted'
        $adv = Invoke-CrAs $cr.Admin POST "orders/$($cr.Order)/advance" @{ amount = 15000; mode = 'Cash'; bankAccountId = $cr.Cash; reference = $null; rowVersion = (Invoke-CrAs $cr.Admin GET "orders/$($cr.Order)").Json.data.rowVersion }
        Assert-Equal 200 $adv.Code "cash advance of C1 (another customer) not counted for C2 ($($adv.Body))"
        $over = Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 20000 @() @{ mode = 'Cash'; bankAccountId = $cr.Cash; customerId = $cr.C2 })
        Assert-InvError $over 422 'sales.cash_limit_exceeded' 'C2 cash 30,000 + 20,000 reaches 50,000'
        Assert-True ($over.Body -like '*50,000.00*') "the day's total in the message ($($over.Body))"
        # G3-C14b item 4: the day's cash of every branch counts - C2's B1 cash 30,000 refuses 20,000 at B2 (entered by the B2 user).
        $overB2 = Invoke-CrAs $cr.B2User POST 'receipts' (New-CrReceipt 20000 @() @{ unitId = $cr.B2; mode = 'Cash'; bankAccountId = $cr.Cash; customerId = $cr.C2 })
        Assert-InvError $overB2 422 'sales.cash_limit_exceeded' 'C2 cash at B2 after 30,000 at B1: every branch counts'
        Assert-True ($overB2.Body -like '*30,000.00*') "the B1 cash named as earlier ($($overB2.Body))"
        Assert-InvError (Invoke-CrAs $cr.Admin POST "orders/$($cr.Order)/advance" @{ amount = 40000; mode = 'Cash'; bankAccountId = $cr.Cash; reference = $null; rowVersion = (Invoke-CrAs $cr.Admin GET "orders/$($cr.Order)").Json.data.rowVersion }) 422 'sales.cash_limit_exceeded' 'C1 cash advance 15,000 + 40,000'

        $tag = Get-CrTag
        $total = Get-CrInvoiceTotal $tag $null $crMobile
        Assert-True ($total -lt 50000 -and 2 * $total -ge 50000) "invoice total $total fits the walk-in case"
        $walk = Complete-CrInvoice $tag $null 'Cash' $crMobile
        Assert-Equal 'Posted' $walk.status 'first walk-in cash invoice posted'
        Assert-InvError (Save-CrInvoice $cr.Admin (Get-CrTag) $null 'Cash' $crMobile) 422 'sales.cash_limit_exceeded' 'same mobile: second cash invoice refused'
        Assert-Equal 201 (Save-CrInvoice $cr.Admin $cr.Tags[$cr.NextTag - 1] $null 'Cash' $null).Code 'a walk-in without a mobile counts the invoice alone'
        Wait-Until { (Get-CrOrgAuditCount 'sales.cash-limit-refused') -ge ($refusals + 3) } 30 'refusals audited'
        Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($cr.Company)' and new_values::text like '%$crMobile%';" 'nexora_audit') 'mobile masked in the audit'
        Assert-True ((Set-InvSetting $cr.Admin 'sales.cash.limit-amount' 0).Code -in 200, 201, 204) 'limit 0'
        Wait-Until { (Invoke-CrAs $cr.Admin POST 'receipts' (New-CrReceipt 60000 @() @{ mode = 'Cash'; bankAccountId = $cr.Cash; customerId = $cr.C2 })).Code -eq 201 } 30 'limit 0 = off'
    }
    finally {
        $null = Set-InvSetting $cr.Admin 'sales.cash.limit-amount' $null
        $null = Set-InvSetting $cr.Admin 'sales.kyc.threshold-amount' $null
    }
}

Invoke-TestCase 'CR-09' 'Immutability: direct SQL on posted receipts, refunds and their allocations refused by the guard triggers; print data of posted documents only' {
    $checks = @(
        @("update sales.customer_receipts set amount = amount + 1 where id = '$($cr.R1.id)';", 'posted receipt amount'),
        @("delete from sales.customer_receipts where id = '$($cr.R1.id)';", 'receipt delete'),
        @("update sales.customer_receipt_allocations set amount = amount + 1 where receipt_id = '$($cr.R1.id)';", 'posted receipt allocation'),
        @("delete from sales.customer_receipt_allocations where receipt_id = '$($cr.R1.id)';", 'posted receipt allocation delete'),
        @("update sales.customer_refunds set reason = 'changed' where id = '$($cr.F1.id)';", 'posted refund reason'),
        @("update sales.customer_refund_allocations set amount = 1 where refund_id = '$($cr.F1.id)';", 'posted refund allocation'))
    foreach ($c in $checks) {
        $r = Invoke-Sql $c[0] -Database $crDb -AllowFailure
        Assert-True ($r.Code -ne 0) "$($c[1]) refused ($($r.Output))"
    }
    Assert-Equal ('{0}' -f (Format-InvNumber $cr.R1.amount)) (Format-CrScalarNumber (Get-CrScalar "select amount from sales.customer_receipts where id = '$($cr.R1.id)';")) 'amount unchanged'

    $p = Invoke-CrAs $cr.Admin GET "receipts/$($cr.R1.id)/print"
    Assert-Equal "200|$($cr.R1.number)|RT receipts $crTag|2" "$($p.Code)|$($p.Json.data.receipt.number)|$($p.Json.data.companyName)|$(@($p.Json.data.receipt.allocations).Count)" "receipt print data ($($p.Body))"
    $f = Invoke-CrAs $cr.Admin GET "refunds/$($cr.F1.id)/print"
    Assert-Equal "200|$($cr.F1.number)" "$($f.Code)|$($f.Json.data.refund.number)" 'refund print data'
    $d = New-CrDraft $cr.Admin 'receipts' (New-CrReceipt 100)
    Assert-InvError (Invoke-CrAs $cr.Admin GET "receipts/$($d.id)/print") 409 'sales.status_invalid' 'a draft has no print'
    $null = Invoke-CrAs $cr.Admin POST "receipts/$($d.id)/cancel" @{ rowVersion = $d.rowVersion }
}

Invoke-TestCase 'CR-10' 'Permissions on every endpoint, branch scope (404), cheque number masked in the list, export and audit; one journal per document (idempotent accounting events)' {
    $id = $cr.R1.id
    Assert-Equal 200 (Invoke-CrAs $cr.Viewer GET 'receipts').Code 'viewer lists receipts'
    Assert-Equal 200 (Invoke-CrAs $cr.Viewer GET 'refunds').Code 'viewer lists refunds'
    Assert-Equal 200 (Invoke-CrAs $cr.Viewer GET "receipts/$id").Code 'viewer opens a receipt'
    Assert-Equal 403 (Invoke-CrAs $cr.Viewer POST 'receipts' (New-CrReceipt 100)).Code 'viewer cannot create'
    Assert-Equal 403 (Invoke-CrAs $cr.Viewer GET 'receipts/export').Code 'export needs sales.receipt.export'
    Assert-Equal 403 (Invoke-CrAs $cr.Viewer GET "receipts/$id/print").Code 'print needs sales.receipt.print'
    Assert-Equal 403 (Invoke-CrAs $cr.Viewer POST "receipts/$id/post" @{ rowVersion = 1 }).Code 'post needs sales.receipt.post'
    foreach ($path in @('receipts', 'refunds', "receipts/$id", "form/open-debits?customerId=$($cr.C1)&unitId=$($cr.B1)", "form/open-credits?customerId=$($cr.C1)&unitId=$($cr.B1)")) {
        Assert-Equal 403 (Invoke-CrAs $cr.Outsider GET $path).Code "outsider: $path"
    }
    Assert-Equal 404 (Invoke-CrAs $cr.B2User GET "receipts/$id").Code 'a B1 receipt is not found for a B2 user'
    Assert-Equal 0 @((Invoke-CrAs $cr.B2User GET 'receipts').Json.data.items).Count 'B2 user lists no B1 receipts'
    Assert-Equal 403 (Invoke-CrAs $cr.B2User POST 'receipts' (New-CrReceipt 100)).Code 'B2 user cannot enter a B1 receipt'

    $q = Complete-CrDoc $cr.Admin 'receipts' (New-CrReceipt 750 @() @{ mode = 'Cheque'; chequeNumber = $crCheque; chequeDate = $cr.Today; reference = $null })
    $list = Invoke-CrAs $cr.Admin GET "receipts?search=$($q.number)"
    Assert-True ($list.Body -notlike "*$crCheque*") 'cheque number not in the list'
    $export = Invoke-CrAs $cr.Admin GET 'receipts/export'
    Assert-Equal 200 $export.Code 'export'
    Assert-True ($export.Body -notlike "*$crCheque*") 'cheque number not in the export'
    Wait-Until { (Get-CrOrgAuditCount 'sales.receipt.exported') -ge 1 } 30 'export audited'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($q.id)' and (coalesce(new_values::text, '') like '%$crCheque%' or coalesce(previous_values::text, '') like '%$crCheque%');" 'nexora_audit') 'cheque number masked in the audit'

    foreach ($doc in @($cr.R1, $cr.R2, $cr.F1, $q)) {
        Assert-Equal '1' (Get-CrEngineScalar "select count(*) from engine.journals where organization_id = '$($cr.Company)' and source_document_id = '$($doc.id)';") "one journal for $($doc.number)"
    }
}

if ($IncludeOutageTests) {
    $crEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'

    Invoke-TestCase 'CR-11' 'Outage: Engine stopped -> open items and credit status 503, a credit invoice save 503; a receipt posted before the stop is journalled after the restart' {
        $r = New-CrDraft $cr.Admin 'receipts' (New-CrReceipt 400)
        $stopped = $false
        try {
            Assert-Equal 200 (Invoke-CrPost $cr.Admin 'receipts' $r.id).Code 'receipt submitted'
            Wait-CrDoc 'receipts' $r.id { param($x) $x.status -eq 'Posted' } 'receipt numbered'
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Assert-Equal 503 (Invoke-CrAs $cr.Admin GET "form/open-debits?customerId=$($cr.C1)&unitId=$($cr.B1)").Code 'open debits unavailable'
            Assert-Equal 503 (Invoke-CrAs $cr.Admin GET "form/open-credits?customerId=$($cr.C1)&unitId=$($cr.B1)").Code 'open credits unavailable'
            Assert-Equal 503 (Invoke-CrAs $cr.Admin GET "form/credit-status?customerId=$($cr.C1)").Code 'credit status unavailable'
            Assert-Equal 503 (Save-CrInvoice $cr.Admin (Get-CrTag) $cr.C1 'Credit').Code 'credit invoice save unavailable'
            $script:engineService = Start-TestService 'engine' $crEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $crEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
        Wait-CrDoc 'receipts' $r.id { param($x) $x.accountingStatus -eq 'Posted' } 'receipt journalled after the restart' 180
        Assert-Equal '1' (Get-CrEngineScalar "select count(*) from engine.journals where organization_id = '$($cr.Company)' and source_document_id = '$($r.id)';") 'one journal'
    }
}
