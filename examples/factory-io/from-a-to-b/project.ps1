New-SceneProject -Scene 'From A to B' -File 'From A to B.vlp' -NoPanel

Input 0 Sensor 'Sensor' '0 = box in front of the sensor'
Input 1 Scene 'FACTORY I/O (Running)'
Output 0 Conveyor 'Conveyor'

Bit BoxAtB 'Box at the sensor'
Counter Boxes 'Boxes delivered to B'
Start-WithScene

Sig 'Box at B: the retroreflective sensor gives 0 when the beam is interrupted' 'Scene & !Sensor' 'BoxAtB'
Seq 'Count each box that arrives at B' '^BoxAtB & Running' 'Boxes++'

Drive Conveyor '!BoxAtB' -Manual 'CONVEYOR'

Show 'Boxes at B' Boxes
Lamp BoxAtB 'B: FREE' 'B: BOX'
Lamp Conveyor 'CONVEYOR OFF' 'CONVEYOR ON'

Describe 'Moves a box along the conveyor and stops it in front of the sensor.' @(
    'The conveyor runs until the box interrupts the beam of the sensor.'
    'When the box is taken away, the conveyor runs again and waits for the next one.'
    'The operation starts by itself 2 s after the scene goes to Run. This can be switched off on the HMI.'
) @() @(
    'the box stops at the sensor and is counted once'
    'STOP and START in the middle of the transport'
    'the conveyor starts again after the box is taken away'
)
