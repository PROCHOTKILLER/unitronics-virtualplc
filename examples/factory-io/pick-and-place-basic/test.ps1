# Real time: an accelerated item would run past the gripper while the stop signal travels to the scene.
$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not $scene.O[0] }
Press Start
Wait 'the arm carries the first item' 15 { $scene.Carrying -and (Get Arm) -eq 5 }
Press Stop
Hold 'STOP: the conveyors stand, the item is held' 0.7 { -not ($scene.O[0] -or $scene.O[1]) -and $scene.O[4] }
Press Start
Wait 'two items are out' 40 { $scene.Finished -eq 2 }
Wait 'the arm carries an item' 15 { (Get Arm) -eq 3 }
$scene.Estop = $true
Hold 'E-STOP: paused, the item is held' 0.5 { -not (Get Running) -and $scene.O[4] }
$scene.Estop = $false
Hold 'no restart without START' 0.5 { -not (Get Running) }
Press Start
Wait 'four items are out' 40 { $scene.Finished -eq 4 }
Check 'the panel shows the counter' { (Get Moved) -ge 4 -and $scene.FromController[0] -eq (Get Moved) }
Wait 'the arm is empty' 15 { (Get Arm) -eq 9 }
Press Stop
Press Reset 3300
Check 'RESET held: the arm is back at the start' { (Get Arm) -eq 0 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Tap HmiMoveX
Wait 'the arm moves by hand' 3 { $scene.X -gt 1.1 }
Tap HmiMoveX
Wait 'and back' 3 { $scene.X -lt 0.01 }
