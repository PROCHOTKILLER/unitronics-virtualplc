$scene.TimeScale = 3
$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not ($scene.O[0] -or $scene.O[5]) }
Press Start
Wait 'an item goes sideways' 25 { (Get Merge) -eq 6 -and $scene.Shift -gt 0.2 }
Press Stop
Hold 'STOP: the chains stand' 0.7 { -not ($scene.O[4] -or $scene.O[9] -or $scene.O[1]) }
Press Start
Wait 'two items from each path are out' 60 { $scene.From1 -ge 2 -and $scene.From2 -ge 2 }
Check 'the paths take turns' { [Math]::Abs($scene.From1 - $scene.From2) -le 1 }
$scene.Estop = $true
Hold 'E-STOP: paused' 0.5 { -not (Get Running) -and -not $scene.O[10] }
$scene.Estop = $false
Hold 'no restart without START' 0.5 { -not (Get Running) }
Press Start
Tap HmiAlternate
Wait 'ALTERNATE is off' 1 { -not (Get Alternate) }
$scene.FeedSecond = $true
$before = $scene.From2
Wait 'path 1 delivers' 40 { $scene.From1 -ge 5 }
Check 'the counters and the display agree' { (Get Total) -eq (Get Path1) + (Get Path2) -and $scene.FromController[0] -eq (Get Total) }
$scene.FeedFirst = $false
Wait 'path 2 delivers when path 1 is empty' 60 { $scene.From2 -ge $before + 2 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Put HmiConveyor1 1
Wait 'conveyor 1 runs by hand' 1 { $scene.O[0] }
Put HmiConveyor1 0
Wait 'and stops' 1 { -not $scene.O[0] }
