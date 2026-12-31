<#
.SYNOPSIS
    Service identity and accounting event mapping runtime tests (Phase 2B, Sprint 12 C7). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    EM-00..EM-07 (Phase2B_Overview.md s6.1 P2B-Q17, AccountingEventMapping.md s1.1-s1.3): the catalogue loads four event
    definitions; the Identity Service issues service tokens only for valid client credentials (refusals audited) and a
    service token is refused by ordinary REST endpoints; mapping rules are validated (component, side, role, account,
    branch), duplicates and equal-specificity ties refused, the branch rule beats the company-wide rule; completeness per
    event; simulate writes nothing; MappingResolver answers a service token (accounts.event.resolve) and a user of the
    organisation, never an anonymous caller; status changes and audit.

    Each run creates its own company (USD) with branch B1, applies the standard chart (1111 Cash, 1112 Bank, 4100 Sales)
    and FY2026. The service client secret is read from credentials.json into a variable and never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

$emTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$em = @{}
$emEvents = "$GatewayUrl/api/v1/accounts/events"
$emPermissions = @('accounts.event.view', 'accounts.event.configure', 'accounts.event.simulate', 'accounts.coa.view', 'accounts.journal.view')

function New-EmUser([string] $Name, [string[]] $Permissions) {
    $username = "rt.$emTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($em.Company); defaultOrganizationId = $em.Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_EM_$($emTag)_$Name".ToUpper(); name = "RT events $emTag $Name" } | ConvertTo-Json -Compress)).Json.data
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
    Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $em.Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-EmAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function Assert-EmError($Response, [int] $Status, [string] $Code, [string] $What) {
    Assert-Equal $Status $Response.Code "$What status ($($Response.Body))"
    Assert-True (@($Response.Json.errors | ForEach-Object { $_.code }) -contains $Code) "$What error code $Code ($($Response.Body))"
}

function Get-EmAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($em.Company)' and code = '$Code';" 'nexora_acct_config' }

function New-EmRule([string] $Event, [string] $Component, [string] $Side, [string] $Source, $Account = $null, $Role = $null, $Branch = $null) {
    @{ eventCode = $Event; component = $Component; side = $Side; accountSource = $Source; ledgerAccountId = $Account; accountRole = $Role; branchId = $Branch }
}

# Runs the GrpcProbe 'resolve' command with a token and returns the result lines as a hashtable.
function Invoke-EmResolve([string] $Token, [string] $Organization, [string] $Event, [string] $Amounts, [string] $Branch = '-') {
    $tokenFile = Join-Path $TestRunDir "em-token-$emTag.txt"
    Set-Content -Path $tokenFile -Value $Token -NoNewline
    try {
        $out = dotnet run --no-build --project (Join-Path $PSScriptRoot 'GrpcProbe') -- resolve $tokenFile $Organization $Event $Amounts $Branch 2>&1 | Out-String
    } finally { Remove-Item $tokenFile -ErrorAction SilentlyContinue }
    $lines = @{}
    foreach ($line in ($out -split "`r?`n")) { if ($line -match '^([a-z-]+)=(.*)$') { $lines[$Matches[1]] = $Matches[2] } }
    $lines
}

function Get-EmServiceToken([string] $Secret) {
    Invoke-Api POST "$IdentityUrl/api/auth/service-token" (@{ clientId = 'nexora-engine'; clientSecret = $Secret } | ConvertTo-Json -Compress) -NoAuth
}

# ---- Set-up --------------------------------------------------------------------------------------------------------
$emTypes = @{}
foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $emTypes[$t.code] = $t.id }
$emEnterprise = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
$emCreated = Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $emTypes['COMPANY']; parentId = $emEnterprise; code = "RT-EM-$emTag"; name = "RT events $emTag"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)
$em.Company = $emCreated.Json.data.id
$em.B1 = (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $emTypes['BRANCH']; parentId = $em.Company; code = "RT-EM-$emTag-B1"; name = "RT events branch B1" } | ConvertTo-Json -Compress)).Json.data.id

Write-Host "`n[EM] Service identity and accounting event mappings" -ForegroundColor Cyan

Invoke-TestCase 'EM-00' 'Set-up: company with branch, standard chart, FY2026; a mapper (view, configure, simulate) and a viewer' {
    Assert-True ([bool]$em.Company -and [bool]$em.B1) "company and branch created ($($emCreated.Body))"
    $setup = New-EmUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create')
    Assert-Equal 200 (Invoke-EmAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-EmAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $em.Cash = Get-EmAccount '1111'
    $em.Bank = Get-EmAccount '1112'
    $em.Sales = Get-EmAccount '4100'
    $em.Mapper = New-EmUser 'mapper' $emPermissions
    $em.Viewer = New-EmUser 'viewer' @('accounts.event.view')
}

Invoke-TestCase 'EM-01' 'Catalogue: nine active definitions loaded from the file (four from 2B, two Inventory events from C4, PURCHASE_BILL_POSTED from C5, SUPPLIER_PAYMENT_MADE from C6a, PURCHASE_RETURN_POSTED from C6b) with components, dimensions and roles; nothing mapped yet; four event permissions registered' {
    Assert-Equal '4' (Get-SqlScalar "select count(*) from acctcfg.accounting_event_definitions where active and code in ('CUSTOMER_ADVANCE_RECEIVED','SUPPLIER_ADVANCE_PAID','SALES_INVOICE_POSTED','PURCHASE_INVOICE_POSTED');" 'nexora_acct_config') 'definitions in the database'
    $d = @((Invoke-EmAs $em.Viewer GET "$emEvents/definitions").Json.data)
    $adv = @($d | Where-Object code -eq 'CUSTOMER_ADVANCE_RECEIVED')[0]
    # 13 since C8b; 15 since Phase 4 C9a (SALES_TAX_INVOICE_POSTED, STOCK_ISSUED_FOR_SALE); 17 since C10a (CUSTOMER_RECEIPT_RECEIVED, CUSTOMER_REFUND_PAID); 19 since C10b (SALES_RETURN_POSTED, STOCK_RETURNED_FROM_SALE); 21 since C14a (OLD_GOLD_RECEIVED, OLD_GOLD_BALANCE_RETURNED).
    Assert-Equal "21|Amount|Dr,Cr|PartyControl,BankAccount|False" "$($d.Count)|$($adv.components[0].code)|$(@($adv.components[0].sides) -join ',')|$(@($adv.accountRoles) -join ',')|$($adv.complete)" 'definition answer'
    # 5 since Phase 4 C11a (accounts.event.apply-template).
    Assert-Equal '5' (Get-SqlScalar "select count(*) from useradmin.permissions where key like 'accounts.event.%' and active;" 'nexora_useradmin') 'permissions'
}

Invoke-TestCase 'EM-02' 'Service identity (P2B-Q17): valid client credentials give a 5-minute service token; a wrong secret is refused (401, audited); a service token is refused by ordinary REST endpoints' {
    $secret = Get-NexoraCredential 'EngineServiceClientSecret'
    Assert-True ([bool]$secret) 'service client secret provisioned by configure-secrets.ps1'
    $t = Get-EmServiceToken $secret
    Assert-Equal 200 $t.Code "service token ($($t.Json.message))"
    Assert-Equal 300 ([int]$t.Json.data.expiresIn) 'five minutes'
    $em.ServiceToken = $t.Json.data.accessToken
    $payload = $em.ServiceToken.Split('.')[1].Replace('-', '+').Replace('_', '/'); while ($payload.Length % 4) { $payload += '=' }
    $claims = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($payload)) | ConvertFrom-Json
    Assert-Equal 'nexora-engine|nexora-internal|True|False' "$($claims.client_id)|$($claims.aud)|$(@($claims.nexora_perm) -contains 'accounts.event.resolve')|$($null -ne $claims.org)" 'claims: client id, internal audience, permissions, no organisation'
    $bad = Get-EmServiceToken ($secret + 'x')
    Assert-EmError $bad 401 'invalid_client' 'wrong secret'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'identity.service-token.denied' and entity_id = 'nexora-engine';" 'nexora_audit') -ge 1 } 30 'refusal audited'
    Assert-Equal 401 (Invoke-Api GET "$GatewayUrl/api/v1/accounts/chart/accounts" $null @{ Authorization = "Bearer $($em.ServiceToken)" } -NoAuth).Code 'service token on the gateway'
    Assert-Equal 401 (Invoke-Api GET "$AcctCfgUrl/api/v1/accounts/events/definitions" $null @{ Authorization = "Bearer $($em.ServiceToken)" } -NoAuth).Code 'service token on a service REST endpoint'
}

Invoke-TestCase 'EM-03' 'Rules: validation (component, side, role), company-wide rules complete the event, duplicate 409, equal-specificity tie 409 mapping.ambiguous, branch rule accepted (specificity 4); viewer 403; audited' {
    $ev = 'CUSTOMER_ADVANCE_RECEIVED'
    Assert-EmError (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule $ev 'Tax' 'Dr' 'Role' $null 'BankAccount')) 400 'mapping.component_unknown' 'unknown component'
    Assert-EmError (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule 'SALES_INVOICE_POSTED' 'GrossAmount' 'Cr' 'Fixed' $em.Sales)) 400 'mapping.side_invalid' 'gross amount on the credit side'
    Assert-EmError (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule 'SALES_INVOICE_POSTED' 'GrossAmount' 'Dr' 'Role' $null 'BankAccount')) 400 'mapping.role_invalid' 'role not offered'
    $dr = Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule $ev 'Amount' 'Dr' 'Role' $null 'BankAccount')
    Assert-Equal 201 $dr.Code "Amount Dr ($($dr.Body))"
    $em.DrRule = $dr.Json.data
    Assert-Equal 201 (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule $ev 'Amount' 'Cr' 'Role' $null 'PartyControl')).Code 'Amount Cr'
    Assert-Equal $true (@((Invoke-EmAs $em.Viewer GET "$emEvents/definitions").Json.data | Where-Object code -eq $ev)[0].complete) 'event complete'
    Assert-EmError (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule $ev 'Amount' 'Dr' 'Role' $null 'BankAccount')) 409 'mapping.duplicate' 'same rule again'
    Assert-EmError (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule $ev 'Amount' 'Dr' 'Fixed' $em.Bank)) 409 'mapping.ambiguous' 'tie with another account'
    $b = Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule $ev 'Amount' 'Dr' 'Fixed' $em.Cash $null $em.B1)
    Assert-Equal "201|4" "$($b.Code)|$($b.Json.data.specificity)" "branch rule ($($b.Body))"
    $em.BranchRule = $b.Json.data
    Assert-Equal 403 (Invoke-EmAs $em.Viewer POST "$emEvents/mappings" (New-EmRule $ev 'Amount' 'Dr' 'Fixed' $em.Bank $null $em.B1)).Code 'viewer cannot configure'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.event-mapping.created' and entity_id in ('$($em.DrRule.id)','$($em.BranchRule.id)');" 'nexora_audit') -eq 2 } 30 'creations audited'
}

Invoke-TestCase 'EM-04' 'Simulate (nothing written): company-wide roles balance; the branch rule wins for B1; an unmapped event reports mapping.missing with the missing sides' {
    $rulesBefore = Get-SqlScalar "select count(*) from acctcfg.accounting_event_mappings where organization_id = '$($em.Company)';" 'nexora_acct_config'
    $s = (Invoke-EmAs $em.Mapper POST "$emEvents/simulate" @{ eventCode = 'CUSTOMER_ADVANCE_RECEIVED'; components = @{ Amount = 500 } }).Json.data
    Assert-Equal '|2|BankAccount|PartyControl' "$($s.problem)|$(@($s.lines).Count)|$(@($s.lines | Where-Object side -eq 'Dr')[0].accountRole)|$(@($s.lines | Where-Object side -eq 'Cr')[0].accountRole)" 'company-wide roles'
    $b = (Invoke-EmAs $em.Mapper POST "$emEvents/simulate" @{ eventCode = 'CUSTOMER_ADVANCE_RECEIVED'; components = @{ Amount = 500 }; branchId = $em.B1 }).Json.data
    Assert-Equal "1111|$($em.BranchRule.id)" "$(@($b.lines | Where-Object side -eq 'Dr')[0].accountCode)|$(@($b.lines | Where-Object side -eq 'Dr')[0].ruleId)" 'branch rule wins'
    $m = (Invoke-EmAs $em.Mapper POST "$emEvents/simulate" @{ eventCode = 'SALES_INVOICE_POSTED'; components = @{ GrossAmount = 118; NetAmount = 100; TaxAmount = 18 } }).Json.data
    Assert-Equal 'mapping.missing|3' "$($m.problem)|$(@($m.unresolved).Count)" 'missing sides reported'
    Assert-Equal $rulesBefore (Get-SqlScalar "select count(*) from acctcfg.accounting_event_mappings where organization_id = '$($em.Company)';" 'nexora_acct_config') 'nothing written'
}

Invoke-TestCase 'EM-05' 'MappingResolver gRPC: the service token resolves (accounts.event.resolve, organisation from the request); a user of the organisation too; anonymous is refused' {
    $svc = Invoke-EmResolve $em.ServiceToken $em.Company 'CUSTOMER_ADVANCE_RECEIVED' 'Amount=100'
    Assert-Equal 'OK:|2|100|100|' $svc['resolve'] 'service token resolves'
    Assert-Equal 'Unauthenticated' $svc['anonymous'] 'anonymous refused'
    $branch = Invoke-EmResolve $em.ServiceToken $em.Company 'CUSTOMER_ADVANCE_RECEIVED' 'Amount=100' $em.B1
    Assert-Equal 'OK:|2|100|100|' $branch['resolve'] 'branch dimension resolves'
    $user = Invoke-EmResolve $em.Mapper.Token $em.Company 'SALES_INVOICE_POSTED' 'GrossAmount=118,NetAmount=100'
    Assert-Equal 'OK:mapping.missing|0|0|0|GrossAmount Dr;NetAmount Cr' $user['resolve'] 'user token of the organisation'
}

Invoke-TestCase 'EM-06' 'Status: deactivating the branch rule falls back to the company-wide rule; stale row version 409; reactivation re-checks the tie rule; audited' {
    $d = Invoke-EmAs $em.Mapper POST "$emEvents/mappings/$($em.BranchRule.id)/deactivate" @{ rowVersion = $em.BranchRule.rowVersion }
    Assert-Equal 200 $d.Code "deactivate ($($d.Body))"
    $s = (Invoke-EmAs $em.Mapper POST "$emEvents/simulate" @{ eventCode = 'CUSTOMER_ADVANCE_RECEIVED'; components = @{ Amount = 50 }; branchId = $em.B1 }).Json.data
    Assert-Equal 'BankAccount' "$(@($s.lines | Where-Object side -eq 'Dr')[0].accountRole)" 'company-wide rule again'
    Assert-Equal 409 (Invoke-EmAs $em.Mapper POST "$emEvents/mappings/$($em.BranchRule.id)/reactivate" @{ rowVersion = $em.BranchRule.rowVersion }).Code 'stale row version'
    Assert-Equal 200 (Invoke-EmAs $em.Mapper POST "$emEvents/mappings/$($em.BranchRule.id)/reactivate" @{ rowVersion = $d.Json.data.rowVersion }).Code 'reactivate'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'accounts.event-mapping.status-changed' and entity_id = '$($em.BranchRule.id)';" 'nexora_audit') -eq 2 } 30 'status changes audited'
}

Invoke-TestCase 'EM-07' 'Menu and routing: Accounting event mappings menu item needs accounts.event.view; the gateway routes /api/v1/accounts/events' {
    Assert-Equal 'accounts.event.view|/accounts/event-mappings' (Get-SqlScalar "select permission_key||'|'||route from useradmin.menu_items where code = 'accounts.event-mappings';" 'nexora_useradmin') 'menu item'
    Assert-Equal 200 (Invoke-EmAs $em.Viewer GET "$emEvents/mappings?eventCode=CUSTOMER_ADVANCE_RECEIVED").Code 'viewer lists rules through the gateway'
    Assert-Equal 403 (Invoke-EmAs $em.Viewer POST "$emEvents/simulate" @{ eventCode = 'CUSTOMER_ADVANCE_RECEIVED'; components = @{ Amount = 1 } }).Code 'viewer cannot simulate'
}

Invoke-TestCase 'EM-08' 'Item category (W2): Inventory events in the catalogue with dimension itemCategory; a category rule has specificity 8 (12 with a branch), max 30 characters, same slot ignoring case 409; simulate with category lines picks the category rule per line and falls back to the company-wide rule; a missing side names its category' {
    $ev = 'STOCK_ADJUSTMENT_POSTED'
    $d = @((Invoke-EmAs $em.Viewer GET "$emEvents/definitions").Json.data | Where-Object { $_.code -in $ev, 'METAL_LOSS_POSTED' })
    Assert-Equal 'Inventory,Inventory|branch,itemCategory|Increase,Decrease' "$(@($d.sourceModule) -join ',')|$(@($d[0].dimensions) -join ',')|$(@(@($d | Where-Object code -eq $ev)[0].components.code) -join ',')" 'Inventory events loaded'
    $inventory = Get-EmAccount '1131'
    $necklace = Get-EmAccount '1141'
    $adjustment = Get-EmAccount '5100'
    foreach ($r in @(@('Increase', 'Dr', $inventory), @('Increase', 'Cr', $adjustment), @('Decrease', 'Dr', $adjustment), @('Decrease', 'Cr', $inventory))) {
        Assert-Equal 201 (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" (New-EmRule $ev $r[0] $r[1] 'Fixed' $r[2])).Code "company-wide $($r[0]) $($r[1])"
    }
    Assert-Equal $true (@((Invoke-EmAs $em.Viewer GET "$emEvents/definitions").Json.data | Where-Object code -eq $ev)[0].complete) 'adjustment event complete'
    $long = New-EmRule $ev 'Decrease' 'Cr' 'Fixed' $necklace
    $long.itemCategory = 'C' * 31
    Assert-Equal 400 (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" $long).Code 'item category longer than 30 characters'
    $cat = New-EmRule $ev 'Decrease' 'Cr' 'Fixed' $necklace
    $cat.itemCategory = ' NECKLACE '
    $c = Invoke-EmAs $em.Mapper POST "$emEvents/mappings" $cat
    Assert-Equal '201|8|NECKLACE' "$($c.Code)|$($c.Json.data.specificity)|$($c.Json.data.itemCategory)" "category rule ($($c.Body))"
    $same = New-EmRule $ev 'Decrease' 'Cr' 'Fixed' $necklace
    $same.itemCategory = 'necklace'
    Assert-EmError (Invoke-EmAs $em.Mapper POST "$emEvents/mappings" $same) 409 'mapping.duplicate' 'same slot ignoring case'
    $branch = New-EmRule $ev 'Decrease' 'Cr' 'Fixed' $em.Bank $null $em.B1
    $branch.itemCategory = 'NECKLACE'
    $b = Invoke-EmAs $em.Mapper POST "$emEvents/mappings" $branch
    Assert-Equal '201|12' "$($b.Code)|$($b.Json.data.specificity)" "branch and category rule ($($b.Body))"
    Wait-Until { (Get-SqlScalar "select coalesce(max(new_values->>'itemCategory'),'') from audit.audit_records where action = 'accounts.event-mapping.created' and entity_id = '$($c.Json.data.id)';" 'nexora_audit') -eq 'NECKLACE' } 30 'category rule audited with its category'

    $rulesBefore = Get-SqlScalar "select count(*) from acctcfg.accounting_event_mappings where organization_id = '$($em.Company)';" 'nexora_acct_config'
    $lines = @(@{ component = 'Decrease'; amount = 9000; itemCategory = 'NECKLACE' }, @{ component = 'Decrease'; amount = 500; itemCategory = 'necklace' }, @{ component = 'Decrease'; amount = 300; itemCategory = 'RING' },
        @{ component = 'Increase'; amount = 1200; itemCategory = 'BULLION' })
    $s = (Invoke-EmAs $em.Mapper POST "$emEvents/simulate" @{ eventCode = $ev; lines = $lines }).Json.data
    $neck = @($s.lines | Where-Object { $_.component -eq 'Decrease' -and $_.side -eq 'Cr' -and $_.itemCategory -eq 'NECKLACE' })
    $ring = @($s.lines | Where-Object { $_.component -eq 'Decrease' -and $_.side -eq 'Cr' -and $_.itemCategory -eq 'RING' })
    Assert-Equal '|6|1|9500|1141|1131' "$($s.problem)|$(@($s.lines).Count)|$($neck.Count)|$($neck[0].amount)|$($neck[0].accountCode)|$($ring[0].accountCode)" 'category rule per line, company-wide fallback'
    $sb = (Invoke-EmAs $em.Mapper POST "$emEvents/simulate" @{ eventCode = $ev; lines = $lines; branchId = $em.B1 }).Json.data
    Assert-Equal "1112|$($b.Json.data.id)" "$(@($sb.lines | Where-Object { $_.side -eq 'Cr' -and $_.itemCategory -eq 'NECKLACE' })[0].accountCode)|$(@($sb.lines | Where-Object { $_.side -eq 'Cr' -and $_.itemCategory -eq 'NECKLACE' })[0].ruleId)" 'branch and category rule wins in B1'
    $m = (Invoke-EmAs $em.Mapper POST "$emEvents/simulate" @{ eventCode = 'METAL_LOSS_POSTED'; lines = @(@{ component = 'InputCost'; amount = 1000; itemCategory = 'RING' }) }).Json.data
    Assert-Equal 'mapping.missing|InputCost|Cr|RING' "$($m.problem)|$($m.unresolved[0].component)|$($m.unresolved[0].side)|$($m.unresolved[0].itemCategory)" 'missing side names its category'
    Assert-Equal $rulesBefore (Get-SqlScalar "select count(*) from acctcfg.accounting_event_mappings where organization_id = '$($em.Company)';" 'nexora_acct_config') 'simulate writes nothing'
}
