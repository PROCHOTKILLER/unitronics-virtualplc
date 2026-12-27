$scene.TimeScale = 2
$scene.Connect($Port)
Put Layers 2
Press Start
Wait 'the pusher moves' 30 { $scene.Pusher -gt 0.1 }
Press Stop
Hold 'STOP: the belts stand' 0.5 { -not ($scene.O[6] -or $scene.O[9] -or $scene.O[1]) }
Press Start
Wait 'the elevator goes up with the pallet' 30 { $scene.Elevator -lt 6 }
$scene.Estop = $true
Start-Sleep -Milliseconds 300
$height = $scene.Elevator
Hold 'E-STOP: the elevator stands' 0.5 { $scene.Elevator -eq $height }
$scene.Estop = $false
Press Start
Wait 'the first pallet is finished' 60 { $scene.Finished.Count -ge 1 }
Check 'two layers of six boxes' { $scene.Finished[0] -eq '6+6' }
Wait 'the second pallet is finished' 60 { $scene.Finished.Count -ge 2 }
Check 'two layers of six boxes again, the counters agree' { $scene.Finished[1] -eq '6+6' -and (Get Boxes) -ge 24 }
# Other polarity of the two sensors: the program learns it again after a new start of the scene.
$scene.Running = $false
Start-Sleep -Milliseconds 700
$scene.Restart($true)
$scene.Running = $true
Wait 'sequence reset' 2 { (Get Stack) -eq 0 -and -not (Get Running) }
Press Start
Wait 'a pallet with inverted sensors' 90 { $scene.Finished.Count -ge 3 }
Check 'the pallet has two layers of six boxes' { $scene.Finished[2] -eq '6+6' }
Check 'no alarm' { -not (Get Fault) }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Tap HmiClamp
Wait 'the clamp closes by hand' 1 { $scene.O[10] }
Tap HmiClamp
Wait 'and opens' 1 { -not $scene.O[10] }
