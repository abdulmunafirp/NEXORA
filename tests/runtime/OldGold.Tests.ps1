<#
.SYNOPSIS
    Old-gold purchase and exchange runtime tests (Phase 4, C14a and C14b). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    OG-00..OG-06, OG-08..OG-17, OG-19, OG-20 (+ OG-07 and OG-18 with -IncludeOutageTests) (OldGoldExchange.md s6, Phase4_C14_Task_Plan.md S6 and S9): schema and set-up;
    OG-1 MetalCredit exact to the paisa and the milligram (number OG/.., the lot, the customer metal ledger, journal Dr stock / Cr
    payable); PayOut by cash and by bank, a walk-in PayOut, a walk-in MetalCredit refused; validation (registered seller, line rules,
    metal mixed, deduction below the setting with and without override, rate.missing, another customer's order); KYC and the cash
    payout limit with the isolated refusal audit; approval and rejection through Workflow sales.old-gold; immutability by direct SQL
    and gapless numbers with a failed posting rolled back and replayed; with -IncludeOutageTests Inventory and the Accounting Engine
    stopped and Inventory's refusal answered through the dev harness with Retry stock; the old-gold lot issued to a karigar (MI/..);
    OG-09 branch scope, OG-10 the cash payout limit across branches, OG-11 average cost against the price paid with stock = GL.
    C14b: OG-12 schema, invoice mappings and EX-1 (old gold applied on an invoice, gain 3.30); OG-13 EX-2 capped at the lines' fine, the
    invoice rules and two invoices on one balance at the same moment; OG-14 a cash return (OGR/..) with the payout limit and a loss; OG-15 a
    gold return given out of stock by Inventory (CustomerMetalIssue CMI/..) at the pool average; OG-16 the ledger rule, GL 2141 = carried
    values (check C) and immutability; OG-17 permissions and scope; G3-C14b follow-up: OG-19 the cash payout
    limit with purchases and cash returns together across branches, OG-20 old gold on an invoice made from an order; with
    -IncludeOutageTests OG-18 Inventory's refusal and Retry stock (the failed leg listed in check K's source), the Engine stopped.

    One company with branches B1 / B2 runs the whole story, so the tests run in order. Company settings changed by a test are put
    back in its finally block. Mobile numbers and KYC numbers are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$ogTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$og = @{}
$ogApi = "$GatewayUrl/api/v1/sales/old-gold"
$ogDb = 'nexora_sales'
$ogEngineDb = 'nexora_acct_engine'
$ogHarness = "$SampleUrl/api/v1/dev/accounting-events"
$ogNow = (Get-Date).ToUniversalTime()
$ogFyStart = if ($ogNow.Month -ge 4) { $ogNow.Year } else { $ogNow.Year - 1 }
$ogFy = '{0:00}-{1:00}' -f ($ogFyStart % 100), (($ogFyStart + 1) % 100)
$ogKeys = 'sales.oldgold.create,sales.oldgold.export,sales.oldgold.override,sales.oldgold.post,sales.oldgold.print,sales.oldgold.return,sales.oldgold.view'
$ogMobile = '97' + ('{0:D8}' -f (Get-Random -Minimum 10000000 -Maximum 99999999))

function Get-OgScalar([string] $Sql) { Get-SqlScalar $Sql $ogDb }

function Get-OgEngineScalar([string] $Sql) { Get-SqlScalar $Sql $ogEngineDb }

function Invoke-OgAs($User, [string] $Method, [string] $Path, $Body = $null) {
    $url = if (-not $Path) { $ogApi } elseif ($Path.StartsWith('?')) { "$ogApi$Path" } else { "$ogApi/$Path" }
    Invoke-InvAs $User $Method $url $Body
}

function Format-OgMoney($Value) { ([decimal]$Value).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

function Format-OgWeight($Value) { ([decimal]$Value).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture) }

function Format-OgNumber([int] $Sequence) { 'OG/{0}/{1:0000}' -f $ogFy, $Sequence }

# A valid GSTIN of the state for this run (check digit computed; never printed).
function New-OgGstin([string] $State, [int] $N) {
    $letters = ($ogTag.ToUpper() -replace '[^A-Z]', '') + 'STUVWXYZ'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (6000 + $N * 37))E"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function Get-OgAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($og.Company)' and code = '$Code';" 'nexora_acct_config' }

function Get-OgAuditCount([string] $Id, [string] $Action) { [int](Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$Id' and action = '$Action';" 'nexora_audit') }

function Get-OgOrgAuditCount([string] $Action) { [int](Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($og.Company)' and action = '$Action';" 'nexora_audit') }

# An old-gold line: OLDGOLD 22K by default; $Values replaces fields.
function New-OgLine([decimal] $Gross, [hashtable] $Values = @{}) {
    $line = [ordered]@{ categoryId = $og.OLDGOLD; purityId = $null; description = 'RT old chain'; pieces = 1; grossWeight = $Gross; lessWeight = 0; testedPurityPercent = $null; deductionPercent = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

# A receipt body of B1 into the showroom: $Customer $null = walk-in; PayOut by $Mode (Cash / Card / Upi / BankTransfer / Cheque) or MetalCredit.
function New-OgReceipt($Customer, [string] $Settlement, $Lines, [string] $Mode = 'Cash', [hashtable] $Values = @{}) {
    $payOut = $Settlement -eq 'PayOut'
    $account = if (-not $payOut) { $null } elseif ($Mode -eq 'Cash') { $og.Cash } else { $og.Bank }
    $body = [ordered]@{ unitId = $og.B1; customerId = $Customer; walkInName = $(if ($Customer) { $null } else { "RT seller $ogTag" }); walkInMobile = $(if ($Customer) { $null } else { $ogMobile })
        settlement = $Settlement; orderId = $null; locationId = $og.Showroom; paymentMode = $(if ($payOut) { $Mode } else { $null }); bankAccountId = $account; paymentReference = $null
        note = 'RT old gold'; lines = @($Lines) }
    foreach ($k in $Values.Keys) { $body[$k] = $Values[$k] }
    $body
}

function Get-OgReceipt([string] $Id, $User = $null) {
    if (-not $User) { $User = $og.Admin }
    $r = Invoke-OgAs $User GET $Id
    Assert-Equal 200 $r.Code "old-gold receipt $Id ($($r.Body))"
    $r.Json.data
}

function Get-OgPreview($Body, $ReceiptId = $null) {
    $p = Invoke-OgAs $og.Admin POST 'preview' @{ receipt = $Body; receiptId = $ReceiptId }
    Assert-Equal 200 $p.Code "old-gold preview ($($p.Body))"
    $p.Json.data
}

function New-OgDraft($User, $Body) {
    $r = Invoke-OgAs $User POST '' $Body
    Assert-Equal 201 $r.Code "old-gold draft ($($r.Body))"
    $r.Json.data
}

function Invoke-OgPost($User, [string] $Id) { Invoke-OgAs $User POST "$Id/post" @{ rowVersion = (Get-OgReceipt $Id).rowVersion } }

# The save or (when the save passes) the posting of a receipt that must be refused.
function Invoke-OgRefused($User, $Body) {
    $created = Invoke-OgAs $User POST '' $Body
    if ($created.Code -ne 201) { return $created }
    $post = Invoke-OgAs $User POST "$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    $current = Get-OgReceipt $created.Json.data.id
    if ($current.status -eq 'Draft') { $null = Invoke-OgAs $User POST "$($current.id)/cancel" @{ rowVersion = $current.rowVersion } }
    $post
}

# Its own loop: a scriptblock handed to Wait-Until would see Wait-Until's $Condition (dynamic scope) and call itself.
function Wait-OgReceipt([string] $Id, [scriptblock] $Test, [string] $What, [int] $Seconds = 120) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Test (Get-OgReceipt $Id)) { return }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $Seconds s waiting for $What"
}

# Draft, post (Workflow approves at once without a rule) and wait until numbered, in stock and journalled; returns the receipt.
function Complete-OgReceipt($User, $Body) {
    $d = New-OgDraft $User $Body
    $p = Invoke-OgPost $User $d.id
    Assert-Equal 200 $p.Code "old-gold receipt submitted ($($p.Body))"
    Wait-OgReceipt $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Received' -and $x.accountingStatus -eq 'Posted' } 'receipt posted, received and journalled'
    Get-OgReceipt $d.id
}

# Stock Dr | payable Cr | bank + cash Cr | lines of the receipt's journal.
function Get-OgJournal([string] $ReceiptId) {
    $money = "'$($og.BankLedger)','$($og.CashLedger)'"
    Get-OgEngineScalar ("select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($og.Stock)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($og.Payable)'), 0)::numeric(19,2)" +
        "||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id in ($money)), 0)::numeric(19,2)||'|'||count(*) from engine.journal_lines l join engine.journals j on j.id = l.journal_id " +
        "where j.organization_id = '$($og.Company)' and j.source_module = 'Sales' and j.source_document_id::text = '$ReceiptId';")
}

# The next value of the OG sequence of the company.
function Get-OgNextNumber { [int](Get-OgScalar "select coalesce(max(next_value), 1) from sales.document_sequences where organization_id = '$($og.Company)' and document_type = 'OldGoldReceipt';") }

# Fine | value of the company's gold cost pool (average valuation).
function Get-OgPool { Get-InvScalar "select coalesce(max(fine_weight), 0)::numeric(14,3)||'|'||coalesce(max(value), 0)::numeric(19,2) from inventory.metal_cost_pools where organization_id = '$($og.Company)' and metal_id = '$($og.XAU)';" }

function Set-OgRule([string] $Type) {
    $rule = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = $Type; name = "RT $Type $ogTag"; organizationUnitId = $null; amountFrom = 1; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $og.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule $Type ($($rule.Body))"
    $rule.Json.data.id
}

function Remove-OgRule([string] $Id) {
    $current = Invoke-InvAs $og.Admin GET "$GatewayUrl/api/v1/workflow/rules/$Id"
    $null = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/workflow/rules/$Id/deactivate" @{ rowVersion = $current.Json.data.rowVersion }
}

function Invoke-OgDecision($User, [string] $Id, [string] $Decision) {
    $sql = "select id from workflow.approval_instances where transaction_id = '$Id' and status = 'Pending' order by created_at desc limit 1;"
    Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 60 "approval instance of $Id"
    $instance = Get-SqlScalar $sql 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

# A setting changed and seen by Sales (its settings are cached): waits until the preview shows the effect.
function Set-OgSetting([string] $Key, $Value) {
    $r = Set-InvSetting $og.Admin $Key $Value
    Assert-True ($r.Code -in 200, 201, 204, 404) "setting $Key ($($r.Body))"
}

$og += New-InvCompany "RT-OG-$ogTag" "RT old gold $ogTag" @('B1', 'B2')

Write-Host "`n[OG] Old-gold purchase and exchange" -ForegroundColor Cyan

Invoke-TestCase 'OG-00' 'Schema and set-up: receipt / line / balance / ledger tables, checks, guard triggers, grants; sales.oldgold.* keys, four settings, menu Old gold; catalogue 21 events with OLD_GOLD_RECEIVED; Inventory OldGoldReceipt documents and movements; template JEWELLERY-RETAIL-IND-AS v2; company, masters, board rate, customers, KYC, accounts, mappings, users' {
    Assert-Equal 200 (Invoke-Api GET "$SalesUrl/health/ready" -NoAuth).Code 'Sales readiness'
    # C14b adds old_gold_return_lines and old_gold_returns (their own checks in OG-12).
    Assert-Equal 'customer_metal_balances,customer_metal_ledger,old_gold_receipt_lines,old_gold_receipts,old_gold_return_lines,old_gold_returns' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'sales' and (table_name like 'old_gold%' or table_name like 'customer_metal%') order by table_name;" -Scalar -Database $ogDb) -join ',') 'old-gold tables'
    Assert-Equal '4' (Get-OgScalar "select count(*) from pg_trigger where tgname in ('old_gold_receipts_guard','old_gold_receipt_lines_guard','customer_metal_balances_guard','customer_metal_ledger_guard') and not tgisinternal;") 'guard triggers'
    Assert-True ([int](Get-OgScalar "select count(*) from pg_constraint c join pg_class t on t.oid = c.conrelid where (t.relname like 'old_gold%' or t.relname like 'customer_metal%') and c.contype = 'c';") -ge 10) 'check constraints'
    Assert-Equal '1|1|1' (Get-OgScalar "select (select count(*) from pg_constraint where conname = 'ck_sales_accounting_events_owner' and pg_get_constraintdef(oid) like '%old_gold_receipt_id%')||'|'||(select count(*) from pg_indexes where indexname = 'ux_customer_metal_balances_key')||'|'||(select count(*) from pg_indexes where indexname = 'ux_old_gold_receipts_number');") 'accounting events owned by a receipt; one balance per key; unique numbers'
    Assert-Equal 'false|true|false|false|true' (Get-OgScalar "select has_table_privilege('nexora_sales_app','sales.old_gold_receipts','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.old_gold_receipt_lines','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.customer_metal_ledger','UPDATE')||'|'||has_table_privilege('nexora_sales_app','sales.customer_metal_balances','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.customer_metal_ledger','INSERT');") 'runtime grants (receipts never deleted, draft lines replaced, ledger append-only)'
    Assert-Equal '1|1' (Get-InvScalar "select (select count(*) from pg_constraint where conname = 'ck_stock_documents_type' and pg_get_constraintdef(oid) like '%OldGoldReceipt%')||'|'||(select count(*) from pg_constraint where conname = 'ck_stock_movements_type' and pg_get_constraintdef(oid) like '%OldGoldReceipt%');") 'Inventory document and movement type OldGoldReceipt'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'sales.oldgold.%' and owner_service = 'nexora-sales' and active;" 'nexora_useradmin') -eq $ogKeys } 60 'seven sales.oldgold.* permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-sales' and key in ('numbering.old-gold.format','numbering.old-gold-return.format','sales.old-gold.deduction-percent','sales.old-gold.cash-payout-limit') and active;" 'nexora_config') -eq '4' } 60 'four C14a settings registered'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-inventory' and key = 'numbering.stock-old-gold.format' and active;" 'nexora_config') -eq '1' } 60 'Inventory OGS numbering setting'
    Assert-Equal 'Sales|Old gold|/sales/old-gold|sales.oldgold.view|GoldOutlined|50' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route||'|'||coalesce(i.permission_key,'')||'|'||i.icon||'|'||i.sort_order from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'sales.old-gold';" 'nexora_useradmin') 'menu Sales -> Old gold'
    Assert-Equal '21' (Get-SqlScalar "select count(*) from acctcfg.accounting_event_definitions where active;" 'nexora_acct_config') 'catalogue of 21 accounting events'
    Assert-Equal '1|1' (Get-SqlScalar "select (select count(*) from acctcfg.accounting_event_definitions where code = 'OLD_GOLD_RECEIVED' and active)||'|'||(select count(*) from acctcfg.accounting_event_definitions where code = 'OLD_GOLD_BALANCE_RETURNED' and active);" 'nexora_acct_config') 'the two old-gold events'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.mapping_set_templates where code = 'JEWELLERY-RETAIL-IND-AS' and version = 2;" 'nexora_acct_config') -eq '1' } 60 'template v2 loaded'
    Assert-Equal '28|17|108|19' (Get-SqlScalar "select (select count(*) from acctcfg.mapping_set_template_accounts a where a.template_id = t.id)||'|'||(select count(*) from acctcfg.mapping_set_template_accounts a where a.template_id = t.id and a.is_new)||'|'||(select count(*) from acctcfg.mapping_set_template_rules r where r.template_id = t.id)||'|'||(select count(distinct r.event_code) from acctcfg.mapping_set_template_rules r where r.template_id = t.id) from acctcfg.mapping_set_templates t where t.code = 'JEWELLERY-RETAIL-IND-AS' and t.version = 2;" 'nexora_acct_config') 'template v2: 28 accounts (17 new), 108 rules over 19 events'
    Wait-Until { (Get-OgScalar "select count(*) from sales.organizations where id in ('$($og.Company)','$($og.B1)','$($og.B2)');") -eq '3' } 60 'units known to Sales'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($og.Company)','$($og.B1)','$($og.B2)');") -eq '3' } 60 'units known to Inventory'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.bank.view', 'accounts.bank.configure',
        'accounts.event.view', 'accounts.event.configure', 'workflow.rule.view', 'workflow.rule.configure', 'inventory.master.view', 'inventory.master.configure', 'inventory.rate.view',
        'inventory.rate.configure', 'accounts.tax.view', 'accounts.tax.configure', 'inventory.stock.view', 'inventory.receipt.create', 'inventory.cost.view', 'config.setting.view', 'config.setting.configure', 'parties.kyc.view',
        'parties.kyc.edit', 'sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm', 'purchasing.jobwork.view', 'purchasing.jobwork.create',
        'purchasing.jobwork.issue', 'purchasing.metal.view')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit'))
    $og.Admin = New-InvUser $ogTag $og.Company 'admin' ($setup + $parties + @($ogKeys -split ','))
    $og.Clerk = New-InvUser $ogTag $og.Company 'clerk' @('sales.oldgold.view', 'sales.oldgold.create', 'sales.oldgold.post')
    $og.Viewer = New-InvUser $ogTag $og.Company 'viewer' @('sales.oldgold.view')
    $og.Outsider = New-InvUser $ogTag $og.Company 'outsider' @('sales.order.view')
    $og.Approver = New-InvUser $ogTag $og.Company 'approver' @('sales.oldgold.view', 'workflow.approval.view', 'workflow.approval.decide')
    $og.B2User = New-InvUser $ogTag $og.Company 'branch2' @('sales.oldgold.view', 'sales.oldgold.create', 'sales.oldgold.post')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($og.B2User.Id)/data-scopes?organizationId=$($og.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $og.B2; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B2 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$ogFyStart"; startDate = "$ogFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $og.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }
    Assert-Equal 200 (Invoke-InvAs $og.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($c in 'OLDGOLD', 'BULLION', 'NECKLACE', 'CHAIN') { $og[$c] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($og.Company)' and code = '$c';" }
    $og.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($og.Company)' and code = 'XAU';"
    $og.P22 = Get-InvScalar "select p.id from inventory.purities p where p.metal_id = '$($og.XAU)' and p.code = '22K';"
    $og.P24 = Get-InvScalar "select p.id from inventory.purities p where p.metal_id = '$($og.XAU)' and p.code = '24K';"
    $og.SilverCategory = Get-InvScalar "select c.id from inventory.item_categories c join inventory.metals m on m.id = c.metal_id where c.organization_id = '$($og.Company)' and c.kind = 'Metal' and m.code <> 'XAU' limit 1;"
    Assert-True ([bool]$og.OLDGOLD -and [bool]$og.P24) 'OLDGOLD category and 24K purity from the template'
    Assert-Equal 'Metal|22K|99.9|true' (Get-InvScalar "select c.kind||'|'||p.code||'|'||(select b.purity_percent::numeric(7,1) from inventory.purities b where b.id = '$($og.P24)')||'|'||(select b.is_rate_basis from inventory.purities b where b.id = '$($og.P24)') from inventory.item_categories c join inventory.purities p on p.id = c.purity_id where c.id = '$($og.OLDGOLD)';") 'OLDGOLD of kind Metal at 22K; 24K is the 99.9 % rate basis'

    foreach ($w in @(@('B1', 'Showroom', 'SR'), @('B1', 'Melting', 'ML'), @('B2', 'Showroom', 'S2'))) {
        $wh = Invoke-InvAs $og.Admin POST "$InvApi/warehouses" @{ unitId = $og[$w[0]]; code = "$($w[2])$ogTag"; name = "RT old gold $($w[0]) $($w[1])" }
        Assert-Equal 201 $wh.Code "warehouse $($w[0]) $($w[1]) ($($wh.Body))"
        $l = Invoke-InvAs $og.Admin POST "$InvApi/locations" @{ warehouseId = $wh.Json.data.id; code = $w[2]; name = "RT $($w[1]) $($w[0])"; type = $w[1]; partyId = $null }
        Assert-Equal 201 $l.Code "location $($w[0]) $($w[1]) ($($l.Body))"
        $og["$($w[0])$($w[1])"] = $l.Json.data.id
    }
    $og.Showroom = $og.B1Showroom
    # The Custom order of OG-1 needs a taxable category (GST 3 %).
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $og.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $gst3 = @((Invoke-InvAs $og.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST3')[0].id
    $reg = Invoke-InvAs $og.Admin POST "$tax/registrations" @{ unitId = $og.Company; gstin = (New-OgGstin '32' 2); registrationType = 'Regular'; legalName = "RT old gold $ogTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $reg.Code "registration ($($reg.Body))"
    Wait-Until {
        $c = @((Invoke-InvAs $og.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq 'NECKLACE')[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $gst3; sortOrder = $c.sortOrder }
        (Invoke-InvAs $og.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200
    } 30 'NECKLACE taxed at GST 3 %'
    $rate = Invoke-InvAs $og.Admin POST "$InvApi/board-rates" @{ metalId = $og.XAU; effectiveAt = $null; entries = @(@{ purityId = $og.P24; ratePerGram = 14462 }); note = 'RT OG 14462' }
    Assert-Equal 201 $rate.Code "board rate 24K 14462 ($($rate.Body))"

    foreach ($a in @(@('Stock', '1131'), @('BankLedger', '1112'), @('CashLedger', '1111'), @('Payable', '2141'), @('Receivable', '1121'), @('WithKarigar', '1141'), @('SupplierPayable', '2111'))) {
        $og[$a[0]] = Get-OgAccount $a[1]
        Assert-True ([bool]$og[$a[0]]) "standard chart account $($a[1])"
    }
    foreach ($key in @('C1', 'C2')) {
        $r = New-RtParty $og.Admin @{ partyType = 'Customer'; creditDays = 0; receivableAccountId = $og.Receivable; code = "$key-$ogTag"; name = "RT seller $key $ogTag"; registrationType = 'Consumer' }
        Assert-Equal 201 $r.Code "customer $key ($($r.Body))"
        $og[$key] = $r.Json.data.id
    }
    $walkIn = Invoke-RtPartyApi $og.Admin POST "$GatewayUrl/api/v1/parties/walk-in" @{ unitId = $null; receivableAccountId = $og.Receivable }
    Assert-Equal 201 $walkIn.Code "walk-in customer ($($walkIn.Body))"
    $og.WalkIn = $walkIn.Json.data.id
    $types = @{}
    foreach ($t in (Invoke-RtPartyApi $og.Admin GET "$GatewayUrl/api/v1/parties/form-options").Json.data.kycTypes) { $types[$t.code] = $t.id }
    $k = Invoke-RtPartyApi $og.Admin POST "$GatewayUrl/api/v1/parties/$($og.C1)/kyc" @{ kycTypeId = $types['AADHAAR']; number = '345678901234'; documentId = $null }
    Assert-Equal 201 $k.Code "KYC of C1 recorded ($($k.Body))"
    Assert-Equal 200 (Invoke-RtPartyApi $og.Admin POST "$GatewayUrl/api/v1/parties/$($og.C1)/kyc/$($k.Json.data.id)/verify").Code 'KYC of C1 verified'

    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $og.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $og.BankLedger; name = "RT bank $ogTag"; bankName = 'RT Bank'; accountNumber = '007788001122'; routingCode = 'RTBK0007788' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $og.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $og.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $og.CashLedger; name = "RT cash $ogTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $og.Cash = $cash.Json.data.id
    $rules = @(@('OLD_GOLD_RECEIVED', 'MetalReceived', 'Dr', $og.Stock), @('OLD_GOLD_RECEIVED', 'PaidOut', 'Cr', 'BankAccount'), @('OLD_GOLD_RECEIVED', 'CustomerMetalPayable', 'Cr', $og.Payable),
        @('JOBWORK_METAL_ISSUED', 'MetalIssued', 'Dr', $og.WithKarigar), @('JOBWORK_METAL_ISSUED', 'MetalIssued', 'Cr', $og.Stock))
    foreach ($rule in $rules) {
        $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Role'; accountRole = $rule[3] }
        if ($rule[3] -ne 'BankAccount') { $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $rule[3] } }
        $r = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[2]) ($($r.Body))"
    }
    Wait-Until { (Invoke-OgAs $og.Admin GET "form?unitId=$($og.B1)").Code -eq 200 } 60 'old-gold form of B1'
    $og.Today = "$((Invoke-InvAs $og.Admin GET "$GatewayUrl/api/v1/sales/form/options").Json.data.today)".Substring(0, 10)
}

Invoke-TestCase 'OG-01' 'OG-1 MetalCredit (s1.5): C1 linked to its Custom order, OLDGOLD 22K gross 20.000 less 0.500 tested 91.60 % deduction 1 % at 24K 14,462 -> fine rate 14,476.48, net 19.500, fine 17.862, credited 17.683, value 2,55,987.60 exact; OG/yy-yy/0001; lot 19.500 g at 91.60 % fine 17.862 in the average gold pool (+17.862 g / +2,55,987.60) (OGS document, movement OldGoldReceipt); ledger credit 17.683 g carried 2,55,987.60; journal Dr stock / Cr old gold payable; form, list and detail' {
    $promised = [DateTime]::ParseExact($og.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(30).ToString('yyyy-MM-dd')
    $line = [ordered]@{ id = $null; description = 'RT necklace'; categoryId = $og.NECKLACE; purityId = $null; estGrossWeight = 30; estNetWeight = 30; pieces = 1; makingValue = $null; wastagePercent = $null
        stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    $order = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/sales/orders" ([ordered]@{ unitId = $og.B1; customerId = $og.C1; orderType = 'Custom'; bookingDate = $og.Today; promisedDate = $promised
            karigarId = $null; rateOption = 'Unfixed'; note = 'RT OG order'; lines = @($line) })
    Assert-Equal 201 $order.Code "custom order draft ($($order.Body))"
    $confirmed = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/sales/orders/$($order.Json.data.id)/confirm" @{ rowVersion = $order.Json.data.rowVersion; advance = $null }
    Assert-Equal 200 $confirmed.Code "custom order confirmed ($($confirmed.Body))"
    $og.Order = $confirmed.Json.data

    $form = (Invoke-OgAs $og.Admin GET "form?unitId=$($og.B1)&customerId=$($og.C1)").Json.data
    Assert-True (@($form.orders | Where-Object id -eq $og.Order.id).Count -eq 1) 'the customer''s open Custom order offered'
    Assert-True (@($form.locations | Where-Object id -eq $og.Showroom).Count -eq 1 -and @($form.locations | Where-Object id -eq $og.B1Melting).Count -eq 0 -and @($form.locations | Where-Object id -eq $og.B2Showroom).Count -eq 0) 'receiving locations: the B1 showroom, not melting, not B2'
    Assert-True (@($form.categories | Where-Object id -eq $og.OLDGOLD).Count -eq 1 -and @($form.categories | Where-Object id -eq $og.NECKLACE).Count -eq 0) 'metal categories only'
    Assert-Equal '0|True|True' "$(Format-InvNumber $form.defaultDeductionPercent)|$($form.canOverrideDeduction)|$($form.hasWalkIn)" 'default deduction 0, override allowed, walk-in present'

    $body = New-OgReceipt $og.C1 'MetalCredit' @((New-OgLine 20 @{ lessWeight = 0.5; testedPurityPercent = 91.6; deductionPercent = 1; purityId = $og.P22 })) -Values @{ orderId = $og.Order.id }
    $p = Get-OgPreview $body
    Assert-Equal 'XAU|24K|14462.00|14476.48|19.500|17.862|17.683|255987.60|False' "$($p.metalCode)|$($p.basisPurityCode)|$(Format-OgMoney $p.basisRate)|$(Format-OgMoney $p.fineRate)|$(Format-OgWeight $p.netWeight)|$(Format-OgWeight $p.fineWeight)|$(Format-OgWeight $p.creditedFineWeight)|$(Format-OgMoney $p.totalValue)|$($p.kycRequired)" 'preview of OG-1 exact (C1 has verified KYC: no KYC asked at Post)'
    $poolBefore = (Get-OgPool).Split('|')
    $r = Complete-OgReceipt $og.Admin $body
    $og.R1 = $r
    Assert-Equal "$(Format-OgNumber 1)|Posted|MetalCredit|$($og.Order.number)|17.862|17.683|255987.60" "$($r.number)|$($r.status)|$($r.settlement)|$($r.orderNumber)|$(Format-OgWeight $r.fineWeight)|$(Format-OgWeight $r.creditedFineWeight)|$(Format-OgMoney $r.totalValue)" 'OG-1 posted'
    $l = $r.lines[0]
    Assert-Equal '19.500|91.6|17.862|1|17.683|14476.48|255987.60' "$(Format-OgWeight $l.netWeight)|$(Format-InvNumber $l.testedPurityPercent)|$(Format-OgWeight $l.fineWeight)|$(Format-InvNumber $l.deductionPercent)|$(Format-OgWeight $l.creditedFineWeight)|$(Format-OgMoney $l.fineRate)|$(Format-OgMoney $l.value)" 'line figures'
    Assert-True ([bool]$l.lotId -and [bool]$l.lotNumber) 'the lot stored on the line'
    Assert-Equal "OldGoldReceipt|Posted|OGS/$ogFy/0001" (Get-InvScalar "select document_type||'|'||status||'|'||number from inventory.stock_documents where source_document_id = '$($r.id)';") 'Inventory OldGoldReceipt document OGS/..'
    Assert-Equal "$($og.OLDGOLD)|19.500|91.6000|17.862|Average|$($og.Showroom)" (Get-InvScalar "select category_id||'|'||gross_weight::numeric(12,3)||'|'||purity_percent::numeric(9,4)||'|'||fine_weight::numeric(12,3)||'|'||valuation||'|'||location_id from inventory.stock_lots where id = '$($l.lotId)';") 'lot: 19.500 g at 91.60 %, fine 17.862, average valuation, in the showroom'
    $poolAfter = (Get-OgPool).Split('|')
    Assert-Equal '17.862|255987.60' "$(Format-OgWeight ([decimal]$poolAfter[0] - [decimal]$poolBefore[0]))|$(Format-OgMoney ([decimal]$poolAfter[1] - [decimal]$poolBefore[1]))" 'the gold pool grows by the lot: fine 17.862 at the receipt value 2,55,987.60'
    Assert-Equal '1' (Get-InvScalar "select count(*) from inventory.stock_movements m join inventory.stock_documents d on d.id = m.document_id where d.source_document_id = '$($r.id)' and m.movement_type = 'OldGoldReceipt';") 'movement OldGoldReceipt'
    Assert-Equal '17.683|255987.60' (Get-OgScalar "select fine_weight::numeric(14,3)||'|'||carried_value::numeric(19,2) from sales.customer_metal_balances where organization_id = '$($og.Company)' and unit_id = '$($og.B1)' and customer_id = '$($og.C1)' and metal_id = '$($og.XAU)';") 'C1 / B1 / gold balance credited'
    Assert-Equal "OldGoldReceipt|$($r.number)|17.683|255987.60|17.683" "$($r.ledger[0].sourceType)|$($r.ledger[0].sourceNumber)|$(Format-OgWeight $r.ledger[0].fineWeight)|$(Format-OgMoney $r.ledger[0].carriedValue)|$(Format-OgWeight $r.ledger[0].balanceFineAfter)" 'ledger row on the receipt'
    Assert-Equal '255987.60|255987.60|0.00|2' (Get-OgJournal $r.id) 'journal Dr stock / Cr old gold payable 2,55,987.60'
    Wait-Until { (Get-OgAuditCount $r.id 'sales.old-gold.posted') -ge 1 } 30 'posting audited'

    $list = Invoke-OgAs $og.Admin GET "?search=$([uri]::EscapeDataString($r.number))"
    Assert-Equal "200|1|$($r.number)|MetalCredit|Received" "$($list.Code)|$($list.Json.data.totalCount)|$($list.Json.data.items[0].number)|$($list.Json.data.items[0].settlement)|$($list.Json.data.items[0].stockStatus)" 'list by number'
    $balances = Invoke-OgAs $og.Admin GET "balances?customerId=$($og.C1)"
    Assert-Equal '200|17.683|255987.60' "$($balances.Code)|$(Format-OgWeight $balances.Json.data.items[0].fineWeight)|$(Format-OgMoney $balances.Json.data.items[0].carriedValue)" 'metal balance listed'
    $ledger = Invoke-OgAs $og.Admin GET "balances/$($balances.Json.data.items[0].id)/ledger"
    Assert-Equal "200|1|$($r.number)" "$($ledger.Code)|$(@($ledger.Json.data.rows).Count)|$($ledger.Json.data.rows[0].sourceNumber)" 'balance ledger'
}

Invoke-TestCase 'OG-02' 'PayOut: C2 by cash (journal Cr the cash account, no ledger row) and by bank transfer (Cr the bank account); a walk-in PayOut with name and mobile; a walk-in MetalCredit 400 walk_in_credit; a walk-in without mobile 400 walk_in_details; the account rule (cash from a bank account 400 account_invalid); MetalCredit with an account 400' {
    $cash = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 0.5)) 'Cash')
    $v = [decimal]$cash.totalValue
    Assert-Equal "$(Format-OgMoney $v)|0.00|$(Format-OgMoney $v)|2" (Get-OgJournal $cash.id) 'cash payout: Dr stock / Cr the cash account'
    Assert-Equal "$(Format-OgMoney $v)" (Get-OgEngineScalar "select coalesce(sum(l.credit), 0)::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id::text = '$($cash.id)' and l.ledger_account_id = '$($og.CashLedger)';") 'credited to the cash ledger'
    Assert-Equal '0|0' "$(@($cash.ledger).Count)|$(Get-OgScalar "select count(*) from sales.customer_metal_ledger where source_id = '$($cash.id)';")" 'no ledger row for a payout'
    Assert-True ($v -gt 0 -and $v -lt 10000) "small cash payout under the default limit ($v)"

    $bank = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 4 @{ testedPurityPercent = 75 })) 'BankTransfer')
    Assert-Equal "$(Format-OgMoney $bank.totalValue)" (Get-OgEngineScalar "select coalesce(sum(l.credit), 0)::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id::text = '$($bank.id)' and l.ledger_account_id = '$($og.BankLedger)';") 'bank payout credited to the bank ledger'
    Assert-Equal '3.000|75' "$(Format-OgWeight $bank.fineWeight)|$(Format-InvNumber $bank.lines[0].testedPurityPercent)" 'tested 75 % -> fine 3.000'

    $walk = Complete-OgReceipt $og.Admin (New-OgReceipt $null 'PayOut' @((New-OgLine 0.4)) 'Upi')
    Assert-Equal "True|RT seller $ogTag|$($og.WalkIn)" "$($walk.isWalkIn)|$($walk.walkInName)|$($walk.customerId)" 'walk-in booked to the branch''s walk-in customer'
    $og.WalkReceipt = $walk
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $null 'MetalCredit' @((New-OgLine 1)))) 400 'sales.old_gold.walk_in_credit' 'walk-in MetalCredit'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $null 'PayOut' @((New-OgLine 1)) 'Cash' @{ walkInMobile = $null })) 400 'sales.old_gold.walk_in_details' 'walk-in without mobile'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Cash' @{ bankAccountId = $og.Bank })) 400 'sales.old_gold.account_invalid' 'cash from a bank account'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card' @{ bankAccountId = $og.Cash })) 400 'sales.old_gold.account_invalid' 'card from a cash account'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'MetalCredit' @((New-OgLine 1)) 'Cash' @{ paymentMode = 'Cash'; bankAccountId = $og.Cash })) 400 'sales.old_gold.account_invalid' 'MetalCredit with a payment'
}

Invoke-TestCase 'OG-03' 'Validation: a registered seller 400 customer_invalid; line rules (no line, gross 0, less >= gross, purity 0 / above 100, deduction above 30, a jewellery category, purity of another metal) 400 line_invalid; metal mixed 400; location of B2 / melting 400; deduction below the setting 403 without override, recorded and audited with it; rate.missing 422; the order of another customer / with PayOut 400 order_invalid; draft update and cancel; stale row version 409' {
    $reg = New-RtParty $og.Admin @{ partyType = 'Customer'; creditDays = 0; receivableAccountId = $og.Receivable; code = "UR-$ogTag"; name = "RT unregistered $ogTag"; registrationType = 'Unregistered'; stateCode = '32' }
    Assert-Equal 201 $reg.Code "unregistered customer ($($reg.Body))"
    Assert-Equal 200 (Invoke-OgAs $og.Admin POST 'preview' @{ receipt = (New-OgReceipt $reg.Json.data.id 'PayOut' @((New-OgLine 1)) 'Card'); receiptId = $null }).Code 'an unregistered person may sell old gold'
    $dealer = New-RtParty $og.Admin @{ partyType = 'Customer'; creditDays = 0; receivableAccountId = $og.Receivable; code = "RG-$ogTag"; name = "RT dealer $ogTag"; registrationType = 'Registered'; gstin = (New-OgGstin '32' 1); stateCode = '32'
        addresses = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 2'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' }) }
    Assert-Equal 201 $dealer.Code "registered dealer ($($dealer.Body))"
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $dealer.Json.data.id 'PayOut' @((New-OgLine 1)) 'Card')) 400 'sales.old_gold.customer_invalid' 'a registered dealer issues a bill'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.Outsider.Id 'PayOut' @((New-OgLine 1)) 'Card')) 400 'sales.old_gold.customer_invalid' 'not a customer of the company'

    $bad = @(
        @(@(), 'no line'), @(@((New-OgLine 0)), 'gross 0'), @(@((New-OgLine 2 @{ lessWeight = 2 })), 'less = gross'), @(@((New-OgLine 2 @{ testedPurityPercent = 0 })), 'purity 0'),
        @(@((New-OgLine 2 @{ testedPurityPercent = 100.5 })), 'purity above 100'), @(@((New-OgLine 2 @{ deductionPercent = 31 })), 'deduction above 30'),
        @(@((New-OgLine 2 @{ categoryId = $og.NECKLACE })), 'a jewellery category'), @(@((New-OgLine 2 @{ grossWeight = 1.0005 })), 'four decimals of weight'))
    foreach ($b in $bad) { Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' $b[0] 'Card')) 400 'sales.old_gold.line_invalid' $b[1] }
    if ($og.SilverCategory) {
        Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 2), (New-OgLine 2 @{ categoryId = $og.SilverCategory })) 'Card')) 400 'sales.old_gold.metal_mixed' 'gold and another metal'
        Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 2 @{ purityId = (Get-InvScalar "select p.id from inventory.purities p join inventory.item_categories c on c.metal_id = p.metal_id where c.id = '$($og.SilverCategory)' limit 1;") })) 'Card')) 400 'sales.old_gold.line_invalid' 'purity of another metal'
    }
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card' @{ locationId = $og.B2Showroom })) 400 'sales.old_gold.location_invalid' 'location of B2'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card' @{ locationId = $og.B1Melting })) 400 'sales.old_gold.location_invalid' 'a melting location'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card' @{ orderId = $og.Order.id })) 400 'sales.old_gold.order_invalid' 'an order with PayOut'
    Assert-InvError (Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C2 'MetalCredit' @((New-OgLine 1)) -Values @{ orderId = $og.Order.id })) 400 'sales.old_gold.order_invalid' 'the order of another customer'

    try {
        Set-OgSetting 'sales.old-gold.deduction-percent' 2
        Wait-Until { (Format-InvNumber (Get-OgPreview (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')).lines[0].deductionPercent) -eq '2' } 60 'default deduction 2 % seen by Sales'
        Assert-InvError (Invoke-OgAs $og.Clerk POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1 @{ deductionPercent = 1 })) 'Card')) 403 'sales.old_gold.deduction_denied' 'deduction below the setting without override'
        Assert-Equal 201 (Invoke-OgAs $og.Clerk POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1 @{ deductionPercent = 3 })) 'Card')).Code 'a higher deduction needs no override'
        $over = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1 @{ deductionPercent = 0.5 })) 'Card')
        Assert-Equal '0.5' (Format-InvNumber $over.lines[0].deductionPercent) 'the lowered deduction recorded on the line with override'
        Wait-Until { (Get-OgAuditCount $over.id 'sales.old-gold.created') -ge 1 } 30 'the lowered deduction audited with the draft'
        Assert-True ((Get-SqlScalar "select new_values::text from audit.audit_records where entity_id = '$($over.id)' and action = 'sales.old-gold.created' limit 1;" 'nexora_audit') -like '*0.5*') 'the deduction in the audit values'
        $null = Invoke-OgAs $og.Admin POST "$($over.id)/cancel" @{ rowVersion = $over.rowVersion }
    }
    finally { Set-OgSetting 'sales.old-gold.deduction-percent' $null }

    $draft = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
    $upd = Invoke-OgAs $og.Admin PUT $draft.id @{ receipt = (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 2), (New-OgLine 1)) 'Card'); rowVersion = $draft.rowVersion }
    Assert-Equal '200|2' "$($upd.Code)|$(@($upd.Json.data.lines).Count)" 'draft lines replaced'
    Assert-InvError (Invoke-OgAs $og.Admin PUT $draft.id @{ receipt = (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card'); rowVersion = $draft.rowVersion }) 409 'concurrency_conflict' 'stale row version'
    $cancel = Invoke-OgAs $og.Admin POST "$($draft.id)/cancel" @{ rowVersion = $upd.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($cancel.Code)|$($cancel.Json.data.status)" 'draft cancelled'
    Assert-InvError (Invoke-OgAs $og.Admin POST "$($draft.id)/post" @{ rowVersion = $cancel.Json.data.rowVersion }) 409 'sales.status_invalid' 'a cancelled receipt cannot be posted'

    $rateDraft = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
    $basis = $null
    try {
        Invoke-Sql "update inventory.purities set is_rate_basis = false where id = '$($og.P24)';" -Database $InvDb | Out-Null
        $basis = $og.P24
        Wait-Until { (Invoke-OgAs $og.Admin POST 'preview' @{ receipt = (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card'); receiptId = $null }).Code -eq 422 } 60 'the basis purity gone for Sales (cache)'
        Assert-InvError (Invoke-OgAs $og.Admin POST 'preview' @{ receipt = (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card'); receiptId = $null }) 422 'rate.missing' 'no rate basis -> rate.missing'
        Assert-InvError (Invoke-OgPost $og.Admin $rateDraft.id) 422 'rate.missing' 'Post without a rate'
    }
    finally {
        if ($basis) { Invoke-Sql "update inventory.purities set is_rate_basis = true where id = '$basis';" -Database $InvDb | Out-Null }
    }
    Wait-Until { (Invoke-OgAs $og.Admin POST 'preview' @{ receipt = (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card'); receiptId = $null }).Code -eq 200 } 90 'rate basis back for Sales'
    $null = Invoke-OgAs $og.Admin POST "$($rateDraft.id)/cancel" @{ rowVersion = (Get-OgReceipt $rateDraft.id).rowVersion }
}

Invoke-TestCase 'OG-04' 'KYC and the cash payout limit: a value at the KYC threshold from C2 (no KYC) 422 kyc_required at Post and audited, C1 (verified) posts; cash paid to one customer on one day reaching the limit 422 cash_limit with the total, audited sales.old-gold.cash-limit-refused (mobile masked); a walk-in counted per mobile; bank payout not counted; limit 0 = off' {
    $kycRefused = Get-OgOrgAuditCount 'sales.kyc-refused'
    try {
        Set-OgSetting 'sales.kyc.threshold-amount' 50000
        $big = New-OgReceipt $og.C2 'PayOut' @((New-OgLine 5)) 'BankTransfer'
        Wait-Until { (Get-OgPreview $big).kycRequired -eq $true } 60 'threshold 50,000 seen by Sales'
        Assert-InvError (Invoke-OgRefused $og.Admin $big) 422 'sales.kyc_required' 'C2 without KYC at the threshold'
        Wait-Until { (Get-OgOrgAuditCount 'sales.kyc-refused') -ge ($kycRefused + 1) } 30 'KYC refusal audited'
        $c1 = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C1 'PayOut' @((New-OgLine 5)) 'BankTransfer')
        Assert-True ([decimal]$c1.totalValue -ge 50000) "C1 with verified KYC posted above the threshold ($($c1.totalValue))"
    }
    finally { Set-OgSetting 'sales.kyc.threshold-amount' $null }

    $refused = Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused'
    try {
        Set-OgSetting 'sales.old-gold.cash-payout-limit' 15000
        $first = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C1 'PayOut' @((New-OgLine 0.7)) 'Cash')
        $earlier = [decimal]$first.totalValue
        Assert-True ($earlier -lt 15000) "first cash payout under the limit ($earlier)"
        $second = Invoke-OgRefused $og.Admin (New-OgReceipt $og.C1 'PayOut' @((New-OgLine 0.7)) 'Cash')
        Assert-InvError $second 422 'sales.old_gold.cash_limit' 'cash paid on the day reaching the limit'
        Assert-True ($second.Body -like "*$($earlier.ToString('N2', [Globalization.CultureInfo]::GetCultureInfo('en-IN')))*" -or $second.Body -like '*earlier*') "the message names the earlier cash ($($second.Body))"
        Wait-Until { (Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused') -ge ($refused + 1) } 30 'cash-limit refusal audited'
        Assert-Equal 'false' (Get-SqlScalar "select (count(*) filter (where new_values::text like '%$ogMobile%') > 0)::text from audit.audit_records where organization_id = '$($og.Company)' and action like 'sales.old-gold%';" 'nexora_audit') 'no full mobile in the old-gold audit'
        $byBank = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C1 'PayOut' @((New-OgLine 0.7)) 'Upi')
        Assert-Equal 'Posted' $byBank.status 'a UPI payout is not cash'
        $w1 = Complete-OgReceipt $og.Admin (New-OgReceipt $null 'PayOut' @((New-OgLine 0.7)) 'Cash')
        Assert-Equal 'Posted' $w1.status 'walk-in cash payout under the limit'
        Assert-InvError (Invoke-OgRefused $og.Admin (New-OgReceipt $null 'PayOut' @((New-OgLine 0.7)) 'Cash')) 422 'sales.old_gold.cash_limit' 'the same walk-in mobile again'
        $other = Complete-OgReceipt $og.Admin (New-OgReceipt $null 'PayOut' @((New-OgLine 0.7)) 'Cash' @{ walkInMobile = '98' + $ogMobile.Substring(2) })
        Assert-Equal 'Posted' $other.status 'another walk-in mobile counted on its own'
        Set-OgSetting 'sales.old-gold.cash-payout-limit' 0
        Wait-Until {
            $d = Invoke-OgAs $og.Admin POST '' (New-OgReceipt $og.C1 'PayOut' @((New-OgLine 0.7)) 'Cash')
            $ok = $false
            if ($d.Code -eq 201) {
                $p = Invoke-OgAs $og.Admin POST "$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }
                $ok = $p.Code -eq 200
                if (-not $ok) { $null = Invoke-OgAs $og.Admin POST "$($d.Json.data.id)/cancel" @{ rowVersion = (Get-OgReceipt $d.Json.data.id).rowVersion } }
            }
            $ok
        } 60 'limit 0 = off: the cash payout posts'
    }
    finally { Set-OgSetting 'sales.old-gold.cash-payout-limit' $null }
}

Invoke-TestCase 'OG-05' 'Approval (rule of type sales.old-gold): Submitted, not numbered, no stock; the approver posts it with the next OG number; a rejection returns it to Draft with the reason, not numbered (it can be posted again); without a rule the posting is automatic' {
    $rule = Set-OgRule 'sales.old-gold'
    try {
        $d = New-OgDraft $og.Clerk (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
        Assert-Equal 200 (Invoke-OgPost $og.Clerk $d.id).Code 'submitted for approval'
        $s = Get-OgReceipt $d.id
        Assert-True ($s.status -eq 'Submitted' -and $null -eq $s.number -and $s.stockStatus -eq 'None') "Submitted, not numbered, no stock ($($s.status) $($s.number) $($s.stockStatus))"
        $next = Get-OgNextNumber
        Assert-Equal 200 (Invoke-OgDecision $og.Approver $d.id 'approve').Code 'approved'
        Wait-OgReceipt $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Received' -and $x.accountingStatus -eq 'Posted' } 'posted after the approval'
        Assert-Equal (Format-OgNumber $next) (Get-OgReceipt $d.id).number 'the next number at the approval'

        $j = New-OgDraft $og.Clerk (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1.2)) 'Card')
        Assert-Equal 200 (Invoke-OgPost $og.Clerk $j.id).Code 'second submitted'
        Assert-Equal 200 (Invoke-OgDecision $og.Approver $j.id 'reject').Code 'rejected'
        Wait-OgReceipt $j.id { param($x) $x.status -eq 'Draft' } 'back to Draft after the rejection'
        $back = Get-OgReceipt $j.id
        Assert-True ($null -eq $back.number -and $back.rejectionReason -like '*RT reject*') "not numbered, the reason kept ($($back.rejectionReason))"
        Wait-Until { (Get-OgAuditCount $j.id 'sales.old-gold.rejected') -ge 1 } 30 'rejection audited'
        Assert-Equal 200 (Invoke-OgPost $og.Clerk $j.id).Code 'a rejected draft submitted again'
        Assert-Equal 200 (Invoke-OgDecision $og.Approver $j.id 'approve').Code 'approved the second time'
        Wait-OgReceipt $j.id { param($x) $x.status -eq 'Posted' } 'posted the second time'
    }
    finally { Remove-OgRule $rule }
    $auto = Complete-OgReceipt $og.Clerk (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
    Assert-Equal 'Posted' $auto.status 'without a rule the posting is automatic'
}

Invoke-TestCase 'OG-06' 'Immutability and gapless numbers: posted receipt, lines and ledger rows refused by direct SQL as the runtime role; a draft line inserted into a posted receipt refused; a posting failing after taking its number (test-only trigger) rolled back, dead-lettered and replayed -> the next number; every OG number contiguous from 0001; permissions, branch scope, masking; print of a posted receipt only; export audited' {
    $role = 'SET ROLE nexora_sales_app;'
    $checks = @(
        @("$role update sales.old_gold_receipts set total_value = total_value + 1 where id = '$($og.R1.id)';", 'posted receipt value'),
        @("$role update sales.old_gold_receipts set note = 'changed' where id = '$($og.R1.id)';", 'posted receipt note'),
        @("$role delete from sales.old_gold_receipts where id = '$($og.R1.id)';", 'receipt delete'),
        @("$role update sales.old_gold_receipt_lines set value = value + 1 where receipt_id = '$($og.R1.id)';", 'posted line value'),
        @("$role delete from sales.old_gold_receipt_lines where receipt_id = '$($og.R1.id)';", 'posted line delete'),
        @("$role update sales.customer_metal_ledger set fine_weight = fine_weight + 1 where source_id = '$($og.R1.id)';", 'ledger row update'),
        @("$role delete from sales.customer_metal_ledger where source_id = '$($og.R1.id)';", 'ledger row delete'),
        @("$role delete from sales.customer_metal_balances where customer_id = '$($og.C1)';", 'balance delete'))
    foreach ($c in $checks) {
        $x = Invoke-Sql $c[0] -Database $ogDb -AllowFailure
        Assert-True ($x.Code -ne 0) "$($c[1]) refused ($($x.Output))"
    }
    $insert = Invoke-Sql ("$role insert into sales.old_gold_receipt_lines select (jsonb_populate_record(null::sales.old_gold_receipt_lines, to_jsonb(l) || jsonb_build_object('id', gen_random_uuid(), 'line_no', l.line_no + 10, 'is_posted', false))).* " +
        "from sales.old_gold_receipt_lines l where l.receipt_id = '$($og.R1.id)';") -Database $ogDb -AllowFailure
    Assert-True ($insert.Code -ne 0 -and $insert.Output -notlike '*null value*') "a line added to a posted receipt refused by the guard ($($insert.Output))"
    Assert-Equal '255987.60|17.683' (Get-OgScalar "select total_value::numeric(19,2)||'|'||credited_fine_weight::numeric(14,3) from sales.old_gold_receipts where id = '$($og.R1.id)';") 'OG-1 unchanged'

    $victim = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
    $first = Get-OgNextNumber
    $fn = "rt_og_fail_$ogTag"
    Invoke-Sql "create function sales.$fn() returns trigger language plpgsql as `$`$ begin raise exception 'OG-06 test failure'; end `$`$; create trigger $fn before update on sales.old_gold_receipts for each row when (new.id = '$($victim.id)' and new.status = 'Posted') execute function sales.$fn();" -Database $ogDb | Out-Null
    $dropped = $false
    try {
        $since = (Get-Date).ToUniversalTime().AddSeconds(-5)
        Assert-Equal 200 (Invoke-OgPost $og.Admin $victim.id).Code 'victim submitted'
        Wait-Until {
            $script:ogDead = @((Invoke-Api GET "$SalesUrl/api/v1/admin/dead-letters?limit=200").Json.data | Where-Object { $_.messageType -like '*Approval*' -and [datetimeoffset]$_.failedAt -gt $since -and -not $_.replayPending })
            $script:ogDead.Count -ge 1
        } 120 'the failing approval answer dead-lettered'
        $v = Get-OgReceipt $victim.id
        Assert-True ($v.status -eq 'Submitted' -and $null -eq $v.number) "the failed posting left the receipt Submitted and not numbered ($($v.status) $($v.number))"
        Assert-Equal $first (Get-OgNextNumber) 'the sequence not advanced by the failed attempts'
        $other = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1.1)) 'Card')
        Assert-Equal (Format-OgNumber $first) $other.number 'the next receipt takes the number the failure did not use'
        Invoke-Sql "drop trigger $fn on sales.old_gold_receipts; drop function sales.$fn();" -Database $ogDb | Out-Null
        $dropped = $true
        Assert-Equal 202 (Invoke-Api POST "$SalesUrl/api/v1/admin/dead-letters/$($script:ogDead[0].id)/replay").Code 'replay accepted'
        Wait-OgReceipt $victim.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Received' -and $x.accountingStatus -eq 'Posted' } 'the replayed answer posts the receipt'
        Assert-Equal (Format-OgNumber ($first + 1)) (Get-OgReceipt $victim.id).number 'the next number after the replay'
        Assert-Equal '1|1' "$(Get-OgEngineScalar "select count(*) from engine.journals where organization_id = '$($og.Company)' and source_document_id::text = '$($victim.id)';")|$(Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($victim.id)';")" 'journalled once, one OGS document'
    }
    finally {
        if (-not $dropped) { Invoke-Sql "drop trigger if exists $fn on sales.old_gold_receipts; drop function if exists sales.$fn();" -Database $ogDb -AllowFailure | Out-Null }
    }
    $all = @(Invoke-Sql "select number from sales.old_gold_receipts where organization_id = '$($og.Company)' and number is not null order by number;" -Scalar -Database $ogDb | Where-Object { $_ })
    Assert-Equal ((1..$all.Count | ForEach-Object { Format-OgNumber $_ }) -join ',') ($all -join ',') "every OG number from 0001 to $($all.Count), contiguous and unique"

    foreach ($c in @(@('GET', '', $og.Outsider, 403), @('GET', "$($og.R1.id)", $og.Outsider, 403), @('POST', '', $og.Viewer, 403), @('GET', 'export', $og.Viewer, 403), @('GET', "$($og.R1.id)/print", $og.Viewer, 403),
            @('GET', "$($og.R1.id)", $og.B2User, 404), @('GET', 'balances', $og.Outsider, 403))) {
        $body = if ($c[0] -eq 'POST') { New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card' } else { $null }
        Assert-Equal $c[3] (Invoke-OgAs $c[2] $c[0] $c[1] $body).Code "$($c[0]) $($c[1]) as $($c[2].Name)"
    }
    $b2 = Invoke-OgAs $og.B2User POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
    Assert-True ($b2.Code -in 403, 404) "a B2 user cannot enter a B1 receipt ($($b2.Code))"
    $list = Invoke-OgAs $og.Admin GET "?search=$([uri]::EscapeDataString($og.WalkReceipt.number))"
    $masked = "$($list.Json.data.items[0].walkInMobile)"
    Assert-True ($masked -ne $ogMobile -and $masked.EndsWith($ogMobile.Substring(6))) 'walk-in mobile masked in the list (last 4 shown)'
    Assert-Equal $ogMobile (Get-OgReceipt $og.WalkReceipt.id).walkInMobile 'the mobile in full on the receipt'
    $print = Invoke-OgAs $og.Admin GET "$($og.WalkReceipt.id)/print"
    Assert-True ($print.Code -eq 200 -and "$($print.Json.data.receipt.walkInMobile)" -ne $ogMobile -and $print.Json.data.companyName -eq "RT old gold $ogTag") "voucher print data, mobile masked ($($print.Code))"
    $draft = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
    Assert-InvError (Invoke-OgAs $og.Admin GET "$($draft.id)/print") 409 'sales.status_invalid' 'a draft has no print'
    $null = Invoke-OgAs $og.Admin POST "$($draft.id)/cancel" @{ rowVersion = $draft.rowVersion }
    $exported = Get-OgOrgAuditCount 'sales.old-gold.exported'
    Assert-Equal 200 (Invoke-OgAs $og.Admin GET 'export').Code 'export'
    Wait-Until { (Get-OgOrgAuditCount 'sales.old-gold.exported') -ge ($exported + 1) } 30 'export audited'
    Assert-True ($null -eq (Invoke-OgAs $og.Viewer GET "balances?customerId=$($og.C1)").Json.data.items[0].carriedValue) 'carried value only with inventory.cost.view'
    Assert-InvError (Invoke-OgAs $og.Admin POST "$($og.R1.id)/retry-stock" @{ rowVersion = $og.R1.rowVersion }) 409 'sales.old_gold.stock_not_failed' 'retry of a received receipt'
}

if ($IncludeOutageTests) {
    $ogEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
    Invoke-TestCase 'OG-07' 'Outage and refusal: approved with Inventory stopped -> stock Pending, Received and journalled after the restart; Inventory''s consumer held back (insert revoked) and a receipt for a B2 location answered by the dev harness -> stock Failed with the reason, no accounting; Retry stock -> Received and journalled; Engine stopped -> accounting Pending, Posted after the restart' {
        $rule = Set-OgRule 'sales.old-gold'
        $d = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
        try {
            Assert-Equal 200 (Invoke-OgPost $og.Admin $d.id).Code 'submitted'
            $stopped = $false
            try {
                Stop-TestService $script:inventoryService
                $stopped = $true
                Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
                Assert-Equal 200 (Invoke-OgDecision $og.Approver $d.id 'approve').Code 'approved with Inventory stopped'
                Wait-OgReceipt $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Pending' -and $x.accountingStatus -eq 'Pending' } 'posted, stock and accounting pending'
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
        }
        finally { Remove-OgRule $rule }
        Wait-OgReceipt $d.id { param($x) $x.stockStatus -eq 'Received' -and $x.accountingStatus -eq 'Posted' } 'received and journalled after the restart' 180

        $f = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1.3)) 'Card')
        $revoked = $false
        $dead = $null
        try {
            Invoke-Sql 'REVOKE INSERT ON inventory.stock_documents FROM nexora_inventory_app;' -Database $InvDb | Out-Null
            $revoked = $true
            $since = (Get-Date).ToUniversalTime().AddSeconds(-5)
            Assert-Equal 200 (Invoke-OgPost $og.Admin $f.id).Code 'receipt submitted'
            Wait-OgReceipt $f.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Pending' } 'numbered, stock pending'
            Wait-Until {
                $script:ogStockDead = @((Invoke-Api GET "$InventoryUrl/api/v1/admin/dead-letters?limit=200").Json.data | Where-Object { $_.messageType -like '*OldGoldReceivedV1*' -and [datetimeoffset]$_.failedAt -gt $since -and -not $_.replayPending })
                $script:ogStockDead.Count -ge 1
            } 90 'old-gold message dead-lettered in Inventory'
            $dead = $script:ogStockDead[0].id
            Invoke-Sql 'GRANT INSERT ON inventory.stock_documents TO nexora_inventory_app;' -Database $InvDb | Out-Null
            $revoked = $false
        }
        finally {
            if ($revoked) { Invoke-Sql 'GRANT INSERT ON inventory.stock_documents TO nexora_inventory_app;' -Database $InvDb | Out-Null }
        }
        $r = Get-OgReceipt $f.id
        $payload = @{ organizationId = $og.Company; receiptId = $r.id; number = $r.number; unitId = $og.B1; locationId = $og.B2Showroom; receiptDate = $r.receiptDate
            lines = @(@{ lineId = $r.lines[0].id; lineNo = 1; categoryId = $og.OLDGOLD; metalId = $og.XAU; purityId = $og.P22; purityPercent = 91.6; netWeight = 1.3; cost = [decimal]$r.totalValue }) }
        $h = Invoke-Api POST $ogHarness (@{ contract = 'OldGoldReceivedV1'; payload = $payload; eventId = $null } | ConvertTo-Json -Compress -Depth 8)
        Assert-Equal 200 $h.Code "refusal asked ($($h.Body))"
        Wait-OgReceipt $f.id { param($x) $x.stockStatus -eq 'Failed' } 'stock Failed'
        $failed = Get-OgReceipt $f.id
        Assert-True ($failed.stockMessage -and $failed.accountingStatus -eq 'Pending') "reason kept, no accounting yet ($($failed.stockMessage) / $($failed.accountingStatus))"
        Assert-Equal '0' (Get-OgEngineScalar "select count(*) from engine.journals where source_document_id::text = '$($f.id)';") 'no journal while refused'
        $retry = Invoke-OgAs $og.Admin POST "$($f.id)/retry-stock" @{ rowVersion = $failed.rowVersion }
        Assert-Equal 200 $retry.Code "retry ($($retry.Body))"
        Wait-OgReceipt $f.id { param($x) $x.stockStatus -eq 'Received' -and $x.accountingStatus -eq 'Posted' } 'received and journalled after the retry'
        Wait-Until { (Get-OgAuditCount $f.id 'sales.old-gold.stock-retried') -ge 1 } 30 'retry audited'
        Assert-Equal 202 (Invoke-Api POST "$InventoryUrl/api/v1/admin/dead-letters/$dead/replay").Code 'replay accepted'
        Start-Sleep -Seconds 5
        Assert-Equal '1|1' "$(Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($f.id)';")|$(Get-OgEngineScalar "select count(*) from engine.journals where source_document_id::text = '$($f.id)';")" 'replay: one OGS document, one journal'

        $e = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1.4)) 'Card')
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $post = Invoke-OgPost $og.Admin $e.id
            Assert-Equal 200 $post.Code "posted with the Engine stopped ($($post.Body))"
            Wait-OgReceipt $e.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Received' -and $x.accountingStatus -eq 'Pending' } 'received, accounting pending'
            $script:engineService = Start-TestService 'engine' $ogEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $ogEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
        Wait-OgReceipt $e.id { param($x) $x.accountingStatus -eq 'Posted' } 'journalled after the restart' 180
        Assert-Equal '1' (Get-OgEngineScalar "select count(*) from engine.journals where organization_id = '$($og.Company)' and source_document_id::text = '$($e.id)';") 'one journal'
    }
}

Invoke-TestCase 'OG-08' 'End-to-end step 2: the OG-1 lot issued to a karigar by a Purchasing metal issue MI/.. -> the lot leaves the branch''s stock (open weight 0), the karigar holds 17.862 g fine and the job-work balance shows it; journal Dr with karigar / Cr stock at the pool''s average cost (old gold joins the average gold pool)' {
    $r = New-RtParty $og.Admin @{ code = "K1-$ogTag"; name = "RT karigar $ogTag"; partyType = 'Supplier'; supplierType = 'JobWorker'; registrationType = 'Unregistered'; gstin = $null; stateCode = '32'
        creditDays = 30; payableAccountId = $og.SupplierPayable; addresses = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 1'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' }) }
    Assert-Equal 201 $r.Code "karigar ($($r.Body))"
    $og.K1 = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select count(*) from purchasing.organizations where id = '$($og.B1)';" 'nexora_purchasing') -eq '1' } 60 'branch known to Purchasing'
    $lot = $og.R1.lines[0].lotId
    $pool = (Get-OgPool).Split('|')
    $expected = if ([decimal]$pool[0] -le 17.862) { [decimal]$pool[1] } else { [decimal]::Round([decimal]$pool[1] * 17.862 / [decimal]$pool[0], 2, [MidpointRounding]::AwayFromZero) }
    $issue = [ordered]@{ kind = 'Issue'; unitId = $og.B1; partyId = $og.K1; documentDate = $og.Today; jobOrderId = $null; note = 'RT old gold to the karigar'
        lines = @([ordered]@{ lotId = $lot; categoryId = $null; purityId = $null; purityPercent = $null; grossWeight = 19.5; locationId = $null }) }
    $created = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/purchasing/metal-issues" $issue
    Assert-Equal 201 $created.Code "metal issue draft ($($created.Body))"
    $posted = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/purchasing/metal-issues/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $posted.Code "metal issue posted ($($posted.Body))"
    Wait-Until { (Get-SqlScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.karigar_metal_documents where id = '$($created.Json.data.id)';" 'nexora_purchasing') -like 'Posted|Issued|Posted' } 120 'issue posted, issued and journalled'
    Assert-True ((Get-SqlScalar "select number from purchasing.karigar_metal_documents where id = '$($created.Json.data.id)';" 'nexora_purchasing') -like "MI/$ogFy/*") 'issue numbered MI/..'
    Assert-Equal '0.000|0.000' (Get-InvScalar "select open_gross_weight::numeric(12,3)||'|'||open_fine_weight::numeric(12,3) from inventory.stock_lots where id = '$lot';") 'the old-gold lot left the branch stock'
    Assert-Equal '17.862' (Get-SqlScalar "select fine_balance::numeric(14,3) from purchasing.karigar_metal_balances where organization_id = '$($og.Company)' and unit_id = '$($og.B1)' and party_id = '$($og.K1)' and metal_id = '$($og.XAU)';" 'nexora_purchasing') 'the karigar holds 17.862 g fine'
    Assert-Equal '17.862' (Get-InvScalar ("select coalesce(sum(l.open_fine_weight), 0)::numeric(14,3) from inventory.stock_lots l join inventory.locations c on c.id = l.location_id " +
        "where l.organization_id = '$($og.Company)' and c.type = 'Karigar' and c.party_id = '$($og.K1)';")) 'job-work balance rule: the karigar location holds the same fine'
    Assert-Equal "$(Format-OgMoney $expected)|$(Format-OgMoney $expected)" (Get-OgEngineScalar ("select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($og.WithKarigar)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($og.Stock)'), 0)::numeric(19,2) " +
        "from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id::text = '$($created.Json.data.id)';")) 'journal Dr with karigar / Cr stock at the gold pool''s average cost of 17.862 g fine'
}

Invoke-TestCase 'OG-09' 'Branch scope (a B2 user scoped to B2): enters and posts a B2 receipt; the list and the balances show no B1 row; a B1 receipt (detail, update, preview, post, cancel, retry stock) and a B1 balance ledger answer 404; a B1 receipt or the B1 form 403; the company user sees both branches' {
    $b2 = Complete-OgReceipt $og.B2User (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1.2)) 'BankTransfer' @{ unitId = $og.B2; locationId = $og.B2Showroom })
    Assert-Equal "Posted|$($og.B2)|Received|Posted" "$($b2.status)|$($b2.unitId)|$($b2.stockStatus)|$($b2.accountingStatus)" 'the B2 user posted a B2 receipt (stock received, journalled)'
    $list = Invoke-OgAs $og.B2User GET '?pageSize=100'
    Assert-Equal 200 $list.Code "the B2 user's list ($($list.Body))"
    $mine = @($list.Json.data.items)
    Assert-True ($mine.Count -ge 1 -and @($mine | Where-Object { $_.unitId -ne $og.B2 }).Count -eq 0 -and @($mine | Where-Object id -eq $b2.id).Count -eq 1) "the B2 user's list: B2 receipts only ($($mine.Count))"
    $all = @((Invoke-OgAs $og.Admin GET '?pageSize=100').Json.data.items)
    Assert-True (@($all | Where-Object unitId -eq $og.B1).Count -ge 1 -and @($all | Where-Object id -eq $b2.id).Count -eq 1) 'the company user sees B1 and B2 receipts'

    $draft = New-OgDraft $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')
    $change = New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1.1)) 'Card'
    foreach ($c in @(@('GET', "$($draft.id)", $null), @('PUT', "$($draft.id)", @{ receipt = $change; rowVersion = $draft.rowVersion }), @('POST', 'preview', @{ receipt = $change; receiptId = $draft.id }),
            @('POST', "$($draft.id)/post", @{ rowVersion = $draft.rowVersion }), @('POST', "$($draft.id)/cancel", @{ rowVersion = $draft.rowVersion }),
            @('POST', "$($og.R1.id)/retry-stock", @{ rowVersion = $og.R1.rowVersion }))) {
        Assert-Equal 404 (Invoke-OgAs $og.B2User $c[0] $c[1] $c[2]).Code "$($c[0]) $($c[1]) of a B1 receipt as the B2 user"
    }
    Assert-Equal 'Draft' (Get-OgReceipt $draft.id).status 'the B1 draft untouched by the B2 user'
    Assert-Equal 403 (Invoke-OgAs $og.B2User POST '' (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1)) 'Card')).Code 'a B1 receipt entered by the B2 user (data scope 403)'
    Assert-Equal 403 (Invoke-OgAs $og.B2User GET "form?unitId=$($og.B1)").Code 'the B1 form for the B2 user'
    Assert-Equal 200 (Invoke-OgAs $og.B2User GET "form?unitId=$($og.B2)").Code 'the B2 form for the B2 user'

    $b1Balance = @((Invoke-OgAs $og.Admin GET "balances?customerId=$($og.C1)&openOnly=false").Json.data.items | Where-Object unitId -eq $og.B1)[0]
    Assert-True ([bool]$b1Balance) 'a B1 metal balance of C1 (OG-1)'
    $page = Invoke-OgAs $og.B2User GET 'balances?openOnly=false&pageSize=100'
    Assert-Equal 200 $page.Code "the B2 user's balances ($($page.Body))"
    $balances = @($page.Json.data.items | Where-Object { $_ })
    Assert-Equal 0 @($balances | Where-Object unitId -ne $og.B2).Count 'the B2 user sees no B1 metal balance'
    Assert-Equal 404 (Invoke-OgAs $og.B2User GET "balances/$($b1Balance.id)/ledger").Code 'a B1 balance ledger for the B2 user'
    Assert-Equal 200 (Invoke-OgAs $og.Admin GET "balances/$($b1Balance.id)/ledger").Code 'the B1 balance ledger for the company user'
    $null = Invoke-OgAs $og.Admin POST "$($draft.id)/cancel" @{ rowVersion = (Get-OgReceipt $draft.id).rowVersion }
}

Invoke-TestCase 'OG-10' 'Cash payout limit across branches (OG-R6): cash paid for old gold to one customer on one day is added up over every branch - a B1 cash payout to C3, then a B2 cash payout to C3 reaching the limit -> 422 cash_limit naming the B1 cash, audited; a B2 bank payout posts; a walk-in mobile paid in cash at B1 is counted at B2' {
    $r = New-RtParty $og.Admin @{ partyType = 'Customer'; creditDays = 0; receivableAccountId = $og.Receivable; code = "C3-$ogTag"; name = "RT seller C3 $ogTag"; registrationType = 'Consumer' }
    Assert-Equal 201 $r.Code "customer C3 ($($r.Body))"
    $og.C3 = $r.Json.data.id
    $mobile = '96' + ('{0:D8}' -f (Get-Random -Minimum 10000000 -Maximum 99999999))
    $atB2 = @{ unitId = $og.B2; locationId = $og.B2Showroom }
    $refused = Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused'
    try {
        Set-OgSetting 'sales.old-gold.cash-payout-limit' 15000
        $b1 = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C3 'PayOut' @((New-OgLine 0.7)) 'Cash')
        $earlier = [decimal]$b1.totalValue
        Assert-True ($b1.unitId -eq $og.B1 -and $earlier -lt 15000 -and 2 * $earlier -ge 15000) "C3's cash payout at B1 under the limit ($earlier)"
        $atLimit = Invoke-OgRefused $og.B2User (New-OgReceipt $og.C3 'PayOut' @((New-OgLine 0.7)) 'Cash' $atB2)
        Assert-InvError $atLimit 422 'sales.old_gold.cash_limit' 'C3 paid in cash at B2 after B1: the day''s cash of every branch reaches the limit'
        Assert-True ($atLimit.Body -like "*$($earlier.ToString('N2', [Globalization.CultureInfo]::GetCultureInfo('en-IN')))*") "the message names the B1 cash as earlier ($($atLimit.Body))"
        $c2 = Complete-OgReceipt $og.B2User (New-OgReceipt $og.C1 'PayOut' @((New-OgLine 0.1)) 'BankTransfer' $atB2)
        Assert-Equal 'Posted' $c2.status 'a B2 bank payout is not cash and posts'
        $w1 = Complete-OgReceipt $og.Admin (New-OgReceipt $null 'PayOut' @((New-OgLine 0.7)) 'Cash' @{ walkInMobile = $mobile })
        Assert-Equal 'Posted' $w1.status 'walk-in cash payout at B1'
        $w2 = Invoke-OgRefused $og.B2User (New-OgReceipt $null 'PayOut' @((New-OgLine 0.7)) 'Cash' @{ unitId = $og.B2; locationId = $og.B2Showroom; walkInMobile = $mobile })
        Assert-InvError $w2 422 'sales.old_gold.cash_limit' 'the same walk-in mobile paid in cash at B2'
        Wait-Until { (Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused') -ge ($refused + 2) } 30 'both refusals audited'
    }
    finally { Set-OgSetting 'sales.old-gold.cash-payout-limit' $null }
}

Invoke-TestCase 'OG-11' 'Average cost with the price paid different from the pool average (D-C14a-7): a receipt with a 10 % deduction joins the gold pool at its price (journal Dr stock 1131 = price paid; pool + fine / + price); its lot issued to the karigar at the pool average (journal Cr stock = average x fine, not the price paid; the difference stays in the pool); Inventory''s pool value equals the GL stock account before, after the receipt and after the issue' {
    $glStock = { Get-OgEngineScalar "select coalesce(sum(debit - credit), 0)::numeric(19,2) from engine.gl_entries where organization_id = '$($og.Company)' and ledger_account_id = '$($og.Stock)';" }
    $p0 = (Get-OgPool).Split('|')
    Assert-Equal $p0[1] (& $glStock) 'before: the gold pool value equals the GL stock account'
    $r = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 6 @{ deductionPercent = 10 })) 'BankTransfer')
    $fine = [decimal]$r.fineWeight
    $paid = [decimal]$r.totalValue
    $average0 = [decimal]$p0[1] / [decimal]$p0[0]
    Assert-True ([Math]::Abs($paid / $fine - $average0) -ge 100) "price paid per fine gram $([decimal]::Round($paid / $fine, 2)) differs from the pool average $([decimal]::Round($average0, 2))"
    Assert-Equal "$(Format-OgMoney $paid)|0.00|$(Format-OgMoney $paid)|2" (Get-OgJournal $r.id) 'receipt journal: Dr stock = price paid, Cr bank'
    $p1 = (Get-OgPool).Split('|')
    Assert-Equal ('{0}|{1}' -f ([decimal]$p0[0] + $fine).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture), (Format-OgMoney ([decimal]$p0[1] + $paid))) "$($p1[0])|$($p1[1])" 'the pool takes the fine at the price paid'
    Assert-Equal $p1[1] (& $glStock) 'after the receipt: pool value = GL stock'

    $lot = $r.lines[0].lotId
    $gross = [decimal](Get-InvScalar "select open_gross_weight from inventory.stock_lots where id = '$lot';")
    $expected = [decimal]::Round([decimal]$p1[1] * $fine / [decimal]$p1[0], 2, [MidpointRounding]::AwayFromZero)
    Assert-True ($expected -ne $paid) "the issue value at the average ($expected) is not the price paid ($paid)"
    $issue = [ordered]@{ kind = 'Issue'; unitId = $og.B1; partyId = $og.K1; documentDate = $og.Today; jobOrderId = $null; note = 'RT OG-11 average cost'
        lines = @([ordered]@{ lotId = $lot; categoryId = $null; purityId = $null; purityPercent = $null; grossWeight = $gross; locationId = $null }) }
    $created = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/purchasing/metal-issues" $issue
    Assert-Equal 201 $created.Code "metal issue draft ($($created.Body))"
    $posted = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/purchasing/metal-issues/$($created.Json.data.id)/post" @{ rowVersion = $created.Json.data.rowVersion }
    Assert-Equal 200 $posted.Code "metal issue posted ($($posted.Body))"
    Wait-Until { (Get-SqlScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.karigar_metal_documents where id = '$($created.Json.data.id)';" 'nexora_purchasing') -like 'Posted|Issued|Posted' } 120 'issue posted, issued and journalled'
    Assert-Equal "$(Format-OgMoney $expected)|$(Format-OgMoney $expected)" (Get-OgEngineScalar ("select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($og.WithKarigar)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($og.Stock)'), 0)::numeric(19,2) " +
        "from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.source_document_id::text = '$($created.Json.data.id)';")) 'issue journal: Dr with karigar 1141 / Cr stock 1131 at the pool average'
    $p2 = (Get-OgPool).Split('|')
    Assert-Equal ('{0}|{1}' -f ([decimal]$p1[0] - $fine).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture), (Format-OgMoney ([decimal]$p1[1] - $expected))) "$($p2[0])|$($p2[1])" 'the pool gives the fine at its average'
    Assert-Equal $p2[1] (& $glStock) 'after the issue: pool value = GL stock'
    Write-Host ("      worked example: pool {0} g / {1}; bought {2} g fine for {3} ({4}/g); pool {5} g / {6}; issued {2} g at {7} ({8}/g); pool {9} g / {10}; GL 1131 {10}" -f `
        $p0[0], $p0[1], $fine, (Format-OgMoney $paid), [decimal]::Round($paid / $fine, 2), $p1[0], $p1[1], (Format-OgMoney $expected), [decimal]::Round($expected / $fine, 2), $p2[0], $p2[1]) -ForegroundColor DarkGray
}

# ---------------------------------------------------------------------------------------------------------------------------------------
# C14b (OldGoldExchange.md s2-s6, Phase4_C14_Task_Plan.md S7-S9): old gold applied on invoices and balances returned (OGR/..).
# ---------------------------------------------------------------------------------------------------------------------------------------

function Invoke-OgSales($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$GatewayUrl/api/v1/sales/$Path" $Body }

# Debit | credit of an account in the journals of a source document of the company.
function Get-OgPosting([string] $DocumentId, [string] $Account) {
    Get-OgEngineScalar ("select coalesce(sum(l.debit), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit), 0)::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id " +
        "where j.organization_id = '$($og.Company)' and j.source_document_id::text = '$DocumentId' and l.ledger_account_id = '$Account';")
}

# Fine | carried value of the customer's balance of B1 (or $Unit) in gold.
function Get-OgBalance([string] $Customer, [string] $Unit = $null) {
    if (-not $Unit) { $Unit = $og.B1 }
    Get-OgScalar "select coalesce(max(fine_weight), 0)::numeric(14,3)||'|'||coalesce(max(carried_value), 0)::numeric(19,2) from sales.customer_metal_balances where organization_id = '$($og.Company)' and unit_id = '$Unit' and customer_id = '$Customer' and metal_id = '$($og.XAU)';"
}

# Tagged NECKLACE 22K pieces received into the B1 showroom; returns their tags.
function New-OgPieces([decimal[]] $Grosses) {
    $lines = foreach ($g in $Grosses) {
        $og.Huid++
        [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $og.NECKLACE; designId = $null; purityId = $null
            description = "RT OG necklace $g"; stoneDetails = $null; purityPercent = $null; grossWeight = $g; stoneWeight = 0; huid = ('{0}{1:D3}' -f $ogTag.Substring(0, 3), $og.Huid).ToUpper()
            costMetal = [decimal]::Round($g * 13000, 2); costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $og.Showroom }
    }
    $receipt = Invoke-InvAs $og.Admin POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $og.B1; documentDate = $null; reason = $null; note = 'RT OG pieces'; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = @($lines) })
    Assert-Equal 201 $receipt.Code "piece receipt draft ($($receipt.Body))"
    $post = Invoke-InvAs $og.Admin POST "$InvApi/stock/receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "piece receipt posted ($($post.Body))"
    foreach ($line in @($post.Json.data.lines | Sort-Object lineNo)) { Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($line.pieceId)';" }
}

# An invoice of B1 for the customer ($null = walk-in) with the tags; $Fine = the old gold applied (none: $null).
function New-OgInvoice([string[]] $Tags, $Customer, $Fine = $null, $Tenders = @()) {
    [ordered]@{ unitId = $og.B1; customerId = $Customer; walkInName = $(if ($Customer) { $null } else { "RT buyer $ogTag" }); walkInMobile = $null
        lines = @($Tags | ForEach-Object { [ordered]@{ tagNo = $_; rate = $null; discount = $null; stoneValue = $null; description = $null } }); tenders = @($Tenders); orderId = $null
        oldGold = $(if ($null -ne $Fine) { [ordered]@{ metalId = $og.XAU; fineWeight = $Fine } } else { $null }) }
}

function Get-OgInvoicePreview($Invoice) {
    $p = Invoke-OgSales $og.Seller POST 'invoices/preview' @{ invoice = $Invoice; invoiceId = $null }
    Assert-Equal 200 $p.Code "invoice preview ($($p.Body))"
    $p.Json.data
}

function Get-OgInvoice([string] $Id) {
    $r = Invoke-OgSales $og.Seller GET "invoices/$Id"
    Assert-Equal 200 $r.Code "invoice $Id ($($r.Body))"
    $r.Json.data
}

# The draft with a card tender for what the old gold leaves (server figures of the preview); returns the draft.
function New-OgInvoiceDraft($Invoice) {
    $p = Get-OgInvoicePreview $Invoice
    $rest = [decimal]$p.total - $(if ($p.oldGold) { [decimal]$p.oldGold.amount } else { [decimal]0 })
    $Invoice.tenders = @(if ($rest -gt 0) { [ordered]@{ mode = 'Card'; amount = $rest; bankAccountId = $og.Bank; reference = "RT-$ogTag" } })
    $d = Invoke-OgSales $og.Seller POST 'invoices' $Invoice
    Assert-Equal 201 $d.Code "invoice draft ($($d.Body))"
    $d.Json.data
}

function Wait-OgInvoice([string] $Id, [string] $What, [int] $Seconds = 120) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $x = Get-OgInvoice $Id
        if ($x.status -eq 'Posted' -and $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Posted') { return $x }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $Seconds s waiting for $What"
}

# A MetalCredit receipt of OLDGOLD 22K for the customer (OG-1 figures at gross 20 / less 0.5); returns the posted receipt.
# The Reporting service's own token (client nexora-reporting; the secret from configure-secrets.ps1, never printed) for the reconciliation probe.
function Get-OgReportingToken {
    $secret = Get-NexoraCredential 'ReportingServiceClientSecret'
    Assert-True ([bool]$secret) 'ReportingServiceClientSecret provisioned by configure-secrets.ps1'
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-reporting'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of nexora-reporting ($($t.Json.message))"
    $t.Json.data.accessToken
}

function New-OgCredit([string] $Customer, [decimal] $Gross = 20, [decimal] $Less = 0.5) {
    Complete-OgReceipt $og.Admin (New-OgReceipt $Customer 'MetalCredit' @((New-OgLine $Gross @{ lessWeight = $Less; testedPurityPercent = 91.6; deductionPercent = 1; purityId = $og.P22 })))
}

# A return body of B1 in gold: Cash (cash account) / Bank (bank transfer) / Gold ($Lines of @{ lotId; grossWeight }).
function New-OgReturn([string] $Customer, [decimal] $Fine, [string] $Mode, $Lines = @(), [hashtable] $Values = @{}) {
    $account = if ($Mode -eq 'Cash') { $og.Cash } elseif ($Mode -eq 'Bank') { $og.Bank } else { $null }
    $payment = if ($Mode -eq 'Cash') { 'Cash' } elseif ($Mode -eq 'Bank') { 'BankTransfer' } else { $null }
    $body = [ordered]@{ unitId = $og.B1; customerId = $Customer; metalId = $og.XAU; fineWeight = $Fine; mode = $Mode; paymentMode = $payment; bankAccountId = $account
        paymentReference = $null; note = 'RT balance return'; lines = @($Lines) }
    foreach ($k in $Values.Keys) { $body[$k] = $Values[$k] }
    $body
}

function Get-OgReturn([string] $Id, $User = $null) {
    if (-not $User) { $User = $og.Admin }
    $r = Invoke-OgAs $User GET "returns/$Id"
    Assert-Equal 200 $r.Code "old-gold return $Id ($($r.Body))"
    $r.Json.data
}

function Get-OgReturnPreview($Body, $ReturnId = $null) {
    $p = Invoke-OgAs $og.Admin POST 'returns/preview' @{ 'return' = $Body; returnId = $ReturnId }
    Assert-Equal 200 $p.Code "return preview ($($p.Body))"
    $p.Json.data
}

function New-OgReturnDraft($Body, $User = $null) {
    if (-not $User) { $User = $og.Admin }
    $r = Invoke-OgAs $User POST 'returns' $Body
    Assert-Equal 201 $r.Code "return draft ($($r.Body))"
    $r.Json.data
}

function Invoke-OgReturnPost($User, [string] $Id) { Invoke-OgAs $User POST "returns/$Id/post" @{ rowVersion = (Get-OgReturn $Id).rowVersion } }

function Wait-OgReturn([string] $Id, [scriptblock] $Test, [string] $What, [int] $Seconds = 120) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Test (Get-OgReturn $Id)) { return }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $Seconds s waiting for $What"
}

function Format-OgReturnNumber([int] $Sequence) { 'OGR/{0}/{1:0000}' -f $ogFy, $Sequence }

# The 24K board rate set and seen by Sales (its rates are cached).
function Set-OgBoardRate([decimal] $Rate24) {
    $r = Invoke-InvAs $og.Admin POST "$InvApi/board-rates" @{ metalId = $og.XAU; effectiveAt = $null; entries = @(@{ purityId = $og.P24; ratePerGram = $Rate24 }); note = "RT OG $Rate24" }
    Assert-Equal 201 $r.Code "board rate 24K $Rate24 ($($r.Body))"
    Wait-Until { (Format-OgMoney @((Invoke-OgSales $og.Seller GET 'form/rates').Json.data | Where-Object purityCode -eq '24K')[0].ratePerGram) -eq (Format-OgMoney $Rate24) } 30 "24K at $Rate24 for Sales"
}

Invoke-TestCase 'OG-12' 'C14b schema and EX-1 (s2.3): return tables, guards, grants, Inventory CustomerMetalIssue type, template v3 (112 rules), invoice mappings with the old-gold components; C1''s 17.683 g (OG-1) applied on a NECKLACE 22K net 21.000 at 13,260 -> metal value 2,78,460.00, covered net 19.305, OldGold tender 2,55,984.30, carried 2,55,987.60 released, gain 3.30; balance 0; ledger row of the invoice; journal Dr payable 2141 2,55,987.60 / Cr gain 3.30' {
    Assert-Equal 'old_gold_return_lines,old_gold_returns' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'sales' and table_name like 'old_gold_return%' order by table_name;" -Scalar -Database $ogDb) -join ',') 'return tables'
    Assert-Equal '2' (Get-OgScalar "select count(*) from pg_trigger where tgname in ('old_gold_returns_guard','old_gold_return_lines_guard') and not tgisinternal;") 'return guard triggers'
    Assert-Equal '1|1|1|1' (Get-OgScalar "select (select count(*) from pg_constraint where conname = 'ck_sales_accounting_events_owner' and pg_get_constraintdef(oid) like '%old_gold_return_id%')||'|'||(select count(*) from pg_indexes where indexname = 'ux_old_gold_returns_number')||'|'||(select count(*) from pg_indexes where indexname = 'ux_old_gold_return_lines_lot')||'|'||(select count(*) from pg_constraint where conname = 'ck_document_sequences_type' and pg_get_constraintdef(oid) like '%OldGoldReturn''%');") 'accounting events owned by a return; unique numbers; a lot once per return; the OGR sequence'
    Assert-Equal 'false|true|true' (Get-OgScalar "select has_table_privilege('nexora_sales_app','sales.old_gold_returns','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.old_gold_return_lines','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.old_gold_returns','UPDATE');") 'runtime grants (returns never deleted, draft lines replaced)'
    Assert-Equal '1|1' (Get-InvScalar "select (select count(*) from pg_constraint where conname = 'ck_stock_documents_type' and pg_get_constraintdef(oid) like '%CustomerMetalIssue%')||'|'||(select count(*) from pg_constraint where conname = 'ck_stock_movements_type' and pg_get_constraintdef(oid) like '%CustomerMetalIssue%');") 'Inventory document and movement type CustomerMetalIssue'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-inventory' and key = 'numbering.stock-customer-metal.format' and active;" 'nexora_config') -eq '1' } 60 'Inventory CMI numbering setting'
    Wait-Until { (Get-SqlScalar "select count(*) from acctcfg.mapping_set_templates where code = 'JEWELLERY-RETAIL-IND-AS' and version = 3;" 'nexora_acct_config') -eq '1' } 60 'template v3 loaded'
    Assert-Equal '112|19|4' (Get-SqlScalar "select (select count(*) from acctcfg.mapping_set_template_rules r where r.template_id = t.id)||'|'||(select count(distinct r.event_code) from acctcfg.mapping_set_template_rules r where r.template_id = t.id)||'|'||(select count(*) from acctcfg.mapping_set_template_rules r where r.template_id = t.id and r.component like 'OldGold%') from acctcfg.mapping_set_templates t where t.code = 'JEWELLERY-RETAIL-IND-AS' and t.version = 3;" 'nexora_acct_config') 'template v3: 112 rules over 19 events, 4 of them the invoice''s old-gold components'

    $og.Seller = New-InvUser $ogTag $og.Company 'seller' @('sales.invoice.view', 'sales.invoice.create', 'sales.invoice.post', 'inventory.cost.view', 'sales.oldgold.view')
    $og.Huid = 0
    foreach ($a in @(@('Sales', '4100'), @('Tax', '2131'), @('RoundOff', '4910'), @('Cogs', '5100'), @('Exchange', '4200'))) {
        $og[$a[0]] = Get-OgAccount $a[1]
        Assert-True ([bool]$og[$a[0]]) "standard chart account $($a[1])"
    }
    # Gains and losses of old gold on 4200 (a test choice), apart from the round-off on 4910, so each journal check reads one figure.
    $inv = 'SALES_TAX_INVOICE_POSTED'
    $rules = @(@($inv, 'MetalValue', 'Cr', $og.Sales), @($inv, 'ValueAddition', 'Cr', $og.Sales), @($inv, 'MakingCharges', 'Cr', $og.Sales), @($inv, 'StoneValue', 'Cr', $og.Sales),
        @($inv, 'HallmarkCharges', 'Cr', $og.Sales), @($inv, 'ServiceCharges', 'Cr', $og.Sales), @($inv, 'Discount', 'Dr', $og.Sales), @($inv, 'CGST', 'Cr', $og.Tax), @($inv, 'SGST', 'Cr', $og.Tax),
        @($inv, 'IGST', 'Cr', $og.Tax), @($inv, 'RoundOffCredit', 'Cr', $og.RoundOff), @($inv, 'RoundOffDebit', 'Dr', $og.RoundOff), @($inv, 'Gross', 'Dr', 'PartyControl'),
        @($inv, 'Tendered', 'Dr', 'BankAccount'), @($inv, 'Tendered', 'Cr', 'PartyControl'), @($inv, 'OldGoldTendered', 'Cr', 'PartyControl'), @($inv, 'OldGoldApplied', 'Dr', $og.Payable),
        @($inv, 'OldGoldGain', 'Cr', $og.Exchange), @($inv, 'OldGoldLoss', 'Dr', $og.Exchange),
        @('STOCK_ISSUED_FOR_SALE', 'CostOfSales', 'Dr', $og.Cogs), @('STOCK_ISSUED_FOR_SALE', 'InventoryIssued', 'Cr', $og.Stock),
        @('OLD_GOLD_BALANCE_RETURNED', 'PayableSettled', 'Dr', $og.Payable), @('OLD_GOLD_BALANCE_RETURNED', 'PaidOut', 'Cr', 'BankAccount'),
        @('OLD_GOLD_BALANCE_RETURNED', 'InventoryIssued', 'Cr', $og.Stock), @('OLD_GOLD_BALANCE_RETURNED', 'ReturnGain', 'Cr', $og.Exchange), @('OLD_GOLD_BALANCE_RETURNED', 'ReturnLoss', 'Dr', $og.Exchange))
    foreach ($rule in $rules) {
        $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Role'; accountRole = $rule[3] }
        if ($rule[3] -notin 'PartyControl', 'BankAccount') { $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $rule[3] } }
        $r = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[2]) ($($r.Body))"
    }

    Assert-Equal '17.683|255987.60' (Get-OgBalance $og.C1) 'C1''s balance at B1 from OG-1'
    $og.Tags = @(New-OgPieces @(21, 15, 5, 3, 3))
    $balances = Invoke-OgSales $og.Seller GET "form/old-gold-balance?customerId=$($og.C1)&unitId=$($og.B1)"
    Assert-Equal 200 $balances.Code "old-gold balances for the invoice ($($balances.Body))"
    Assert-Equal 'XAU|17.683|255987.60' "$(@($balances.Json.data)[0].metalCode)|$(Format-OgWeight @($balances.Json.data)[0].fineWeight)|$(Format-OgMoney @($balances.Json.data)[0].carriedValue)" 'the invoice drawer offers C1''s 17.683 g'

    $invoice = New-OgInvoice @($og.Tags[0]) $og.C1 17.683
    $p = Get-OgInvoicePreview $invoice
    Assert-Equal '278460.00|19.305|255984.30' "$(Format-OgMoney $p.lines[0].metalValue)|$(Format-OgWeight $p.lines[0].oldGoldCoveredNet)|$(Format-OgMoney $p.lines[0].oldGoldCoveredValue)" 'EX-1 line: metal value, covered net and value'
    Assert-Equal '17.683|255984.30|17.683|255987.60|3.30' "$(Format-OgWeight $p.oldGold.fineWeight)|$(Format-OgMoney $p.oldGold.amount)|$(Format-OgWeight $p.oldGold.balanceFine)|$(Format-OgMoney $p.oldGold.carriedReleased)|$(Format-OgMoney $p.oldGold.gainLoss)" 'EX-1 preview: applied, tender, balance, carried released, gain'
    $d = New-OgInvoiceDraft $invoice
    $post = Invoke-OgSales $og.Seller POST "invoices/$($d.id)/post" @{ rowVersion = $d.rowVersion }
    Assert-Equal 200 $post.Code "EX-1 posted ($($post.Body))"
    $x = Wait-OgInvoice $d.id 'EX-1 posted, issued and journalled'
    $tender = @($x.tenders | Where-Object mode -eq 'OldGold')[0]
    Assert-Equal '255984.30|17.683|255987.60' "$(Format-OgMoney $tender.amount)|$(Format-OgWeight $tender.oldGoldFine)|$(Format-OgMoney $tender.oldGoldCarried)" 'the OldGold tender with the carried value released'
    Assert-Equal '0.000|0.00' (Get-OgBalance $og.C1) 'C1''s balance used up'
    Assert-Equal "SalesInvoice|$($x.number)|-17.683|-255987.60" (Get-OgScalar "select source_type||'|'||source_number||'|'||fine_weight::numeric(14,3)||'|'||carried_value::numeric(19,2) from sales.customer_metal_ledger where source_id = '$($d.id)';") 'ledger row of the invoice'
    Assert-Equal '255987.60|0.00' (Get-OgPosting $d.id $og.Payable) 'journal Dr old gold payable 2141 = carried released'
    Assert-Equal '0.00|3.30' (Get-OgPosting $d.id $og.Exchange) 'journal Cr exchange gain 3.30'
    $og.Ex1 = $x
}

Invoke-TestCase 'OG-13' 'EX-2 (s2.3) and the invoice rules: a new 17.683 g credit; 17.683 g on a 15.000 g necklace 400 old_gold_exceeds_metal (lines give 13.740); 13.740 g applied -> 1,98,900.00 tender, carried 1,98,906.84, gain 6.84, rest 3.943 g / 57,080.76; 3.944 g on another invoice 409 balance_insufficient; a walk-in invoice with old gold 400; two invoices applying the same balance posted at the same moment -> one posted, one 409' {
    $credit = New-OgCredit $og.C1
    Assert-Equal '17.683|255987.60' "$(Format-OgWeight $credit.creditedFineWeight)|$(Format-OgMoney $credit.totalValue)" 'C1 credited 17.683 g for 2,55,987.60 again'
    Assert-InvError (Invoke-OgSales $og.Seller POST 'invoices/preview' @{ invoice = (New-OgInvoice @($og.Tags[1]) $og.C1 17.683); invoiceId = $null }) 400 'sales.invoice.old_gold_exceeds_metal' 'more fine than the lines give'
    $invoice = New-OgInvoice @($og.Tags[1]) $og.C1 13.740
    $p = Get-OgInvoicePreview $invoice
    Assert-Equal '198900.00|15.000|198900.00|198906.84|6.84' "$(Format-OgMoney $p.lines[0].metalValue)|$(Format-OgWeight $p.lines[0].oldGoldCoveredNet)|$(Format-OgMoney $p.oldGold.amount)|$(Format-OgMoney $p.oldGold.carriedReleased)|$(Format-OgMoney $p.oldGold.gainLoss)" 'EX-2 preview'
    $d = New-OgInvoiceDraft $invoice
    Assert-Equal 200 (Invoke-OgSales $og.Seller POST "invoices/$($d.id)/post" @{ rowVersion = $d.rowVersion }).Code 'EX-2 posted'
    $x = Wait-OgInvoice $d.id 'EX-2 posted, issued and journalled'
    Assert-Equal '3.943|57080.76' (Get-OgBalance $og.C1) 'rest 3.943 g carried 57,080.76'
    Assert-Equal '198906.84|0.00' (Get-OgPosting $d.id $og.Payable) 'journal Dr 2141 = 1,98,906.84'
    Assert-Equal '0.00|6.84' (Get-OgPosting $d.id $og.Exchange) 'journal Cr gain 6.84'
    $og.Ex2 = $x

    Assert-InvError (Invoke-OgSales $og.Seller POST 'invoices/preview' @{ invoice = (New-OgInvoice @($og.Tags[2]) $og.C1 3.944); invoiceId = $null }) 409 'sales.old_gold.balance_insufficient' 'more than the open balance'
    Assert-InvError (Invoke-OgSales $og.Seller POST 'invoices' (New-OgInvoice @($og.Tags[2]) $null 1)) 400 'sales.invoice.old_gold_invalid' 'a walk-in invoice with old gold'
    Assert-InvError (Invoke-OgSales $og.Seller POST 'invoices/preview' @{ invoice = (New-OgInvoice @($og.Tags[2]) $og.C2 0.5); invoiceId = $null }) 409 'sales.old_gold.balance_insufficient' 'a customer without a balance'

    $c2 = New-OgCredit $og.C2 2 0
    $fine = [decimal]$c2.creditedFineWeight
    $drafts = @((New-OgInvoiceDraft (New-OgInvoice @($og.Tags[3]) $og.C2 $fine)), (New-OgInvoiceDraft (New-OgInvoice @($og.Tags[4]) $og.C2 $fine)))
    Add-Type -AssemblyName System.Net.Http
    $client = [System.Net.Http.HttpClient]::new()
    try {
        $tasks = @(foreach ($dr in $drafts) {
                $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "$GatewayUrl/api/v1/sales/invoices/$($dr.id)/post")
                $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $og.Seller.Token)
                $request.Content = [System.Net.Http.StringContent]::new((@{ rowVersion = $dr.rowVersion } | ConvertTo-Json -Compress), [Text.Encoding]::UTF8, 'application/json')
                $client.SendAsync($request)
            })
        $null = [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks, 90000)
        $codes = @($tasks | ForEach-Object { [int]$_.Result.StatusCode }) | Sort-Object
    }
    finally { $client.Dispose() }
    Assert-Equal '200,409' ($codes -join ',') "two invoices on one balance at the same moment: one posted, one conflict"
    $states = @($drafts | ForEach-Object { (Get-OgInvoice $_.id).status }) | Sort-Object
    Assert-Equal 'Draft,Posted' ($states -join ',') 'the loser stays a draft'
    Assert-Equal '0.000|0.00' (Get-OgBalance $og.C2) 'C2''s balance debited once'
    Assert-Equal '1' (Get-OgScalar "select count(*) from sales.customer_metal_ledger l join sales.sales_invoices i on i.id = l.source_id where l.customer_id = '$($og.C2)' and l.source_type = 'SalesInvoice';") 'one ledger debit'
    $loser = Get-OgInvoice @($drafts | Where-Object { (Get-OgInvoice $_.id).status -eq 'Draft' })[0].id
    Assert-Equal 200 (Invoke-OgSales $og.Seller POST "invoices/$($loser.id)/cancel" @{ rowVersion = $loser.rowVersion }).Code 'the loser cancelled'
}

Invoke-TestCase 'OG-14' 'Cash return (s3.1): C1''s rest 3.943 g at 24K 14,500 -> fine rate 14,514.51, amount 57,230.71, carried 57,080.76, loss 149.95; the cash payout limit 422 cash_limit at Post (audited); posted OGR/yy-yy/0001; balance 0, ledger row; journal Dr 2141 57,080.76 / Cr cash 57,230.71 / Dr loss 149.95; more than the balance 409; bank mode from a cash account 400; Gold with no lot 400; print of the posted return only; list and detail' {
    $body = New-OgReturn $og.C1 3.943 'Cash'
    $refused = Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused'
    try {
        Set-OgBoardRate 14500
        $p = Get-OgReturnPreview $body
        Assert-Equal 'XAU|3.943|3.943|57080.76|24K|14500.00|14514.51|57230.71|57080.76|-149.95' ("$($p.metalCode)|$(Format-OgWeight $p.balanceFine)|$(Format-OgWeight $p.availableFine)|$(Format-OgMoney $p.balanceCarriedValue)|$($p.basisPurityCode)|$(Format-OgMoney $p.basisRate)" +
            "|$(Format-OgMoney $p.fineRate)|$(Format-OgMoney $p.amount)|$(Format-OgMoney $p.carriedReleased)|$(Format-OgMoney $p.gainLoss)") 'cash return preview'
        Assert-InvError (Invoke-OgAs $og.Admin POST 'returns/preview' @{ 'return' = (New-OgReturn $og.C1 3.944 'Cash'); returnId = $null }) 409 'sales.old_gold.balance_insufficient' 'more than the balance'
        Assert-InvError (Invoke-OgAs $og.Admin POST 'returns' (New-OgReturn $og.C1 1 'Bank' @() @{ bankAccountId = $og.Cash })) 400 'sales.old_gold.account_invalid' 'bank transfer from the cash account'
        Assert-InvError (Invoke-OgAs $og.Admin POST 'returns' (New-OgReturn $og.C1 1 'Gold')) 400 'sales.old_gold.return_lot_invalid' 'gold without a lot'
        Assert-InvError (Invoke-OgAs $og.Admin POST 'returns' (New-OgReturn $og.C1 1 'Cash' @() @{ customerId = $og.WalkIn })) 400 'sales.old_gold.customer_invalid' 'the walk-in customer'

        $d = New-OgReturnDraft $body
        Assert-Equal "Draft|Cash|3.943|57230.71|" "$($d.status)|$($d.mode)|$(Format-OgWeight $d.fineWeight)|$(Format-OgMoney $d.amount)|$($d.number)" 'cash return draft, not numbered'
        Assert-Equal 409 (Invoke-OgAs $og.Admin GET "returns/$($d.id)/print").Code 'no print of a draft'
        Set-OgSetting 'sales.old-gold.cash-payout-limit' 50000
        Assert-InvError (Invoke-OgReturnPost $og.Admin $d.id) 422 'sales.old_gold.cash_limit' 'cash return above the payout limit'
        Wait-Until { (Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused') -gt $refused } 30 'refusal audited'
        Assert-Equal 'Draft' (Get-OgReturn $d.id).status 'still a draft'
        Set-OgSetting 'sales.old-gold.cash-payout-limit' 0
        Wait-Until { (Invoke-OgReturnPost $og.Admin $d.id).Code -eq 200 } 30 'posted with the limit off'
        Wait-OgReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } 'cash return posted and journalled'
    }
    finally {
        Set-OgSetting 'sales.old-gold.cash-payout-limit' $null
        Set-OgBoardRate 14462
    }
    $r = Get-OgReturn $d.id
    Assert-Equal "$(Format-OgReturnNumber 1)|Posted|None|57230.71|57080.76|-149.95|14514.51" "$($r.number)|$($r.status)|$($r.stockStatus)|$(Format-OgMoney $r.amount)|$(Format-OgMoney $r.carriedReleased)|$(Format-OgMoney $r.gainLoss)|$(Format-OgMoney $r.fineRate)" 'OGR/yy-yy/0001 posted with its figures'
    Assert-Equal '0.000|0.00' (Get-OgBalance $og.C1) 'C1''s balance returned in full'
    Assert-Equal "OldGoldReturn|$($r.number)|-3.943|-57080.76" (Get-OgScalar "select source_type||'|'||source_number||'|'||fine_weight::numeric(14,3)||'|'||carried_value::numeric(19,2) from sales.customer_metal_ledger where source_id = '$($r.id)';") 'ledger row of the return'
    Assert-Equal '57080.76|0.00' (Get-OgPosting $r.id $og.Payable) 'journal Dr 2141 = carried released'
    Assert-Equal '0.00|57230.71' (Get-OgPosting $r.id $og.CashLedger) 'journal Cr cash = amount paid'
    Assert-Equal '149.95|0.00' (Get-OgPosting $r.id $og.Exchange) 'journal Dr loss 149.95'
    Assert-Equal 200 (Invoke-OgAs $og.Admin GET "returns/$($r.id)/print").Code 'print of the posted return'
    Wait-Until { (Get-OgAuditCount $r.id 'sales.old-gold-return.posted') -eq 1 } 30 'posting audited'
    $list = Invoke-OgAs $og.Admin GET "returns?search=$([uri]::EscapeDataString($r.number))&pageSize=100"
    Assert-Equal "200|1|Cash|$($r.number)" "$($list.Code)|$($list.Json.data.totalCount)|$($list.Json.data.items[0].mode)|$($list.Json.data.items[0].number)" 'list by number'
    $og.CashReturn = $r
}

Invoke-TestCase 'OG-15' 'Gold return (s3.2): a lot of 3.963 g at 99.5 % (fine 3.943) from a C2 PayOut; C3 credited; 3.943 g returned in gold -> weight mismatch 400 (3.900 g of the lot); the OG-1 lot issued to the karigar 400 return_lot_invalid; posted OGR/yy-yy/0002, Inventory CustomerMetalIssue CMI/yy-yy/0001 gives the lot out at the pool average (cost per line); gain / loss = carried - cost; journal Dr 2141 carried / Cr stock 1131 cost / the difference; pool - fine / - cost' {
    $source = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 3.963 @{ testedPurityPercent = 99.5; deductionPercent = 1 })) 'BankTransfer')
    $lot = $source.lines[0].lotId
    Assert-Equal '3.963|3.943' (Get-InvScalar "select open_gross_weight::numeric(12,3)||'|'||open_fine_weight::numeric(12,3) from inventory.stock_lots where id = '$lot';") 'the lot of 3.963 g at 99.5 % (fine 3.943)'
    $credit = New-OgCredit $og.C3 5 0
    $before = (Get-OgBalance $og.C3).Split('|')
    Assert-True ([decimal]$before[0] -ge 3.943) "C3 holds $($before[0]) g"

    $form = Invoke-OgAs $og.Admin GET "returns/form?unitId=$($og.B1)&customerId=$($og.C3)&metalId=$($og.XAU)"
    Assert-Equal 200 $form.Code "return form ($($form.Body))"
    Assert-True (@($form.Json.data.lots | Where-Object id -eq $lot).Count -eq 1 -and @($form.Json.data.lots | Where-Object id -eq $og.R1.lines[0].lotId).Count -eq 0) 'the form offers the showroom lot, not the lot at the karigar'
    Assert-Equal "$(Format-OgWeight $before[0])" (Format-OgWeight @($form.Json.data.balances)[0].availableFine) 'available fine in the form'

    Assert-InvError (Invoke-OgAs $og.Admin POST 'returns' (New-OgReturn $og.C3 3.943 'Gold' @(@{ lotId = $lot; grossWeight = 3.9 }))) 400 'sales.old_gold.return_weight_mismatch' 'lot fine 3.881 for a return of 3.943'
    Assert-InvError (Invoke-OgAs $og.Admin POST 'returns' (New-OgReturn $og.C3 3.943 'Gold' @(@{ lotId = $og.R1.lines[0].lotId; grossWeight = 3.963 }))) 400 'sales.old_gold.return_lot_invalid' 'the OG-1 lot issued to the karigar'
    Assert-InvError (Invoke-OgAs $og.Admin POST 'returns' (New-OgReturn $og.C3 3.943 'Gold' @(@{ lotId = $lot; grossWeight = 3.964 }))) 400 'sales.old_gold.return_lot_invalid' 'more than the lot holds'

    $body = New-OgReturn $og.C3 3.943 'Gold' @(@{ lotId = $lot; grossWeight = 3.963 })
    $p = Get-OgReturnPreview $body
    Assert-Equal "3.943|3.943|1|$(Format-OgMoney ([decimal]$p.carriedReleased))" "$(Format-OgWeight $p.lotFine)|$(Format-OgWeight $p.lines[0].fineWeight)|$(@($p.lines).Count)|$(Format-OgMoney $p.carriedReleased)" 'gold preview: lot fine and carried released'
    Assert-True ($null -eq $p.amount -and $null -eq $p.fineRate) 'no amount or fine rate in gold'
    $pool = (Get-OgPool).Split('|')
    $cost = [decimal]::Round([decimal]$pool[1] * 3.943 / [decimal]$pool[0], 2, [MidpointRounding]::AwayFromZero)
    $d = New-OgReturnDraft $body
    Assert-Equal 200 (Invoke-OgReturnPost $og.Admin $d.id).Code 'gold return submitted'
    Wait-OgReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Posted' } 'gold return posted, issued and journalled'
    $r = Get-OgReturn $d.id
    $carried = [decimal]$r.carriedReleased
    Assert-Equal "$(Format-OgReturnNumber 2)|CMI/$ogFy/0001|$(Format-OgMoney $cost)|$(Format-OgMoney $cost)|$(Format-OgMoney ($carried - $cost))|0.00" ("$($r.number)|$($r.stockDocumentNumber)|$(Format-OgMoney $r.cost)|$(Format-OgMoney $r.lines[0].cost)" +
        "|$(Format-OgMoney $r.gainLoss)|$(Format-OgMoney $r.amount)") 'OGR/yy-yy/0002, CMI/yy-yy/0001, cost at the pool average, gain / loss'
    Assert-Equal "CustomerMetalIssue|Posted|Sales|0.000|1" (Get-InvScalar "select d.document_type||'|'||d.status||'|'||d.source_module||'|'||(select open_gross_weight::numeric(12,3) from inventory.stock_lots where id = '$lot')||'|'||(select count(*) from inventory.stock_movements m where m.document_id = d.id and m.movement_type = 'CustomerMetalIssue') from inventory.stock_documents d where d.source_document_id = '$($r.id)';") 'Inventory: one CustomerMetalIssue, the lot given out'
    $after = (Get-OgPool).Split('|')
    Assert-Equal ('{0}|{1}' -f ([decimal]$pool[0] - 3.943).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture), (Format-OgMoney ([decimal]$pool[1] - $cost))) "$($after[0])|$($after[1])" 'the pool gives 3.943 g at its average'
    Assert-Equal ('{0}|{1}' -f ([decimal]$before[0] - 3.943).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture), (Format-OgMoney ([decimal]$before[1] - $carried))) (Get-OgBalance $og.C3) 'C3''s balance less 3.943 g and the carried value released'
    Assert-Equal "$(Format-OgMoney $carried)|0.00" (Get-OgPosting $r.id $og.Payable) 'journal Dr 2141 = carried'
    Assert-Equal "0.00|$(Format-OgMoney $cost)" (Get-OgPosting $r.id $og.Stock) 'journal Cr stock 1131 = cost'
    $diff = $carried - $cost
    $expected = if ($diff -ge 0) { "0.00|$(Format-OgMoney $diff)" } else { "$(Format-OgMoney (-$diff))|0.00" }
    Assert-Equal $expected (Get-OgPosting $r.id $og.Exchange) 'journal gain / loss = carried - cost'
    Write-Host ("      worked example: C3 {0} g / {1}; returned 3.943 g in gold (lot 3.963 g at 99.5 %); carried {2}; cost {3}; gain / loss {4}" -f $before[0], $before[1], (Format-OgMoney $carried), (Format-OgMoney $cost), (Format-OgMoney $diff)) -ForegroundColor DarkGray
    $og.GoldReturn = $r
    $og.GoldLot = $lot
}

Invoke-TestCase 'OG-16' 'Ledger rule and reconciliation (s4, check C): every balance = the sum of its ledger rows (fine and carried); every ledger row names its posted source; GL old gold payable 2141 = the sum of the carried values of the company; posted returns, ledger rows and return lines refused by direct SQL as the runtime role; OGR numbers contiguous' {
    Assert-Equal '0' (Get-OgScalar "select count(*) from sales.customer_metal_balances b where b.organization_id = '$($og.Company)' and (b.fine_weight <> (select coalesce(sum(l.fine_weight), 0) from sales.customer_metal_ledger l where l.balance_id = b.id) or b.carried_value <> (select coalesce(sum(l.carried_value), 0) from sales.customer_metal_ledger l where l.balance_id = b.id));") 'every balance = the sum of its ledger rows'
    Assert-Equal '0' (Get-OgScalar ("select count(*) from sales.customer_metal_ledger l where l.organization_id = '$($og.Company)' and not (" +
            "(l.source_type = 'OldGoldReceipt' and exists (select 1 from sales.old_gold_receipts r where r.id = l.source_id and r.status = 'Posted' and r.number = l.source_number)) or " +
            "(l.source_type = 'SalesInvoice' and exists (select 1 from sales.sales_invoices i where i.id = l.source_id and i.status = 'Posted' and i.number = l.source_number)) or " +
            "(l.source_type = 'OldGoldReturn' and exists (select 1 from sales.old_gold_returns r where r.id = l.source_id and r.status = 'Posted' and r.number = l.source_number)));")) 'every ledger row names its posted source'
    $carried = Get-OgScalar "select coalesce(sum(carried_value), 0)::numeric(19,2) from sales.customer_metal_balances where organization_id = '$($og.Company)';"
    $gl = Get-OgEngineScalar "select coalesce(sum(credit - debit), 0)::numeric(19,2) from engine.gl_entries where organization_id = '$($og.Company)' and ledger_account_id = '$($og.Payable)';"
    Assert-Equal $carried $gl 'GL 2141 = the sum of the carried values'
    Write-Host "      check C: carried values $carried = GL 2141 $gl" -ForegroundColor DarkGray

    $role = 'SET ROLE nexora_sales_app;'
    $id = $og.GoldReturn.id
    $checks = @(
        @("$role update sales.old_gold_returns set fine_weight = fine_weight + 1 where id = '$id';", 'posted return fine'),
        @("$role update sales.old_gold_returns set note = 'changed' where id = '$id';", 'posted return note'),
        @("$role update sales.old_gold_returns set cost = cost + 1 where id = '$id';", 'cost set twice'),
        @("$role delete from sales.old_gold_returns where id = '$id';", 'return delete'),
        @("$role update sales.old_gold_return_lines set gross_weight = gross_weight + 1 where return_id = '$id';", 'posted line weight'),
        @("$role update sales.old_gold_return_lines set cost = cost + 1 where return_id = '$id';", 'line cost set twice'),
        @("$role delete from sales.old_gold_return_lines where return_id = '$id';", 'posted line delete'),
        @("$role update sales.customer_metal_ledger set fine_weight = 0 where source_id = '$id';", 'ledger row update'))
    foreach ($c in $checks) {
        $x = Invoke-Sql $c[0] -Database $ogDb -AllowFailure
        Assert-True ($x.Code -ne 0) "$($c[1]) refused ($($x.Output))"
    }
    Assert-Equal "$(Format-OgReturnNumber 1),$(Format-OgReturnNumber 2)" ((Invoke-Sql "select number from sales.old_gold_returns where organization_id = '$($og.Company)' and number is not null order by number;" -Scalar -Database $ogDb) -join ',') 'OGR numbers contiguous from 0001'
}

Invoke-TestCase 'OG-17' 'Permissions and scope of returns: the viewer lists and reads without cost, carried value or gain / loss and is refused create, post, export and print; the clerk without sales.oldgold.return 403; an outsider 403; the B2 user sees no B1 return (404) and is refused the B1 form (403); a draft updated with a stale row version 409, cancelled, not postable; export audited' {
    $r = $og.CashReturn
    Assert-Equal 200 (Invoke-OgAs $og.Viewer GET 'returns?pageSize=100').Code 'viewer lists returns'
    $v = Get-OgReturn $og.GoldReturn.id $og.Viewer
    Assert-True ($null -eq $v.carriedReleased -and $null -eq $v.cost -and $null -eq $v.gainLoss -and $null -eq $v.lines[0].cost) 'cost, carried value and gain / loss hidden without inventory.cost.view'
    Assert-Equal 403 (Invoke-OgAs $og.Viewer POST 'returns' (New-OgReturn $og.C3 0.1 'Bank')).Code 'viewer create'
    Assert-Equal 403 (Invoke-OgAs $og.Viewer POST "returns/$($r.id)/post" @{ rowVersion = $r.rowVersion }).Code 'viewer post'
    Assert-Equal 403 (Invoke-OgAs $og.Viewer GET 'returns/export').Code 'viewer export'
    Assert-Equal 403 (Invoke-OgAs $og.Viewer GET "returns/$($r.id)/print").Code 'viewer print'
    Assert-Equal 403 (Invoke-OgAs $og.Clerk POST 'returns' (New-OgReturn $og.C3 0.1 'Bank')).Code 'clerk without sales.oldgold.return'
    Assert-Equal 403 (Invoke-OgAs $og.Clerk GET "returns/form?unitId=$($og.B1)&customerId=$($og.C3)").Code 'clerk form'
    Assert-Equal 403 (Invoke-OgAs $og.Outsider GET 'returns?pageSize=100').Code 'outsider list'

    $mine = @((Invoke-OgAs $og.B2User GET 'returns?pageSize=100').Json.data.items | Where-Object { $_ })
    Assert-Equal 0 @($mine | Where-Object unitId -ne $og.B2).Count 'the B2 user sees no B1 return'
    Assert-Equal 404 (Invoke-OgAs $og.B2User GET "returns/$($r.id)").Code 'a B1 return for the B2 user'
    Assert-Equal 403 (Invoke-OgAs $og.B2User GET "returns/form?unitId=$($og.B1)&customerId=$($og.C3)").Code 'the B1 form for the B2 user (no return key, no B1 scope)'

    $d = New-OgReturnDraft (New-OgReturn $og.C3 0.1 'Bank')
    $u = Invoke-OgAs $og.Admin PUT "returns/$($d.id)" @{ 'return' = (New-OgReturn $og.C3 0.2 'Bank'); rowVersion = $d.rowVersion }
    Assert-Equal 200 $u.Code "draft updated ($($u.Body))"
    Assert-Equal '0.200' (Format-OgWeight $u.Json.data.fineWeight) 'new fine weight'
    Assert-Equal 409 (Invoke-OgAs $og.Admin PUT "returns/$($d.id)" @{ 'return' = (New-OgReturn $og.C3 0.3 'Bank'); rowVersion = $d.rowVersion }).Code 'stale row version'
    $c = Invoke-OgAs $og.Admin POST "returns/$($d.id)/cancel" @{ rowVersion = $u.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($c.Code)|$($c.Json.data.status)" 'draft cancelled'
    Assert-InvError (Invoke-OgAs $og.Admin POST "returns/$($d.id)/post" @{ rowVersion = $c.Json.data.rowVersion }) 409 'sales.status_invalid' 'a cancelled return is not posted'

    $exported = Get-OgOrgAuditCount 'sales.old-gold-returns.exported'
    Assert-Equal 200 (Invoke-OgAs $og.Admin GET 'returns/export').Code 'export'
    Wait-Until { (Get-OgOrgAuditCount 'sales.old-gold-returns.exported') -gt $exported } 30 'export audited'
}

Invoke-TestCase 'OG-19' 'Cash payout limit with receipts and returns together (G3-C14b item 3, OG-R6): for one customer on one day the cash of old-gold purchases and of cash balance returns is added up over every branch - C4 paid in cash for old gold at B2, then a cash return at B1 reaching the limit -> 422 cash_limit naming the B2 purchase as earlier; under a higher limit the return posts; then a cash purchase at B2 -> 422 naming purchase + return as earlier; a bank return is not limited; refusals audited (the balance is held at B1)' {
    $c = New-RtParty $og.Admin @{ partyType = 'Customer'; creditDays = 0; receivableAccountId = $og.Receivable; code = "C4-$ogTag"; name = "RT seller C4 $ogTag"; registrationType = 'Consumer' }
    Assert-Equal 201 $c.Code "customer C4 ($($c.Body))"
    $og.C4 = $c.Json.data.id
    $null = New-OgCredit $og.C4 5 0
    $atB2 = @{ unitId = $og.B2; locationId = $og.B2Showroom }
    $inr = [Globalization.CultureInfo]::GetCultureInfo('en-IN')
    $refused = Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused'
    try {
        Set-OgSetting 'sales.old-gold.cash-payout-limit' 15000
        $purchase = Complete-OgReceipt $og.B2User (New-OgReceipt $og.C4 'PayOut' @((New-OgLine 0.7)) 'Cash' $atB2)
        $r = [decimal]$purchase.totalValue
        Assert-True ($purchase.unitId -eq $og.B2 -and $r -lt 15000) "C4's cash purchase at B2 under the limit ($r)"
        $t = New-OgReturnDraft (New-OgReturn $og.C4 0.5 'Cash')
        $a = [decimal]$t.amount
        Assert-True ($a -lt 15000 -and $r + $a -ge 15000) "the cash return alone under the limit, with the purchase over it ($a)"
        $over = Invoke-OgReturnPost $og.Admin $t.id
        Assert-InvError $over 422 'sales.old_gold.cash_limit' 'cash return at B1 after the B2 cash purchase: receipts and returns count together'
        Assert-True ($over.Body -like "*$($r.ToString('N2', $inr))*") "the message names the B2 purchase as earlier ($($over.Body))"
        Assert-Equal 'Draft' (Get-OgReturn $t.id).status 'the return is still a draft'

        Set-OgSetting 'sales.old-gold.cash-payout-limit' ($r + $a + 1)
        Wait-Until { (Invoke-OgReturnPost $og.Admin $t.id).Code -eq 200 } 30 'cash return posted under the higher limit'
        Wait-OgReturn $t.id { param($x) $x.status -eq 'Posted' } 'cash return posted' | Out-Null
        $again = Invoke-OgRefused $og.B2User (New-OgReceipt $og.C4 'PayOut' @((New-OgLine 0.1)) 'Cash' $atB2)
        Assert-InvError $again 422 'sales.old_gold.cash_limit' 'a cash purchase at B2 after the purchase and the return'
        Assert-True ($again.Body -like "*$(($r + $a).ToString('N2', $inr))*") "the message names purchase + return as earlier ($($again.Body))"
        $bank = New-OgReturnDraft (New-OgReturn $og.C4 0.2 'Bank')
        Assert-Equal 200 (Invoke-OgReturnPost $og.Admin $bank.id).Code 'a bank return is not limited'
        Wait-OgReturn $bank.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } 'bank return posted' | Out-Null
        Wait-Until { (Get-OgOrgAuditCount 'sales.old-gold.cash-limit-refused') -ge ($refused + 2) } 30 'refusals audited'
    }
    finally { Set-OgSetting 'sales.old-gold.cash-payout-limit' $null }
}

Invoke-TestCase 'OG-20' 'Old gold on an invoice made from an order (G3-C14b item 5): C4''s Custom order (NECKLACE, the karat of the piece) marked ready; the invoice names the order and its line with the piece and applies 2.000 g of C4''s balance -> OldGold tender, posted, issued and journalled; the order line invoiced (order Invoiced); balance less 2.000 g and the carried value released; ledger row of the invoice; journal Dr payable = carried released' {
    $tag = @(New-OgPieces @(5))[0]
    $purity = Get-InvScalar "select purity_id from inventory.stock_pieces where organization_id = '$($og.Company)' and tag_no = '$tag';"
    $promised = [DateTime]::ParseExact($og.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(30).ToString('yyyy-MM-dd')
    $line = [ordered]@{ id = $null; description = 'RT OG order necklace'; categoryId = $og.NECKLACE; purityId = $(if ($purity) { $purity } else { $null }); estGrossWeight = 5; estNetWeight = 5; pieces = 1
        makingValue = $null; wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    $order = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/sales/orders" ([ordered]@{ unitId = $og.B1; customerId = $og.C4; orderType = 'Custom'; bookingDate = $og.Today; promisedDate = $promised
            karigarId = $null; rateOption = 'Unfixed'; note = 'RT OG order invoice'; lines = @($line) })
    Assert-Equal 201 $order.Code "C4's custom order draft ($($order.Body))"
    $confirmed = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/sales/orders/$($order.Json.data.id)/confirm" @{ rowVersion = $order.Json.data.rowVersion; advance = $null }
    Assert-Equal 200 $confirmed.Code "order confirmed ($($confirmed.Body))"
    $ready = Invoke-InvAs $og.Admin POST "$GatewayUrl/api/v1/sales/orders/$($order.Json.data.id)/ready" @{ rowVersion = $confirmed.Json.data.rowVersion }
    Assert-Equal '200|Ready' "$($ready.Code)|$($ready.Json.data.status)" "order marked ready ($($ready.Body))"
    $o = $ready.Json.data
    $orderLine = @($o.lines)[0].id

    $before = (Get-OgBalance $og.C4).Split('|')
    $invoice = New-OgInvoice @($tag) $og.C4 2
    $invoice.orderId = $o.id
    $invoice.lines[0]['orderLineId'] = $orderLine
    $p = Get-OgInvoicePreview $invoice
    Assert-Equal '2.000' (Format-OgWeight $p.oldGold.fineWeight) 'preview of the order invoice applies 2.000 g'
    $d = New-OgInvoiceDraft $invoice
    $post = Invoke-OgSales $og.Seller POST "invoices/$($d.id)/post" @{ rowVersion = $d.rowVersion }
    Assert-Equal 200 $post.Code "order invoice with old gold posted ($($post.Body))"
    $x = Wait-OgInvoice $d.id 'order invoice posted, issued and journalled'
    Assert-Equal "$($o.id)|$orderLine" "$($x.orderId)|$(@($x.lines)[0].orderLineId)" 'the invoice names the order and its line'
    $tender = @($x.tenders | Where-Object mode -eq 'OldGold')[0]
    Assert-Equal '2.000' (Format-OgWeight $tender.oldGoldFine) 'OldGold tender of 2.000 g'
    $carried = [decimal]$tender.oldGoldCarried
    Assert-Equal 'Invoiced' (Invoke-InvAs $og.Admin GET "$GatewayUrl/api/v1/sales/orders/$($o.id)").Json.data.status 'the order line invoiced, order Invoiced'
    Assert-Equal ('{0}|{1}' -f ([decimal]$before[0] - 2).ToString('0.000', [Globalization.CultureInfo]::InvariantCulture), (Format-OgMoney ([decimal]$before[1] - $carried))) (Get-OgBalance $og.C4) 'C4''s balance less 2.000 g and the carried value released'
    Assert-Equal "SalesInvoice|$($x.number)|-2.000|-$(Format-OgMoney $carried)" (Get-OgScalar "select source_type||'|'||source_number||'|'||fine_weight::numeric(14,3)||'|'||carried_value::numeric(19,2) from sales.customer_metal_ledger where source_id = '$($d.id)';") 'ledger row of the order invoice'
    Assert-Equal "$(Format-OgMoney $carried)|0.00" (Get-OgPosting $d.id $og.Payable) 'journal Dr old gold payable = carried released'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'OG-18' 'Outage and refusal of a gold return: Inventory''s consumer held back (insert revoked) and the issue answered for branch B2 by the dev harness -> stock Failed with the reason, no journal; Retry stock -> Issued and journalled; the dead letter replayed -> one CMI document, one journal; Engine stopped -> a gold return issued with accounting Pending, Posted after the restart; a bank return 503 (account unknown) and still an unnumbered draft, posted after the restart' {
        $source = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 2.010 @{ testedPurityPercent = 99.5; deductionPercent = 1 })) 'BankTransfer')
        $lot = $source.lines[0].lotId
        $fine = [decimal](Get-InvScalar "select open_fine_weight::numeric(12,3) from inventory.stock_lots where id = '$lot';")
        $null = New-OgCredit $og.C3 5 0
        $d = New-OgReturnDraft (New-OgReturn $og.C3 $fine 'Gold' @(@{ lotId = $lot; grossWeight = 2.010 }))
        $revoked = $false
        $dead = $null
        try {
            Invoke-Sql 'REVOKE INSERT ON inventory.stock_documents FROM nexora_inventory_app;' -Database $InvDb | Out-Null
            $revoked = $true
            $since = (Get-Date).ToUniversalTime().AddSeconds(-5)
            Assert-Equal 200 (Invoke-OgReturnPost $og.Admin $d.id).Code 'gold return submitted'
            Wait-OgReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Pending' } 'numbered, stock pending'
            Wait-Until {
                $script:ogReturnDead = @((Invoke-Api GET "$InventoryUrl/api/v1/admin/dead-letters?limit=200").Json.data | Where-Object { $_.messageType -like '*OldGoldReturnIssuedV1*' -and [datetimeoffset]$_.failedAt -gt $since -and -not $_.replayPending })
                $script:ogReturnDead.Count -ge 1
            } 90 'return issue dead-lettered in Inventory'
            $dead = $script:ogReturnDead[0].id
            Invoke-Sql 'GRANT INSERT ON inventory.stock_documents TO nexora_inventory_app;' -Database $InvDb | Out-Null
            $revoked = $false
        }
        finally {
            if ($revoked) { Invoke-Sql 'GRANT INSERT ON inventory.stock_documents TO nexora_inventory_app;' -Database $InvDb | Out-Null }
        }
        $r = Get-OgReturn $d.id
        $payload = @{ organizationId = $og.Company; returnId = $r.id; number = $r.number; unitId = $og.B2; metalId = $og.XAU; returnDate = $r.returnDate
            lines = @(@{ lineId = $r.lines[0].id; lineNo = 1; lotId = $lot; grossWeight = 2.010; fineWeight = $fine }) }
        $h = Invoke-Api POST $ogHarness (@{ contract = 'OldGoldReturnIssuedV1'; payload = $payload; eventId = $null } | ConvertTo-Json -Compress -Depth 8)
        Assert-Equal 200 $h.Code "refusal asked ($($h.Body))"
        Wait-OgReturn $d.id { param($x) $x.stockStatus -eq 'Failed' } 'stock Failed'
        $failed = Get-OgReturn $d.id
        Assert-True ($failed.stockMessage -and $failed.accountingStatus -eq 'Pending') "reason kept, no accounting yet ($($failed.stockMessage) / $($failed.accountingStatus))"
        Assert-Equal '0' (Get-OgEngineScalar "select count(*) from engine.journals where source_document_id::text = '$($d.id)';") 'no journal while refused'
        # G3-C14b item 1: the gold return missing in Inventory is a stock leg of Sales' reconciliation source, which check K reads (RC-15: every leg is a K row).
        $legs = Invoke-InvProbe 'recon' (Get-OgReportingToken) @($og.Company, '2026-04-01', $og.Today)
        Assert-True ("$($legs['legdocs-Sales'])" -like "*OldGoldReturn:$($failed.number):Failed*") "check K's source lists the gold return with its failed stock leg ($($legs['legdocs-Sales']))"
        $retry = Invoke-OgAs $og.Admin POST "returns/$($d.id)/retry-stock" @{ rowVersion = $failed.rowVersion }
        Assert-Equal 200 $retry.Code "retry ($($retry.Body))"
        Wait-OgReturn $d.id { param($x) $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Posted' } 'issued and journalled after the retry'
        Wait-Until { (Get-OgAuditCount $d.id 'sales.old-gold-return.stock-retried') -ge 1 } 30 'retry audited'
        $legs = Invoke-InvProbe 'recon' (Get-OgReportingToken) @($og.Company, '2026-04-01', $og.Today)
        Assert-True ("$($legs['legdocs-Sales'])" -notlike "*$($failed.number)*") "no stock leg left for the issued return ($($legs['legdocs-Sales']))"
        Assert-Equal 202 (Invoke-Api POST "$InventoryUrl/api/v1/admin/dead-letters/$dead/replay").Code 'replay accepted'
        Start-Sleep -Seconds 5
        Assert-Equal '1|1' "$(Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($d.id)';")|$(Get-OgEngineScalar "select count(*) from engine.journals where source_document_id::text = '$($d.id)';")" 'replay: one CMI document, one journal'

        # Engine stopped (OldGoldExchange.md s6 row b): a gold return posts, is issued and waits for its journal; a bank return re-checks its
        # account through the Engine on post, so it is refused 503 and stays an unnumbered draft (as SO-12's advance), posted after the restart.
        $source2 = Complete-OgReceipt $og.Admin (New-OgReceipt $og.C2 'PayOut' @((New-OgLine 1.005 @{ testedPurityPercent = 99.5; deductionPercent = 1 })) 'BankTransfer')
        $lot2 = $source2.lines[0].lotId
        $fine2 = [decimal](Get-InvScalar "select open_fine_weight::numeric(12,3) from inventory.stock_lots where id = '$lot2';")
        $null = New-OgCredit $og.C3 5 0
        $e = New-OgReturnDraft (New-OgReturn $og.C3 $fine2 'Gold' @(@{ lotId = $lot2; grossWeight = 1.005 }))
        $b = New-OgReturnDraft (New-OgReturn $og.C3 0.5 'Bank')
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            $gp = Invoke-OgReturnPost $og.Admin $e.id
            Assert-Equal 200 $gp.Code "gold return posted with the Engine stopped ($($gp.Body))"
            Wait-OgReturn $e.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Issued' -and $x.accountingStatus -eq 'Pending' } 'issued, accounting pending'
            Assert-Equal 503 (Invoke-OgReturnPost $og.Admin $b.id).Code 'bank return refused with the Engine stopped (account unknown)'
            $bd = Get-OgReturn $b.id
            Assert-True ($bd.status -eq 'Draft' -and -not $bd.number) "bank return still an unnumbered draft ($($bd.status) / $($bd.number))"
            $script:engineService = Start-TestService 'engine' $ogEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $ogEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
        Wait-OgReturn $e.id { param($x) $x.accountingStatus -eq 'Posted' } 'journalled after the restart' 180
        Assert-Equal '1' (Get-OgEngineScalar "select count(*) from engine.journals where organization_id = '$($og.Company)' and source_document_id::text = '$($e.id)';") 'one journal'
        $bp = Invoke-OgReturnPost $og.Admin $b.id
        Assert-Equal 200 $bp.Code "bank return posted after the restart ($($bp.Body))"
        Wait-OgReturn $b.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } 'bank return posted and journalled' 180
        Assert-Equal '1' (Get-OgEngineScalar "select count(*) from engine.journals where organization_id = '$($og.Company)' and source_document_id::text = '$($b.id)';") 'bank return: one journal'
    }
}
