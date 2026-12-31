<#
.SYNOPSIS
    Accounting Configuration service runtime tests (Phase 2A, Sprint 6 C1). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    AC-01..AC-07 (docs/implementation/Phase2A_Sprint6_Plan.md C1): service start-up and migration, permission catalogue in
    User Administration, setting catalogue in Configuration (first service besides Configuration that declares settings),
    the organisation projection fed by User Administration's events, the accounting context endpoint through the gateway
    with the on-demand fill of an unknown organisation (gRPC with the caller's token), the permission check (403 audited)
    and idempotent / order-safe event handling (duplicate EventId, outdated event).

    AC-08..AC-15 (C2, ChartOfAccounts.md §2) run in the company created by AC-04, so every run starts with an empty chart:
    reference data and the standard template file, template apply (once), group rules (type, codes ignoring case across
    groups and accounts, depth limit, row version, audit), account rules (classification, cash control, contra, moves),
    deactivation order, list / export, gRPC AccountLookup, LedgerAccountCreatedV1, 403 for view-only users and duplicate
    codes under concurrency.

    AC-16..AC-21 (C3, FinancialPeriods.md §2), same company: years with twelve periods, contiguity and the exclusion
    constraint, period transitions with history / audit / row version, re-open and close order rules (close asks the
    Engine for pending journals from C7; pending journals block it in Workflow.Tests.ps1), REST and gRPC period lookups, permissions and
    FinancialPeriodStatusChangedV1.

    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$acDb = 'nexora_acct_config'
$acTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$ac = @{}
$acOrgApi = "$UserAdminUrl/api/v1/organizations"
$acUpdatedType = 'Nexora.Contracts.IntegrationEvents.Organizations.OrganizationUpdatedV1'
$acUpdatedQueue = "nexora-acctcfg.$acUpdatedType"

function Get-AcScalar([string] $Sql) { Get-SqlScalar $Sql $acDb }

function Get-AcProjection([string] $Id) {
    Get-AcScalar "select code||'|'||name||'|'||is_financial_entity||'|'||coalesce(base_currency_code,'-')||'|'||active from acctcfg.organizations where id = '$Id';"
}

function Set-AcUnitStatus([string] $Id, [string] $Action) {
    $unit = (Invoke-Api GET "$acOrgApi/$Id").Json.data
    $r = Invoke-Api POST "$acOrgApi/$Id/$Action" (@{ rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "$Action ($($r.Body))"
}

function Rename-AcUnit([string] $Id, [string] $Name) {
    $unit = (Invoke-Api GET "$acOrgApi/$Id").Json.data
    $r = Invoke-Api PUT "$acOrgApi/$Id" (@{ name = $Name; legalName = $unit.legalName; registrationNumber = $unit.registrationNumber; baseCurrencyCode = $unit.baseCurrencyCode; rowVersion = $unit.rowVersion } | ConvertTo-Json -Compress)
    Assert-Equal 200 $r.Code "rename ($($r.Body))"
}

function New-AcUser([string] $Name, [string[]] $Permissions, [string] $OrganizationId = $ac.Company) {
    $username = "rt.$acTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($OrganizationId); defaultOrganizationId = $OrganizationId } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 30 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_AC_$($acTag)_$Name".ToUpper(); name = "RT accounts $acTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $OrganizationId; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

# Sends a crafted OrganizationUpdatedV1 straight to the service queue (envelope copied from a captured message).
function Send-AcUpdated($Template, [string] $EventId, [datetime] $OccurredAt, [string] $Name) {
    $payload = $Template.Text | ConvertFrom-Json
    $payload.eventId = $EventId
    $payload.occurredAt = $OccurredAt.ToUniversalTime().ToString('o')
    $payload.name = $Name
    $messageId = [guid]::NewGuid().ToString()
    Send-ToEventQueue $Template $messageId ($payload | ConvertTo-Json -Compress -Depth 6) $acUpdatedQueue
    return $messageId
}

$ac.Company = Get-SqlScalar "select id from useradmin.organization_units where code = 'NEXORA-TRADING';" 'nexora_useradmin'
$ac.Enterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$ac.CompanyType = Get-SqlScalar "select id from useradmin.organization_unit_types where code = 'COMPANY';" 'nexora_useradmin'

Invoke-TestCase 'AC-01' 'Accounting Configuration starts: migrations applied (acctcfg schema), OpenAPI served directly and through the gateway' {
    Assert-Equal '1' (Get-AcScalar "select count(*) from public.__ef_migrations_history where migration_id like '%_ChartOfAccounts';") 'ChartOfAccounts migration recorded'
    Assert-Equal '2' (Get-AcScalar "select count(*) from pg_indexes where schemaname = 'acctcfg' and indexname in ('ux_account_groups_code_ci', 'ux_ledger_accounts_code_ci');") 'case-insensitive code indexes'
    Assert-Equal 200 (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code 'readiness'
    $tables = (Invoke-Sql "select table_name from information_schema.tables where table_schema = 'acctcfg' order by table_name;" -Scalar -Database $acDb) -join ','
    Assert-True ($tables -like '*organizations*' -and $tables -like '*processed_integration_events*') "acctcfg tables of C1 ($tables)"
    Assert-Equal '1' (Get-AcScalar "select count(*) from public.__ef_migrations_history where migration_id like '%_InitialCreate';") 'InitialCreate recorded'
    Assert-Equal 200 (Invoke-Api GET "$AcctCfgUrl/openapi/v1.json" -NoAuth).Code 'OpenAPI document'
    Assert-Equal 200 (Invoke-Api GET "$GatewayUrl/openapi/acctcfg/v1.json" -NoAuth).Code 'OpenAPI through the gateway'
}

Invoke-TestCase 'AC-02' 'Permission catalogue: the twenty-one accounts.* keys of nexora-acctcfg are registered in User Administration (Phase 2B C7: four accounts.event.* keys; C9: accounts.year.close / reopen; Phase 4 C1: accounts.tax.view; C2: accounts.tax.configure / resolve; C11a: accounts.event.apply-template)' {
    $expected = 'accounts.coa.apply-template,accounts.coa.create,accounts.coa.deactivate,accounts.coa.edit,accounts.coa.export,accounts.coa.view,accounts.event.apply-template,accounts.event.configure,accounts.event.resolve,accounts.event.simulate,accounts.event.view,accounts.period.close,accounts.period.open,accounts.period.reopen,accounts.tax.configure,accounts.tax.resolve,accounts.tax.view,accounts.year.close,accounts.year.create,accounts.year.reopen,accounts.year.view'
    $sql = "select string_agg(key, ',' order by key) from useradmin.permissions where owner_service = 'nexora-acctcfg' and active and key like 'accounts.%';"
    Wait-Until { (Get-SqlScalar $sql 'nexora_useradmin') -eq $expected } 60 'accounts.* permissions registered'
    $r = Invoke-Api GET "$UserAdminUrl/api/v1/permissions"
    Assert-Equal 200 $r.Code "permission list ($($r.Body))"
    Assert-True ($r.Body -like '*accounts.period.reopen*') 'permission list API shows the new keys'
}

Invoke-TestCase 'AC-03' 'Setting catalogue: accounts.coa.max-depth registered in Configuration (Integer, default 6, 2-10, owner nexora-acctcfg) and resolved' {
    $sql = "select data_type||'|'||default_value::text||'|'||owner_service||'|'||active||'|'||(validation->>'min')||'-'||(validation->>'max') from config.setting_definitions where key = 'accounts.coa.max-depth';"
    Wait-Until { (Get-SqlScalar $sql 'nexora_config') -eq 'Integer|6|nexora-acctcfg|true|2-10' } 60 'setting definition registered'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from config.setting_catalog_registrations where service_name = 'nexora-acctcfg';" 'nexora_config') 'catalogue registration recorded'
    $r = Invoke-Api GET "$ConfigUrl/api/v1/settings/effective"
    $setting = @($r.Json.data.settings | Where-Object key -eq 'accounts.coa.max-depth')[0]
    Assert-Equal '6|Default|accounts' "$($setting.effectiveValue)|$($setting.source)|$($setting.module)" 'effective value'
}

Invoke-TestCase 'AC-04' 'Organisation projection follows User Administration: a new company (financial entity, base currency), rename, deactivate, reactivate' {
    $code = "RT-AC-$acTag"
    $body = @{ typeId = $ac.CompanyType; parentId = $ac.Enterprise; code = $code; name = "RT accounts $acTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress
    $r = Invoke-Api POST $acOrgApi $body
    Assert-Equal 201 $r.Code "create company ($($r.Body))"
    $ac.TestCompany = $r.Json.data.id
    Wait-Until { (Get-AcProjection $ac.TestCompany) -eq "$code|RT accounts $acTag|true|USD|true" } 30 'company in the projection'
    Rename-AcUnit $ac.TestCompany "RT accounts $acTag renamed"
    Wait-Until { (Get-AcProjection $ac.TestCompany) -eq "$code|RT accounts $acTag renamed|true|USD|true" } 30 'rename applied'
    Set-AcUnitStatus $ac.TestCompany 'deactivate'
    Wait-Until { (Get-AcProjection $ac.TestCompany) -like '*|false' } 30 'deactivation applied'
    Set-AcUnitStatus $ac.TestCompany 'reactivate'
    Wait-Until { (Get-AcProjection $ac.TestCompany) -like '*|true' } 30 'reactivation applied'
    Assert-Equal '0' (Get-AcScalar "select count(*) from (select event_id from acctcfg.processed_integration_events group by event_id, consumer having count(*) > 1) d;") 'every event processed once per consumer'
}

Invoke-TestCase 'AC-05' 'GET /api/v1/accounts/chart/context through the gateway: facts of the active company; an unknown organisation is read on demand' {
    $currency = Get-SqlScalar "select base_currency_code from useradmin.organization_units where id = '$($ac.Company)';" 'nexora_useradmin'
    $r = Invoke-Api GET "$GatewayUrl/api/v1/accounts/chart/context"
    Assert-Equal 200 $r.Code "context ($($r.Body))"
    $d = $r.Json.data
    Assert-Equal "$($ac.Company)|NEXORA-TRADING|True|$currency|True|True" "$($d.organizationId)|$($d.code)|$($d.isFinancialEntity)|$($d.baseCurrencyCode)|$($d.active)|$($d.canHoldAccounts)" 'context facts'
    # The on-demand read uses the run's own company without a chart (AC-04): NEXORA-TRADING may hold a real chart whose
    # groups reference its projection row (FK RESTRICT), and real company data is never deleted by the tests.
    $reader = New-AcUser 'ctx' @('accounts.coa.view') $ac.TestCompany
    Invoke-Sql "delete from acctcfg.organizations where id = '$($ac.TestCompany)';" -Database $acDb | Out-Null
    $again = Invoke-Api GET "$GatewayUrl/api/v1/accounts/chart/context" $null @{ Authorization = "Bearer $($reader.Token)" } -NoAuth
    Assert-Equal 200 $again.Code "context after the row was removed ($($again.Body))"
    $row = Get-AcScalar "select is_financial_entity||'|'||coalesce(path,'-') from acctcfg.organizations where id = '$($ac.TestCompany)';"
    Assert-True ($row -like "true|/*/$($ac.TestCompany)/") "row filled again from User Administration with its path (got '$row')"
}

Invoke-TestCase 'AC-06' 'A user without accounts.coa.view gets 403 on the context endpoint (authz.permission.denied audited); with it, 200' {
    $clerk = New-AcUser 'clerk' @('accounts.year.view')
    $viewer = New-AcUser 'viewer' @('accounts.coa.view')
    $corr = "rt-ac-$acTag-06"
    $denied = Invoke-Api GET "$GatewayUrl/api/v1/accounts/chart/context" $null @{ Authorization = "Bearer $($clerk.Token)"; 'X-Correlation-ID' = $corr } -NoAuth
    Assert-Equal 403 $denied.Code "without permission ($($denied.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and entity_id = 'accounts.coa.view' and correlation_id = '$corr';" 'nexora_audit') -eq '1' } 30 'denial audited'
    $ok = Invoke-Api GET "$GatewayUrl/api/v1/accounts/chart/context" $null @{ Authorization = "Bearer $($viewer.Token)" } -NoAuth
    Assert-Equal 200 $ok.Code "with accounts.coa.view ($($ok.Body))"
}

Invoke-TestCase 'AC-07' 'Organisation events are idempotent and order-safe: a duplicate EventId and an outdated event do not change the projection' {
    $capture = "rt-capture-ac-$acTag"
    New-CaptureQueue $capture $acUpdatedType
    try {
        Rename-AcUnit $ac.TestCompany "RT accounts $acTag v3"
        Wait-Until { (Get-AcProjection $ac.TestCompany) -like "*|RT accounts $acTag v3|*" } 30 'v3 applied'
        $template = $null
        Wait-Until { $script:AcCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($ac.TestCompany)*" }); $script:AcCaptured.Count -ge 1 } 20 'captured OrganizationUpdatedV1'
        $template = $script:AcCaptured[0]
        $original = $template.Text | ConvertFrom-Json
        Invoke-Sql "update acctcfg.organizations set name = 'rt-tampered' where id = '$($ac.TestCompany)';" -Database $acDb | Out-Null

        # Same EventId under a new message id: the processed-event check skips it.
        $dup = Send-AcUpdated $template $original.eventId ([datetime]::Parse($original.occurredAt)) "RT accounts $acTag duplicate"
        Wait-Until { (Get-AcScalar "select count(*) from wolverine.wolverine_incoming_envelopes where id = '$dup';") -eq '1' } 30 'duplicate received'
        Wait-Until { (Get-AcScalar "select count(*) from wolverine.wolverine_incoming_envelopes where id = '$dup' and status = 'Handled';") -eq '1' } 30 'duplicate handled'
        Assert-Equal 'rt-tampered' (Get-AcScalar "select name from acctcfg.organizations where id = '$($ac.TestCompany)';") 'duplicate EventId not applied'

        # A new event that occurred before the last applied change: recorded as processed, but not applied.
        $staleId = [guid]::NewGuid().ToString()
        Send-AcUpdated $template $staleId ((Get-Date).AddDays(-1)) "RT accounts $acTag stale" | Out-Null
        Wait-Until { (Get-AcScalar "select count(*) from acctcfg.processed_integration_events where event_id = '$staleId';") -eq '1' } 30 'outdated event processed'
        Assert-Equal 'rt-tampered' (Get-AcScalar "select name from acctcfg.organizations where id = '$($ac.TestCompany)';") 'outdated event not applied'
    }
    finally {
        Remove-CaptureQueue $capture
        Invoke-Sql "update acctcfg.organizations set name = 'RT accounts $acTag v3' where id = '$($ac.TestCompany)';" -Database $acDb | Out-Null
    }
}

# ---- C2: Chart of Accounts (ChartOfAccounts.md §2) ---------------------------------------------------------------
# Runs in the company created by AC-04 (empty chart on every run); the accountant user works in it.
$chartApi = "$GatewayUrl/api/v1/accounts/chart"
$acCoaPermissions = @('accounts.coa.view', 'accounts.coa.create', 'accounts.coa.edit', 'accounts.coa.deactivate', 'accounts.coa.export', 'accounts.coa.apply-template')

function Invoke-AcAs($User, [string] $Method, [string] $Url, $Body = $null, [hashtable] $Extra = @{}) {
    $headers = @{ Authorization = "Bearer $($User.Token)" }
    foreach ($k in $Extra.Keys) { $headers[$k] = $Extra[$k] }
    $json = if ($null -eq $Body) { $null } elseif ($Body -is [string]) { $Body } else { $Body | ConvertTo-Json -Compress -Depth 6 }
    Invoke-Api $Method $Url $json $headers -NoAuth
}

function Assert-AcError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-AcNodeId([string] $Table, [string] $Code) {
    Get-AcScalar "select id from acctcfg.$Table where organization_id = '$($ac.TestCompany)' and lower(code) = lower('$Code');"
}

function New-AcAccountBody([string] $GroupId, [string] $Code, [string] $Classification, [hashtable] $Extra = @{}) {
    $body = [ordered]@{ groupId = $GroupId; code = $Code; name = "RT account $Code"; description = $null; isContra = $false; statementClassificationCode = $Classification; cashFlowCategory = $null; isPostingAllowed = $true; controlKind = $null; sortOrder = 0 }
    foreach ($k in $Extra.Keys) { $body[$k] = $Extra[$k] }
    return $body
}

Invoke-TestCase 'AC-08' 'Reference data: five account types with normal balance, eleven classifications, the standard template loaded from its JSON file (16 groups, 24 accounts)' {
    $types = (Invoke-Api GET "$chartApi/types").Json.data
    Assert-Equal 'ASSET:Debit,LIABILITY:Credit,EQUITY:Credit,INCOME:Credit,EXPENSE:Debit' (($types | ForEach-Object { "$($_.code):$($_.normalBalance)" }) -join ',') 'types in order with normal balance'
    Assert-Equal 11 @((Invoke-Api GET "$chartApi/classifications").Json.data).Count 'classifications'
    Wait-Until { @((Invoke-Api GET "$chartApi/templates").Json.data | Where-Object code -eq 'STANDARD-IFRS').Count -eq 1 } 60 'standard template loaded'
    $template = @((Invoke-Api GET "$chartApi/templates").Json.data | Where-Object code -eq 'STANDARD-IFRS')[0]
    Assert-Equal '1|16|24' "$($template.version)|$($template.groupCount)|$($template.accountCount)" 'template version and size'
}

Invoke-TestCase 'AC-09' 'Standard template: an empty company applies it once (all nodes, one audit record); a second apply -> 409 coa.not_empty' {
    $ac.Acct = New-AcUser 'acct' $acCoaPermissions $ac.TestCompany
    $tree = (Invoke-AcAs $ac.Acct GET "$chartApi/tree").Json.data
    Assert-Equal 'True|0|5' "$($tree.isEmpty)|$($tree.accountCount)|$(@($tree.nodes).Count)" 'empty chart: five type nodes, no accounts'
    $r = Invoke-AcAs $ac.Acct POST "$chartApi/apply-template" @{ templateCode = 'standard-ifrs' }
    Assert-Equal 200 $r.Code "apply ($($r.Body))"
    Assert-Equal '16|24' "$($r.Json.data.groupCount)|$($r.Json.data.accountCount)" 'nodes created'
    Assert-Equal '16|24' "$(Get-AcScalar "select count(*) from acctcfg.account_groups where organization_id = '$($ac.TestCompany)';")|$(Get-AcScalar "select count(*) from acctcfg.ledger_accounts where organization_id = '$($ac.TestCompany)';")" 'rows stored'
    Assert-Equal 'Credit|true|USD' (Get-AcScalar "select normal_balance||'|'||is_contra||'|'||currency_code from acctcfg.ledger_accounts where organization_id = '$($ac.TestCompany)' and code = '1519';") 'contra asset has a credit balance, base currency'
    $tree = (Invoke-AcAs $ac.Acct GET "$chartApi/tree").Json.data
    $asset = @($tree.nodes | Where-Object code -eq 'ASSET')[0]
    Assert-Equal 'False|1100,1500' "$($tree.isEmpty)|$((@($asset.children) | ForEach-Object code) -join ',')" 'tree: root groups below ASSET'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.coa.template-applied' and entity_id = '$($ac.TestCompany)';" 'nexora_audit') -eq '1' } 30 'one template audit record'
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/apply-template" @{ templateCode = 'STANDARD-IFRS' }) 409 'coa.not_empty' 'second apply'
}

Invoke-TestCase 'AC-10' 'Account groups: root needs a type, codes unique ignoring case across groups and accounts, children inherit the type, depth limit (6), stale row version 409, edit audited' {
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/groups" @{ code = "rt-g1"; name = 'RT root'; sortOrder = 0 }) 400 'coa.account_type_invalid' 'root without type'
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/groups" @{ accountTypeCode = 'ASSET'; code = 'a b'; name = 'RT bad'; sortOrder = 0 }) 400 'coa.code_invalid' 'invalid code'
    $root = Invoke-AcAs $ac.Acct POST "$chartApi/groups" @{ accountTypeCode = 'ASSET'; code = 'rt-g1'; name = 'RT root'; sortOrder = 9 }
    Assert-Equal 201 $root.Code "create root ($($root.Body))"
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/groups" @{ accountTypeCode = 'ASSET'; code = 'RT-G1'; name = 'RT dup'; sortOrder = 0 }) 409 'coa.code_exists' 'same code, other case'
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/groups" @{ accountTypeCode = 'ASSET'; code = '1111'; name = 'RT dup'; sortOrder = 0 }) 409 'coa.code_exists' 'code of an account'
    $parent = $root.Json.data
    foreach ($level in 2..6) {
        $child = Invoke-AcAs $ac.Acct POST "$chartApi/groups" @{ parentId = $parent.id; code = "rt-g$level"; name = "RT level $level"; sortOrder = 0 }
        Assert-Equal 201 $child.Code "level $level ($($child.Body))"
        Assert-Equal "ASSET|$level" "$($child.Json.data.accountTypeCode)|$($child.Json.data.depth)" "level $level inherits the type"
        $parent = $child.Json.data
    }
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/groups" @{ parentId = $parent.id; code = 'rt-g7'; name = 'RT level 7'; sortOrder = 0 }) 400 'coa.max_depth_exceeded' 'seventh level'
    $g1 = $root.Json.data
    Assert-AcError (Invoke-AcAs $ac.Acct PUT "$chartApi/groups/$($g1.id)" @{ code = 'rt-g1x'; name = 'RT root'; sortOrder = 9; rowVersion = $g1.rowVersion + 1 }) 409 'concurrency_conflict' 'stale row version'
    $corr = "rt-ac-$acTag-10"
    $u = Invoke-AcAs $ac.Acct PUT "$chartApi/groups/$($g1.id)" @{ code = 'rt-g1x'; name = 'RT root renamed'; sortOrder = 9; rowVersion = $g1.rowVersion } @{ 'X-Correlation-ID' = $corr }
    Assert-Equal 200 $u.Code "update ($($u.Body))"
    Wait-Until { (Get-SqlScalar "select (previous_values->>'code')||'|'||(new_values->>'code')||'|'||(new_values->>'name') from audit.audit_records where action = 'accounts.coa.group-updated' and correlation_id = '$corr';" 'nexora_audit') -eq 'rt-g1|rt-g1x|RT root renamed' } 30 'group edit audited with previous and new values'
}

Invoke-TestCase 'AC-11' 'Ledger accounts: classification must match the type, cash/bank control needs category Cash, contra flips the normal balance, defaults applied, moves only within the type, stale row version 409' {
    $cashGroup = Get-AcNodeId 'account_groups' '1110'
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/accounts" (New-AcAccountBody $cashGroup 'rt-a0' 'OPERATING_EXPENSE')) 400 'coa.classification_type_mismatch' 'expense classification under an asset group'
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/accounts" (New-AcAccountBody $cashGroup 'rt-a0' 'CURRENT_ASSET' @{ controlKind = 'Cash'; cashFlowCategory = 'Operating' })) 400 'coa.cash_control_category' 'cash control with operating category'
    $r = Invoke-AcAs $ac.Acct POST "$chartApi/accounts" (New-AcAccountBody $cashGroup 'rt-a1' 'CURRENT_ASSET' @{ isContra = $true })
    Assert-Equal 201 $r.Code "create ($($r.Body))"
    $a = $r.Json.data
    Assert-Equal 'ASSET|Credit|Operating|USD|1110' "$($a.accountTypeCode)|$($a.normalBalance)|$($a.cashFlowCategory)|$($a.currencyCode)|$($a.groupCode)" 'type from group, contra credit, default category, base currency'
    $ac.AccountA1 = $a.id
    $liability = Get-AcNodeId 'account_groups' '2100'
    $move = New-AcAccountBody $liability 'rt-a1' 'CURRENT_ASSET' @{ isContra = $true }
    Assert-AcError (Invoke-AcAs $ac.Acct PUT "$chartApi/accounts/$($a.id)" @{ account = $move; rowVersion = $a.rowVersion }) 400 'coa.group_type_mismatch' 'move to a liability group'
    $receivables = Get-AcNodeId 'account_groups' '1120'
    $body = New-AcAccountBody $receivables 'rt-a1' 'CURRENT_ASSET' @{ isContra = $false; name = 'RT account moved' }
    Assert-AcError (Invoke-AcAs $ac.Acct PUT "$chartApi/accounts/$($a.id)" @{ account = $body; rowVersion = $a.rowVersion + 1 }) 409 'concurrency_conflict' 'stale row version'
    $u = Invoke-AcAs $ac.Acct PUT "$chartApi/accounts/$($a.id)" @{ account = $body; rowVersion = $a.rowVersion }
    Assert-Equal 200 $u.Code "move within the type ($($u.Body))"
    Assert-Equal '1120|Debit|RT account moved' "$($u.Json.data.groupCode)|$($u.Json.data.normalBalance)|$($u.Json.data.name)" 'moved, no longer contra'
}

Invoke-TestCase 'AC-12' 'Deactivation: a group with active accounts -> 409; accounts first, then the group; an account of an inactive group cannot be reactivated; all audited' {
    $groupId = Get-AcNodeId 'account_groups' '1120'
    $group = (Invoke-AcAs $ac.Acct GET "$chartApi/groups/$groupId").Json.data
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/groups/$groupId/deactivate" @{ rowVersion = $group.rowVersion }) 409 'coa.group_has_active_children' 'group with active accounts'
    foreach ($id in @($ac.AccountA1, (Get-AcNodeId 'ledger_accounts' '1121'))) {
        $acc = (Invoke-AcAs $ac.Acct GET "$chartApi/accounts/$id").Json.data
        Assert-Equal 'False' "$((Invoke-AcAs $ac.Acct POST "$chartApi/accounts/$id/deactivate" @{ rowVersion = $acc.rowVersion }).Json.data.active)" "deactivate account $($acc.code)"
    }
    $group = (Invoke-AcAs $ac.Acct GET "$chartApi/groups/$groupId").Json.data
    Assert-Equal 200 (Invoke-AcAs $ac.Acct POST "$chartApi/groups/$groupId/deactivate" @{ rowVersion = $group.rowVersion }).Code 'deactivate the empty group'
    $acc = (Invoke-AcAs $ac.Acct GET "$chartApi/accounts/$($ac.AccountA1)").Json.data
    Assert-AcError (Invoke-AcAs $ac.Acct POST "$chartApi/accounts/$($ac.AccountA1)/reactivate" @{ rowVersion = $acc.rowVersion }) 409 'coa.parent_inactive' 'account of an inactive group'
    $group = (Invoke-AcAs $ac.Acct GET "$chartApi/groups/$groupId").Json.data
    Assert-Equal 200 (Invoke-AcAs $ac.Acct POST "$chartApi/groups/$groupId/reactivate" @{ rowVersion = $group.rowVersion }).Code 'reactivate group'
    Assert-Equal 200 (Invoke-AcAs $ac.Acct POST "$chartApi/accounts/$($ac.AccountA1)/reactivate" @{ rowVersion = $acc.rowVersion }).Code 'reactivate account'
    $expected = 'accounts.coa.account-created,accounts.coa.account-updated,accounts.coa.account-deactivated,accounts.coa.account-reactivated'
    Wait-Until { ((Invoke-Sql "select action from audit.audit_records where entity_id = '$($ac.AccountA1)' order by sequence_number;" -Scalar -Database 'nexora_audit') -join ',') -eq $expected } 30 'account audit trail'
}

Invoke-TestCase 'AC-13' 'Account list: search, type filter, group subtree, sort, sort validation; export with the same filters, audited' {
    $list = "$chartApi/accounts"
    $r = Invoke-AcAs $ac.Acct GET "$list`?search=rt-a"
    Assert-Equal 'rt-a1' ((@($r.Json.data.items) | ForEach-Object code) -join ',') 'search'
    Assert-Equal 2 ([int](Invoke-AcAs $ac.Acct GET "$list`?accountTypeCode=EQUITY").Json.data.totalCount) 'type filter'
    $current = Get-AcNodeId 'account_groups' '1100'
    Assert-Equal 6 ([int](Invoke-AcAs $ac.Acct GET "$list`?groupId=$current&pageSize=50").Json.data.totalCount) 'group subtree (five template accounts + rt-a1)'
    Assert-Equal '8100' (@((Invoke-AcAs $ac.Acct GET "$list`?accountTypeCode=EXPENSE&sortBy=code&sortDirection=desc").Json.data.items)[0].code) 'sorted descending'
    Assert-AcError (Invoke-AcAs $ac.Acct GET "$list`?sortBy=password") 400 'sort_invalid' 'unknown sort field'
    $corr = "rt-ac-$acTag-13"
    $e = Invoke-AcAs $ac.Acct GET "$list/export?accountTypeCode=INCOME" $null @{ 'X-Correlation-ID' = $corr }
    Assert-Equal '3|False' "$(@($e.Json.data.rows).Count)|$($e.Json.data.truncated)" "export rows ($($e.Body))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.coa.exported' and correlation_id = '$corr';" 'nexora_audit') -eq '1' } 30 'export audited'
}

Invoke-TestCase 'AC-14' 'gRPC AccountLookup: batched account facts (unknown id found=false), whole chart, only the token organisation, authentication required' {
    $tokenFile = Join-Path $TestRunDir 'ac-token.txt'
    Set-Content -Path $tokenFile -Value $ac.Acct.Token -NoNewline
    try {
        $cash = Get-AcNodeId 'ledger_accounts' '1111'
        $contra = Get-AcNodeId 'ledger_accounts' '1519'
        $unknown = [guid]::NewGuid().ToString()
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- accounts $tokenFile $ac.TestCompany $ac.Company "$cash,$contra,$unknown" 2>&1 | Out-String
        $lines = @{}
        foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
        Assert-Equal "OK:$cash|True|1111|True|True|ASSET|Debit|Cash;$contra|True|1519|True|True|ASSET|Credit|;$unknown|False||False|False|||" $lines['accounts'] 'account facts in request order'
        $groups = Get-AcScalar "select count(*) from acctcfg.account_groups where organization_id = '$($ac.TestCompany)';"
        $accounts = Get-AcScalar "select count(*) from acctcfg.ledger_accounts where organization_id = '$($ac.TestCompany)';"
        Assert-Equal "OK:${groups}:$accounts" $lines['chart'] 'chart counts'
        Assert-Equal 'PermissionDenied' $lines['other-org'] 'another organisation'
        Assert-Equal 'Unauthenticated' $lines['anonymous'] 'no token'
    }
    finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
}

Invoke-TestCase 'AC-15' 'LedgerAccountCreatedV1 published; view-only users cannot change the chart (403); simultaneous creates of one code -> one 201, the rest 409 coa.code_exists' {
    $exchange = 'Nexora.Contracts.IntegrationEvents.Accounting.LedgerAccountCreatedV1'
    $capture = "rt-capture-ac-created-$acTag"
    New-CaptureQueue $capture $exchange
    try {
        $groupId = Get-AcNodeId 'account_groups' '6000'
        Assert-Equal 201 (Invoke-AcAs $ac.Acct POST "$chartApi/accounts" (New-AcAccountBody $groupId 'rt-a2' 'OPERATING_EXPENSE')).Code 'create rt-a2'
        Wait-Until { $script:AcCreated = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like '*"rt-a2"*' }); $script:AcCreated.Count -ge 1 } 20 'LedgerAccountCreatedV1 captured'
        $event = $script:AcCreated[0].Text | ConvertFrom-Json
        Assert-Equal "EXPENSE|Debit|OPERATING_EXPENSE|$($ac.TestCompany)" "$($event.accountTypeCode)|$($event.normalBalance)|$($event.statementClassificationCode)|$($event.organizationId)" 'event payload'
    }
    finally { Remove-CaptureQueue $capture }

    $viewer = New-AcUser 'coaviewer' @('accounts.coa.view') $ac.TestCompany
    Assert-Equal 403 (Invoke-AcAs $viewer POST "$chartApi/groups" @{ accountTypeCode = 'ASSET'; code = 'rt-viewer'; name = 'RT viewer'; sortOrder = 0 }).Code 'create without accounts.coa.create'
    Assert-Equal 200 (Invoke-AcAs $viewer GET "$chartApi/tree").Code 'viewer reads the tree'

    Add-Type -AssemblyName System.Net.Http
    $client = New-Object System.Net.Http.HttpClient
    $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $ac.Acct.Token)
    $variants = @("RT-RACE-$acTag", "rt-race-$acTag", "Rt-Race-$acTag", "rT-rAcE-$acTag", "RT-race-$acTag", "rt-RACE-$acTag")
    $tasks = foreach ($code in $variants) {
        $json = @{ accountTypeCode = 'EXPENSE'; code = $code; name = "RT race $code"; sortOrder = 0 } | ConvertTo-Json -Compress
        $client.PostAsync("$chartApi/groups", (New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')))
    }
    [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($tasks))
    $results = @($tasks | ForEach-Object { [pscustomobject]@{ Code = [int]$_.Result.StatusCode; Body = $_.Result.Content.ReadAsStringAsync().Result } })
    $client.Dispose()
    $summary = ($results | Group-Object Code | Sort-Object Name | ForEach-Object { "$($_.Name)x$($_.Count)" }) -join ','
    Assert-Equal 0 @($results | Where-Object Code -ge 500).Count "no server error ($summary)"
    Assert-Equal 1 @($results | Where-Object Code -eq 201).Count "exactly one create succeeds ($summary)"
    foreach ($r in @($results | Where-Object Code -eq 409)) { Assert-True ($r.Body -like '*coa.code_exists*') "409 carries coa.code_exists ($($r.Body))" }
    Assert-Equal '1' (Get-AcScalar "select count(*) from acctcfg.account_groups where organization_id = '$($ac.TestCompany)' and lower(code) = lower('RT-RACE-$acTag');") 'one group stored'
}

# ---- C3: Financial years and periods (FinancialPeriods.md §2) -----------------------------------------------------
# Runs in the company created by AC-04 (no years on every run). The Closed step asks the Engine for pending journals
# (C7; none in this company); the order rules are checked before that and are tested here.
$yearsApi = "$GatewayUrl/api/v1/accounts/years"
$periodsApi = "$GatewayUrl/api/v1/accounts/periods"
$acCalendarPermissions = @('accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.period.close', 'accounts.period.reopen')

function Get-AcPeriod([string] $Name) {
    $id = Get-AcScalar "select id from acctcfg.financial_periods where organization_id = '$($ac.TestCompany)' and name = '$Name';"
    @((Invoke-AcAs $ac.Cal GET "$yearsApi/$(Get-AcScalar "select year_id from acctcfg.financial_periods where id = '$id';")/periods").Json.data | Where-Object id -eq $id)[0]
}

function Invoke-AcPeriodAction([string] $Name, [string] $Action, [string] $Reason = $null, [int] $VersionOffset = 0) {
    $period = Get-AcPeriod $Name
    $body = @{ rowVersion = [int64]$period.rowVersion + $VersionOffset }
    if ($Reason) { $body.reason = $Reason }
    Invoke-AcAs $ac.Cal POST "$periodsApi/$($period.id)/$Action" $body
}

function Set-AcPeriodStatusBySql([string] $Name, [string] $Status) {
    Invoke-Sql "update acctcfg.financial_periods set status = '$Status' where organization_id = '$($ac.TestCompany)' and name = '$Name';" -Database $acDb | Out-Null
}

Invoke-TestCase 'AC-16' 'Financial year: twelve monthly periods, January Open and the rest Future; start must be the first of a month; created and audited' {
    $ac.Cal = New-AcUser 'calendar' $acCalendarPermissions $ac.TestCompany
    Assert-AcError (Invoke-AcAs $ac.Cal POST $yearsApi @{ code = 'FY2026'; startDate = '2026-01-15' }) 400 'year.start_not_first_day' 'start on the 15th'
    $r = Invoke-AcAs $ac.Cal POST $yearsApi @{ code = 'FY2026'; startDate = '2026-01-01' }
    Assert-Equal 201 $r.Code "create FY2026 ($($r.Body))"
    Assert-Equal 'FY2026|2026-01-01|2026-12-31|11|1' "$($r.Json.data.code)|$($r.Json.data.startDate)|$($r.Json.data.endDate)|$($r.Json.data.futurePeriods)|$($r.Json.data.openPeriods)" 'year with period counts'
    $ac.Fy2026 = $r.Json.data.id
    $periods = @((Invoke-AcAs $ac.Cal GET "$yearsApi/$($ac.Fy2026)/periods").Json.data)
    Assert-Equal 12 $periods.Count 'twelve periods'
    Assert-Equal 'Jan 2026:Open:2026-01-31,Feb 2026:Future:2026-02-28,Dec 2026:Future:2026-12-31' (($periods[0], $periods[1], $periods[11] | ForEach-Object { "$($_.name):$($_.status):$($_.endDate)" }) -join ',') 'names, statuses, month ends'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.year.created' and entity_id = '$($ac.Fy2026)';" 'nexora_audit') -eq '1' } 30 'year creation audited'
}

Invoke-TestCase 'AC-17' 'Years are contiguous and never overlap: codes unique ignoring case, the next year starts the day after, the database refuses an overlap' {
    Assert-AcError (Invoke-AcAs $ac.Cal POST $yearsApi @{ code = 'fy2026'; startDate = '2027-01-01' }) 409 'year.code_exists' 'same code, other case'
    Assert-AcError (Invoke-AcAs $ac.Cal POST $yearsApi @{ code = 'FY2027'; startDate = '2027-02-01' }) 400 'year.not_contiguous' 'gap after FY2026'
    Assert-AcError (Invoke-AcAs $ac.Cal POST $yearsApi @{ code = 'FY2025'; startDate = '2025-01-01' }) 400 'year.not_contiguous' 'year before the first'
    $next = Invoke-AcAs $ac.Cal POST $yearsApi @{ code = 'FY2027'; startDate = '2027-01-01' }
    Assert-Equal 201 $next.Code "contiguous FY2027 ($($next.Body))"
    $overlap = Invoke-Sql "insert into acctcfg.financial_years (id, organization_id, code, start_date, end_date, status, created_at) values ('$([guid]::NewGuid())', '$($ac.TestCompany)', 'RT-OVERLAP', '2026-06-01', '2027-05-31', 'Open', now());" -Database $acDb -AllowFailure
    Assert-True ($overlap.Code -ne 0 -and $overlap.Output -like '*ex_financial_years_no_overlap*') "overlap refused by the exclusion constraint ($($overlap.Output))"
    $years = @((Invoke-AcAs $ac.Cal GET $yearsApi).Json.data)
    Assert-Equal 'FY2027,FY2026' (($years | ForEach-Object code) -join ',') 'years latest first'
}

Invoke-TestCase 'AC-18' 'Period transitions: open / soft-close / undo, invalid transitions 409, stale row version 409, close asks the Engine for pending journals (none here: Closed); history and audit' {
    Assert-AcError (Invoke-AcPeriodAction 'Feb 2026' 'soft-close') 409 'period.invalid_transition' 'soft-close a Future period'
    Assert-AcError (Invoke-AcPeriodAction 'Feb 2026' 'open' -VersionOffset 1) 409 'concurrency_conflict' 'stale row version'
    Assert-Equal 'Open' (Invoke-AcPeriodAction 'Feb 2026' 'open').Json.data.status 'open February'
    Assert-Equal 'SoftClosed' (Invoke-AcPeriodAction 'Feb 2026' 'soft-close').Json.data.status 'soft-close February'
    Assert-Equal 'Open' (Invoke-AcPeriodAction 'Feb 2026' 'open').Json.data.status 'undo the soft close'
    Assert-Equal 'SoftClosed' (Invoke-AcPeriodAction 'Jan 2026' 'soft-close').Json.data.status 'soft-close January'
    Assert-AcError (Invoke-AcPeriodAction 'Jan 2026' 'reopen' 'not closed yet') 409 'period.invalid_transition' 're-open a soft-closed period'
    Assert-Equal 'Closed' (Invoke-AcPeriodAction 'Jan 2026' 'close').Json.data.status 'close January (Engine: no pending journals in this company)'
    $feb = Get-AcPeriod 'Feb 2026'
    $history = @((Invoke-AcAs $ac.Cal GET "$periodsApi/$($feb.id)/history").Json.data)
    Assert-Equal 'SoftClosed>Open,Open>SoftClosed,Future>Open' (($history | ForEach-Object { "$($_.fromStatus)>$($_.toStatus)" }) -join ',') 'history newest first'
    $expected = 'accounts.period.opened,accounts.period.soft-closed,accounts.period.opened'
    Wait-Until { ((Invoke-Sql "select action from audit.audit_records where entity_id = '$($feb.id)' order by sequence_number;" -Scalar -Database 'nexora_audit') -join ',') -eq $expected } 30 'audit trail of February'
}

Invoke-TestCase 'AC-19' 'Order rules: re-open needs a reason and no later closed period; close needs every earlier period closed (checked before the Engine)' {
    Set-AcPeriodStatusBySql 'Jan 2026' 'Closed'
    Set-AcPeriodStatusBySql 'Feb 2026' 'Closed'
    Assert-AcError (Invoke-AcPeriodAction 'Feb 2026' 'reopen') 400 'period.reason_required' 're-open without a reason'
    Assert-AcError (Invoke-AcPeriodAction 'Jan 2026' 'reopen' 'correction of an invoice') 409 'period.later_closed' 're-open January while February is closed'
    $corr = "rt-ac-$acTag-19"
    $feb = Get-AcPeriod 'Feb 2026'
    $r = Invoke-AcAs $ac.Cal POST "$periodsApi/$($feb.id)/reopen" @{ rowVersion = $feb.rowVersion; reason = 'late supplier invoice' } @{ 'X-Correlation-ID' = $corr }
    Assert-Equal 'Open' $r.Json.data.status "re-open February ($($r.Body))"
    Wait-Until { (Get-SqlScalar "select new_values->>'reason' from audit.audit_records where action = 'accounts.period.reopened' and correlation_id = '$corr';" 'nexora_audit') -eq 'late supplier invoice' } 30 're-open audited with the reason'
    Assert-Equal 'Open' (Invoke-AcPeriodAction 'Jan 2026' 'reopen' 'correction of an invoice').Json.data.status 're-open January afterwards'
    Assert-Equal 'Open' (Invoke-AcPeriodAction 'Mar 2026' 'open').Json.data.status 'open March'
    Assert-Equal 'SoftClosed' (Invoke-AcPeriodAction 'Mar 2026' 'soft-close').Json.data.status 'soft-close March'
    Assert-AcError (Invoke-AcPeriodAction 'Mar 2026' 'close') 409 'period.earlier_not_closed' 'close March while January is open'
}

Invoke-TestCase 'AC-20' 'Period lookups: Open periods, period of a date (404 when no year covers it), gRPC PeriodService (for date, by id, range, token organisation only)' {
    $open = @((Invoke-AcAs $ac.Cal GET "$periodsApi/current").Json.data | ForEach-Object name) -join ','
    Assert-Equal 'Jan 2026,Feb 2026,Jan 2027' $open 'Open periods in date order'
    Assert-Equal 'Mar 2026|SoftClosed|FY2026' (& { $p = (Invoke-AcAs $ac.Cal GET "$periodsApi/for-date?date=2026-03-15").Json.data; "$($p.name)|$($p.status)|$($p.yearCode)" }) 'period of a date'
    Assert-Equal 404 (Invoke-AcAs $ac.Cal GET "$periodsApi/for-date?date=2030-01-01").Code 'date without a year'
    $tokenFile = Join-Path $TestRunDir 'ac-period-token.txt'
    Set-Content -Path $tokenFile -Value $ac.Cal.Token -NoNewline
    try {
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- periods $tokenFile $ac.TestCompany $ac.Company 2026-03-15 2030-01-01 2026-11-20 2027-01-10 2>&1 | Out-String
        $lines = @{}
        foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
        Assert-Equal 'OK:True|FY2026|3|Mar 2026|2026-03-01|2026-03-31|SoftClosed' $lines['for-date'] 'GetPeriodForDate'
        Assert-Equal 'OK:False' $lines['uncovered'] 'date without a year'
        Assert-Equal 'OK:Mar 2026|SoftClosed' $lines['by-id'] 'GetPeriod'
        Assert-Equal 'NotFound' $lines['unknown-id'] 'unknown period'
        Assert-Equal 'OK:Nov 2026,Dec 2026,Jan 2027' $lines['list'] 'ListPeriods overlapping the range'
        Assert-Equal 'PermissionDenied' $lines['other-org'] 'another organisation'
        Assert-Equal 'Unauthenticated' $lines['anonymous'] 'no token'
    }
    finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
}

Invoke-TestCase 'AC-21' 'Calendar permissions: view-only users read years and periods but cannot create years or change periods (403); FinancialPeriodStatusChangedV1 published' {
    $viewer = New-AcUser 'calviewer' @('accounts.year.view') $ac.TestCompany
    Assert-Equal 200 (Invoke-AcAs $viewer GET $yearsApi).Code 'viewer lists years'
    Assert-Equal 403 (Invoke-AcAs $viewer POST $yearsApi @{ code = 'FY2028'; startDate = '2028-01-01' }).Code 'viewer creates a year'
    $apr = Get-AcPeriod 'Apr 2026'
    Assert-Equal 403 (Invoke-AcAs $viewer POST "$periodsApi/$($apr.id)/open" @{ rowVersion = $apr.rowVersion }).Code 'viewer opens a period'
    $exchange = 'Nexora.Contracts.IntegrationEvents.Accounting.FinancialPeriodStatusChangedV1'
    $capture = "rt-capture-ac-period-$acTag"
    New-CaptureQueue $capture $exchange
    try {
        Assert-Equal 'Open' (Invoke-AcPeriodAction 'Apr 2026' 'open').Json.data.status 'open April'
        Wait-Until { $script:AcPeriodEvents = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($apr.id)*" }); $script:AcPeriodEvents.Count -ge 1 } 20 'FinancialPeriodStatusChangedV1 captured'
        $event = $script:AcPeriodEvents[0].Text | ConvertFrom-Json
        Assert-Equal "4|Future|Open|$($ac.TestCompany)" "$($event.number)|$($event.fromStatus)|$($event.toStatus)|$($event.organizationId)" 'event payload'
    }
    finally { Remove-CaptureQueue $capture }
}

# ---- C4: Accounts menu (Phase2A_Sprint6_Plan.md C4) ---------------------------------------------------------------
Invoke-TestCase 'AC-22' 'Accounts menu: seeded group with Chart of accounts and Years and periods; shown per permission (System Administrator both, view-only users their screen)' {
    Assert-Equal 'accounts||AccountBookOutlined;accounts.approval-rules|/accounts/approval-rules|BranchesOutlined;accounts.approvals|/accounts/approvals|CheckSquareOutlined;accounts.bank-accounts|/accounts/bank-accounts|BankOutlined;accounts.bank-reconciliation|/accounts/bank-reconciliation|ReconciliationOutlined;accounts.chart|/accounts/chart|BookOutlined;accounts.event-mappings|/accounts/event-mappings|ApiOutlined;accounts.journals|/accounts/journals|FileTextOutlined;accounts.ledger|/reports/general-ledger|ReadOutlined;accounts.opening-balances|/accounts/opening-balances|FlagOutlined;accounts.periods|/accounts/periods|CalendarOutlined;accounts.posting-exceptions|/accounts/posting-exceptions|ExceptionOutlined;accounts.tax-codes|/accounts/tax-codes|PercentageOutlined;accounts.tax-registrations|/accounts/tax-registrations|SafetyCertificateOutlined;accounts.trial-balance|/reports/trial-balance|TableOutlined;accounts.vouchers|/accounts/vouchers|WalletOutlined' ((Invoke-Sql "select code||'|'||coalesce(route,'')||'|'||icon from useradmin.menu_items where code like 'accounts%' and active order by code;" -Scalar -Database 'nexora_useradmin') -join ';') 'seeded menu items (active; Phase 4 C1 moved accounts.parties to Masters; C2 added the two tax screens)'
    $menu = @((Invoke-Api GET "$GatewayUrl/api/v1/me/permissions").Json.data.menu | Where-Object code -eq 'accounts')
    Assert-Equal 'accounts.chart,accounts.periods,accounts.journals,accounts.vouchers,accounts.bank-accounts,accounts.bank-reconciliation,accounts.opening-balances,accounts.approvals,accounts.approval-rules,accounts.event-mappings,accounts.posting-exceptions,accounts.tax-codes,accounts.tax-registrations' (($menu.children | ForEach-Object code) -join ',') 'System Administrator sees the thirteen screens (Phase 4 C2 tax codes and tax registrations, C6 Journals, C9 approvals, Phase 2B vouchers, bank accounts, bank reconciliation, opening balances, event mappings, posting exceptions; the C10 ledger and trial balance items moved to Reports with Phase 3 C6 E-C6-2, codes kept; parties moved to Masters with Phase 4 C1)'
    $viewer = New-AcUser 'menuviewer' @('accounts.year.view') $ac.TestCompany
    $mine = Invoke-AcAs $viewer GET "$GatewayUrl/api/v1/me/permissions"
    Assert-Equal 'accounts.periods' ((@($mine.Json.data.menu | Where-Object code -eq 'accounts').children | ForEach-Object code) -join ',') 'year viewer sees only Years and periods'
}