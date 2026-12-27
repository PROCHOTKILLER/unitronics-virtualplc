$scene.TimeScale = 2
$scene.Connect($Port)
Press Start
Wait 'the arm carries a box over' 30 { $scene.Carrying -and $scene.Axis[0] -lt 7 }
Press Stop
Start-Sleep -Milliseconds 300
$x = $scene.Axis[0]
Hold 'STOP: the arm stands and keeps the box' 0.7 { $scene.Carrying -and [Math]::Abs($scene.Axis[0] - $x) -lt 0.3 }
Test-EmergencyStop 'the arm stands and keeps the box' { $scene.Carrying } { $scene.Axis[0] }
Wait 'the first pallet is full at the default positions' 60 { $scene.Finished.Count -ge 1 }
Check 'it carries two boxes' { $scene.Finished[0] -eq 2 }

# The second pallet has two boxes at most by now; the boxes and the places move away from the stored positions.
Wait 'the arm is above the pick position, no box on the pallet' 10 { (Get Arm) -eq 0 -or (Get Arm) -eq 1 }
$scene.Pick = [double[]](8, 5, 5)
Wait 'alarm: no box at the stored pick position' 25 { Get NoBox }
Check 'the arm did not close the gripper' { -not $scene.O[4] }
$boxes = $scene.OnPallet
$scene.Place = [double[]](3, 3.6, 9.8)
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Press Reset
Put SpZ 0
Wait 'the gripper is up' 3 { $scene.Axis[2] -eq 0 }
$x = $scene.Axis[0]
Put JogXMinus 1
Wait 'jog: X moves' 3 { $scene.Axis[0] -lt $x - 0.1 }
Put JogXMinus 0
# The rest of the way is set directly in the setpoint words, as holding the buttons would only take longer.
Put SpX 800; Put SpY 500
Wait 'the arm is above the box' 3 { $scene.Axis[0] -eq 8 -and $scene.Axis[1] -eq 5 }
Put SpZ 500
Wait 'the gripper is on the box' 3 { $scene.Axis[2] -eq 5 }
Start-Sleep -Milliseconds 300
Tap TeachPick
Check 'pick position stored' { [Math]::Abs((Get PickX) - 800) -le 2 -and [Math]::Abs((Get PickY) - 500) -le 2 -and [Math]::Abs((Get PickZ) - 500) -le 2 }
Put SpZ 0
Wait 'the gripper is up' 3 { $scene.Axis[2] -eq 0 }
Put SpX 300; Put SpY 360
Wait 'the arm is above the pallet' 3 { $scene.Axis[0] -eq 3 -and $scene.Axis[1] -eq 3.6 }
Put SpZ 980
Wait 'the gripper is down' 3 { $scene.Axis[2] -eq 9.8 }
Start-Sleep -Milliseconds 300
Tap TeachPlace
Check 'first place stored' { [Math]::Abs((Get PlaceX) - 300) -le 2 -and [Math]::Abs((Get PlaceZ) - 980) -le 2 }
Put SpZ 0
Wait 'the gripper is up again' 3 { $scene.Axis[2] -eq 0 }
Put Layers 2
$scene.Auto = $true
Wait 'automatic mode' 2 { -not (Get Manual) }
Press Start
Wait 'the second pallet is full' 60 { $scene.Finished.Count -ge 2 }
Check 'it carries four boxes' { $scene.Finished[1] -eq 4 }
# The controller counts the pallet 0.5 s after it has left the sensor.
Wait 'the counters agree' 3 { (Get Pallets) -eq 2 -and $scene.FromController[3] -ge 6 }
