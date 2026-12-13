[xml]$x = Get-Content -LiteralPath 'D:\Работа\И --- И ---\Репозитории GITHUB\CRM1\TEMP\qwen_trx_z144\z144_main.trx' -Encoding UTF8
$c = $x.TestRun.Results.UnitTestResult.Counters
if (-not $c) { $c = $x.TestRun.Counters }
"COUNTERS total=$($c.total) executed=$($c.executed) passed=$($c.passed) failed=$($c.failed) notExecuted=$($c.notExecuted)"
$fail = $x.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq "Failed" }
"FAILED (" + @($fail).Count + "):"
foreach ($f in $fail) {
    $m = ""
    if ($f.Output.ErrorInfo.Message) { $m = $f.Output.ErrorInfo.Message }
    if ($m.Length -gt 700) { $m = $m.Substring(0, 700) }
    "== " + $f.testName + " :: " + ($m -replace "`r`n|`n", " | ")
}
$ne = $x.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq "NotExecuted" }
"NOTEXECUTED (" + @($ne).Count + "):"
foreach ($n2 in $ne) { "== " + $n2.testName }
