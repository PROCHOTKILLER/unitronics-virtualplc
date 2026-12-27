$scene.TimeScale = 2
$scene.Connect($Port)
Wait 'starts by itself' 5 { Get Running }
Hold 'no box: the conveyor stands' 0.5 { -not $scene.O[0] }
[void]$scene.PutBox()
Wait 'a box at A starts the conveyor' 1 { $scene.O[0] }
Wait 'the box has left A' 3 { -not (Get BoxAtA) }
Hold 'the conveyor runs between the sensors' 0.5 { $scene.O[0] }
Press Stop
Hold 'STOP: the conveyor stands' 0.7 { -not $scene.O[0] }
Press Start
Wait 'START continues the transport to B' 8 { (Get BoxAtB) -and -not $scene.O[0] }
[void]$scene.PutBox()
Hold 'the next box waits at A' 1 { (Get BoxAtA) -and -not $scene.O[0] -and (Get Boxes) -eq 1 }
$scene.TakeBox()
Wait 'B is free: the next box arrives' 8 { (Get Boxes) -eq 2 }
Hold 'and stops' 0.5 { -not $scene.O[0] }
