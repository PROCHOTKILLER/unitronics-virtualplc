# The controller times are real, so they are shortened and the physics runs 10 times faster.
$scene.TimeScale = 10
function Click([string]$Button) { $scene.$Button = $true; Start-Sleep -Milliseconds 150; $scene.$Button = $false; Start-Sleep -Milliseconds 100 }
Put FillTime 32
Put DrainTime 60
$scene.Connect($Port)
Wait 'starts by itself' 5 { Get Running }
Hold 'the valves stay closed without a request' 0.5 { -not ($scene.O[0] -or $scene.O[2]) }
Click Fill
Wait 'FILL opens the fill valve and the lamp' 1 { $scene.O[0] -and $scene.O[1] }
Start-Sleep -Milliseconds 1000
Press Stop
Check 'STOP closes the valve' { -not $scene.O[0] }
$level = $scene.Level
Press Start
Wait 'START continues' 1 { $scene.O[0] }
Wait 'the valve closes after the set time' 4 { -not $scene.O[0] }
Check 'the level is right' { $scene.Level -gt $level -and $scene.Level -gt 2.3 -and $scene.Level -lt 2.9 }
Click Fill
Hold 'a full tank is not filled again' 0.7 { -not $scene.O[0] }
Click Discharge
Wait 'DISCHARGE opens the discharge valve and the lamp' 1 { $scene.O[2] -and $scene.O[3] }
Wait 'the discharge ends' 8 { -not $scene.O[2] }
Check 'the tank is empty' { $scene.Level -lt 0.2 -and (Get Cycles) -eq 1 }
Click Fill
Start-Sleep -Milliseconds 700
Click Discharge
Check 'the direction changes at once' { $scene.O[2] -and -not $scene.O[0] }
Tap HmiAutoCycle
Wait 'automatic cycle: discharge ends' 8 { (Get Cycles) -eq 2 }
Wait 'automatic cycle: filling' 1 { $scene.O[0] }
Wait 'automatic cycle: discharging again' 6 { $scene.O[2] }
