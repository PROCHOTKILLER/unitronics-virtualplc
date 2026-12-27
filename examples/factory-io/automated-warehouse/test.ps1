$scene.TimeScale = 4
$scene.Connect($Port)
Put StockLimit 3
Press Start
Wait 'the first pallet is stored in cell 1' 25 { $scene.Cells[1] }
Wait 'the map shows it' 5 { (Get Cell1) -and (Get Occupied) -eq 1 }

Wait 'the crane carries the next pallet to the rack' 20 { $scene.Carry -and $scene.X -gt 0.5 }
Press Stop
Start-Sleep -Milliseconds 300
$x = $scene.X
Hold 'STOP: the crane stands and keeps the pallet' 0.7 { $scene.Carry -and $scene.X -eq $x }
$scene.Estop = $true
Press Start
Hold 'E-STOP: START has no effect' 0.5 { -not (Get Running) }
$scene.Estop = $false
Press Start
Wait 'three pallets are stored' 40 { $scene.Stored -ge 3 }
Check 'they are in the cells 1 to 3' { $scene.Cells[2] -and $scene.Cells[3] }

Wait 'at the stock limit the oldest pallet is retrieved' 30 { $scene.Picked -ge 1 }
Check 'it was in cell 1' { $scene.LastPicked -eq 1 }
Put StockLimit 54
Wait 'it leaves over the exit' 20 { $scene.Delivered -eq 1 }
Wait 'the counter agrees' 5 { (Get Delivered) -eq 1 -and -not (Get Exiting) }

Put OrderCell 54
Tap Retrieve
Wait 'order: the empty cell is refused' 2 { (Get OrderEmpty) -and -not (Get Ordered) }
Put OrderCell 3
Tap Retrieve
Wait 'order: the pallet of cell 3 is taken' 30 { $scene.LastPicked -eq 3 }
Wait 'order: the pallet leaves' 30 { $scene.Delivered -eq 2 }

Wait 'the crane carries a pallet again' 30 { $scene.Carry -and $scene.X -gt 0.5 }
$stored = $scene.Stored; $step = Get Crane; $occupied = Get Occupied
$scene.Disconnect()
Wait 'connection lost: the operation stops' 3 { -not (Get Running) }
Check 'the step and the map are kept' { (Get Crane) -eq $step -and (Get Occupied) -eq $occupied -and (Get Cell2) }
$scene.Connect($Port)
Wait 'connected again' 3 { Get Scene }
Start-Sleep -Milliseconds 300
Press Start
Wait 'the pallet on the crane is stored' 20 { $scene.Stored -eq $stored + 1 }

Put StepLimit 15
Wait 'the forks are empty and in the middle' 20 { -not $scene.Carry -and $scene.Fork -eq 0 -and (Get Crane) -in 0, 10 }
$scene.ForkJam = $true
Wait 'jam of the forks: step time alarm' 40 { Get CraneLate }
Check 'the operation has stopped' { -not (Get Running) }
Tap Abort
Wait 'ABORT CYCLE: the crane is at step 0' 2 { (Get Crane) -eq 0 }
$scene.ForkJam = $false
Press Reset
Wait 'RESET acknowledges the alarm' 2 { -not (Get Fault) }

$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Put HmiForksRight 1
Wait 'manual: forks to the right' 5 { $scene.Fork -gt 1.19 }
Put ManCell 40
Tap GoTo
Hold 'manual: the crane does not start with the forks out' 0.5 { $scene.X -eq 0 -and $scene.FromController[0] -eq 0 }
Put HmiForksRight 0
Wait 'manual: forks in' 5 { $scene.Fork -eq 0 }
Tap GoTo
Wait 'manual: the crane is at cell 40' 10 { $scene.CurrentCell -eq 40 }
Tap HmiLift
Wait 'manual: lift up' 2 { $scene.O[4] }
Tap HmiLift
Wait 'manual: lift down' 2 { -not $scene.O[4] }
$scene.Auto = $true
Wait 'automatic mode' 2 { -not (Get Manual) }
$stored = $scene.Stored
Press Start
Wait 'the operation goes on after manual mode' 30 { $scene.Stored -gt $stored }
Wait 'the crane is empty' 10 { (Get Crane) -in 0, 10 -and -not $scene.Carry }
Press Stop

Press Reset 3600
Check 'RESET held for 3 s: the map is empty' { (Get Occupied) -eq 0 -and -not (Get Cell2) -and (Get StoreCell) -eq 1 }

# The full rack is prepared directly in the memory and in the model, as filling it would take several minutes.
foreach ($n in 1..54) { $scene.Cells[$n] = $n -ne 54 }
foreach ($n in 1..53) { Put "Cell$n" 1 }
Put Occupied 53
Tap HmiOutgoing
Wait 'OUTPUT is off' 2 { -not (Get Outgoing) }
Press Start
Wait 'the last free cell is found and filled' 30 { $scene.Cells[54] }
Wait 'the map is full' 5 { (Get Occupied) -eq 54 -and (Get Cell54) }
Hold 'full rack: the next pallet is not taken' 4 { -not $scene.Carry -and (Get Crane) -eq 0 }
$delivered = $scene.Delivered
$scene.ExitJam = $true
Tap HmiOutgoing
Wait 'OUTPUT on: the oldest pallet is retrieved' 20 { $scene.LastPicked -eq 1 -and $scene.Carry }
Wait 'jam of the exit: alarm' 60 { Get ExitLate }
$scene.ExitJam = $false
Press Reset
Press Start
Wait 'the pallet leaves after the jam' 20 { $scene.Delivered -gt $delivered }
