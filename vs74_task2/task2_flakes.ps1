# ПАКЕТ VS-74, ЗАДАЧА 2 — повторы для флейков (санкция Q11). Только чтение статуса CodeMerger + запись отчёта.
# 20x полный BUDcad_2.2.Tests; 50x Hx_PipeTemperaturesFollow; 50x Furnace_Inertia_Tau (фильтр).
$ErrorActionPreference = 'Continue'
$api   = 'http://127.0.0.1:8787/api/'
$coreId = '687033283031487dbb31e86421090feb'
$out    = 'D:\Работа\И --- И ---\Репозитории GITHUB\CRM1\TEMP\vs74_task2'
$log    = Join-Path $out 'task2_log.txt'
$csv    = Join-Path $out 'task2_results.csv'

function W($m) {
    $l = "[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $m
    Add-Content -LiteralPath $log -Value $l -Encoding utf8
    Write-Output $l
}
function Api($o) {
    $b = $o | ConvertTo-Json -Depth 6 -Compress
    Invoke-RestMethod -Uri $api -Method Post -Body $b -ContentType 'application/json; charset=utf-8' -TimeoutSec 60
}
function Enqueue([string]$extra) {
    $a = @{ id = $coreId; kind = 'test'; config = 'Release' }
    if ($extra) { $a['extra'] = $extra }
    $r = Api @{ cmd = 'runs.run'; args = $a }
    if (-not $r.results[0].ok) { throw "enqueue failed: $($r.results[0].error)" }
    return $r.results[0].id
}
function Wait-Run([string]$id, [int]$maxSec) {
    $t0 = Get-Date; $g = $null
    while (((Get-Date) - $t0).TotalSeconds -lt $maxSec) {
        Start-Sleep -Seconds 10
        try { $g = (Api @{ cmd = 'runs.get'; args = @{ id = $id } }).results[0] } catch { continue }
        if ($g.status -notin @('Running', 'Queued', 'InQueue')) { return $g }
    }
    return $g
}
function Read-Trx([string]$id) {
    $d = Join-Path $env:APPDATA "CodeMerger\runs\trx\$id"
    if (-not (Test-Path $d)) { return $null }
    $f = Get-ChildItem -LiteralPath $d -Filter *.trx -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $f) { return $null }
    try { $x = [xml](Get-Content -LiteralPath $f.FullName -Raw) } catch { return $null }
    $c = $x.TestRun.ResultSummary.Counters
    $fails = @($x.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' } | ForEach-Object {
        [pscustomobject]@{ name = $_.testName; msg = (($_.Output.ErrorInfo.Message) -replace '\s+', ' ').Trim() }
    })
    [pscustomobject]@{ total = $c.Total; passed = $c.Passed; failed = $c.Failed; skipped = $c.NotExecuted; trx = $f.FullName; fails = $fails }
}
function One([string]$label, [int]$i, [string]$extra) {
    try {
        $id = Enqueue $extra
        $g  = Wait-Run $id 2400
        $t  = Read-Trx $id
        $failStr = ''
        if ($t) {
            foreach ($f in $t.fails) { $failStr += " || FAIL: $($f.name) :: $($f.msg)" }
            W ("{0} {1}/50 id={2} status={3} exit={4} total={5} passed={6} failed={7} skipped={8}{9}" -f $label, $i, $id, $g.status, $g.exitCode, $t.total, $t.passed, $t.failed, $t.skipped, $failStr)
            return [pscustomobject]@{ label = $label; i = $i; id = $id; status = $g.status; exitCode = $g.exitCode; total = $t.total; passed = $t.passed; failed = $t.failed; skipped = $t.skipped; fails = ($t.fails | ForEach-Object { $_.name + ': ' + $_.msg }) -join ' ||| ' }
        } else {
            W ("{0} {1} id={2} status={3} exit={4} summary={5} NO_TRX" -f $label, $i, $id, $g.status, $g.exitCode, $g.summary)
            return [pscustomobject]@{ label = $label; i = $i; id = $id; status = $g.status; exitCode = $g.exitCode; total = ''; passed = ''; failed = ''; skipped = ''; fails = "NO_TRX summary=$($g.summary)" }
        }
    } catch {
        W ("{0} {1} ERROR: {2}" -f $label, $i, $_)
        return [pscustomobject]@{ label = $label; i = $i; id = ''; status = 'ERROR'; exitCode = ''; total = ''; passed = ''; failed = ''; skipped = ''; fails = "$_" }
    }
}

W '=== VS-74 TASK2 START ==='
$rows = @()

W '--- phase 1: 20x full BUDcad_2.2.Tests ---'
for ($i = 1; $i -le 20; $i++) { $rows += One 'FULL' $i $null }

$tests = @(
    @{ label = 'HX';   fqn = 'FullyQualifiedName=TechScheme.Tests.IntegrationProbeV552Tests.Hx_PipeTemperaturesFollow' },
    @{ label = 'FURN'; fqn = 'FullyQualifiedName=TechScheme.Tests.IntegrationProbeV552Tests.Furnace_Inertia_Tau' }
)
foreach ($t in $tests) {
    W ("--- phase: 50x {0} ---" -f $t.label)
    for ($i = 1; $i -le 50; $i++) { $rows += One $t.label $i ('--filter "' + $t.fqn + '"') }
}

$rows | Export-Csv -LiteralPath $csv -NoTypeInformation -Encoding utf8

W '=== SUMMARY ==='
foreach ($g in ($rows | Group-Object label)) {
    $st = ($g.Group | Group-Object status | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ', '
    $fails = @($g.Group | Where-Object { $_.failed -ne '' -and [int]$_.failed -gt 0 }).Count
    W ("{0}: n={1} status[{2}] runs_with_red={3}" -f $g.Name, $g.Count, $st, $fails)
}
foreach ($g in ($rows | Where-Object { $_.fails } | Group-Object label)) {
    $uniq = $g.Group | ForEach-Object { $_.fails } | Sort-Object -Unique
    foreach ($u in $uniq) { W ("{0} FAIL-MSG: {1}" -f $g.Name, $u) }
}
W '=== VS-74 TASK2 END ==='
