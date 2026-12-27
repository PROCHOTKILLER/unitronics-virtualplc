$scene.CenterSpeed = 3
$scene.Connect($Port)
Put Order 4
Wait 'automatic start after the reset of the centers' 6 { Get Running }
Wait 'the lids center works' 15 { $scene.I[1] }
Press Stop
Hold 'STOP: the centers are stopped, the conveyors stand' 0.7 { $scene.O[4] -and $scene.O[11] -and -not ($scene.O[2] -or $scene.O[5] -or $scene.O[14]) }
Press Start
Wait 'two lids and two bases' 40 { $scene.Made[0] -ge 2 -and $scene.Made[1] -ge 2 }
Wait 'the order is finished' 60 { Get OrderDone }
Hold 'no more parts are made' 6 { $scene.Made[0] -eq 4 -and $scene.Made[1] -eq 4 }
Check 'the lines were never more than one part apart' { $scene.MostApart -le 1 }
Check 'the displays show the counters' { $scene.FromController[0] -eq 4 -and $scene.FromController[1] -eq 4 }
Put Order 20
$scene.WrongNext = $true
Wait 'alarm: wrong item in the bases center' 60 { (Get BasesFault) -and -not (Get Running) }
Press Reset
Wait 'RESET clears the error of the center' 1 { -not $scene.I[6] -and -not (Get Fault) }
$made = $scene.Made[1]
Press Start
Wait 'both lines work again' 40 { $scene.Made[1] -ge $made + 2 }
Press Stop
Wait 'manual mode while stopped' 2 { Get Manual }
Put HmiExitConveyor 1
Wait 'the exit conveyor runs by hand' 1 { $scene.O[14] }
Put HmiExitConveyor 0
Wait 'and stops' 1 { -not $scene.O[14] }
