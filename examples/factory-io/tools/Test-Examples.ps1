# Runs the example projects in virtualplc against simplified scene models (<example>/model.cs, <example>/test.ps1).
# Every example gets its own virtualplc process and its own ports; exit code = number of failed examples.
#   .\Test-Examples.ps1 -Virtualplc C:\Tools\virtualplc\virtualplc.exe [-Example from-a-to-b,palletizer]
param(
    [Parameter(Mandatory = $true)][string]$Virtualplc,
    [string[]]$Example,
    [int]$BasePort = 15200 + 50 * ($PID % 100),
    # The tests run in real time with accelerated scenes: on an overloaded computer they fail without a reason in the project.
    [int]$Parallel = [Math]::Max(1, [Environment]::ProcessorCount - 1),
    [string]$LogDirectory = (Join-Path $env:TEMP 'factory-io-examples'),
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$Virtualplc = (Resolve-Path -LiteralPath $Virtualplc).Path
$Example = @($Example | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
[void](New-Item -ItemType Directory -Force -Path $LogDirectory)
$LogDirectory = (Resolve-Path -LiteralPath $LogDirectory).Path
$directories = @(Get-ChildItem -LiteralPath $root -Directory | Where-Object {
        (Test-Path -LiteralPath (Join-Path $_.FullName 'test.ps1')) -and (-not $Example -or $_.Name -in $Example) })
$running = @(); $failed = 0; $port = $BasePort
function Complete-Finished([int]$Limit) {
    while ($script:running.Count -gt $Limit) {
        $done = @($script:running | Where-Object { $_.Process.HasExited })
        foreach ($r in $done) {
            $text = @(Get-Content -LiteralPath $r.Log -Encoding UTF8)
            if ($text.Count -and $text[-1] -match 'PASSED$') { if ($Quiet) { $text[-1] } else { $text } } else { $script:failed++; $text; "$($r.Name): FAILED" }
        }
        $script:running = @($script:running | Where-Object { $_ -notin $done })
        if (-not $done.Count) { Start-Sleep -Milliseconds 200 }
    }
}
foreach ($directory in $directories) {
    Complete-Finished ($Parallel - 1)
    $log = Join-Path $LogDirectory "$($directory.Name).log"
    $busy = @([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | ForEach-Object { $_.Port })
    while ($port -in $busy -or ($port + 1) -in $busy) { $port += 2 }
    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSScriptRoot\Test-Example.ps1`" -Directory `"$($directory.FullName)`" -Virtualplc `"$Virtualplc`" -Port $port -Log `"$log`""
    if (Test-Path -LiteralPath $log) { Clear-Content -LiteralPath $log }
    $process = Start-Process powershell.exe -ArgumentList $arguments -PassThru -WindowStyle Hidden
    [void]$process.Handle
    $running += [pscustomobject]@{ Name = $directory.Name; Process = $process; Log = $log }
    $port += 2
}
Complete-Finished 0
exit $failed
