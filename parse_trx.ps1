param([string]$name = "run1.trx")
$dir = Join-Path $PSScriptRoot "qwen_trx"
$path = Join-Path $dir $name
[xml]$x = Get-Content -LiteralPath $path -Encoding UTF8
$c = $x.TestRun.Results.UnitTestResult.Counters
"COUNTERS total=$($c.total) executed=$($c.executed) passed=$($c.passed) failed=$($c.failed) error=$($c.error) notExecuted=$($c.notExecuted)"
$fail = $x.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq "Failed" }
"FAILED (" + @($fail).Count + "):"
foreach ($f in $fail) {
    $m = ""
    if ($f.Output.ErrorInfo.Message) { $m = $f.Output.ErrorInfo.Message }
    if ($m.Length -gt 900) { $m = $m.Substring(0, 900) }
    "== " + $f.testName + " :: " + ($m -replace "`r`n|`n", " | ")
}
$ne = $x.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq "NotExecuted" }
"NOTEXECUTED (" + @($ne).Count + "):"
foreach ($n2 in $ne) { "== " + $n2.testName }
$tm = $x.TestRun.Times
"TIME start=$($tm.start) finish=$($tm.finish)"
