$scene.TimeScale = 2
$scene.Connect($Port)
Wait 'starts by itself' 5 { Get Running }
Wait 'the first box moves onto the buffer' 8 { (Get Queue) -eq 2 }
Press Stop
Hold 'STOP: both conveyors stand' 0.7 { -not ($scene.O[0] -or $scene.O[1]) }
Press Start
Wait 'one box in the queue' 4 { (Get InQueue) -eq 1 }
Wait 'three boxes in the queue' 15 { (Get InQueue) -eq 3 }
Check 'nothing unloaded before the queue is full' { $scene.Delivered -eq 0 }
Wait 'the queue is unloaded' 15 { (Get Queues) -eq 1 }
Check 'three boxes unloaded' { $scene.Delivered -eq 3 -and (Get Boxes) -eq 3 }
Wait 'the second queue is unloaded' 40 { (Get Queues) -eq 2 }
Check 'six boxes unloaded' { $scene.Delivered -eq 6 -and (Get Boxes) -eq 6 }
