<#
.SYNOPSIS
    Operational accounting events runtime tests (Phase 4, Sprint 27, C11). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    RC-00..RC-05 a part (OperationalAccountingEvents.md s6, Phase4_C11_Task_Plan.md s5) - the seeded mapping set JEWELLERY-RETAIL-IND-AS:
    tables, guard and permission; the preview on an Ind AS company (template v3 since C14b: 17 accounts to create, 11 used, 112 rules to add), an IFRS chart and
    an empty chart refused, apply refused without accounts.event.apply-template; the apply (accounts, rules, every event Complete, the
    application record and its audit, LedgerAccountCreatedV1 in Reporting), a second apply adding nothing, a company's own rule kept;
    a conflicting account refusing the whole apply with nothing written; the client invoice SI-1 simulated on the applied set; and
    the document chain on a company mapped only by the set.

    RC-00b, RC-05b..RC-16 b part (OperationalAccountingEvents.md s3, s4, s7.2): the Reporting operational reconciliation - schema,
    keys, menu item and the service-only read RPCs; the document chain Matched; D (answer missing, journal missing, journal without
    document), S, M, C (C14b, RC-08b; G3-C14b: RC-08c old-gold stock on its own account in S, RC-08d / RC-08e C Not applicable when old gold is not used, Drift with a balance; RC-18 Drift with old gold paid at once) and O differences and their repair; a Failed event with its open exception; events in flight and a company
    without stock / payable rules; permissions, branch scope and the one-Running rule; the scheduled run (RC-13 restarts Reporting
    with IntervalMinutes 60); K (stock leg failed / pending) and J (unbilled job work, information). RC-14 with -IncludeOutageTests.
    RC-17 (C13 follow-up): an unexpected error (differences table renamed by test SQL, restored in finally) ends the run Failed.
    Test simulations (s7.2): RC-11 sets an old source event back to Pending with a fresh publish time, RC-15 writes the stock answer
    columns of a posted return / invoice, RC-13 inserts placeholder runs for the other live companies - each restored afterwards.

    Companies: A (STANDARD-IND-AS, the applied set), C (STANDARD-IND-AS with a clashing account 7892 and its own rule for one slot),
    I (STANDARD-IFRS), E (no chart), the chain company (rc5) and R (STANDARD-IND-AS without rules).

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$rcTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$rc = @{}
$rcSet = 'JEWELLERY-RETAIL-IND-AS'
$rcEvents = "$GatewayUrl/api/v1/accounts/events"
$rcCfgDb = 'nexora_acct_config'
# C14a: template v2 adds 21301, 4970, 7897 and the two old-gold events; C14b: v3 (the version previewed and applied) adds the invoice's four old-gold rules.
$rcNewCodes = @('1116', '1166', '1167', '2137', '2138', '2139', '4950', '4960', '5310', '7891', '7892', '7893', '7894', '7896', '21301', '4970', '7897')
$rcSetEvents = @('CUSTOMER_ADVANCE_RECEIVED', 'SUPPLIER_ADVANCE_PAID', 'STOCK_ADJUSTMENT_POSTED', 'METAL_LOSS_POSTED', 'PURCHASE_BILL_POSTED', 'SUPPLIER_PAYMENT_MADE',
    'PURCHASE_RETURN_POSTED', 'JOBWORK_METAL_ISSUED', 'JOBWORK_METAL_RECEIVED', 'METAL_SETTLEMENT_POSTED', 'SALES_ORDER_CANCELLED', 'SALES_TAX_INVOICE_POSTED',
    'STOCK_ISSUED_FOR_SALE', 'CUSTOMER_RECEIPT_RECEIVED', 'CUSTOMER_REFUND_PAID', 'SALES_RETURN_POSTED', 'STOCK_RETURNED_FROM_SALE', 'OLD_GOLD_RECEIVED', 'OLD_GOLD_BALANCE_RETURNED')
$rcSetupKeys = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.coa.create', 'accounts.coa.edit', 'accounts.event.view', 'accounts.event.configure',
    'accounts.event.simulate', 'accounts.event.apply-template')

function Get-RcScalar([string] $Sql) { Get-SqlScalar $Sql $rcCfgDb }

function Invoke-RcAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$rcEvents/$Path" $Body }

function Get-RcPreview($User) { Invoke-RcAs $User GET "mapping-sets/$rcSet/preview" }

function Invoke-RcApply($User) { Invoke-RcAs $User POST "mapping-sets/$rcSet/apply" @{ version = $null } }

# A company with its administrator (the set-up keys) and, when named, the chart template applied; returns @{ Company; Admin }.
function New-RcCompany([string] $Key, [string] $Template) {
    $c = New-InvCompany "RT-RC$Key-$rcTag" "RT recon $Key $rcTag"
    $c.Admin = New-InvUser "$rcTag$Key".ToLower() $c.Company 'admin' $rcSetupKeys
    if ($Template) {
        $r = Invoke-InvAs $c.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = $Template }
        Assert-Equal 200 $r.Code "chart $Template for $Key ($($r.Body))"
    }
    $c
}

function Get-RcAccount([string] $Company, [string] $Code) { Get-RcScalar "select id from acctcfg.ledger_accounts where organization_id = '$Company' and code = '$Code';" }

# Company-wide active rules | applications | set audits of the company.
function Get-RcFootprint([string] $Company) {
    $rules = Get-RcScalar "select count(*) from acctcfg.accounting_event_mappings where organization_id = '$Company' and specificity = 0 and active;"
    $apps = Get-RcScalar "select count(*) from acctcfg.company_mapping_set_applications where organization_id = '$Company';"
    $audits = Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.mapping-set.applied' and organization_id = '$Company';" 'nexora_audit'
    "$rules|$apps|$audits"
}

# Action counts of a plan: accounts Create/Use/Conflict | rules Add/Keep/Conflict.
function Format-RcPlan($Plan) {
    $count = { param($Items, [string] $Action) @($Items | Where-Object action -eq $Action).Count }
    "$(& $count $Plan.accounts 'Create')/$(& $count $Plan.accounts 'Use')/$(& $count $Plan.accounts 'Conflict')|$(& $count $Plan.rules 'Add')/$(& $count $Plan.rules 'Keep')/$(& $count $Plan.rules 'Conflict')"
}

Invoke-TestCase 'RC-00' 'Schema, guard and catalogue: the four mapping-set tables, the append-only guard, accounts.event.apply-template registered, JEWELLERY-RETAIL-IND-AS v1 loaded (25 accounts, 14 new, 100 rules over 17 events); C14b: v3 listed as the current version with 28 accounts (17 new) / 112 rules over 19 events' {
    Assert-Equal 'company_mapping_set_applications,mapping_set_template_accounts,mapping_set_template_rules,mapping_set_templates' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'acctcfg' and (table_name like 'mapping_set%' or table_name = 'company_mapping_set_applications') order by table_name;" -Scalar -Database $rcCfgDb) -join ',') 'mapping-set tables'
    Assert-Equal '1' (Get-RcScalar "select count(*) from pg_trigger where tgname = 'company_mapping_set_applications_guard' and not tgisinternal;") 'guard trigger'
    Assert-Equal '4' (Get-RcScalar "select count(*) from pg_constraint where conname in ('ck_mapping_set_templates_version','ck_mapping_set_template_rules_side','ck_mapping_set_template_rules_source','ck_company_mapping_set_applications_counts');") 'check constraints'
    Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where key = 'accounts.event.apply-template' and owner_service = 'nexora-acctcfg' and active;" 'nexora_useradmin') -eq '1' } 60 'accounts.event.apply-template registered'
    Wait-Until { (Get-RcScalar "select count(*) from acctcfg.mapping_set_templates where code = '$rcSet' and version = 1;") -eq '1' } 60 'mapping set loaded at start-up'
    Assert-Equal '25|14|100|17' (Get-RcScalar "select (select count(*) from acctcfg.mapping_set_template_accounts a where a.template_id = t.id)||'|'||(select count(*) from acctcfg.mapping_set_template_accounts a where a.template_id = t.id and a.is_new)||'|'||(select count(*) from acctcfg.mapping_set_template_rules r where r.template_id = t.id)||'|'||(select count(distinct r.event_code) from acctcfg.mapping_set_template_rules r where r.template_id = t.id) from acctcfg.mapping_set_templates t where t.code = '$rcSet' and t.version = 1;") 'stored template'

    $rc.A = New-RcCompany 'A' 'STANDARD-IND-AS'
    $rc.A.Viewer = New-InvUser "$($rcTag)a" $rc.A.Company 'viewer' @('accounts.event.view')
    $r = Invoke-RcAs $rc.A.Viewer GET 'mapping-sets'
    Assert-Equal 200 $r.Code "mapping sets ($($r.Body))"
    $t = @($r.Json.data.templates | Where-Object code -eq $rcSet)[0]
    Assert-Equal '3|IND_AS|STANDARD-IND-AS|28|17|112|19' "$($t.version)|$($t.accountingStandard)|$($t.chartTemplateCode)|$($t.accountCount)|$($t.newAccountCount)|$($t.ruleCount)|$($t.eventCount)" 'listed template'
    Assert-Equal 'IND_AS|0' "$($r.Json.data.companyStandard)|$(@($r.Json.data.applications).Count)" 'company standard and no application yet'
}

Invoke-TestCase 'RC-01' 'Preview on an Ind AS company (template v3): 17 accounts to create, 11 used, 112 rules to add, no conflict; an IFRS chart -> 409 mapping_set.chart_mismatch; no chart -> 409 mapping_set.chart_missing; unknown set -> 404; apply needs accounts.event.apply-template (403)' {
    $before = Get-RcFootprint $rc.A.Company
    $p = Get-RcPreview $rc.A.Viewer
    Assert-Equal 200 $p.Code "preview ($($p.Body))"
    $plan = $p.Json.data
    Assert-Equal 'True|IND_AS|17|11|112|0|0' "$($plan.canApply)|$($plan.companyStandard)|$($plan.accountsToCreate)|$($plan.accountsUsed)|$($plan.rulesToAdd)|$($plan.rulesKept)|$($plan.conflicts)" 'preview counts'
    Assert-Equal '17/11/0|112/0/0' (Format-RcPlan $plan) 'preview actions'
    Assert-Equal 'Create|7800|Use|1110' "$(@($plan.accounts | Where-Object code -eq '7892')[0].action)|$(@($plan.accounts | Where-Object code -eq '7892')[0].groupCode)|$(@($plan.accounts | Where-Object code -eq '1114')[0].action)|$(@($plan.accounts | Where-Object code -eq '1114')[0].groupCode)" 'new rounding account under 7800, stock-in-trade used'
    Assert-True (@($plan.notes).Count -ge 1) 'notes (party control and bank accounts are not created by the set, MS-R9)'
    Assert-Equal $before (Get-RcFootprint $rc.A.Company) 'the preview writes nothing'
    Assert-Equal '' (Get-RcAccount $rc.A.Company '7892') 'no account created by the preview'

    Assert-Equal 403 (Invoke-RcApply $rc.A.Viewer).Code 'apply without accounts.event.apply-template'
    Assert-Equal 404 (Invoke-RcAs $rc.A.Viewer GET 'mapping-sets/NO-SUCH-SET/preview').Code 'unknown mapping set'

    $rc.I = New-RcCompany 'I' 'STANDARD-IFRS'
    Assert-InvError (Get-RcPreview $rc.I.Admin) 409 'mapping_set.chart_mismatch' 'preview on an IFRS chart'
    Assert-InvError (Invoke-RcApply $rc.I.Admin) 409 'mapping_set.chart_mismatch' 'apply on an IFRS chart'
    $rc.E = New-RcCompany 'E' $null
    Assert-InvError (Get-RcPreview $rc.E.Admin) 409 'mapping_set.chart_missing' 'preview without a chart'
    Assert-InvError (Invoke-RcApply $rc.E.Admin) 409 'mapping_set.chart_missing' 'apply without a chart'
    Assert-Equal '0|0|0' "$(Get-RcFootprint $rc.I.Company)" 'nothing written on the IFRS company'
}

Invoke-TestCase 'RC-02' 'Apply (template v3): 17 accounts and 112 company-wide rules, all 19 events Complete, one application record and one audit, LedgerAccountCreatedV1 in Reporting; a second apply adds nothing and is recorded; applications are append-only' {
    $r = Invoke-RcApply $rc.A.Admin
    Assert-Equal 200 $r.Code "apply ($($r.Body))"
    $rc.A.Application = $r.Json.data.applicationId
    $plan = $r.Json.data.plan
    Assert-Equal '17|11|112|0|0' "$($plan.accountsToCreate)|$($plan.accountsUsed)|$($plan.rulesToAdd)|$($plan.rulesKept)|$($plan.conflicts)" 'applied counts'
    Assert-Equal '17' (Get-RcScalar "select count(*) from acctcfg.ledger_accounts a join acctcfg.account_groups g on g.id = a.group_id where a.organization_id = '$($rc.A.Company)' and a.active and a.is_posting_allowed and a.code in ('$($rcNewCodes -join "','")') and g.code = case when a.code like '11%' then case when a.code = '1116' then '1110' else '1160' end when a.code like '21%' then '2130' when a.code like '49%' then '4900' when a.code like '53%' then '5000' else '7800' end;") 'new accounts under their template groups'
    Assert-Equal 'Rounding off|OPERATING_EXPENSE' (Get-RcScalar "select name||'|'||statement_classification_code from acctcfg.ledger_accounts where organization_id = '$($rc.A.Company)' and code = '7892';") 'rounding account'
    Assert-Equal '112|0' (Get-RcScalar "select count(*) filter (where specificity = 0 and active)||'|'||count(*) filter (where specificity > 0) from acctcfg.accounting_event_mappings where organization_id = '$($rc.A.Company)';") 'company-wide rules only'
    $defs = (Invoke-RcAs $rc.A.Admin GET 'definitions').Json.data
    $incomplete = @($defs | Where-Object { $rcSetEvents -contains $_.code -and -not $_.complete } | ForEach-Object { "$($_.code): $(@($_.gaps) -join ',')" })
    Assert-Equal '19|' "$(@($defs | Where-Object { $rcSetEvents -contains $_.code }).Count)|$($incomplete -join '; ')" 'all 19 events Complete'
    Assert-Equal "$rcSet|3|17|11|112|0" (Get-RcScalar "select template_code||'|'||template_version||'|'||accounts_created||'|'||accounts_used||'|'||rules_added||'|'||rules_kept from acctcfg.company_mapping_set_applications where id = '$($rc.A.Application)' and organization_id = '$($rc.A.Company)';") 'application record'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.mapping-set.applied' and entity_id = '$($rc.A.Application)';" 'nexora_audit') -eq '1' } 30 'one audit of the apply'
    Wait-Until { (Get-SqlScalar "select count(*) from reporting.accounts where organization_id = '$($rc.A.Company)' and code in ('$($rcNewCodes -join "','")');" 'nexora_reporting') -eq '17' } 60 'LedgerAccountCreatedV1 of the 17 accounts reached Reporting'

    $again = Invoke-RcApply $rc.A.Admin
    Assert-Equal 200 $again.Code "second apply ($($again.Body))"
    Assert-Equal '0|28|0|112|0' "$($again.Json.data.plan.accountsToCreate)|$($again.Json.data.plan.accountsUsed)|$($again.Json.data.plan.rulesToAdd)|$($again.Json.data.plan.rulesKept)|$($again.Json.data.plan.conflicts)" 'second apply adds nothing'
    Wait-Until { (Get-RcFootprint $rc.A.Company) -eq '112|2|2' } 30 'second apply recorded and audited; rules unchanged'
    $list = (Invoke-RcAs $rc.A.Viewer GET 'mapping-sets').Json.data
    Assert-Equal "2|$($again.Json.data.applicationId)|0|112|RT admin" "$(@($list.applications).Count)|$(@($list.applications)[0].id)|$(@($list.applications)[0].rulesAdded)|$(@($list.applications)[0].rulesKept)|$(@($list.applications)[0].appliedBy)" 'history newest first with the display name of the user'

    $u = Invoke-Sql "update acctcfg.company_mapping_set_applications set rules_kept = 0 where id = '$($rc.A.Application)';" -Database $rcCfgDb -AllowFailure
    Assert-True ($u.Code -ne 0 -and $u.Output -like '*mapping_set.application_immutable*') "update refused by the guard ($($u.Output))"
    $d = Invoke-Sql "delete from acctcfg.company_mapping_set_applications where id = '$($rc.A.Application)';" -Database $rcCfgDb -AllowFailure
    Assert-True ($d.Code -ne 0 -and $d.Output -like '*mapping_set.application_immutable*') "delete refused by the guard ($($d.Output))"
}

Invoke-TestCase 'RC-03' 'Conflicts are atomic: 7892 taken by an asset account -> 409 mapping_set.conflicts naming it, nothing written; after the fix the apply succeeds and keeps the company''s own rule for its slot' {
    $rc.C = New-RcCompany 'C' 'STANDARD-IND-AS'
    $group = Get-RcScalar "select id from acctcfg.account_groups where organization_id = '$($rc.C.Company)' and code = '1160';"
    $clash = Invoke-InvAs $rc.C.Admin POST "$GatewayUrl/api/v1/accounts/chart/accounts" @{ groupId = $group; code = '7892'; name = 'RT clash'; description = $null; isContra = $false
        statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = $null; isPostingAllowed = $true; controlKind = $null; sortOrder = 0 }
    Assert-Equal 201 $clash.Code "clashing account 7892 ($($clash.Body))"
    $own = Invoke-RcAs $rc.C.Admin POST 'mappings' @{ eventCode = 'CUSTOMER_REFUND_PAID'; component = 'Refunded'; side = 'Dr'; accountSource = 'Fixed'; ledgerAccountId = (Get-RcAccount $rc.C.Company '4300')
        accountRole = $null; branchId = $null; partyCategory = $null; paymentMethod = $null; itemCategory = $null }
    Assert-Equal 201 $own.Code "own company-wide rule ($($own.Body))"

    $p = (Get-RcPreview $rc.C.Admin).Json.data
    $a7892 = @($p.accounts | Where-Object code -eq '7892')[0]
    Assert-Equal 'False|Conflict|account_type_differs' "$($p.canApply)|$($a7892.action)|$($a7892.problem)" 'preview names the clash'
    Assert-Equal '16/11/1|103/1/8' (Format-RcPlan $p) 'preview: 8 round-off rules on 7892 in conflict, the own rule kept'
    $kept = @($p.rules | Where-Object { $_.eventCode -eq 'CUSTOMER_REFUND_PAID' -and $_.component -eq 'Refunded' -and $_.side -eq 'Dr' })[0]
    Assert-Equal 'Keep|True' "$($kept.action)|$("$($kept.existingTarget)" -like '*4300*')" 'own rule kept, its target shown'

    $r = Invoke-RcApply $rc.C.Admin
    Assert-InvError $r 409 'mapping_set.conflicts' 'apply with a conflict'
    Assert-True ($r.Body -like '*7892*') "the conflict names 7892 ($($r.Body))"
    Assert-Equal '1|0|0' (Get-RcFootprint $rc.C.Company) 'no rule, application or audit written'
    Assert-Equal '1' (Get-RcScalar "select count(*) from acctcfg.ledger_accounts where organization_id = '$($rc.C.Company)' and code in ('$($rcNewCodes -join "','")');") 'no account created (only the clash exists)'

    $fix = Invoke-InvAs $rc.C.Admin PUT "$GatewayUrl/api/v1/accounts/chart/accounts/$($clash.Json.data.id)" @{ account = @{ groupId = $group; code = '1169'; name = 'RT clash'; description = $null; isContra = $false
            statementClassificationCode = 'CURRENT_ASSET'; cashFlowCategory = $null; isPostingAllowed = $true; controlKind = $null; sortOrder = 0 }; rowVersion = $clash.Json.data.rowVersion }
    Assert-Equal 200 $fix.Code "clash renumbered to 1169 ($($fix.Body))"
    $ok = Invoke-RcApply $rc.C.Admin
    Assert-Equal 200 $ok.Code "apply after the fix ($($ok.Body))"
    Assert-Equal '17|11|111|1|0' "$($ok.Json.data.plan.accountsToCreate)|$($ok.Json.data.plan.accountsUsed)|$($ok.Json.data.plan.rulesToAdd)|$($ok.Json.data.plan.rulesKept)|$($ok.Json.data.plan.conflicts)" 'applied counts'
    Assert-Equal "1|$(Get-RcAccount $rc.C.Company '4300')" (Get-RcScalar "select count(*)||'|'||max(ledger_account_id::text) from acctcfg.accounting_event_mappings where organization_id = '$($rc.C.Company)' and event_code = 'CUSTOMER_REFUND_PAID' and component = 'Refunded' and side = 'Dr' and specificity = 0 and active;") 'the own rule untouched and alone in its slot'
    Wait-Until { (Get-RcFootprint $rc.C.Company) -eq '112|1|1' } 30 'apply recorded and audited'
}

Invoke-TestCase 'RC-04' 'Simulate the client invoice SI-1 on the applied set: Dr party 1,83,664.66; Cr 4100 1,78,315.20; Cr 2131 / 2132 2,674.73 each; card tender Dr bank / Cr party; balanced' {
    $components = [ordered]@{ MetalValue = 164424.00; ValueAddition = 8221.20; MakingCharges = 5580.00; HallmarkCharges = 90.00; CGST = 2674.73; SGST = 2674.73; Gross = 183664.66; Tendered = 183664.66 }
    $r = Invoke-RcAs $rc.A.Admin POST 'simulate' @{ eventCode = 'SALES_TAX_INVOICE_POSTED'; components = $components; branchId = $null; partyCategory = $null; paymentMethod = 'Card' }
    Assert-Equal 200 $r.Code "simulate ($($r.Body))"
    $s = $r.Json.data
    Assert-Equal 'True||9|0' "$($s.eventKnown)|$($s.problem)|$(@($s.lines).Count)|$(@($s.unresolved).Count)" 'resolved without problem'
    $sum = { param([scriptblock] $Where) ([decimal](@($s.lines | Where-Object $Where | ForEach-Object { [decimal]$_.amount }) | Measure-Object -Sum).Sum).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }
    Assert-Equal '183664.66' (& $sum { $_.component -eq 'Gross' -and $_.side -eq 'Dr' -and $_.accountRole -eq 'PartyControl' }) 'Dr party'
    Assert-Equal '178315.20|4' "$(& $sum { $_.side -eq 'Cr' -and $_.accountCode -eq '4100' })|$(@($s.lines | Where-Object { $_.side -eq 'Cr' -and $_.accountCode -eq '4100' }).Count)" 'Cr 4100 (metal, value addition, making, hallmark)'
    Assert-Equal '2674.73|2674.73' "$(& $sum { $_.side -eq 'Cr' -and $_.accountCode -eq '2131' })|$(& $sum { $_.side -eq 'Cr' -and $_.accountCode -eq '2132' })" 'Cr CGST 2131 / SGST 2132'
    Assert-Equal '183664.66|183664.66' "$(& $sum { $_.component -eq 'Tendered' -and $_.side -eq 'Dr' -and $_.accountRole -eq 'BankAccount' })|$(& $sum { $_.component -eq 'Tendered' -and $_.side -eq 'Cr' -and $_.accountRole -eq 'PartyControl' })" 'card tender Dr bank / Cr party'
    Assert-Equal '367329.32|367329.32' "$(& $sum { $_.side -eq 'Dr' })|$(& $sum { $_.side -eq 'Cr' })" 'balanced'
    Assert-Equal '112|2|2' (Get-RcFootprint $rc.A.Company) 'simulation writes nothing'
}

# ---- RC-05 (part a): the document chain on a company mapped only by the set -------------------------------------------
$rc5Engine = 'nexora_acct_engine'
$rc5Today = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$rc5FyStart = if ((Get-Date).ToUniversalTime().Month -ge 4) { (Get-Date).ToUniversalTime().Year } else { (Get-Date).ToUniversalTime().Year - 1 }
$rc5 = @{ Journalled = [Collections.Generic.List[string]]::new(); Huid = 0 }

function Invoke-Rc5Purchasing([string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $rc5.Admin $Method "$GatewayUrl/api/v1/purchasing/$Path" $Body }

function Invoke-Rc5Sales([string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $rc5.Admin $Method "$GatewayUrl/api/v1/sales/$Path" $Body }

# A valid GSTIN of the state for this run (check character computed; never printed).
function New-Rc5Gstin([string] $State, [int] $N) {
    $letters = ($rcTag.ToUpper() -replace '[^A-Z]', '') + 'MNOPQRST'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (5000 + $N * 29))R"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function New-Rc5Huid { $rc5.Huid++; ('{0}{1:D3}' -f $rcTag.Substring(0, 3), $rc5.Huid).ToUpper() }

function Set-Rc5Category([string] $Code, [hashtable] $Changes) {
    Wait-Until {
        $c = @((Invoke-InvAs $rc5.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $Code)[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder }
        foreach ($k in $Changes.Keys) { $body[$k] = $Changes[$k] }
        (Invoke-InvAs $rc5.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200
    } 30 "category $Code"
}

# Posting exceptions of the company in the Accounting Engine (event:reason:message), any status.
function Get-Rc5Exceptions { (@(Invoke-Sql "select event_code||':'||reason_code||':'||left(message, 300) from engine.posting_exceptions where organization_id = '$($rc5.Company)' order by created_at;" -Scalar -Database $rc5Engine) | Where-Object { $_ }) -join '; ' }

# Waits until the state read by $Read matches $Pattern; fails at once when the company has a posting exception. Its own loop: a
# scriptblock handed to Wait-Until would see Wait-Until's $Condition (dynamic scope).
function Wait-Rc5([scriptblock] $Read, [string] $Pattern, [string] $What, [int] $Seconds = 150) {
    $rc5Deadline = (Get-Date).AddSeconds($Seconds)
    $rc5Last = $null
    while ((Get-Date) -lt $rc5Deadline) {
        $rc5Last = "$(& $Read)"
        if ($rc5Last -like $Pattern) { return $rc5Last }
        $rc5Exceptions = Get-Rc5Exceptions
        if ($rc5Exceptions) { throw "$What - posting exception in the Engine: $rc5Exceptions (state $rc5Last)" }
        Start-Sleep -Milliseconds 1000
    }
    throw "Timed out after $Seconds s waiting for $What (expected $Pattern, last $rc5Last)"
}

# Asserts a posted journal of the company in engine.journals matching the condition and records the document in the chain.
function Confirm-Rc5Journal([string] $What, [string] $Number, [string] $Condition) {
    $j = Get-SqlScalar "select count(*)||'|'||coalesce(string_agg(number, ','), '') from engine.journals where organization_id = '$($rc5.Company)' and status = 'Posted' and $Condition;" $rc5Engine
    Assert-True ([int]$j.Split('|')[0] -ge 1) "$What $Number has a posted journal in engine.journals ($j)"
    $rc5.Journalled.Add("$What $Number -> journal $($j.Split('|')[1])")
}

function Get-Rc5Inventory([string] $SourceId) { Get-InvScalar "select string_agg(document_type||':'||coalesce(number,'')||':'||status||':'||accounting_status, ',') from inventory.stock_documents where source_document_id = '$SourceId';" }

Invoke-TestCase 'RC-05' 'Document chain on a company mapped only by the set (part a): supplier bill, supplier payment with early discount, metal issue, job receipt with owed metal, fine-gold settlement, stock adjustment, order advance, invoice with two tenders, customer receipt, sales return - every document accounting Posted with its journal, stock legs done, no posting exception' {
    $c = New-InvCompany "RT-RC5-$rcTag" "RT recon chain $rcTag" @('B1')
    $rc5.Company = $c.Company; $rc5.B1 = $c.B1
    Wait-Until { (Get-SqlScalar "select count(*) from purchasing.organizations where id in ('$($rc5.Company)','$($rc5.B1)');" 'nexora_purchasing') -eq '2' } 60 'units known to Purchasing'
    Wait-Until { (Get-SqlScalar "select count(*) from sales.organizations where id in ('$($rc5.Company)','$($rc5.B1)');" 'nexora_sales') -eq '2' } 60 'units known to Sales'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($rc5.Company)','$($rc5.B1)');") -eq '2' } 60 'units known to Inventory'
    Wait-Until { (Get-SqlScalar "select count(*) from workflow.organizations where id = '$($rc5.Company)';" 'nexora_workflow') -eq '1' } 60 'company known to Workflow'
    Wait-Until { (Get-RcScalar "select count(*) from acctcfg.organizations where id = '$($rc5.Company)';") -eq '1' } 60 'company known to Accounting Configuration'

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.event.view', 'accounts.event.apply-template',
        'accounts.posting-exception.view', 'accounts.journal.view', 'accounts.tax.view', 'accounts.tax.configure', 'accounts.bank.view', 'accounts.bank.configure', 'inventory.master.view',
        'inventory.master.configure', 'inventory.rate.view', 'inventory.rate.configure', 'inventory.stock.view', 'inventory.cost.view', 'inventory.receipt.create', 'inventory.adjustment.create',
        'inventory.adjustment.post', 'config.setting.view', 'config.setting.configure', 'workflow.rule.view', 'workflow.approval.view')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit'))
    $documents = @('purchasing.bill.view', 'purchasing.bill.create', 'purchasing.bill.post', 'purchasing.payment.view', 'purchasing.payment.create', 'purchasing.payment.post',
        'purchasing.payment.discount', 'purchasing.jobwork.view', 'purchasing.jobwork.create', 'purchasing.jobwork.issue', 'purchasing.jobwork.receive', 'purchasing.metal.view',
        'purchasing.metal.settle', 'sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm', 'sales.order.advance', 'sales.invoice.view', 'sales.invoice.create',
        'sales.invoice.post', 'sales.invoice.credit', 'sales.receipt.view', 'sales.receipt.create', 'sales.receipt.post', 'sales.return.view', 'sales.return.create', 'sales.return.post')
    $rc5.Admin = New-InvUser "$($rcTag)f" $rc5.Company 'admin' ($setup + $parties + $documents)

    # The chart and the mapping set only: no mapping rule is created by hand on this company.
    Assert-Equal 200 (Invoke-InvAs $rc5.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IND-AS' }).Code 'chart STANDARD-IND-AS'
    $applied = Invoke-RcApply $rc5.Admin
    Assert-Equal 200 $applied.Code "mapping set applied ($($applied.Body))"
    Assert-Equal '17|112|0' "$($applied.Json.data.plan.accountsToCreate)|$($applied.Json.data.plan.rulesToAdd)|$($applied.Json.data.plan.conflicts)" 'the set created its accounts and all its rules'
    Assert-Equal '112|112|0' (Get-RcScalar "select count(*)||'|'||count(*) filter (where specificity = 0 and active)||'|'||count(*) filter (where specificity > 0) from acctcfg.accounting_event_mappings where organization_id = '$($rc5.Company)';") 'the company has only the 112 company-wide rules of the set'

    $year = Invoke-InvAs $rc5.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$rc5FyStart"; startDate = "$rc5FyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $rc5.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $rc5.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $rc5.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $gst3 = @((Invoke-InvAs $rc5.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST3')[0].id
    $reg = Invoke-InvAs $rc5.Admin POST "$tax/registrations" @{ unitId = $rc5.Company; gstin = (New-Rc5Gstin '32' 1); registrationType = 'Regular'; legalName = "RT recon chain $rcTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $reg.Code "registration ($($reg.Body))"

    Assert-Equal 200 (Invoke-InvAs $rc5.Admin POST "$InvApi/apply-template").Code 'inventory template'
    foreach ($code in 'BULLION', 'CHAIN', 'NECKLACE') { $rc5[$code] = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($rc5.Company)' and code = '$code';"; Set-Rc5Category $code @{ taxCodeId = $gst3 } }
    $rc5.XAU = Get-InvScalar "select id from inventory.metals where organization_id = '$($rc5.Company)' and code = 'XAU';"
    $rc5.P24 = Get-InvScalar "select id from inventory.purities where metal_id = '$($rc5.XAU)' and code = '24K';"
    $w = Invoke-InvAs $rc5.Admin POST "$InvApi/warehouses" @{ unitId = $rc5.B1; code = "RC5$rcTag"; name = 'RT recon chain B1' }
    Assert-Equal 201 $w.Code "warehouse ($($w.Body))"
    $l = Invoke-InvAs $rc5.Admin POST "$InvApi/locations" @{ warehouseId = $w.Json.data.id; code = 'SR1'; name = 'RT recon showroom'; type = 'Showroom'; partyId = $null }
    Assert-Equal 201 $l.Code "showroom ($($l.Body))"
    $rc5.SR1 = $l.Json.data.id
    Assert-Equal 201 (Invoke-InvAs $rc5.Admin POST "$InvApi/board-rates" @{ metalId = $rc5.XAU; effectiveAt = $null; entries = @(@{ purityId = $rc5.P24; ratePerGram = 14462 }); note = 'RT RC5' }).Code 'board rate 24K 14462'

    # Ind AS control accounts: receivable 1131, payable 2122; bank 1142 and cash 1141 behind the Engine's bank and cash accounts.
    foreach ($a in @(@('Receivable', '1131'), @('Payable', '2122'), @('BankLedger', '1142'), @('CashLedger', '1141'))) {
        $rc5[$a[0]] = Get-RcAccount $rc5.Company $a[1]
        Assert-True ([bool]$rc5[$a[0]]) "Ind AS chart account $($a[1])"
    }
    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 5'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    $terms = [ordered]@{ creditDays = 45; creditLimit = $null; defaultPaymentMode = 'BankTransfer'; earlyDiscountPercent = 2; earlyDiscountDays = 10 }
    $s1 = New-RtParty $rc5.Admin @{ code = "S1-$rcTag"; name = "RT recon supplier $rcTag"; partyType = 'Supplier'; supplierType = 'Trade'; registrationType = 'Registered'; gstin = (New-Rc5Gstin '32' 11)
        stateCode = $null; terms = $terms; payableAccountId = $rc5.Payable; addresses = $address }
    Assert-Equal 201 $s1.Code "supplier S1 ($($s1.Body))"
    $rc5.S1 = $s1.Json.data.id
    $k1 = New-RtParty $rc5.Admin @{ code = "K1-$rcTag"; name = "RT recon karigar $rcTag"; partyType = 'Supplier'; supplierType = 'JobWorker'; registrationType = 'Unregistered'; gstin = $null
        stateCode = '32'; creditDays = 30; payableAccountId = $rc5.Payable; addresses = $address }
    Assert-Equal 201 $k1.Code "karigar K1 ($($k1.Body))"
    $rc5.K1 = $k1.Json.data.id
    $c1 = New-RtParty $rc5.Admin @{ code = "C1-$rcTag"; name = "RT recon customer $rcTag"; partyType = 'Customer'; creditDays = 30; receivableAccountId = $rc5.Receivable }
    Assert-Equal 201 $c1.Code "customer C1 ($($c1.Body))"
    $rc5.C1 = $c1.Json.data.id
    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $rc5.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $rc5.BankLedger; name = "RT recon bank $rcTag"; bankName = 'RT Bank'; accountNumber = '005566778899'; routingCode = 'RTBK0005566' }
    Assert-Equal 201 $bank.Code "bank account on 1142 ($($bank.Body))"
    $rc5.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $rc5.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $rc5.CashLedger; name = "RT recon cash $rcTag" }
    Assert-Equal 201 $cash.Code "cash account on 1141 ($($cash.Body))"
    Assert-Equal 200 (Set-InvSetting $rc5.Admin 'purchasing.bill.attachment-required' $false).Code 'bills without attachments'
    Start-Sleep -Seconds 3   # the settings cache of Purchasing is invalidated by the settings event

    # 1. Supplier bill: 100 g of 24K bullion received into SR1 (in-state CGST + SGST).
    $line = [ordered]@{ categoryId = $rc5.BULLION; description = $null; purityId = $rc5.P24; purityPercent = $null; grossWeight = 100; stoneWeight = $null; amount = 1446200; useBoardRate = $false; taxCodeId = $null }
    $draft = Invoke-Rc5Purchasing POST 'bills' ([ordered]@{ unitId = $rc5.B1; partyId = $rc5.S1; supplierBillNo = "RC5-$rcTag"; billDate = $rc5Today; dueDate = $null; locationId = $rc5.SR1
            roundOff = 0; taxCodeId = $null; note = $null; lines = @($line) })
    Assert-Equal 201 $draft.Code "bill draft ($($draft.Body))"
    Assert-Equal 200 (Invoke-Rc5Purchasing POST "bills/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'bill posted'
    $billId = $draft.Json.data.id
    Wait-Rc5 { Get-SqlScalar "select status||'|'||accounting_status||'|'||stock_status from purchasing.purchase_bills where id = '$billId';" 'nexora_purchasing' } 'Posted|Posted|Received' 'supplier bill Posted, stock Received' | Out-Null
    $bill = (Invoke-Rc5Purchasing GET "bills/$billId").Json.data
    $rc5.Lot = @($bill.lines)[0].lotId
    Assert-True ([bool]$rc5.Lot) 'the bill received a bullion lot'
    Confirm-Rc5Journal 'Supplier bill' $bill.number "source_document_id::text = '$billId'"

    # 2. Supplier payment settling the bill in full within the discount days: the early discount proposed and taken.
    $payment = Invoke-Rc5Purchasing POST 'payments' ([ordered]@{ unitId = $rc5.B1; partyId = $rc5.S1; paymentDate = $rc5Today; mode = 'BankTransfer'; bankAccountId = $rc5.Bank; instrumentNo = $null
            instrumentDate = $null; paidAmount = $null; note = $null; allocations = @([ordered]@{ documentRef = $bill.number; amount = $null; discount = $null }) })
    Assert-Equal 201 $payment.Code "payment draft ($($payment.Body))"
    Assert-True ([decimal]$payment.Json.data.discountAmount -gt 0) "early discount proposed ($($payment.Json.data.discountAmount))"
    Assert-Equal 200 (Invoke-Rc5Purchasing POST "payments/$($payment.Json.data.id)/post" @{ rowVersion = $payment.Json.data.rowVersion }).Code 'payment posted'
    $paymentId = $payment.Json.data.id
    Wait-Rc5 { Get-SqlScalar "select status||'|'||accounting_status from purchasing.supplier_payments where id = '$paymentId';" 'nexora_purchasing' } 'Posted|Posted' 'supplier payment Posted' | Out-Null
    Confirm-Rc5Journal 'Supplier payment' (Invoke-Rc5Purchasing GET "payments/$paymentId").Json.data.number "source_document_id::text = '$paymentId'"

    # 3. Metal issue of 10.010 g of the bill's bullion (fine 10.000) to the karigar on a job order for a chain.
    $order = Invoke-Rc5Purchasing POST 'job-orders' ([ordered]@{ unitId = $rc5.B1; partyId = $rc5.K1; orderDate = $rc5Today; promisedDate = $null; note = $null; lines = @(
                [ordered]@{ categoryId = $rc5.CHAIN; purityId = $null; description = 'RT chain'; piecesOrdered = 1; estGrossWeight = $null; estNetWeight = $null; wastagePercent = $null; makingPerGram = $null; stoneDetails = $null }) })
    Assert-Equal 201 $order.Code "job order draft ($($order.Body))"
    $jo = Invoke-Rc5Purchasing POST "job-orders/$($order.Json.data.id)/confirm" @{ rowVersion = $order.Json.data.rowVersion }
    Assert-Equal 200 $jo.Code "job order confirmed ($($jo.Body))"
    $issue = Invoke-Rc5Purchasing POST 'metal-issues' ([ordered]@{ kind = 'Issue'; unitId = $rc5.B1; partyId = $rc5.K1; documentDate = $rc5Today; jobOrderId = $jo.Json.data.id; note = $null
            lines = @([ordered]@{ lotId = $rc5.Lot; categoryId = $null; purityId = $null; purityPercent = $null; grossWeight = 10.01; locationId = $null }) })
    Assert-Equal 201 $issue.Code "metal issue draft ($($issue.Body))"
    Assert-Equal 200 (Invoke-Rc5Purchasing POST "metal-issues/$($issue.Json.data.id)/post" @{ rowVersion = $issue.Json.data.rowVersion }).Code 'metal issue posted'
    $issueId = $issue.Json.data.id
    Wait-Rc5 { Get-SqlScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.karigar_metal_documents where id = '$issueId';" 'nexora_purchasing' } 'Posted|Issued|Posted' 'metal issue Posted, stock Issued' | Out-Null
    Confirm-Rc5Journal 'Metal issue' (Invoke-Rc5Purchasing GET "metal-issues/$issueId").Json.data.number "source_document_id::text = '$issueId'"

    # 4. Job-work receipt of a 20 g chain: consumption above the 10.000 g held, the rest owed at the board rate.
    $receipt = Invoke-Rc5Purchasing POST 'job-receipts' ([ordered]@{ jobOrderId = $jo.Json.data.id; receiptDate = $rc5Today; locationId = $rc5.SR1; karigarRef = 'RT-RC5'; note = $null; pieces = @(
                [ordered]@{ jobOrderLineId = @($jo.Json.data.lines)[0].id; description = 'RT chain'; grossWeight = 20; stoneWeight = 0; stoneDetails = $null; stoneValue = 0; hallmarkCharge = 0; huid = (New-Rc5Huid) }) })
    Assert-Equal 201 $receipt.Code "job receipt draft ($($receipt.Body))"
    Assert-Equal 200 (Invoke-Rc5Purchasing POST "job-receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }).Code 'job receipt posted'
    $receiptId = $receipt.Json.data.id
    Wait-Rc5 { Get-SqlScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.job_receipts where id = '$receiptId';" 'nexora_purchasing' } 'Posted|Issued|Posted' 'job receipt Posted, stock Issued' | Out-Null
    $jr = (Invoke-Rc5Purchasing GET "job-receipts/$receiptId").Json.data
    Assert-True ([decimal]$jr.owedWeight -gt 0 -and [decimal]$jr.owedValue -gt 0) "metal owed by the receipt ($($jr.owedWeight) g)"
    Confirm-Rc5Journal 'Job receipt' $jr.number "source_document_id::text = '$receiptId'"

    # 5. Fine-gold settlement of 5.000 g of the owed metal with 5.005 g of the bill's bullion (no Workflow rule: approved at once).
    $settlement = Invoke-Rc5Purchasing POST 'metal-settlements' ([ordered]@{ unitId = $rc5.B1; partyId = $rc5.K1; metalId = $rc5.XAU; settlementDate = $rc5Today; note = $null
            lines = @([ordered]@{ lotId = $rc5.Lot; grossWeight = 5.005 }) })
    Assert-Equal 201 $settlement.Code "settlement draft ($($settlement.Body))"
    Assert-Equal 200 (Invoke-Rc5Purchasing POST "metal-settlements/$($settlement.Json.data.id)/post" @{ rowVersion = $settlement.Json.data.rowVersion }).Code 'settlement submitted'
    $settlementId = $settlement.Json.data.id
    Wait-Rc5 { Get-SqlScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.metal_settlements where id = '$settlementId';" 'nexora_purchasing' } 'Posted|Issued|Posted' 'fine-gold settlement Posted, stock Issued' | Out-Null
    Confirm-Rc5Journal 'Metal settlement' (Invoke-Rc5Purchasing GET "metal-settlements/$settlementId").Json.data.number "source_document_id::text = '$settlementId'"

    # 6. Stock adjustment: 1 g found on the bullion lot (no Workflow rule: approved and posted at once).
    $adjustment = Invoke-InvAs $rc5.Admin POST "$InvApi/stock/adjustments" ([ordered]@{ unitId = $rc5.B1; documentDate = $null; reason = 'RT recon found weight'; note = $null; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = @([ordered]@{ kind = $null; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $rc5.Lot; categoryId = $null; designId = $null
                    purityId = $null; description = $null; stoneDetails = $null; purityPercent = $null; grossWeight = 1; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null
                    costStone = $null; costHallmark = $null; costValue = $null; locationId = $null }) })
    Assert-Equal 201 $adjustment.Code "adjustment draft ($($adjustment.Body))"
    Assert-Equal 200 (Invoke-InvAs $rc5.Admin POST "$InvApi/stock/adjustments/$($adjustment.Json.data.id)/submit" @{ rowVersion = $adjustment.Json.data.rowVersion }).Code 'adjustment submitted'
    $adjustmentId = $adjustment.Json.data.id
    Wait-Rc5 { Get-InvScalar "select status||'|'||accounting_status from inventory.stock_documents where id = '$adjustmentId';" } 'Posted|Posted' 'stock adjustment Posted' | Out-Null
    $acc = @((Invoke-InvAs $rc5.Admin GET "$InvApi/stock/adjustments/$adjustmentId").Json.data.accounting)[0]
    Assert-Equal 'STOCK_ADJUSTMENT_POSTED|Posted' "$($acc.eventCode)|$($acc.status)" 'adjustment accounting event Posted'
    Confirm-Rc5Journal 'Stock adjustment' (Get-InvScalar "select number from inventory.stock_documents where id = '$adjustmentId';") "source_event_id::text = '$($acc.eventId)'"

    # 7. Order advance: a custom order confirmed with an advance by UPI into the bank account.
    Wait-Until { (Format-InvNumber @((Invoke-Rc5Sales GET 'form/rates').Json.data | Where-Object purityCode -eq '22K')[0].ratePerGram) -eq '13260' } 30 '22K at 13,260 for Sales'
    $rc5.Today = "$((Invoke-Rc5Sales GET 'form/options').Json.data.today)".Substring(0, 10)
    $promised = [DateTime]::ParseExact($rc5.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(30).ToString('yyyy-MM-dd')
    $so = Invoke-Rc5Sales POST 'orders' ([ordered]@{ unitId = $rc5.B1; customerId = $rc5.C1; orderType = 'Custom'; bookingDate = $rc5.Today; promisedDate = $promised; karigarId = $null
            rateOption = 'Fixed'; note = 'RT recon order'; lines = @([ordered]@{ id = $null; description = $null; categoryId = $rc5.NECKLACE; purityId = $null; estGrossWeight = $null; estNetWeight = 5
                    pieces = $null; makingValue = $null; wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }) })
    Assert-Equal 201 $so.Code "order draft ($($so.Body))"
    $confirmed = Invoke-Rc5Sales POST "orders/$($so.Json.data.id)/confirm" @{ rowVersion = $so.Json.data.rowVersion; advance = @{ amount = 10000; mode = 'Upi'; bankAccountId = $rc5.Bank; reference = "UPI-RC5-$rcTag" } }
    Assert-Equal 200 $confirmed.Code "order confirmed with an advance ($($confirmed.Body))"
    $orderId = $so.Json.data.id
    Wait-Rc5 { $o = (Invoke-Rc5Sales GET "orders/$orderId").Json.data; "$(@($o.advances).Count)|$(@($o.advances)[0].accountingStatus)" } '1|Posted' 'order advance Posted' | Out-Null
    $advance = @((Invoke-Rc5Sales GET "orders/$orderId").Json.data.advances)[0]
    Confirm-Rc5Journal 'Order advance' $advance.number "number = '$($advance.journalNumber)'"

    # 8. Invoice of a tagged chain with two tenders: card and credit on the customer's account.
    $piece = [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $rc5.CHAIN; designId = $null; purityId = $null; description = 'RT recon chain'
        stoneDetails = $null; purityPercent = $null; grossWeight = 2; stoneWeight = 0; huid = (New-Rc5Huid); costMetal = 20000; costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $rc5.SR1 }
    $stock = Invoke-InvAs $rc5.Admin POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $rc5.B1; documentDate = $null; reason = $null; note = 'RT recon chain'; targetLocationId = $null; sourceLocationId = $null; sourceLotId = $null; lines = @($piece) })
    Assert-Equal 201 $stock.Code "stock receipt draft ($($stock.Body))"
    $stockPost = Invoke-InvAs $rc5.Admin POST "$InvApi/stock/receipts/$($stock.Json.data.id)/post" @{ rowVersion = $stock.Json.data.rowVersion }
    Assert-Equal 200 $stockPost.Code "stock receipt posted ($($stockPost.Body))"
    $tag = Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$(@($stockPost.Json.data.lines)[0].pieceId)';"
    $invoice = [ordered]@{ unitId = $rc5.B1; customerId = $rc5.C1; walkInName = $null; walkInMobile = $null; lines = @([ordered]@{ tagNo = $tag; rate = $null; discount = $null; stoneValue = $null; description = $null }); tenders = @() }
    $preview = Invoke-Rc5Sales POST 'invoices/preview' @{ invoice = $invoice; invoiceId = $null }
    Assert-Equal 200 $preview.Code "invoice preview ($($preview.Body))"
    $total = [decimal]$preview.Json.data.total
    $invoice.tenders = @([ordered]@{ mode = 'Card'; amount = 10000; bankAccountId = $rc5.Bank; reference = 'CARD-RC5'; advanceNumber = $null },
        [ordered]@{ mode = 'Credit'; amount = $total - 10000; bankAccountId = $null; reference = $null; advanceNumber = $null })
    $si = Invoke-Rc5Sales POST 'invoices' $invoice
    Assert-Equal 201 $si.Code "invoice draft ($($si.Body))"
    Assert-Equal 200 (Invoke-Rc5Sales POST "invoices/$($si.Json.data.id)/post" @{ rowVersion = $si.Json.data.rowVersion }).Code 'invoice posted'
    $invoiceId = $si.Json.data.id
    Wait-Rc5 { $x = (Invoke-Rc5Sales GET "invoices/$invoiceId").Json.data; "$($x.status)|$($x.stockStatus)|$($x.accountingStatus)" } 'Posted|Issued|Posted' 'invoice Posted, stock Issued' | Out-Null
    $inv = (Invoke-Rc5Sales GET "invoices/$invoiceId").Json.data
    Assert-Equal 2 @($inv.tenders).Count 'two tenders on the invoice'
    Confirm-Rc5Journal 'Sales invoice' $inv.number "number = '$($inv.journalNumber)'"
    Wait-Rc5 { Get-Rc5Inventory $invoiceId } 'Sale:*:Posted:Posted' 'Inventory Sale issue Posted with its cost of sales' | Out-Null
    $sale = Get-InvScalar "select id from inventory.stock_documents where source_document_id = '$invoiceId';"
    Confirm-Rc5Journal 'Stock issue for sale' (Get-InvScalar "select number from inventory.stock_documents where id = '$sale';") "source_module = 'Inventory' and source_document_id::text = '$sale'"

    # 9. Customer receipt by bank transfer allocating the credit part of the invoice.
    $item = @((Invoke-Rc5Sales GET "form/open-debits?customerId=$($rc5.C1)&unitId=$($rc5.B1)").Json.data | Where-Object documentRef -eq $inv.number)[0]
    Assert-True ([bool]$item -and [decimal]$item.openAmount -eq ($total - 10000)) "the credit part open on the invoice ($($item.openAmount))"
    $cr = Invoke-Rc5Sales POST 'receipts' ([ordered]@{ unitId = $rc5.B1; customerId = $rc5.C1; mode = 'BankTransfer'; bankAccountId = $rc5.Bank; amount = [decimal]$item.openAmount; reference = "NEFT-RC5-$rcTag"
            chequeNumber = $null; chequeDate = $null; notes = $null; allocations = @(@{ openItemId = $item.id; amount = [decimal]$item.openAmount; discount = $null }) })
    Assert-Equal 201 $cr.Code "receipt draft ($($cr.Body))"
    Assert-Equal 200 (Invoke-Rc5Sales POST "receipts/$($cr.Json.data.id)/post" @{ rowVersion = $cr.Json.data.rowVersion }).Code 'receipt posted'
    $receiptDoc = $cr.Json.data.id
    Wait-Rc5 { $x = (Invoke-Rc5Sales GET "receipts/$receiptDoc").Json.data; "$($x.status)|$($x.accountingStatus)" } 'Posted|Posted' 'customer receipt Posted' | Out-Null
    $rcpt = (Invoke-Rc5Sales GET "receipts/$receiptDoc").Json.data
    Confirm-Rc5Journal 'Customer receipt' $rcpt.number "number = '$($rcpt.journalNumber)'"

    # 10. Sales return of the chain refunded by bank transfer up to what was paid (any rest as credit).
    $lineId = @($inv.lines)[0].id
    $rp = Invoke-Rc5Sales POST 'returns/preview' @{ invoiceId = $invoiceId; invoiceLineIds = @($lineId); returnId = $null }
    Assert-Equal 200 $rp.Code "return preview ($($rp.Body))"
    $refund = [decimal]$rp.Json.data.refundableMax
    $tenders = @([ordered]@{ mode = 'BankTransfer'; amount = $refund; bankAccountId = $rc5.Bank; reference = $null })
    if ([decimal]$rp.Json.data.total -gt $refund) { $tenders += [ordered]@{ mode = 'Credit'; amount = [decimal]$rp.Json.data.total - $refund; bankAccountId = $null; reference = $null } }
    $sr = Invoke-Rc5Sales POST 'returns' ([ordered]@{ invoiceId = $invoiceId; reason = 'RT recon customer returned the chain'; invoiceLineIds = @($lineId); tenders = @($tenders) })
    Assert-Equal 201 $sr.Code "return draft ($($sr.Body))"
    Assert-Equal 200 (Invoke-Rc5Sales POST "returns/$($sr.Json.data.id)/post" @{ rowVersion = $sr.Json.data.rowVersion }).Code 'return posted'
    $returnId = $sr.Json.data.id
    Wait-Rc5 { $x = (Invoke-Rc5Sales GET "returns/$returnId").Json.data; "$($x.status)|$($x.stockStatus)|$($x.accountingStatus)" } 'Posted|Returned|Posted' 'sales return Posted, stock Returned' | Out-Null
    $ret = (Invoke-Rc5Sales GET "returns/$returnId").Json.data
    Confirm-Rc5Journal 'Sales return' $ret.number "number = '$($ret.journalNumber)'"
    Wait-Rc5 { Get-Rc5Inventory $returnId } 'SaleReturn:*:Posted:Posted' 'Inventory SaleReturn Posted with its cost-of-sales reversal' | Out-Null
    $srn = Get-InvScalar "select id from inventory.stock_documents where source_document_id = '$returnId';"
    Confirm-Rc5Journal 'Stock return from sale' (Get-InvScalar "select number from inventory.stock_documents where id = '$srn';") "source_module = 'Inventory' and source_document_id::text = '$srn'"

    foreach ($entry in $rc5.Journalled) { Write-Host "      $entry" -ForegroundColor DarkGray }
    Assert-Equal '' (Get-Rc5Exceptions) 'no posting exception of the company in the Accounting Engine'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from engine.posting_exceptions where organization_id = '$($rc5.Company)';" $rc5Engine) 'zero posting exceptions'
    Assert-Equal 12 $rc5.Journalled.Count 'ten documents and the two Inventory sale legs journalled'
}

# ---- C11b: the operational reconciliation (OperationalAccountingEvents.md s3, s4) -------------------------------------
$rcRecon = "$GatewayUrl/api/v1/reports/operational-reconciliation"
$rcReportDb = 'nexora_reporting'
$rcReconKeys = @('reports.reconciliation.view', 'reports.reconciliation.run', 'accounts.coa.view', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit',
    'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.reverse', 'accounts.posting-exception.view', 'accounts.posting-exception.reprocess', 'accounts.event.view',
    'accounts.event.configure')

function Get-RcReportScalar([string] $Sql) { Get-SqlScalar $Sql $rcReportDb }

# The Reporting service's own token (client nexora-reporting; the secret from configure-secrets.ps1, never printed).
function Get-RcServiceToken {
    $secret = Get-NexoraCredential 'ReportingServiceClientSecret'
    Assert-True ([bool]$secret) 'ReportingServiceClientSecret provisioned by configure-secrets.ps1'
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-reporting'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of nexora-reporting ($($t.Json.message))"
    $t.Json.data.accessToken
}

# Requests a run (202) and returns its id.
function Start-RcRun($User, $Body = @{}) {
    $r = Invoke-InvAs $User POST "$rcRecon/runs" $Body
    Assert-Equal 202 $r.Code "operational reconciliation requested ($($r.Body))"
    $r.Json.data.runId
}

# Waits until the run has finished and returns its detail (run + the first 100 differences, the paging maximum). Own loop (see Wait-Rc5).
function Wait-RcRun($User, [string] $Id, [int] $Seconds = 180) {
    $rcDeadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $rcDeadline) {
        $d = Invoke-InvAs $User GET "$rcRecon/runs/$($Id)?pageSize=100"
        Assert-Equal 200 $d.Code "run detail ($($d.Body))"
        if ( $d.Json.data.run.outcome -ne 'Running') { return $d.Json.data }
        Start-Sleep -Milliseconds 1000
    }
    throw "Timed out after $Seconds s waiting for operational reconciliation run $Id"
}

function Invoke-RcRun($User, $Body = @{}) { Wait-RcRun $User (Start-RcRun $User $Body) }

# Outcome|D|S|M|O|K of a run.
function Format-RcOutcome($Run) { "$($Run.outcome)|$($Run.differencesDocuments)|$($Run.differencesStock)|$($Run.differencesPayable)|$($Run.differencesOpenItems)|$($Run.differencesStockLegs)" }

# The drift rows of a run detail as check:kind:document type (sorted), information rows excluded.
function Format-RcDrift($Detail) { (@($Detail.differences.items | Where-Object { -not $_.information } | ForEach-Object { "$($_.check):$($_.kind):$($_.documentType)" }) | Sort-Object) -join ',' }

# A manual journal of the chain company (automatic approval: no Workflow rule) - posted; returns @{ Id; RowVersion }.
function Invoke-RcJournal([object[]] $Lines, [string] $Narration) {
    $d = Invoke-InvAs $rc5.Recon POST "$GatewayUrl/api/v1/accounts/journals" ([ordered]@{ journalDate = $rc5Today; narration = $Narration; lines = $Lines })
    Assert-Equal 201 $d.Code "journal draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-InvAs $rc5.Recon POST "$GatewayUrl/api/v1/accounts/journals/$id/submit" @{ rowVersion = $d.Json.data.rowVersion }).Code 'journal submitted'
    Wait-Until { (Invoke-InvAs $rc5.Recon GET "$GatewayUrl/api/v1/accounts/journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    $p = Invoke-InvAs $rc5.Recon POST "$GatewayUrl/api/v1/accounts/journals/$id/post"
    Assert-Equal 200 $p.Code "journal posted ($($p.Body))"
    $id
}

function Undo-RcJournal([string] $Id) {
    $j = (Invoke-InvAs $rc5.Recon GET "$GatewayUrl/api/v1/accounts/journals/$Id").Json.data
    $r = Invoke-InvAs $rc5.Recon POST "$GatewayUrl/api/v1/accounts/journals/$Id/reverse" @{ reversalDate = $rc5Today; narration = 'RT recon reversal'; rowVersion = $j.rowVersion }
    Assert-Equal 200 $r.Code "journal reversed ($($r.Body))"
}

function New-RcLine([string] $Code, [decimal] $Debit, [decimal] $Credit) { [ordered]@{ ledgerAccountId = (Get-RcAccount $rc5.Company $Code); debit = $Debit; credit = $Credit; description = 'RT recon line' } }

Invoke-TestCase 'RC-00b' 'Schema and catalogue (part b): operational_reconciliation_runs / _differences with their checks and the one-Running index; reports.reconciliation.view / run and the three service-only keys registered; menu item reports.operational-reconciliation; the read RPCs answer the Reporting service token and refuse a user token' {
    Assert-Equal 'operational_reconciliation_differences,operational_reconciliation_runs' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'reporting' and table_name like 'operational_reconciliation%' order by table_name;" -Scalar -Database $rcReportDb) -join ',') 'reporting tables'
    Assert-Equal '4' (Get-RcReportScalar "select count(*) from pg_constraint where conname in ('ck_operational_reconciliation_runs_trigger','ck_operational_reconciliation_runs_outcome','ck_operational_reconciliation_differences_check','ck_operational_reconciliation_differences_kind');") 'check constraints'
    Assert-Equal '1' (Get-RcReportScalar "select count(*) from pg_indexes where indexname = 'ux_operational_reconciliation_runs_running' and indexdef like '%UNIQUE%' and indexdef like '%Running%';") 'one Running run per company'
    Assert-Equal 'CASCADE' (Get-RcReportScalar "select upper(rc.delete_rule) from information_schema.referential_constraints rc where rc.constraint_name like 'fk_operational_reconciliation_differences%';") 'differences deleted with their run'
    $keys = "reports.reconciliation.run:nexora-reporting,reports.reconciliation.view:nexora-reporting,sales.accounting.reconcile:nexora-sales,purchasing.accounting.reconcile:nexora-purchasing,inventory.accounting.reconcile:nexora-inventory"
    foreach ($k in $keys.Split(',')) {
        $key, $owner = $k.Split(':')
        Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where key = '$key' and owner_service = '$owner' and active;" 'nexora_useradmin') -eq '1' } 60 "$key registered by $owner"
    }
    Assert-Equal 'reports|Operational reconciliation|ReconciliationOutlined|/reports/operational-reconciliation|reports.reconciliation.view|95|True' (Get-SqlScalar "select p.code||'|'||m.title||'|'||m.icon||'|'||m.route||'|'||m.permission_key||'|'||m.sort_order||'|'||m.active from useradmin.menu_items m join useradmin.menu_items p on p.id = m.parent_id where m.code = 'reports.operational-reconciliation';" 'nexora_useradmin') 'menu item after Reporting data status'

    $rc.R = New-RcCompany 'R' 'STANDARD-IND-AS'
    $user = Invoke-InvProbe 'recon' $rc.R.Admin.Token @($rc.R.Company, '2026-04-01', $rc5Today)
    foreach ($label in 'events-Sales', 'events-Purchasing', 'events-Inventory', 'legs-Sales', 'legs-Purchasing', 'legs-Inventory', 'stock', 'jobwork', 'engine', 'openitems', 'balances') {
        Assert-Equal 'PermissionDenied' $user[$label] "$label refuses a user token"
    }
    # ListTargets is a MappingResolver RPC under the existing accounts.event.resolve (plan s4): a user caller keeps the Phase 2A rules
    # of Resolve (own organisation, data scope) - only the O26 read RPCs are service-only.
    Assert-Equal 'OK:2|0' $user['targets'] 'ListTargets keeps the Resolve rules for a user of the company (System Administrator)'
    $service = Invoke-InvProbe 'recon' (Get-RcServiceToken) @($rc.R.Company, '2026-04-01', $rc5Today)
    Assert-Equal 'OK:0|0|,OK:0|0|,OK:0|0|,OK:0,OK:0,OK:0' "$($service['events-Sales']),$($service['events-Purchasing']),$($service['events-Inventory']),$($service['legs-Sales']),$($service['legs-Purchasing']),$($service['legs-Inventory'])" 'source ledgers answer the Reporting token (empty company)'
    Assert-Equal 'OK:0.00|0.00|0.00|0|0,OK:0.00|0.00|0,OK:0|0,OK:0' "$($service['stock']),$($service['jobwork']),$($service['engine']),$($service['openitems'])" 'totals, Engine source events and open items'
    Assert-Equal 'OK:2|0,OK:0' "$($service['targets']),$($service['balances'])" 'ListTargets answers every slot (no rule yet: no account)'
}

Invoke-TestCase 'RC-05b' 'Document chain reconciled (part b, exit X6): after the opening stock receipt of the chain is booked in the accounts (opening receipts publish no event, W5), a run is Matched in D, S, M, O with no K row; stock value = GL of 1114 + 1116, owed value = GL of 2139; every chain document checked' {
    $rc5.Recon = New-InvUser "$($rcTag)r" $rc5.Company 'recon' $rcReconKeys
    # The tagged chain of step 8 came from an opening receipt (cost 20,000, no accounting event by design): book it as opening stock.
    $opening = Get-InvScalar "select coalesce(sum(p.cost_total), 0)::numeric(19,2) from inventory.stock_pieces p join inventory.stock_documents d on d.id = p.source_document_id where p.organization_id = '$($rc5.Company)' and d.document_type = 'Receipt';"
    Assert-Equal '20000.00' $opening 'opening receipt value of the chain company'
    Invoke-RcJournal @((New-RcLine '1114' 20000 0), (New-RcLine '3230' 0 20000)) 'RT recon opening stock of the chain' | Out-Null

    $d = Invoke-RcRun $rc5.Recon @{ from = "$rc5FyStart-04-01"; to = $rc5Today }
    $run = $d.run
    Assert-Equal 'Matched|0|0|0|0|0' (Format-RcOutcome $run) "Matched in every check (drift rows: $(Format-RcDrift $d); reason: $($run.failureReason))"
    Assert-Equal '' (Format-RcDrift $d) 'no drift row'
    Assert-Equal 'Manual|0|0|False' "$($run.trigger)|$($run.openExceptions)|$($run.pendingEvents)|$($run.truncated)" 'manual run, no open exception or pending event, not cut short'
    Assert-True ([int]$run.documentsChecked -ge 12) "every chain document checked ($($run.documentsChecked))"
    $engine = { param([string] $Codes, [string] $Sign) Get-SqlScalar "select coalesce(sum($Sign), 0)::numeric(19,2) from engine.gl_entries g where g.organization_id = '$($rc5.Company)' and g.ledger_account_id in (select unnest(array[$Codes]::uuid[]));" $rc5Engine }
    $stockAccounts = "'$(Get-RcAccount $rc5.Company '1114')','$(Get-RcAccount $rc5.Company '1116')'"
    $stockGl = & $engine $stockAccounts 'g.base_debit - g.base_credit'
    $payableGl = & $engine "'$(Get-RcAccount $rc5.Company '2139')'" 'g.base_credit - g.base_debit'
    Assert-Equal "$stockGl|$stockGl|$payableGl|$payableGl" "$(([decimal]$run.stockExpected).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))|$(([decimal]$run.stockGl).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))|$(([decimal]$run.payableExpected).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))|$(([decimal]$run.payableGl).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))" 'stock value = GL 1114 + 1116; owed value = GL 2139'
    Assert-True ([decimal]$stockGl -gt 0 -and [decimal]$payableGl -gt 0) "stock ($stockGl) and owed metal ($payableGl) are not zero"
    $info = @($d.differences.items | Where-Object information | ForEach-Object { $_.kind } | Sort-Object -Unique) -join ','
    Assert-True ($info -like '*JobWorkAccrual*' -and $info -like '*StockAccount*' -and $info -like '*StockLocation*') "information rows (stock accounts, location types, accrual): $info"
    $rc5.MatchedRun = $run.id
}

# Waits for a Matched run of the chain company (after a repair).
function Assert-RcMatched([string] $What) {
    $m = Invoke-RcRun $rc5.Recon
    Assert-Equal 'Matched|0|0|0|0|0' (Format-RcOutcome $m.run) "$What (drift rows: $(Format-RcDrift $m); reason: $($m.run.failureReason))"
    $m
}

function Get-RcSalesScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_sales' }

function Get-RcPurchasingScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_purchasing' }

Invoke-TestCase 'RC-06' 'D: a source event set back to Pending -> AnswerMissing; a Pending source event older than the pending age with no Engine row -> JournalMissing; an automatic Sales journal of an event Sales does not know (Sample harness) -> JournalWithoutDocument; restored (the harness journal reversed) -> Matched' {
    $answered = Get-RcSalesScalar "select event_id||'|'||published_at from sales.sales_accounting_events where organization_id = '$($rc5.Company)' and event_code = 'CUSTOMER_RECEIPT_RECEIVED' and status = 'Posted' limit 1;"
    Assert-True ([bool]$answered) 'the chain receipt has a Posted source event'
    $event, $published = $answered.Split('|', 2)
    $fabricated = [guid]::NewGuid().ToString()
    # Published longer ago than the pending age, whatever the time since the chain (the receipt may be younger than 30 s).
    Invoke-Sql "update sales.sales_accounting_events set status = 'Pending', published_at = now() - interval '10 minutes' where event_id = '$event';" -Database 'nexora_sales' | Out-Null
    Invoke-Sql "insert into sales.sales_accounting_events (event_id, organization_id, receipt_id, event_code, status, published_at) select '$fabricated', organization_id, receipt_id, event_code, 'Pending', now() - interval '10 minutes' from sales.sales_accounting_events where event_id = '$event';" -Database 'nexora_sales' | Out-Null
    $harness = [guid]::NewGuid().ToString()
    try {
        $document = @{ organizationUnitId = $rc5.B1; sourceModule = 'Sales'; sourceDocumentType = 'RtDocument'; sourceDocumentId = "RC06-$rcTag"; documentNumber = "RC06-$rcTag"; documentDate = $rc5Today
            narration = 'RT recon orphan'; partyId = $rc5.C1; bankAccountId = $rc5.Bank; paymentMethod = 'BankTransfer'; dueDate = $null }
        $sent = Invoke-Api POST "$SampleUrl/api/v1/dev/accounting-events" (@{ contract = 'CustomerAdvanceReceivedV1'; eventId = $harness; payload = @{ organizationId = $rc5.Company; document = $document; amount = 75 } } | ConvertTo-Json -Compress -Depth 8)
        Assert-Equal 200 $sent.Code "harness publish ($($sent.Body))"
        Wait-Until { (Get-SqlScalar "select outcome from engine.processed_accounting_events where source_event_id = '$harness';" $rc5Engine) -eq 'Posted' } 60 'harness event posted by the Engine'

        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|3|0|0|0|0' (Format-RcOutcome $d.run) "three D differences (rows: $(Format-RcDrift $d))"
        Assert-Equal 'D:AnswerMissing:CustomerReceipt,D:JournalMissing:CustomerReceipt,D:JournalWithoutDocument:RtDocument' (Format-RcDrift $d) 'AnswerMissing, JournalMissing and JournalWithoutDocument'
        $orphan = @($d.differences.items | Where-Object kind -eq 'JournalWithoutDocument')[0]
        Assert-Equal "Sales|$harness|True" "$($orphan.sourceModule)|$($orphan.sourceEventId)|$([bool]$orphan.journalNumber)" 'the orphan names the module, the event and its journal'
        Assert-Equal '2' "$($d.run.pendingEvents)" 'both Pending source events counted'
        Assert-Equal '3' "$((Invoke-InvAs $rc5.Recon GET "$rcRecon/runs/$($d.run.id)?check=D").Json.data.differences.totalCount)" 'differences of check D only'
    }
    finally {
        Invoke-Sql "update sales.sales_accounting_events set status = 'Posted', published_at = '$published' where event_id = '$event'; delete from sales.sales_accounting_events where event_id = '$fabricated';" -Database 'nexora_sales' | Out-Null
        # The harness journal is reversed even when an assertion failed, so no orphan is left for the later cases.
        Wait-Until { [bool](Get-SqlScalar "select journal_id from engine.processed_accounting_events where source_event_id = '$harness';" $rc5Engine) } 60 'harness journal'
        Undo-RcJournal (Get-SqlScalar "select journal_id from engine.processed_accounting_events where source_event_id = '$harness';" $rc5Engine)
    }
    Assert-RcMatched 'restored: source event answered, fabricated event removed, harness journal reversed' | Out-Null
}

Invoke-TestCase 'RC-07' 'S: a manual journal Dr 1114 / Cr 3230 100.00 -> one StockValue difference 100.00 (Inventory total expected, GL actual); its reversal -> Matched' {
    $journal = Invoke-RcJournal @((New-RcLine '1114' 100 0), (New-RcLine '3230' 0 100)) 'RT recon stock drift'
    try {
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|1|0|0|0' (Format-RcOutcome $d.run) "one S difference (rows: $(Format-RcDrift $d))"
        $row = @($d.differences.items | Where-Object kind -eq 'StockValue')[0]
        Assert-Equal '100.00|True' "$(([decimal]$row.difference).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))|$([decimal]$row.actual - [decimal]$row.expected -eq 100)" 'GL exceeds the Inventory total by 100.00'
        Assert-Equal "$($row.expected)|$($row.actual)" "$($d.run.stockExpected)|$($d.run.stockGl)" 'run totals equal the difference row'
    }
    finally { Undo-RcJournal $journal }
    Assert-RcMatched 'after the reversal' | Out-Null
}

Invoke-TestCase 'RC-08' 'M: a manual journal Dr 3230 / Cr 2139 50.00 -> MetalPayable difference 50.00; its reversal -> Matched' {
    $journal = Invoke-RcJournal @((New-RcLine '3230' 50 0), (New-RcLine '2139' 0 50)) 'RT recon payable drift'
    try {
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|0|1|0|0' (Format-RcOutcome $d.run) "one M difference (rows: $(Format-RcDrift $d))"
        $row = @($d.differences.items | Where-Object kind -eq 'MetalPayable')[0]
        Assert-Equal '50.00' ([decimal]$row.difference).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) 'metal payable GL exceeds the owed value by 50.00'
    }
    finally { Undo-RcJournal $journal }
    Assert-RcMatched 'after the reversal' | Out-Null
}

# C14b: check C (customer old-gold payable). Format-RcOutcome keeps its five counters (D, S, M, O, K); C is asserted on its own here and in
# every Matched run through the outcome.
Invoke-TestCase 'RC-08b' 'C (C14b): the chain holds no old-gold balance, so the carried values (0.00) match GL 21301 (0.00); a manual journal Dr 3230 / Cr 21301 40.00 -> one CustomerMetalPayable difference 40.00 (Sales carried total expected, GL actual); its reversal -> Matched' {
    $m = Invoke-RcRun $rc5.Recon
    Assert-Equal 'Matched|0|0.00|0.00' "$($m.run.outcome)|$($m.run.differencesCustomerMetal)|$(([decimal]$m.run.customerMetalExpected).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))|$(([decimal]$m.run.customerMetalGl).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))" 'check C matched at zero'
    $journal = Invoke-RcJournal @((New-RcLine '3230' 40 0), (New-RcLine '21301' 0 40)) 'RT recon customer metal drift'
    try {
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|0|0|0|0|1' "$(Format-RcOutcome $d.run)|$($d.run.differencesCustomerMetal)" "one C difference only (rows: $(Format-RcDrift $d))"
        Assert-Equal 'C:CustomerMetalPayable:' (Format-RcDrift $d) 'the difference row of check C'
        $row = @($d.differences.items | Where-Object kind -eq 'CustomerMetalPayable')[0]
        Assert-Equal '40.00|0.00|40.00' "$(([decimal]$row.difference).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))|$(([decimal]$row.expected).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))|$(([decimal]$row.actual).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))" 'GL 21301 exceeds the carried values by 40.00'
        Assert-Equal '1' "$((Invoke-InvAs $rc5.Recon GET "$rcRecon/runs/$($d.run.id)?check=C").Json.data.differences.totalCount)" 'differences of check C only'
    }
    finally { Undo-RcJournal $journal }
    Assert-RcMatched 'after the reversal' | Out-Null
}

# G3-C14b item 1 / 2: the set rule of an old-gold slot ($Event / $Component / $Side), active.
function Get-RcSetRule([string] $Event, [string] $Component, [string] $Side) {
    $rule = @((Invoke-InvAs $rc5.Recon GET "$rcEvents/mappings?eventCode=$Event").Json.data | Where-Object { $_.component -eq $Component -and $_.side -eq $Side -and $_.active })[0]
    Assert-True ([bool]$rule) "the active rule $Event $Component $Side"
    $rule
}

function Switch-RcRule($Rule, [string] $Action) {
    $r = Invoke-InvAs $rc5.Recon POST "$rcEvents/mappings/$($Rule.id)/$Action" @{ rowVersion = $Rule.rowVersion }
    Assert-Equal 200 $r.Code "rule $($Rule.eventCode) $($Rule.component) $($Rule.side) $Action ($($r.Body))"
    $r.Json.data
}

Invoke-TestCase 'RC-08c' 'S covers the old-gold stock slots (G3-C14b item 1): the company maps old gold received into stock and the gold return out of stock to its own account 1115 (rules of the set deactivated) -> 1115 is one of the stock accounts of check S, Matched; a journal Cr 1115 25.00 without an Inventory issue (a gold return journalled but missing in Inventory) -> one StockValue difference -25.00, check C untouched; reversed -> Matched; the set rules restored' {
    $slots = @(@('OLD_GOLD_RECEIVED', 'MetalReceived', 'Dr'), @('OLD_GOLD_BALANCE_RETURNED', 'InventoryIssued', 'Cr'))
    $set = @($slots | ForEach-Object { Get-RcSetRule $_[0] $_[1] $_[2] })
    $own = @()
    $off = @()
    $journal = $null
    try {
        foreach ($rule in $set) { $off += Switch-RcRule $rule 'deactivate' }
        foreach ($s in $slots) {
            $c = Invoke-InvAs $rc5.Recon POST "$rcEvents/mappings" @{ eventCode = $s[0]; component = $s[1]; side = $s[2]; accountSource = 'Fixed'; ledgerAccountId = (Get-RcAccount $rc5.Company '1115') }
            Assert-Equal 201 $c.Code "company rule $($s[0]) $($s[1]) $($s[2]) -> 1115 ($($c.Body))"
            $own += $c.Json.data
        }
        $m = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Matched|0|0|0|0|0|0' "$(Format-RcOutcome $m.run)|$($m.run.differencesCustomerMetal)" "Matched with old gold on its own stock account (rows: $(Format-RcDrift $m))"
        Assert-Equal 1 @($m.differences.items | Where-Object { $_.kind -eq 'StockAccount' -and "$($_.account)".StartsWith('1115') }).Count '1115 listed among the stock accounts of check S'
        $journal = Invoke-RcJournal @((New-RcLine '7897' 25 0), (New-RcLine '1115' 0 25)) 'RT recon old gold issued, missing in Inventory'
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|1|0|0|0|0' "$(Format-RcOutcome $d.run)|$($d.run.differencesCustomerMetal)" "one S difference only (rows: $(Format-RcDrift $d))"
        $row = @($d.differences.items | Where-Object kind -eq 'StockValue')[0]
        Assert-Equal '-25.00' ([decimal]$row.difference).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) 'GL stock 25.00 below Inventory'
    }
    finally {
        if ($journal) { Undo-RcJournal $journal }
        foreach ($rule in $own) { $null = Switch-RcRule $rule 'deactivate' }
        foreach ($rule in $off) { $null = Switch-RcRule $rule 'reactivate' }
    }
    Assert-RcMatched 'reversed, set rules restored' | Out-Null
}

# Check C "not applicable" (old gold not used): the four old-gold slots of Reporting:Operational (payable and stock).
$rcOldGoldSlots = @(@('OLD_GOLD_RECEIVED', 'CustomerMetalPayable', 'Cr'), @('OLD_GOLD_BALANCE_RETURNED', 'PayableSettled', 'Dr'), @('OLD_GOLD_RECEIVED', 'MetalReceived', 'Dr'),
    @('OLD_GOLD_BALANCE_RETURNED', 'InventoryIssued', 'Cr'))

function Get-RcCard([string] $Check) { @((Invoke-InvAs $rc5.Recon GET "$rcRecon/status").Json.data.checks | Where-Object check -eq $Check)[0] }

# A run in which check C is Not applicable: no drift from C, C not Matched (flag false, card NotApplicable), one information row with $Message.
function Assert-RcCNotApplicable([string] $Message, [string] $What) {
    $d = Invoke-RcRun $rc5.Recon
    Assert-Equal 'Matched|0|0|0|0|0|0|False' "$(Format-RcOutcome $d.run)|$($d.run.differencesCustomerMetal)|$($d.run.customerMetalApplicable)" "$What - the run is not Drift because of C (rows: $(Format-RcDrift $d))"
    $row = @($d.differences.items | Where-Object kind -eq 'CustomerMetalNotApplicable')
    Assert-Equal '1|C|True' "$($row.Count)|$($row[0].check)|$($row[0].information)" "$What - one information row of check C"
    Assert-True ($row[0].message -like $Message) "$What - message ($($row[0].message))"
    $card = Get-RcCard 'C'
    Assert-Equal 'NotApplicable|0' "$($card.status)|$($card.differences)" "$What - the C card is neutral, not Matched"
    $d
}

Invoke-TestCase 'RC-08d' 'C with an incomplete old-gold set-up and no old gold used (fix of G3-C14b item 2, condition a): the set rules OLD_GOLD_RECEIVED CustomerMetalPayable Cr (the payable 21301) and OLD_GOLD_BALANCE_RETURNED InventoryIssued Cr deactivated, no old-gold activity, no balance on 21301 -> C Not applicable ("Old-gold set-up is incomplete; not used yet" naming both slots), the run not Drift, the C card NotApplicable; reactivated -> Matched, C card Matched' {
    $set = @((Get-RcSetRule 'OLD_GOLD_RECEIVED' 'CustomerMetalPayable' 'Cr'), (Get-RcSetRule 'OLD_GOLD_BALANCE_RETURNED' 'InventoryIssued' 'Cr'))
    $off = @()
    try {
        foreach ($rule in $set) { $off += Switch-RcRule $rule 'deactivate' }
        $d = Assert-RcCNotApplicable 'Old-gold set-up is incomplete; not used yet.*' 'incomplete set-up'
        $row = @($d.differences.items | Where-Object kind -eq 'CustomerMetalNotApplicable')[0]
        Assert-True ($row.message -like '*OLD_GOLD_RECEIVED CustomerMetalPayable Cr*' -and $row.message -like '*OLD_GOLD_BALANCE_RETURNED InventoryIssued Cr*' -and $row.message -notlike '*PayableSettled*') "the two missing slots named, the mapped ones not ($($row.message))"
    }
    finally { foreach ($rule in $off) { $null = Switch-RcRule $rule 'reactivate' } }
    $m = Assert-RcMatched 'mapping restored'
    Assert-Equal '0|True' "$($m.run.differencesCustomerMetal)|$($m.run.customerMetalApplicable)" 'no C difference, C applicable'
    Assert-Equal 'Matched' "$((Get-RcCard 'C').status)" 'the C card Matched again'
}

Invoke-TestCase 'RC-08e' 'C without any old-gold mapping (test a, c): the four old-gold slot rules deactivated, no old-gold activity, no balance on 21301 -> C Not applicable "Old gold is not used by this company.", the run not Drift; a manual journal Dr 3230 / Cr 21301 40.00 (21301 found through the deactivated rule) -> Drift: CustomerMetalMapping naming the four slots and CustomerMetalPayable 40.00, C card Drift; reversed -> Not applicable again; reactivated -> Matched' {
    $set = @($rcOldGoldSlots | ForEach-Object { Get-RcSetRule $_[0] $_[1] $_[2] })
    $off = @()
    $journal = $null
    try {
        foreach ($rule in $set) { $off += Switch-RcRule $rule 'deactivate' }
        $null = Assert-RcCNotApplicable 'Old gold is not used by this company.' 'no mapping, no activity'
        $journal = Invoke-RcJournal @((New-RcLine '3230' 40 0), (New-RcLine '21301' 0 40)) 'RT recon old gold payable without mapping'
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|0|0|0|0|2|True' "$(Format-RcOutcome $d.run)|$($d.run.differencesCustomerMetal)|$($d.run.customerMetalApplicable)" "a balance on 21301 makes C drift (rows: $(Format-RcDrift $d))"
        Assert-Equal 'C:CustomerMetalMapping:,C:CustomerMetalPayable:' (Format-RcDrift $d) 'the mapping and the value differences of check C'
        $row = @($d.differences.items | Where-Object kind -eq 'CustomerMetalMapping')[0]
        foreach ($s in $rcOldGoldSlots) { Assert-True ($row.message -like "*$($s -join ' ')*") "slot $($s -join ' ') named ($($row.message))" }
        $value = @($d.differences.items | Where-Object kind -eq 'CustomerMetalPayable')[0]
        Assert-Equal '40.00' ([decimal]$value.difference).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) 'GL 21301 40.00 above the carried values'
        Assert-Equal 'Drift|2' "$((Get-RcCard 'C').status)|$((Get-RcCard 'C').differences)" 'the C card shows Drift'
        Undo-RcJournal $journal
        $journal = $null
        $null = Assert-RcCNotApplicable 'Old gold is not used by this company.' 'journal reversed (balance 0.00)'
    }
    finally {
        if ($journal) { Undo-RcJournal $journal }
        foreach ($rule in $off) { $null = Switch-RcRule $rule 'reactivate' }
    }
    Assert-RcMatched 'mapping restored' | Out-Null
    Assert-Equal 'Matched' "$((Get-RcCard 'C').status)" 'the C card Matched again'
}

Invoke-TestCase 'RC-09' 'O: an open item''s open amount changed by test SQL in the Engine -> OpenItems difference on 1131; restored -> Matched' {
    $item = Get-SqlScalar "select id from engine.open_items where organization_id = '$($rc5.Company)' and ledger_account_id = '$($rc5.Receivable)' and status <> 'Reversed' and open_amount >= 1 order by created_at limit 1;" $rc5Engine
    Assert-True ([bool]$item) 'an open item with an open amount on 1131'
    try {
        Invoke-Sql "update engine.open_items set open_amount = open_amount - 1, change_version = change_version + 1 where id = '$item';" -Database $rc5Engine | Out-Null
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|0|0|1|0' (Format-RcOutcome $d.run) "one O difference (rows: $(Format-RcDrift $d))"
        $row = @($d.differences.items | Where-Object kind -eq 'OpenItems')[0]
        Assert-Equal "$($rc5.Receivable)|1131|1.00" "$($row.ledgerAccountId)|$("$($row.account)".Substring(0, 4))|$([math]::Abs([decimal]$row.difference).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))" 'difference of 1.00 on 1131'
    }
    finally { Invoke-Sql "update engine.open_items set open_amount = open_amount + 1, change_version = change_version + 1 where id = '$item';" -Database $rc5Engine | Out-Null }
    Assert-RcMatched 'restored' | Out-Null
}

Invoke-TestCase 'RC-10' 'Failed on both sides: the stock-increase rule deactivated, a stock adjustment -> posting exception; the run counts open_exceptions = 1, no D difference for it, the stock difference listed; rule reactivated + reprocess -> Matched' {
    $rule = @((Invoke-InvAs $rc5.Recon GET "$rcEvents/mappings?eventCode=STOCK_ADJUSTMENT_POSTED").Json.data | Where-Object { $_.component -eq 'Increase' -and $_.side -eq 'Dr' -and $_.active })[0]
    Assert-True ([bool]$rule) 'the set rule STOCK_ADJUSTMENT_POSTED Increase Dr'
    $off = Invoke-InvAs $rc5.Recon POST "$rcEvents/mappings/$($rule.id)/deactivate" @{ rowVersion = $rule.rowVersion }
    Assert-Equal 200 $off.Code "rule deactivated ($($off.Body))"
    $adjustment = Invoke-InvAs $rc5.Admin POST "$InvApi/stock/adjustments" ([ordered]@{ unitId = $rc5.B1; documentDate = $null; reason = 'RT recon unmapped'; note = $null; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = @([ordered]@{ kind = $null; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $rc5.Lot; categoryId = $null; designId = $null
                    purityId = $null; description = $null; stoneDetails = $null; purityPercent = $null; grossWeight = 0.5; stoneWeight = $null; huid = $null; costMetal = $null; costMaking = $null
                    costStone = $null; costHallmark = $null; costValue = $null; locationId = $null }) })
    $exception = $null
    try {
        Assert-Equal 201 $adjustment.Code "adjustment draft ($($adjustment.Body))"
        Assert-Equal 200 (Invoke-InvAs $rc5.Admin POST "$InvApi/stock/adjustments/$($adjustment.Json.data.id)/submit" @{ rowVersion = $adjustment.Json.data.rowVersion }).Code 'adjustment submitted'
        $doc = $adjustment.Json.data.id
        Wait-Until { (Get-InvScalar "select status||'|'||accounting_status from inventory.stock_documents where id = '$doc';") -eq 'Posted|Failed' } 90 'adjustment Posted, accounting Failed'
        $exception = Get-SqlScalar "select id from engine.posting_exceptions where organization_id = '$($rc5.Company)' and status = 'Open' and event_code = 'STOCK_ADJUSTMENT_POSTED';" $rc5Engine
        Assert-True ([bool]$exception) 'an open posting exception'

        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|1|0|0|0' (Format-RcOutcome $d.run) "only the stock difference (rows: $(Format-RcDrift $d))"
        Assert-Equal '1' "$($d.run.openExceptions)" 'the Failed event with its open exception is counted'
        Assert-Equal 0 @($d.differences.items | Where-Object { $_.check -eq 'D' }).Count 'no D difference for it'
    }
    finally {
        # The rule is restored and the exception reprocessed even when an assertion failed (no leftover for the later cases).
        $on = Invoke-InvAs $rc5.Recon POST "$rcEvents/mappings/$($rule.id)/reactivate" @{ rowVersion = $off.Json.data.rowVersion }
        Assert-Equal 200 $on.Code "rule reactivated ($($on.Body))"
        if ($exception) { Assert-Equal 200 (Invoke-InvAs $rc5.Recon POST "$GatewayUrl/api/v1/accounts/posting-exceptions/$exception/reprocess").Code 'exception reprocessed' }
    }
    Wait-Until { (Get-InvScalar "select accounting_status from inventory.stock_documents where id = '$doc';") -eq 'Posted' } 90 'adjustment accounting Posted after the reprocess'
    $m = Assert-RcMatched 'mapping restored and reprocessed'
    Assert-Equal '0' "$($m.run.openExceptions)" 'no open exception left'
}

Invoke-TestCase 'RC-11' 'In flight and configuration: a source event Pending for less than the pending age is not a difference (counted as pending); a company without stock / payable rules -> run Failed with reconciliation.accounts_missing, no differences' {
    $event = Get-RcSalesScalar "select event_id||'|'||published_at from sales.sales_accounting_events where organization_id = '$($rc5.Company)' and event_code = 'SALES_TAX_INVOICE_POSTED' and status = 'Posted' limit 1;"
    $id, $published = $event.Split('|', 2)
    try {
        Invoke-Sql "update sales.sales_accounting_events set status = 'Pending', published_at = now() where event_id = '$id';" -Database 'nexora_sales' | Out-Null
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Matched|0|0|0|0|0' (Format-RcOutcome $d.run) "an event younger than the pending age is in flight (rows: $(Format-RcDrift $d))"
        Assert-Equal '1' "$($d.run.pendingEvents)" 'counted as pending'
    }
    finally { Invoke-Sql "update sales.sales_accounting_events set status = 'Posted', published_at = '$published' where event_id = '$id';" -Database 'nexora_sales' | Out-Null }

    $rc.R.Recon = New-InvUser "$($rcTag)rr" $rc.R.Company 'recon' $rcReconKeys
    $f = Invoke-RcRun $rc.R.Recon
    Assert-Equal 'Failed|0' "$($f.run.outcome)|$($f.differences.totalCount)" 'Failed without differences'
    Assert-True ("$($f.run.failureReason)" -like 'reconciliation.accounts_missing:*') "reason names the missing accounts ($($f.run.failureReason))"
}

Invoke-TestCase 'RC-12' 'Permissions and scope: view without reports.reconciliation.view 403; run without reports.reconciliation.run 403; a branch-restricted user 403 data_scope.denied; a second run while one is Running 409 reconciliation.running; the manual run audited once; status cards' {
    $none = New-InvUser "$($rcTag)rn" $rc5.Company 'norecon' @('accounts.coa.view')
    Assert-Equal 403 (Invoke-InvAs $none GET "$rcRecon/status").Code 'status without reports.reconciliation.view'
    Assert-Equal 403 (Invoke-InvAs $none GET "$rcRecon/runs").Code 'runs without reports.reconciliation.view'
    $viewer = New-InvUser "$($rcTag)rv" $rc5.Company 'reconview' @('reports.reconciliation.view')
    Assert-Equal 200 (Invoke-InvAs $viewer GET "$rcRecon/status").Code 'status with reports.reconciliation.view'
    Assert-Equal 403 (Invoke-InvAs $viewer POST "$rcRecon/runs" @{}).Code 'run without reports.reconciliation.run'
    $branch = New-InvUser "$($rcTag)rb" $rc5.Company 'reconbranch' @('reports.reconciliation.view', 'reports.reconciliation.run')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($branch.Id)/data-scopes?organizationId=$($rc5.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $rc5.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    Assert-InvError (Invoke-InvAs $branch GET "$rcRecon/status") 403 'data_scope.denied' 'status for a branch-restricted user'
    Assert-InvError (Invoke-InvAs $branch POST "$rcRecon/runs" @{}) 403 'data_scope.denied' 'run for a branch-restricted user'
    Assert-InvError (Invoke-InvAs $rc5.Recon POST "$rcRecon/runs" @{ from = $rc5Today; to = "$rc5FyStart-04-01" }) 400 'reconciliation.window_invalid' 'window end before its start'

    $first = Start-RcRun $rc5.Recon
    Assert-InvError (Invoke-InvAs $rc5.Recon POST "$rcRecon/runs" @{}) 409 'reconciliation.running' 'second run while one is Running'
    $d = Wait-RcRun $rc5.Recon $first
    Assert-Equal 'Matched' $d.run.outcome 'the first run finished'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'reports.operational-reconciliation.completed' and entity_id = '$first';" 'nexora_audit') -eq '1' } 30 'one audit of the manual run'
    Assert-Equal 'Report|Succeeded' (Get-SqlScalar "select category||'|'||outcome from audit.audit_records where entity_id = '$first';" 'nexora_audit') 'audit category and outcome'
    Assert-Equal 'RT recon' (Invoke-InvAs $viewer GET "$rcRecon/runs?pageSize=1").Json.data.items[0].requestedByName 'runs list shows the display name of the requester'

    $s = (Invoke-InvAs $viewer GET "$rcRecon/status").Json.data
    Assert-Equal 'D:Matched,S:Matched,M:Matched,C:Matched,O:Matched,K:Matched,J:Matched' ((@($s.checks) | ForEach-Object { "$($_.check):$($_.status)" }) -join ',') 'status per check from the latest finished run'
    Assert-Equal "$first|False" "$($s.latestFinishedRun.id)|$($s.scheduledRuns)" 'latest finished run; scheduled runs off in the harness'
    Assert-Equal 404 (Invoke-InvAs $rc.R.Recon GET "$rcRecon/runs/$first").Code "another company's run"
}

# Moves every operational run of the chain company two hours back, so the scheduler finds it due (IntervalMinutes 60 in RC-13).
function Move-RcRunsBack { Invoke-Sql "update reporting.operational_reconciliation_runs set started_at = started_at - interval '2 hours', claimed_at = claimed_at - interval '2 hours', finished_at = finished_at - interval '2 hours' where organization_id = '$($rc5.Company)';" -Database $rcReportDb | Out-Null }

# Waits for a finished scheduled run of the chain company started after $After; returns its detail.
function Wait-RcScheduled([string] $After) {
    $id = $null
    Wait-Until { $script:rcScheduledId = Get-RcReportScalar "select id from reporting.operational_reconciliation_runs where organization_id = '$($rc5.Company)' and trigger = 'Scheduled' and outcome <> 'Running' and started_at > '$After' order by started_at desc limit 1;"; [bool]$script:rcScheduledId } 120 'a scheduled operational run of the chain company'
    (Invoke-InvAs $rc5.Recon GET "$rcRecon/runs/$($script:rcScheduledId)?pageSize=100").Json.data
}

Invoke-TestCase 'RC-13' 'Scheduled run (IntervalMinutes 60): a due company gets a Scheduled run over the lookback window, requested by System; Matched -> not audited; Drift (a stock journal) -> audited; no due company -> no run' {
    $reportingProject = Join-Path $NexoraApiRoot 'src\Services\Reporting\Nexora.Reporting.Api'
    $marker = '1900-01-01'
    $scheduled = $reportingSettings.Clone()
    $scheduled['Reporting__OperationalReconciliation__IntervalMinutes'] = '60'
    # Every other live company counts as reconciled now (placeholder rows, removed afterwards) - only the chain company can be due.
    Invoke-Sql "insert into reporting.operational_reconciliation_runs (id, organization_id, trigger, outcome, window_from, window_to, documents_checked, differences_documents, differences_stock, differences_payable, differences_open_items, differences_stock_legs, open_exceptions, pending_events, truncated, started_at, claimed_at, finished_at) select gen_random_uuid(), c.organization_id, 'Scheduled', 'Matched', '$marker', '$marker', 0, 0, 0, 0, 0, 0, 0, 0, false, now(), now(), now() from reporting.reporting_companies c where c.status = 'Live' and c.organization_id <> '$($rc5.Company)';" -Database $rcReportDb | Out-Null
    $journal = $null
    try {
        Stop-TestService $script:reportingService
        Wait-Until { -not (Test-NexoraPortInUse 7181) } 30 'Reporting stopped'
        $start = Get-RcReportScalar "select now();"
        Move-RcRunsBack
        $script:reportingService = Start-TestService 'reporting-rc13' $reportingProject 7181 $scheduled
        Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Reporting ready with scheduled runs on'

        $m = Wait-RcScheduled $start
        Assert-Equal 'Matched|0|0|0|0|0' (Format-RcOutcome $m.run) "scheduled run Matched (rows: $(Format-RcDrift $m); reason: $($m.run.failureReason))"
        $lookback = ([datetime]::ParseExact($rc5Today, 'yyyy-MM-dd', $null)).AddDays(-34).ToString('yyyy-MM-dd')
        Assert-Equal "Scheduled|System|$lookback|$rc5Today" "$($m.run.trigger)|$($m.run.requestedByName)|$($m.run.windowFrom)|$($m.run.windowTo)" 'trigger, requester and lookback window (35 days)'
        Assert-Equal 'True' "$((Invoke-InvAs $rc5.Recon GET "$rcRecon/status").Json.data.scheduledRuns)" 'status shows scheduled runs on'
        Start-Sleep -Seconds 5
        Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($m.run.id)';" 'nexora_audit') 'a Matched scheduled run is not audited'
        Assert-Equal '1' (Get-RcReportScalar "select count(*) from reporting.operational_reconciliation_runs where organization_id = '$($rc5.Company)' and started_at > '$start';") 'no second run while the company is not due'

        $journal = Invoke-RcJournal @((New-RcLine '1114' 100 0), (New-RcLine '3230' 0 100)) 'RT recon scheduled drift'
        $second = Get-RcReportScalar "select now();"
        Move-RcRunsBack
        $d = Wait-RcScheduled $second
        Assert-Equal 'Drift|0|1|0|0|0' (Format-RcOutcome $d.run) "scheduled run Drift (rows: $(Format-RcDrift $d))"
        Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'reports.operational-reconciliation.completed' and entity_id = '$($d.run.id)';" 'nexora_audit') -eq '1' } 30 'a Drift scheduled run is audited'
    }
    finally {
        Invoke-Sql "delete from reporting.operational_reconciliation_runs where window_from = '$marker';" -Database $rcReportDb | Out-Null
        if ($journal) { Undo-RcJournal $journal }
        Stop-TestService $script:reportingService
        Wait-Until { -not (Test-NexoraPortInUse 7181) } 30 'Reporting stopped'
        $script:reportingService = Start-TestService 'reporting' $reportingProject 7181 $reportingSettings
        Wait-Until { (Invoke-Api GET "$ReportingUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Reporting ready with the harness settings'
    }
    Assert-Equal '0' (Get-RcReportScalar "select count(*) from reporting.operational_reconciliation_runs where window_from = '$marker';") 'placeholder runs removed'
    Assert-RcMatched 'after the reversal (manual run)' | Out-Null
}

# ---- RC-17 (C13 follow-up): an unexpected error ends the run Failed --------------------------------------------------------------------
Invoke-TestCase 'RC-17' 'Unexpected error (C13 follow-up, as E-C13-3): a Drift run whose differences cannot be stored (the differences table renamed by test SQL) ends Failed with reconciliation.unexpected_error, not Running, audited once (Failed; the audit of the unsaved result is discarded), no differences; after the restore and the reversal the next run is Matched' {
    $journal = Invoke-RcJournal @((New-RcLine '1114' 100 0), (New-RcLine '3230' 0 100)) 'RT recon unexpected error'
    $renamed = $false
    try {
        # Test simulation (s7.2): only this runner writes the table; renamed for one run and restored in finally. The run detail
        # endpoint reads the table too, so the run row is polled in the database while it is renamed.
        Invoke-Sql 'alter table reporting.operational_reconciliation_differences rename to operational_reconciliation_differences_rt_hold;' -Database $rcReportDb | Out-Null
        $renamed = $true
        $id = Start-RcRun $rc5.Recon
        $state = { Get-RcReportScalar "select outcome||'|'||coalesce(failure_reason, '') from reporting.operational_reconciliation_runs where id = '$id';" }
        Wait-Until { (& $state) -notlike 'Running|*' } 180 'the run has finished'
        $f = & $state
        Assert-True ($f -like 'Failed|reconciliation.unexpected_error:*') "run Failed with reconciliation.unexpected_error ($f)"
        Assert-True ($f -notlike '*1114*' -and $f -notlike '*100.00*') "the reason names no data values ($f)"
        Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'reports.operational-reconciliation.completed' and entity_id = '$id';" 'nexora_audit') -eq '1' } 30 'the Failed run is audited'
        Assert-Equal 'Failed' (Get-SqlScalar "select outcome from audit.audit_records where entity_id = '$id';" 'nexora_audit') 'audit outcome Failed'
    }
    finally {
        if ($renamed) { Invoke-Sql 'alter table reporting.operational_reconciliation_differences_rt_hold rename to operational_reconciliation_differences;' -Database $rcReportDb | Out-Null }
        Undo-RcJournal $journal
    }
    Assert-Equal '0' (Get-RcReportScalar "select count(*) from reporting.operational_reconciliation_differences where run_id = '$id';") 'no difference stored for the Failed run'
    Assert-RcMatched 'after the restore and the reversal' | Out-Null
    # The audit queued with the result that could not be saved is discarded with it (EfOutboxUnitOfWork): one record, Failed.
    Assert-Equal 'Failed' ((@(Invoke-Sql "select outcome from audit.audit_records where entity_id = '$id';" -Scalar -Database 'nexora_audit') | Where-Object { $_ }) -join ',') 'only the Failed audit record, none for the result that was not saved'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'RC-14' 'Outage: Inventory stopped -> run Failed with dependency_unavailable naming Inventory, no differences, audited; after the restart -> Matched' {
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            $f = Invoke-RcRun $rc5.Recon
            Assert-Equal 'Failed|0' "$($f.run.outcome)|$($f.differences.totalCount)" 'Failed without differences'
            Assert-True ("$($f.run.failureReason)" -like 'dependency_unavailable*' -and "$($f.run.failureReason)" -like '*Inventory*') "reason names the unavailable Inventory ($($f.run.failureReason))"
            Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'reports.operational-reconciliation.completed' and entity_id = '$($f.run.id)';" 'nexora_audit') -eq '1' } 30 'the Failed run is audited'
            Assert-Equal 'Failed' (Get-SqlScalar "select outcome from audit.audit_records where entity_id = '$($f.run.id)';" 'nexora_audit') 'audit outcome Failed'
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
        Assert-RcMatched 'after the Inventory restart' | Out-Null
    }
}

Invoke-TestCase 'RC-15' 'K: a purchase return whose stock leg failed -> StockFailed naming the debit note and the reason; a sales invoice whose stock answer is pending longer than the pending age -> StockPending; K rows make the run Drift; answers restored -> no K rows' {
    $returner = New-InvUser "$($rcTag)rp" $rc5.Company 'returns' @('purchasing.bill.view', 'purchasing.return.view', 'purchasing.return.create', 'purchasing.return.post')
    $billId = Get-RcPurchasingScalar "select id from purchasing.purchase_bills where organization_id = '$($rc5.Company)' and status = 'Posted' limit 1;"
    $billLine = Get-RcPurchasingScalar "select id from purchasing.purchase_bill_lines where bill_id = '$billId' limit 1;"
    $draft = Invoke-InvAs $returner POST "$GatewayUrl/api/v1/purchasing/returns" ([ordered]@{ billId = $billId; returnDate = $null; reason = 'RT recon return'; roundOff = 0; lines = @([ordered]@{ billLineId = $billLine; grossWeight = 1; tagNumbers = $null; amount = $null }) })
    Assert-Equal 201 $draft.Code "return draft ($($draft.Body))"
    Assert-Equal 200 (Invoke-InvAs $returner POST "$GatewayUrl/api/v1/purchasing/returns/$($draft.Json.data.id)/post" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'return posted'
    $returnId = $draft.Json.data.id
    Wait-Until { (Get-RcPurchasingScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.purchase_returns where id = '$returnId';") -eq 'Posted|Issued|Posted' } 120 'debit note Posted, stock Issued'
    Assert-RcMatched 'a real purchase return reconciles' | Out-Null

    $number = Get-RcPurchasingScalar "select number from purchasing.purchase_returns where id = '$returnId';"
    $invoice = Get-RcSalesScalar "select id||'|'||number from sales.sales_invoices where organization_id = '$($rc5.Company)' and status = 'Posted' order by posted_at limit 1;"
    $invoiceId, $invoiceNumber = $invoice.Split('|')
    # The stock answers as Inventory would give them on a refusal / a held-back consumer (only the answer columns of posted documents may change).
    try {
        Invoke-Sql "update purchasing.purchase_returns set stock_status = 'Failed', stock_message = 'RT pieces sold meanwhile' where id = '$returnId';" -Database 'nexora_purchasing' | Out-Null
        Invoke-Sql "update sales.sales_invoices set stock_status = 'Pending' where id = '$invoiceId';" -Database 'nexora_sales' | Out-Null
        $d = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|0|0|0|2' (Format-RcOutcome $d.run) "two K rows make the run Drift (rows: $(Format-RcDrift $d))"
        Assert-Equal 'K:StockFailed:PurchaseReturn,K:StockPending:SalesInvoice' (Format-RcDrift $d) 'StockFailed and StockPending'
        $failed = @($d.differences.items | Where-Object kind -eq 'StockFailed')[0]
        Assert-True ("$($failed.documentNumber)" -eq $number -and "$($failed.message)" -like '*RT pieces sold meanwhile*') "names the debit note and the reason ($($failed.message))"
        Assert-Equal $invoiceNumber @($d.differences.items | Where-Object kind -eq 'StockPending')[0].documentNumber 'names the invoice'
    }
    finally {
        Invoke-Sql "update purchasing.purchase_returns set stock_status = 'Issued', stock_message = null where id = '$returnId';" -Database 'nexora_purchasing' | Out-Null
        Invoke-Sql "update sales.sales_invoices set stock_status = 'Issued' where id = '$invoiceId';" -Database 'nexora_sales' | Out-Null
    }
    Assert-RcMatched 'answers restored: no K rows' | Out-Null
}

Invoke-TestCase 'RC-16' 'J (information): a job receipt with 1,200.00 making charges, then a supplier bill of the karigar with 1,000.00 service charges -> UnbilledJobWork of the karigar up by 200.00, JobWorkAccrual beside the GL of 2117; the run outcome is not changed by J' {
    $before = Invoke-RcRun $rc5.Recon
    $unbilled = { param($Detail) $row = @($Detail.differences.items | Where-Object { $_.kind -eq 'UnbilledJobWork' -and "$($_.message)" -like "*K1-$rcTag*" })[0]; if ($row) { [decimal]$row.expected } else { [decimal]0 } }
    $u0 = & $unbilled $before

    $order = Invoke-Rc5Purchasing POST 'job-orders' ([ordered]@{ unitId = $rc5.B1; partyId = $rc5.K1; orderDate = $rc5Today; promisedDate = $null; note = $null; lines = @(
                [ordered]@{ categoryId = $rc5.CHAIN; purityId = $null; description = 'RT recon chain 2'; piecesOrdered = 1; estGrossWeight = $null; estNetWeight = $null; wastagePercent = 0; makingPerGram = 600; stoneDetails = $null }) })
    Assert-Equal 201 $order.Code "job order draft ($($order.Body))"
    $jo = Invoke-Rc5Purchasing POST "job-orders/$($order.Json.data.id)/confirm" @{ rowVersion = $order.Json.data.rowVersion }
    Assert-Equal 200 $jo.Code "job order confirmed ($($jo.Body))"
    $receipt = Invoke-Rc5Purchasing POST 'job-receipts' ([ordered]@{ jobOrderId = $jo.Json.data.id; receiptDate = $rc5Today; locationId = $rc5.SR1; karigarRef = 'RT-RC16'; note = $null; pieces = @(
                [ordered]@{ jobOrderLineId = @($jo.Json.data.lines)[0].id; description = 'RT recon chain 2'; grossWeight = 2; stoneWeight = 0; stoneDetails = $null; stoneValue = 0; hallmarkCharge = 0; huid = (New-Rc5Huid) }) })
    Assert-Equal 201 $receipt.Code "job receipt draft ($($receipt.Body))"
    Assert-Equal 200 (Invoke-Rc5Purchasing POST "job-receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }).Code 'job receipt posted'
    $receiptId = $receipt.Json.data.id
    Wait-Until { (Get-RcPurchasingScalar "select status||'|'||stock_status||'|'||accounting_status from purchasing.job_receipts where id = '$receiptId';") -eq 'Posted|Issued|Posted' } 150 'job receipt Posted'
    Assert-Equal '1200.00' (Get-RcPurchasingScalar "select (making_amount + stone_amount + hallmark_amount)::numeric(19,2) from purchasing.job_receipts where id = '$receiptId';") 'charges accrued by the receipt'

    $jobwork = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($rc5.Company)' and code = 'JOBWORK';"
    Set-Rc5Category 'JOBWORK' @{ taxCodeId = (Get-RcScalar "select id from acctcfg.tax_codes where organization_id = '$($rc5.Company)' and code = 'GST5' and kind = 'Service';") }
    $line = [ordered]@{ categoryId = $jobwork; description = 'RT recon job work'; purityId = $null; purityPercent = $null; grossWeight = $null; stoneWeight = $null; amount = 1000; useBoardRate = $false; taxCodeId = $null }
    $bill = Invoke-Rc5Purchasing POST 'bills' ([ordered]@{ unitId = $rc5.B1; partyId = $rc5.K1; supplierBillNo = "RC16-$rcTag"; billDate = $rc5Today; dueDate = $null; locationId = $null
            roundOff = 0; taxCodeId = $null; note = $null; lines = @($line) })
    Assert-Equal 201 $bill.Code "karigar bill draft ($($bill.Body))"
    Assert-Equal 200 (Invoke-Rc5Purchasing POST "bills/$($bill.Json.data.id)/post" @{ rowVersion = $bill.Json.data.rowVersion }).Code 'karigar bill posted'
    $billId = $bill.Json.data.id
    Wait-Until { (Get-RcPurchasingScalar "select status||'|'||accounting_status from purchasing.purchase_bills where id = '$billId';") -eq 'Posted|Posted' } 150 'karigar bill Posted'

    $after = Invoke-RcRun $rc5.Recon
    Assert-Equal 'Matched|0|0|0|0|0' (Format-RcOutcome $after.run) "J never changes the outcome (rows: $(Format-RcDrift $after))"
    Assert-Equal '200.00' ((& $unbilled $after) - $u0).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) 'unbilled job work of the karigar up by 200.00'
    $accrual = @($after.differences.items | Where-Object kind -eq 'JobWorkAccrual')[0]
    $gl2117 = Get-SqlScalar "select coalesce(sum(base_credit - base_debit), 0)::numeric(19,2) from engine.gl_entries where organization_id = '$($rc5.Company)' and ledger_account_id = '$(Get-RcAccount $rc5.Company '2117')';" $rc5Engine
    Assert-Equal "J|True|$gl2117" "$($accrual.check)|$($accrual.information)|$(([decimal]$accrual.actual).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))" 'JobWorkAccrual is information beside the GL of 2117'
    Assert-Equal ([decimal]$after.run.accrualUnbilled) ([decimal]$accrual.expected) 'run total of unbilled job work'
}

Invoke-TestCase 'RC-18' 'C with old gold paid for immediately (test b, condition b): one old-gold receipt of C1 paid at once by bank transfer (no customer balance, no ledger row, journal Dr stock / Cr bank) -> with every mapping Matched; the four old-gold slot rules deactivated -> Drift, CustomerMetalMapping naming the four slots (activity without a balance), C card Drift; reactivated -> Matched' {
    $user = New-InvUser "$($rcTag)g" $rc5.Company 'oldgold' @('sales.oldgold.view', 'sales.oldgold.create', 'sales.oldgold.post')
    $oldGold = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($rc5.Company)' and code = 'OLDGOLD';"
    Assert-True ([bool]$oldGold) 'OLDGOLD category of the inventory template'
    $body = [ordered]@{ unitId = $rc5.B1; customerId = $rc5.C1; walkInName = $null; walkInMobile = $null; settlement = 'PayOut'; orderId = $null; locationId = $rc5.SR1; paymentMode = 'BankTransfer'
        bankAccountId = $rc5.Bank; paymentReference = 'RT-RC18'; note = 'RT recon old gold paid at once'
        lines = @([ordered]@{ categoryId = $oldGold; purityId = $null; description = 'RT old ring'; pieces = 1; grossWeight = 0.8; lessWeight = 0; testedPurityPercent = $null; deductionPercent = $null }) }
    $d = Invoke-InvAs $user POST "$GatewayUrl/api/v1/sales/old-gold" $body
    Assert-Equal 201 $d.Code "old-gold receipt draft ($($d.Body))"
    $id = $d.Json.data.id
    Assert-Equal 200 (Invoke-InvAs $user POST "$GatewayUrl/api/v1/sales/old-gold/$id/post" @{ rowVersion = $d.Json.data.rowVersion }).Code 'old-gold receipt posted'
    Wait-Until { (Get-RcSalesScalar "select status||'|'||stock_status||'|'||accounting_status from sales.old_gold_receipts where id = '$id';") -eq 'Posted|Received|Posted' } 150 'receipt posted, received and journalled'
    Assert-Equal '0|0' (Get-RcSalesScalar "select (select count(*) from sales.customer_metal_ledger where organization_id = '$($rc5.Company)')||'|'||(select count(*) from sales.customer_metal_balances where organization_id = '$($rc5.Company)');") 'paid at once: no ledger row, no balance'
    $m = Assert-RcMatched 'old gold paid at once, every mapping active'
    Assert-Equal '0|True|0.00' "$($m.run.differencesCustomerMetal)|$($m.run.customerMetalApplicable)|$(([decimal]$m.run.customerMetalGl).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture))" 'C compared: no balance, GL 21301 0.00'
    $set = @($rcOldGoldSlots | ForEach-Object { Get-RcSetRule $_[0] $_[1] $_[2] })
    $off = @()
    try {
        foreach ($rule in $set) { $off += Switch-RcRule $rule 'deactivate' }
        $r = Invoke-RcRun $rc5.Recon
        Assert-Equal 'Drift|0|0|0|0|0|1|True' "$(Format-RcOutcome $r.run)|$($r.run.differencesCustomerMetal)|$($r.run.customerMetalApplicable)" "activity without mapping is drift (rows: $(Format-RcDrift $r))"
        Assert-Equal 'C:CustomerMetalMapping:' (Format-RcDrift $r) 'the mapping difference of check C'
        $row = @($r.differences.items | Where-Object kind -eq 'CustomerMetalMapping')[0]
        foreach ($s in $rcOldGoldSlots) { Assert-True ($row.message -like "*$($s -join ' ')*") "slot $($s -join ' ') named ($($row.message))" }
        Assert-Equal 0 @($r.differences.items | Where-Object kind -eq 'CustomerMetalNotApplicable').Count 'not Not applicable'
        Assert-Equal 'Drift|1' "$((Get-RcCard 'C').status)|$((Get-RcCard 'C').differences)" 'the C card shows Drift'
    }
    finally { foreach ($rule in $off) { $null = Switch-RcRule $rule 'reactivate' } }
    Assert-RcMatched 'mapping restored' | Out-Null
}
