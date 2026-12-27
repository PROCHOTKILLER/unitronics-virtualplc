$scene.TimeScale = 2
$scene.Connect($Port)
Put PerBox 3
Press Start
Wait 'the lift goes up with a box' 60 { $scene.LiftMoves -and (Get Lift) -eq 5 }
Press Stop
Hold 'STOP: the lift and the conveyors stand' 0.5 { -not ($scene.LiftMoves -or $scene.O[0] -or $scene.O[1] -or $scene.O[4]) }
Press Start
Wait 'the first box is out' 120 { $scene.Count -ge 1 }
Check 'it has three items' { $scene.Delivered[0] -eq 3 }
Check 'the items came from all three floors' { $scene.Taken[1] -eq 1 -and $scene.Taken[2] -eq 1 -and $scene.Taken[3] -eq 1 }
Check 'the counters agree' { (Get Items) -ge 3 -and (Get Boxes) -eq 1 }
Wait 'the lift goes up with the second box' 30 { $scene.LiftMoves -and (Get Lift) -eq 5 }
$scene.Estop = $true
Start-Sleep -Milliseconds 300
$height = $scene.Lift
Hold 'E-STOP: the lift stands' 0.5 { $scene.Lift -eq $height -and -not (Get Running) }
$scene.Estop = $false
Press Start
Wait 'one item is in the second box' 30 { (Get InBox) -eq 1 }
Check 'the panel shows it' { $scene.FromController[0] -eq (Get InBox) }
Tap SendBox
Wait 'SEND BOX: the second box leaves' 60 { $scene.Count -ge 2 }
Check 'it is not full' { $scene.Delivered[1] -ge 1 -and $scene.Delivered[1] -lt 3 }
Wait 'the lift is on its way again' 60 { $scene.LiftMoves -and (Get Lift) -eq 5 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Put HmiLiftDown 1
Put HmiLiftUp 1
Wait 'the lift goes up by hand; down is locked' 2 { $scene.O[7] -and -not $scene.O[8] }
Start-Sleep -Milliseconds 700
Put HmiLiftDown 0
Put HmiLiftUp 0
Wait 'and stands again' 2 { -not ($scene.O[7] -or $scene.O[8]) }
$scene.Auto = $true
Wait 'automatic mode' 2 { -not (Get Manual) }
Press Start
Wait 'the third box is out' 120 { $scene.Count -ge 3 }
Check 'it has three items again' { $scene.Delivered[2] -eq 3 }
# Other polarity of the platform sensors: the program learns it after a new start of the scene.
$scene.Running = $false
Start-Sleep -Milliseconds 700
$scene.Restart($true)
$scene.Running = $true
Wait 'sequence reset' 2 { (Get Lift) -eq 0 -and -not (Get Running) }
Press Start
Wait 'a box with inverted platform sensors' 150 { $scene.Count -ge 4 }
Check 'it has three items, too' { $scene.Delivered[3] -eq 3 }
Check 'no alarm' { -not (Get Fault) }
