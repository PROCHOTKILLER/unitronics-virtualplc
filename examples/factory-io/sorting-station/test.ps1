$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not ($scene.O[0] -or $scene.O[2]) }
Press Start
Wait 'the first item is on its way' 15 { (Get Sort) -eq 4 }
Press Stop
Hold 'STOP: the conveyors stand' 0.7 { -not ($scene.O[0] -or $scene.O[2]) }
Press Start
Wait 'the first item is sorted' 15 { $scene.Total -eq 1 }
Wait 'the next item is on its way' 15 { (Get Sort) -eq 4 -and $scene.Total -eq 1 }
$scene.Estop = $true
Hold 'E-STOP: paused' 0.5 { -not (Get Running) -and -not $scene.O[2] }
$scene.Estop = $false
Hold 'no restart without START' 0.5 { -not (Get Running) }
Press Start
Wait 'six items are sorted' 60 { $scene.Total -eq 6 }
Check 'by colour: blue to 1, green to 2' { ($scene.Taken[0][1..3] -join '') -eq '111' -and ($scene.Taken[1][4..6] -join '') -eq '111' }
Wait 'the counters agree' 5 { (Get Sorted1) -eq 3 -and (Get Sorted2) -eq 3 -and $scene.FromController[0] -eq 3 -and $scene.FromController[1] -eq 3 }
Tap ByType
Wait 'the table is set by type' 1 { (Get Way1) -eq 1 -and (Get Way2) -eq 2 -and (Get Way3) -eq 3 -and (Get Way4) -eq 1 }
Put Way4 0
$before = 0..3 | ForEach-Object { , @($scene.Taken[$_]) }
Wait 'six more items are sorted' 80 { $scene.Total -eq 12 }
Check 'raw to 1, lids to 2, bases to 3' {
    $before[0][1] + 1 -eq $scene.Taken[0][1] -and $before[1][2] + 1 -eq $scene.Taken[1][2] -and $before[2][3] + 1 -eq $scene.Taken[2][3] -and
    $before[1][5] + 1 -eq $scene.Taken[1][5] -and $before[2][6] + 1 -eq $scene.Taken[2][6]
}
Check 'green raw (sorter 0 in the table) went to the end' { $scene.Taken[3][4] -eq 1 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Tap HmiTurn2
Wait 'sorter 2 turns by hand' 1 { $scene.O[5] -and $scene.O[6] }
Tap HmiTurn2
Wait 'and back' 1 { -not $scene.O[5] }
