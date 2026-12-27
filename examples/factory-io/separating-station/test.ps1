$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not ($scene.O[0] -or $scene.O[2]) }
Press Start
Wait 'a pusher is out' 30 { $scene.Pusher[0] -gt 0.3 -or $scene.Pusher[1] -gt 0.3 }
Press Stop
Hold 'STOP: the conveyors stand' 0.7 { -not ($scene.O[0] -or $scene.O[2] -or $scene.O[3] -or $scene.O[5]) }
Press Start
Wait 'six parts are sorted' 60 { $scene.Blue + $scene.Green -ge 6 }
Test-EmergencyStop 'conveyor 1 stands' { -not $scene.O[2] } -Hmi
Wait 'twelve parts are sorted, both colours' 60 { $scene.Blue + $scene.Green -ge 12 -and $scene.Blue -ge 4 -and $scene.Green -ge 4 }
Check 'the panel shows the counters' { $scene.FromController[0] -eq (Get Blue) -and $scene.FromController[1] -eq (Get Green) }
$scene.NextKind = 8
Wait 'alarm: unknown part' 40 { (Get Unknown1) -and -not (Get Running) }
$scene.TakeOff(8)
Wait 'the part is taken off' 2 { -not (Get Sensor1) }
Start-Sleep -Milliseconds 100
Press Reset
Wait 'the alarm is acknowledged' 1 { -not (Get Fault) }
$sorted = $scene.Blue + $scene.Green
Press Start
Wait 'the station goes on: four more parts' 40 { $scene.Blue + $scene.Green -ge $sorted + 4 }
Press Stop
Press Reset 3300
Check 'RESET held: the sequences are back at the start' { (Get LaneA) -eq 0 -and (Get LaneB) -eq 0 }
Wait 'manual mode while stopped' 2 { Get Manual }
Put HmiConveyor2 1
Wait 'conveyor 2 runs by hand' 1 { $scene.O[5] }
Put HmiConveyor2 0
Wait 'and stops' 1 { -not $scene.O[5] }
