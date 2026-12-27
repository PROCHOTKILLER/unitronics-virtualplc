$scene.Knob = 0
$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and $scene.FromController[0] -eq 0 -and $scene.FromController[1] -eq 0 }
Press Start
Hold 'speed knob at zero: the buffer stands and the HMI shows it' 0.5 { (Get KnobZero) -and $scene.FromController[0] -eq 0 }
$scene.Knob = 5
Wait 'five boxes are in the buffer' 20 { (Get Stock) -ge 5 -and $scene.FromController[2] -ge 5 }
Check 'nothing has left before the batch was complete' { $scene.Finished -eq 0 }
Wait 'the first box is released' 10 { (Get Buffer) -eq 2 }
Press Stop
Hold 'STOP: the conveyors stand' 0.7 { $scene.FromController[0] -eq 0 -and $scene.FromController[1] -eq 0 }
Press Start
Wait 'two boxes are out' 20 { $scene.Finished -eq 2 }
$scene.Estop = $true
Hold 'E-STOP: paused' 0.5 { -not (Get Running) -and $scene.FromController[1] -eq 0 }
$scene.Estop = $false
Hold 'no restart without START' 0.5 { -not (Get Running) }
Press Start
Wait 'the first batch is out' 30 { $scene.Finished -eq 5 }
Wait 'the buffer fills again' 5 { (Get Buffer) -eq 0 }
Check 'five boxes counted' { (Get Released) -eq 5 }
Wait 'the second batch is out' 60 { $scene.Finished -eq 10 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Tap HmiBlade
Wait 'the blade goes up by hand' 1 { $scene.O[0] }
Tap HmiBlade
Put ManExit 1
Wait 'the exit conveyor runs by hand' 1 { $scene.FromController[1] -gt 990 }
Put ManExit 0
Wait 'and stops' 1 { $scene.FromController[1] -eq 0 }
