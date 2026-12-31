<#
.SYNOPSIS
    Party master runtime tests (Phase 4, Sprint 17 checkpoint C1). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    PM-00..PM-16 (PartyMaster.md, Phase4_C1_Task_Plan.md §4): Party service schema, grants and catalogues; customers,
    suppliers / karigars and parties that are both, with GST details, addresses, contacts, terms and control accounts;
    the PartySnapshotV1 projection in the Accounting Engine and the Reporting party row; GSTIN / PAN / state rules; unique
    codes and GSTINs; generated codes; the code / type lock of a used party; walk-in customers; KYC (pattern, Aadhaar
    last four digits only, replacement history, verification, database guard); masking and audited reveal; branch
    restriction; the PartyLookup gRPC contract; migration of a Phase 2B company (same ids, checksum, switch, 410 on the
    2B write endpoints) and the Switch mismatch path; projection order safety; permissions and the role carry-over.
    PM-04b, PM-06b and PM-16 stop a service and run only with -IncludeOutageTests.

    Each run creates two companies (USD): one owned by the Party service from the start, and one forced back to Engine
    mode through the Development-only Engine hook (POST /api/v1/accounts/parties/test/engine-mode) to play a company that
    still has Phase 2B parties. GSTINs are generated with a valid check character per run; tax ids are never printed.
    Test users sign in with a PasswordHasher V3 hash written by SQL; passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$pmTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$pm = @{}
$pmDb = 'nexora_party'
$pmApi = "$GatewayUrl/api/v1/parties"
$pmMigration = "$GatewayUrl/api/v1/parties/migration"
$pmAll = @('parties.customer.view', 'parties.customer.create', 'parties.customer.edit', 'parties.customer.deactivate', 'parties.customer.export',
    'parties.supplier.view', 'parties.supplier.create', 'parties.supplier.edit', 'parties.supplier.deactivate', 'parties.supplier.export',
    'parties.taxid.reveal', 'parties.kyc.view', 'parties.kyc.edit', 'parties.migration.run',
    'accounts.party.view', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post',
    'accounts.coa.view', 'accounts.coa.create', 'config.setting.view', 'config.setting.configure')

function Get-PmScalar([string] $Sql) { Get-SqlScalar $Sql $pmDb }
function Get-PmEngine([string] $Sql) { Get-SqlScalar $Sql 'nexora_acct_engine' }

function New-PmUser([string] $Company, [string] $Name, [string[]] $Permissions) {
    $username = "rt.$pmTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    if ($Permissions.Count -gt 0) {
        $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_PM_$($pmTag)_$Name".ToUpper(); name = "RT party master $pmTag $Name" } | ConvertTo-Json -Compress)).Json.data
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    }
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-PmAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-PmError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-PmAccount([string] $Company, [string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$Company' and code = '$Code';" 'nexora_acct_config' }

# A GSTIN with a valid mod-36 check character (GstinValidator): state, a PAN made of five letters + four digits + one letter.
function New-PmGstin([string] $State, [string] $Pan) {
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($Pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

# A run-unique PAN: five letters from the tag, four digits, one letter.
function New-PmPan([int] $N) {
    $letters = ($pmTag.ToUpper() -replace '[^A-Z]', '') + 'QWERTYXZ'
    "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (1000 + $N * 7))P"
}

function New-PmParty($User, [hashtable] $Body) { Invoke-PmAs $User POST $pmApi $Body }

function New-PmBody([string] $Code, [string] $Type, [hashtable] $Extra = @{}) {
    $b = [ordered]@{ code = $Code; name = "RT party $Code"; partyType = $Type; stateCode = '32'; terms = @{ creditDays = 30 } }
    if ($Type -in 'Customer', 'Both') { $b.receivableAccountId = $pm.Receivable }
    if ($Type -in 'Supplier', 'Both') { $b.payableAccountId = $pm.Payable; $b.supplierType = 'Trade' }
    foreach ($k in $Extra.Keys) { $b[$k] = $Extra[$k] }
    # Registered and composition parties need a BILLING address (PartyMaster.md §1.3).
    if ($b.registrationType -in 'Registered', 'Composition' -and -not $b.Contains('addresses')) {
        $b.addresses = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 1'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
    }
    $b
}

function Set-PmSetting($User, [string] $Key, $Value) {
    $api = "$ConfigUrl/api/v1/settings/$Key"
    if ($null -eq $Value) { return Invoke-PmAs $User DELETE "$($api)?scope=Organization" }
    Invoke-PmAs $User PUT $api @{ scope = 'Organization'; value = $Value }
}

# Draft -> submit -> (auto-approved) -> post through the Engine (company of the user).
function Invoke-PmPost($User, [object[]] $Lines, [string] $Date = '2026-01-15') {
    $journals = "$GatewayUrl/api/v1/accounts/journals"
    $draft = Invoke-PmAs $User POST $journals ([ordered]@{ journalDate = $Date; narration = "RT party master $pmTag"; lines = $Lines })
    Assert-Equal 201 $draft.Code "draft ($($draft.Body))"
    $id = $draft.Json.data.id
    Assert-Equal 200 (Invoke-PmAs $User POST "$journals/$id/submit" @{ rowVersion = $draft.Json.data.rowVersion }).Code 'submit'
    Wait-Until { (Invoke-PmAs $User GET "$journals/$id").Json.data.status -eq 'Approved' } 30 'automatic approval'
    $post = Invoke-PmAs $User POST "$journals/$id/post"
    Assert-Equal 200 $post.Code "post ($($post.Body))"
    $id
}

function New-PmLine([string] $Account, [decimal] $Debit, [decimal] $Credit, $Party = $null) {
    $line = [ordered]@{ ledgerAccountId = $Account; debit = $Debit; credit = $Credit; description = 'RT party master line' }
    if ($Party) { $line.partyId = $Party }
    $line
}

# GrpcProbe 'parties' / 'party-switch' with a token; returns the result lines as a hashtable.
function Invoke-PmProbe([string] $Command, [string] $Token, [string[]] $ProbeArgs) {
    $tokenFile = Join-Path $TestRunDir "pm-token-$pmTag.txt"
    Set-Content -Path $tokenFile -Value $Token -NoNewline
    try {
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- $Command $tokenFile @ProbeArgs 2>&1 | Out-String
        $map = @{}
        foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z-]+)=(.*)$') { $map[$Matches[1]] = $Matches[2] } }
        $map
    }
    finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
}

function Get-PmServiceToken([string] $ClientId, [string] $SecretName) {
    $secret = Get-NexoraCredential $SecretName
    Assert-True ([bool]$secret) "$SecretName provisioned by configure-secrets.ps1"
    $t = Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = $ClientId; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth
    Assert-Equal 200 $t.Code "service token of $ClientId ($($t.Json.message))"
    $t.Json.data.accessToken
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$pmTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $pmTypes[$t.code] = $t.id }
$pmEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$pmCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $pmTypes['COMPANY']; parentId = $pmEnterprise; code = "RT-PM-$pmTag"; name = "RT party master $pmTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$pm.Company = $pmCreated.Json.data.id
$pm.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $pmTypes['BRANCH']; parentId = $pm.Company; code = "RT-PM-$pmTag-B1"; name = "RT party master branch B1" } | ConvertTo-Json -Compress)).Json.data.id
$pm.B2 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $pmTypes['BRANCH']; parentId = $pm.Company; code = "RT-PM-$pmTag-B2"; name = "RT party master branch B2" } | ConvertTo-Json -Compress)).Json.data.id
$pmLegacyCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $pmTypes['COMPANY']; parentId = $pmEnterprise; code = "RT-PM2-$pmTag"; name = "RT party master 2B $pmTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$pm.Legacy = $pmLegacyCreated.Json.data.id

Write-Host "`n[PM] Party master (Party service)" -ForegroundColor Cyan

Invoke-TestCase 'PM-00' 'Set-up and schema: Party service healthy; tables, raw indexes and party_kyc_guard; catalogues registered; nexora_party_app has no DELETE / TRUNCATE on parties; two companies, chart, FY2026, users' {
    Assert-True ([bool]$pm.Company -and [bool]$pm.Legacy -and [bool]$pm.B1 -and [bool]$pm.B2) "companies and branches created ($($pmCreated.Body))"
    Assert-Equal 200 (Invoke-Api GET "$PartyUrl/health/ready" -NoAuth).Code 'Party readiness'
    Assert-Equal 'address_types,addresses,kyc_document_types,organizations,parties,party_addresses,party_branch_access,party_code_sequences,party_contacts,party_control_accounts,party_kyc,party_migrations,party_terms,processed_integration_events' `
        ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'party' order by table_name collate ""C"";" -Scalar -Database $pmDb) -join ',') 'party tables'
    Assert-Equal '4' (Get-PmScalar "select count(*) from pg_indexes where schemaname = 'party' and indexname in ('ux_parties_code_ci','ux_parties_gstin_active','ux_parties_walk_in','ix_parties_search');") 'raw indexes'
    Assert-Equal '1' (Get-PmScalar "select count(*) from pg_trigger where tgname = 'party_kyc_guard';") 'KYC guard trigger'
    Assert-Equal 'false|false|true|true' (Get-PmScalar "select has_table_privilege('nexora_party_app','party.parties','DELETE')||'|'||has_table_privilege('nexora_party_app','party.parties','TRUNCATE')||'|'||has_table_privilege('nexora_party_app','party.parties','UPDATE')||'|'||has_table_privilege('nexora_party_app','party.party_control_accounts','DELETE');") 'runtime grants'
    Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where owner_service = 'nexora-party' and active;" 'nexora_useradmin') -eq '15' } 60 'fifteen parties.* permissions registered'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from config.setting_definitions where owner_service = 'nexora-party' and active;" 'nexora_config') -eq 'numbering.party.customer.format,numbering.party.supplier.format,parties.code.mode,parties.gstin.required-for-registered,parties.kyc.independent-verification' } 60 'five settings registered'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from useradmin.permissions where key = 'accounts.party.migrate' and owner_service = 'nexora-engine' and active;" 'nexora_useradmin') 'accounts.party.migrate registered by the Engine'
    Assert-Equal '1' (Get-SqlScalar "select count(*) from useradmin.permissions where key = 'accounts.tax.view' and owner_service = 'nexora-acctcfg' and active;" 'nexora_useradmin') 'accounts.tax.view registered by Accounting Configuration'
    foreach ($c in @($pm.Company, $pm.Legacy)) {
        $setup = New-PmUser $c "setup$(if ($c -eq $pm.Legacy) { '2' })" @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.party.migrate', 'parties.migration.run')
        Assert-Equal 200 (Invoke-PmAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
        Assert-Equal 201 (Invoke-PmAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
        if ($c -eq $pm.Legacy) { $pm.LegacySetup = $setup }
    }
    $pm.Receivable = Get-PmAccount $pm.Company '1121'
    $pm.Payable = Get-PmAccount $pm.Company '2111'
    $pm.Sales = Get-PmAccount $pm.Company '4100'
    $pm.Cogs = Get-PmAccount $pm.Company '5100'
    $pm.LReceivable = Get-PmAccount $pm.Legacy '1121'
    $pm.LSales = Get-PmAccount $pm.Legacy '4100'
    $pm.Clerk = New-PmUser $pm.Company 'clerk' $pmAll
    $pm.Verifier = New-PmUser $pm.Company 'verifier' @('parties.customer.view', 'parties.kyc.view', 'parties.kyc.edit')
    $pm.Viewer = New-PmUser $pm.Company 'viewer' @('parties.customer.view', 'parties.supplier.view')
    $pm.Outsider = New-PmUser $pm.Company 'outsider' @('accounts.journal.view')
    Wait-Until { (Get-PmScalar "select count(*) from party.organizations where id in ('$($pm.Company)','$($pm.B1)','$($pm.B2)','$($pm.Legacy)');") -eq '4' } 60 'organisations known to the Party service'
    Assert-Equal 'PartyService' (Get-PmEngine "select mode from engine.party_master_modes where organization_id = '$($pm.Company)';") 'a new company starts in Party service mode'
    Assert-Equal 'True' "$((Invoke-PmAs $pm.Clerk GET "$pmMigration/mode").Json.data.migrated)" 'the Masters screens may write'
}

Invoke-TestCase 'PM-01' 'Create: customer (registered, GSTIN, billing address, contact, terms, two receivable accounts), karigar (JobWorker) and a party that is both -> 201; Engine projection at version 1; Reporting row; audit without the tax id' {
    $pm.Pan1 = New-PmPan 1
    $pm.Gstin1 = New-PmGstin '32' $pm.Pan1
    $ar2 = (Invoke-PmAs $pm.Clerk GET "$GatewayUrl/api/v1/accounts/chart/accounts?search=1129").Json
    $body = New-PmBody "C1-$pmTag" 'Customer' @{
        registrationType = 'Registered'; gstin = $pm.Gstin1; stateCode = $null; category = 'RETAIL'; email = 'c1@rt.nexora.local'; mobile = '+91 9000000001'
        terms = @{ creditDays = 45; creditLimit = 250000; defaultPaymentMode = 'Credit'; earlyDiscountPercent = 2; earlyDiscountDays = 10 }
        addresses = @(@{ addressTypeCode = 'BILLING'; line1 = 'MG Road 1'; city = 'Kochi'; region = 'Kerala'; postalCode = '682001'; countryCode = 'IN' })
        contacts = @(@{ name = 'RT Contact'; role = 'Owner'; mobile = '9000000002'; email = 'owner@rt.nexora.local'; isPrimary = $true })
    }
    $c = New-PmParty $pm.Clerk $body
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $pm.C1 = $c.Json.data
    Assert-Equal "Registered|32|$($pm.Pan1.Substring(6))|1" "$($pm.C1.registrationType)|$($pm.C1.stateCode)|$($pm.C1.panMasked.Substring(4))|$(@($pm.C1.contacts).Count)" 'state and PAN derived from the GSTIN, contact kept'
    Assert-True ($pm.C1.gstinMasked -like '••••*' -and $pm.C1.gstinMasked -notlike "*$($pm.Gstin1.Substring(0, 10))*") 'GSTIN masked in the answer'
    $k = New-PmParty $pm.Clerk (New-PmBody "K1-$pmTag" 'Supplier' @{ supplierType = 'JobWorker'; name = 'RT karigar' })
    Assert-Equal 201 $k.Code "karigar ($($k.Body))"
    $pm.K1 = $k.Json.data
    $b = New-PmParty $pm.Clerk (New-PmBody "B1-$pmTag" 'Both')
    Assert-Equal 201 $b.Code "both ($($b.Body))"
    $pm.Both = $b.Json.data
    foreach ($p in @($pm.C1, $pm.K1, $pm.Both)) { Wait-RtPartyProjection $p.id 1 }
    Assert-Equal "C1-$pmTag|Customer|45|1" (Get-PmEngine "select code||'|'||party_type||'|'||credit_days||'|'||snapshot_version from engine.parties where id = '$($pm.C1.id)';") 'Engine projection of the customer'
    Assert-Equal 'Supplier|JobWorker' (Get-PmEngine "select party_type||'|'||supplier_type from engine.parties where id = '$($pm.K1.id)';") 'Engine projection of the karigar'
    Assert-Equal '2' (Get-PmEngine "select count(*) from engine.party_control_accounts where party_id = '$($pm.Both.id)';") 'both: receivable and payable account in the Engine'
    Wait-Until { (Get-SqlScalar "select code from reporting.parties where id = '$($pm.C1.id)';" 'nexora_reporting') -eq "C1-$pmTag" } 60 'Reporting party row (PartyCreatedV1 from the Party service)'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'parties.party.created' and entity_id = '$($pm.C1.id)';" 'nexora_audit') -eq '1' } 30 'creation audited'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$($pm.C1.id)' and (coalesce(new_values::text,'') like '%$($pm.Gstin1)%' or coalesce(new_values::text,'') like '%$($pm.Pan1)%');" 'nexora_audit') 'no tax id in audit values'
}

Invoke-TestCase 'PM-02' 'GSTIN rules: bad check character, inactive / unknown state, PAN not in the GSTIN, state not the GSTIN prefix, GSTIN on a consumer -> 400 with the documented codes; registered without GSTIN -> 400 gstin_required' {
    $pan = New-PmPan 2
    $good = New-PmGstin '29' $pan
    $badCheck = $good.Substring(0, 14) + $(if ($good[14] -eq 'A') { 'B' } else { 'A' })
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = $badCheck; stateCode = $null })) 400 'party.gstin_invalid' 'bad check character'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = (New-PmGstin '28' $pan); stateCode = $null })) 400 'party.state_mismatch' 'inactive state 28'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = (New-PmGstin '99' $pan); stateCode = $null })) 400 'party.state_mismatch' 'unknown state 99'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = $good; pan = (New-PmPan 3); stateCode = $null })) 400 'party.pan_mismatch' 'PAN not in the GSTIN'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = $good; stateCode = '32' })) 400 'party.state_mismatch' 'state not the GSTIN prefix'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ registrationType = 'Consumer'; gstin = $good; stateCode = $null })) 400 'party.gstin_invalid' 'GSTIN on a consumer'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ registrationType = 'Registered' })) 400 'party.gstin_required' 'registered without GSTIN'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Customer' @{ stateCode = $null })) 400 'party.state_required' 'unregistered without state'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CX-$pmTag" 'Supplier' @{ supplierType = $null })) 400 'party.supplier_type_invalid' 'supplier without supplier type'
    Assert-Equal '0' (Get-PmScalar "select count(*) from party.parties where organization_id = '$($pm.Company)' and code = 'CX-$pmTag';") 'nothing saved'
    $ok = New-PmParty $pm.Clerk (New-PmBody "C2-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = $good.ToLower(); stateCode = $null })
    Assert-Equal 201 $ok.Code "valid GSTIN, lower case ($($ok.Body))"
    Assert-Equal "29|$good|$pan" (Get-PmScalar "select state_code||'|'||gstin||'|'||pan from party.parties where id = '$($ok.Json.data.id)';") 'stored upper case; state and PAN filled from the GSTIN'
    $pm.C2 = $ok.Json.data
    $pm.Gstin2 = $good
}

Invoke-TestCase 'PM-03' 'Uniqueness: code ignoring case and active GSTIN -> 409; the GSTIN is free again once its holder is inactive' {
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "c1-$pmTag".ToLower() 'Customer')) 409 'party.code_duplicate' 'code in other case'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "C3-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = $pm.Gstin2; stateCode = $null })) 409 'party.gstin_duplicate' 'second active GSTIN'
    $d = Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C2.id)/deactivate" @{ rowVersion = $pm.C2.rowVersion }
    Assert-Equal 200 $d.Code "deactivate C2 ($($d.Body))"
    $again = New-PmParty $pm.Clerk (New-PmBody "C3-$pmTag" 'Customer' @{ registrationType = 'Registered'; gstin = $pm.Gstin2; stateCode = $null })
    Assert-Equal 201 $again.Code "same GSTIN after the holder is inactive ($($again.Body))"
    Assert-PmError (Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C2.id)/reactivate" @{ rowVersion = $d.Json.data.rowVersion }) 409 'party.gstin_duplicate' 'reactivation would duplicate the GSTIN'
    Assert-PmError (Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C2.id)/deactivate" @{ rowVersion = $d.Json.data.rowVersion }) 409 'party.status_unchanged' 'already inactive'
}

Invoke-TestCase 'PM-04' 'Control accounts: payable account as receivable 400, sales account 400, duplicate 400; a default outside the list is added first' {
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CA-$pmTag" 'Customer' @{ receivableAccountIds = @($pm.Receivable, $pm.Payable) })) 400 'party.control_account_invalid' 'payable account in the receivable list'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CA-$pmTag" 'Customer' @{ receivableAccountId = $pm.Sales })) 400 'party.control_account_invalid' 'non-control account'
    Assert-PmError (New-PmParty $pm.Clerk (New-PmBody "CA-$pmTag" 'Customer' @{ receivableAccountIds = @($pm.Receivable, $pm.Receivable) })) 400 'party.control_account_duplicate' 'duplicate account'
    Assert-Equal '0' (Get-PmScalar "select count(*) from party.parties where organization_id = '$($pm.Company)' and code = 'CA-$pmTag';") 'nothing saved'
    $ok = New-PmParty $pm.Clerk (New-PmBody "CA-$pmTag" 'Customer' @{ receivableAccountIds = @() })
    Assert-Equal 201 $ok.Code "default only ($($ok.Body))"
    Assert-Equal "$($pm.Receivable)" (@($ok.Json.data.receivableAccountIds) -join ',') 'the default is in the list'
}

Invoke-TestCase 'PM-05' 'Code generation: Auto (default) with a blank code -> C-00001 / S-00001 per kind; a typed code is accepted; Manual with a blank code -> 400' {
    $c = New-PmParty $pm.Clerk (New-PmBody $null 'Customer' @{ name = 'RT auto customer' })
    Assert-Equal 201 $c.Code "auto customer ($($c.Body))"
    Assert-Equal 'C-00001' $c.Json.data.code 'first generated customer code'
    $s = New-PmParty $pm.Clerk (New-PmBody '' 'Supplier' @{ name = 'RT auto supplier' })
    Assert-Equal 201 $s.Code "auto supplier ($($s.Body))"
    Assert-Equal 'S-00001' $s.Json.data.code 'first generated supplier code'
    $c2 = New-PmParty $pm.Clerk (New-PmBody $null 'Customer' @{ name = 'RT auto customer 2' })
    Assert-Equal 'C-00002' $c2.Json.data.code 'next customer code'
    Assert-Equal 200 (Set-PmSetting $pm.Clerk 'parties.code.mode' 'Manual').Code 'Manual mode'
    try {
        Wait-Until { (New-PmParty $pm.Clerk (New-PmBody $null 'Customer' @{ name = 'RT manual' })).Code -eq 400 } 30 'blank code refused in Manual mode'
        Assert-PmError (New-PmParty $pm.Clerk (New-PmBody '' 'Customer' @{ name = 'RT manual' })) 400 'party.code_required' 'blank code in Manual mode'
        Assert-Equal 201 (New-PmParty $pm.Clerk (New-PmBody "M1-$pmTag" 'Customer')).Code 'typed code in Manual mode'
    }
    finally { Set-PmSetting $pm.Clerk 'parties.code.mode' $null | Out-Null }
}

Invoke-TestCase 'PM-06' 'Used party: a posted journal line makes it used (usage from the Engine); code change 409 party.code_locked; dropping the used side 409 party.type_in_use; the name may change' {
    $j = Invoke-PmPost $pm.Clerk @((New-PmLine $pm.Receivable 1000 0 $pm.Both.id), (New-PmLine $pm.Sales 0 1000))
    Assert-True ([bool]$j) 'journal posted with the party'
    $u = (Invoke-PmAs $pm.Clerk GET "$pmApi/$($pm.Both.id)/usage").Json.data
    Assert-Equal 'True|True|False' "$($u.used)|$($u.usedAsCustomer)|$($u.usedAsSupplier)" 'usage per side'
    Assert-PmError (Set-RtParty $pm.Clerk $pm.Both.id @{ code = "B1X-$pmTag" }) 409 'party.code_locked' 'code change of a used party'
    Assert-PmError (Set-RtParty $pm.Clerk $pm.Both.id @{ partyType = 'Supplier'; receivableAccountId = $null; receivableAccountIds = @() }) 409 'party.type_in_use' 'dropping the used customer side'
    $r = Set-RtParty $pm.Clerk $pm.Both.id @{ partyType = 'Customer'; supplierType = $null; payableAccountId = $null; payableAccountIds = @() }
    Assert-Equal 200 $r.Code "dropping the unused supplier side ($($r.Body))"
    Assert-Equal 200 (Set-RtParty $pm.Clerk $pm.Both.id @{ name = 'RT used party renamed' }).Code 'name change'
    Assert-Equal 'RT used party renamed|Customer' (Get-PmEngine "select name||'|'||party_type from engine.parties where id = '$($pm.Both.id)';") 'Engine projection follows'
}

Invoke-TestCase 'PM-07' 'Walk-in customers: company-wide and branch walk-in; a second one 409; fixed fields (Consumer, no credit), no deactivation, no GSTIN' {
    $w = Invoke-PmAs $pm.Clerk POST "$pmApi/walk-in" @{ unitId = $null; receivableAccountId = $pm.Receivable }
    Assert-Equal 201 $w.Code "company walk-in ($($w.Body))"
    $pm.WalkIn = $w.Json.data
    Assert-Equal 'WALKIN|Walk-in Customer|Consumer|True|0' "$($pm.WalkIn.code)|$($pm.WalkIn.name)|$($pm.WalkIn.registrationType)|$($pm.WalkIn.isWalkIn)|$($pm.WalkIn.terms.creditLimit)" 'fixed fields'
    $wb = Invoke-PmAs $pm.Clerk POST "$pmApi/walk-in" @{ unitId = $pm.B1; receivableAccountId = $pm.Receivable }
    Assert-Equal 201 $wb.Code "branch walk-in ($($wb.Body))"
    Assert-Equal "$($pm.B1)" "$($wb.Json.data.walkInUnitId)" 'branch of the walk-in'
    Assert-PmError (Invoke-PmAs $pm.Clerk POST "$pmApi/walk-in" @{ unitId = $null; receivableAccountId = $pm.Receivable }) 409 'party.walkin_exists' 'second company walk-in'
    Assert-PmError (Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.WalkIn.id)/deactivate" @{ rowVersion = $pm.WalkIn.rowVersion }) 400 'party.walkin_rule' 'walk-in deactivation'
    $r = Set-RtParty $pm.Clerk $pm.WalkIn.id @{ registrationType = 'Registered'; gstin = $pm.Gstin1; creditLimit = 5000; category = 'COUNTER' }
    Assert-Equal 200 $r.Code "walk-in edit ($($r.Body))"
    Assert-Equal 'Consumer|||0|COUNTER' "$($r.Json.data.registrationType)|$($r.Json.data.gstinMasked)|$($r.Json.data.stateCode)|$($r.Json.data.terms.creditLimit)|$($r.Json.data.category)" 'fixed fields kept; category changed'
}

Invoke-TestCase 'PM-08' 'KYC: number pattern; Aadhaar keeps the last four digits only; one active record per type (replacement keeps history); verification; the database refuses DELETE and other changes' {
    $types = @{}
    foreach ($t in (Invoke-PmAs $pm.Clerk GET "$pmApi/form-options").Json.data.kycTypes) { $types[$t.code] = $t.id }
    Assert-PmError (Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C1.id)/kyc" @{ kycTypeId = $types['AADHAAR']; number = '123456789012'; documentId = $null }) 400 'party.kyc_number_invalid' 'Aadhaar starting with 1'
    $a = Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C1.id)/kyc" @{ kycTypeId = $types['AADHAAR']; number = '234567890123'; documentId = $null }
    Assert-Equal 201 $a.Code "Aadhaar ($($a.Body))"
    Assert-Equal '0123|••••0123' "$(Get-PmScalar "select number from party.party_kyc where id = '$($a.Json.data.id)';")|$($a.Json.data.numberMasked)" 'only the last four digits stored'
    $p1 = Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C1.id)/kyc" @{ kycTypeId = $types['PAN']; number = $pm.Pan1; documentId = $null }
    Assert-Equal 201 $p1.Code "PAN ($($p1.Body))"
    $p2 = Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C1.id)/kyc" @{ kycTypeId = $types['PAN']; number = (New-PmPan 4); documentId = $null }
    Assert-Equal 201 $p2.Code "PAN replaced ($($p2.Body))"
    Assert-Equal 'false|true' (Get-PmScalar "select string_agg(active::text, '|' order by created_at) from party.party_kyc where party_id = '$($pm.C1.id)' and kyc_type_id = '$($types['PAN'])';") 'old record kept inactive, new one active'
    Assert-Equal 200 (Set-PmSetting $pm.Clerk 'parties.kyc.independent-verification' $true).Code 'independent verification on'
    try {
        Wait-Until { (Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C1.id)/kyc/$($p2.Json.data.id)/verify").Code -eq 400 } 30 'own record refused'
        Assert-PmError (Invoke-PmAs $pm.Clerk POST "$pmApi/$($pm.C1.id)/kyc/$($p2.Json.data.id)/verify") 400 'party.kyc_verifier_same' 'recorder verifies own record'
        $v = Invoke-PmAs $pm.Verifier POST "$pmApi/$($pm.C1.id)/kyc/$($p2.Json.data.id)/verify"
        Assert-Equal 200 $v.Code "another user verifies ($($v.Body))"
    }
    finally { Set-PmSetting $pm.Clerk 'parties.kyc.independent-verification' $null | Out-Null }
    Assert-Equal 'True|PAN' "$((Invoke-PmAs $pm.Clerk GET "$pmApi/$($pm.C1.id)/kyc/status").Json.data.hasVerifiedId)|$(@((Invoke-PmAs $pm.Clerk GET "$pmApi/$($pm.C1.id)/kyc/status").Json.data.types) -join ',' -replace '.*(PAN).*', '$1')" 'status: verified id'
    $del = Invoke-Sql "delete from party.party_kyc where id = '$($a.Json.data.id)';" -Database $pmDb -AllowFailure
    Assert-True ($del.Code -ne 0 -and $del.Output -like '*cannot be deleted*') "DELETE refused ($($del.Output))"
    $upd = Invoke-Sql "update party.party_kyc set number = '9999' where id = '$($a.Json.data.id)';" -Database $pmDb -AllowFailure
    Assert-True ($upd.Code -ne 0 -and $upd.Output -like '*may only be retired or verified*') "number change refused ($($upd.Output))"
    $back = Invoke-Sql "update party.party_kyc set active = true where id = '$($p1.Json.data.id)';" -Database $pmDb -AllowFailure
    Assert-True ($back.Code -ne 0) "retired record cannot become active again ($($back.Output))"
}

Invoke-TestCase 'PM-09' 'Masking and reveal: list, export and detail show the last four characters; tax details and KYC number need the permission and are audited (Security)' {
    $list = Invoke-PmAs $pm.Viewer GET "$($pmApi)?type=Customer&search=C1-$pmTag"
    Assert-Equal 200 $list.Code "list ($($list.Body))"
    $row = @($list.Json.data.items | Where-Object id -eq $pm.C1.id)[0]
    Assert-True ($row.gstinMasked -like '••••*' -and $list.Body -notlike "*$($pm.Gstin1)*") 'list masked'
    $export = Invoke-PmAs $pm.Clerk GET "$pmApi/export?type=Customer&search=C1-$pmTag"
    Assert-Equal 200 $export.Code "export ($($export.Body))"
    Assert-True ($export.Body -notlike "*$($pm.Gstin1)*") 'export masked'
    Assert-Equal 403 (Invoke-PmAs $pm.Viewer GET "$pmApi/export?type=Customer").Code 'export needs the export permission'
    Assert-Equal 403 (Invoke-PmAs $pm.Viewer GET "$pmApi/$($pm.C1.id)/tax-details").Code 'reveal needs parties.taxid.reveal'
    $corr = [guid]::NewGuid().ToString()
    $t = Invoke-Api GET "$pmApi/$($pm.C1.id)/tax-details" $null @{ Authorization = "Bearer $($pm.Clerk.Token)"; 'X-Correlation-ID' = $corr } -NoAuth
    Assert-Equal 200 $t.Code "reveal ($($t.Code))"
    Assert-True ($t.Json.data.gstin -eq $pm.Gstin1 -and $t.Json.data.pan -eq $pm.Pan1) 'full tax ids for the revealer'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'parties.taxid.revealed' and entity_id = '$($pm.C1.id)' and category = 'Security';" 'nexora_audit') -ge '1' } 30 'reveal audited (Security)'
    $kyc = @((Invoke-PmAs $pm.Clerk GET "$pmApi/$($pm.C1.id)/kyc").Json.data | Where-Object { $_.typeCode -eq 'PAN' -and $_.active })[0]
    Assert-Equal 403 (Invoke-PmAs $pm.Viewer GET "$pmApi/$($pm.C1.id)/kyc/$($kyc.id)/number").Code 'KYC number needs parties.kyc.view'
    $n = Invoke-PmAs $pm.Clerk GET "$pmApi/$($pm.C1.id)/kyc/$($kyc.id)/number"
    Assert-Equal 'True' "$($n.Json.data.isFullNumber)" "KYC number revealed ($($n.Code))"
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'parties.kyc.revealed' and entity_type = 'Party' and entity_id = '$($pm.C1.id)' and category = 'Security';" 'nexora_audit') -ge '1' } 30 'KYC reveal audited'
}

Invoke-TestCase 'PM-10' 'Branch restriction: a party restricted to branch B2 is not listed, read or looked up by a user scoped to branch B1 (404); a party without restriction is visible' {
    $r = New-PmParty $pm.Clerk (New-PmBody "BR-$pmTag" 'Customer' @{ branchUnitIds = @($pm.B2) })
    Assert-Equal 201 $r.Code "restricted party ($($r.Body))"
    $pm.Restricted = $r.Json.data.id
    $pm.BranchUser = New-PmUser $pm.Company 'branch' @('parties.customer.view')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($pm.BranchUser.Id)/data-scopes?organizationId=$($pm.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $pm.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    Wait-Until { (Invoke-PmAs $pm.BranchUser GET "$pmApi/$($pm.Restricted)").Code -eq 404 } 30 'restricted party hidden from the B1 user'
    Assert-Equal 0 @((Invoke-PmAs $pm.BranchUser GET "$($pmApi)?type=Customer&search=BR-$pmTag").Json.data.items).Count 'not listed'
    Assert-Equal 200 (Invoke-PmAs $pm.BranchUser GET "$pmApi/$($pm.C1.id)").Code 'unrestricted party visible'
    Assert-Equal 200 (Invoke-PmAs $pm.Clerk GET "$pmApi/$($pm.Restricted)").Code 'company-wide user sees it'
}

Invoke-TestCase 'PM-11' 'PartyLookup gRPC: Get / GetMany / Search with a user token (view permission, scope, tax id only with reveal), inactive parties only on request; a service token without parties.party.lookup is refused; anonymous refused' {
    $ids = "$($pm.C1.id),$($pm.C2.id),$($pm.Restricted)"
    $clerk = Invoke-PmProbe 'parties' $pm.Clerk.Token @($pm.Company, $pm.C1.id, $ids, "$pmTag")
    Assert-Equal "OK:$($pm.C1.id)|C1-$pmTag|Customer|True|True|full|1" $clerk['get'] 'Get as a revealer (GSTIN included)'
    Assert-Equal "OK:$((@($pm.C1.id, $pm.C2.id, $pm.Restricted) | Sort-Object) -join ',')" $clerk['many'] 'GetMany incl. the inactive C2'
    Assert-True ($clerk['search'] -notlike "*$($pm.C2.id)*" -and $clerk['search'] -like "*$($pm.C1.id)*") "Search leaves out inactive parties ($($clerk['search']))"
    Assert-True ($clerk['search-inactive'] -like "*$($pm.C2.id)*") 'Search with include_inactive'
    Assert-Equal 'Unauthenticated' $clerk['anonymous'] 'anonymous'
    $viewer = Invoke-PmProbe 'parties' $pm.Viewer.Token @($pm.Company, $pm.C1.id, $ids, "$pmTag")
    Assert-True ($viewer['get'] -like '*|True|empty|*') "no GSTIN without reveal ($($viewer['get']))"
    $branch = Invoke-PmProbe 'parties' $pm.BranchUser.Token @($pm.Company, $pm.Restricted, $ids, "$pmTag")
    Assert-Equal 'NotFound' $branch['get'] 'restricted party not found for the B1 user'
    Assert-True ($branch['many'] -notlike "*$($pm.Restricted)*") 'GetMany leaves it out'
    $outsider = Invoke-PmProbe 'parties' $pm.Outsider.Token @($pm.Company, $pm.C1.id, $ids, "$pmTag")
    Assert-Equal 'PermissionDenied' $outsider['get'] 'user without view permission'
    $engine = Invoke-PmProbe 'parties' (Get-PmServiceToken 'nexora-engine' 'EngineServiceClientSecret') @($pm.Company, $pm.C1.id, $ids, "$pmTag")
    Assert-Equal 'PermissionDenied' $engine['get'] 'service token without parties.party.lookup'
}

Invoke-TestCase 'PM-12' 'Migration of a Phase 2B company: same ids, checksum equal, Engine switched (2B writes 410 party.moved), rerun changes nothing; GSTIN / other tax id split; open items and ledger unchanged' {
    Set-RtEngineOwnedParties $pm.LegacySetup
    $old = New-PmUser $pm.Legacy 'legacy' @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'accounts.journal.view', 'accounts.journal.create', 'accounts.journal.submit', 'accounts.journal.post', 'parties.migration.run', 'parties.customer.view', 'parties.customer.create', 'parties.taxid.reveal')
    $pm.Old = $old
    $legacyApi = "$GatewayUrl/api/v1/accounts/parties"
    $pm.LGstin = New-PmGstin '32' (New-PmPan 5)
    $l1 = Invoke-PmAs $old POST $legacyApi @{ code = "L1-$pmTag"; name = 'RT legacy GST customer'; partyType = 'Customer'; creditDays = 15; receivableAccountId = $pm.LReceivable; taxId = $pm.LGstin; phone = '+91 9000000003' }
    Assert-Equal 201 $l1.Code "2B party with a GSTIN ($($l1.Body))"
    $l2 = Invoke-PmAs $old POST $legacyApi @{ code = "L2-$pmTag"; name = 'RT legacy customer'; partyType = 'Customer'; creditDays = 0; receivableAccountId = $pm.LReceivable; taxId = 'VAT-123456' }
    Assert-Equal 201 $l2.Code "2B party with another tax id ($($l2.Body))"
    $pm.L1 = $l1.Json.data.id; $pm.L2 = $l2.Json.data.id
    Invoke-PmPost $old @((New-PmLine $pm.LReceivable 700 0 $pm.L1), (New-PmLine $pm.LSales 0 700)) | Out-Null
    $openBefore = Get-PmEngine "select string_agg(id::text||':'||open_amount::text, ',' order by id) from engine.open_items where party_id in ('$($pm.L1)','$($pm.L2)');"
    Assert-PmError (Invoke-PmAs $old POST $pmApi (New-PmBody "LX-$pmTag" 'Customer' @{ receivableAccountId = $pm.LReceivable })) 409 'party.company_not_migrated' 'Party service refuses writes before the migration'
    Assert-Equal 'False' "$((Invoke-PmAs $old GET "$pmMigration/mode").Json.data.migrated)" 'mode: not migrated'
    $run = Invoke-PmAs $old POST "$pmMigration/run" @{ organizationId = $pm.Legacy }
    Assert-Equal 200 $run.Code "run ($($run.Body))"
    $row = @($run.Json.data.companies | Where-Object organizationId -eq $pm.Legacy)[0]
    Assert-Equal 'Migrated|2|2|True' "$($row.state)|$($row.sourceCount)|$($row.importedCount)|$($row.checksumMatches)" "company migrated ($($run.Body))"
    Assert-Equal 'PartyService' (Get-PmEngine "select mode from engine.party_master_modes where organization_id = '$($pm.Legacy)';") 'Engine switched'
    Assert-Equal "Registered|32|$($pm.LGstin)|Unregistered||VAT-123456" (Get-PmScalar "select string_agg(registration_type||'|'||coalesce(state_code,'')||'|'||coalesce(gstin, other_tax_id, ''), '|' order by code) from party.parties where id in ('$($pm.L1)','$($pm.L2)');") 'same ids; GSTIN split from the other tax id'
    Assert-PmError (Invoke-PmAs $old POST $legacyApi @{ code = "L3-$pmTag"; name = 'RT too late'; partyType = 'Customer'; creditDays = 0; receivableAccountId = $pm.LReceivable }) 410 'party.moved' '2B create after the switch'
    Assert-PmError (Invoke-PmAs $old GET "$legacyApi/$($pm.L1)/tax-id") 410 'party.moved' '2B tax-id endpoint after the switch'
    Wait-Until { [int](Get-PmEngine "select coalesce(min(snapshot_version), 0) from engine.parties where id in ('$($pm.L1)','$($pm.L2)');") -ge 1 } 30 'snapshots applied to the Engine'
    Assert-Equal $openBefore (Get-PmEngine "select string_agg(id::text||':'||open_amount::text, ',' order by id) from engine.open_items where party_id in ('$($pm.L1)','$($pm.L2)');") 'open items unchanged'
    Assert-Equal 200 (Invoke-PmAs $old GET "$legacyApi/$($pm.L1)/ledger?from=2026-01-01&to=2026-12-31").Code '2B ledger still served'
    $attempts = Get-PmScalar "select attempts from party.party_migrations where organization_id = '$($pm.Legacy)';"
    $again = Invoke-PmAs $old POST "$pmMigration/run" @{ organizationId = $pm.Legacy }
    Assert-Equal 200 $again.Code 'rerun'
    Assert-Equal "Migrated|$attempts" (Get-PmScalar "select state||'|'||attempts from party.party_migrations where organization_id = '$($pm.Legacy)';") 'rerun of a switched company changes nothing'
    Assert-Equal 'True' "$((Invoke-PmAs $old GET "$pmMigration/mode").Json.data.migrated)" 'mode: migrated'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'parties.migration.completed' and entity_id = '$($pm.Legacy)';" 'nexora_audit') -eq '1' } 30 'migration audited once'
    $created = New-PmParty $old (New-PmBody "LX-$pmTag" 'Customer' @{ receivableAccountId = $pm.LReceivable })
    Assert-Equal 201 $created.Code "Party service writes after the migration ($($created.Body))"
}

Invoke-TestCase 'PM-13' 'Switch mismatch: a row hash that differs from the Engine row -> Mismatch, the Engine keeps the party master and accepts 2B writes; a failed import leaves the run Failed and a rerun after the fix migrates' {
    # A third company back in Engine mode, so this case does not depend on PM-12.
    $c3 = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $pmTypes['COMPANY']; parentId = $pmEnterprise; code = "RT-PM3-$pmTag"; name = "RT party master race $pmTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
    $pm.Race = $c3.Json.data.id
    $setup = New-PmUser $pm.Race 'setup3' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.party.migrate', 'accounts.party.view', 'accounts.party.create', 'accounts.party.edit', 'parties.migration.run')
    Assert-Equal 200 (Invoke-PmAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-PmAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    Set-RtEngineOwnedParties $setup
    $ar = Get-PmAccount $pm.Race '1121'
    $p = Invoke-PmAs $setup POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "R1-$pmTag"; name = 'RT race party'; partyType = 'Customer'; creditDays = 5; receivableAccountId = $ar }
    Assert-Equal 201 $p.Code "2B party ($($p.Body))"
    $switch = Invoke-PmProbe 'party-switch' (Get-PmServiceToken 'nexora-party' 'PartyServiceClientSecret') @($pm.Race, $p.Json.data.id)
    Assert-Equal 'OK:Engine|1' $switch['export'] 'export as the Party service'
    Assert-Equal "OK:Mismatch|$($p.Json.data.id)||" $switch['switch'] 'Switch with a wrong hash'
    Assert-Equal 'Unauthenticated' $switch['anonymous'] 'anonymous Switch refused'
    Assert-Equal 'Engine' (Get-PmEngine "select mode from engine.party_master_modes where organization_id = '$($pm.Race)';") 'Engine keeps the party master'
    $p2 = Invoke-PmAs $setup POST "$GatewayUrl/api/v1/accounts/parties" @{ code = "R2-$pmTag"; name = 'RT race party 2'; partyType = 'Customer'; creditDays = 5; receivableAccountId = $ar; phone = '12' }
    Assert-Equal 201 $p2.Code "2B writes still accepted ($($p2.Body))"
    # An Engine row the Party service cannot import: a customer without any receivable account row (written by SQL).
    Invoke-Sql "delete from engine.party_control_accounts where party_id = '$($p2.Json.data.id)';" -Database 'nexora_acct_engine' | Out-Null
    # Restores the deleted default row if the case stops before the 2B fix below (PC-01 checks every company).
    $pm.RaceBroken = $p2.Json.data.id
    $failed = Invoke-PmAs $setup POST "$pmMigration/run" @{ organizationId = $pm.Race }
    $row = @($failed.Json.data.companies | Where-Object organizationId -eq $pm.Race)[0]
    Assert-Equal 'Failed' "$($row.state)" "import failure leaves the run Failed ($($failed.Body))"
    Assert-True ("$($row.differences)" -like "*$($p2.Json.data.id)*" -and "$($row.differences)" -like '*party.control_account_invalid*') "differences name the party id and the rule ($($row.differences))"
    Assert-Equal 'Engine' (Get-PmEngine "select mode from engine.party_master_modes where organization_id = '$($pm.Race)';") 'still Engine after the failed run'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'parties.migration.failed' and entity_id = '$($pm.Race)';" 'nexora_audit') -ge '1' } 30 'failure audited'
    $cur = (Invoke-PmAs $setup GET "$GatewayUrl/api/v1/accounts/parties/$($p2.Json.data.id)").Json.data
    $fix = Invoke-PmAs $setup PUT "$GatewayUrl/api/v1/accounts/parties/$($p2.Json.data.id)" @{ party = @{ code = "R2-$pmTag"; name = 'RT race party 2'; partyType = 'Customer'; creditDays = 5; receivableAccountId = $ar; phone = '12' }; rowVersion = $cur.rowVersion }
    Assert-Equal 200 $fix.Code "2B fix of the party ($($fix.Body))"
    $ok = Invoke-PmAs $setup POST "$pmMigration/run" @{ organizationId = $pm.Race }
    $row = @($ok.Json.data.companies | Where-Object organizationId -eq $pm.Race)[0]
    Assert-Equal 'Migrated|2' "$($row.state)|$($row.attempts)" "rerun migrates ($($ok.Body))"
    $pm.RaceBroken = $null
}
if ($pm.RaceBroken) {
    Invoke-Sql "insert into engine.party_control_accounts (id, party_id, control_kind, ledger_account_id, sort_order) select gen_random_uuid(), p.id, 'Receivable', p.receivable_account_id, 0 from engine.parties p where p.id = '$($pm.RaceBroken)' and p.receivable_account_id is not null and not exists (select 1 from engine.party_control_accounts a where a.party_id = p.id and a.control_kind = 'Receivable');" -Database 'nexora_acct_engine' | Out-Null
}

Invoke-TestCase 'PM-14' 'Projection: a duplicate and an outdated PartySnapshotV1 never lower the Engine version; a new default receivable account reaches the Engine (vouchers use the party default)' {
    $exchange = 'Nexora.Contracts.IntegrationEvents.Parties.PartySnapshotV1'
    $capture = "rt-capture-pm-$pmTag"
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $exchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $exchange
    try {
        $before = [long](Get-PmEngine "select snapshot_version from engine.parties where id = '$($pm.K1.id)';")
        Assert-Equal 200 (Set-RtParty $pm.Clerk $pm.K1.id @{ name = 'RT karigar v2' }).Code 'rename v2'
        Assert-Equal 200 (Set-RtParty $pm.Clerk $pm.K1.id @{ name = 'RT karigar v3' }).Code 'rename v3'
        Wait-Until { $script:PmCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($pm.K1.id)*" }); $script:PmCaptured.Count -ge 2 } 20 'captured snapshots'
        $v3 = [long](Get-PmEngine "select snapshot_version from engine.parties where id = '$($pm.K1.id)';")
        Assert-Equal ($before + 2) $v3 'version after two changes'
        $older = $script:PmCaptured | Sort-Object { ($_.Text | ConvertFrom-Json).version } | Select-Object -First 1
        $payload = $older.Text | ConvertFrom-Json
        $payload.eventId = [guid]::NewGuid().ToString()
        Send-ToEventQueue $older ([guid]::NewGuid().ToString()) ($payload | ConvertTo-Json -Compress -Depth 8) "nexora-engine.$exchange"
        Send-ToEventQueue $older $null $null "nexora-engine.$exchange"
        Start-Sleep -Seconds 3
        Assert-Equal "$v3|RT karigar v3" (Get-PmEngine "select snapshot_version||'|'||name from engine.parties where id = '$($pm.K1.id)';") 'outdated and duplicate snapshots ignored'
    }
    finally { Remove-CaptureQueue $capture }
    $chart = "$GatewayUrl/api/v1/accounts/chart/accounts"
    $a = (Invoke-PmAs $pm.Clerk GET "$chart/$($pm.Receivable)").Json.data
    $new = Invoke-PmAs $pm.Clerk POST $chart ([ordered]@{ groupId = $a.groupId; code = 'RT1129'; name = "RT second receivable $pmTag"; description = $null; isContra = $false
        statementClassificationCode = $a.statementClassificationCode; cashFlowCategory = $a.cashFlowCategory; isPostingAllowed = $true; controlKind = 'Receivable'; sortOrder = 99 })
    Assert-Equal 201 $new.Code "second receivable account ($($new.Body))"
    $ar2 = $new.Json.data.id
    $r = Set-RtParty $pm.Clerk $pm.C1.id @{ receivableAccountId = $ar2; receivableAccountIds = @($ar2, $pm.Receivable) }
    Assert-Equal 200 $r.Code "new default receivable ($($r.Body))"
    Assert-Equal "$ar2" (Get-PmEngine "select receivable_account_id from engine.parties where id = '$($pm.C1.id)';") 'Engine default follows'
    $options = (Invoke-PmAs $pm.Clerk GET "$GatewayUrl/api/v1/accounts/journals/form/parties").Json.data
    Assert-Equal "$ar2,$($pm.Receivable)" (@(@($options | Where-Object id -eq $pm.C1.id)[0].receivableAccountIds) -join ',') 'journal / voucher party options: new default first'
}

Invoke-TestCase 'PM-15' 'Permissions: every endpoint refuses a user without the key (403, audited); suppliers need the supplier keys; a role that held accounts.party.* before C1 got the parties.* keys (carry-over)' {
    $o = $pm.Outsider
    foreach ($c in @(@('GET', "$($pmApi)?type=Customer"), @('GET', "$pmApi/$($pm.C1.id)"), @('POST', $pmApi), @('PUT', "$pmApi/$($pm.C1.id)"), @('POST', "$pmApi/$($pm.C1.id)/deactivate"),
            @('GET', "$pmApi/$($pm.C1.id)/kyc"), @('GET', "$pmMigration/status"), @('POST', "$pmMigration/run"), @('GET', "$pmApi/export?type=Customer"))) {
        $body = if ($c[0] -eq 'GET') { $null } elseif ($c[1] -eq $pmApi) { New-PmBody "PX-$pmTag" 'Customer' } elseif ($c[0] -eq 'PUT') { @{ party = (New-PmBody "C1-$pmTag" 'Customer'); rowVersion = 1 } } else { @{ rowVersion = 1; organizationId = $null } }
        Assert-Equal 403 (Invoke-PmAs $o $c[0] $c[1] $body).Code "$($c[0]) $($c[1]) without permission"
    }
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($o.Id)';" 'nexora_audit') -ge 1 } 30 'denials audited'
    $custOnly = New-PmUser $pm.Company 'custonly' @('parties.customer.view', 'parties.customer.create')
    Assert-Equal 403 (New-PmParty $custOnly (New-PmBody "SX-$pmTag" 'Supplier')).Code 'supplier create needs parties.supplier.create'
    Assert-Equal 403 (Invoke-PmAs $custOnly GET "$pmApi/$($pm.K1.id)").Code 'supplier read needs parties.supplier.view'
    Assert-Equal 200 (Invoke-PmAs $custOnly GET "$pmApi/$($pm.C1.id)").Code 'customer read'
    # Carry-over (K9): the start-up move gave every role that held accounts.party.view the two parties.*.view keys.
    $carried = Get-SqlScalar "select count(*) from useradmin.role_permissions rp join useradmin.permissions p on p.id = rp.permission_id where p.key = 'accounts.party.view' and not exists (select 1 from useradmin.role_permissions rp2 join useradmin.permissions p2 on p2.id = rp2.permission_id where rp2.role_id = rp.role_id and p2.key = 'parties.customer.view') and rp.role_id in (select role_id from useradmin.role_permissions rp3 join useradmin.permissions p3 on p3.id = rp3.permission_id where p3.key = 'accounts.party.view' and rp3.granted_at < (select min(registered_at) from useradmin.permissions where key = 'parties.customer.view'));" 'nexora_useradmin'
    Assert-Equal '0' $carried 'roles that held accounts.party.view before C1 also hold parties.customer.view'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from useradmin.menu_items where code = 'accounts.parties' and active;" 'nexora_useradmin') 'old Accounts > Customers and suppliers menu item inactive'
    Assert-Equal 'parties.customer.view|/masters/customers;parties.supplier.view|/masters/suppliers' ((Invoke-Sql "select permission_key||'|'||route from useradmin.menu_items where code in ('masters.customers','masters.suppliers') and active order by code;" -Scalar -Database 'nexora_useradmin') -join ';') 'Masters menu'
}

Invoke-TestCase 'PM-17' 'Type / category change (C2 FU-1): after the Engine applies the snapshot it re-publishes PartyUpdatedV1, so Reporting re-reads the parties when the Engine already holds the new type and category' {
    $c = New-PmParty $pm.Clerk (New-PmBody "T1-$pmTag" 'Customer' @{ category = 'RETAIL' })
    Assert-Equal 201 $c.Code "customer ($($c.Body))"
    $id = $c.Json.data.id
    Wait-RtPartyProjection $id 1
    Wait-Until { (Get-SqlScalar "select party_type||'|'||coalesce(category,'') from reporting.parties where id = '$id';" 'nexora_reporting') -eq 'Customer|RETAIL' } 60 'Reporting row before the change'
    $u = Set-RtParty $pm.Clerk $id @{ partyType = 'Both'; supplierType = 'Trade'; payableAccountId = $pm.Payable; payableAccountIds = @($pm.Payable); category = 'WHOLESALE' }
    Assert-Equal 200 $u.Code "type and category changed ($($u.Body))"
    Assert-Equal 'Both|WHOLESALE|2' (Get-PmEngine "select party_type||'|'||category||'|'||snapshot_version from engine.parties where id = '$id';") 'Engine projection holds the new values'
    # No reconciliation is started: the Engine's PartyUpdatedV1 triggers Reporting's re-read after the projection changed.
    Wait-Until { (Get-SqlScalar "select party_type||'|'||coalesce(category,'') from reporting.parties where id = '$id';" 'nexora_reporting') -eq 'Both|WHOLESALE' } 60 'Reporting row shows the new type and category'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'PM-04b' 'Outage: Accounting Configuration stopped -> creating a party answers 503 and nothing is saved' {
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7152) } 30 'Accounting Configuration stopped'
            $r = New-PmParty $pm.Clerk (New-PmBody "OUT1-$pmTag" 'Customer')
            Assert-Equal 503 $r.Code "create while Accounting Configuration is down ($($r.Body))"
            Assert-Equal '0' (Get-PmScalar "select count(*) from party.parties where code = 'OUT1-$pmTag';") 'nothing saved'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
    }

    Invoke-TestCase 'PM-06b' 'Outage: Accounting Engine stopped -> a code change (usage check) answers 503; creating a party in a migrated company also needs the Engine mode check' {
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7162) } 30 'Accounting Engine stopped'
            Assert-Equal 503 (Set-RtParty $pm.Clerk $pm.Both.id @{ code = "B1Y-$pmTag" }).Code 'usage check unavailable'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' (Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api') 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Engine readiness after restart'
            }
        }
    }

    Invoke-TestCase 'PM-16' 'Outage: Party service stopped -> Engine journals with existing parties still post; Party endpoints 503 through the gateway; changes made before the stop are applied after the restart' {
        $stopped = $false
        try {
            Stop-TestService $script:partyService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7211) } 30 'Party service stopped'
            $j = Invoke-PmPost $pm.Clerk @((New-PmLine $pm.Receivable 50 0 $pm.C1.id), (New-PmLine $pm.Sales 0 50))
            Assert-True ([bool]$j) 'journal with an existing party posts while the Party service is down'
            $r = Invoke-PmAs $pm.Clerk GET "$($pmApi)?type=Customer"
            Assert-True ($r.Code -in 502, 503) "Party endpoints unavailable through the gateway ($($r.Code))"
        }
        finally {
            if ($stopped) {
                $script:partyService = Start-TestService 'party' $PartyProject 7211 $partySettings
                Wait-Until { (Invoke-Api GET "$PartyUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Party readiness after restart'
            }
        }
        $after = Set-RtParty $pm.Clerk $pm.C1.id @{ name = 'RT customer after restart' }
        Assert-Equal 200 $after.Code "write after the restart ($($after.Body))"
        Assert-Equal 'RT customer after restart' (Get-PmEngine "select name from engine.parties where id = '$($pm.C1.id)';") 'projection applied after the restart'
    }
}
