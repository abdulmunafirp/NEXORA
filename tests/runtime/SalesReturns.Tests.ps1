<#
.SYNOPSIS
    Sales returns / GST credit notes runtime tests (Phase 4, Sprint 25, C10b). Dot-sourced by Invoke-RuntimeTests.ps1.

.DESCRIPTION
    SR-00..SR-09, SR-11..SR-19 (+ SR-10 with -IncludeOutageTests) (SalesReturnsAndReceipts.md s7.2, Phase4_C10_Task_Plan.md S8): schema and set-up;
    SR-1 a walk-in card invoice of two chains returned one chain at a time (tax by share, the last return taking the remainder, the
    piece back in stock with an SRN document, the cost-of-sales reversal, gapless CN numbers); SR-2 a partly paid credit invoice
    (refund up to what was paid, the rest settling the invoice); drafts and validation; a line held by another return (409);
    approval and rejection through Workflow; a credit note adjusted on a new invoice and refunded through RF; a returned piece sold
    again; the stock refusal and Retry stock, immutability and print data; permissions, branch scope, masking and idempotency; G3-C10b
    additions: service lines and a returned order piece (SR-11), the return window closed at create, Post and the approval answer
    (SR-12), gapless CN numbers under concurrent posting with a rolled-back failure and a dead-letter replay (SR-13); the
    closed coverage gaps TC-C10b-1..6: figures changed between draft and posting (SR-14), two returns of one invoice at once
    (SR-15), cumulative cash refunds (SR-16), IGST, cess and round-off (SR-17), the return dated the posting day and the window
    closing by the business date through the Development-only Sales:Testing:ClockOffsetDays (SR-18, Sales restarted twice),
    a Workflow answer redelivered from RabbitMQ (SR-19); and with -IncludeOutageTests Inventory and the Accounting Engine stopped.

    One company with branches B1 / B2 runs the whole story, so the tests run in order. Company settings changed by a test are put
    back in its finally block. GSTINs and mobile numbers are never printed.

    Author: admin@nexroa.com
    Copyright: (c) 2026 NEXORA
#>

. (Join-Path $PSScriptRoot 'InventoryTestKit.ps1')

$srTag = [guid]::NewGuid().ToString('N').Substring(0, 6)
$sr = @{ Huid = 0 }
$srApi = "$GatewayUrl/api/v1/sales"
$srDb = 'nexora_sales'
$srEngineDb = 'nexora_acct_engine'
$srHarness = "$SampleUrl/api/v1/dev/accounting-events"
$srNow = (Get-Date).ToUniversalTime()
$srFyStart = if ($srNow.Month -ge 4) { $srNow.Year } else { $srNow.Year - 1 }
$srFy = '{0:00}-{1:00}' -f ($srFyStart % 100), (($srFyStart + 1) % 100)
$srReturnKeys = 'sales.return.create,sales.return.export,sales.return.post,sales.return.print,sales.return.view'
$srMobile = '96' + ('{0:D8}' -f (Get-Random -Minimum 10000000 -Maximum 99999999))

function Get-SrScalar([string] $Sql) { Get-SqlScalar $Sql $srDb }

function Get-SrEngineScalar([string] $Sql) { Get-SqlScalar $Sql $srEngineDb }

function Invoke-SrAs($User, [string] $Method, [string] $Path, $Body = $null) { Invoke-InvAs $User $Method "$srApi/$Path" $Body }

# A valid GSTIN of the state for this run (check digit computed; never printed).
function New-SrGstin([string] $State, [int] $N) {
    $letters = ($srTag.ToUpper() -replace '[^A-Z]', '') + 'STUVWXYZ'
    $pan = "$($letters.Substring(0, 4))$([char](65 + $N))$('{0:D4}' -f (7000 + $N * 41))D"
    $alphabet = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'
    $first = "$State$($pan)1Z"
    $sum = 0
    for ($i = 0; $i -lt 14; $i++) {
        $product = $alphabet.IndexOf($first[$i]) * $(if ($i % 2 -eq 0) { 1 } else { 2 })
        $sum += [math]::Floor($product / 36) + ($product % 36)
    }
    $first + $alphabet[(36 - ($sum % 36)) % 36]
}

function Format-SrMoney($Value) { ([decimal]$Value).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) }

function Get-SrAccount([string] $Code) { Get-SqlScalar "select id from acctcfg.ledger_accounts where organization_id = '$($sr.Company)' and code = '$Code';" 'nexora_acct_config' }

function Get-SrAuditCount([string] $Id, [string] $Action) { [int](Get-SqlScalar "select count(*) from audit.audit_records where entity_id = '$Id' and action = '$Action';" 'nexora_audit') }

function Get-SrOrgAuditCount([string] $Action) { [int](Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($sr.Company)' and action = '$Action';" 'nexora_audit') }

function Format-SrNumber([int] $Sequence) { 'CN/{0}/{1}/{2:0000}' -f $sr.B1Code, $srFy, $Sequence }

# A return body: the invoice, its lines and the tenders.
function New-SrReturn([string] $InvoiceId, $LineIds, $Tenders, [string] $Reason = 'RT customer returned the piece') {
    [ordered]@{ invoiceId = $InvoiceId; reason = $Reason; invoiceLineIds = @($LineIds); tenders = @($Tenders) }
}

function New-SrTender([string] $Mode, [decimal] $Amount, $Account = 'auto') {
    if ($Account -eq 'auto') { $Account = switch ($Mode) { 'Cash' { $sr.Cash } 'Credit' { $null } default { $sr.Bank } } }
    [ordered]@{ mode = $Mode; amount = $Amount; bankAccountId = $Account; reference = $null }
}

function Get-SrReturn([string] $Id, $User = $null) {
    if (-not $User) { $User = $sr.Admin }
    $r = Invoke-SrAs $User GET "returns/$Id"
    Assert-Equal 200 $r.Code "return $Id ($($r.Body))"
    $r.Json.data
}

function Get-SrInvoice([string] $Id) {
    $r = Invoke-SrAs $sr.Admin GET "invoices/$Id"
    Assert-Equal 200 $r.Code "invoice $Id ($($r.Body))"
    $r.Json.data
}

# The server's figures of returning the lines (the browser never computes them).
function Get-SrPreview([string] $InvoiceId, $LineIds, $ReturnId = $null) {
    $p = Invoke-SrAs $sr.Admin POST 'returns/preview' @{ invoiceId = $InvoiceId; invoiceLineIds = @($LineIds); returnId = $ReturnId }
    Assert-Equal 200 $p.Code "return preview ($($p.Body))"
    $p.Json.data
}

function New-SrDraft($User, $Body) {
    $r = Invoke-SrAs $User POST 'returns' $Body
    Assert-Equal 201 $r.Code "return draft ($($r.Body))"
    $r.Json.data
}

function Invoke-SrPost($User, [string] $Id) { Invoke-SrAs $User POST "returns/$Id/post" @{ rowVersion = (Get-SrReturn $Id).rowVersion } }

# Its own loop: a scriptblock handed to Wait-Until would see Wait-Until's $Condition (dynamic scope) and call itself.
function Wait-SrReturn([string] $Id, [scriptblock] $Test, [string] $What, [int] $Seconds = 120) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Test (Get-SrReturn $Id)) { return }
        Start-Sleep -Milliseconds 750
    }
    throw "Timed out after $Seconds s waiting for $What"
}

# Draft, post (Workflow approves at once without a rule) and wait until numbered, back in stock and journalled; returns the return.
function Complete-SrReturn($User, $Body) {
    $d = New-SrDraft $User $Body
    $p = Invoke-SrPost $User $d.id
    Assert-Equal 200 $p.Code "return submitted ($($p.Body))"
    Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Returned' -and $x.accountingStatus -eq 'Posted' } 'return posted, returned and journalled'
    Get-SrReturn $d.id
}

# A return of all of the invoice's chosen lines refunded in full by one tender of $Mode (preview total).
function Complete-SrFullRefund([string] $InvoiceId, $LineIds, [string] $Mode) {
    $p = Get-SrPreview $InvoiceId $LineIds
    Complete-SrReturn $sr.Admin (New-SrReturn $InvoiceId $LineIds @((New-SrTender $Mode ([decimal]$p.total))))
}

function Invoke-SrDecision($User, [string] $Id, [string] $Decision) {
    $sql = "select id from workflow.approval_instances where transaction_id = '$Id' and status = 'Pending' order by created_at desc limit 1;"
    Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 60 "approval instance of $Id"
    $instance = Get-SqlScalar $sql 'nexora_workflow'
    $version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow')
    Invoke-InvAs $User POST "$GatewayUrl/api/v1/workflow/approvals/$instance/$Decision" @{ comment = "RT $Decision"; rowVersion = $version }
}

function Set-SrRule([string] $Type) {
    $rule = Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/workflow/rules" ([ordered]@{ transactionType = $Type; name = "RT $Type $srTag"; organizationUnitId = $null; amountFrom = 1; amountTo = $null
            requireIndependentApprover = $true; priority = 100; levels = @([ordered]@{ level = 1; approverRoleId = $sr.Approver.RoleId }) })
    Assert-Equal 201 $rule.Code "rule $Type ($($rule.Body))"
    $rule.Json.data.id
}

function Remove-SrRule([string] $Id) {
    $current = Invoke-InvAs $sr.Admin GET "$GatewayUrl/api/v1/workflow/rules/$Id"
    $null = Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/workflow/rules/$Id/deactivate" @{ rowVersion = $current.Json.data.rowVersion }
}

function Set-SrCategory([string] $Code, [hashtable] $Changes) {
    Wait-Until {
        $c = @((Invoke-InvAs $sr.Admin GET "$InvApi/categories").Json.data | Where-Object code -eq $Code)[0]
        $body = [ordered]@{ code = $c.code; name = $c.name; kind = $c.kind; metalId = $c.metalId; purityId = $c.purityId; makingBasis = $c.makingBasis; makingValue = $c.makingValue
            wastagePercent = $c.wastagePercent; hallmarkCharge = $c.hallmarkCharge; huidRequired = $c.huidRequired; hsnCode = $c.hsnCode; taxCodeId = $c.taxCodeId; sortOrder = $c.sortOrder }
        foreach ($k in $Changes.Keys) { $body[$k] = $Changes[$k] }
        (Invoke-InvAs $sr.Admin PUT "$InvApi/categories/$($c.id)" @{ category = $body; rowVersion = $c.rowVersion }).Code -eq 200
    } 30 "category $Code"
}

# Receives $Count tagged CHAIN pieces of $Gross g (cost 20,000 each) into a showroom of B1; returns their tags.
function New-SrPieces([int] $Count, [decimal] $Gross) { New-SrPiecesOf @(1..$Count | ForEach-Object { $Gross }) }

# Receives one tagged piece of the category (CHAIN by default) per weight (g, cost 20,000 each) into a showroom of B1; returns their tags in
# the order of the weights.
function New-SrPiecesOf([decimal[]] $Weights, [string] $Category = $null) {
    if (-not $Category) { $Category = $sr.CHAIN }
    if (-not $sr.Location) {
        $w = Invoke-InvAs $sr.Admin POST "$InvApi/warehouses" @{ unitId = $sr.B1; code = "SRW$srTag"; name = 'RT returns B1' }
        Assert-Equal 201 $w.Code "warehouse ($($w.Body))"
        $l = Invoke-InvAs $sr.Admin POST "$InvApi/locations" @{ warehouseId = $w.Json.data.id; code = 'SR1'; name = 'RT showroom'; type = 'Showroom'; partyId = $null }
        Assert-Equal 201 $l.Code "showroom ($($l.Body))"
        $sr.Location = $l.Json.data.id
    }
    $n = 0
    $lines = foreach ($gross in $Weights) {
        $sr.Huid++
        $n++
        [ordered]@{ kind = 'Piece'; direction = 'In'; pieceId = $null; tagNo = $null; lotId = $null; categoryId = $Category; designId = $null; purityId = $null; description = "RT piece $n"
            stoneDetails = $null; purityPercent = $null; grossWeight = $gross; stoneWeight = 0; huid = ('{0}{1:D3}' -f $srTag.Substring(0, 3), $sr.Huid).ToUpper(); costMetal = 20000
            costMaking = $null; costStone = $null; costHallmark = $null; costValue = $null; locationId = $sr.Location }
    }
    $receipt = Invoke-InvAs $sr.Admin POST "$InvApi/stock/receipts" ([ordered]@{ unitId = $sr.B1; documentDate = $null; reason = $null; note = 'RT SR chains'; targetLocationId = $null
            sourceLocationId = $null; sourceLotId = $null; lines = @($lines) })
    Assert-Equal 201 $receipt.Code "stock receipt draft ($($receipt.Body))"
    $post = Invoke-InvAs $sr.Admin POST "$InvApi/stock/receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "stock receipt posted ($($post.Body))"
    foreach ($line in @($post.Json.data.lines | Sort-Object lineNo)) { Get-InvScalar "select tag_no from inventory.stock_pieces where id = '$($line.pieceId)';" }
}

function Get-SrTag { $tag = $sr.Tags[$sr.NextTag]; $sr.NextTag++; $tag }

function Get-SrPieceStatus([string] $Tag) { Get-InvScalar "select status from inventory.stock_pieces where organization_id = '$($sr.Company)' and tag_no = '$Tag';" }

# An invoice body of B1: a named customer (or a walk-in when $Customer is $null) with the tags and the tenders.
function New-SrInvoice($Tags, $Customer, $Tenders = @(), $Mobile = $null) {
    [ordered]@{ unitId = $sr.B1; customerId = $Customer; walkInName = $(if ($Customer) { $null } else { "RT walk-in $srTag" }); walkInMobile = $Mobile
        lines = @($Tags | ForEach-Object { [ordered]@{ tagNo = $_; rate = $null; discount = $null; stoneValue = $null; description = $null } }); tenders = @($Tenders) }
}

function New-SrInvoiceTender([string] $Mode, [decimal] $Amount, $AdvanceNumber = $null) {
    $account = switch ($Mode) { 'Cash' { $sr.Cash } 'Credit' { $null } 'Advance' { $null } default { $sr.Bank } }
    [ordered]@{ mode = $Mode; amount = $Amount; bankAccountId = $account; reference = $null; advanceNumber = $AdvanceNumber }
}

function Get-SrInvoiceTotal($Tags, $Customer, $Mobile = $null) {
    $p = Invoke-SrAs $sr.Admin POST 'invoices/preview' @{ invoice = (New-SrInvoice $Tags $Customer @() $Mobile); invoiceId = $null }
    Assert-Equal 200 $p.Code "invoice preview ($($p.Body))"
    [decimal]$p.Json.data.total
}

# A posted invoice with the tenders (a scriptblock of the total when $Tenders is one), issued by Inventory and journalled; returns the invoice.
function Complete-SrInvoice($Tags, $Customer, $Tenders, $Mobile = $null) {
    $total = Get-SrInvoiceTotal $Tags $Customer $Mobile
    if ($Tenders -is [scriptblock]) { $Tenders = & $Tenders $total }
    $d = Invoke-SrAs $sr.Admin POST 'invoices' (New-SrInvoice $Tags $Customer $Tenders $Mobile)
    Assert-Equal 201 $d.Code "invoice draft ($($d.Body))"
    $p = Invoke-SrAs $sr.Admin POST "invoices/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }
    Assert-Equal 200 $p.Code "invoice posted ($($p.Body))"
    Wait-Until { $x = (Invoke-SrAs $sr.Admin GET "invoices/$($d.Json.data.id)").Json.data; $x.accountingStatus -eq 'Posted' -and $x.stockStatus -eq 'Issued' } 120 'invoice issued and journalled'
    Get-SrInvoice $d.Json.data.id
}

# Kind | open amount | status of a document ref in the Engine (summed over its items of the kind; a credit note's refund lines are
# Dr items under the CN number too, settled in the journal, so the CreditNote item is read by kind).
function Get-SrOpen([string] $Ref, [string] $Kind = 'Invoice') { Get-SrEngineScalar "select max(kind)||'|'||sum(open_amount)::numeric(19,2)||'|'||string_agg(distinct status, ',') from engine.open_items where organization_id = '$($sr.Company)' and document_ref = '$Ref' and kind = '$Kind';" }

# Receivable Dr | receivable Cr | bank + cash Dr | bank + cash Cr | sales Dr | output tax Dr | lines of a journal of the company.
function Get-SrJournal([string] $Number) {
    $s = { param([string] $Accounts, [string] $Side) "coalesce(sum(l.$Side) filter (where l.ledger_account_id in ($Accounts)), 0)::numeric(19,2)" }
    $money = "'$($sr.BankLedger)','$($sr.CashLedger)'"
    Get-SrEngineScalar ("select " + (& $s "'$($sr.Receivable)'" 'debit') + "||'|'||" + (& $s "'$($sr.Receivable)'" 'credit') + "||'|'||" + (& $s $money 'debit') + "||'|'||" + (& $s $money 'credit') +
        "||'|'||" + (& $s "'$($sr.Sales)'" 'debit') + "||'|'||" + (& $s "'$($sr.Tax)'" 'debit') + "||'|'||count(*) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($sr.Company)' and j.number = '$Number';")
}

# Stock Dr | cost of sales Cr | source document type | party lines of the cost-of-sales reversal of a return's SRN document.
function Get-SrCogsReversal([string] $ReturnId) {
    $doc = Get-InvScalar "select id from inventory.stock_documents where source_document_id = '$ReturnId';"
    Get-SrEngineScalar "select coalesce(sum(l.debit) filter (where l.ledger_account_id = '$($sr.Stock)'), 0)::numeric(19,2)||'|'||coalesce(sum(l.credit) filter (where l.ledger_account_id = '$($sr.Cogs)'), 0)::numeric(19,2)||'|'||max(j.source_document_type)||'|'||count(l.party_id) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($sr.Company)' and j.source_module = 'Inventory' and j.source_document_id::text = '$doc';"
}

function Get-SrOpenCredit([string] $Ref, $Customer) {
    $r = Invoke-SrAs $sr.Admin GET "form/open-credits?customerId=$Customer&unitId=$($sr.B1)"
    Assert-Equal 200 $r.Code "open credits ($($r.Body))"
    @($r.Json.data | Where-Object documentRef -eq $Ref | Sort-Object { [decimal]$_.openAmount } -Descending)[0]
}

# A date as yyyy-MM-dd (PowerShell 7 may turn ISO strings of a JSON answer into DateTime).
function Format-SrDate($Value) { if ($Value -is [DateTime]) { $Value.ToString('yyyy-MM-dd') } else { "$Value".Substring(0, 10) } }

# SR-11: an order line; $Values sets the fields used.
function New-SrOrderLine([hashtable] $Values) {
    $line = [ordered]@{ id = $null; description = $null; categoryId = $null; purityId = $null; estGrossWeight = $null; estNetWeight = $null; pieces = $null
        makingValue = $null; wastagePercent = $null; stoneDetails = $null; estStoneValue = $null; serviceCharge = $null; customerPiece = $null; designRef = $null; tagNo = $null }
    foreach ($k in $Values.Keys) { $line[$k] = $Values[$k] }
    $line
}

function Get-SrOrder([string] $Id) {
    $r = Invoke-SrAs $sr.Admin GET "orders/$Id"
    Assert-Equal 200 $r.Code "order $Id ($($r.Body))"
    $r.Json.data
}

# SR-11: an order of B1 for customer C1, booked today, confirmed without an advance and marked ready.
function New-SrOrder([string] $Type, $Lines, $RateOption = 'Fixed') {
    $promised = [DateTime]::ParseExact($sr.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(30).ToString('yyyy-MM-dd')
    $body = [ordered]@{ unitId = $sr.B1; customerId = $sr.C1; orderType = $Type; bookingDate = $sr.Today; promisedDate = $promised; karigarId = $null
        rateOption = $RateOption; note = "RT SR $Type"; lines = @($Lines) }
    $d = Invoke-SrAs $sr.Admin POST 'orders' $body
    Assert-Equal 201 $d.Code "order draft ($($d.Body))"
    $c = Invoke-SrAs $sr.Admin POST "orders/$($d.Json.data.id)/confirm" @{ rowVersion = $d.Json.data.rowVersion; advance = $null }
    Assert-Equal 200 $c.Code "order confirmed ($($c.Body))"
    $r = Invoke-SrAs $sr.Admin POST "orders/$($d.Json.data.id)/ready" @{ rowVersion = $c.Json.data.rowVersion }
    Assert-Equal '200|Ready' "$($r.Code)|$($r.Json.data.status)" "order ready ($($r.Body))"
    $r.Json.data
}

function New-SrLine([string] $Tag, $OrderLineId = $null) { [ordered]@{ tagNo = $(if ($Tag) { $Tag } else { $null }); orderLineId = $OrderLineId; rate = $null; discount = $null; stoneValue = $null; description = $null } }

# SR-11: the invoice of an order (customer C1) paid by card at its previewed total, posted, issued by Inventory and journalled.
function Complete-SrOrderInvoice([string] $OrderId, $Lines) {
    $body = [ordered]@{ unitId = $sr.B1; customerId = $sr.C1; walkInName = $null; walkInMobile = $null; orderId = $OrderId; lines = @($Lines); tenders = @() }
    $p = Invoke-SrAs $sr.Admin POST 'invoices/preview' @{ invoice = $body; invoiceId = $null }
    Assert-Equal 200 $p.Code "order invoice preview ($($p.Body))"
    $body.tenders = @((New-SrInvoiceTender 'Card' ([decimal]$p.Json.data.total)))
    $d = Invoke-SrAs $sr.Admin POST 'invoices' $body
    Assert-Equal 201 $d.Code "order invoice draft ($($d.Body))"
    $post = Invoke-SrAs $sr.Admin POST "invoices/$($d.Json.data.id)/post" @{ rowVersion = $d.Json.data.rowVersion }
    Assert-Equal 200 $post.Code "order invoice posted ($($post.Body))"
    Wait-Until { $x = (Invoke-SrAs $sr.Admin GET "invoices/$($d.Json.data.id)").Json.data; $x.accountingStatus -eq 'Posted' -and $x.stockStatus -eq 'Issued' } 120 'order invoice issued and journalled'
    Get-SrInvoice $d.Json.data.id
}

# SR-12 (test harness only): moves a posted invoice's date in the database. The guard refuses that change, so it is held off inside one
# transaction (the Audit suite's tamper check does the same); other sessions wait on the table lock and never see the guard off.
function Set-SrInvoiceDate([string] $Id, [string] $Date) {
    Invoke-Sql "BEGIN; ALTER TABLE sales.sales_invoices DISABLE TRIGGER sales_invoices_guard; UPDATE sales.sales_invoices SET invoice_date = '$Date' WHERE id = '$Id'; ALTER TABLE sales.sales_invoices ENABLE TRIGGER sales_invoices_guard; COMMIT;" -Database $srDb | Out-Null
}

# SR-13: the next value of the CN sequence of B1 (the sequence row is locked by each posting until it commits or rolls back).
function Get-SrNextCn { [int](Get-SrScalar "select next_value from sales.document_sequences where organization_id = '$($sr.Company)' and document_type = 'SalesReturn' and scope_unit_id = '$($sr.B1)';") }

# SR-13: posts the drafts at the same moment (one HttpClient, all requests in flight together); returns the status codes.
function Invoke-SrParallelPost($Drafts) {
    Add-Type -AssemblyName System.Net.Http
    $client = [System.Net.Http.HttpClient]::new()
    try {
        $tasks = @(foreach ($d in $Drafts) {
                $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "$srApi/returns/$($d.id)/post")
                $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $sr.Admin.Token)
                $request.Content = [System.Net.Http.StringContent]::new((@{ rowVersion = $d.rowVersion } | ConvertTo-Json -Compress), [Text.Encoding]::UTF8, 'application/json')
                $client.SendAsync($request)
            })
        $null = [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks, 90000)
        @($tasks | ForEach-Object { [int]$_.Result.StatusCode })
    }
    finally { $client.Dispose() }
}

# SR-15: the approver decides the pending approvals of the returns at the same moment (one HttpClient); returns the status codes.
function Invoke-SrParallelDecision([string[]] $Ids, [string] $Decision = 'approve') {
    $calls = @(foreach ($id in $Ids) {
            $sql = "select id from workflow.approval_instances where transaction_id = '$id' and status = 'Pending' order by created_at desc limit 1;"
            Wait-Until { [bool](Get-SqlScalar $sql 'nexora_workflow') } 60 "approval instance of $id"
            $instance = Get-SqlScalar $sql 'nexora_workflow'
            [pscustomobject]@{ Instance = $instance; Version = [int64](Get-SqlScalar "select xmin from workflow.approval_instances where id = '$instance';" 'nexora_workflow') }
        })
    Add-Type -AssemblyName System.Net.Http
    $client = [System.Net.Http.HttpClient]::new()
    try {
        $tasks = @(foreach ($c in $calls) {
                $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "$GatewayUrl/api/v1/workflow/approvals/$($c.Instance)/$Decision")
                $request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $sr.Approver.Token)
                $request.Content = [System.Net.Http.StringContent]::new((@{ comment = "RT parallel $Decision"; rowVersion = $c.Version } | ConvertTo-Json -Compress), [Text.Encoding]::UTF8, 'application/json')
                $client.SendAsync($request)
            })
        $null = [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks, 90000)
        @($tasks | ForEach-Object { [int]$_.Result.StatusCode })
    }
    finally { $client.Dispose() }
}

# SR-14: a component split by share as the server does it (PriceEngine.Money: 2 decimals, away from zero).
function Get-SrShare([decimal] $Component, [decimal] $Part, [decimal] $Whole) {
    if ($Whole -eq 0) { return [decimal]0 }
    [decimal]::Round($Component * $Part / $Whole, 2, [MidpointRounding]::AwayFromZero)
}

# yyyy-MM-dd of $Date (yyyy-MM-dd) plus $Days.
function Add-SrDays([string] $Date, [int] $Days) { [DateTime]::ParseExact($Date, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays($Days).ToString('yyyy-MM-dd') }

# SR-18: restarts the Sales service with the settings (the Development-only Sales:Testing:ClockOffsetDays among them, or the harness defaults).
function Restart-SrSales([hashtable] $Settings) {
    Stop-TestService $script:salesService
    Wait-Until { -not (Test-NexoraPortInUse 7241) -and -not (Test-NexoraPortInUse 7242) } 30 'Sales stopped'
    $script:salesService = Start-TestService 'sales' $SalesProject 7241 $Settings
    Wait-Until { (Invoke-Api GET "$SalesUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Sales readiness'
}

function Get-SrBusinessDate { "$((Invoke-SrAs $sr.Admin GET 'form/options').Json.data.today)".Substring(0, 10) }

# SR-19: publishes a copy of a captured RabbitMQ message to its exchange under a new message id; with $EventId the payload's event id is
# replaced too (the same answer sent again as a new event). Returns whether RabbitMQ routed it.
function Publish-SrCopy($Message, [string] $Exchange, [string] $EventId = $null) {
    $props = $Message.properties | ConvertTo-Json -Depth 8 | ConvertFrom-Json
    $messageId = [guid]::NewGuid().ToString()
    $oldId = $props.message_id
    $props.message_id = $messageId
    foreach ($h in @($props.headers.PSObject.Properties)) { if ($h.Value -is [string] -and $h.Value -eq $oldId) { $props.headers.($h.Name) = $messageId } }
    $text = $Message.Text
    if ($EventId) { $text = [regex]::Replace($text, '("eventId"\s*:\s*")[0-9a-fA-F-]{36}(")', "`${1}$EventId`${2}", 'IgnoreCase') }
    $r = Invoke-Mq POST "/exchanges/nexora/$(ConvertTo-UriPart $Exchange)/publish" @{ properties = $props; routing_key = ''; payload = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text)); payload_encoding = 'base64' }
    [bool]$r.routed
}

$sr += New-InvCompany "RT-SR-$srTag" "RT returns $srTag" @('B1', 'B2')

Write-Host "`n[SR] Sales returns / GST credit notes" -ForegroundColor Cyan

Invoke-TestCase 'SR-00' 'Schema and set-up: return / line / tender tables, checks, guard triggers, grants, the piece check on invoice lines; sales.return.* keys, two settings, menu Returns; catalogue 21 events; Inventory SaleReturn documents; company, GST, chain pieces, customers, accounts, mappings, users' {
    Assert-Equal 200 (Invoke-Api GET "$SalesUrl/health/ready" -NoAuth).Code 'Sales readiness'
    Assert-Equal 'sales_return_lines,sales_return_tenders,sales_returns' ((Invoke-Sql "select table_name from information_schema.tables where table_schema = 'sales' and table_name like 'sales_return%' order by table_name;" -Scalar -Database $srDb) -join ',') 'return tables'
    Assert-Equal '3' (Get-SrScalar "select count(distinct c.relname) from pg_trigger t join pg_class c on c.oid = t.tgrelid join pg_namespace n on n.oid = c.relnamespace where n.nspname = 'sales' and not t.tgisinternal and c.relname like 'sales_return%';") 'guard triggers on the three tables'
    Assert-True ([int](Get-SrScalar "select count(*) from pg_constraint c join pg_class t on t.oid = c.conrelid where t.relname like 'sales_return%' and c.contype = 'c';") -ge 10) 'check constraints'
    Assert-Equal '1|1' (Get-SrScalar "select (select count(*) from pg_constraint where conname = 'ck_sales_accounting_events_owner' and pg_get_constraintdef(oid) like '%return_id%')||'|'||(select count(*) from pg_indexes where indexname = 'ux_sales_return_lines_invoice_line' and indexdef like '%is_active%');") 'accounting events owned by a return; one active return per invoice line'
    Assert-Equal 'false|true|true|true' (Get-SrScalar "select has_table_privilege('nexora_sales_app','sales.sales_returns','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_return_lines','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_return_tenders','DELETE')||'|'||has_table_privilege('nexora_sales_app','sales.sales_returns','UPDATE');") 'runtime grants (returns never deleted; draft lines and tenders replaced)'
    Assert-Equal '1' (Get-InvScalar "select count(*) from pg_constraint where conname like 'ck_stock_documents_%type%' and pg_get_constraintdef(oid) like '%SaleReturn%';") 'Inventory document type SaleReturn'
    Wait-Until { (Get-SqlScalar "select string_agg(key, ',' order by key collate `"C`") from useradmin.permissions where key like 'sales.return.%' and owner_service = 'nexora-sales' and active;" 'nexora_useradmin') -eq $srReturnKeys } 60 'five sales.return.* permissions'
    Wait-Until { (Get-SqlScalar "select count(*) from config.setting_definitions where owner_service = 'nexora-sales' and key in ('numbering.sales-return.format','sales.return.max-days') and active;" 'nexora_config') -eq '2' } 60 'two C10b settings registered'
    Assert-Equal 'Sales|Returns|/sales/returns|sales.return.view|RollbackOutlined|40' (Get-SqlScalar "select g.title||'|'||i.title||'|'||i.route||'|'||coalesce(i.permission_key,'')||'|'||i.icon||'|'||i.sort_order from useradmin.menu_items i join useradmin.menu_items g on g.id = i.parent_id where i.code = 'sales.returns';" 'nexora_useradmin') 'menu Sales -> Returns'
    Assert-Equal '21' (Get-SqlScalar "select count(*) from acctcfg.accounting_event_definitions where active;" 'nexora_acct_config') 'catalogue of 21 accounting events (C14a: OLD_GOLD_RECEIVED, OLD_GOLD_BALANCE_RETURNED)'
    Assert-Equal '1|1' (Get-SqlScalar "select (select count(*) from acctcfg.accounting_event_definitions where code = 'SALES_RETURN_POSTED' and active)||'|'||(select count(*) from acctcfg.accounting_event_definitions where code = 'STOCK_RETURNED_FROM_SALE' and active);" 'nexora_acct_config') 'the two C10b events'
    Wait-Until { (Get-SrScalar "select count(*) from sales.organizations where id in ('$($sr.Company)','$($sr.B1)','$($sr.B2)');") -eq '3' } 60 'units known to Sales'
    Wait-Until { (Get-InvScalar "select count(*) from inventory.organizations where id in ('$($sr.Company)','$($sr.B1)');") -eq '2' } 60 'units known to Inventory'
    $sr.B1Code = Get-SrScalar "select code from sales.organizations where id = '$($sr.B1)';"

    $setup = @('accounts.coa.apply-template', 'accounts.coa.view', 'accounts.year.view', 'accounts.year.create', 'accounts.period.open', 'accounts.tax.view', 'accounts.tax.configure',
        'accounts.bank.view', 'accounts.bank.configure', 'accounts.event.view', 'accounts.event.configure', 'workflow.rule.view', 'workflow.rule.configure', 'inventory.master.view',
        'inventory.master.configure', 'inventory.rate.view', 'inventory.rate.configure', 'inventory.stock.view', 'inventory.receipt.create', 'inventory.cost.view', 'config.setting.view',
        'config.setting.configure', 'sales.invoice.view', 'sales.invoice.create', 'sales.invoice.post', 'sales.invoice.credit', 'sales.receipt.view', 'sales.receipt.create',
        'sales.receipt.post', 'sales.receipt.refund', 'parties.taxid.reveal', 'sales.order.view', 'sales.order.create', 'sales.order.edit', 'sales.order.confirm')
    $parties = @(Get-RtPartyPermissions @('accounts.party.view', 'accounts.party.create', 'accounts.party.edit'))
    $sr.Admin = New-InvUser $srTag $sr.Company 'admin' ($setup + $parties + @($srReturnKeys -split ','))
    $sr.Clerk = New-InvUser $srTag $sr.Company 'clerk' @('sales.return.view', 'sales.return.create', 'sales.return.post', 'sales.invoice.view')
    $sr.Viewer = New-InvUser $srTag $sr.Company 'viewer' @('sales.return.view')
    $sr.Outsider = New-InvUser $srTag $sr.Company 'outsider' @('sales.invoice.view')
    $sr.Approver = New-InvUser $srTag $sr.Company 'approver' @('sales.return.view', 'workflow.approval.view', 'workflow.approval.decide')
    $sr.B2User = New-InvUser $srTag $sr.Company 'branch2' @('sales.return.view', 'sales.return.create', 'sales.return.post')
    $scope = Invoke-Api PUT "$UserAdminUrl/api/v1/users/$($sr.B2User.Id)/data-scopes?organizationId=$($sr.Company)" (@{ scopes = @(@{ scopeType = 'Unit'; unitId = $sr.B2; includeDescendants = $true }) } | ConvertTo-Json -Compress -Depth 5)
    Assert-Equal 200 $scope.Code "data scope of the B2 user ($($scope.Body))"

    Assert-Equal 200 (Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/accounts/chart/apply-template" @{ templateCode = 'STANDARD-IFRS' }).Code 'chart applied'
    $year = Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/accounts/years" @{ code = "FY$srFyStart"; startDate = "$srFyStart-04-01" }
    Assert-Equal 201 $year.Code "financial year ($($year.Body))"
    foreach ($period in @((Invoke-InvAs $sr.Admin GET "$GatewayUrl/api/v1/accounts/years/$($year.Json.data.id)/periods").Json.data | Where-Object status -ne 'Open')) {
        Assert-Equal 200 (Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/accounts/periods/$($period.id)/open" @{ rowVersion = $period.rowVersion }).Code "period $($period.name) opened"
    }
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-Equal 200 (Invoke-InvAs $sr.Admin POST "$tax/codes/apply-template").Code 'GST template'
    $gst3 = @((Invoke-InvAs $sr.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST3')[0].id
    $reg = Invoke-InvAs $sr.Admin POST "$tax/registrations" @{ unitId = $sr.Company; gstin = (New-SrGstin '32' 1); registrationType = 'Regular'; legalName = "RT returns $srTag"; tradeName = $null; effectiveFrom = '2017-07-01'; effectiveTo = $null }
    Assert-Equal 201 $reg.Code "registration ($($reg.Body))"
    Assert-Equal 200 (Invoke-InvAs $sr.Admin POST "$InvApi/apply-template").Code 'inventory template'
    $sr.CHAIN = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($sr.Company)' and code = 'CHAIN';"
    $xau = Get-InvScalar "select id from inventory.metals where organization_id = '$($sr.Company)' and code = 'XAU';"
    $p24 = Get-InvScalar "select p.id from inventory.purities p where p.metal_id = '$xau' and p.code = '24K';"
    Set-SrCategory 'CHAIN' @{ makingBasis = 'PerGram'; makingValue = 450; wastagePercent = 5; hallmarkCharge = 45; taxCodeId = $gst3 }
    # SR-11: a repair order's service line (GST 18 %).
    $sr.REPAIR = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($sr.Company)' and code = 'REPAIR';"
    Set-SrCategory 'REPAIR' @{ taxCodeId = @((Invoke-InvAs $sr.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST18')[0].id }
    Assert-Equal 201 (Invoke-InvAs $sr.Admin POST "$InvApi/board-rates" @{ metalId = $xau; effectiveAt = $null; entries = @(@{ purityId = $p24; ratePerGram = 14462 }); note = 'RT SR 14462' }).Code 'board rate'

    foreach ($a in @(@('Receivable', '1121'), @('BankLedger', '1112'), @('CashLedger', '1111'), @('Sales', '4100'), @('Tax', '2131'), @('RoundOff', '4910'), @('Cogs', '5100'), @('Stock', '1131'))) {
        $sr[$a[0]] = Get-SrAccount $a[1]
        Assert-True ([bool]$sr[$a[0]]) "standard chart account $($a[1])"
    }
    foreach ($key in @('C1', 'C2')) {
        $r = New-RtParty $sr.Admin @{ partyType = 'Customer'; creditDays = 30; receivableAccountId = $sr.Receivable; code = "$key-$srTag"; name = "RT party $key $srTag" }
        Assert-Equal 201 $r.Code "party $key ($($r.Body))"
        $sr[$key] = $r.Json.data.id
    }
    $walkIn = Invoke-RtPartyApi $sr.Admin POST "$GatewayUrl/api/v1/parties/walk-in" @{ unitId = $null; receivableAccountId = $sr.Receivable }
    Assert-Equal 201 $walkIn.Code "walk-in customer ($($walkIn.Body))"
    $sr.WalkIn = $walkIn.Json.data.id

    $banks = "$GatewayUrl/api/v1/accounts/bank-accounts"
    $bank = Invoke-InvAs $sr.Admin POST $banks @{ kind = 'Bank'; ledgerAccountId = $sr.BankLedger; name = "RT bank $srTag"; bankName = 'RT Bank'; accountNumber = '008899001122'; routingCode = 'RTBK0008899' }
    Assert-Equal 201 $bank.Code "bank account ($($bank.Body))"
    $sr.Bank = $bank.Json.data.id
    $cash = Invoke-InvAs $sr.Admin POST $banks @{ kind = 'Cash'; ledgerAccountId = $sr.CashLedger; name = "RT cash $srTag" }
    Assert-Equal 201 $cash.Code "cash account ($($cash.Body))"
    $sr.Cash = $cash.Json.data.id
    $rules = @(@('SALES_TAX_INVOICE_POSTED', 'MetalValue', 'Cr', $sr.Sales), @('SALES_TAX_INVOICE_POSTED', 'ValueAddition', 'Cr', $sr.Sales),
        @('SALES_TAX_INVOICE_POSTED', 'MakingCharges', 'Cr', $sr.Sales), @('SALES_TAX_INVOICE_POSTED', 'HallmarkCharges', 'Cr', $sr.Sales), @('SALES_TAX_INVOICE_POSTED', 'Discount', 'Dr', $sr.Sales),
        @('SALES_TAX_INVOICE_POSTED', 'ServiceCharges', 'Cr', $sr.Sales),
        @('SALES_TAX_INVOICE_POSTED', 'CGST', 'Cr', $sr.Tax), @('SALES_TAX_INVOICE_POSTED', 'SGST', 'Cr', $sr.Tax), @('SALES_TAX_INVOICE_POSTED', 'Gross', 'Dr', 'PartyControl'),
        @('SALES_TAX_INVOICE_POSTED', 'Tendered', 'Dr', 'BankAccount'), @('SALES_TAX_INVOICE_POSTED', 'Tendered', 'Cr', 'PartyControl'),
        @('CUSTOMER_RECEIPT_RECEIVED', 'Received', 'Dr', 'BankAccount'), @('CUSTOMER_RECEIPT_RECEIVED', 'Received', 'Cr', 'PartyControl'),
        @('CUSTOMER_REFUND_PAID', 'Refunded', 'Dr', 'PartyControl'), @('CUSTOMER_REFUND_PAID', 'Refunded', 'Cr', 'BankAccount'),
        @('STOCK_ISSUED_FOR_SALE', 'CostOfSales', 'Dr', $sr.Cogs), @('STOCK_ISSUED_FOR_SALE', 'InventoryIssued', 'Cr', $sr.Stock),
        @('SALES_RETURN_POSTED', 'MetalValue', 'Dr', $sr.Sales), @('SALES_RETURN_POSTED', 'ValueAddition', 'Dr', $sr.Sales), @('SALES_RETURN_POSTED', 'MakingCharges', 'Dr', $sr.Sales),
        @('SALES_RETURN_POSTED', 'HallmarkCharges', 'Dr', $sr.Sales), @('SALES_RETURN_POSTED', 'Discount', 'Cr', $sr.Sales), @('SALES_RETURN_POSTED', 'CGST', 'Dr', $sr.Tax),
        @('SALES_RETURN_POSTED', 'SGST', 'Dr', $sr.Tax), @('SALES_RETURN_POSTED', 'RoundOffDebit', 'Dr', $sr.RoundOff), @('SALES_RETURN_POSTED', 'RoundOffCredit', 'Cr', $sr.RoundOff),
        @('SALES_RETURN_POSTED', 'Gross', 'Cr', 'PartyControl'), @('SALES_RETURN_POSTED', 'Refunded', 'Dr', 'PartyControl'), @('SALES_RETURN_POSTED', 'Refunded', 'Cr', 'BankAccount'),
        @('STOCK_RETURNED_FROM_SALE', 'InventoryReturned', 'Dr', $sr.Stock), @('STOCK_RETURNED_FROM_SALE', 'CostOfSalesReversed', 'Cr', $sr.Cogs))
    foreach ($rule in $rules) {
        $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Role'; accountRole = $rule[3] }
        if ($rule[3] -notin 'PartyControl', 'BankAccount') { $body = @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $rule[3] } }
        $r = Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" $body
        Assert-Equal 201 $r.Code "mapping $($rule[0]) $($rule[1]) $($rule[2]) ($($r.Body))"
    }
    Wait-Until { (Format-InvNumber @((Invoke-SrAs $sr.Admin GET 'form/rates').Json.data | Where-Object purityCode -eq '22K')[0].ratePerGram) -eq '13260' } 30 '22K at 13,260 for Sales'
    $sr.Tags = @(New-SrPieces 40 2)
    $sr.NextTag = 0
    $sr.Today = "$((Invoke-SrAs $sr.Admin GET 'form/options').Json.data.today)".Substring(0, 10)
}

Invoke-TestCase 'SR-01' 'SR-1: a walk-in card invoice of two chains; the returnable lines and the window; one chain returned (taxable at the line, tax by share), refunded by card -> CN number, the piece InStock with an SRN document, journal Dr sales + Dr tax / Cr customer and the refund, the cost-of-sales reversal at the sale cost; the other chain returned last taking the remainder; gapless CN numbers; the invoice unchanged listing both' {
    $tags = @((Get-SrTag), (Get-SrTag))
    $sr.WalkTags = $tags
    $i = Complete-SrInvoice $tags $null { param($t) @((New-SrInvoiceTender 'Card' $t)) } $srMobile
    $sr.I1 = $i
    $l1 = @($i.lines | Sort-Object lineNo)[0]
    $l2 = @($i.lines | Sort-Object lineNo)[1]
    $ret = Invoke-SrAs $sr.Admin GET "invoices/$($i.id)/returnable"
    Assert-Equal 200 $ret.Code "returnable ($($ret.Body))"
    $windowEnds = [DateTime]::ParseExact("$($i.invoiceDate)".Substring(0, 10), 'yyyy-MM-dd', $null).AddDays(30).ToString('yyyy-MM-dd')
    Assert-Equal "2|$windowEnds|True|False|Issued" "$(@($ret.Json.data.lines | Where-Object returnable).Count)|$("$($ret.Json.data.windowEnds)".Substring(0, 10))|$($ret.Json.data.windowOpen)|$($ret.Json.data.creditAllowed)|$($ret.Json.data.stockStatus)" 'both lines returnable; window of 30 days; no credit for a walk-in'

    $p = Get-SrPreview $i.id @($l1.id)
    $halfTax = [decimal]$i.tax / 2
    Assert-Equal "$(Format-SrMoney $l1.taxable)|0.00|$(Format-SrMoney $p.total)|0.00" "$(Format-SrMoney $p.taxable)|$(Format-SrMoney $p.invoiceOpen)|$(Format-SrMoney $p.refundableMax)|$(Format-SrMoney $p.cashRefundable)" 'preview: the line taxable; nothing open; the whole total refundable; no cash to refund'
    Assert-True ([math]::Abs([decimal]$p.tax - $halfTax) -le 0.01) "tax by share: $($p.tax) ~ $halfTax"

    $d = New-SrDraft $sr.Clerk (New-SrReturn $i.id @($l1.id) @((New-SrTender 'Card' ([decimal]$p.total))))
    Assert-True ($null -eq $d.number -and $d.draftRef -like 'RET-*' -and $d.status -eq 'Draft') 'a draft has no number'
    Assert-Equal "$(Format-SrMoney $p.total)|1|1" "$(Format-SrMoney $d.total)|$(@($d.lines).Count)|$(@($d.tenders).Count)" 'draft figures as the preview'
    Assert-Equal 409 (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $i.id @($l1.id) @((New-SrTender 'Card' ([decimal]$p.total))))).Code 'the line is held by the draft'
    $post = Invoke-SrPost $sr.Clerk $d.id
    Assert-Equal 200 $post.Code "posted ($($post.Body))"
    Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Returned' -and $x.accountingStatus -eq 'Posted' } 'return posted, returned and journalled'
    $r = Get-SrReturn $d.id
    $sr.R1 = $r
    Assert-Equal "$(Format-SrNumber 1)|SRN/$srFy/0001|InStock|20000.00" "$($r.number)|$($r.stockDocumentNumber)|$(Get-SrPieceStatus $tags[0])|$(Format-SrMoney $r.lines[0].cost)" 'CN number, SRN document, the piece back in stock, the line cost from Inventory'
    Assert-Equal 'Sold' (Get-SrPieceStatus $tags[1]) 'the other chain stays sold'
    $total = Format-SrMoney $r.total
    Assert-Equal "$total|$total|0.00|$total|$(Format-SrMoney $r.taxable)|$(Format-SrMoney $r.tax)" ((Get-SrJournal $r.journalNumber) -replace '\|\d+$', '') 'journal Dr sales + Dr tax / Cr customer; the card refund Dr customer / Cr bank'
    Assert-Equal 'Sales|SalesReturn' (Get-SrEngineScalar "select source_module||'|'||source_document_type from engine.journals where organization_id = '$($sr.Company)' and number = '$($r.journalNumber)';") 'journal from Sales'
    Assert-Equal "CreditNote|0.00|Settled" (Get-SrOpen $r.number 'CreditNote') 'the credit note settled by its refund'
    Assert-Equal '20000.00|20000.00|StockSaleReturn|0' (Get-SrCogsReversal $r.id) 'cost-of-sales reversal Dr inventory / Cr COGS at the sale cost, no party line'
    Wait-Until { (Get-SrAuditCount $r.id 'sales.return.posted') -eq 1 } 30 'posting audited'

    $last = Complete-SrFullRefund $i.id @($l2.id) 'Card'
    $sr.R2 = $last
    Assert-Equal "$(Format-SrNumber 2)|$(Format-SrMoney $l2.taxable)|$(Format-SrMoney ([decimal]$i.tax - [decimal]$r.tax))|$(Format-SrMoney ([decimal]$i.total - [decimal]$r.total))" "$($last.number)|$(Format-SrMoney $last.taxable)|$(Format-SrMoney $last.tax)|$(Format-SrMoney $last.total)" 'second number, no gap; the last return takes the remainder of the tax and total'
    $inv = Get-SrInvoice $i.id
    Assert-Equal "Posted|$(Format-SrMoney $i.total)|2" "$($inv.status)|$(Format-SrMoney $inv.total)|$(@($inv.returns).Count)" 'the invoice itself unchanged, listing its two returns'
    Assert-Equal '0' "$(@((Invoke-SrAs $sr.Admin GET "invoices/$($i.id)/returnable").Json.data.lines | Where-Object returnable).Count)" 'nothing left to return'
}

Invoke-TestCase 'SR-02' 'SR-2: a credit invoice partly paid by a receipt; refund above what was paid -> 422 refund_exceeds; refund of the paid part + credit -> journal with the refund, the rest settling the invoice (UpToOpen), the credit note settled; cash refund above the invoice cash -> 422' {
    $tag = Get-SrTag
    $i = Complete-SrInvoice @($tag) $sr.C1 { param($t) @((New-SrInvoiceTender 'Credit' $t)) }
    $sr.CreditInvoice = $i
    $item = @((Invoke-SrAs $sr.Admin GET "form/open-debits?customerId=$($sr.C1)&unitId=$($sr.B1)").Json.data | Where-Object documentRef -eq $i.number)[0]
    $receipt = Invoke-SrAs $sr.Admin POST 'receipts' ([ordered]@{ unitId = $sr.B1; customerId = $sr.C1; mode = 'BankTransfer'; bankAccountId = $sr.Bank; amount = 10000; reference = "NEFT-$srTag"
            chequeNumber = $null; chequeDate = $null; notes = $null; allocations = @(@{ openItemId = $item.id; amount = 10000; discount = $null }) })
    Assert-Equal 201 $receipt.Code "receipt draft ($($receipt.Body))"
    Assert-Equal 200 (Invoke-SrAs $sr.Admin POST "receipts/$($receipt.Json.data.id)/post" @{ rowVersion = $receipt.Json.data.rowVersion }).Code 'receipt posted'
    Wait-Until { (Invoke-SrAs $sr.Admin GET "receipts/$($receipt.Json.data.id)").Json.data.accountingStatus -eq 'Posted' } 120 'receipt journalled'
    $open = [decimal]$i.total - 10000
    Assert-Equal ('Invoice|{0:0.00}|PartlyAllocated' -f $open) (Get-SrOpen $i.number) 'invoice partly paid'

    $line = $i.lines[0].id
    $p = Get-SrPreview $i.id @($line)
    Assert-Equal "$(Format-SrMoney $i.total)|$(Format-SrMoney $open)|10000.00|0.00" "$(Format-SrMoney $p.total)|$(Format-SrMoney $p.invoiceOpen)|$(Format-SrMoney $p.refundableMax)|$(Format-SrMoney $p.cashRefundable)" 'preview: invoice open from the Engine, refund up to what was paid'
    $credit = [decimal]$p.total - 10000
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $i.id @($line) @((New-SrTender 'BankTransfer' 10500), (New-SrTender 'Credit' ($credit - 500))))) 422 'sales.return.refund_exceeds' 'refund above what was paid'
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $i.id @($line) @((New-SrTender 'Cash' 100), (New-SrTender 'Credit' ([decimal]$p.total - 100))))) 422 'sales.return.cash_refund_exceeds' 'cash refund of a credit invoice without cash'

    $r = Complete-SrReturn $sr.Admin (New-SrReturn $i.id @($line) @((New-SrTender 'BankTransfer' 10000), (New-SrTender 'Credit' $credit)))
    $sr.R3 = $r
    Assert-Equal "$(Format-SrNumber 3)|10000.00|$(Format-SrMoney $credit)|$(Format-SrMoney $open)" "$($r.number)|$(Format-SrMoney $r.refunded)|$(Format-SrMoney $r.credit)|$(Format-SrMoney $r.invoiceOpen)" 'refunded, credit and the invoice open kept'
    $total = Format-SrMoney $r.total
    Assert-Equal "10000.00|$total|0.00|10000.00" (((Get-SrJournal $r.journalNumber) -split '\|')[0..3] -join '|') 'journal: Dr customer for the refund / Cr customer the total; Cr bank 10,000'
    Assert-Equal 'Invoice|0.00|Settled' (Get-SrOpen $i.number) 'the rest settled the invoice up to its open amount'
    Assert-Equal 'CreditNote|0.00|Settled' (Get-SrOpen $r.number 'CreditNote') 'nothing left on the credit note'
}

Invoke-TestCase 'SR-03' 'Drafts and validation: unknown / draft invoice, service-less checks: no lines, a line of another invoice, tenders not adding up, credit for a walk-in, the account rule, no reason (400); update and cancel a draft (the line freed); stale row version 409; window shown by max-days' {
    $i = $sr.I1
    $tag = Get-SrTag
    $card = Complete-SrInvoice @($tag) $sr.C2 { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    $sr.CardInvoice = $card
    $line = $card.lines[0].id
    $total = [decimal](Get-SrPreview $card.id @($line)).total
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn ([guid]::NewGuid().ToString()) @($line) @((New-SrTender 'Card' $total)))) 400 'sales.return.invoice_invalid' 'unknown invoice'
    Assert-Equal 400 (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $card.id @() @((New-SrTender 'Card' $total)))).Code 'no lines'
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $card.id @($i.lines[0].id) @((New-SrTender 'Card' $total)))) 400 'sales.return.line_invalid' 'a line of another invoice'
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $card.id @($line) @((New-SrTender 'Card' ($total - 1))))) 400 'sales.return.tender_mismatch' 'tenders not adding up'
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total $sr.Cash)))) 400 'sales.return.account_invalid' 'card refund from the cash account'
    Assert-Equal 400 (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total)) '')).Code 'reason required'
    Assert-Equal 403 (Invoke-SrAs $sr.Viewer POST 'returns' (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total)))).Code 'create needs sales.return.create'

    $draft = Invoke-SrAs $sr.Admin POST 'invoices' (New-SrInvoice @((Get-SrTag)) $sr.C2 @())
    Assert-Equal 201 $draft.Code "invoice draft ($($draft.Body))"
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $draft.Json.data.id @($draft.Json.data.lines[0].id) @((New-SrTender 'Card' 100)))) 400 'sales.return.invoice_invalid' 'a draft invoice is not returned'
    $null = Invoke-SrAs $sr.Admin POST "invoices/$($draft.Json.data.id)/cancel" @{ rowVersion = $draft.Json.data.rowVersion }

    $d = New-SrDraft $sr.Clerk (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total)))
    $u = Invoke-SrAs $sr.Clerk PUT "returns/$($d.id)" @{ return = (New-SrReturn $card.id @($line) @((New-SrTender 'Card' ($total - 1000)), (New-SrTender 'Credit' 1000)) 'RT changed the reason'); rowVersion = $d.rowVersion }
    Assert-Equal "200|$(Format-SrMoney ($total - 1000))|1000.00" "$($u.Code)|$(Format-SrMoney $u.Json.data.refunded)|$(Format-SrMoney $u.Json.data.credit)" "draft changed: part left as credit ($($u.Body))"
    Assert-Equal 409 (Invoke-SrAs $sr.Clerk PUT "returns/$($d.id)" @{ return = (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total))); rowVersion = $d.rowVersion }).Code 'stale row version'
    $c = Invoke-SrAs $sr.Clerk POST "returns/$($d.id)/cancel" @{ rowVersion = $u.Json.data.rowVersion }
    Assert-Equal '200|Cancelled' "$($c.Code)|$($c.Json.data.status)" "draft cancelled ($($c.Body))"
    Assert-InvError (Invoke-SrAs $sr.Clerk POST "returns/$($d.id)/post" @{ rowVersion = $c.Json.data.rowVersion }) 409 'sales.status_invalid' 'a cancelled return is not posted'
    Assert-True (@((Invoke-SrAs $sr.Admin GET "invoices/$($card.id)/returnable").Json.data.lines | Where-Object returnable).Count -eq 1) 'the line is free again after the cancel'

    try {
        Assert-True ((Set-InvSetting $sr.Admin 'sales.return.max-days' 0).Code -in 200, 201, 204) 'max-days 0 = no window'
        Wait-Until { $null -eq (Invoke-SrAs $sr.Admin GET "invoices/$($card.id)/returnable").Json.data.windowEnds } 60 'no window shown'
    }
    finally { $null = Set-InvSetting $sr.Admin 'sales.return.max-days' $null }
    Wait-Until { $null -ne (Invoke-SrAs $sr.Admin GET "invoices/$($card.id)/returnable").Json.data.windowEnds } 60 'the 30-day window back'
}

Invoke-TestCase 'SR-04' 'Parallel returns: two drafts of the same line -> 409 line_returned; two parallel creates of one line -> one 201, one 409; a posted line returned again -> 409; after the draft is cancelled the line is free' {
    $card = $sr.CardInvoice
    $line = $card.lines[0].id
    $total = [decimal](Get-SrPreview $card.id @($line)).total
    $body = (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total))) | ConvertTo-Json -Compress -Depth 8
    $jobs = foreach ($n in 1..2) {
        Start-Job -ScriptBlock { param($Url, $Token, $Json) try { (Invoke-WebRequest -Uri $Url -Method Post -Body $Json -ContentType 'application/json' -Headers @{ Authorization = "Bearer $Token" } -UseBasicParsing).StatusCode } catch { [int]$_.Exception.Response.StatusCode } } -ArgumentList "$srApi/returns", $sr.Admin.Token, $body
    }
    $codes = @($jobs | Wait-Job -Timeout 60 | Receive-Job) | Sort-Object
    $jobs | Remove-Job -Force
    Assert-Equal '201,409' ($codes -join ',') 'parallel creates of one line: one draft, one conflict'
    $held = Get-SrScalar "select r.id from sales.sales_returns r join sales.sales_return_lines l on l.return_id = r.id where l.invoice_line_id = '$line' and l.is_active;"
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total)))) 409 'sales.return.line_returned' 'the line held by a draft'
    $heldBy = @((Invoke-SrAs $sr.Admin GET "invoices/$($card.id)/returnable").Json.data.lines)[0].heldBy
    Assert-True ([bool]$heldBy) "the returnable line names the draft holding it ($heldBy)"
    $h = Get-SrReturn $held
    $null = Invoke-SrAs $sr.Admin POST "returns/$held/cancel" @{ rowVersion = $h.rowVersion }
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $sr.I1.id @($sr.I1.lines[0].id) @((New-SrTender 'Card' 100)))) 409 'sales.return.line_returned' 'a line already returned (posted)'
    $free = Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total)))
    Assert-Equal 201 $free.Code "the cancelled draft's line taken by a new draft ($($free.Body))"
    $null = Invoke-SrAs $sr.Admin POST "returns/$($free.Json.data.id)/cancel" @{ rowVersion = $free.Json.data.rowVersion }
}

Invoke-TestCase 'SR-05' 'Approval (rule of type sales.return): Submitted, not numbered, the approver posts it with the next CN number; a rejection -> Rejected with the reason, not numbered, the line free again' {
    $rule = Set-SrRule 'sales.return'
    try {
        $card = $sr.CardInvoice
        $line = $card.lines[0].id
        $total = [decimal](Get-SrPreview $card.id @($line)).total
        $n = New-SrDraft $sr.Clerk (New-SrReturn $card.id @($line) @((New-SrTender 'Card' $total)))
        $p = Invoke-SrPost $sr.Clerk $n.id
        Assert-Equal '200|Submitted' "$($p.Code)|$($p.Json.data.status)" "submitted ($($p.Body))"
        Start-Sleep -Seconds 2
        Assert-True ($null -eq (Get-SrReturn $n.id).number) 'not numbered while waiting'
        Assert-Equal 200 (Invoke-SrDecision $sr.Approver $n.id 'reject').Code 'rejected'
        Wait-SrReturn $n.id { param($x) $x.status -eq 'Rejected' -and $x.rejectionReason } 'Rejected with the reason' 60
        Assert-True ($null -eq (Get-SrReturn $n.id).number) 'a rejected return is not numbered'
        Assert-True (@((Invoke-SrAs $sr.Admin GET "invoices/$($card.id)/returnable").Json.data.lines | Where-Object returnable).Count -eq 1) 'the line is free again after the rejection'

        $a = New-SrDraft $sr.Clerk (New-SrReturn $card.id @($line) @((New-SrTender 'Card' ($total - 2000)), (New-SrTender 'Credit' 2000)))
        Assert-Equal 'Submitted' (Invoke-SrPost $sr.Clerk $a.id).Json.data.status 'submitted'
        Assert-Equal 200 (Invoke-SrDecision $sr.Approver $a.id 'approve').Code 'approved'
        Wait-SrReturn $a.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Returned' -and $x.accountingStatus -eq 'Posted' } 'posted after approval'
        $sr.R4 = Get-SrReturn $a.id
        Assert-Equal (Format-SrNumber 4) $sr.R4.number 'next CN number after the approval'
        Assert-Equal 'CreditNote|2000.00|PartlyAllocated' (Get-SrOpen $sr.R4.number 'CreditNote') 'the card refund settles part of the CreditNote item in the journal; the credit of 2,000 stays open'
    }
    finally { Remove-SrRule $rule }
}

Invoke-TestCase 'SR-06' 'Credit note adjusted on a new invoice through tender Advance (CN listed with Kind CreditNote), the CN item partly allocated; the rest refunded through RF -> CN settled' {
    $cn = $sr.R4.number
    $adv = Invoke-SrAs $sr.Admin GET "form/open-advances?customerId=$($sr.C2)&unitId=$($sr.B1)"
    Assert-Equal 200 $adv.Code "open advances ($($adv.Body))"
    $item = @($adv.Json.data | Where-Object number -eq $cn)[0]
    Assert-Equal 'CreditNote|2000' "$($item.kind)|$(Format-InvNumber $item.openAmount)" 'the credit note offered as an advance'
    $i = Complete-SrInvoice @((Get-SrTag)) $sr.C2 { param($t) @((New-SrInvoiceTender 'Advance' 1500 $cn), (New-SrInvoiceTender 'Card' ($t - 1500))) }
    Assert-Equal 'CreditNote|500.00|PartlyAllocated' (Get-SrOpen $cn 'CreditNote') 'the credit note partly adjusted by the invoice'
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'invoices' (New-SrInvoice @((Get-SrTag)) $sr.C2 @((New-SrInvoiceTender 'Advance' 600 $cn), (New-SrInvoiceTender 'Card' 100)))) 400 'sales.invoice.advance_invalid' 'more than the credit note has open'

    $credit = Get-SrOpenCredit $cn $sr.C2
    $f = Invoke-SrAs $sr.Admin POST 'refunds' ([ordered]@{ unitId = $sr.B1; customerId = $sr.C2; mode = 'BankTransfer'; bankAccountId = $sr.Bank; amount = 500; reason = 'RT credit note paid out'
            reference = $null; chequeNumber = $null; chequeDate = $null; allocations = @(@{ openItemId = $credit.id; amount = 500 }) })
    Assert-Equal 201 $f.Code "refund draft ($($f.Body))"
    Assert-Equal 200 (Invoke-SrAs $sr.Admin POST "refunds/$($f.Json.data.id)/post" @{ rowVersion = $f.Json.data.rowVersion }).Code 'refund posted'
    Wait-Until { (Invoke-SrAs $sr.Admin GET "refunds/$($f.Json.data.id)").Json.data.accountingStatus -eq 'Posted' } 120 'refund journalled'
    Assert-Equal 'CreditNote|0.00|Settled' (Get-SrOpen $cn 'CreditNote') 'credit note settled by the refund'
}

Invoke-TestCase 'SR-07' 'A returned piece sold again: the SR-1 chain on a new invoice posted and issued (Sold again); the piece check refuses a piece still sold on another invoice' {
    $tag = $sr.WalkTags[0]
    $again = Complete-SrInvoice @($tag) $null { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    Assert-Equal "Posted|Issued|Sold" "$($again.status)|$($again.stockStatus)|$(Get-SrPieceStatus $tag)" 'returned piece sold again'
    $sr.Resold = $again
    Assert-Equal '2' (Get-SrScalar "select count(*) from sales.sales_invoice_lines where tag_no = '$tag' and is_posted;") 'the piece on two posted invoice lines (one returned)'
    $sold = $sr.WalkTags[1]
    $line = Get-SrScalar "select l.id from sales.sales_invoice_lines l where l.tag_no = '$sold' and l.is_posted limit 1;"
    Assert-True ([bool]$line) 'a posted line of the other chain'
    $piece = Get-SrScalar "select piece_id from sales.sales_invoice_lines where id = '$line';"
    $r = Invoke-Sql "update sales.sales_invoice_lines set piece_id = '$piece' where id = (select l.id from sales.sales_invoice_lines l where l.invoice_id = '$($sr.CardInvoice.id)' limit 1);" -Database $srDb -AllowFailure
    Assert-True ($r.Code -ne 0) "posted invoice lines cannot take a piece by SQL ($($r.Output))"
}

Invoke-TestCase 'SR-08' 'Stock refusal: Inventory''s consumer held back (stock document insert revoked) until dead-lettered, a refusal for the return answered -> stock Failed with the reason, accounting still posted; Retry stock -> Returned with the SRN; retry audited; replay changes nothing; immutability by direct SQL; print data of posted returns only' {
    $tag = Get-SrTag
    $i = Complete-SrInvoice @($tag) $null { param($t) @((New-SrInvoiceTender 'Upi' $t)) }
    $p = Get-SrPreview $i.id @($i.lines[0].id)
    $d = New-SrDraft $sr.Admin (New-SrReturn $i.id @($i.lines[0].id) @((New-SrTender 'Upi' ([decimal]$p.total))))
    $revoked = $false
    $dead = $null
    try {
        Invoke-Sql 'REVOKE INSERT ON inventory.stock_documents FROM nexora_inventory_app;' -Database $InvDb | Out-Null
        $revoked = $true
        $since = (Get-Date).ToUniversalTime().AddSeconds(-5)
        Assert-Equal 200 (Invoke-SrPost $sr.Admin $d.id).Code 'return submitted'
        Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Pending' } 'return numbered, stock pending'
        Wait-Until {
            $script:srDead = @((Invoke-Api GET "$InventoryUrl/api/v1/admin/dead-letters?limit=200").Json.data | Where-Object { $_.messageType -like '*SalesReturnPostedV1*' -and [datetimeoffset]$_.failedAt -gt $since -and -not $_.replayPending })
            $script:srDead.Count -ge 1
        } 90 'return message dead-lettered in Inventory'
        $dead = $script:srDead[0].id
        Invoke-Sql 'GRANT INSERT ON inventory.stock_documents TO nexora_inventory_app;' -Database $InvDb | Out-Null
        $revoked = $false
    }
    finally {
        if ($revoked) { Invoke-Sql 'GRANT INSERT ON inventory.stock_documents TO nexora_inventory_app;' -Database $InvDb | Out-Null }
    }
    $r = Get-SrReturn $d.id
    # The same return asked with a piece that was not sold on its invoice: Inventory refuses and answers StockSaleReturnRefusedV1.
    $foreign = Get-SrScalar "select piece_id from sales.sales_invoice_lines where invoice_id = '$($sr.CreditInvoice.id)' limit 1;"
    $payload = @{ organizationId = $sr.Company; returnId = $r.id; creditNoteNumber = $r.number; invoiceId = $i.id; invoiceNumber = $i.number; unitId = $sr.B1; returnDate = $r.returnDate
        pieces = @(@{ lineId = $r.lines[0].id; invoiceLineId = $r.lines[0].invoiceLineId; lineNo = 1; pieceId = $foreign; tagNumber = 'RT-FOREIGN' }) }
    $h = Invoke-Api POST $srHarness (@{ contract = 'SalesReturnPostedV1'; payload = $payload; eventId = $null } | ConvertTo-Json -Compress -Depth 8)
    Assert-Equal 200 $h.Code "refusal asked ($($h.Body))"
    Wait-SrReturn $d.id { param($x) $x.stockStatus -eq 'Failed' } 'stock Failed'
    $failed = Get-SrReturn $d.id
    Assert-True ($failed.stockMessage -like 'stock.*') "reason kept ($($failed.stockMessage))"
    Wait-SrReturn $d.id { param($x) $x.accountingStatus -eq 'Posted' } 'the credit note journalled meanwhile'
    Assert-Equal 'Sold' (Get-SrPieceStatus $tag) 'the piece not yet back'

    $retry = Invoke-SrAs $sr.Admin POST "returns/$($d.id)/retry-stock" @{ rowVersion = $failed.rowVersion }
    Assert-Equal 200 $retry.Code "retry ($($retry.Body))"
    Wait-SrReturn $d.id { param($x) $x.stockStatus -eq 'Returned' } 'Returned after the retry'
    Assert-Equal 'InStock' (Get-SrPieceStatus $tag) 'the piece back in stock'
    Wait-Until { (Get-SrAuditCount $d.id 'sales.return.stock-retried') -ge 1 } 30 'retry audited'
    Assert-Equal 202 (Invoke-Api POST "$InventoryUrl/api/v1/admin/dead-letters/$dead/replay").Code 'replay accepted'
    Start-Sleep -Seconds 5
    Assert-Equal '1|Returned' "$(Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($d.id)';")|$((Get-SrReturn $d.id).stockStatus)" 'replay: one SRN document, still Returned'
    $sr.R5 = Get-SrReturn $d.id

    $checks = @(
        @("update sales.sales_returns set total = total + 1 where id = '$($sr.R1.id)';", 'posted return total'),
        @("update sales.sales_returns set reason = 'changed' where id = '$($sr.R1.id)';", 'posted return reason'),
        @("delete from sales.sales_returns where id = '$($sr.R1.id)';", 'return delete'),
        @("update sales.sales_return_lines set taxable = taxable + 1 where return_id = '$($sr.R1.id)';", 'posted return line'),
        @("delete from sales.sales_return_lines where return_id = '$($sr.R1.id)';", 'posted return line delete'),
        @("update sales.sales_return_tenders set amount = amount + 1 where return_id = '$($sr.R1.id)';", 'posted return tender'),
        @("delete from sales.sales_return_tenders where return_id = '$($sr.R1.id)';", 'posted return tender delete'))
    foreach ($c in $checks) {
        $x = Invoke-Sql $c[0] -Database $srDb -AllowFailure
        Assert-True ($x.Code -ne 0) "$($c[1]) refused ($($x.Output))"
    }
    Assert-Equal (Format-SrMoney $sr.R1.total) (Format-SrMoney (Get-SrScalar "select total from sales.sales_returns where id = '$($sr.R1.id)';")) 'total unchanged'

    $print = Invoke-SrAs $sr.Admin GET "returns/$($sr.R1.id)/print"
    Assert-Equal "200|$($sr.R1.number)|RT returns $srTag|1|$($sr.I1.number)" "$($print.Code)|$($print.Json.data.return.number)|$($print.Json.data.companyName)|$(@($print.Json.data.return.lines).Count)|$($print.Json.data.return.invoiceNumber)" "credit note print data ($($print.Body))"
    Assert-True ([bool]$print.Json.data.seller.gstin) 'seller registration on the credit note'
    $draft = New-SrDraft $sr.Admin (New-SrReturn $sr.Resold.id @($sr.Resold.lines[0].id) @((New-SrTender 'Card' ([decimal](Get-SrPreview $sr.Resold.id @($sr.Resold.lines[0].id)).total))))
    Assert-InvError (Invoke-SrAs $sr.Admin GET "returns/$($draft.id)/print") 409 'sales.status_invalid' 'a draft has no print'
    $null = Invoke-SrAs $sr.Admin POST "returns/$($draft.id)/cancel" @{ rowVersion = $draft.rowVersion }
}

Invoke-TestCase 'SR-09' 'Permissions on every endpoint, branch scope (404), walk-in mobile masked in the list, export and audit, cost only with inventory.cost.view; one journal per return and per SRN (redelivery changes nothing); retry of a returned return 409' {
    $id = $sr.R1.id
    Assert-Equal 200 (Invoke-SrAs $sr.Viewer GET 'returns').Code 'viewer lists returns'
    Assert-Equal 200 (Invoke-SrAs $sr.Viewer GET "returns/$id").Code 'viewer opens a return'
    Assert-Equal 200 (Invoke-SrAs $sr.Viewer GET "invoices/$($sr.I1.id)/returnable").Code 'viewer reads the returnable lines'
    Assert-Equal 403 (Invoke-SrAs $sr.Viewer GET 'returns/export').Code 'export needs sales.return.export'
    Assert-Equal 403 (Invoke-SrAs $sr.Viewer GET "returns/$id/print").Code 'print needs sales.return.print'
    Assert-Equal 403 (Invoke-SrAs $sr.Viewer POST 'returns/preview' @{ invoiceId = $sr.I1.id; invoiceLineIds = @($sr.I1.lines[0].id); returnId = $null }).Code 'preview needs sales.return.create'
    Assert-Equal 403 (Invoke-SrAs $sr.Viewer POST "returns/$id/post" @{ rowVersion = 1 }).Code 'post needs sales.return.post'
    Assert-Equal 403 (Invoke-SrAs $sr.Viewer POST "returns/$id/retry-stock" @{ rowVersion = 1 }).Code 'retry needs sales.return.post'
    Assert-Equal 403 (Invoke-SrAs $sr.Viewer POST "returns/$id/cancel" @{ rowVersion = 1 }).Code 'cancel needs sales.return.create'
    foreach ($path in @('returns', "returns/$id", "invoices/$($sr.I1.id)/returnable")) {
        Assert-Equal 403 (Invoke-SrAs $sr.Outsider GET $path).Code "outsider: $path"
    }
    Assert-Equal 404 (Invoke-SrAs $sr.B2User GET "returns/$id").Code 'a B1 return is not found for a B2 user'
    Assert-Equal 0 @((Invoke-SrAs $sr.B2User GET 'returns').Json.data.items).Count 'B2 user lists no B1 returns'
    Assert-Equal 400 (Invoke-SrAs $sr.B2User POST 'returns' (New-SrReturn $sr.Resold.id @($sr.Resold.lines[0].id) @((New-SrTender 'Card' 100)))).Code 'B2 user cannot return a B1 invoice (not found)'

    $list = Invoke-SrAs $sr.Admin GET "returns?search=$($sr.R1.number)"
    Assert-Equal 1 @($list.Json.data.items).Count 'search by CN number'
    Assert-True ($list.Body -notlike "*$srMobile*") 'mobile masked in the list'
    Assert-Equal $srMobile (Get-SrReturn $id).walkInMobile 'mobile in full on the return screen'
    $export = Invoke-SrAs $sr.Admin GET 'returns/export'
    Assert-Equal 200 $export.Code 'export'
    Assert-True ($export.Body -notlike "*$srMobile*") 'mobile not in the export'
    Wait-Until { (Get-SrOrgAuditCount 'sales.return.exported') -ge 1 } 30 'export audited'
    Assert-Equal '0' (Get-SqlScalar "select count(*) from audit.audit_records where organization_id = '$($sr.Company)' and (coalesce(new_values::text, '') like '%$srMobile%' or coalesce(previous_values::text, '') like '%$srMobile%');" 'nexora_audit') 'mobile masked in the audit'
    Assert-True (@((Get-SrReturn $id $sr.Viewer).lines | Where-Object { $null -ne $_.cost }).Count -eq 0) 'no cost without inventory.cost.view'

    $r = $sr.R1
    $payload = @{ organizationId = $sr.Company; returnId = $r.id; creditNoteNumber = $r.number; invoiceId = $sr.I1.id; invoiceNumber = $sr.I1.number; unitId = $sr.B1; returnDate = $r.returnDate
        pieces = @($r.lines | ForEach-Object { @{ lineId = $_.id; invoiceLineId = $_.invoiceLineId; lineNo = $_.lineNo; pieceId = $_.pieceId; tagNumber = $_.tagNo } }) }
    Assert-Equal 200 (Invoke-Api POST $srHarness (@{ contract = 'SalesReturnPostedV1'; payload = $payload; eventId = $null } | ConvertTo-Json -Compress -Depth 8)).Code 'stock event redelivered'
    Start-Sleep -Seconds 5
    Assert-Equal '1' (Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($r.id)';") 'one SRN document'
    foreach ($doc in @($sr.R1, $sr.R2, $sr.R3, $sr.R4, $sr.R5)) {
        Assert-Equal '1' (Get-SrEngineScalar "select count(*) from engine.journals where organization_id = '$($sr.Company)' and source_module = 'Sales' and source_document_id::text = '$($doc.id)';") "one journal for $($doc.number)"
        $srn = Get-InvScalar "select id from inventory.stock_documents where source_document_id = '$($doc.id)';"
        Assert-Equal '1' (Get-SrEngineScalar "select count(*) from engine.journals where organization_id = '$($sr.Company)' and source_module = 'Inventory' and source_document_id::text = '$srn';") "one cost-of-sales reversal for $($doc.number)"
    }
    Assert-InvError (Invoke-SrAs $sr.Admin POST "returns/$id/retry-stock" @{ rowVersion = (Get-SrReturn $id).rowVersion }) 409 'sales.return.stock_not_failed' 'retry of a returned return'
}

Invoke-TestCase 'SR-11' 'Orders (s7.2 SR-03 / SR-07, G3-C10b gaps): a repair-order invoice of a service line and a chain -> the service line is not returnable ("Service line") and a return naming it 400 sales.return.line_invalid (alone or with the chain); the chain returns; a Stock Reservation order piece invoiced and returned -> back in stock with its SRN, the order stays Invoiced with its line invoiced, no hold restored' {
    $repair = New-SrOrder 'Repair' @((New-SrOrderLine @{ categoryId = $sr.REPAIR; serviceCharge = 1500; customerPiece = 'RT customer ring, polish' })) $null
    $chain = Get-SrTag
    $ri = Complete-SrOrderInvoice $repair.id @((New-SrLine $null @($repair.lines)[0].id), (New-SrLine $chain))
    $service = @($ri.lines | Where-Object kind -eq 'Service')[0]
    $piece = @($ri.lines | Where-Object kind -eq 'Piece')[0]
    Assert-True ($service -and $piece) 'the invoice has a service line and a piece line'
    $ret = Invoke-SrAs $sr.Admin GET "invoices/$($ri.id)/returnable"
    Assert-Equal 200 $ret.Code "returnable ($($ret.Body))"
    $sl = @($ret.Json.data.lines | Where-Object invoiceLineId -eq $service.id)[0]
    $pl = @($ret.Json.data.lines | Where-Object invoiceLineId -eq $piece.id)[0]
    Assert-Equal 'Service|False|Service line|True' "$($sl.kind)|$($sl.returnable)|$($sl.heldBy)|$($pl.returnable)" 'the service line is not returnable, the chain is'
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $ri.id @($service.id) @((New-SrTender 'Card' 1770)))) 400 'sales.return.line_invalid' 'a service line is not returned'
    Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $ri.id @($service.id, $piece.id) @((New-SrTender 'Card' 1770)))) 400 'sales.return.line_invalid' 'nor together with a piece'
    $back = Complete-SrFullRefund $ri.id @($piece.id) 'Card'
    Assert-Equal "Posted|InStock|$(Format-SrMoney $piece.taxable)" "$($back.status)|$(Get-SrPieceStatus $chain)|$(Format-SrMoney $back.taxable)" 'the chain of the repair invoice returned'
    Assert-Equal 'Invoiced' (Get-SrOrder $repair.id).status 'the repair order stays Invoiced'

    $tag = Get-SrTag
    $o = New-SrOrder 'StockReservation' @((New-SrOrderLine @{ tagNo = $tag }))
    $oi = Complete-SrOrderInvoice $o.id @((New-SrLine $tag @($o.lines)[0].id))
    Assert-Equal 'OrderPiece|Sold|Invoiced' "$(@($oi.lines)[0].kind)|$(Get-SrPieceStatus $tag)|$((Get-SrOrder $o.id).status)" 'the order piece sold, the order Invoiced'
    $r = Complete-SrFullRefund $oi.id @(@($oi.lines)[0].id) 'Card'
    Assert-True ("$($r.stockDocumentNumber)" -like "SRN/$srFy/*") "the order piece taken back on an SRN document ($($r.stockDocumentNumber))"
    $after = Get-SrOrder $o.id
    Assert-Equal "InStock|Invoiced|$($oi.id)" "$(Get-SrPieceStatus $tag)|$($after.status)|$(@($after.lines)[0].invoicedInvoiceId)" 'the piece back in stock; the order stays Invoiced with its line invoiced'
    Assert-Equal '0' (Get-InvScalar "select count(*) from inventory.stock_reservations r join inventory.stock_pieces p on p.id = r.piece_id where p.organization_id = '$($sr.Company)' and p.tag_no = '$tag' and r.released_at is null;") 'no hold restored for the order'
}

Invoke-TestCase 'SR-12' 'Return window (s7.2 SR-03 / SR-05, G3-C10b gaps): an invoice dated beyond sales.return.max-days (moved back in the database, its guard held off inside one transaction) -> window shown closed, preview and a new return 422 window_closed, Post of a draft saved inside the window 422 and still a draft; with a rule, a return Submitted inside the window and approved after it closed -> Rejected by the re-check at the answer ("sales.return.window_closed: ..."), not numbered, audited, the line free again; the date put back' {
    $i = Complete-SrInvoice @((Get-SrTag)) $sr.C2 { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    $line = $i.lines[0].id
    $body = New-SrReturn $i.id @($line) @((New-SrTender 'Card' ([decimal](Get-SrPreview $i.id @($line)).total)))
    $original = Format-SrDate $i.invoiceDate
    $closed = [DateTime]::ParseExact($sr.Today, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture).AddDays(-40).ToString('yyyy-MM-dd')
    $nextBefore = Get-SrNextCn
    $d = New-SrDraft $sr.Clerk $body
    $rule = $null
    try {
        Set-SrInvoiceDate $i.id $closed
        $ret = Invoke-SrAs $sr.Admin GET "invoices/$($i.id)/returnable"
        Assert-Equal "200|False|$(Format-SrDate ([DateTime]::ParseExact($closed, 'yyyy-MM-dd', $null).AddDays(30)))" "$($ret.Code)|$($ret.Json.data.windowOpen)|$(Format-SrDate $ret.Json.data.windowEnds)" 'window shown closed (30 days from the invoice date)'
        Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns/preview' @{ invoiceId = $i.id; invoiceLineIds = @($line); returnId = $d.id }) 422 'sales.return.window_closed' 'preview after the window'
        Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' $body) 422 'sales.return.window_closed' 'a new return after the window'
        Assert-InvError (Invoke-SrPost $sr.Clerk $d.id) 422 'sales.return.window_closed' 'Post of a draft saved inside the window (re-check at Post)'
        $still = Get-SrReturn $d.id
        Assert-True ($still.status -eq 'Draft' -and $null -eq $still.number) 'still a draft, not numbered'

        Set-SrInvoiceDate $i.id $original
        $rule = Set-SrRule 'sales.return'
        $s = Invoke-SrPost $sr.Clerk $d.id
        Assert-Equal '200|Submitted' "$($s.Code)|$($s.Json.data.status)" "submitted inside the window ($($s.Body))"
        Set-SrInvoiceDate $i.id $closed
        Assert-Equal 200 (Invoke-SrDecision $sr.Approver $d.id 'approve').Code 'approved after the window closed'
        Wait-SrReturn $d.id { param($x) $x.status -eq 'Rejected' } 'Rejected by the re-check at the answer' 60
        $x = Get-SrReturn $d.id
        Assert-True ("$($x.rejectionReason)" -like 'sales.return.window_closed:*' -and $null -eq $x.number) "re-check code and message kept, not numbered ($($x.rejectionReason))"
        Wait-Until { (Get-SrAuditCount $d.id 'sales.return.rejected') -eq 1 } 30 'rejection audited'
        Assert-Equal $nextBefore (Get-SrNextCn) 'no CN number taken'
    }
    finally {
        Set-SrInvoiceDate $i.id $original
        if ($rule) { Remove-SrRule $rule }
    }
    Assert-Equal $original (Format-SrDate (Get-SrScalar "select invoice_date from sales.sales_invoices where id = '$($i.id)';")) 'invoice date put back'
    $open = (Invoke-SrAs $sr.Admin GET "invoices/$($i.id)/returnable").Json.data
    Assert-Equal 'True|1' "$($open.windowOpen)|$(@($open.lines | Where-Object returnable).Count)" 'the window open again and the line free after the rejection'
}

Invoke-TestCase 'SR-13' 'Gapless CN numbers under concurrency (X7, G3-C10b): six returns of six invoices posted at once, one failing inside its posting transaction after taking its number (test-only trigger) -> the five others numbered consecutively without duplicates, the failed one Submitted and not numbered, the sequence not advanced by its attempts (rolled back); dead-lettered, replayed after the cause is removed -> the next number, posted and journalled once; every CN number of the branch contiguous from 0001 and unique; a duplicate number refused by ux_sales_returns_number' {
    $drafts = @(foreach ($n in 1..6) {
            $i = Complete-SrInvoice @((Get-SrTag)) $null { param($t) @((New-SrInvoiceTender 'Card' $t)) }
            $p = Get-SrPreview $i.id @($i.lines[0].id)
            New-SrDraft $sr.Admin (New-SrReturn $i.id @($i.lines[0].id) @((New-SrTender 'Card' ([decimal]$p.total))))
        })
    $victim = $drafts[3]
    $others = @($drafts | Where-Object id -ne $victim.id)
    $first = Get-SrNextCn
    $fn = "rt_sr_fail_$srTag"
    Invoke-Sql "create function sales.$fn() returns trigger language plpgsql as `$`$ begin raise exception 'SR-13 test failure'; end `$`$; create trigger $fn before update on sales.sales_returns for each row when (new.id = '$($victim.id)' and new.status = 'Posted') execute function sales.$fn();" -Database $srDb | Out-Null
    $dropped = $false
    try {
        $since = (Get-Date).ToUniversalTime().AddSeconds(-5)
        Assert-Equal '200,200,200,200,200,200' ((Invoke-SrParallelPost $drafts) -join ',') 'six returns submitted at once'
        foreach ($d in $others) { Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' } "return $($d.draftRef) posted" }
        Wait-Until {
            $script:srVictimDead = @((Invoke-Api GET "$SalesUrl/api/v1/admin/dead-letters?limit=200").Json.data | Where-Object { $_.messageType -like '*Approval*' -and [datetimeoffset]$_.failedAt -gt $since -and -not $_.replayPending })
            $script:srVictimDead.Count -ge 1
        } 120 'the failing approval answer dead-lettered'
        Assert-Equal 1 $script:srVictimDead.Count 'only the failing answer dead-lettered'
        $numbers = @($others | ForEach-Object { (Get-SrReturn $_.id).number } | Sort-Object)
        Assert-Equal ((0..4 | ForEach-Object { Format-SrNumber ($first + $_) }) -join ',') ($numbers -join ',') 'the five numbered consecutively, no duplicate'
        $v = Get-SrReturn $victim.id
        Assert-True ($v.status -eq 'Submitted' -and $null -eq $v.number) "the failed posting left the return Submitted and not numbered ($($v.status) $($v.number))"
        Assert-Equal ($first + 5) (Get-SrNextCn) 'the sequence not advanced by the failed attempts (each rolled back with its number)'

        Invoke-Sql "drop trigger $fn on sales.sales_returns; drop function sales.$fn();" -Database $srDb | Out-Null
        $dropped = $true
        Assert-Equal 202 (Invoke-Api POST "$SalesUrl/api/v1/admin/dead-letters/$($script:srVictimDead[0].id)/replay").Code 'replay accepted'
        Wait-SrReturn $victim.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Returned' -and $x.accountingStatus -eq 'Posted' } 'the replayed answer posts the return'
        Assert-Equal (Format-SrNumber ($first + 5)) (Get-SrReturn $victim.id).number 'the next number after the replay'
        Assert-Equal '1' (Get-SrEngineScalar "select count(*) from engine.journals where organization_id = '$($sr.Company)' and source_module = 'Sales' and source_document_id::text = '$($victim.id)';") 'journalled once'
        Assert-Equal '1' (Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($victim.id)';") 'one SRN document'
    }
    finally {
        if (-not $dropped) { Invoke-Sql "drop trigger if exists $fn on sales.sales_returns; drop function if exists sales.$fn();" -Database $srDb -AllowFailure | Out-Null }
    }

    $all = @(Invoke-Sql "select number from sales.sales_returns where organization_id = '$($sr.Company)' and unit_id = '$($sr.B1)' and number is not null order by number;" -Scalar -Database $srDb | Where-Object { $_ })
    Assert-Equal ((1..$all.Count | ForEach-Object { Format-SrNumber $_ }) -join ',') ($all -join ',') "every CN number of B1 from 0001 to $($all.Count), contiguous and unique (drafts, rejections and failed attempts took none)"
    Assert-Equal ($all.Count + 1) (Get-SrNextCn) 'the sequence follows the last number'
    $draft = New-SrDraft $sr.Admin (New-SrReturn $sr.Resold.id @($sr.Resold.lines[0].id) @((New-SrTender 'Card' ([decimal](Get-SrPreview $sr.Resold.id @($sr.Resold.lines[0].id)).total))))
    try {
        $dup = Invoke-Sql "update sales.sales_returns set number = '$($all[0])' where id = '$($draft.id)';" -Database $srDb -AllowFailure
        Assert-True ($dup.Code -ne 0 -and $dup.Output -like '*ux_sales_returns_number*') "a duplicate CN number refused by the unique index ($($dup.Output))"
    }
    finally { $null = Invoke-SrAs $sr.Admin POST "returns/$($draft.id)/cancel" @{ rowVersion = (Get-SrReturn $draft.id).rowVersion } }
}

Invoke-TestCase 'SR-14' 'Figures changed (TC-C10b-1, AB-C10b-3): an invoice of mixed rates (two chains at GST 3 %, a bangle at GST 3 % + cess 1 %) whose three shares do not add up to the invoice (rounding); a return drafted as the last one while the two others waited, one of them then rejected -> its approval Rejected "sales.return.figures_changed: ...", not numbered; a draft by share posted after another return was submitted -> 409 figures_changed, still a draft; saved again (the remainder) -> all posted, the credit notes adding up to the invoice' {
    # Why three lines of mixed rates: lines of one tax code always split exactly (each line's tax is twice its CGST, so a share is that line's
    # own CGST), and two shares always add up (their rounding remainders are complementary). A third line of another rate makes three rounded
    # shares that can miss the invoice by a paisa - the only way the figures of a return change between its draft and its posting.
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    $code = Invoke-InvAs $sr.Admin POST "$tax/codes" @{ code = "GST3C$srTag"; name = 'RT GST 3 % + cess 1 %'; kind = 'Goods'; treatment = 'Taxable'; effectiveFrom = '2017-07-01'; ratePercent = 3; cessPercent = 1 }
    Assert-Equal 201 $code.Code "tax code with cess ($($code.Body))"
    $sr.CessCode = $code.Json.data.id
    foreach ($rule in @(@('SALES_TAX_INVOICE_POSTED', 'Cess', 'Cr'), @('SALES_RETURN_POSTED', 'Cess', 'Dr'))) {
        $r = Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $sr.Tax }
        Assert-Equal 201 $r.Code "mapping $($rule -join ' ') ($($r.Body))"
    }
    $bangle = Get-InvScalar "select id from inventory.item_categories where organization_id = '$($sr.Company)' and code = 'BANGLE';"
    Set-SrCategory 'BANGLE' @{ makingBasis = 'PerGram'; makingValue = 450; wastagePercent = 5; hallmarkCharge = 45; taxCodeId = $sr.CessCode }
    $chains = @(New-SrPiecesOf @(2.137, 3.311, 2.519, 1.873))
    $bangles = @(New-SrPiecesOf @(3.047, 2.761, 4.123, 2.389) $bangle)
    Wait-Until { [decimal](Invoke-SrAs $sr.Admin POST 'invoices/preview' @{ invoice = (New-SrInvoice @($bangles[0]) $sr.C2 @()); invoiceId = $null }).Json.data.cess -gt 0 } 60 'cess on the bangles in the invoice preview'
    $trio = $null
    for ($a = 0; $a -lt $chains.Count; $a++) {
        for ($b = $a + 1; $b -lt $chains.Count; $b++) {
            foreach ($c in $bangles) {
                if ($trio) { continue }
                $tags = @($chains[$a], $chains[$b], $c)
                $pv = Invoke-SrAs $sr.Admin POST 'invoices/preview' @{ invoice = (New-SrInvoice $tags $sr.C2 @()); invoiceId = $null }
                Assert-Equal 200 $pv.Code "invoice preview of a candidate ($($pv.Body))"
                $t = @($tags | ForEach-Object { $tag = $_; [decimal]@($pv.Json.data.lines | Where-Object tagNo -eq $tag)[0].tax })
                $whole = $t[0] + $t[1] + $t[2]
                foreach ($component in @([decimal]$pv.Json.data.cgst, [decimal]$pv.Json.data.sgst, [decimal]$pv.Json.data.cess)) {
                    if ((Get-SrShare $component $t[0] $whole) + (Get-SrShare $component $t[1] $whole) + (Get-SrShare $component $t[2] $whole) -ne $component) { $trio = $tags }
                }
            }
        }
    }
    Assert-True ([bool]$trio) 'two chains and a bangle whose three shares do not add up to the invoice (rounding)'
    $inv = Complete-SrInvoice $trio $sr.C2 { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    $lA = @($inv.lines | Where-Object tagNo -eq $trio[0])[0]
    $lB = @($inv.lines | Where-Object tagNo -eq $trio[1])[0]
    $lC = @($inv.lines | Where-Object tagNo -eq $trio[2])[0]
    $whole = [decimal]$lA.tax + [decimal]$lB.tax + [decimal]$lC.tax
    $shareA = @(foreach ($k in 'cgst', 'sgst', 'cess') { Format-SrMoney (Get-SrShare ([decimal]$inv.$k) ([decimal]$lA.tax) $whole) }) -join '|'
    $figures = { param($x) @(foreach ($k in 'cgst', 'sgst', 'cess') { Format-SrMoney $x.$k }) -join '|' }
    $rest = { param($x, $y) @(foreach ($k in 'cgst', 'sgst', 'cess') { Format-SrMoney ([decimal]$inv.$k - [decimal]$x.$k - [decimal]$y.$k) }) -join '|' }
    $rule = Set-SrRule 'sales.return'
    try {
        # 1. At the approval: B and C wait (by share), A is drafted as the last return (the remainder); B rejected -> A's figures changed.
        $waiting = @{}
        foreach ($l in @($lB, $lC)) {
            $p = Get-SrPreview $inv.id @($l.id)
            $d = New-SrDraft $sr.Clerk (New-SrReturn $inv.id @($l.id) @((New-SrTender 'Card' ([decimal]$p.total))))
            $s = Invoke-SrPost $sr.Clerk $d.id
            Assert-Equal '200|Submitted' "$($s.Code)|$($s.Json.data.status)" "$($l.tagNo) submitted ($($s.Body))"
            $waiting[$l.id] = $s.Json.data
        }
        $dB = $waiting[$lB.id]
        $dC = $waiting[$lC.id]
        $pA = Get-SrPreview $inv.id @($lA.id)
        Assert-Equal (& $rest $dB $dC) (& $figures $pA) 'A drafted while B and C wait takes the remainder'
        Assert-True ((& $figures $pA) -ne $shareA) "the remainder differs from A's share ($(& $figures $pA) / $shareA)"
        $dA = New-SrDraft $sr.Clerk (New-SrReturn $inv.id @($lA.id) @((New-SrTender 'Card' ([decimal]$pA.total))))
        Assert-Equal 'Submitted' (Invoke-SrPost $sr.Clerk $dA.id).Json.data.status 'A submitted with the remainder'
        $next = Get-SrNextCn
        Assert-Equal 200 (Invoke-SrDecision $sr.Approver $dB.id 'reject').Code 'B rejected'
        Wait-SrReturn $dB.id { param($x) $x.status -eq 'Rejected' } 'B Rejected' 60
        Assert-Equal 200 (Invoke-SrDecision $sr.Approver $dA.id 'approve').Code 'A approved'
        Wait-SrReturn $dA.id { param($x) $x.status -eq 'Rejected' } 'A Rejected by the re-check at the answer' 60
        $x = Get-SrReturn $dA.id
        Assert-True ("$($x.rejectionReason)" -like 'sales.return.figures_changed:*' -and $null -eq $x.number) "figures_changed kept as the reason, not numbered ($($x.rejectionReason))"
        Assert-Equal $next (Get-SrNextCn) 'no CN number taken by the rejected answer'
        Assert-Equal 200 (Invoke-SrDecision $sr.Approver $dC.id 'approve').Code 'C approved'
        Wait-SrReturn $dC.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } 'C posted (its share unchanged)'
        $rc = Get-SrReturn $dC.id

        # 2. At Post: A drafted by share, B submitted meanwhile -> A is now the last return; Post 409, still a draft; saved again -> the remainder.
        $pA2 = Get-SrPreview $inv.id @($lA.id)
        Assert-Equal $shareA (& $figures $pA2) 'A by share while only C is posted'
        $dA2 = New-SrDraft $sr.Clerk (New-SrReturn $inv.id @($lA.id) @((New-SrTender 'Card' ([decimal]$pA2.total))))
        $pB2 = Get-SrPreview $inv.id @($lB.id)
        $dB2 = New-SrDraft $sr.Clerk (New-SrReturn $inv.id @($lB.id) @((New-SrTender 'Card' ([decimal]$pB2.total))))
        Assert-Equal 'Submitted' (Invoke-SrPost $sr.Clerk $dB2.id).Json.data.status 'B submitted again'
        Assert-InvError (Invoke-SrPost $sr.Clerk $dA2.id) 409 'sales.return.figures_changed' 'Post of A drafted by share'
        $still = Get-SrReturn $dA2.id
        Assert-True ($still.status -eq 'Draft' -and $null -eq $still.number) 'A still a draft, not numbered'
        $pA3 = Get-SrPreview $inv.id @($lA.id) $dA2.id
        $u = Invoke-SrAs $sr.Clerk PUT "returns/$($dA2.id)" @{ return = (New-SrReturn $inv.id @($lA.id) @((New-SrTender 'Card' ([decimal]$pA3.total)))); rowVersion = $still.rowVersion }
        Assert-Equal "200|$(& $rest $pB2 $rc)" "$($u.Code)|$(& $figures $u.Json.data)" "A saved again with the remainder ($($u.Body))"
        Assert-Equal 'Submitted' (Invoke-SrPost $sr.Clerk $dA2.id).Json.data.status 'A submitted after saving again'
        foreach ($d in @($dB2, $dA2)) {
            Assert-Equal 200 (Invoke-SrDecision $sr.Approver $d.id 'approve').Code "approved $($d.draftRef)"
            Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' -and $x.stockStatus -eq 'Returned' } "posted $($d.draftRef)"
        }
        $posted = @($rc, (Get-SrReturn $dA2.id), (Get-SrReturn $dB2.id))
        $sum = { param([string] $k) Format-SrMoney (($posted | ForEach-Object { [decimal]$_.$k } | Measure-Object -Sum).Sum) }
        Assert-Equal "$(Format-SrMoney $inv.cgst)|$(Format-SrMoney $inv.sgst)|$(Format-SrMoney $inv.cess)|$(Format-SrMoney $inv.total)" "$(& $sum 'cgst')|$(& $sum 'sgst')|$(& $sum 'cess')|$(& $sum 'total')" 'the three credit notes add up to the invoice exactly'
    }
    finally { Remove-SrRule $rule }
}

Invoke-TestCase 'SR-15' 'Same invoice at the same moment (TC-C10b-2): two returns of the two lines of one invoice posted at once and approved at once -> serialised by the invoice row lock: never a wrong total (posted ones numbered consecutively; any refused or rejected one only with figures_changed); the rest returned -> every credit note of the invoice adds up to it exactly, nothing left to return' {
    $inv = Complete-SrInvoice @((Get-SrTag), (Get-SrTag)) $sr.C2 { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    $lines = @($inv.lines | Sort-Object lineNo)
    $drafts = @(foreach ($l in $lines) { New-SrDraft $sr.Admin (New-SrReturn $inv.id @($l.id) @((New-SrTender 'Card' ([decimal](Get-SrPreview $inv.id @($l.id)).total)))) })
    $rule = Set-SrRule 'sales.return'
    try {
        $codes = @(Invoke-SrParallelPost $drafts)
        Assert-True (@($codes | Where-Object { $_ -notin 200, 409 }).Count -eq 0 -and @($codes | Where-Object { $_ -eq 200 }).Count -ge 1) "both posted at once: 200 or 409 only, at least one submitted ($($codes -join ','))"
        foreach ($n in 0..1) {
            if ($codes[$n] -eq 409) {
                Assert-InvError (Invoke-SrPost $sr.Admin $drafts[$n].id) 409 'sales.return.figures_changed' "the refused one refused only for changed figures ($($drafts[$n].draftRef))"
            }
        }
        $waiting = @($drafts | Where-Object { (Get-SrReturn $_.id).status -eq 'Submitted' } | ForEach-Object { $_.id })
        Assert-Equal ((@(1..$waiting.Count | ForEach-Object { '200' })) -join ',') ((Invoke-SrParallelDecision $waiting) -join ',') 'the submitted ones approved at once'
        foreach ($id in $waiting) { Wait-SrReturn $id { param($x) ($x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' -and $x.stockStatus -eq 'Returned') -or $x.status -eq 'Rejected' } "final state of $id" }
        $posted = @($waiting | ForEach-Object { Get-SrReturn $_ } | Where-Object status -eq 'Posted')
        foreach ($r in @($waiting | ForEach-Object { Get-SrReturn $_ } | Where-Object status -eq 'Rejected')) {
            Assert-True ("$($r.rejectionReason)" -like 'sales.return.figures_changed:*') "a rejection only for changed figures ($($r.rejectionReason))"
        }
        if ($posted.Count -eq 2) {
            $seq = @($posted | ForEach-Object { [int]("$($_.number)" -replace '^.*/', '') } | Sort-Object)
            Assert-Equal 1 ($seq[1] - $seq[0]) "the two posted with consecutive numbers ($($posted.number -join ', '))"
        }
    }
    finally { Remove-SrRule $rule }
    # Whatever is left (refused or rejected) is returned now: every credit note of the invoice adds up to it exactly.
    foreach ($d in $drafts) {
        $x = Get-SrReturn $d.id
        if ($x.status -eq 'Draft') { $null = Invoke-SrAs $sr.Admin POST "returns/$($d.id)/cancel" @{ rowVersion = $x.rowVersion } }
    }
    foreach ($l in @((Invoke-SrAs $sr.Admin GET "invoices/$($inv.id)/returnable").Json.data.lines | Where-Object returnable)) { $null = Complete-SrFullRefund $inv.id @($l.invoiceLineId) 'Card' }
    Assert-Equal "$(Format-SrMoney $inv.cgst)|$(Format-SrMoney $inv.sgst)|$(Format-SrMoney $inv.total)|0" (Get-SrScalar "select sum(cgst)::numeric(19,2)||'|'||sum(sgst)::numeric(19,2)||'|'||sum(total)::numeric(19,2)||'|'||(select count(*) from sales.sales_invoice_lines il where il.invoice_id = '$($inv.id)' and not exists (select 1 from sales.sales_return_lines rl join sales.sales_returns r2 on r2.id = rl.return_id where rl.invoice_line_id = il.id and r2.status = 'Posted')) from sales.sales_returns where invoice_id = '$($inv.id)' and status = 'Posted';") 'the posted credit notes add up to the invoice; every line returned once'
}

Invoke-TestCase 'SR-16' 'Cumulative cash refunds (TC-C10b-3, AB-C10b-5): an invoice paid 40,000 cash + card; the first return refunded in cash -> the second''s cash refundable = 40,000 less it; a draft saved before with more cash 422 cash_refund_exceeds at Post (re-check); one paisa above the rest 422; exactly the rest posted (cash refunded in all = the cash taken)' {
    $inv = Complete-SrInvoice @((Get-SrTag), (Get-SrTag)) $sr.C2 { param($t) @((New-SrInvoiceTender 'Cash' 40000), (New-SrInvoiceTender 'Card' ($t - 40000))) }
    $lA = @($inv.lines | Sort-Object lineNo)[0]
    $lB = @($inv.lines | Sort-Object lineNo)[1]
    $pA = Get-SrPreview $inv.id @($lA.id)
    Assert-Equal '40000.00' (Format-SrMoney $pA.cashRefundable) 'cash refundable = the invoice cash'
    $pB = Get-SrPreview $inv.id @($lB.id)
    $early = New-SrDraft $sr.Admin (New-SrReturn $inv.id @($lB.id) @((New-SrTender 'Cash' 20000), (New-SrTender 'Card' ([decimal]$pB.total - 20000))))
    $rA = Complete-SrReturn $sr.Admin (New-SrReturn $inv.id @($lA.id) @((New-SrTender 'Cash' ([decimal]$pA.total))))
    $rest = 40000 - [decimal]$rA.total
    Assert-True ($rest -lt 20000) "the cash left ($rest) is below the early draft's cash"
    $pB2 = Get-SrPreview $inv.id @($lB.id) $early.id
    Assert-Equal (Format-SrMoney $rest) (Format-SrMoney $pB2.cashRefundable) 'cash refundable reduced by the first return'
    Assert-InvError (Invoke-SrPost $sr.Admin $early.id) 422 'sales.return.cash_refund_exceeds' 'Post of the early draft (re-check of the cash already refunded)'
    $still = Get-SrReturn $early.id
    Assert-True ($still.status -eq 'Draft' -and $null -eq $still.number) 'still a draft'
    $total = [decimal]$pB2.total
    Assert-InvError (Invoke-SrAs $sr.Admin PUT "returns/$($early.id)" @{ return = (New-SrReturn $inv.id @($lB.id) @((New-SrTender 'Cash' ($rest + 0.01)), (New-SrTender 'Card' ($total - $rest - 0.01)))); rowVersion = $still.rowVersion }) 422 'sales.return.cash_refund_exceeds' 'one paisa above the cash left'
    $u = Invoke-SrAs $sr.Admin PUT "returns/$($early.id)" @{ return = (New-SrReturn $inv.id @($lB.id) @((New-SrTender 'Cash' $rest), (New-SrTender 'Card' ($total - $rest)))); rowVersion = $still.rowVersion }
    Assert-Equal 200 $u.Code "exactly the cash left ($($u.Body))"
    Assert-Equal 200 (Invoke-SrPost $sr.Admin $early.id).Code 'posted'
    Wait-SrReturn $early.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } 'posted and journalled'
    Assert-Equal '40000.00' (Get-SrScalar "select sum(t.amount)::numeric(19,2) from sales.sales_return_tenders t join sales.sales_returns r on r.id = t.return_id where r.invoice_id = '$($inv.id)' and r.status = 'Posted' and t.mode = 'Cash';") 'cash refunded in all = the cash taken'
}

Invoke-TestCase 'SR-17' 'IGST, cess and round-off (TC-C10b-4): a registered Karnataka customer from the Kerala branch, chains under GST 3 % + cess 1 % -> invoice IGST + cess, no CGST / SGST; returned in three parts: IGST and cess by share, a part with round-off on (credit note rounded, RoundOffDebit / RoundOffCredit in the journal), the last part taking the remainder -> IGST and cess of the credit notes = the invoice''s' {
    $tax = "$GatewayUrl/api/v1/accounts/tax"
    Assert-True ([bool]$sr.CessCode) 'the GST 3 % + cess 1 % tax code of SR-14'
    $gst3 = @((Invoke-InvAs $sr.Admin GET "$tax/codes").Json.data | Where-Object code -eq 'GST3')[0].id
    foreach ($rule in @(@('SALES_TAX_INVOICE_POSTED', 'IGST', 'Cr'), @('SALES_RETURN_POSTED', 'IGST', 'Dr'))) {
        $r = Invoke-InvAs $sr.Admin POST "$GatewayUrl/api/v1/accounts/events/mappings" @{ eventCode = $rule[0]; component = $rule[1]; side = $rule[2]; accountSource = 'Fixed'; ledgerAccountId = $sr.Tax }
        Assert-Equal 201 $r.Code "mapping $($rule -join ' ') ($($r.Body))"
    }
    $address = @(@{ addressTypeCode = 'BILLING'; line1 = 'RT Street 9'; city = 'Bengaluru'; region = 'Karnataka'; postalCode = '560001'; countryCode = 'IN' })
    $k = New-RtParty $sr.Admin @{ partyType = 'Customer'; registrationType = 'Registered'; gstin = (New-SrGstin '29' 7); stateCode = $null; receivableAccountId = $sr.Receivable; addresses = $address; code = "K-$srTag"; name = "RT party K $srTag" }
    Assert-Equal 201 $k.Code "Karnataka customer ($($k.Body))"
    $tags = @((Get-SrTag), (Get-SrTag), (Get-SrTag))
    try {
        Set-SrCategory 'CHAIN' @{ taxCodeId = $sr.CessCode }
        Wait-Until { [decimal](Invoke-SrAs $sr.Admin POST 'invoices/preview' @{ invoice = (New-SrInvoice $tags $k.Json.data.id @()); invoiceId = $null }).Json.data.cess -gt 0 } 60 'cess applied by the invoice preview'
        $inv = Complete-SrInvoice $tags $k.Json.data.id { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    }
    finally {
        Set-SrCategory 'CHAIN' @{ taxCodeId = $gst3 }
        Wait-Until { [decimal](Invoke-SrAs $sr.Admin POST 'invoices/preview' @{ invoice = (New-SrInvoice @($sr.Tags[$sr.NextTag]) $null @()); invoiceId = $null }).Json.data.cess -eq 0 } 60 'chains back to GST 3 % without cess'
    }
    Assert-True ($inv.interState -and [decimal]$inv.igst -gt 0 -and [decimal]$inv.cess -gt 0 -and [decimal]$inv.cgst -eq 0 -and [decimal]$inv.sgst -eq 0) "inter-state invoice: IGST $($inv.igst) + cess $($inv.cess), no CGST / SGST"
    $lines = @($inv.lines | Sort-Object lineNo)
    $whole = [decimal]($lines | Measure-Object -Property tax -Sum).Sum

    $r1 = Complete-SrFullRefund $inv.id @($lines[0].id) 'Card'
    Assert-Equal "$(Format-SrMoney (Get-SrShare $inv.igst $lines[0].tax $whole))|$(Format-SrMoney (Get-SrShare $inv.cess $lines[0].tax $whole))|0.00|0.00" "$(Format-SrMoney $r1.igst)|$(Format-SrMoney $r1.cess)|$(Format-SrMoney $r1.cgst)|$(Format-SrMoney $r1.sgst)" 'first part: IGST and cess by share'
    Assert-Equal (Format-SrMoney ([decimal]$r1.igst + [decimal]$r1.cess)) ((Get-SrJournal $r1.journalNumber) -split '\|')[5] 'journal: IGST + cess debited to output tax'

    try {
        Assert-True ((Set-InvSetting $sr.Admin 'sales.invoice.round-off' $true).Code -in 200, 201, 204) 'round-off on'
        Wait-Until { [decimal](Invoke-SrAs $sr.Admin POST 'returns/preview' @{ invoiceId = $inv.id; invoiceLineIds = @($lines[1].id); returnId = $null }).Json.data.roundOff -ne 0 } 60 'round-off applied by the return preview'
        $p2 = Get-SrPreview $inv.id @($lines[1].id)
        $exact = [decimal]$p2.taxable + [decimal]$p2.igst + [decimal]$p2.cess
        Assert-Equal "$(Format-SrMoney ([decimal]::Round($exact, 0, [MidpointRounding]::AwayFromZero)))|$(Format-SrMoney ([decimal]::Round($exact, 0, [MidpointRounding]::AwayFromZero) - $exact))" "$(Format-SrMoney $p2.total)|$(Format-SrMoney $p2.roundOff)" 'credit note rounded to the rupee'
        $r2 = Complete-SrReturn $sr.Admin (New-SrReturn $inv.id @($lines[1].id) @((New-SrTender 'Card' ([decimal]$p2.total))))
        $ro = Get-SrEngineScalar "select (coalesce(sum(l.debit), 0) - coalesce(sum(l.credit), 0))::numeric(19,2) from engine.journal_lines l join engine.journals j on j.id = l.journal_id where j.organization_id = '$($sr.Company)' and j.number = '$($r2.journalNumber)' and l.ledger_account_id = '$($sr.RoundOff)';"
        Assert-Equal (Format-SrMoney $r2.roundOff) $ro 'journal: round-off Dr (RoundOffDebit) or Cr (RoundOffCredit) the round-off account by the credit note round-off'
    }
    finally { $null = Set-InvSetting $sr.Admin 'sales.invoice.round-off' $null }
    Wait-Until { [decimal](Invoke-SrAs $sr.Admin POST 'returns/preview' @{ invoiceId = $inv.id; invoiceLineIds = @($lines[2].id); returnId = $null }).Json.data.roundOff -eq 0 } 60 'round-off off again'

    $r3 = Complete-SrFullRefund $inv.id @($lines[2].id) 'Card'
    Assert-Equal "$(Format-SrMoney ([decimal]$inv.igst - [decimal]$r1.igst - [decimal]$r2.igst))|$(Format-SrMoney ([decimal]$inv.cess - [decimal]$r1.cess - [decimal]$r2.cess))" "$(Format-SrMoney $r3.igst)|$(Format-SrMoney $r3.cess)" 'the last part takes the remainder of IGST and cess'
    Assert-Equal "$(Format-SrMoney $inv.igst)|$(Format-SrMoney $inv.cess)" "$(Format-SrMoney ([decimal]$r1.igst + [decimal]$r2.igst + [decimal]$r3.igst))|$(Format-SrMoney ([decimal]$r1.cess + [decimal]$r2.cess + [decimal]$r3.cess))" 'IGST and cess of the credit notes = the invoice'
}

Invoke-TestCase 'SR-18' 'Return date and window by the business date (TC-C10b-5, SR-R1 G3-C10b decision): the Development-only Sales:Testing:ClockOffsetDays moves the Sales date; window 3 days; +2 days: a draft of day 0 posted is dated the day of Post, a return submitted on day 0 and approved is dated the posting day; +5 days (window closed): preview, a new return and Post of an old draft 422 window_closed, an approval Rejected (not numbered); back to the real date; the setting refused outside Development' {
    $inv = Complete-SrInvoice @((Get-SrTag), (Get-SrTag), (Get-SrTag), (Get-SrTag)) $sr.C2 { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    $lines = @($inv.lines | Sort-Object lineNo)
    $day0 = Get-SrBusinessDate
    $invoiceDate = Format-SrDate $inv.invoiceDate
    $rule = $null
    $restarted = $false
    $drafts = @()
    try {
        Assert-True ((Set-InvSetting $sr.Admin 'sales.return.max-days' 3).Code -in 200, 201, 204) 'window of 3 days'
        Wait-Until { (Format-SrDate (Invoke-SrAs $sr.Admin GET "invoices/$($inv.id)/returnable").Json.data.windowEnds) -eq (Add-SrDays $invoiceDate 3) } 60 'window ends 3 days after the invoice'
        $drafts = @(foreach ($l in $lines) { New-SrDraft $sr.Admin (New-SrReturn $inv.id @($l.id) @((New-SrTender 'Card' ([decimal](Get-SrPreview $inv.id @($l.id)).total)))) })
        Assert-Equal $day0 (Format-SrDate $drafts[0].returnDate) 'drafts dated day 0'
        $rule = Set-SrRule 'sales.return'
        Assert-Equal 'Submitted' (Invoke-SrPost $sr.Admin $drafts[2].id).Json.data.status 'a return submitted on day 0'

        $shifted = $testRetries.Clone()
        $shifted['Sales__Testing__ClockOffsetDays'] = '2'
        Restart-SrSales $shifted
        $restarted = $true
        Assert-Equal (Add-SrDays $day0 2) (Get-SrBusinessDate) 'Sales business date moved 2 days'
        Assert-Equal 'True' "$((Invoke-SrAs $sr.Admin GET "invoices/$($inv.id)/returnable").Json.data.windowOpen)" 'window still open on day 2'
        $s = Invoke-SrPost $sr.Admin $drafts[0].id
        Assert-Equal "200|Submitted|$(Add-SrDays $day0 2)" "$($s.Code)|$($s.Json.data.status)|$(Format-SrDate $s.Json.data.returnDate)" "a draft of day 0 posted on day 2 is dated day 2 ($($s.Body))"
        foreach ($d in @($drafts[0], $drafts[2])) {
            Assert-Equal 200 (Invoke-SrDecision $sr.Approver $d.id 'approve').Code "approved $($d.draftRef)"
            Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Posted' } "posted $($d.draftRef)"
            $x = Get-SrReturn $d.id
            Assert-Equal "$(Add-SrDays $day0 2)|$(Add-SrDays $day0 2)" "$(Format-SrDate $x.returnDate)|$(Format-SrDate (Get-SrEngineScalar "select journal_date from engine.journals where organization_id = '$($sr.Company)' and number = '$($x.journalNumber)';"))" "credit note $($x.number) and its journal dated the posting day"
        }
        Assert-Equal 'Submitted' (Invoke-SrPost $sr.Admin $drafts[3].id).Json.data.status 'a return submitted on day 2'

        $shifted['Sales__Testing__ClockOffsetDays'] = '5'
        Restart-SrSales $shifted
        Assert-Equal (Add-SrDays $day0 5) (Get-SrBusinessDate) 'Sales business date moved 5 days'
        $ret = (Invoke-SrAs $sr.Admin GET "invoices/$($inv.id)/returnable").Json.data
        Assert-Equal "False|$(Add-SrDays $invoiceDate 3)" "$($ret.windowOpen)|$(Format-SrDate $ret.windowEnds)" 'window closed by the passing days'
        Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns/preview' @{ invoiceId = $inv.id; invoiceLineIds = @($lines[1].id); returnId = $drafts[1].id }) 422 'sales.return.window_closed' 'preview after the window'
        Assert-InvError (Invoke-SrAs $sr.Admin POST 'returns' (New-SrReturn $inv.id @($lines[1].id) @((New-SrTender 'Card' 100)))) 422 'sales.return.window_closed' 'a new return after the window'
        $next = Get-SrNextCn
        Assert-InvError (Invoke-SrPost $sr.Admin $drafts[1].id) 422 'sales.return.window_closed' 'Post of a draft saved inside the window, after it closed'
        $old = Get-SrReturn $drafts[1].id
        Assert-Equal "Draft||$day0" "$($old.status)|$($old.number)|$(Format-SrDate $old.returnDate)" 'the old draft stays a draft of day 0'
        Assert-Equal 200 (Invoke-SrDecision $sr.Approver $drafts[3].id 'approve').Code 'the return of day 2 approved on day 5'
        Wait-SrReturn $drafts[3].id { param($x) $x.status -eq 'Rejected' } 'Rejected: the window closed before the posting day' 60
        $x = Get-SrReturn $drafts[3].id
        Assert-True ("$($x.rejectionReason)" -like 'sales.return.window_closed:*' -and $null -eq $x.number) "window_closed kept as the reason, not numbered ($($x.rejectionReason))"
        Assert-Equal $next (Get-SrNextCn) 'no CN number taken'
    }
    finally {
        if ($rule) { Remove-SrRule $rule }
        $null = Set-InvSetting $sr.Admin 'sales.return.max-days' $null
        if ($restarted) { Restart-SrSales $testRetries }
    }
    Assert-Equal $day0 (Get-SrBusinessDate) 'Sales back on the real date'
    $old = Get-SrReturn $drafts[1].id
    $null = Invoke-SrAs $sr.Admin POST "returns/$($drafts[1].id)/cancel" @{ rowVersion = $old.rowVersion }

    $port = 7249
    Assert-True (-not (Test-NexoraPortInUse $port) -and -not (Test-NexoraPortInUse ($port + 1))) "test ports $port / $($port + 1) free"
    $started = $null
    try {
        $started = Start-TestService 'sales-prod-seam' $SalesProject $port @{
            ASPNETCORE_ENVIRONMENT = 'Production'; Sales__Testing__ClockOffsetDays = '5'
            Kestrel__Endpoints__Http__Url = "http://localhost:$port"; Kestrel__Endpoints__Grpc__Url = "http://localhost:$($port + 1)"
        }
        throw 'The Sales service started in Production with the test clock offset set.'
    }
    catch {
        Assert-True ("$_" -like '*exited during startup*') "the service refused to start ($_)"
    }
    finally { if ($started) { Stop-TestService $started } }
    $log = ((Get-ServiceLog 'sales-prod-seam') + (Get-Content (Join-Path $TestRunDir 'sales-prod-seam.log.err') -ErrorAction SilentlyContinue)) -join "`n"
    Assert-True ($log -like '*ClockOffsetDays is a Development-only test setting*') 'clear refusal message in the log'
}

Invoke-TestCase 'SR-19' 'Workflow answer redelivered (TC-C10b-6): the ApprovalCompletedV1 of a posted return captured from RabbitMQ and published again - the same event (new message id) and the same answer as a new event -> both consumed (inbox), nothing posted again: one number, one journal, one SRN document, the sequence and the return unchanged, posted audited once' {
    $exchange = 'Nexora.Contracts.IntegrationEvents.Workflow.ApprovalCompletedV1'
    $capture = "rt-capture-sr-$srTag"
    $i = Complete-SrInvoice @((Get-SrTag)) $null { param($t) @((New-SrInvoiceTender 'Card' $t)) }
    $p = Get-SrPreview $i.id @($i.lines[0].id)
    $d = New-SrDraft $sr.Admin (New-SrReturn $i.id @($i.lines[0].id) @((New-SrTender 'Card' ([decimal]$p.total))))
    Invoke-Mq PUT "/exchanges/nexora/$(ConvertTo-UriPart $exchange)" @{ type = 'fanout'; durable = $true; auto_delete = $false } | Out-Null
    New-CaptureQueue $capture $exchange
    try {
        Assert-Equal 200 (Invoke-SrPost $sr.Admin $d.id).Code 'return submitted (no rule: approved at once)'
        Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Returned' -and $x.accountingStatus -eq 'Posted' } 'posted, returned and journalled'
        Wait-Until { $script:srAnswer = @(Get-CapturedMessages $capture | Where-Object { $_.Text -like "*$($d.id)*" }); $script:srAnswer.Count -ge 1 } 30 'the approval answer captured'
        $answer = $script:srAnswer[0]
        $eventId = [regex]::Match($answer.Text, '"eventId"\s*:\s*"([0-9a-fA-F-]{36})"', 'IgnoreCase').Groups[1].Value
        Assert-True ([bool]$eventId) 'event id of the answer'
        $before = Get-SrReturn $d.id
        $next = Get-SrNextCn
        Assert-True (Publish-SrCopy $answer $exchange) 'the same event published again'
        $newEvent = [guid]::NewGuid().ToString()
        Assert-True (Publish-SrCopy $answer $exchange $newEvent) 'the same answer published as a new event'
        Wait-Until { (Get-SrScalar "select count(*) from sales.processed_integration_events where event_id = '$newEvent' and consumer = 'sales.approval-completed';") -eq '1' } 60 'the new event consumed by Sales'
        Start-Sleep -Seconds 3
        Assert-Equal '1' (Get-SrScalar "select count(*) from sales.processed_integration_events where event_id = '$eventId' and consumer = 'sales.approval-completed';") 'the original event recorded once'
        $after = Get-SrReturn $d.id
        Assert-Equal "Posted|$($before.number)|$($before.rowVersion)|$($before.journalNumber)" "$($after.status)|$($after.number)|$($after.rowVersion)|$($after.journalNumber)" 'the return unchanged (same number, row version and journal)'
        Assert-Equal $next (Get-SrNextCn) 'no CN number taken'
        Assert-Equal '1' (Get-SrEngineScalar "select count(*) from engine.journals where organization_id = '$($sr.Company)' and source_module = 'Sales' and source_document_id::text = '$($d.id)';") 'one journal'
        Assert-Equal '1' (Get-InvScalar "select count(*) from inventory.stock_documents where source_document_id = '$($d.id)';") 'one SRN document'
        Assert-Equal 1 (Get-SrAuditCount $d.id 'sales.return.posted') 'posted audited once'
    }
    finally { Remove-CaptureQueue $capture }
}

if ($IncludeOutageTests) {
    $srEngineProject = Join-Path $NexoraApiRoot 'src\Services\AccountingEngine\Nexora.AccountingEngine.Api'

    Invoke-TestCase 'SR-10' 'Outage: Inventory stopped -> a return posts with stock Pending, Returned after the restart; Engine stopped -> the preview of a credit invoice 503, a card return posts with accounting Pending, journalled after the restart' {
        $tag = Get-SrTag
        $i = Complete-SrInvoice @($tag) $null { param($t) @((New-SrInvoiceTender 'Card' $t)) }
        $p = Get-SrPreview $i.id @($i.lines[0].id)
        $d = New-SrDraft $sr.Admin (New-SrReturn $i.id @($i.lines[0].id) @((New-SrTender 'Card' ([decimal]$p.total))))
        $stopped = $false
        try {
            Stop-TestService $script:inventoryService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7221) -and -not (Test-NexoraPortInUse 7222) } 30 'Inventory stopped'
            Assert-Equal 200 (Invoke-SrPost $sr.Admin $d.id).Code 'return submitted with Inventory stopped'
            Wait-SrReturn $d.id { param($x) $x.status -eq 'Posted' -and $x.stockStatus -eq 'Pending' } 'posted, stock pending'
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
        Wait-SrReturn $d.id { param($x) $x.stockStatus -eq 'Returned' } 'Returned after the restart' 180
        Assert-Equal 'InStock' (Get-SrPieceStatus $tag) 'piece back in stock'

        $tag2 = Get-SrTag
        $credit = Complete-SrInvoice @($tag2) $sr.C1 { param($t) @((New-SrInvoiceTender 'Credit' $t)) }
        $tag3 = Get-SrTag
        $card = Complete-SrInvoice @($tag3) $null { param($t) @((New-SrInvoiceTender 'Card' $t)) }
        $cp = Get-SrPreview $card.id @($card.lines[0].id)
        $e = New-SrDraft $sr.Admin (New-SrReturn $card.id @($card.lines[0].id) @((New-SrTender 'Card' ([decimal]$cp.total))))
        $stopped = $false
        try {
            Stop-TestService $script:engineService
            $stopped = $true
            Wait-Until { -not (Test-NexoraPortInUse 7161) -and -not (Test-NexoraPortInUse 7162) } 30 'Engine stopped'
            Assert-Equal 503 (Invoke-SrAs $sr.Admin POST 'returns/preview' @{ invoiceId = $credit.id; invoiceLineIds = @($credit.lines[0].id); returnId = $null }).Code 'credit invoice preview unavailable (open amount from the Engine)'
            Assert-Equal 200 (Invoke-SrPost $sr.Admin $e.id).Code 'card return submitted with the Engine stopped'
            Wait-SrReturn $e.id { param($x) $x.status -eq 'Posted' -and $x.accountingStatus -eq 'Pending' } 'posted, accounting pending'
            $script:engineService = Start-TestService 'engine' $srEngineProject 7161 $testRetries
            $stopped = $false
            Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
        }
        finally {
            if ($stopped) {
                $script:engineService = Start-TestService 'engine' $srEngineProject 7161 $testRetries
                Wait-Until { (Invoke-Api GET "$EngineUrl/health/ready" -NoAuth).Code -eq 200 } 90 'Engine readiness after restart'
            }
        }
        Wait-SrReturn $e.id { param($x) $x.accountingStatus -eq 'Posted' -and $x.stockStatus -eq 'Returned' } 'journalled after the restart' 180
        Assert-Equal '1' (Get-SrEngineScalar "select count(*) from engine.journals where organization_id = '$($sr.Company)' and source_document_id::text = '$($e.id)';") 'one journal'
    }
}
