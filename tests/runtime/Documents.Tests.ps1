<#
.SYNOPSIS
    Document service runtime tests (Phase 3 C9, DocumentManagement.md). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    DM-00..DM-10: schema and catalogues, upload to a draft journal (Pending -> Clean), validation (type, signature, size
    from the company setting, 20 per journal), download (content, headers, access log, audit), removal only while Draft,
    posted journals need accounts.journal.attach, cancelled journals refuse, access by company and permission, infected
    files (Development scanner detects the EICAR marker) deleted and the uploader notified, attachment counts in the
    journal list, file-name sanitising. With -IncludeOutageTests: DM-11 Engine stopped, DM-12 Document stopped.

    Requests go to the Document service directly (7201) so the gateway's per-second limit does not interfere; DM-01 also
    uses the gateway. Files of the run are stored under %TEMP%\nexora-runtime-tests\documents.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

Add-Type -AssemblyName System.Net.Http
$dmTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$dm = @{}
$dmJournals = "$GatewayUrl/api/v1/accounts/journals"
$dmDocs = "$DocumentUrl/api/v1/documents"
$dmPdf = [Text.Encoding]::ASCII.GetBytes("%PDF-1.4`n1 0 obj<<>>endobj`ntrailer<<>>`n%%EOF`n")
$dmPng = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52)
$dmClerkPermissions = @('accounts.journal.view', 'accounts.journal.create', 'accounts.journal.edit', 'accounts.journal.submit', 'accounts.journal.post', 'accounts.journal.cancel')

function Get-DmScalar([string] $Sql) { Get-SqlScalar $Sql 'nexora_document' }

function New-DmUser([string] $Name, [string[]] $Permissions, [string] $Company = $dm.Company) {
    $username = "rt.$dmTag.$Name"
    $r = Invoke-Api POST "$UserAdminUrl/api/v1/users" (@{ username = $username; email = "$username@rt.nexora.local"; firstName = 'RT'; lastName = $Name; organizationIds = @($Company); defaultOrganizationId = $Company } | ConvertTo-Json -Compress)
    Assert-Equal 201 $r.Code "create $username ($($r.Body))"
    $id = $r.Json.data.id
    Wait-Until { (Get-SqlScalar "select identity_status from useradmin.users where id = '$id';" 'nexora_useradmin') -eq 'Provisioned' } 60 "provisioning of $username"
    if (@($Permissions).Count -gt 0) {
        $role = (Invoke-Api POST "$UserAdminUrl/api/v1/roles" (@{ code = "RT_DM_$($dmTag)_$Name".ToUpper(); name = "RT documents $dmTag $Name" } | ConvertTo-Json -Compress)).Json.data
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/roles/$($role.id)/permissions" (@{ permissionKeys = @($Permissions); rowVersion = $role.rowVersion } | ConvertTo-Json -Compress)).Code "permissions of $Name"
        Assert-Equal 200 (Invoke-Api PUT "$UserAdminUrl/api/v1/users/$id/roles" (@{ organizationId = $Company; roleIds = @($role.id) } | ConvertTo-Json -Compress)).Code "role of $Name"
    }
    $password = New-PolicyPassword
    Invoke-Sql "update identity.user_credentials set password_hash = '$(New-PasswordHashV3 $password)', must_change_password = false where user_id = '$id';" -Database 'nexora_identity' | Out-Null
    $login = Invoke-Login $username $password
    Assert-Equal 200 $login.Code "login of $username"
    [pscustomobject]@{ Id = $id; Username = $username; Token = $login.Json.data.accessToken }
}

function Invoke-DmAs($User, [string] $Method, [string] $Url, $Body = $null) {
    $json = if ($null -eq $Body) { $null } else { $Body | ConvertTo-Json -Compress -Depth 8 }
    Invoke-Api $Method $Url $json @{ Authorization = "Bearer $($User.Token)" } -NoAuth
}

function New-DmCompany([string] $Code) {
    $types = @{}; foreach ($t in (Invoke-Api GET "$UserAdminUrl/api/v1/organization-unit-types").Json.data) { $types[$t.code] = $t.id }
    $root = Get-SqlScalar "select id from useradmin.organization_units where parent_id is null;" 'nexora_useradmin'
    (Invoke-Api POST "$UserAdminUrl/api/v1/organizations" (@{ typeId = $types['COMPANY']; parentId = $root; code = $Code; name = "RT documents $Code"; baseCurrencyCode = 'USD' } | ConvertTo-Json -Compress)).Json.data.id
}

function New-DmJournal($User = $dm.Clerk) {
    $body = [ordered]@{ journalDate = '2026-01-15'; narration = "RT documents $dmTag"; lines = @(
            [ordered]@{ ledgerAccountId = $dm.Salaries; debit = 100; credit = 0; description = 'RT' },
            [ordered]@{ ledgerAccountId = $dm.Cash; debit = 0; credit = 100; description = 'RT' }) }
    $r = Invoke-DmAs $User POST $dmJournals $body
    Assert-Equal 201 $r.Code "draft ($($r.Body))"
    $r.Json.data
}

function Get-DmJournal([string] $Id, $User = $dm.Clerk) { (Invoke-DmAs $User GET "$dmJournals/$Id").Json.data }

function Submit-DmAndPost([string] $Id) {
    $j = Get-DmJournal $Id
    Assert-Equal 200 (Invoke-DmAs $dm.Clerk POST "$dmJournals/$Id/submit" @{ rowVersion = $j.rowVersion }).Code 'submit'
    Wait-Until { (Get-DmJournal $Id).status -eq 'Approved' } 30 'approved automatically'
    $j = Get-DmJournal $Id
    $r = Invoke-DmAs $dm.Clerk POST "$dmJournals/$Id/post" @{ rowVersion = $j.rowVersion }
    Assert-Equal 200 $r.Code "post ($($r.Body))"
}

# Multipart upload (Windows PowerShell 5.1 has no -Form): ownerType, ownerId, file.
function Send-DmUpload($User, [string] $JournalId, [string] $Name, [byte[]] $Bytes, [string] $Url = $dmDocs) {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $User.Token)
        $form = New-Object System.Net.Http.MultipartFormDataContent
        $form.Add((New-Object System.Net.Http.StringContent('accounts.journal')), 'ownerType')
        $form.Add((New-Object System.Net.Http.StringContent($JournalId)), 'ownerId')
        $form.Add((New-Object System.Net.Http.ByteArrayContent(, $Bytes)), 'file', $Name)
        $response = $client.PostAsync($Url, $form).Result
        $body = $response.Content.ReadAsStringAsync().Result
        $json = $null; try { $json = $body | ConvertFrom-Json } catch { }
        [pscustomobject]@{ Code = [int]$response.StatusCode; Body = $body; Json = $json }
    }
    finally { $client.Dispose() }
}

function Get-DmDownload($User, [string] $Id) {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $User.Token)
        $response = $client.GetAsync("$dmDocs/$Id/content").Result
        [pscustomobject]@{ Code = [int]$response.StatusCode; Bytes = $response.Content.ReadAsByteArrayAsync().Result
            Disposition = "$($response.Content.Headers.ContentDisposition)"; NoSniff = (@($response.Headers.GetValues('X-Content-Type-Options')) -join ',') }
    }
    finally { $client.Dispose() }
}

function Wait-DmStatus([string] $Id, [string] $Status) {
    Wait-Until { (Get-DmScalar "select scan_status from document.documents where id = '$Id';") -eq $Status } 60 "document $Id $Status"
}

function Get-DmActiveCount([string] $JournalId) { [int](Get-DmScalar "select count(*) from document.documents where owner_id = '$JournalId' and removed_at is null;") }

# ---- Set-up --------------------------------------------------------------------------------------------------------
$dm.Company = New-DmCompany "RT-DM-$dmTag"

Write-Host "`n[DM] Documents (attachments)" -ForegroundColor Cyan

Invoke-TestCase 'DM-00' 'Set-up and start-up: tables, two settings, accounts.journal.attach registered; company with chart, FY2026, clerk, attacher and viewer' {
    Assert-True ([bool]$dm.Company) 'company created'
    Assert-Equal 'document_access_log,documents,processed_integration_events' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'document' order by table_name;" -Scalar -Database 'nexora_document') -join ',') 'document tables'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key) from config.setting_definitions where owner_service = 'nexora-document' and active;" 'nexora_config') -eq 'document.allowed-types,document.max-size-mb' } 60 'settings registered'
    Wait-Until { (Get-SqlScalar "select count(*) from useradmin.permissions where key = 'accounts.journal.attach' and active;" 'nexora_useradmin') -eq '1' } 60 'attach permission registered'
    $setup = New-DmUser 'setup' @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'config.setting.view', 'config.setting.configure')
    $dm.Setup = $setup
    Assert-Equal 200 (Invoke-DmAs $setup POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    Assert-Equal 201 (Invoke-DmAs $setup POST "$GatewayUrl/api/v1/accounts/years" @{ code = 'FY2026'; startDate = '2026-01-01' }).Code 'FY2026 created'
    $dm.Cash = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($dm.Company)' and code = '1111';" 'nexora_acct_config'
    $dm.Salaries = Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($dm.Company)' and code = '6100';" 'nexora_acct_config'
    $dm.Clerk = New-DmUser 'clerk' $dmClerkPermissions
    $dm.Attacher = New-DmUser 'attacher' @('accounts.journal.view', 'accounts.journal.attach')
    $dm.Viewer = New-DmUser 'viewer' @('accounts.journal.view')
    $dm.NoView = New-DmUser 'noview' @('accounts.coa.view')
}

Invoke-TestCase 'DM-01' 'Upload a PDF to a draft journal (through the gateway): 201 Pending -> Clean, listed; no storage key or path in any answer; the file is under the storage root' {
    $dm.J1 = New-DmJournal
    $r = Send-DmUpload $dm.Clerk $dm.J1.id 'invoice.pdf' $dmPdf "$GatewayUrl/api/v1/documents"
    Assert-Equal 201 $r.Code "upload ($($r.Body))"
    Assert-True ($r.Json.data.scanStatus -in 'Pending', 'Clean') 'pending or already scanned'
    $dm.D1 = $r.Json.data.id
    Wait-DmStatus $dm.D1 'Clean'
    $list = Invoke-DmAs $dm.Clerk GET "$($dmDocs)?ownerType=accounts.journal&ownerId=$($dm.J1.id)"
    Assert-Equal 200 $list.Code "list ($($list.Body))"
    Assert-True (@($list.Json.data | Where-Object { $_.id -eq $dm.D1 -and $_.scanStatus -eq 'Clean' -and $_.fileName -eq 'invoice.pdf' }).Count -eq 1) 'listed as Clean'
    $key = Get-DmScalar "select storage_key from document.documents where id = '$($dm.D1)';"
    Assert-True ($list.Body -notmatch 'storage' -and $r.Body -notmatch [regex]::Escape($key)) 'storage key not exposed'
    Assert-True (Test-Path (Join-Path $DocumentStorageDir $key)) "file stored under the root ($key)"
}

Invoke-TestCase 'DM-02' 'Validation: unknown type, PNG named .pdf, larger than the company limit, the 21st file -> 400 document.invalid; nothing stored' {
    $j = New-DmJournal
    $before = Get-DmActiveCount $j.id
    foreach ($case in @(@('tool.exe', $dmPdf), @('fake.pdf', $dmPng))) {
        $r = Send-DmUpload $dm.Clerk $j.id $case[0] $case[1]
        Assert-True ($r.Code -eq 400 -and $r.Body -match 'document.invalid') "$($case[0]) refused ($($r.Body))"
    }
    Assert-Equal 200 (Invoke-DmAs $dm.Setup PUT "$ConfigUrl/api/v1/settings/document.max-size-mb" @{ scope = 'Organization'; value = 1 }).Code 'limit 1 MB for the company'
    try {
        $big = New-Object byte[] (1536KB); [Array]::Copy($dmPdf, $big, $dmPdf.Length)
        $r = Send-DmUpload $dm.Clerk $j.id 'big.pdf' $big
        Assert-True ($r.Code -eq 400 -and $r.Body -match 'larger than 1 MB') "too large refused ($($r.Body))"
    }
    finally { Invoke-DmAs $dm.Setup DELETE "$ConfigUrl/api/v1/settings/document.max-size-mb?scope=Organization" | Out-Null }
    Assert-Equal $before (Get-DmActiveCount $j.id) 'nothing stored'
    foreach ($i in 1..20) { Assert-Equal 201 (Send-DmUpload $dm.Clerk $j.id "row$i.csv" ([Text.Encoding]::UTF8.GetBytes("a,b`n$i,$i`n"))).Code "file $i" }
    $r = Send-DmUpload $dm.Clerk $j.id 'row21.csv' ([Text.Encoding]::UTF8.GetBytes("a,b`n21,21`n"))
    Assert-True ($r.Code -eq 400 -and $r.Body -match 'At most 20') "21st refused ($($r.Body))"
}

Invoke-TestCase 'DM-03' 'Download: same bytes and SHA-256, attachment + nosniff; access log and audit' {
    $d = Get-DmDownload $dm.Clerk $dm.D1
    Assert-Equal 200 $d.Code 'download'
    Assert-Equal ([Convert]::ToBase64String($dmPdf)) ([Convert]::ToBase64String($d.Bytes)) 'same content'
    Assert-True ($d.Disposition -like 'attachment*' -and $d.NoSniff -eq 'nosniff') "headers ($($d.Disposition), $($d.NoSniff))"
    Assert-Equal '1' (Get-DmScalar "select count(*) from document.document_access_log where document_id = '$($dm.D1)' and action = 'Download';") 'access log'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'document.downloaded' and entity_id = '$($dm.D1)';" 'nexora_audit') -eq '1' } 30 'download audited'
}

Invoke-TestCase 'DM-04' 'Remove while Draft with a reason: gone from the list, file deleted, audited; without a reason 400; after posting 409' {
    $r = Send-DmUpload $dm.Clerk $dm.J1.id 'extra.pdf' $dmPdf
    $id = $r.Json.data.id
    Wait-DmStatus $id 'Clean'
    $key = Get-DmScalar "select storage_key from document.documents where id = '$id';"
    Assert-Equal 400 (Invoke-DmAs $dm.Clerk DELETE "$dmDocs/$id" @{ reason = '' }).Code 'reason required'
    Assert-Equal 200 (Invoke-DmAs $dm.Clerk DELETE "$dmDocs/$id" @{ reason = 'RT wrong file' }).Code 'removed'
    Assert-True (-not (Test-Path (Join-Path $DocumentStorageDir $key))) 'file deleted'
    Assert-True (@((Invoke-DmAs $dm.Clerk GET "$($dmDocs)?ownerType=accounts.journal&ownerId=$($dm.J1.id)").Json.data | Where-Object { $_.id -eq $id }).Count -eq 0) 'not listed'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'document.removed' and entity_id = '$id';" 'nexora_audit') -eq '1' } 30 'removal audited'
    Submit-DmAndPost $dm.J1.id
    $r = Invoke-DmAs $dm.Clerk DELETE "$dmDocs/$($dm.D1)" @{ reason = 'RT after posting' }
    Assert-True ($r.Code -eq 409 -and $r.Body -match 'document.owner_status') "remove after posting refused ($($r.Body))"
}

Invoke-TestCase 'DM-05' 'Posted journal: attach refused without accounts.journal.attach (403), allowed with it; cancelled journal refuses (409)' {
    $r = Send-DmUpload $dm.Clerk $dm.J1.id 'late.pdf' $dmPdf
    Assert-True ($r.Code -eq 403 -and $r.Body -match 'accounts.journal.attach') "clerk refused ($($r.Body))"
    Assert-Equal 201 (Send-DmUpload $dm.Attacher $dm.J1.id 'late.pdf' $dmPdf).Code 'attacher allowed'
    $c = New-DmJournal
    Assert-Equal 200 (Invoke-DmAs $dm.Clerk POST "$dmJournals/$($c.id)/cancel" @{ reason = 'RT documents cancel'; rowVersion = $c.rowVersion }).Code 'cancelled'
    $r = Send-DmUpload $dm.Clerk $c.id 'x.pdf' $dmPdf
    Assert-True ($r.Code -eq 409 -and $r.Body -match 'document.owner_status') "cancelled refused ($($r.Body))"
}

Invoke-TestCase 'DM-06' 'Access: a user of another company gets 404; a user without journal view 403 on list and download; a viewer may list and download but not attach' {
    $other = New-DmCompany "RT-DM-$dmTag-B"
    $stranger = New-DmUser 'stranger' $dmClerkPermissions $other
    Assert-Equal 404 (Invoke-DmAs $stranger GET "$($dmDocs)?ownerType=accounts.journal&ownerId=$($dm.J1.id)").Code 'other company list'
    Assert-Equal 404 (Get-DmDownload $stranger $dm.D1).Code 'other company download'
    Assert-Equal 403 (Invoke-DmAs $dm.NoView GET "$($dmDocs)?ownerType=accounts.journal&ownerId=$($dm.J1.id)").Code 'no view list'
    # C5 (Y15): owner checks are routed by owner-type prefix; a prefix no service owns answers 404 as an unknown owner type did.
    Assert-Equal 404 (Invoke-DmAs $dm.Clerk GET "$($dmDocs)?ownerType=unknown.journal&ownerId=$($dm.J1.id)").Code 'unknown owner-type prefix'
    Assert-Equal 403 (Get-DmDownload $dm.NoView $dm.D1).Code 'no view download'
    Assert-Equal 200 (Get-DmDownload $dm.Viewer $dm.D1).Code 'viewer download'
    Assert-Equal 403 (Send-DmUpload $dm.Viewer $dm.J1.id 'v.pdf' $dmPdf).Code 'viewer cannot attach'
}

Invoke-TestCase 'DM-07' 'Infected (Development scanner detects the EICAR marker): Infected, file deleted, download 409, uploader notified, audited' {
    $j = New-DmJournal
    $r = Send-DmUpload $dm.Clerk $j.id 'virus.csv' ([Text.Encoding]::ASCII.GetBytes("name,value`nrt,EICAR-STANDARD-ANTIVIRUS-TEST-FILE`n"))
    Assert-Equal 201 $r.Code "upload ($($r.Body))"
    $id = $r.Json.data.id
    Wait-DmStatus $id 'Infected'
    $key = Get-DmScalar "select storage_key from document.documents where id = '$id';"
    Assert-True (-not (Test-Path (Join-Path $DocumentStorageDir $key))) 'file deleted'
    $d = Get-DmDownload $dm.Clerk $id
    Assert-Equal 409 $d.Code 'download refused'
    Wait-Until { (Get-SqlScalar "select count(*) from notification.notifications where recipient_user_id = '$($dm.Clerk.Id)' and type_code = 'document.infected';" 'nexora_notification') -eq '1' } 60 'uploader notified'
    Wait-Until { (Get-SqlScalar "select count(*) from audit.audit_records where action = 'document.infected' and entity_id = '$id';" 'nexora_audit') -eq '1' } 30 'audited'
}

Invoke-TestCase 'DM-08' 'Attachment counts: the journal list shows the number of active attachments (events, after attach and remove)' {
    $j = New-DmJournal
    $a = (Send-DmUpload $dm.Clerk $j.id 'a.pdf' $dmPdf).Json.data.id
    Send-DmUpload $dm.Clerk $j.id 'b.pdf' $dmPdf | Out-Null
    Wait-Until { [int](Get-SqlScalar "select coalesce(max(count), 0) from engine.journal_attachment_counts where journal_id = '$($j.id)';" 'nexora_acct_engine') -eq 2 } 30 'count 2'
    $row = @((Invoke-DmAs $dm.Clerk GET "$($dmJournals)?pageSize=100").Json.data.items | Where-Object { $_.id -eq $j.id })[0]
    Assert-Equal 2 $row.attachmentCount 'count in the journal list'
    Wait-DmStatus $a 'Clean'
    Assert-Equal 200 (Invoke-DmAs $dm.Clerk DELETE "$dmDocs/$a" @{ reason = 'RT count' }).Code 'remove'
    Wait-Until { [int](Get-SqlScalar "select count from engine.journal_attachment_counts where journal_id = '$($j.id)';" 'nexora_acct_engine') -eq 1 } 30 'count 1'
}

Invoke-TestCase 'DM-09' 'File-name sanitising: path parts and reserved characters removed; the stored file stays under the root' {
    $j = New-DmJournal
    $r = Send-DmUpload $dm.Clerk $j.id '..\..\evil<1>.pdf' $dmPdf
    Assert-Equal 201 $r.Code "upload ($($r.Body))"
    Assert-Equal 'evil_1_.pdf' $r.Json.data.fileName 'sanitised name'
    $key = Get-DmScalar "select storage_key from document.documents where id = '$($r.Json.data.id)';"
    Assert-True ($key -match '^\d{4}/\d{2}/[0-9a-f]{32}$') "key from ids only ($key)"
}

Invoke-TestCase 'DM-10' 'App contract: journal list items carry attachmentCount 0 when nothing is attached' {
    $j = New-DmJournal
    $row = @((Invoke-DmAs $dm.Clerk GET "$($dmJournals)?pageSize=100").Json.data.items | Where-Object { $_.id -eq $j.id })[0]
    Assert-Equal 0 $row.attachmentCount 'zero'
}

if ($IncludeOutageTests) {
    Invoke-TestCase 'DM-11' 'Outage: Engine stopped - upload and list answer 503, nothing stored' {
        $j = New-DmJournal
        $before = Get-DmActiveCount $j.id
        $engineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'
        Stop-TestService $script:engineService
        Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 60 'Engine ports released'
        try {
            Assert-Equal 503 (Send-DmUpload $dm.Clerk $j.id 'x.pdf' $dmPdf).Code 'upload 503'
            Assert-Equal 503 (Invoke-DmAs $dm.Clerk GET "$($dmDocs)?ownerType=accounts.journal&ownerId=$($j.id)").Code 'list 503'
            Assert-Equal $before (Get-DmActiveCount $j.id) 'nothing stored'
        }
        finally {
            $script:engineService = Start-TestService 'engine-dm11' $engineProject 7161 $testRetries
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness'
        }
    }

    Invoke-TestCase 'DM-12' 'Outage: Document stopped - journals still work; the documents API fails' {
        Stop-TestService $script:documentService
        Wait-Until { -not (Test-NexoraPortInUse 7201) -and -not (Test-NexoraPortInUse 7202) } 60 'Document ports released'
        try {
            Assert-Equal 200 (Invoke-DmAs $dm.Clerk GET "$dmJournals/$($dm.J1.id)").Code 'journal still readable'
            $r = Invoke-DmAs $dm.Clerk GET "$GatewayUrl/api/v1/documents?ownerType=accounts.journal&ownerId=$($dm.J1.id)"
            Assert-True ($r.Code -ge 500) "documents API down ($($r.Code))"
        }
        finally {
            $script:documentService = Start-TestService 'document-dm12' $DocumentProject 7201 (Get-DocumentTestSettings)
            Wait-Until { (Invoke-Api GET "$DocumentUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Document readiness'
        }
    }
}
