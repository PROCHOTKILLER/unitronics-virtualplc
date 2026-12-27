$scene.TimeScale = 2
$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not $scene.O[0] }
Press Start
Wait 'the arm carries the first lid' 15 { (Get Arm) -eq 5 }
Press Stop
Hold 'STOP: the conveyors stand, the lid is held' 0.7 { -not ($scene.O[0] -or $scene.O[3]) -and $scene.O[6] }
Press Start
Wait 'the first part is finished' 25 { $scene.Finished -eq 1 }
Check 'counter on the panel' { (Get Parts) -eq 1 -and $scene.FromController[2] -eq 1 }
Wait 'the arm goes down with the second lid' 25 { (Get Arm) -eq 6 }
$scene.Estop = $true
Hold 'E-STOP: paused, the lid is held' 0.7 { -not (Get Running) -and $scene.O[6] }
$scene.Estop = $false
Hold 'no restart without START' 0.5 { -not (Get Running) }
Press Start
Wait 'three parts are finished' 40 { $scene.Finished -eq 3 }
Wait 'the arm is empty' 30 { (Get Arm) -eq 8 }
Press Stop
Press Reset 3300
Check 'RESET held: the sequences are back at the start' { (Get Arm) -eq 0 -and (Get Base) -eq 0 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Tap HmiArmAtBases
Wait 'the arm moves by hand to the taught position' 3 { [Math]::Abs($scene.X - 0.875) -lt 0.005 }
Tap HmiArmAtBases
Wait 'and back' 3 { $scene.X -lt 0.01 }
