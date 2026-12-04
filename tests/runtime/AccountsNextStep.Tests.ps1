<#
.SYNOPSIS
    next_step.md (2026-11-24) runtime tests: user names in the accounting screens and the login account of a new user
    (Phase2A_NextStep_Plan.md, checkpoint C2). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    AN-11..AN-15: journal detail, list, status history and GL rows carry display names (creator, submitter, poster,
    "Approval workflow" for the automatic approval) next to the stored ids; period list and period history carry the
    name of the user who changed the status; names never look like user ids; a newly created user reaches
    "provisioned" and a temporary password can be set without any other step; with -IncludeOutageTests, User
    Administration stopped: the journal still loads and shows "Name unavailable", and names return after recovery.

    AN-21..AN-24 (checkpoint C3): the Ind AS template (Schedule III Division II, GST / TDS) next to the IFRS template;
    the global setting accounts.coa.default-standard; each company's recorded standard (apply template -> Template,
    start from scratch -> Manual, first root group without a profile -> the default, an older chart -> Declared once);
    changing the global default changes only the pre-selection (the previous value is restored afterwards). Companies
    A, B and C (INR) are created by the run; only their own rows are changed by SQL.

    Each run creates its own company (USD), applies the standard chart and creates FY2026 (January Open). No approval
    rules exist in it, so submitted journals are approved automatically by the Workflow service.
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$anTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$an = @{}
$anJournals = "$GatewayUrl/api/v1/accounts/journals"
$anGuid = '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
$anJournalPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post')

function New-AnUser([string] $Name, [string[]] $Permissions, [string] $Company = $an.Company) {
    $username = "rt.$anTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    # Set-up only (AN-14 checks the 30 s of the Security tab): the first provisioning after a cold start can take longer.
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_AN_$($anTag)_$Name".ToUpper(); name = "RT next step $anTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Name = $r.Json.data.displayName; Token = $login.Json.data.accessToken }
}

function Invoke-AnAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Get-AnJournal([string] $Id, $User = $an.Clerk) { (Invoke-AnAs $User GET "$anJournals/$Id").Json.data }

# "Status by name" of every history row, oldest first.
function Get-AnHistoryNames($Journal) { (@($Journal.history) | ForEach-Object { "$($_.toStatus)=$($_.changedByName)" }) -join ',' }

function Get-AnPeriod([string] $Name) {
    $id = Get-SqlScalar "select id from acctcfg.financial_periods where organization_id = '$($an.Company)' and name = '$Name';" 'nexora_acct_config'
    $yearId = Get-SqlScalar "select year_id from acctcfg.financial_periods where id = '$id';" 'nexora_acct_config'
    @((Invoke-AnAs $an.Setup GET "$GatewayUrl/api/v1/accounts/years/$yearId/periods").Json.data | Where-Object id -eq $id)[0]
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$anTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $anTypes[$t.code] = $t.id }
$anEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$anCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $anTypes['COMPANY']; parentId = $anEnterprise; code = "RT-AN-$anTag"; name = "RT next step $anTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$an.Company = $anCreated.Json.data.id

Write-Host "`n[AN] next_step.md: user names, new user's login account" -ForegroundColor Cyan

Invoke-TestCase 'AN-11' 'Set-up: company, chart, FY2026; a clerk who creates and submits, a poster' {
    Assert-True ([bool]$an.Company) "company created ($($anCreated.Body))"
    $an.Setup = New-AnUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.period.close')
    Assert-Equal 200 (Invoke-AnAs $an.Setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-AnAs $an.Setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }
    Assert-Equal 201 $year.Code "FY2026 created ($($year.Body))"
    $an.Cash = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($an.Company)' and code = '1111';" 'nexora_acct_config'
    $an.Salaries = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($an.Company)' and code = '6100';" 'nexora_acct_config'
    $an.Clerk = New-AnUser 'clerk' $anJournalPermissions
    $an.Poster = New-AnUser 'poster' $anJournalPermissions
    Assert-Equal "RT clerk|RT poster" "$($an.Clerk.Name)|$($an.Poster.Name)" 'display names of the test users'
}

Invoke-TestCase 'AN-12' 'Journal names: creator, submitter, poster and every history row by name (automatic approval = "Approval workflow"); ids kept; list and GL rows carry names' {
    $body = [ordered]@{ journalDate = '2026-01-15'; narration = "RT names $anTag"; lines = @(
            [ordered]@{ ledgerAccountId = $an.Salaries; debit = 500; credit = 0; description = 'RT debit' },
            [ordered]@{ ledgerAccountId = $an.Cash; debit = 0; credit = 500; description = 'RT credit' }) }
    $draft = Invoke-AnAs $an.Clerk POST $anJournals $body
    Assert-Equal 201 $draft.Code "create draft ($($draft.Body))"
    $id = $draft.Json.data.id
    $an.Journal = $id
    Assert-Equal "$($an.Clerk.Id)|RT clerk" "$($draft.Json.data.createdBy)|$($draft.Json.data.createdByName)" 'draft: creator id and name'
    Assert-Equal 'Draft=RT clerk' (Get-AnHistoryNames $draft.Json.data) 'draft history by name'
    $submit = Invoke-AnAs $an.Clerk POST "$anJournals/$id/submit" @{ rowVersion = $draft.Json.data.rowVersion }
    Assert-Equal 200 $submit.Code "submit ($($submit.Body))"
    Wait-Until { (Get-AnJournal $id).status -eq 'Approved' } 30 'automatic approval'
    $approved = Get-AnJournal $id
    Assert-Equal "$($an.Clerk.Id)|RT clerk" "$($approved.submittedByUserId)|$($approved.submittedByName)" 'submitter id and name'
    $post = Invoke-AnAs $an.Poster POST "$anJournals/$id/post"
    Assert-Equal 200 $post.Code "post ($($post.Body))"
    $j = Get-AnJournal $id $an.Poster
    Assert-Equal "$($an.Poster.Id)|RT poster" "$($j.postedBy)|$($j.postedByName)" 'poster id and name'
    Assert-Equal 'Draft=RT clerk,Submitted=RT clerk,Approved=Approval workflow,Posted=RT poster' (Get-AnHistoryNames $j) 'history by name, oldest first'
    Assert-Equal "$($an.Clerk.Id)" "$(@($j.history)[0].changedBy)" 'history keeps the user id'
    $gl = @((Invoke-AnAs $an.Clerk GET "$anJournals/$id/gl-entries").Json.data)
    Assert-Equal 'RT poster|RT poster' ((@($gl) | ForEach-Object createdByName) -join '|') 'GL rows by name'
    $list = @((Invoke-AnAs $an.Clerk GET "$($anJournals)?search=$([uri]::EscapeDataString("RT names $anTag"))").Json.data.items)
    Assert-Equal '1|RT clerk' "$($list.Count)|$($list[0].createdByName)" 'journal list carries the creator name'
}

Invoke-TestCase 'AN-13' 'Period names: the period list and the period history carry the name of the user who changed the status; names never look like user ids' {
    $feb = Get-AnPeriod 'Feb 2026'
    $r = Invoke-AnAs $an.Setup POST "$GatewayUrl/api/v1/accounts/periods/$($feb.id)/open" @{ rowVersion = [int64]$feb.rowVersion }
    Assert-Equal 200 $r.Code "open February ($($r.Body))"
    Assert-Equal "Open|$($an.Setup.Id)|RT setup" "$($r.Json.data.status)|$($r.Json.data.statusChangedBy)|$($r.Json.data.statusChangedByName)" 'action result carries the name'
    Assert-Equal 'RT setup' (Get-AnPeriod 'Feb 2026').statusChangedByName 'period list carries the name'
    $history = @((Invoke-AnAs $an.Setup GET "$GatewayUrl/api/v1/accounts/periods/$($feb.id)/history").Json.data)
    Assert-Equal "Future>Open=RT setup" (($history | ForEach-Object { "$($_.fromStatus)>$($_.toStatus)=$($_.changedByName)" }) -join ',') 'period history by name'
    $j = Get-AnJournal $an.Journal
    $names = @($j.createdByName, $j.submittedByName, $j.postedByName) + @($j.history | ForEach-Object changedByName) + @($history | ForEach-Object changedByName)
    Assert-True (@($names | Where-Object { [string]::IsNullOrWhiteSpace($_) -or $_ -match $anGuid }).Count -eq 0) "every name is a name, never an id ($($names -join ', '))"
}

Invoke-TestCase 'AN-14' 'New user: the login account becomes provisioned within seconds and a temporary password can be set without any other step (no reload, no extra call)' {
    $username = "rt.$anTag.fresh"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = 'fresh'; organizationIds = @($an.Company); defaultOrganizationId = $an.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    # What the Security tab does: re-read the identity status every 2 s for up to 30 s.
    Wait-Until { (Invoke-Api GET "$GatewayUrl/api/v1/identity/users/$id/status").Json.data.provisioned -eq $true } 30 'login account provisioned'
    $reset = Invoke-Api POST "$GatewayUrl/api/v1/identity/users/$id/temporary-password"
    Assert-Equal 200 $reset.Code "temporary password right after provisioning ($($reset.Code))"
    Assert-True ([bool]$reset.Json.data.temporaryPassword -and $reset.Json.data.mustChangePassword -eq $true) 'a temporary password that must be changed'
    $reset = $null
}

# ---- C3: Indian Accounting Standards template, default standard, company chart profile -----------------------------
$anChart = "$GatewayUrl/api/v1/accounts/chart"
$anStandardKey = 'accounts.coa.default-standard'
$anCoaPermissions = @('accounts.coa.view', 'accounts.coa.create', 'accounts.coa.edit', 'accounts.coa.apply-template')

# A new company (INR) of this run with its own chart administrator.
function New-AnCompany([string] $Suffix) {
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $anTypes['COMPANY']; parentId = $anEnterprise; code = "RT-AN-$anTag-$Suffix"; name = "RT next step $anTag $Suffix"; baseCurrencyCode = 'INR' } | ConvertTo-Json -Compress)
    Assert-True ([bool]$r.Json.data.id) "company $Suffix created ($($r.Body))"
    [pscustomobject]@{ Id = $r.Json.data.id; User = (New-AnUser "coa$($Suffix.ToLower())" $anCoaPermissions $r.Json.data.id) }
}

function Get-AnProfile($User) { (Invoke-AnAs $User GET "$anChart/profile").Json.data }

function Get-AnStandardSetting { @((Invoke-Api GET "$ConfigUrl/api/v1/settings/effective").Json.data.settings | Where-Object key -eq $anStandardKey)[0] }

function Assert-AnError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

Invoke-TestCase 'AN-21' 'Templates and setting: STANDARD-IND-AS listed (IND_AS, 35 groups, 96 accounts) next to STANDARD-IFRS (IFRS); accounts.coa.default-standard registered (Enum IFRS / IND_AS, default IFRS, global only)' {
    Wait-Until { @((Invoke-AnAs $an.Setup GET "$anChart/templates").Json.data | Where-Object code -eq 'STANDARD-IND-AS').Count -eq 1 } 60 'Ind AS template loaded at start-up'
    $templates = @((Invoke-AnAs $an.Setup GET "$anChart/templates").Json.data)
    $ind = @($templates | Where-Object code -eq 'STANDARD-IND-AS')[0]
    Assert-Equal 'IND_AS|1|35|96' "$($ind.accountingStandard)|$($ind.version)|$($ind.groupCount)|$($ind.accountCount)" 'Ind AS template'
    Assert-Equal 'IFRS' @($templates | Where-Object code -eq 'STANDARD-IFRS')[0].accountingStandard 'the IFRS template keeps its standard'
    $sql = "select data_type||'|'||default_value::text||'|'||allow_global||'|'||allow_organization||'|'||owner_service||'|'||(validation->>'values') from config.setting_definitions where key = '$anStandardKey';"
    Wait-Until { (Get-SqlScalar $sql 'nexora_config') -eq 'Enum|"IFRS"|true|false|nexora-acctcfg|["IFRS", "IND_AS"]' } 60 'setting definition registered'
}

Invoke-TestCase 'AN-22' 'Apply Ind AS: groups, accounts (GST / TDS, control accounts) and profile IND_AS / Template, audited; then apply and start-manual 409 not_empty, PUT profile 409 already recorded; the IFRS company records IFRS' {
    $a = New-AnCompany 'A'
    $an.IndCompany = $a
    $p = Get-AnProfile $a.User
    Assert-Equal "||True|2|$((Get-AnStandardSetting).effectiveValue)" "$($p.accountingStandard)|$($p.source)|$($p.chartIsEmpty)|$(@($p.standards).Count)|$($p.defaultStandard)" 'new company: nothing recorded, default from the setting'
    $r = Invoke-AnAs $a.User POST "$anChart/apply-template" @{ templateCode = 'STANDARD-IND-AS' }
    Assert-Equal 200 $r.Code "apply Ind AS ($($r.Body))"
    Assert-Equal 'IND_AS|35|96' "$($r.Json.data.accountingStandard)|$($r.Json.data.groupCount)|$($r.Json.data.accountCount)" 'apply result'
    $p = Get-AnProfile $a.User
    Assert-Equal 'IND_AS|Template|STANDARD-IND-AS|1|False|RT coaa' "$($p.accountingStandard)|$($p.source)|$($p.templateCode)|$($p.templateVersion)|$($p.chartIsEmpty)|$($p.recordedByName)" 'profile recorded from the template'
    $db = 'nexora_acct_config'
    Assert-Equal '1152=TDS receivable,1161=GST input credit - CGST,2131=GST output - CGST,2134=TDS payable' ((Invoke-Sql "select code||'='||name from acctcfg.ledger_accounts where organization_id = '$($a.Id)' and code in ('1152','1161','2131','2134') order by code;" -Scalar -Database $db | ForEach-Object { "$_".Trim() } | Where-Object { $_ }) -join ',') 'GST and TDS accounts'
    Assert-Equal '1131=Receivable,1141=Cash,1142=Bank,2121=Payable' ((Invoke-Sql "select code||'='||control_kind from acctcfg.ledger_accounts where organization_id = '$($a.Id)' and control_kind is not null and code in ('1131','1141','1142','2121') order by code;" -Scalar -Database $db | ForEach-Object { "$_".Trim() } | Where-Object { $_ }) -join ',') 'control accounts'
    Assert-Equal 'INR' (Get-SqlScalar "select distinct currency_code from acctcfg.ledger_accounts where organization_id = '$($a.Id)';" $db) 'accounts in the company base currency'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.coa.standard-recorded' and entity_id = '$($a.Id)' and new_values->>'accountingStandard' = 'IND_AS';" 'nexora_audit') -eq '1' } 30 'standard recording audited'
    Assert-AnError (Invoke-AnAs $a.User POST "$anChart/apply-template" @{ templateCode = 'STANDARD-IFRS' }) 409 'coa.not_empty' 'second template'
    Assert-AnError (Invoke-AnAs $a.User POST "$anChart/start-manual" @{ accountingStandard = 'IFRS' }) 409 'coa.not_empty' 'start from scratch with a chart'
    Assert-AnError (Invoke-AnAs $a.User PUT "$anChart/profile" @{ accountingStandard = 'IFRS' }) 409 'coa.standard_already_recorded' 'declare over a recorded standard'
    $ifrs = Get-AnProfile $an.Setup
    Assert-Equal 'IFRS|Template|STANDARD-IFRS' "$($ifrs.accountingStandard)|$($ifrs.source)|$($ifrs.templateCode)" 'IFRS template apply records IFRS (AN-11 company)'
}

Invoke-TestCase 'AN-23' 'Start from scratch: standard validated, Manual profile kept by the first root group; without a profile the first root group records the default; an older chart records its standard once (Declared)' {
    $b = New-AnCompany 'B'
    $an.ManualCompany = $b
    Assert-AnError (Invoke-AnAs $b.User POST "$anChart/start-manual" @{ accountingStandard = 'GAAP' }) 400 'coa.standard_invalid' 'unknown standard'
    Assert-AnError (Invoke-AnAs $b.User POST "$anChart/start-manual" @{}) 400 'coa.standard_invalid' 'missing standard'
    $r = Invoke-AnAs $b.User POST "$anChart/start-manual" @{ accountingStandard = 'IND_AS' }
    Assert-Equal 200 $r.Code "start from scratch ($($r.Body))"
    Assert-Equal 'IND_AS|Manual|True' "$($r.Json.data.accountingStandard)|$($r.Json.data.source)|$($r.Json.data.chartIsEmpty)" 'Manual profile, chart still empty'
    $root = @{ parentId = $null; accountTypeCode = 'ASSET'; code = 'A100'; name = 'Assets'; sortOrder = 1 }
    Assert-Equal 201 (Invoke-AnAs $b.User POST "$anChart/groups" $root).Code 'first root group'
    $p = Get-AnProfile $b.User
    Assert-Equal 'IND_AS|Manual|False' "$($p.accountingStandard)|$($p.source)|$($p.chartIsEmpty)" 'the first root group keeps the chosen standard'
    Assert-AnError (Invoke-AnAs $b.User POST "$anChart/start-manual" @{ accountingStandard = 'IFRS' }) 409 'coa.not_empty' 'start from scratch again'

    $c = New-AnCompany 'C'
    $an.DeclaredCompany = $c
    Assert-Equal 201 (Invoke-AnAs $c.User POST "$anChart/groups" $root).Code 'root group without a recorded standard'
    $p = Get-AnProfile $c.User
    Assert-Equal "$((Get-AnStandardSetting).effectiveValue)|Manual" "$($p.accountingStandard)|$($p.source)" 'the default standard is recorded with the first root group'
    # An older chart (built before standards were recorded): this run's own company only.
    Invoke-Sql "delete from acctcfg.company_chart_profiles where organization_id = '$($c.Id)';" -Database 'nexora_acct_config' | Out-Null
    $p = Get-AnProfile $c.User
    Assert-Equal '|False' "$($p.accountingStandard)|$($p.chartIsEmpty)" 'not recorded'
    $r = Invoke-AnAs $c.User PUT "$anChart/profile" @{ accountingStandard = 'IND_AS' }
    Assert-Equal 200 $r.Code "declare the standard ($($r.Body))"
    Assert-Equal 'IND_AS|Declared|RT coac' "$($r.Json.data.accountingStandard)|$($r.Json.data.source)|$($r.Json.data.recordedByName)" 'declared once'
    Assert-AnError (Invoke-AnAs $c.User PUT "$anChart/profile" @{ accountingStandard = 'IFRS' }) 409 'coa.standard_already_recorded' 'second declaration'
}

Invoke-TestCase 'AN-24' 'Changing the global default changes only the pre-selection: recorded standards and charts stay as they are; organisation level and unknown values refused; the previous value is restored' {
    $before = Get-AnStandardSetting
    $other = if ("$($before.effectiveValue)" -eq 'IND_AS') { 'IFRS' } else { 'IND_AS' }
    $api = "$ConfigUrl/api/v1/settings/$anStandardKey"
    Assert-AnError (Invoke-Api PUT $api (@{ scope = 'Organization'; value = 'IND_AS' } | ConvertTo-Json -Compress)) 400 'setting.scope_not_allowed' 'per-company default'
    Assert-AnError (Invoke-Api PUT $api (@{ scope = 'Global'; value = 'GAAP' } | ConvertTo-Json -Compress)) 400 'setting.value_invalid' 'unknown standard'
    $accounts = Get-SqlScalar "select count(*) from acctcfg.ledger_accounts where organization_id = '$($an.IndCompany.Id)';" 'nexora_acct_config'
    try {
        $body = @{ scope = 'Global'; value = $other }
        if ($before.global) { $body.rowVersion = $before.global.rowVersion }
        Assert-Equal 200 (Invoke-Api PUT $api ($body | ConvertTo-Json -Compress)).Code "global default set to $other"
        Wait-Until { (Get-AnProfile $an.ManualCompany.User).defaultStandard -eq $other } 30 'new default pre-selected'
        $recorded = @($an.IndCompany, $an.ManualCompany, $an.DeclaredCompany | ForEach-Object { $p = Get-AnProfile $_.User; "$($p.accountingStandard)/$($p.source)" }) -join ','
        Assert-Equal 'IND_AS/Template,IND_AS/Manual,IND_AS/Declared' $recorded 'recorded standards unchanged'
        Assert-Equal 'IFRS' (Get-AnProfile $an.Setup).accountingStandard 'IFRS company unchanged'
        Assert-Equal $accounts (Get-SqlScalar "select count(*) from acctcfg.ledger_accounts where organization_id = '$($an.IndCompany.Id)';" 'nexora_acct_config') 'chart unchanged'
    }
    finally {
        $now = Get-AnStandardSetting
        if ($before.global) {
            Invoke-Api PUT $api (@{ scope = 'Global'; value = $before.global.value; rowVersion = $now.global.rowVersion } | ConvertTo-Json -Compress) | Out-Null
        }
        elseif ($now.global) {
            Invoke-Api DELETE "$($api)?scope=Global" | Out-Null
        }
    }
    Assert-Equal "$($before.effectiveValue)|$($before.source)" "$((Get-AnStandardSetting).effectiveValue)|$((Get-AnStandardSetting).source)" 'previous value restored'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'AN-15' 'Outage of User Administration: the journal still loads with "Name unavailable" (Engine restarted, empty name cache); names return after recovery' {
        $userAdminProject = Join-Path $NexoraApiRoot 'src\Services\UserAdmin\Nexora.UserAdmin.Api'
        $engineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
        $null = Get-AnJournal $an.Journal   # permissions and data scope of the clerk are cached in Redis
        $stopped = $false
        try {
            Stop-TestService $script:userAdmin
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7122) -and -not (Test-NexoraPortInUse 7162) } 30 'User Administration and Engine stopped'
            $script:engineService = Start-TestService 'engine-an15' $engineProject 7161 $testRetries
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness without User Administration'
            $r = Invoke-AnAs $an.Clerk GET "$anJournals/$($an.Journal)"
            Assert-Equal 200 $r.Code "journal loads while User Administration is down ($($r.Body))"
            Assert-Equal 'Name unavailable|Name unavailable|Approval workflow' "$($r.Json.data.createdByName)|$($r.Json.data.postedByName)|$(@($r.Json.data.history)[2].changedByName)" 'unavailable names labelled, the workflow label needs no lookup'
        }
        finally {
            if ($stopped) {
                $script:userAdmin = Start-TestService 'useradmin' $userAdminProject 7121 $testRetries
                Wait-Until { (Invoke-Api GET "$UserAdminUrl/health/ready" -NoAuth).Code -eq 200 } 90 'User Administration readiness after restart'
                if (-not (Test-NexoraPortInUse 7162)) {
                    $script:engineService = Start-TestService 'engine' $engineProject 7161 $testRetries
                    Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
                }
            }
        }
        Wait-Until { (Get-AnJournal $an.Journal).createdByName -eq 'RT clerk' } 60 'names return after recovery (unavailable answers are not cached)'
    }
}
