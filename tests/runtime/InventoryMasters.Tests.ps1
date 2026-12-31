<#
.SYNOPSIS
    Inventory masters runtime tests (Phase 4, Sprint 18 C3). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    IM-00..IM-08 (InventoryMasters.md s1.8, Phase4_C3_Task_Plan.md S6): schema, grants and catalogues; the inventory template
    (idempotent, missing HSN codes reported); metals and purities (codes, purity %, one basis, basis rules, purity % locked by a
    board rate); item categories (kind and pricing rules, HSN / SAC and tax code checked against Accounting Configuration);
    tax usage in Accounting Configuration (tax.code_in_use / tax.hsn_in_use from ItemCategoryChangedV1); designs (generated
    and typed codes, duplicates, category and weight rules); warehouses and locations (unit of the company, TRANSIT, karigar
    party, branch scope); permissions, audit and CategoryLookup; images of designs and categories with thumbnails (IM-09); main categories and subcategories (IM-10). IM-03b and IM-08 stop services and run only with
    -IncludeOutageTests.

    Each run creates its own company with branches B1 and B2. Passwords stay in variables and are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$imTag = 'im' + [guid]::NewGuid().ToString('N').Substring(0, 6)
$im = @{}
$imMasters = @('inventory.master.view', 'inventory.master.configure')
$imTaxApi = "$GatewayUrl/api/v1/accounts/tax"

function Invoke-ImAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$InvApi/$Path" $Body }

function Get-ImMetal([string] $Code) { @((Invoke-ImAs $im.Config GET 'metals').Json.data | Where-Object code -eq $Code)[0] }

function Get-ImPurity([string] $Metal, [string] $Code) { @((Get-ImMetal $Metal).purities | Where-Object code -eq $Code)[0] }

function Get-ImCategory([string] $Code) { @((Invoke-ImAs $im.Config GET 'categories').Json.data | Where-Object code -eq $Code)[0] }

# A category body; $Extra overrides fields.
function New-ImCategoryBody([string] $Code, [string] $Kind = 'Jewellery', [hashtable] $Extra = @{}) {
    $metal = $Kind -in 'Jewellery', 'Metal'
    $b = [ordered]@{ code = $Code; name = "RT category $Code"; kind = $Kind; metalId = $(if ($metal) { $im.XAU.id } else { $null }); purityId = $(if ($metal) { $im.P22.id } else { $null })
        makingBasis = 'PerGram'; makingValue = 500; wastagePercent = $(if ($Kind -eq 'Service') { 0 } else { 5 }); hallmarkCharge = $(if ($Kind -eq 'Service') { 0 } else { 45 })
        huidRequired = ($Kind -eq 'Jewellery'); hsnCode = $null; taxCodeId = $null; sortOrder = 0 }
    foreach ($k in $Extra.Keys) { $b[$k] = $Extra[$k] }
    $b
}

# Category update body from its current state, with changes.
function Set-ImCategory([string] $Id, [hashtable] $Changes) {
    $c = @((Invoke-ImAs $im.Config GET 'categories').Json.data | Where-Object id -eq $Id)[0]
    $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
        wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder; mainCategoryId = $c.mainCategoryId }
    foreach ($k in $Changes.Keys) { $body[$k] = $Changes[$k] }
    Invoke-ImAs $im.Config PUT "categories/$Id" @{ category = $body; rowVersion = $c.rowVersion }
}

# A copy of a body hashtable with fields replaced (hashtable + hashtable throws on duplicate keys).
function Merge-ImBody([hashtable] $Body, [hashtable] $Changes) {
    $copy = @{}
    foreach ($k in $Body.Keys) { $copy[$k] = $Body[$k] }
    foreach ($k in $Changes.Keys) { $copy[$k] = $Changes[$k] }
    $copy
}

# A category save right after an HSN / tax-code change: Inventory drops its cached tax catalogue when TaxCodeChangedV1 /
# HsnCodeChangedV1 arrive (C4 W18), which takes a moment. A refused save stores nothing, so it is repeated for up to 15 s
# while the answer is inventory.hsn_invalid / inventory.tax_code_invalid.
function Invoke-ImSaveAfterTaxChange([scriptblock] $Save, [int] $Expected) {
    $deadline = (Get-Date).AddSeconds(15)
    do {
        $r = & $Save
        if ($r.Code -eq $Expected -or $r.Body -notmatch 'inventory\.(hsn|tax_code)_invalid') { return $r }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    return $r
}

Add-Type -AssemblyName System.Net.Http, System.Drawing

# A test picture: left half red, right half blue. $Orientation writes the EXIF orientation of a JPEG.
function New-ImPicture([int] $Width, [int] $Height, [string] $Format = 'Png', [int] $Orientation = 0) {
    $bitmap = New-Object System.Drawing.Bitmap $Width, $Height
    $stream = New-Object System.IO.MemoryStream
    try {
        $g = [System.Drawing.Graphics]::FromImage($bitmap)
        $g.FillRectangle([System.Drawing.Brushes]::Red, 0, 0, [int]($Width / 2), $Height)
        $g.FillRectangle([System.Drawing.Brushes]::Blue, [int]($Width / 2), 0, $Width, $Height)
        $g.Dispose()
        if ($Orientation) {
            $item = [System.Runtime.Serialization.FormatterServices]::GetUninitializedObject([System.Drawing.Imaging.PropertyItem])
            $item.Id = 0x0112; $item.Type = 3; $item.Len = 2; $item.Value = [byte[]]($Orientation, 0)
            $bitmap.SetPropertyItem($item)
        }
        $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::$Format)
        , $stream.ToArray()
    }
    finally { $bitmap.Dispose(); $stream.Dispose() }
}

function Send-ImImage($User, [string] $OwnerType, [string] $OwnerId, [string] $Name, [byte[]] $Bytes) {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $User.Token)
        $form = New-Object System.Net.Http.MultipartFormDataContent
        $form.Add((New-Object System.Net.Http.StringContent($OwnerType)), 'ownerType')
        $form.Add((New-Object System.Net.Http.StringContent($OwnerId)), 'ownerId')
        $form.Add((New-Object System.Net.Http.ByteArrayContent(, $Bytes)), 'file', $Name)
        $response = $client.PostAsync("$GatewayUrl/api/v1/documents", $form).Result
        $body = $response.Content.ReadAsStringAsync().Result
        $json = $null; try { $json = $body | ConvertFrom-Json } catch { }
        [pscustomobject]@{ Code = [int]$response.StatusCode; Body = $body; Json = $json }
    }
    finally { $client.Dispose() }
}

function Get-ImThumbnails($User, [string] $OwnerType, [string[]] $OwnerIds, [bool] $LatestOnly = $true) {
    $ids = ($OwnerIds | ForEach-Object { "ownerIds=$_" }) -join '&'
    Invoke-InvAs $User GET "$GatewayUrl/api/v1/documents/thumbnails?ownerType=$OwnerType&latestOnly=$($LatestOnly.ToString().ToLower())&$ids"
}

# "WxH|top-left colour|bottom-right colour" of a thumbnail (R, B or ?).
function Get-ImLook([string] $Base64) {
    $stream = New-Object System.IO.MemoryStream (, [Convert]::FromBase64String($Base64))
    $picture = New-Object System.Drawing.Bitmap $stream
    try {
        $name = { param($c) if ($c.R -gt 200 -and $c.B -lt 60) { 'R' } elseif ($c.B -gt 200 -and $c.R -lt 60) { 'B' } else { '?' } }
        "$($picture.Width)x$($picture.Height)|$(& $name $picture.GetPixel(5, 5))|$(& $name $picture.GetPixel($picture.Width - 6, $picture.Height - 6))"
    }
    finally { $picture.Dispose(); $stream.Dispose() }
}

function Get-ImUsage([string] $CategoryId) { Get-SqlScalar "select coalesce(hsn_code,'-')||'|'||coalesce(tax_code_id::text,'-')||'|'||active from acctcfg.tax_code_usages where category_id = '$CategoryId';" 'nexora_acct_config' }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$im += New-InvCompany "RT-IM-$imTag" "RT inventory $imTag" @('B1', 'B2')

Write-Host "`n[IM] Inventory masters (Inventory service)" -ForegroundColor Cyan

Invoke-TestCase 'IM-00' 'Set-up and schema: Inventory healthy (directly and through the gateway); tables, checks and case-insensitive indexes; catalogues registered; nexora_inventory_app has no DELETE / TRUNCATE; company with two branches; users' {
    Assert-Equal 200 (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code 'Inventory readiness'
    Assert-Equal 'board_rates,design_code_sequences,designs,item_categories,locations,main_categories,metals,organizations,purities,rate_locks,warehouses' `
        ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'inventory' and table_name <> 'processed_integration_events' and table_name not like 'stock\_%' and table_name <> 'metal_cost_pools' order by table_name;" -Scalar -Database $InvDb) -join ',') 'inventory tables (C3; the stock tables are asserted in ST-00)'
    Assert-Equal '8' (Get-InvScalar "select count(*) from pg_indexes where schemaname = 'inventory' and indexname in ('ux_metals_code_ci','ux_purities_code_ci','ux_item_categories_code_ci','ux_main_categories_code_ci','ux_designs_code_ci','ux_warehouses_code_ci','ux_locations_code_ci','ix_designs_search');") 'case-insensitive code indexes and design search'
    Assert-Equal 'ck_board_rates_basis,ck_board_rates_rate,ck_board_rates_source,ck_board_rates_status,ck_design_code_sequences_next,ck_designs_making,ck_designs_wastage,ck_designs_weights,ck_item_categories_hallmark,ck_item_categories_hsn,ck_item_categories_huid,ck_item_categories_kind,ck_item_categories_making,ck_item_categories_making_basis,ck_item_categories_metal,ck_item_categories_wastage,ck_locations_party,ck_locations_type,ck_metals_weight_unit,ck_purities_basis_derived,ck_purities_percent,ck_purities_rate_mode' ((Invoke-Sql "select c.conname from pg_constraint c join pg_namespace n on n.oid = c.connamespace where n.nspname = 'inventory' and c.contype = 'c' and c.conname not like 'ck\_stock\_%' and c.conname not like 'ck\_metal\_cost\_pools\_%' order by c.conname;" -Scalar -Database $InvDb) -join ',') 'check constraints (C3)'
    Assert-Equal 'false|false|true|false' (Get-InvScalar "select has_table_privilege('nexora_inventory_app','inventory.item_categories','DELETE')||'|'||has_table_privilege('nexora_inventory_app','inventory.item_categories','TRUNCATE')||'|'||has_table_privilege('nexora_inventory_app','inventory.item_categories','UPDATE')||'|'||has_table_privilege('nexora_inventory_app','inventory.board_rates','DELETE');") 'runtime grants'
    Wait-InvCatalogue
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where key in ('numbering.design.format','inventory.rate.rounding','inventory.rate.approval-required') and active;" 'nexora_config') -eq '3' } 60 'three settings registered'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($im.Company)','$($im.B1)','$($im.B2)');") -eq '3' } 60 'units known to Inventory'
    $im.Config = New-InvUser $imTag $im.Company 'config' ($imMasters + @('inventory.rate.view', 'inventory.rate.configure', 'accounts.tax.view', 'accounts.tax.configure', 'config.setting.view', 'config.setting.configure', 'accounts.coa.apply-template', 'accounts.coa.view', 'parties.supplier.view', 'parties.supplier.create', 'parties.customer.view', 'parties.customer.create'))
    $im.Viewer = New-InvUser $imTag $im.Company 'viewer' @('inventory.master.view')
    $im.Outsider = New-InvUser $imTag $im.Company 'outsider' @('accounts.tax.view')
    Assert-Equal 200 (Invoke-ImAs $im.Viewer GET 'metals').Code 'metals through the gateway'
}

Invoke-TestCase 'IM-01' 'Inventory template: the first apply creates 2 metals, 6 purities, 6 main categories and 11 categories below them and reports the 11 HSN codes the company does not have yet; the second apply changes nothing; audited once' {
    Assert-Equal 403 (Invoke-ImAs $im.Viewer POST 'apply-template').Code 'viewer refused'
    $first = Invoke-ImAs $im.Config POST 'apply-template'
    Assert-Equal '200|25|0|11' "$($first.Code)|$(@($first.Json.data.created).Count)|$(@($first.Json.data.skipped).Count)|$(@($first.Json.data.needsHsn).Count)" "first apply ($($first.Body))"
    $second = Invoke-ImAs $im.Config POST 'apply-template'
    Assert-Equal '0|25' "$(@($second.Json.data.created).Count)|$(@($second.Json.data.skipped).Count)" 'second apply changes nothing'
    $im.XAU = Get-ImMetal 'XAU'
    $im.P24 = Get-ImPurity 'XAU' '24K'
    $im.P22 = Get-ImPurity 'XAU' '22K'
    Assert-Equal '99.9|True|91.6|False|Derived' "$(Format-InvNumber $im.P24.purityPercent)|$($im.P24.isRateBasis)|$(Format-InvNumber $im.P22.purityPercent)|$($im.P22.isRateBasis)|$($im.P22.rateMode)" '24K basis, 22K derived'
    Assert-Equal '11|0' (Get-InvScalar "select count(*)||'|'||count(hsn_code) from inventory.item_categories where organization_id = '$($im.Company)';") 'categories without HSN codes'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.template-applied' and organization_id = '$($im.Company)';" 'nexora_audit') -eq '1' } 30 'template audited once'
}

Invoke-TestCase 'IM-02' 'Metals and purities: duplicate codes ignoring case 409; purity % outside (0, 100] 400; one basis per metal (moving it clears the old one); the basis cannot be deactivated or set Manual; a metal with active purities cannot be deactivated; purity % locked once a board rate uses it' {
    Assert-InvError (Invoke-ImAs $im.Config POST 'metals' @{ code = 'xau'; name = 'Duplicate gold' }) 409 'inventory.code_duplicate' 'metal xau'
    Assert-InvError (Invoke-ImAs $im.Config POST 'purities' @{ metalId = $im.XAU.id; purity = @{ code = '22k'; name = 'Dup'; purityPercent = 91.6; isRateBasis = $false; rateMode = 'Derived'; sortOrder = 9 } }) 409 'inventory.code_duplicate' 'purity 22k'
    foreach ($bad in 0, 100.5) {
        Assert-InvError (Invoke-ImAs $im.Config POST 'purities' @{ metalId = $im.XAU.id; purity = @{ code = "RT$imTag"; name = 'Bad'; purityPercent = $bad; isRateBasis = $false; rateMode = 'Derived'; sortOrder = 9 } }) 400 'inventory.purity_invalid' "purity % $bad"
    }
    $p20 = Invoke-ImAs $im.Config POST 'purities' @{ metalId = $im.XAU.id; purity = @{ code = '20K'; name = 'Gold 20K'; purityPercent = 83.3; isRateBasis = $false; rateMode = 'Manual'; sortOrder = 5 } }
    Assert-Equal 201 $p20.Code "20K manual ($($p20.Body))"
    $p22 = Get-ImPurity 'XAU' '22K'
    $moved = Invoke-ImAs $im.Config PUT "purities/$($p22.id)" @{ purity = @{ code = '22K'; name = $p22.name; purityPercent = 91.6; isRateBasis = $true; rateMode = 'Derived'; sortOrder = $p22.sortOrder }; rowVersion = $p22.rowVersion }
    Assert-Equal 200 $moved.Code "22K becomes the basis ($($moved.Body))"
    Assert-Equal '22K' (Get-InvScalar "select string_agg(code, ',') from inventory.purities where metal_id = '$($im.XAU.id)' and is_rate_basis and active;") 'exactly one basis'
    $p24 = Get-ImPurity 'XAU' '24K'
    Assert-Equal 200 (Invoke-ImAs $im.Config PUT "purities/$($p24.id)" @{ purity = @{ code = '24K'; name = $p24.name; purityPercent = 99.9; isRateBasis = $true; rateMode = 'Derived'; sortOrder = $p24.sortOrder }; rowVersion = $p24.rowVersion }).Code 'basis back to 24K'
    $p24 = Get-ImPurity 'XAU' '24K'
    Assert-InvError (Invoke-ImAs $im.Config PUT "purities/$($p24.id)/status" @{ active = $false; rowVersion = $p24.rowVersion }) 409 'inventory.basis_required' 'deactivate the basis'
    Assert-InvError (Invoke-ImAs $im.Config PUT "purities/$($p24.id)" @{ purity = @{ code = '24K'; name = $p24.name; purityPercent = 99.9; isRateBasis = $true; rateMode = 'Manual'; sortOrder = $p24.sortOrder }; rowVersion = $p24.rowVersion }) 409 'inventory.basis_required' 'basis set to Manual'
    $xau = Get-ImMetal 'XAU'
    Assert-InvError (Invoke-ImAs $im.Config PUT "metals/$($xau.id)/status" @{ active = $false; rowVersion = $xau.rowVersion }) 409 'inventory.metal_in_use' 'metal with active purities'
    $rate = Invoke-ImAs $im.Config POST 'board-rates' @{ metalId = $im.XAU.id; effectiveAt = $null; entries = @(@{ purityId = $p24.id; ratePerGram = 14462 }); note = 'RT IM-02' }
    Assert-Equal 201 $rate.Code "a board rate for 24K ($($rate.Body))"
    $p22 = Get-ImPurity 'XAU' '22K'
    Assert-InvError (Invoke-ImAs $im.Config PUT "purities/$($p22.id)" @{ purity = @{ code = '22K'; name = $p22.name; purityPercent = 91.7; isRateBasis = $false; rateMode = 'Derived'; sortOrder = $p22.sortOrder }; rowVersion = $p22.rowVersion }) 409 'inventory.purity_in_use' '22K % after a derived rate'
    $im.P22 = $p22
    # G3-C3 R-C3-a: the basis may be deactivated when it is the metal's last active purity; then the metal can be deactivated.
    $metal = Invoke-ImAs $im.Config POST 'metals' @{ code = "RTM$imTag"; name = 'RT platinum' }
    Assert-Equal 201 $metal.Code "metal RTM ($($metal.Body))"
    $only = Invoke-ImAs $im.Config POST 'purities' @{ metalId = $metal.Json.data.id; purity = @{ code = '950'; name = 'Pt 950'; purityPercent = 95; isRateBasis = $true; rateMode = 'Derived'; sortOrder = 1 } }
    Assert-Equal 201 $only.Code "its only purity is the basis ($($only.Body))"
    Assert-Equal 200 (Invoke-ImAs $im.Config PUT "purities/$($only.Json.data.id)/status" @{ active = $false; rowVersion = $only.Json.data.rowVersion }).Code 'last active purity (the basis) deactivated'
    $m = Get-ImMetal "RTM$imTag"
    Assert-Equal 200 (Invoke-ImAs $im.Config PUT "metals/$($m.id)/status" @{ active = $false; rowVersion = $m.rowVersion }).Code 'metal without active purities deactivated'
}

Invoke-TestCase 'IM-03' 'Categories: Jewellery needs a metal and purity, Stone none; making % over 100 400; HSN / SAC checked against the company tax configuration (unknown, inactive, SAC on goods -> 400 inventory.hsn_invalid; tax code of the other kind -> 400 inventory.tax_code_invalid); a valid category saves; HUID only for jewellery' {
    Assert-Equal 200 (Invoke-InvAs $im.Config POST "$imTaxApi/codes/apply-template").Code 'GST template in Accounting Configuration'
    $hsn = @((Invoke-InvAs $im.Config GET "$imTaxApi/hsn").Json.data)
    $codes = @((Invoke-InvAs $im.Config GET "$imTaxApi/codes").Json.data)
    $im.Hsn = @($hsn | Where-Object { $_.kind -eq 'HSN' -and $_.active })[0]
    $im.Sac = @($hsn | Where-Object { $_.kind -eq 'SAC' -and $_.active })[0]
    $im.GoodsCode = @($codes | Where-Object { $_.kind -eq 'Goods' -and $_.active })[0]
    $im.ServiceCode = @($codes | Where-Object { $_.kind -eq 'Service' -and $_.active })[0]
    $inactive = Invoke-InvAs $im.Config POST "$imTaxApi/hsn" @{ code = '711790'; kind = 'HSN'; description = "RT inactive $imTag"; defaultTaxCodeId = $im.GoodsCode.id }
    Assert-Equal 201 $inactive.Code "HSN 711790 ($($inactive.Body))"
    Assert-Equal 200 (Invoke-InvAs $im.Config POST "$imTaxApi/hsn/$($inactive.Json.data.id)/deactivate" @{ rowVersion = $inactive.Json.data.rowVersion }).Code 'HSN 711790 deactivated'
    # The refusals below must see the deactivation: give HsnCodeChangedV1 time to reach Inventory (sub-second normally).
    Start-Sleep -Seconds 3
    Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RT1$imTag" 'Jewellery' @{ metalId = $null; purityId = $null })) 400 'inventory.purity_invalid' 'jewellery without metal'
    Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RT2$imTag" 'Jewellery' @{ makingBasis = 'PercentOfMetal'; makingValue = 150 })) 400 'inventory.pricing_invalid' 'making 150 %'
    Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RT3$imTag" 'Jewellery' @{ hsnCode = '9999' })) 400 'inventory.hsn_invalid' 'unknown HSN'
    Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RT4$imTag" 'Jewellery' @{ hsnCode = '711790' })) 400 'inventory.hsn_invalid' 'inactive HSN'
    Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RT5$imTag" 'Jewellery' @{ hsnCode = $im.Sac.code })) 400 'inventory.hsn_invalid' 'SAC on goods'
    Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RT6$imTag" 'Jewellery' @{ hsnCode = $im.Hsn.code; taxCodeId = $im.ServiceCode.id })) 400 'inventory.tax_code_invalid' 'service tax code on goods'
    Assert-Equal 0 ([int](Get-InvScalar "select count(*) from inventory.item_categories where organization_id = '$($im.Company)' and code like 'RT_$imTag';")) 'nothing saved by the refusals'
    $ok = Invoke-ImSaveAfterTaxChange { Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RTRING$imTag" 'Jewellery' @{ hsnCode = $im.Hsn.code }) } 201
    Assert-Equal 201 $ok.Code "valid jewellery category ($($ok.Body))"
    $im.Ring = $ok.Json.data
    $svc = Invoke-ImSaveAfterTaxChange { Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RTSVC$imTag" 'Service' @{ hsnCode = $im.Sac.code; taxCodeId = $im.ServiceCode.id }) } 201
    Assert-Equal 201 $svc.Code "service category with SAC ($($svc.Body))"
    $im.Svc = $svc.Json.data
    Assert-Equal 'False|' "$($svc.Json.data.huidRequired)|$($svc.Json.data.metalId)" 'service: no HUID, no metal'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'IM-03b' 'Outage: Accounting Configuration stopped and the cached tax catalogue expired -> a category save with an HSN code answers 503 dependency_unavailable and saves nothing; a save without tax references still works' {
        # Inventory keeps the company's tax catalogue for Inventory:TaxCatalogCacheSeconds (R-C3-b backstop); wait it out.
        $invSettings = Get-Content (Join-Path $NexoraApiRoot 'src\Services\Inventory\Nexora.Inventory.Api\appsettings.json') -Raw | ConvertFrom-Json
        $cacheSeconds = [int] $invSettings.Inventory.TaxCatalogCacheSeconds
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7151) } 30 'Accounting Configuration stopped'
            Start-Sleep -Seconds ($cacheSeconds + 2)
            Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RTOUT$imTag" 'Jewellery' @{ hsnCode = $im.Hsn.code })) 503 'dependency_unavailable' 'save with HSN while Accounting Configuration is down'
            Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.item_categories where code = 'RTOUT$imTag';") 'nothing saved'
            Assert-Equal 201 (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RTSTONE$imTag" 'Stone')).Code 'save without tax references'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
    }
}

Invoke-TestCase 'IM-04' 'Tax usage: Accounting Configuration refuses to deactivate an HSN code or a tax code an active category uses (409 tax.hsn_in_use / tax.code_in_use); after the category changes or is deactivated the deactivation succeeds' {
    $newHsn = Invoke-InvAs $im.Config POST "$imTaxApi/hsn" @{ code = '711610'; kind = 'HSN'; description = "RT usage $imTag"; defaultTaxCodeId = $im.GoodsCode.id }
    Assert-Equal 201 $newHsn.Code "HSN 711610 ($($newHsn.Body))"
    $newCode = Invoke-InvAs $im.Config POST "$imTaxApi/codes" @{ code = "RTU$imTag"; name = 'RT usage code'; kind = 'Goods'; treatment = 'Taxable'; effectiveFrom = '2017-07-01'; ratePercent = 3; cessPercent = $null }
    Assert-Equal 201 $newCode.Code "tax code RTU ($($newCode.Body))"
    $cat = Invoke-ImSaveAfterTaxChange { Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "RTUSE$imTag" 'Jewellery' @{ hsnCode = '711610'; taxCodeId = $newCode.Json.data.id }) } 201
    Assert-Equal 201 $cat.Code "category using both ($($cat.Body))"
    $catId = $cat.Json.data.id
    Wait-Until { (Get-ImUsage $catId) -eq "711610|$($newCode.Json.data.id)|true" } 60 'usage projected into Accounting Configuration'
    $hsnRow = (Invoke-InvAs $im.Config GET "$imTaxApi/hsn").Json.data | Where-Object code -eq '711610'
    Assert-InvError (Invoke-InvAs $im.Config POST "$imTaxApi/hsn/$($hsnRow.id)/deactivate" @{ rowVersion = $hsnRow.rowVersion }) 409 'tax.hsn_in_use' 'HSN used by the category'
    $codeRow = (Invoke-InvAs $im.Config GET "$imTaxApi/codes").Json.data | Where-Object code -eq "RTU$imTag"
    Assert-InvError (Invoke-InvAs $im.Config POST "$imTaxApi/codes/$($codeRow.id)/deactivate" @{ rowVersion = $codeRow.rowVersion }) 409 'tax.code_in_use' 'tax code used by the category'
    Assert-Equal 200 (Set-ImCategory $catId @{ hsnCode = $im.Hsn.code; taxCodeId = $null }).Code 'category moved to the template HSN, no override'
    Wait-Until { (Get-ImUsage $catId) -eq "$($im.Hsn.code)|-|true" } 60 'usage updated'
    Assert-Equal 200 (Invoke-InvAs $im.Config POST "$imTaxApi/hsn/$($hsnRow.id)/deactivate" @{ rowVersion = $hsnRow.rowVersion }).Code 'HSN 711610 deactivated once unused'
    Assert-Equal 200 (Invoke-InvAs $im.Config POST "$imTaxApi/codes/$($codeRow.id)/deactivate" @{ rowVersion = $codeRow.rowVersion }).Code 'tax code deactivated once unused'
    $c = Get-ImCategory "RTUSE$imTag"
    Assert-Equal 200 (Invoke-ImAs $im.Config PUT "categories/$catId/status" @{ active = $false; rowVersion = $c.rowVersion }).Code 'category deactivated'
    Wait-Until { (Get-ImUsage $catId) -eq "$($im.Hsn.code)|-|false" } 60 'usage inactive'
}

Invoke-TestCase 'IM-05' 'Designs: a blank code is numbered from numbering.design.format (YOA-D-nnnnn); a typed code is kept; duplicates ignoring case 409; only active jewellery categories; weight from > to 400; a category with active designs cannot be deactivated' {
    $body = @{ code = $null; name = 'RT design one'; categoryId = $im.Ring.id; estNetWeightMin = 8.5; estNetWeightMax = 10; makingValue = $null; wastagePercent = $null; notes = $null }
    $first = Invoke-ImAs $im.Config POST 'designs' $body
    Assert-Equal 201 $first.Code "generated code ($($first.Body))"
    Assert-True ($first.Json.data.code -match '^YOA-D-\d{5}$') "code from the format ($($first.Json.data.code))"
    $second = Invoke-ImAs $im.Config POST 'designs' (Merge-ImBody $body @{ name = 'RT design two' })
    Assert-Equal ([int]($first.Json.data.code.Substring(6)) + 1) ([int]($second.Json.data.code.Substring(6))) 'next number'
    $typed = Invoke-ImAs $im.Config POST 'designs' (Merge-ImBody $body @{ code = "RT-D-$imTag" })
    Assert-Equal "201|RT-D-$imTag" "$($typed.Code)|$($typed.Json.data.code)" 'typed code kept'
    Assert-InvError (Invoke-ImAs $im.Config POST 'designs' (Merge-ImBody $body @{ code = "rt-d-$imTag" })) 409 'inventory.code_duplicate' 'duplicate ignoring case'
    $stone = Get-ImCategory 'STONE'
    Assert-InvError (Invoke-ImAs $im.Config POST 'designs' (Merge-ImBody $body @{ categoryId = $stone.id })) 400 'inventory.category_invalid' 'stone category'
    Assert-InvError (Invoke-ImAs $im.Config POST 'designs' (Merge-ImBody $body @{ estNetWeightMin = 12; estNetWeightMax = 10 })) 400 'inventory.weight_invalid' 'weight from > to'
    $ring = Get-ImCategory "RTRING$imTag"
    Assert-InvError (Invoke-ImAs $im.Config PUT "categories/$($ring.id)/status" @{ active = $false; rowVersion = $ring.rowVersion }) 409 'inventory.category_in_use' 'category with active designs'
    $found = @((Invoke-ImAs $im.Viewer GET "designs?q=$([uri]::EscapeDataString("design two"))").Json.data)
    Assert-Equal 1 $found.Count 'search by name'
}

Invoke-TestCase 'IM-09' 'Images: PNG / JPEG on a design and a category through the Document service; thumbnails at most 256 px and upright, newest per record in one request, neither logged nor audited; PDF, wrong content, viewer, outsider and unknown record refused; removal deletes picture and thumbnail' {
    $design = @((Invoke-ImAs $im.Config GET "designs?q=RT-D-$imTag").Json.data)[0]
    $png = New-ImPicture 800 400
    $first = Send-ImImage $im.Config 'inventory.design' $design.id 'front.png' $png
    Assert-Equal 201 $first.Code "PNG on a design ($($first.Body))"
    Wait-Until { @((Get-ImThumbnails $im.Viewer 'inventory.design' @($design.id)).Json.data.thumbnails).Count -eq 1 } 60 'thumbnail made after the virus check'
    Assert-Equal '256x128|R|B' (Get-ImLook @((Get-ImThumbnails $im.Viewer 'inventory.design' @($design.id)).Json.data.thumbnails)[0].data) 'scaled to 256 px'

    # EXIF orientation 6 (phone held upright): the stored red left half is shown on top.
    $second = Send-ImImage $im.Config 'inventory.design' $design.id 'phone.jpg' (New-ImPicture 800 400 'Jpeg' 6)
    Assert-Equal 201 $second.Code "rotated JPEG ($($second.Body))"
    Wait-Until { @((Get-ImThumbnails $im.Viewer 'inventory.design' @($design.id)).Json.data.thumbnails)[0].documentId -eq $second.Json.data.id } 60 'newest image is the thumbnail'
    Assert-Equal '128x256|R|B' (Get-ImLook @((Get-ImThumbnails $im.Viewer 'inventory.design' @($design.id)).Json.data.thumbnails)[0].data) 'turned upright'
    Assert-Equal 2 @((Get-ImThumbnails $im.Viewer 'inventory.design' @($design.id) $false).Json.data.thumbnails).Count 'all images of one record'

    $category = Send-ImImage $im.Config 'inventory.category' $im.Ring.id 'ring.png' (New-ImPicture 60 40)
    Assert-Equal 201 $category.Code "PNG on a category ($($category.Body))"
    Wait-Until { @((Get-ImThumbnails $im.Viewer 'inventory.category' @($im.Ring.id, $im.Svc.id)).Json.data.thumbnails).Count -eq 1 } 60 'category thumbnail, none for a category without image'
    Assert-Equal '60x40|R|B' (Get-ImLook @((Get-ImThumbnails $im.Viewer 'inventory.category' @($im.Ring.id)).Json.data.thumbnails)[0].data) 'small pictures are not enlarged'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from document.document_access_log where document_id in ('$($first.Json.data.id)', '$($second.Json.data.id)', '$($category.Json.data.id)');" 'nexora_document') 'thumbnails are not downloads'

    $pdf = [Text.Encoding]::ASCII.GetBytes("%PDF-1.4`n%%EOF`n")
    Assert-InvError (Send-ImImage $im.Config 'inventory.design' $design.id 'sheet.pdf' $pdf) 400 'document.invalid' 'PDF refused'
    Assert-InvError (Send-ImImage $im.Config 'inventory.design' $design.id 'fake.png' $pdf) 400 'document.invalid' 'PDF named .png refused'
    Assert-Equal 403 (Send-ImImage $im.Viewer 'inventory.design' $design.id 'v.png' $png).Code 'viewer cannot attach'
    Assert-Equal 403 (Invoke-InvAs $im.Viewer DELETE "$GatewayUrl/api/v1/documents/$($first.Json.data.id)" @{ reason = 'not allowed' }).Code 'viewer cannot remove'
    Assert-Equal 404 (Send-ImImage $im.Config 'inventory.design' ([guid]::NewGuid().ToString()) 'x.png' $png).Code 'unknown design'
    Assert-Equal 404 (Send-ImImage $im.Config 'inventory.category' $design.id 'x.png' $png).Code 'a design is no category'
    Assert-Equal '200|0' "$((Get-ImThumbnails $im.Outsider 'inventory.design' @($design.id)).Code)|$(@((Get-ImThumbnails $im.Outsider 'inventory.design' @($design.id)).Json.data.thumbnails).Count)" 'outsider sees no thumbnail'
    Assert-Equal 403 (Invoke-InvAs $im.Outsider GET "$GatewayUrl/api/v1/documents?ownerType=inventory.design&ownerId=$($design.id)").Code 'outsider cannot list'
    Assert-InvError (Get-ImThumbnails $im.Config 'accounts.journal' @($design.id)) 400 'document.invalid' 'journals have no thumbnails'

    $key = Get-SqlScalar "select thumbnail_key from document.documents where id = '$($second.Json.data.id)';" 'nexora_document'
    $file = @(Get-ChildItem (Join-Path $env:TEMP 'nexora-runtime-tests\documents'), (Join-Path $env:LOCALAPPDATA 'Nexora\documents') -Recurse -File -Filter (Split-Path $key -Leaf) -ErrorAction SilentlyContinue)
    Assert-Equal 1 $file.Count 'thumbnail in the file store'
    Assert-Equal 200 (Invoke-InvAs $im.Config DELETE "$GatewayUrl/api/v1/documents/$($second.Json.data.id)" @{ reason = 'RT replaced' }).Code 'newest image removed'
    Assert-True (-not (Test-Path $file[0].FullName)) 'its thumbnail file is deleted'
    Assert-Equal $first.Json.data.id @((Get-ImThumbnails $im.Viewer 'inventory.design' @($design.id)).Json.data.thumbnails)[0].documentId 'the previous image is the thumbnail again'
}

Invoke-TestCase 'IM-10' 'Main categories: template groups (Gold with 5 subcategories, Diamond empty); create, duplicate code 409, rename seen on category and design; the same name under two main categories; unknown or inactive main category 400; in use 409; viewer refused; order, audit, image' {
    $mains = @((Invoke-ImAs $im.Viewer GET 'main-categories').Json.data)
    Assert-Equal 'GOLD:5,DIAMOND:0,SILVER:1,METAL:2,STONE:1,SERVICE:2' (@($mains | ForEach-Object { "$($_.code):$($_.subcategories)" }) -join ',') 'template main categories in order'
    Assert-Equal 'Gold' (Get-ImCategory 'CHAIN').mainCategoryName 'CHAIN is below Gold'
    $diamond = @($mains | Where-Object code -eq 'DIAMOND')[0]
    Assert-Equal 403 (Invoke-ImAs $im.Viewer POST 'main-categories' @{ code = 'X'; name = 'X'; sortOrder = 0 }).Code 'viewer cannot create'
    Assert-Equal 403 (Invoke-ImAs $im.Outsider GET 'main-categories').Code 'outsider cannot read'
    Assert-InvError (Invoke-ImAs $im.Config POST 'main-categories' @{ code = 'gold'; name = 'Again'; sortOrder = 0 }) 409 'inventory.code_duplicate' 'duplicate ignoring case'

    $chain = Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "DIA-CHAIN$imTag" 'Jewellery' @{ name = 'Chains'; mainCategoryId = $diamond.id; makingValue = 900 })
    Assert-Equal '201|Diamond|Chains' "$($chain.Code)|$($chain.Json.data.mainCategoryName)|$($chain.Json.data.name)" "Chains below Diamond ($($chain.Body))"
    Assert-InvError (Invoke-ImAs $im.Config POST 'categories' (New-ImCategoryBody "BAD$imTag" 'Jewellery' @{ mainCategoryId = [guid]::NewGuid().ToString() })) 400 'inventory.main_category_invalid' 'unknown main category'
    $list = @((Invoke-ImAs $im.Config GET 'categories').Json.data)
    $order = @($list | ForEach-Object { if ($_.mainCategoryCode) { $_.mainCategoryCode } else { '-' } } | Select-Object -Unique) -join ','
    Assert-Equal 'GOLD,DIAMOND,SILVER,METAL,STONE,SERVICE,-' $order 'categories in the order of their main categories, not grouped last'

    $design = Invoke-ImAs $im.Config POST 'designs' @{ code = "DD-$imTag"; name = 'RT diamond chain'; categoryId = $chain.Json.data.id; estNetWeightMin = $null; estNetWeightMax = $null; makingValue = $null; wastagePercent = $null; notes = $null }
    Assert-Equal '201|Diamond' "$($design.Code)|$($design.Json.data.mainCategoryName)" 'design shows the main category'
    $diamond = @((Invoke-ImAs $im.Config GET 'main-categories').Json.data | Where-Object code -eq 'DIAMOND')[0]
    Assert-InvError (Invoke-ImAs $im.Config PUT "main-categories/$($diamond.id)/status" @{ active = $false; rowVersion = $diamond.rowVersion }) 409 'inventory.main_category_in_use' 'main category with active subcategories'
    $renamed = Invoke-ImAs $im.Config PUT "main-categories/$($diamond.id)" @{ category = @{ code = 'DIAMOND'; name = 'Diamonds'; sortOrder = $diamond.sortOrder }; rowVersion = $diamond.rowVersion }
    Assert-Equal '200|1' "$($renamed.Code)|$($renamed.Json.data.subcategories)" "renamed ($($renamed.Body))"
    Assert-Equal 409 (Invoke-ImAs $im.Config PUT "main-categories/$($diamond.id)" @{ category = @{ code = 'DIAMOND'; name = 'Old'; sortOrder = 0 }; rowVersion = $diamond.rowVersion }).Code 'stale row version'
    Assert-Equal 'Diamonds' @((Invoke-ImAs $im.Viewer GET "designs?q=DD-$imTag").Json.data)[0].mainCategoryName 'new name on the design'

    $empty = Invoke-ImAs $im.Config POST 'main-categories' @{ code = "M$imTag"; name = 'RT empty'; sortOrder = 99 }
    Assert-Equal 201 $empty.Code "main category without subcategories ($($empty.Body))"
    Assert-Equal 200 (Invoke-ImAs $im.Config PUT "main-categories/$($empty.Json.data.id)/status" @{ active = $false; rowVersion = $empty.Json.data.rowVersion }).Code 'deactivated'
    Assert-InvError (Set-ImCategory $chain.Json.data.id @{ mainCategoryId = $empty.Json.data.id }) 400 'inventory.main_category_invalid' 'inactive main category'
    Assert-Equal 200 (Set-ImCategory $chain.Json.data.id @{ mainCategoryId = $null }).Code 'taken out of its main category'
    Assert-Equal 200 (Set-ImCategory $chain.Json.data.id @{ mainCategoryId = $diamond.id }).Code 'and back'
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'inventory.main-category.updated' and entity_id = '$($diamond.id)';" 'nexora_audit') -eq 1 } 30 'rename audited'
    Assert-Equal 'false|false|true' (Get-InvScalar "select has_table_privilege('nexora_inventory_app','inventory.main_categories','DELETE')||'|'||has_table_privilege('nexora_inventory_app','inventory.main_categories','TRUNCATE')||'|'||has_table_privilege('nexora_inventory_app','inventory.main_categories','UPDATE');") 'runtime grants'

    $image = Send-ImImage $im.Config 'inventory.main-category' $diamond.id 'diamond.png' (New-ImPicture 300 300)
    Assert-Equal 201 $image.Code "image on a main category ($($image.Body))"
    Wait-Until { @((Get-ImThumbnails $im.Viewer 'inventory.main-category' @($diamond.id)).Json.data.thumbnails).Count -eq 1 } 60 'its thumbnail'
}

Invoke-TestCase 'IM-06' 'Warehouses and locations: a unit outside the company 400; TRANSIT created with the warehouse; duplicate warehouse code 409; a karigar location needs an active job-worker supplier (customer 400); a user scoped to B1 sees only B1 rows' {
    Assert-InvError (Invoke-ImAs $im.Config POST 'warehouses' @{ unitId = $im.Enterprise; code = "RTX$imTag"; name = 'Outside' }) 400 'inventory.unit_invalid' 'enterprise unit'
    $w1 = Invoke-ImAs $im.Config POST 'warehouses' @{ unitId = $im.B1; code = "W1$imTag"; name = 'RT B1 warehouse' }
    Assert-Equal 201 $w1.Code "B1 warehouse ($($w1.Body))"
    $w2 = Invoke-ImAs $im.Config POST 'warehouses' @{ unitId = $im.B2; code = "W2$imTag"; name = 'RT B2 warehouse' }
    Assert-Equal 201 $w2.Code "B2 warehouse ($($w2.Body))"
    Assert-InvError (Invoke-ImAs $im.Config POST 'warehouses' @{ unitId = $im.B2; code = "w1$imTag"; name = 'Dup' }) 409 'inventory.code_duplicate' 'duplicate warehouse code'
    Assert-Equal 'TRANSIT|InTransit' (Get-InvScalar "select code||'|'||type from inventory.locations where warehouse_id = '$($w1.Json.data.id)';") 'TRANSIT location'
    Assert-Equal 200 (Invoke-InvAs $im.Config POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart for parties'
    $receivable = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($im.Company)' and code = '1121';" 'nexora_acct_config'
    $payable = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($im.Company)' and code = '2111';" 'nexora_acct_config'
    $karigar = Invoke-InvAs $im.Config POST "$GatewayUrl/api/v1/parties" @{ code = "K$imTag"; name = 'RT karigar'; partyType = 'Supplier'; supplierType = 'JobWorker'; payableAccountId = $payable; stateCode = '32'; terms = @{ creditDays = 0 } }
    Assert-Equal 201 $karigar.Code "karigar party ($($karigar.Body))"
    $customer = Invoke-InvAs $im.Config POST "$GatewayUrl/api/v1/parties" @{ code = "C$imTag"; name = 'RT customer'; partyType = 'Customer'; receivableAccountId = $receivable; stateCode = '32'; terms = @{ creditDays = 0 } }
    Assert-Equal 201 $customer.Code "customer party ($($customer.Body))"
    Assert-InvError (Invoke-ImAs $im.Config POST 'locations' @{ warehouseId = $w1.Json.data.id; code = 'KX'; name = 'Wrong party'; type = 'Karigar'; partyId = $customer.Json.data.id }) 400 'inventory.party_invalid' 'customer as karigar'
    $k = Invoke-ImAs $im.Config POST 'locations' @{ warehouseId = $w1.Json.data.id; code = 'K1'; name = 'RT karigar desk'; type = 'Karigar'; partyId = $karigar.Json.data.id }
    Assert-Equal '201|RT karigar' "$($k.Code)|$($k.Json.data.partyName)" "karigar location ($($k.Body))"
    Assert-Equal 201 (Invoke-ImAs $im.Config POST 'locations' @{ warehouseId = $w2.Json.data.id; code = 'SR'; name = 'RT showroom'; type = 'Showroom'; partyId = $null }).Code 'B2 showroom'
    $im.BranchUser = New-InvUser $imTag $im.Company 'branch' @('inventory.master.view')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($im.BranchUser.Id)/data-scopes?organizationId=$($im.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $im.B1; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope B1 ($($scope.Body))"
    Wait-Until { @((Invoke-ImAs $im.BranchUser GET 'warehouses').Json.data | ForEach-Object code) -join ',' -eq "W1$imTag" } 30 'B1 user sees only the B1 warehouse'
    Assert-Equal 'K1,TRANSIT' (@((Invoke-ImAs $im.BranchUser GET 'locations').Json.data | ForEach-Object code | Sort-Object) -join ',') 'and only its locations'
    Assert-Equal 2 @((Invoke-ImAs $im.Config GET 'warehouses').Json.data).Count 'company-wide user sees both'
}

Invoke-TestCase 'IM-07' 'Permissions, audit, events: viewer cannot change, outsider cannot read (403, audited); changes audited with previous and new values; CategoryLookup with a user token, refused without the permission and for anonymous callers' {
    Assert-Equal 403 (Invoke-ImAs $im.Viewer POST 'metals' @{ code = 'XPT'; name = 'Platinum' }).Code 'viewer cannot create'
    foreach ($path in 'metals', 'categories', 'designs', 'warehouses', 'locations', 'form/units') {
        Assert-Equal 403 (Invoke-ImAs $im.Outsider GET $path).Code "outsider refused on $path"
    }
    Wait-Until { [int](Get-SqlScalar "select count(*) from audit.audit_records where action = 'authz.permission.denied' and user_id = '$($im.Outsider.Id)';" 'nexora_audit') -ge 1 } 30 'denials audited'
    Assert-Equal 200 (Set-ImCategory $im.Ring.id @{ wastagePercent = 7 }).Code 'wastage 5 -> 7'
    Wait-Until { (Get-SqlScalar "select trim_scale((previous_values->>'wastagePercent')::numeric)::text||'|'||trim_scale((new_values->>'wastagePercent')::numeric)::text from audit.audit_records where action = 'inventory.category.updated' and entity_id = '$($im.Ring.id)' order by occurred_at desc limit 1;" 'nexora_audit') -eq '5|7' } 30 'update audited with previous and new values'
    $probe = Invoke-InvProbe 'categories' $im.Viewer.Token @($im.Company, "$($im.Ring.id)")
    Assert-Equal "OK:RTRING${imTag}:Jewellery:22K:$($im.Hsn.code)" $probe['categories'] 'CategoryLookup with a user token'
    Assert-True ((Invoke-InvProbe 'categories' $im.Outsider.Token @($im.Company, '-'))['categories'] -like 'PermissionDenied*') 'outsider refused'
    Assert-True ((Invoke-InvProbe 'categories' 'not-a-token' @($im.Company, '-'))['categories'] -like 'Unauthenticated*') 'invalid token refused'
    Wait-Until { (Get-ImUsage $im.Svc.id) -eq "$($im.Sac.code)|$($im.ServiceCode.id)|true" } 60 'ItemCategoryChangedV1 of the service category projected'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'IM-08' 'Outage: Inventory stopped -> inventory endpoints 503 through the gateway, tax endpoints unaffected; Accounting Configuration stopped while a category changes -> the queued ItemCategoryChangedV1 is applied after its restart' {
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) } 30 'Inventory stopped'
            $r = Invoke-ImAs $im.Viewer GET 'metals'
            Assert-True ($r.Code -in 502, 503) "inventory endpoints unavailable through the gateway ($($r.Code))"
            Assert-Equal 200 (Invoke-InvAs $im.Config GET "$imTaxApi/codes").Code 'Accounting Configuration unaffected'
        }
        finally {
            if ($stopped) {
                $script:inventoryService = Start-TestService 'inventory' $InventoryProject 7221 $inventorySettings
                Wait-Until { (Invoke-Api GET "$InventoryUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Inventory readiness after restart'
            }
        }
        $stopped = $false
        try {
            Stop-TestService $script:acctCfgService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7151) } 30 'Accounting Configuration stopped'
            $svc = Get-ImCategory "RTSVC$imTag"
            Assert-Equal 200 (Invoke-ImAs $im.Config PUT "categories/$($svc.id)/status" @{ active = $false; rowVersion = $svc.rowVersion }).Code 'service category deactivated (no tax check needed)'
        }
        finally {
            if ($stopped) {
                $script:acctCfgService = Start-TestService 'acctcfg' (Join-Path $NexoraApiRoot 'src\Services\AccountingConfig\Nexora.AccountingConfig.Api') 7151 $testRetries
                Wait-Until { (Invoke-Api GET "$AcctCfgUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Accounting Configuration readiness after restart'
            }
        }
        Wait-Until { (Get-ImUsage $im.Svc.id) -like '*|false' } 90 'queued event applied after the restart'
    }
}
