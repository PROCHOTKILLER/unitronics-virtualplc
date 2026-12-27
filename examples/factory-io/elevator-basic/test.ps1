$scene.TimeScale = 2
$scene.Connect($Port)
Press Start
Wait 'the left lift moves with a pallet' 60 { $scene.LeftMoves -and (Get Left) -eq 4 }
Press Stop
Hold 'STOP: both lifts stand' 0.5 { -not ($scene.LeftMoves -or $scene.RightMoves -or $scene.O[2] -or $scene.O[5]) }
Press Start
Wait 'the first pallet is at the exit' 60 { $scene.Count -ge 1 }
Wait 'a lift moves' 30 { $scene.LeftMoves }
$scene.Estop = $true
Start-Sleep -Milliseconds 300
$height = $scene.Left
Hold 'E-STOP: the lift stands' 0.5 { $scene.Left -eq $height -and -not (Get Running) }
$scene.Estop = $false
Press Start
Wait 'four pallets are out' 90 { $scene.Count -ge 4 }
Check 'all three floors were used' { @($scene.Delivered | Select-Object -First 4 -Unique).Count -eq 3 }
Check 'the counter agrees' { [Math]::Abs((Get Pallets) - $scene.Count) -le 1 }
Tap HmiUse1
Wait 'floor 1 is out of use' 2 { $scene.O[22] -and -not (Get Use1) }
Wait 'floor 1 becomes empty' 60 { -not (Get Floor1) -and (Get LeftFloor) -ne 1 }
$before = $scene.Count
Wait 'four more pallets are out' 90 { $scene.Count -ge $before + 4 }
Check 'none of the last two came from floor 1' { @($scene.Delivered | Select-Object -Last 2) -notcontains 1 }
Tap HmiUse1
# Other polarity of the platform sensors: the program learns it after a new start of the scene.
$scene.Running = $false
Start-Sleep -Milliseconds 700
$scene.Restart($true)
$scene.Running = $true
Wait 'sequence reset' 2 { (Get Left) -eq 0 -and (Get Right) -eq 0 -and -not (Get Running) }
$before = $scene.Count
Press Start
Wait 'two pallets with inverted platform sensors' 90 { $scene.Count -ge $before + 2 }
Check 'no alarm' { -not (Get Fault) }
Wait 'the left lift goes down empty' 60 { (Get Left) -eq 6 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Put HmiLeftUp 1
Put HmiLeftDown 1
Wait 'the left lift goes up by hand; down is locked' 2 { $scene.O[7] -and -not $scene.O[9] }
Start-Sleep -Milliseconds 1000
Put HmiLeftUp 0
Put HmiLeftDown 0
Wait 'and stands again' 2 { -not ($scene.O[7] -or $scene.O[9]) }
$before = $scene.Count
$scene.Auto = $true
Wait 'automatic mode' 2 { -not (Get Manual) }
Press Start
Wait 'both lifts continue: two more pallets are out' 90 { $scene.Count -ge $before + 2 }
Check 'no alarm after manual mode' { -not (Get Fault) }
