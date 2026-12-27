$scene.Connect($Port)
Hold 'no movement before START' 0.5 { -not (Get Running) -and -not ($scene.O[0] -or $scene.O[3]) }
Press Start
Wait 'the first box is weighed' 15 { (Get Sort) -eq 2 }
Press Stop
Hold 'STOP: the conveyors stand' 0.7 { -not ($scene.O[0] -or $scene.O[1] -or $scene.O[3]) }
Press Start
Wait 'the first box: 8 kg' 5 { [Math]::Abs((Get Measured) - 80) -le 1 }
Wait 'the panel shows 8 kg' 1 { $scene.FromController[3] -eq 8 }
Wait 'six boxes are out' 80 { $scene.Total -ge 6 }
Check 'light left, medium in front, heavy right' {
    $scene.Out[0][8] -ge 2 -and $scene.Out[1][10] -ge 2 -and $scene.Out[2][15] -ge 2 -and
    ($scene.Out[0] | Measure-Object -Sum).Sum -eq $scene.Out[0][8] -and ($scene.Out[1] | Measure-Object -Sum).Sum -eq $scene.Out[1][10] -and ($scene.Out[2] | Measure-Object -Sum).Sum -eq $scene.Out[2][15]
}
Check 'the panel shows the counters' { $scene.FromController[0] -eq (Get Light) -and $scene.FromController[1] -eq (Get Medium) -and $scene.FromController[2] -eq (Get Heavy) }
Put LightMax 110
Wait 'limit changed: 10 kg boxes go to the left' 60 { $scene.Out[0][10] -ge 1 }
$scene.Auto = $false
Wait 'manual mode' 2 { Get Manual }
Put HmiFrontConveyor 1
Wait 'the front conveyor runs by hand' 1 { $scene.O[7] }
Put HmiFrontConveyor 0
Wait 'and stops' 1 { -not $scene.O[7] }
