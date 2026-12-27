$scene.TimeScale = 2
$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not $scene.O[3] }
Press Start
Wait 'the first lid is on its way' 5 { $scene.O[3] }
Test-EmergencyStop 'the conveyors stand' { -not ($scene.O[3] -or $scene.O[6]) }
Wait 'the arm carries the first lid' 15 { (Get Arm) -eq 6 -or (Get Arm) -eq 5 }
Press Stop
Hold 'STOP: the conveyors stand, the lid is held' 0.7 { -not ($scene.O[3] -or $scene.O[6]) -and $scene.O[2] }
Press Start
Wait 'the first part is finished' 25 { $scene.Finished -eq 1 }
Check 'counter on the panel' { (Get Parts) -eq 1 -and $scene.FromController[0] -eq 1 }
Wait 'the arm goes down with the second lid' 25 { (Get Arm) -eq 7 }
Test-EmergencyStop 'the lid is held' { $scene.O[2] } -Hmi
Wait 'the next lid is clamped while the arm is away' 25 { (Get Lid) -eq 2 -and (Get Arm) -ge 6 }
$scene.TakeLid = $true
Wait 'a missing lid gives an alarm' 25 { Get NoLid }
Hold 'the arm goes up and nothing starts by itself' 0.5 { -not (Get Running) -and -not $scene.O[1] -and -not $scene.O[3] }
Tap HmiReset
Tap HmiStart
$count = $scene.Finished
Wait 'two more parts are finished after the alarm' 60 { $scene.Finished -eq $count + 2 }
Check 'all parts are counted' { (Get Parts) -eq $scene.Finished }
Wait 'the arm is empty' 30 { (Get Arm) -eq 9 }
Press Stop
Press Reset 3300
Check 'RESET held: the sequences are back at the start' { (Get Arm) -eq 0 -and (Get Lid) -eq 0 -and (Get Base) -eq 0 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Tap HmiMoveX
Wait 'the arm moves by hand' 3 { $scene.X -gt 1.1 }
Tap HmiMoveX
Wait 'and back' 3 { $scene.X -lt 0.01 }
