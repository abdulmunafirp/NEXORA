<#
.SYNOPSIS
    GST configuration runtime tests (Phase 4, Sprint 17 C2). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    TX-00..TX-13 (TaxConfiguration.md, Phase4_C2_Task_Plan.md s5; TX-13 Phase4_C3_Task_Plan.md V12): schema, constraints, guard trigger and catalogues; GST
    states seeded idempotently; registrations (GSTIN check character, active state, unit of the company, overlap,
    duplicate GSTIN, nearest-ancestor resolution); the GST template; dated rate versions (in-effect versions fixed by the
    application and the database); place of supply (CGST + SGST / UTGST or IGST, overseas, walk-in); composition
    sellers; document and line rounding; exempt / nil codes; the client invoice of 178315.20 at GST3; permissions,
    masking and the audited reveal; outages (Accounting Configuration stopped, Redis stopped).
    TX-12 stops services and runs only with -IncludeOutageTests.

    Each run creates its own company with four branches: B1 (own registration, Karnataka 29), B2 (none: uses the
    company's Kerala 32), B3 (own registration, Chandigarh 04, a UTGST territory) and B4 (composition, Kerala 32).
    GSTINs are generated with a valid check character per run and never printed; passwords stay in variables.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$txTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$tx = @{}
$txDb = 'nexora_acct_config'
$txApi = "$GatewayUrl/api/v1/accounts/tax"
$txConfigure = @('accounts.tax.view', 'accounts.tax.configure', 'config.setting.view', 'config.setting.configure')

function Get-TxScalar([string] $Sql) { Get-SqlScalar $Sql $txDb }

function New-TxUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$txTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($tx.Company); defaultOrganizationId = $tx.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_TX_$($txTag)_$Name".ToUpper(); name = "RT tax $txTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $tx.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-TxAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-TxError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

# A GSTIN with a valid check character: state, a run-unique PAN, entity 1, Z, check character (GstinValidator).
function New-TxGstin([string] $State, [int] $N) {
    $letters = ($txTag.ToUpper() -replace '[^A-Z]', '') + 'QWERTYXZ'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (2000 + $N * 13))T"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function New-TxRegistration([string] $Unit, [string] $Gstin, [string] $Type = 'Regular', [string] $From = '2017-07-01', $To = $null) {
    Invoke-TxAs $tx.Config POST "$txApi/registrations" @{ unitId = $Unit; gstin = $Gstin; registrationType = $Type; legalName = "RT tax $txTag legal"; tradeName = $null; effectiveFrom = $From; effectiveTo = $To }
}

function Get-TxCode([string] $Code) { @((Invoke-TxAs $tx.Config GET "$txApi/codes").Json.data | Where-Object code -eq $Code)[0] }

# Runs resolve-preview; $Lines are hashtables (hsnCode or taxCodeId, taxableAmount).
function Invoke-TxPreview([string] $Unit, [string] $Date, [object[]] $Lines, $State = $null, $Type = $null, [string] $Direction = 'Outward', $User = $tx.Config) {
    $n = 0
    $body = @{ sellerUnitId = $Unit; documentDate = $Date; direction = $Direction; counterpartyStateCode = $State; counterpartyRegistrationType = $Type
        lines = @($Lines | ForEach-Object { $n++; @{ lineRef = "$n"; taxCodeId = $_.taxCodeId; hsnCode = $_.hsnCode; taxableAmount = $_.taxableAmount } }) }
    Invoke-TxAs $User POST "$txApi/resolve-preview" $body
}

# A number as invariant text without trailing zeros (30.00 -> 30, 1.50000 -> 1.5).
function Format-TxNumber($Value) { ([decimal]$Value).ToString('0.####', [Globalization.CultureInfo]::InvariantCulture) }

# "CGST 1.5 15;SGST 1.5 15" from the document groups.
function Format-TxComponents($Resolution) {
    @($Resolution.groups | ForEach-Object { $_.components } | Group-Object component | ForEach-Object {
        $sum = ($_.Group | ForEach-Object { [decimal]$_.amount } | Measure-Object -Sum).Sum
        "$($_.Name) $(Format-TxNumber $_.Group[0].ratePercent) $(Format-TxNumber $sum)"
    }) -join ';'
}

function Get-TxSummary($Response) {
    $d = $Response.Json.data
    "$($d.interState)|$(Format-TxComponents $d)|$(Format-TxNumber $d.taxAmount)|$($d.registration.stateCode)"
}

# Runs the GrpcProbe 'tax' command and returns the result lines as a hashtable.
function Invoke-TxProbe([string] $Token, [string] $Unit, [string] $Date, [string] $Lines, [string] $State = '-', [string] $Type = '-', [string] $Direction = 'Outward', [string] $Organization = $tx.Company) {
    $tokenFile = Join-Path $env:TEMP "nexora-rt-tx-$([guid]::NewGuid().ToString('N')).txt"
    Set-Content -Path $tokenFile -Value $Token -NoNewline
    try {
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- tax $tokenFile $Organization $Unit $Date $Lines $State $Type $Direction 2>&1 | Out-String
    } finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
    $result = @{}
    foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z-]+)=(.*)$') { $result[$Matches[1]] = $Matches[2] } }
    $result
}

# The company has no general.time-zone, so its business date is the UTC date (T1); the local date differs around midnight.
$txToday = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd')
$txFuture = (Get-Date).ToUniversalTime().AddDays(30).ToString('yyyy-MM-dd')

# ---- Set-up --------------------------------------------------------------------------------------------------------
$txTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $txTypes[$t.code] = $t.id }
$txEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$txCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $txTypes['COMPANY']; parentId = $txEnterprise; code = "RT-TX-$txTag"; name = "RT tax $txTag"; baseCurrencyCode = 'INR' } | ConvertTo-Json -Compress)
$tx.Company = $txCreated.Json.data.id
foreach ($b in 'B1', 'B2', 'B3', 'B4') {
    $tx[$b] = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $txTypes['BRANCH']; parentId = $tx.Company; code = "RT-TX-$txTag-$b"; name = "RT tax branch $b" } | ConvertTo-Json -Compress)).Json.data.id
}

Write-Host "`n[TX] GST configuration (Accounting Configuration)" -ForegroundColor Cyan

Invoke-TestCase 'TX-00' 'Set-up and schema: tables, overlap exclusion, case-insensitive code index and rate guard trigger; accounts.tax.* permissions and tax.rounding.level registered; company with four branches; users' {
    Assert-True ([bool]$tx.Company -and [bool]$tx.B1 -and [bool]$tx.B4) "company and branches created ($($txCreated.Body))"
    Assert-Equal 200 (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code 'Accounting Configuration readiness'
    Assert-Equal 'hsn_codes,tax_codes,tax_rate_versions,tax_registrations' `
        ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'acctcfg' and table_name in ('hsn_codes','tax_codes','tax_rate_versions','tax_registrations') order by table_name;" -Scalar -Database $txDb) -join ',') 'tax tables'
    Assert-Equal '1|1|1' (Get-TxScalar "select (select count(*) from pg_constraint where conname = 'ex_tax_registrations_no_overlap' and contype = 'x')||'|'||(select count(*) from pg_indexes where schemaname = 'acctcfg' and indexname = 'ux_tax_codes_code_ci')||'|'||(select count(*) from pg_trigger where tgname = 'tax_rate_versions_guard');") 'exclusion constraint, index, trigger'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from useradmin.permissions where key like 'accounts.tax.%' and owner_service = 'nexora-acctcfg' and active;" 'nexora_useradmin') -eq 'accounts.tax.configure,accounts.tax.resolve,accounts.tax.view' } 60 'three accounts.tax.* permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where key = 'tax.rounding.level' and active;" 'nexora_config') -eq '1' } 60 'tax.rounding.level registered'
    Wait-Until { (Get-TxScalar "select count(*) from acctcfg.organizations where id in ('$($tx.Company)','$($tx.B1)','$($tx.B2)','$($tx.B3)','$($tx.B4)');") -eq '5' } 60 'units known to Accounting Configuration'
    $tx.Config = New-TxUser 'config' $txConfigure
    $tx.Viewer = New-TxUser 'viewer' @('accounts.tax.view')
    $tx.Outsider = New-TxUser 'outsider' @('accounts.journal.view')
    $units = @((Invoke-TxAs $tx.Viewer GET "$txApi/units").Json.data)
    Assert-Equal "5|$($tx.Company)|True" "$($units.Count)|$($units[0].id)|$($units[0].isCompany)" 'units endpoint: the company first, then its branches'
}

Invoke-TestCase 'TX-01' 'GST states: seeded from the file (inactive codes kept); 04, 26, 35 and 38 are UTGST territories, 32 and 29 SGST states; 28 inactive' {
    Assert-True ([int](Get-TxScalar "select count(*) from acctcfg.tax_regions where country_code = 'IN' and active;") -ge 36) 'at least 36 active states and territories'
    Assert-Equal 'UTGST,UTGST,UTGST,UTGST' (Get-TxScalar "select string_agg(intra_state_component, ',' order by code) from acctcfg.tax_regions where country_code = 'IN' and code in ('04','26','35','38');") 'UTGST territories'
    Assert-Equal 'SGST,SGST' (Get-TxScalar "select string_agg(intra_state_component, ',' order by code) from acctcfg.tax_regions where country_code = 'IN' and code in ('29','32');") 'SGST states'
    Assert-Equal 'f' (Get-TxScalar "select active from acctcfg.tax_regions where country_code = 'IN' and code = '28';") 'Andhra Pradesh before 2018 inactive'
    $states = @((Invoke-TxAs $tx.Viewer GET "$txApi/regions").Json.data)
    Assert-Equal 'UTGST' (@($states | Where-Object code -eq '04')[0].intraStateComponent) 'regions endpoint'
    $tx.RegionsXmin = Get-TxScalar "select string_agg(xmin::text, ',' order by code) from acctcfg.tax_regions;"
}

Invoke-TestCase 'TX-02' 'Registrations: bad check character / inactive state / unit outside the company 400; overlap 409; duplicate GSTIN 409; branch without its own registration uses the company''s; no registration on the date -> tax.registration_missing' {
    $tx.Gstin32 = New-TxGstin '32' 1
    $bad = $tx.Gstin32.Substring(0, 14) + $(if ($tx.Gstin32[14] -eq 'A') { 'B' } else { 'A' })
    Assert-TxError (New-TxRegistration $tx.Company $bad) 400 'tax.gstin_invalid' 'wrong check character'
    Assert-TxError (New-TxRegistration $tx.Company (New-TxGstin '28' 6)) 400 'tax.state_inactive' 'inactive state 28'
    Assert-TxError (New-TxRegistration $txEnterprise (New-TxGstin '32' 7)) 400 'tax.unit_invalid' 'unit outside the company'
    $company = New-TxRegistration $tx.Company $tx.Gstin32
    Assert-Equal 201 $company.Code "company registration ($($company.Body))"
    $tx.CompanyReg = $company.Json.data
    Assert-Equal "32|Regular|$($tx.Gstin32.Substring(11))" "$($tx.CompanyReg.stateCode)|$($tx.CompanyReg.registrationType)|$($tx.CompanyReg.gstinMasked.Substring($tx.CompanyReg.gstinMasked.Length - 4))" 'state from the GSTIN, masked GSTIN keeps the last four'
    Assert-Equal 201 (New-TxRegistration $tx.B1 (New-TxGstin '29' 2)).Code 'B1 Karnataka'
    Assert-Equal 201 (New-TxRegistration $tx.B3 (New-TxGstin '04' 3)).Code 'B3 Chandigarh'
    Assert-Equal 201 (New-TxRegistration $tx.B4 (New-TxGstin '32' 4) 'Composition').Code 'B4 composition'
    Assert-TxError (New-TxRegistration $tx.Company (New-TxGstin '32' 5) 'Regular' '2020-01-01') 409 'tax.registration_overlap' 'second open registration of the company'
    Assert-TxError (New-TxRegistration $tx.B2 $tx.Gstin32) 409 'tax.gstin_duplicate' 'company GSTIN on B2'
    Assert-Equal 'OK:32|Regular|full' (Invoke-TxProbe $tx.Config.Token $tx.B2 $txToday 'hsn:7113=1')['registration'] 'B2 uses the company registration'
    Assert-Equal 'OK:29|Regular|full' (Invoke-TxProbe $tx.Config.Token $tx.B1 $txToday 'hsn:7113=1')['registration'] 'B1 uses its own'
    Assert-True ((Invoke-TxProbe $tx.Config.Token $tx.B2 '2017-01-01' 'hsn:7113=1')['registration'] -like 'FailedPrecondition:tax.registration_missing*') 'no registration in force on the date'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.tax.registration.created' and organization_id = '$($tx.Company)';" 'nexora_audit') -eq '4' } 30 'four creations audited'
}

Invoke-TestCase 'TX-03' 'GST template: the first apply creates 7 codes and 7 HSN / SAC codes, the second changes nothing; codes unique ignoring case; SAC code and kind rules; the viewer cannot apply it' {
    Assert-Equal 403 (Invoke-TxAs $tx.Viewer POST "$txApi/codes/apply-template").Code 'viewer refused'
    $first = Invoke-TxAs $tx.Config POST "$txApi/codes/apply-template"
    Assert-Equal '200|7|7|0|0' "$($first.Code)|$($first.Json.data.codesCreated)|$($first.Json.data.hsnCreated)|$(@($first.Json.data.codesSkipped).Count)|$(@($first.Json.data.hsnSkipped).Count)" "first apply ($($first.Body))"
    $second = Invoke-TxAs $tx.Config POST "$txApi/codes/apply-template"
    Assert-Equal '0|0|7|7' "$($second.Json.data.codesCreated)|$($second.Json.data.hsnCreated)|$(@($second.Json.data.codesSkipped).Count)|$(@($second.Json.data.hsnSkipped).Count)" 'second apply changes nothing'
    $tx.GST3 = Get-TxCode 'GST3'
    $tx.GST5 = Get-TxCode 'GST5'
    $tx.Exempt = Get-TxCode 'EXEMPT'
    $tx.Nil = Get-TxCode 'NIL'
    Assert-Equal '3|Goods|Service|1' "$(Format-TxNumber $tx.GST3.currentRate.ratePercent)|$($tx.GST3.kind)|$($tx.GST5.kind)|$(@($tx.GST3.rates).Count)" 'GST3 at 3 %, GST5 for services'
    $dup = Invoke-TxAs $tx.Config POST "$txApi/codes" @{ code = 'gst3'; name = 'Duplicate'; kind = 'Goods'; treatment = 'Taxable'; effectiveFrom = '2017-07-01'; ratePercent = 3; cessPercent = $null }
    Assert-TxError $dup 409 'tax.code_duplicate' 'gst3 in lower case'
    Assert-TxError (Invoke-TxAs $tx.Config POST "$txApi/hsn" @{ code = '998893'; kind = 'SAC'; description = 'RT service'; defaultTaxCodeId = $tx.GST3.id }) 400 'tax.hsn_kind_mismatch' 'SAC with a goods code'
    Assert-TxError (Invoke-TxAs $tx.Config POST "$txApi/hsn" @{ code = '7114'; kind = 'SAC'; description = 'RT not a SAC'; defaultTaxCodeId = $tx.GST5.id }) 400 'tax.hsn_invalid' 'SAC code not starting with 99'
    Assert-Equal 201 (Invoke-TxAs $tx.Config POST "$txApi/hsn" @{ code = '7114'; kind = 'HSN'; description = 'RT silverware'; defaultTaxCodeId = $tx.GST3.id }).Code 'HSN 7114 added'
    Assert-Equal '7' (Get-TxScalar "select count(*) from acctcfg.tax_codes where organization_id = '$($tx.Company)';") 'still seven codes'
}

Invoke-TestCase 'TX-04' 'Rate versions: the version in effect cannot change (409 by the API, refused by the database trigger); a future version can be added, changed and removed; Resolve picks the version by document date at once' {
    $inEffect = @($tx.GST3.rates)[0]
    Assert-TxError (Invoke-TxAs $tx.Config PUT "$txApi/codes/$($tx.GST3.id)/rates/$($inEffect.id)" @{ effectiveFrom = '2017-07-01'; ratePercent = 4; cessPercent = $null }) 409 'tax.rate_in_effect' 'change in-effect version'
    Assert-TxError (Invoke-TxAs $tx.Config DELETE "$txApi/codes/$($tx.GST3.id)/rates/$($inEffect.id)") 409 'tax.rate_in_effect' 'remove in-effect version'
    $sql = Invoke-Sql "update acctcfg.tax_rate_versions set rate_percent = 4 where id = '$($inEffect.id)';" -Database $txDb -AllowFailure
    Assert-True ($sql.Code -ne 0 -and $sql.Output -like '*tax.rate_in_effect*') "database trigger refuses ($($sql.Output))"
    Assert-TxError (Invoke-TxAs $tx.Config POST "$txApi/codes/$($tx.GST3.id)/rates" @{ effectiveFrom = $txToday; ratePercent = 5; cessPercent = $null }) 400 'tax.rate_backdated' 'a new version starting today'
    $added = Invoke-TxAs $tx.Config POST "$txApi/codes/$($tx.GST3.id)/rates" @{ effectiveFrom = $txFuture; ratePercent = 5; cessPercent = $null }
    Assert-Equal 200 $added.Code "future version ($($added.Body))"
    $future = @($added.Json.data.rates | Where-Object { -not $_.inEffect })[0]
    Assert-TxError (Invoke-TxAs $tx.Config POST "$txApi/codes/$($tx.GST3.id)/rates" @{ effectiveFrom = $txFuture; ratePercent = 6; cessPercent = $null }) 409 'tax.rate_duplicate' 'same date twice'
    Assert-Equal 200 (Invoke-TxAs $tx.Config PUT "$txApi/codes/$($tx.GST3.id)/rates/$($future.id)" @{ effectiveFrom = $txFuture; ratePercent = 6; cessPercent = $null }).Code 'future version changed to 6 %'
    $line = @(@{ hsnCode = '7113'; taxableAmount = 1000 })
    $dayBefore = (Get-Date).ToUniversalTime().AddDays(29).ToString('yyyy-MM-dd')
    Assert-Equal 'False|CGST 1.5 15;SGST 1.5 15|30|32' (Get-TxSummary (Invoke-TxPreview $tx.Company $dayBefore $line)) 'the day before the change: 3 %'
    Assert-Equal 'False|CGST 3 30;SGST 3 30|60|32' (Get-TxSummary (Invoke-TxPreview $tx.Company $txFuture $line)) 'from the change: 6 % (cache invalidated)'
    Assert-Equal 200 (Invoke-TxAs $tx.Config DELETE "$txApi/codes/$($tx.GST3.id)/rates/$($future.id)").Code 'future version removed'
    Assert-Equal 'False|CGST 1.5 15;SGST 1.5 15|30|32' (Get-TxSummary (Invoke-TxPreview $tx.Company $txFuture $line)) 'back to 3 %'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action in ('accounts.tax.rate.added','accounts.tax.rate.changed','accounts.tax.rate.removed') and entity_id = '$($tx.GST3.id)';" 'nexora_audit') -eq '3' } 30 'rate changes audited'
}

Invoke-TestCase 'TX-05' 'Place of supply: same state -> CGST + SGST; own state 04 (UT) -> CGST + UTGST; other state -> IGST; overseas -> IGST and export review' {
    $line = @(@{ hsnCode = '7113'; taxableAmount = 1000 })
    Assert-Equal 'False|CGST 1.5 15;SGST 1.5 15|30|32' (Get-TxSummary (Invoke-TxPreview $tx.B2 $txToday $line '32' 'Registered')) 'Kerala to Kerala'
    Assert-Equal 'False|CGST 1.5 15;UTGST 1.5 15|30|04' (Get-TxSummary (Invoke-TxPreview $tx.B3 $txToday $line '04' 'Registered')) 'Chandigarh to Chandigarh'
    Assert-Equal 'True|IGST 3 30|30|32' (Get-TxSummary (Invoke-TxPreview $tx.B2 $txToday $line '29' 'Registered')) 'Kerala to Karnataka'
    $overseas = Invoke-TxPreview $tx.B2 $txToday $line $null 'Overseas'
    Assert-Equal 'True|IGST 3 30|30|32|True' "$(Get-TxSummary $overseas)|$($overseas.Json.data.exportTreatmentReview)" 'overseas buyer'
}

Invoke-TestCase 'TX-06' 'Walk-in or unregistered buyer without a state -> intra-state in the seller''s state; an unknown state -> 422 tax.state_unknown' {
    $line = @(@{ hsnCode = '7113'; taxableAmount = 1000 })
    Assert-Equal 'False|CGST 1.5 15;SGST 1.5 15|30|29' (Get-TxSummary (Invoke-TxPreview $tx.B1 $txToday $line $null 'Consumer')) 'walk-in at B1 (Karnataka)'
    Assert-Equal 'False|CGST 1.5 15;SGST 1.5 15|30|32' (Get-TxSummary (Invoke-TxPreview $tx.B2 $txToday $line $null 'Unregistered')) 'unregistered at B2'
    Assert-TxError (Invoke-TxPreview $tx.B2 $txToday $line '99' 'Registered') 422 'tax.state_unknown' 'state 99'
}

Invoke-TestCase 'TX-07' 'Composition: outward from a composition unit -> no tax; inward to it and inward from a composition supplier are taxed normally' {
    $line = @(@{ hsnCode = '7113'; taxableAmount = 1000 })
    $out = Invoke-TxPreview $tx.B4 $txToday $line '32' 'Registered'
    Assert-Equal 'False||0|32|True' "$(Get-TxSummary $out)|$($out.Json.data.compositionSeller)" 'composition seller charges no GST'
    $in = Invoke-TxPreview $tx.B4 $txToday $line '32' 'Registered' 'Inward'
    Assert-Equal 'False|CGST 1.5 15;SGST 1.5 15|30|32|False' "$(Get-TxSummary $in)|$($in.Json.data.compositionSeller)" 'purchase by the composition unit'
    Assert-Equal 'False|CGST 1.5 15;SGST 1.5 15|30|32' (Get-TxSummary (Invoke-TxPreview $tx.B2 $txToday $line '32' 'Composition' 'Inward')) 'purchase from a composition supplier'
}

Invoke-TestCase 'TX-08' 'Rounding: per document (default) the line components add up to the rounded document total; tax.rounding.level = Line sums the rounded lines' {
    $lines = @(@{ hsnCode = '7113'; taxableAmount = 0.33 }, @{ hsnCode = '7113'; taxableAmount = 0.33 }, @{ hsnCode = '7113'; taxableAmount = 0.33 })
    $doc = (Invoke-TxPreview $tx.Company $txToday $lines '32').Json.data
    $lineCgst = (@($doc.lines | ForEach-Object { $_.components } | Where-Object component -eq 'CGST') | Measure-Object amount -Sum).Sum
    Assert-Equal 'Document|0.01|0.01|0.02' "$($doc.roundingLevel)|$(Format-TxNumber (@($doc.groups[0].components | Where-Object component -eq 'CGST')[0].amount))|$(Format-TxNumber $lineCgst)|$(Format-TxNumber $doc.taxAmount)" 'document rounding, exact spread to lines'
    try {
        Assert-Equal 200 (Invoke-TxAs $tx.Config PUT "$ConfigUrl/api/v1/settings/tax.rounding.level" @{ scope = 'Organization'; value = 'Line' }).Code 'rounding per line for the company'
        Wait-Until { (Invoke-TxPreview $tx.Company $txToday $lines '32').Json.data.roundingLevel -eq 'Line' } 60 'setting visible'
        $perLine = (Invoke-TxPreview $tx.Company $txToday $lines '32').Json.data
        Assert-Equal 'Line|0' "$($perLine.roundingLevel)|$(Format-TxNumber $perLine.taxAmount)" 'three lines of 0.00495 round to nothing'
    }
    finally { Invoke-TxAs $tx.Config DELETE "$ConfigUrl/api/v1/settings/tax.rounding.level?scope=Organization" | Out-Null }
    Wait-Until { (Invoke-TxPreview $tx.Company $txToday $lines '32').Json.data.roundingLevel -eq 'Document' } 60 'back to the default'
}

Invoke-TestCase 'TX-09' 'Exempt, nil-rated and non-GST lines carry no tax; a rate other than 0 on such a code -> 400 tax.rate_not_zero' {
    $r = (Invoke-TxPreview $tx.Company $txToday @(@{ taxCodeId = $tx.Exempt.id; taxableAmount = 500 }, @{ taxCodeId = $tx.Nil.id; taxableAmount = 250 }) '32').Json.data
    Assert-Equal '0|750|' "$(Format-TxNumber $r.taxAmount)|$(Format-TxNumber $r.totalAmount)|$(Format-TxComponents $r)" 'no components'
    $bad = Invoke-TxAs $tx.Config POST "$txApi/codes" @{ code = "RT-EX-$txTag"; name = 'RT exempt with rate'; kind = 'Goods'; treatment = 'Exempt'; effectiveFrom = '2017-07-01'; ratePercent = 5; cessPercent = $null }
    Assert-TxError $bad 400 'tax.rate_not_zero' 'exempt code at 5 %'
}

Invoke-TestCase 'TX-10' 'Client invoice: 178315.20 at GST3 from Kerala (32) -> walk-in CGST 2674.73 + SGST 2674.73; buyer in Karnataka (29) -> IGST 5349.46; REST preview and gRPC Resolve agree' {
    $line = @(@{ hsnCode = '7113'; taxableAmount = 178315.20 })
    $walkIn = Invoke-TxPreview $tx.Company $txToday $line $null 'Consumer'
    Assert-Equal 'False|CGST 1.5 2674.73;SGST 1.5 2674.73|5349.46|32|183664.66' "$(Get-TxSummary $walkIn)|$(Format-TxNumber $walkIn.Json.data.totalAmount)" 'walk-in (REST)'
    $igst = Invoke-TxPreview $tx.Company $txToday $line '29' 'Registered'
    Assert-Equal 'True|IGST 3 5349.46|5349.46|32|183664.66' "$(Get-TxSummary $igst)|$(Format-TxNumber $igst.Json.data.totalAmount)" 'Karnataka buyer (REST)'
    Assert-True ($walkIn.Json.data.registration.gstin -ne $tx.Gstin32 -and $walkIn.Json.data.registration.gstin -like "*$($tx.Gstin32.Substring(11))") 'REST preview masks the seller GSTIN'
    $g = Invoke-TxProbe $tx.Config.Token $tx.Company $txToday 'hsn:7113=178315.20' '-' 'Consumer'
    Assert-Equal 'OK:False|CGST 1.5 2674.73;SGST 1.5 2674.73|5349.46|183664.66|32|False|False|full|1' $g['resolve'] 'walk-in (gRPC; the seller GSTIN is returned for printing)'
    $g29 = Invoke-TxProbe $tx.Config.Token $tx.Company $txToday 'hsn:7113=178315.20' '29' 'Registered'
    Assert-Equal 'OK:True|IGST 3 5349.46|5349.46|183664.66|32|False|False|full|1' $g29['resolve'] 'Karnataka buyer (gRPC)'
}

Invoke-TestCase 'TX-11' 'Permissions and masking: viewer read-only, outsider and anonymous refused, a service token without accounts.tax.resolve refused; GSTIN masked in lists, audit and events; the reveal is audited as Security' {
    Assert-Equal 403 (Invoke-TxAs $tx.Viewer POST "$txApi/codes" @{ code = "RT-V-$txTag"; name = 'RT'; kind = 'Goods'; treatment = 'Taxable'; effectiveFrom = '2017-07-01'; ratePercent = 3; cessPercent = $null }).Code 'viewer cannot create codes'
    Assert-Equal 403 (Invoke-TxAs $tx.Viewer GET "$txApi/registrations/$($tx.CompanyReg.id)/gstin").Code 'viewer cannot reveal'
    Assert-Equal 403 (Invoke-TxAs $tx.Outsider GET "$txApi/codes").Code 'outsider cannot list codes'
    Assert-Equal 403 (Invoke-TxPreview $tx.Company $txToday @(@{ hsnCode = '7113'; taxableAmount = 1 }) -User $tx.Outsider).Code 'outsider cannot preview'
    $list = (Invoke-TxAs $tx.Viewer GET "$txApi/registrations").Json.data
    Assert-True (@($list).Count -eq 4 -and -not ($list | ConvertTo-Json -Depth 5).Contains($tx.Gstin32)) 'list shows masked GSTINs only'
    $reveal = Invoke-TxAs $tx.Config GET "$txApi/registrations/$($tx.CompanyReg.id)/gstin"
    Assert-True ($reveal.Code -eq 200 -and $reveal.Json.data.gstin -eq $tx.Gstin32) 'configurer sees the full GSTIN'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.tax.registration.gstin-revealed' and category = 'Security' and entity_id = '$($tx.CompanyReg.id)';" 'nexora_audit') -eq '1' } 30 'reveal audited as Security'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($tx.Company)' and (coalesce(new_values::text,'') || coalesce(previous_values::text,'') || coalesce(summary,'')) like '%$($tx.Gstin32)%';" 'nexora_audit') 'no full GSTIN in the audit log'
    $capture = "rt-capture-tx-$txTag"
    New-CaptureQueue $capture 'Nexora.Contracts.IntegrationEvents.Accounting.TaxRegistrationChangedV1'
    try {
        $details = @{ registrationType = 'Regular'; legalName = "RT tax $txTag legal renamed"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
        Assert-Equal 200 (Invoke-TxAs $tx.Config PUT "$txApi/registrations/$($tx.CompanyReg.id)" @{ registration = $details; rowVersion = $tx.CompanyReg.rowVersion }).Code 'registration updated'
        Wait-Until { $script:TxCaptured = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($tx.CompanyReg.id)*" }); $script:TxCaptured.Count -ge 1 } 30 'TaxRegistrationChangedV1 published'
        Assert-True (-not $script:TxCaptured[0].Text.Contains($tx.Gstin32)) 'no GSTIN in the event'
    }
    finally { Remove-CaptureQueue $capture }
    Assert-Equal 'Unauthenticated' (@((Invoke-TxProbe $tx.Config.Token $tx.Company $txToday 'hsn:7113=1')['anonymous'] -split ':')[0]) 'anonymous gRPC refused'
    Assert-Equal 'PermissionDenied' (@((Invoke-TxProbe $tx.Outsider.Token $tx.Company $txToday 'hsn:7113=1')['codes'] -split ':')[0]) 'outsider gRPC refused'
    $secret = Get-NexoraCredential 'EngineServiceClientSecret'
    $svc = (Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-engine'; clientSecret = $secret } | ConvertTo-Json -Compress) -NoAuth).Json.data.accessToken
    Assert-Equal 'PermissionDenied' (@((Invoke-TxProbe $svc $tx.Company $txToday 'hsn:7113=1')['resolve'] -split ':')[0]) 'service token without accounts.tax.resolve (no client holds it in C2)'
}

Invoke-TestCase 'TX-13' 'R-C2-a: with the company zone behind UTC (Etc/GMT+12) the API and the database guard use the same business date - a version dated the UTC date is editable while the company date is still the day before, otherwise 409 tax.rate_in_effect; never 500; direct SQL keeps the backstop' {
    $settingUrl = "$ConfigUrl/api/v1/settings/general.time-zone"
    Assert-Equal 200 (Invoke-TxAs $tx.Config PUT $settingUrl @{ scope = 'Organization'; value = 'Etc/GMT+12' }).Code 'company zone Etc/GMT+12'
    try {
        $code = Invoke-TxAs $tx.Config POST "$txApi/codes" @{ code = "RT13$txTag"; name = 'RT business date'; kind = 'Goods'; treatment = 'Taxable'; effectiveFrom = '2017-07-01'; ratePercent = 3; cessPercent = $null }
        Assert-Equal 201 $code.Code "code for TX-13 ($($code.Body))"
        $codeId = $code.Json.data.id
        $utcToday = [DateTime]::UtcNow.ToString('yyyy-MM-dd')
        $versionId = [guid]::NewGuid()
        Invoke-Sql "insert into acctcfg.tax_rate_versions (id, tax_code_id, effective_from, rate_percent, cess_percent, created_at, created_by) values ('$versionId', '$codeId', '$utcToday', 5, null, now(), 'rt-tx13');" -Database $txDb | Out-Null
        $sql = Invoke-Sql "update acctcfg.tax_rate_versions set rate_percent = 6 where id = '$versionId';" -Database $txDb -AllowFailure
        Assert-True ($sql.Code -ne 0 -and $sql.Output -like '*tax.rate_in_effect*') "direct SQL without a business date keeps the database backstop ($($sql.Output))"
        # The expectation follows the clock: the company date is the UTC date minus 12 hours.
        $companyToday = [DateTime]::UtcNow.AddHours(-12).ToString('yyyy-MM-dd')
        $expectInEffect = $companyToday -eq $utcToday
        Wait-Until { [string](@((Invoke-TxAs $tx.Config GET "$txApi/codes/$codeId").Json.data.rates | Where-Object id -eq "$versionId")[0].inEffect) -eq [string]$expectInEffect } 30 "the API sees the company zone (in effect = $expectInEffect)"
        $later = [DateTime]::UtcNow.AddDays(5).ToString('yyyy-MM-dd')
        $change = Invoke-TxAs $tx.Config PUT "$txApi/codes/$codeId/rates/$versionId" @{ effectiveFrom = $later; ratePercent = 4; cessPercent = $null }
        Assert-True ($change.Code -ne 500) "never 500 ($($change.Code) $($change.Body))"
        if ($expectInEffect) {
            Assert-TxError $change 409 'tax.rate_in_effect' 'company date equals the UTC date: in effect'
        } else {
            Assert-Equal 200 $change.Code "company date is the day before: the version is still future for the company and the guard agrees ($($change.Body))"
            Assert-Equal "$later|4" (Get-TxScalar "select effective_from||'|'||trim(trailing '.' from trim(trailing '0' from rate_percent::text)) from acctcfg.tax_rate_versions where id = '$versionId';") 'version changed'
        }
    } finally {
        Invoke-TxAs $tx.Config DELETE "$($settingUrl)?scope=Organization" | Out-Null
    }
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'TX-12' 'Outage: Accounting Configuration stopped -> tax endpoints unavailable through the gateway; restart re-seeds the states without changing them; Redis stopped -> Resolve still answers from the database' {
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7151) } 30 'Accounting Configuration stopped'
            $r = Invoke-TxAs $tx.Viewer GET "$txApi/codes"
            Assert-True ($r.Code -in 502, 503) "tax endpoints unavailable through the gateway ($($r.Code))"
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
        Assert-Equal $tx.RegionsXmin (Get-TxScalar "select string_agg(xmin::text, ',' order by code) from acctcfg.tax_regions;") 'state rows untouched by the second seeding'
        $line = @(@{ hsnCode = '7113'; taxableAmount = 178315.20 })
        $redisStopped = $false
        try {
            & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\stop-redis.ps1') | Out-Null
            $redisStopped = $true
            Assert-Equal 'False|CGST 1.5 2674.73;SGST 1.5 2674.73|5349.46|32' (Get-TxSummary (Invoke-TxPreview $tx.Company $txToday $line)) 'resolved from the database with Redis down'
        }
        finally {
            if ($redisStopped) { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $NexoraRepoRoot 'tools\local-dev\start-redis.ps1') | Out-Null }
        }
        Wait-Until { (Invoke-TxPreview $tx.Company $txToday $line).Code -eq 200 } 60 'preview after the Redis restart'
    }
}
