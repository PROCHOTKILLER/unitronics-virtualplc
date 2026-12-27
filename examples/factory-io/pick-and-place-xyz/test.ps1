$scene.TimeScale = 2
$scene.Pick = [double[]](2, 4, 7.5)
$scene.Place = [double[]](6, 5.5, 8.5)
$scene.Columns = 2
$scene.Connect($Port)
Press Start
Wait 'alarm: no box at the default pick position' 25 { Get NoBox }
Check 'the arm did not close the gripper' { -not $scene.O[4] }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Press Reset
Put JogXPlus 1
Wait 'jog: X moves' 3 { $scene.Axis[0] -gt 1.7 }
Put JogXPlus 0
# The rest of the way is set directly in the setpoint words, as holding the buttons would only take longer.
Put SpX 200; Put SpY 400; Put SpZ 750
Wait 'the arm is above the box' 3 { $scene.Axis[0] -eq 2 -and $scene.Axis[1] -eq 4 -and $scene.Axis[2] -eq 7.5 }
Start-Sleep -Milliseconds 300
Tap TeachPick
Check 'pick position stored' { [Math]::Abs((Get PickX) - 200) -le 2 -and [Math]::Abs((Get PickY) - 400) -le 2 -and [Math]::Abs((Get PickZ) - 750) -le 2 }
Put SpZ 0
Wait 'the gripper is up' 3 { $scene.Axis[2] -eq 0 }
Put SpX 600; Put SpY 550
Wait 'the arm is above the pallet' 3 { $scene.Axis[0] -eq 6 -and $scene.Axis[1] -eq 5.5 }
Put SpZ 850
Wait 'the gripper is down' 3 { $scene.Axis[2] -eq 8.5 }
Start-Sleep -Milliseconds 300
Tap TeachPlace
Check 'first place stored' { [Math]::Abs((Get PlaceX) - 600) -le 2 -and [Math]::Abs((Get PlaceZ) - 850) -le 2 }
Put SpZ 0
Wait 'the gripper is up again' 3 { $scene.Axis[2] -eq 0 }
Put Columns 2
Put Layers 2
$scene.Auto = $true
Wait 'automatic mode' 2 { -not (Get Manual) }
Press Start
Wait 'the arm carries a box over' 30 { $scene.Carrying -and $scene.Axis[0] -gt 3 }
Press Stop
Start-Sleep -Milliseconds 300
$x = $scene.Axis[0]
Hold 'STOP: the arm stands and keeps the box' 0.7 { $scene.Carrying -and [Math]::Abs($scene.Axis[0] - $x) -lt 0.3 }
$scene.Estop = $true
Hold 'E-STOP: START has no effect' 0.5 { -not (Get Running) }
$scene.Estop = $false
Press Start
Wait 'the first pallet is full' 60 { $scene.Finished.Count -ge 1 }
Check 'it carries four boxes' { $scene.Finished[0] -eq 4 }
Wait 'the second pallet is full' 60 { $scene.Finished.Count -ge 2 }
Check 'it carries four boxes too' { $scene.Finished[1] -eq 4 }
# The controller counts the pallet 0.5 s after it has left the sensor.
Wait 'the counters agree' 3 { (Get Pallets) -eq 2 -and $scene.FromController[3] -ge 8 }
