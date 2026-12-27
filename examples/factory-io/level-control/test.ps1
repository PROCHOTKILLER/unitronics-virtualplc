# The tank runs 4 times faster, so the integral time is 4 times shorter: 5 s here stands for the default 20 s.
$scene.TimeScale = 4
$scene.Connect($Port)
Put LevelTime 5
Hold 'valves closed before START' 0.5 { -not (Get Running) -and $scene.FromController[0] -eq 0 -and $scene.FromController[1] -eq 0 }
Press Start
Wait 'the level reaches 50 %' 30 { [Math]::Abs($scene.Percent10 - 500) -lt 10 }
Hold 'the level stays within 2 %' 4 { [Math]::Abs($scene.Percent10 - 500) -lt 20 }
Check 'the overshoot is below 5 %' { $scene.HighestLevel -lt 550 }
Check 'the panel shows SP and PV in percent' { $scene.FromController[2] -eq 50 -and [Math]::Abs($scene.FromController[3] - 50) -le 2 }
Put DischargeSet 600
Hold 'more discharge moves the level by less than 5 %' 6 { [Math]::Abs($scene.Percent10 - 500) -lt 50 }
Wait 'and the controller brings it back' 30 { [Math]::Abs($scene.Percent10 - 500) -lt 5 -and [Math]::Abs((Get Deviation)) -le 5 }
Press Stop
Hold 'STOP: both valves are closed' 0.7 { $scene.FromController[0] -eq 0 -and $scene.FromController[1] -eq 0 }
Press Start
$scene.Knob = 3
Tap HmiFlowMode
Wait 'FLOW mode: the flow reaches 30 %' 30 { [Math]::Abs($scene.Flow10 - 300) -lt 10 }
Hold 'the flow stays within 2 %' 4 { [Math]::Abs($scene.Flow10 - 300) -lt 20 }
$scene.Knob = 5
Wait 'the flow follows the knob to 50 %' 30 { [Math]::Abs($scene.Flow10 - 500) -lt 10 }
Tap HmiFlowMode
$scene.Knob = 10
Wait 'LEVEL mode again: the setpoint is limited to 90 %' 3 { (Get LevelMode) -and (Get Target) -eq 900 }
Put HighLimit 700
Wait 'level alarm: running stops and the tank is drained' 60 { (Get HighLevel) -and -not (Get Running) -and $scene.FromController[0] -eq 0 -and $scene.FromController[1] -gt 990 }
Wait 'the level falls' 20 { $scene.Percent10 -lt 650 }
Press Reset
Wait 'the alarm is acknowledged, the valves are closed' 2 { -not (Get Fault) -and $scene.FromController[1] -eq 0 }
Tap HmiFillOpen
Wait 'the fill valve opens by hand' 1 { $scene.FromController[0] -gt 990 }
Tap HmiFillOpen
Wait 'and closes' 1 { $scene.FromController[0] -eq 0 }
