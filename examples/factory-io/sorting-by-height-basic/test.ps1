$scene.TimeScale = 2
$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not ($scene.O[0] -or $scene.O[5]) }
Press Start
Wait 'the first box goes sideways' 20 { (Get Sort) -in 2, 4 }
Press Stop
Hold 'STOP: transfer and conveyors stand' 0.7 { -not ($scene.O[3] -or $scene.O[4] -or $scene.O[5]) }
Press Start
Wait 'three boxes are out' 40 { $scene.Total -ge 3 }
$scene.Estop = $true
Hold 'E-STOP: paused' 0.5 { -not (Get Running) -and -not $scene.O[5] }
$scene.Estop = $false
Hold 'no restart without START' 0.5 { -not (Get Running) }
Press Start
Wait 'six boxes are out' 60 { $scene.Total -ge 6 }
Check 'low boxes left, high boxes right' { $scene.Out[0][1] -ge 3 -and $scene.Out[1][2] -ge 3 -and $scene.Out[0][2] -eq 0 -and $scene.Out[1][1] -eq 0 }
Check 'the panel shows the counter' { (Get Total) -ge 6 -and $scene.FromController[0] -eq (Get Total) }
Tap HmiHighLeft
Wait 'high boxes left' 30 { $scene.Out[0][2] -ge 1 }
Wait 'low boxes right' 30 { $scene.Out[1][1] -ge 1 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Put HmiLeftConveyor 1
Wait 'the left conveyor runs by hand' 1 { $scene.O[5] }
Put HmiLeftConveyor 0
Wait 'and stops' 1 { -not $scene.O[5] }
