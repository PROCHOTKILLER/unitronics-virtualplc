# Runs the test of one example; started by Test-Examples.ps1. The last line of the log is "<scene>: PASSED" or "<scene>: FAILED".
param(
    [Parameter(Mandatory = $true)][string]$Directory,
    [Parameter(Mandatory = $true)][string]$Virtualplc,
    [Parameter(Mandatory = $true)][int]$Port,
    [Parameter(Mandatory = $true)][string]$Log
)
$ErrorActionPreference = 'Stop'
$clock = [Diagnostics.Stopwatch]::StartNew()
$errors = 0
$plc = $null; $scene = $null; $process = $null

function Write-Log([string]$Text) { [IO.File]::AppendAllText($Log, "$Text`r`n") }
function Write-Check([string]$Text, [bool]$Ok, [string]$Detail = '') {
    if (-not $Ok) { $script:errors++ }
    Write-Log ('{0} [{1,5:0.0}s] {2}{3}' -f $(if ($Ok) { 'ok    ' } else { 'FAILED' }), $clock.Elapsed.TotalSeconds, $Text, $(if ($Detail) { " ($Detail)" }))
}
# Value of a symbol of the project, for example Get Boxes.
function Get([string]$Name) { $plc.Read($P.Symbols[$Name].Address) }
function Put([string]$Name, [int]$Value) { $plc.Write($P.Symbols[$Name].Address, $Value) }
function Tap([string]$Name) { Put $Name 1; Start-Sleep -Milliseconds 120; Put $Name 0; Start-Sleep -Milliseconds 120 }
# Panel button of the scene: Start, Stop, Reset. Scenes without a panel use the HMI button.
# The scene must be connected, and the button stays pressed for at least three exchanges with the controller.
function Wait-Exchange([int]$Count) {
    $target = $scene.Cycles + $Count; $limit = $clock.Elapsed.TotalSeconds + 5
    while ($scene.Cycles -lt $target -and $clock.Elapsed.TotalSeconds -lt $limit) { Start-Sleep -Milliseconds 10 }
}
function Press([string]$Button, [int]$Milliseconds = 150) {
    if ($P.Panel) { Wait-Exchange 2; $scene.$Button = $true; Start-Sleep -Milliseconds $Milliseconds; Wait-Exchange 3; $scene.$Button = $false }
    else { Put "Hmi$Button" 1; Start-Sleep -Milliseconds $Milliseconds; Put "Hmi$Button" 0 }
    Start-Sleep -Milliseconds 150
}
function Get-State {
    $names = @('Running') + @($P.Machines.Keys) + @($P.Counters) + @($P.Alarms | ForEach-Object { $_.Name })
    $on = @($P.Outputs | Where-Object { $scene.O[$_.Number] } | ForEach-Object { $_.Name })
    "$(@($names | ForEach-Object { "$_=$(Get $_)" }) -join ' ') outputs: $($on -join ' ')"
}
# A value that has just changed needs up to 300 ms to pass through the scene and the controller.
function Check([string]$Text, [scriptblock]$Condition) {
    $limit = $clock.Elapsed.TotalSeconds + 0.3
    while (-not ($ok = [bool](& $Condition)) -and $clock.Elapsed.TotalSeconds -lt $limit) { Start-Sleep -Milliseconds 25 }
    Write-Check $Text $ok $(if (-not $ok) { Get-State })
}
function Wait([string]$Text, [double]$Seconds, [scriptblock]$Condition) {
    $limit = $clock.Elapsed.TotalSeconds + $Seconds
    while ($clock.Elapsed.TotalSeconds -lt $limit) {
        if ($scene.Error) { throw "scene model: $($scene.Error)" }
        if (& $Condition) { return Write-Check $Text $true }
        [void](Get 'Running')
        Start-Sleep -Milliseconds 25
    }
    Write-Check $Text $false "time limit $Seconds s; $(Get-State)"
    throw 'the test ends here, the next checks depend on this step'
}
# The condition has to stay true for the whole time, after a pause in which a change passes through the scene and the controller.
function Hold([string]$Text, [double]$Seconds, [scriptblock]$Condition) {
    Start-Sleep -Milliseconds 300
    $limit = $clock.Elapsed.TotalSeconds + $Seconds
    while ($clock.Elapsed.TotalSeconds -lt $limit) {
        if (-not (& $Condition)) { return Write-Check $Text $false (Get-State) }
        Start-Sleep -Milliseconds 25
    }
    Write-Check $Text $true
}
# Presses and releases the E-STOP during the operation and restarts it: START has to be refused until the alarm is acknowledged with RESET.
# Held: a condition that has to be true while the button is pressed; Steady: a value that must not change; -Hmi: RESET and START from the HMI.
function Test-EmergencyStop([string]$Text, [scriptblock]$Held = { $true }, [scriptblock]$Steady = { 0 }, [switch]$Hmi) {
    $light = @($P.Outputs | Where-Object { $_.Name -eq 'ResetLight' })[0].Number
    $scene.Estop = $true
    Start-Sleep -Milliseconds 300
    $value = & $Steady
    Hold "E-STOP: $Text" 0.5 { -not (Get Running) -and (Get EstopAlarm) -and (& $Held) -and (& $Steady) -eq $value }
    Press Reset
    Check 'RESET has no effect while the button is pressed' { Get EstopAlarm }
    $scene.Estop = $false
    Press Start
    Hold 'E-STOP released: START is refused before RESET' 0.5 { -not (Get Running) }
    Wait 'the Reset light is on' 2 { $scene.O[$light] }
    Wait 'the Reset light flashes' 2 { -not $scene.O[$light] }
    if ($Hmi) { Tap HmiReset } else { Press Reset }
    Check 'RESET clears the alarm and starts nothing' { -not (Get Fault) -and -not (Get Running) }
    if ($Hmi) { Tap HmiStart } else { Press Start }
    Check 'START continues the operation' { Get Running }
}

try {
    . (Join-Path $PSScriptRoot 'FactoryIoProject.ps1')
    . (Join-Path $Directory 'project.ps1')
    Add-Type -Path (Join-Path $PSScriptRoot 'SceneModel.cs'), (Join-Path $Directory 'model.cs')
    $arguments = "--Modbus:Port=$Port --Pcom:Port=$($Port + 1) --Simulation:ProjectPath=`"$(Join-Path $Directory $P.File)`" --Simulation:RunOnStart=true --Simulation:RetainMemory=false"
    $process = Start-Process -FilePath $Virtualplc -ArgumentList $arguments -PassThru -WindowStyle Minimized
    while ($null -eq $plc) {
        if ($process.HasExited) { throw "virtualplc ended with code $($process.ExitCode)" }
        if ($clock.Elapsed.TotalSeconds -gt 60) { throw 'no PCOM answer' }
        try { $plc = New-Object PcomClient ($Port + 1) } catch { Start-Sleep -Milliseconds 300 }
    }
    while (-not (Get 'Ready')) { if ($clock.Elapsed.TotalSeconds -gt 75) { throw 'the project did not start' }; Start-Sleep -Milliseconds 100 }
    Start-Sleep -Milliseconds 300
    $scene = New-Object Scene
    . (Join-Path $Directory 'test.ps1')
}
catch { $errors++; Write-Log "FAILED exception: $($_.Exception.Message) $($_.ScriptStackTrace -replace '\s+', ' ')" }
finally {
    if ($scene) {
        Write-Check 'no physical violation in the scene' ($scene.Violations.Count -eq 0) ($scene.Violations -join ' | ')
        Write-Log "events: $(@($scene.Events | Select-Object -First 40) -join '; ')"
        Write-Log "exchange: longest gap $($scene.LongestGap) ms, $($scene.SlowExchanges) of $($scene.Cycles) over 100 ms (many of them = the computer is overloaded, run fewer tests at a time)"
        $scene.Disconnect()
    }
    if ($plc) { $plc.Dispose() }
    if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Confirm:$false }
}
Write-Log "$(Split-Path $Directory -Leaf): $(if ($errors) { 'FAILED' } else { 'PASSED' })"
exit [int]($errors -gt 0)
