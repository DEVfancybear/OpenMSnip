#Requires -Version 7
<#
Runs the tests in several processes side by side and prints failures and totals. The exit code is 0 when everything passed.
  scripts/test.ps1                          builds nothing: expects tests/OpenMSnip.Tests built as Release
  scripts/test.ps1 -Exe <OpenMSnip.Tests.exe> -Filter 'ui keys' -Parts 2 -Pictures artifacts/look
The tests on the real desktop (--live) are not part of this.
#>
param([string]$Exe, [string]$Filter, [int]$Parts = [Math]::Clamp([Environment]::ProcessorCount / 2, 2, 6), [string]$Pictures, [int]$Minutes = 10)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
if (-not $Exe) { $Exe = "$root/tests/OpenMSnip.Tests/bin/Release/net11.0-windows10.0.19041.0/OpenMSnip.Tests.exe" }
$Exe = (Resolve-Path $Exe).Path
$logs = Join-Path ([IO.Path]::GetTempPath()) "OpenMSnip-tests-$PID"
New-Item -ItemType Directory $logs | Out-Null
try {
    $runs = foreach ($part in 1..$Parts) {
        $arguments = @('--part', "$part/$Parts", '--times')
        if ($Filter) { $arguments += '"' + $Filter + '"' }
        if ($Pictures) { New-Item -ItemType Directory -Force $Pictures | Out-Null; $arguments += '--out', ('"' + (Resolve-Path $Pictures).Path + '"') }
        $process = Start-Process $Exe $arguments -PassThru -NoNewWindow -RedirectStandardOutput "$logs/$part.txt" -RedirectStandardError "$logs/$part.err"
        # Without this the exit code is not kept.
        $null = $process.Handle
        $process
    }
    $deadline = [DateTime]::UtcNow.AddMinutes($Minutes)
    $failed = 0; $passed = 0
    foreach ($part in 1..$Parts) {
        $process = $runs[$part - 1]
        if (-not $process.WaitForExit([Math]::Max(0, [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds))) { $process.Kill($true); "Part $part did not end within $Minutes minutes."; $failed++ }
        $output = Get-Content "$logs/$part.txt"
        $output | Where-Object { $_ -match '^(FAIL|     |   at OpenMSnip)' }
        Get-Content "$logs/$part.err"
        if ($output -join "`n" -match '(\d+) passed, (\d+) failed') { $passed += $Matches[1]; $failed += $Matches[2] }
        elseif ($process.HasExited) { "Part $part ended early with code $($process.ExitCode):"; $output | Select-Object -Last 15; $failed++ }
    }
    'Slowest:'
    Get-Content "$logs/*.txt" | Where-Object { $_ -match '^\s*[\d.,]+ s  ' } | Sort-Object { [double](($_ -split ' s  ')[0].Trim().Replace(',', '.')) } -Descending | Select-Object -First 8
    "$passed passed, $failed failed"
}
finally { Remove-Item $logs -Recurse -Force }
if ($failed) { exit 1 }
