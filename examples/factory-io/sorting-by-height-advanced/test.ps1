$scene.TimeScale = 2
$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not ($scene.O[0] -or $scene.O[5]) }
Press Start
Wait 'the table turns with the first pallet' 25 { $scene.Angle -gt 0.2 }
Press Stop
Hold 'STOP: the conveyors stand' 0.7 { -not ($scene.O[0] -or $scene.O[1] -or $scene.O[5]) }
Press Start
Wait 'three boxes are out' 60 { $scene.Total -ge 3 }
$scene.Estop = $true
Hold 'E-STOP: paused' 0.5 { -not (Get Running) -and -not $scene.O[5] }
$scene.Estop = $false
Hold 'no restart without START' 0.5 { -not (Get Running) }
Press Start
Wait 'eight boxes are out' 90 { $scene.Total -ge 8 }
Check 'low boxes left, high boxes right' { $scene.Out[0][1] -ge 3 -and $scene.Out[1][2] -ge 3 -and $scene.Out[0][2] -eq 0 -and $scene.Out[1][1] -eq 0 }
Check 'several boxes were in the queue' { $scene.MostWaiting -ge 2 }
Check 'the panel shows the counter' { (Get Total) -ge 8 -and $scene.FromController[0] -eq (Get Total) }
Wait 'the table waits' 20 { (Get Table) -eq 1 }
$scene.LoadSide = 1
Wait 'alarm: the pallet goes to the wrong side' 20 { (Get WrongSide) -and -not (Get Running) }
Tap HmiSwapSides
Press Reset
Press Start
$before = $scene.Total
Wait 'after the correction two more boxes are out' 40 { $scene.Total -ge $before + 2 }
Check 'every box is still at its own exit' { $scene.Out[0][2] -eq 0 -and $scene.Out[1][1] -eq 0 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Put HmiLeftConveyor 1
Wait 'the left conveyor runs by hand' 1 { $scene.O[5] }
Put HmiLeftConveyor 0
Wait 'and stops' 1 { -not $scene.O[5] }
