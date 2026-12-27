$scene.TimeScale = 2
Check 'nothing moves without the scene' { -not (Get Conveyor) }
$scene.Connect($Port)
Wait 'starts by itself' 5 { $scene.O[0] }
Start-Sleep -Milliseconds 1000
Press Stop
Hold 'STOP: the conveyor stands' 0.7 { -not $scene.O[0] }
Press Start
Wait 'the box arrives at B' 8 { (Get BoxAtB) -and -not $scene.O[0] }
Hold 'the box waits at B, counted once' 0.7 { (Get Boxes) -eq 1 -and -not $scene.O[0] }
$scene.TakeBox()
Wait 'the next box arrives' 10 { (Get Boxes) -eq 2 }
$scene.Running = $false; Start-Sleep -Milliseconds 300
Check 'scene not running: stopped' { -not (Get Running) }
Put AutoStart 0
$scene.Running = $true
$scene.TakeBox()
Hold 'automatic start switched off' 2.5 { -not $scene.O[0] }
