New-SceneProject -Scene 'From A to B (Set and Reset)' -File 'From A to B (Set and Reset).vlp' -NoPanel

Input 0 SensorA 'Sensor A' '0 = box in front of the sensor'
Input 1 SensorB 'Sensor B' '0 = box in front of the sensor'
Input 2 Scene 'FACTORY I/O (Running)'
Output 0 Conveyor 'Conveyor'

Bit BoxAtA 'Box at sensor A'
Bit BoxAtB 'Box at sensor B'
Latch Transport 'Transport from A to B requested'
Counter Boxes 'Boxes delivered to B'
Start-WithScene

Sig 'Box at A: the beam is interrupted' 'Scene & !SensorA' 'BoxAtA'
Sig 'Box at B: the beam is interrupted' 'Scene & !SensorB' 'BoxAtB'
Seq 'SET: a box waits at A and B is free' 'Running & BoxAtA & !BoxAtB' '+Transport'
Seq 'Count each box that arrives at B' '^BoxAtB & Running' 'Boxes++'
Seq 'RESET: the box has arrived at B; written after SET, so it has priority' 'BoxAtB' '-Transport'

Drive Conveyor 'Transport' -Manual 'CONVEYOR'

Show 'Boxes at B' Boxes
Lamp Transport 'TRANSPORT OFF' 'TRANSPORT ON'
Lamp BoxAtA 'A: FREE' 'A: BOX'
Lamp BoxAtB 'B: FREE' 'B: BOX'

Describe 'Moves a box from sensor A to sensor B with a set/reset memory bit.' @(
    'A box at A sets the transport bit, a box at B resets it. The bit keeps the conveyor running while the box is between the sensors.'
    'The reset has priority: while a box stands at B, the next box waits at A.'
    'The operation starts by itself 2 s after the scene goes to Run. This can be switched off on the HMI.'
) @() @(
    'the box leaves A, stops at B and is counted once'
    'STOP and START while the box is between the sensors'
    'the next box waits at A until B is free'
)
