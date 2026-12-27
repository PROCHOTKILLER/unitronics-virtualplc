New-SceneProject -Scene 'Assembler' -File 'Assembler.vlp'

Input 0 MovingX 'Moving X'
Input 1 MovingZ 'Moving Z'
Input 2 Detected 'Item detected'
Input 3 LidAtPlace 'Lid at place'
Input 4 LidClamped 'Lid clamped'
Input 5 LimitLids 'Pos. at limit (lids)' 'not used by the program'
Input 6 BaseAtPlace 'Base at place'
Input 7 BaseClamped 'Base clamped'
Input 8 LimitBases 'Pos. at limit (bases)'
Input 9 PartLeaving 'Part leaving'
Input 10 Start 'Start'
Input 11 Reset 'Reset'
Input 12 Stop 'Stop' 'normally closed'
Input 13 Estop 'Emergency stop' 'normally closed'
Input 14 Auto 'Auto'
Input 15 Scene 'FACTORY I/O (Running)'
Output 0 MoveX 'Move X' '1 = above the bases'
Output 1 MoveZ 'Move Z' '1 = down'
Output 2 Grab 'Grab'
Output 3 LidsConveyor 'Lids conveyor'
Output 4 ClampLid 'Clamp lid'
Output 5 RaiseLids 'Pos. raise (lids)' 'only from the Manual screen'
Output 6 BasesConveyor 'Bases conveyor'
Output 7 ClampBase 'Clamp base'
Output 8 RaiseBases 'Pos. raise (bases)'
Output 9 StartLight 'Start light'
Output 10 ResetLight 'Reset light'
Output 11 StopLight 'Stop light'
AnalogOut 0 Display 'Counter' 'number of finished parts' -Integer

Counter Parts 'Finished parts'
Show 'Finished parts' Parts
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

Machine Lid 'Lids' @('0:~feeding', '1:clamping', '2:~ready for the arm', '3:handing over')
Machine Base 'Bases' @('0:~feeding', '1:clamping', '2:~ready for a lid', '3:raising the bar', '4:moving out', '5:part leaving', '6:lowering the bar')
Machine Arm 'Arm' @('0:~waiting for a lid', '1:down to the lid', '2:gripping', '3:lid released by the clamp', '4:up with the lid', '5:~waiting for a base',
    '6:to the bases', '7:down to the base', '8:releasing', '9:up', '10:back to the lids')

Go Lid 0 1 'LidAtPlace'
Go-After Lid 1 2 0.2 'LidClamped'
Go Lid 2 3 'Arm3'
Go Lid 3 0 '!LidAtPlace & !LidClamped'

Go Base 0 1 'BaseAtPlace'
Go-After Base 1 2 0.2 'BaseClamped'
Go Base 2 3 'Arm10'
Go-After Base 3 4 0.5 'LimitBases & !BaseClamped'
Go Base 4 5 'PartLeaving'
Go Base 5 6 '!PartLeaving' 'Parts++'
Go-After Base 6 0 1.5

Go Arm 0 1 'Lid2'
Go Arm 1 2 'Detected'
Go-After Arm 2 3 0.3
Go-After Arm 3 4 0.5 'Lid3 & !LidClamped'
Go-After Arm 4 5 0.4 '!MovingZ'
Go Arm 5 6 'Base2'
Go-After Arm 6 7 0.4 '!MovingX'
Go-After Arm 7 8 0.4 '!MovingZ'
Go-After Arm 8 9 0.3
Go-After Arm 9 10 0.4 '!MovingZ'
Go-After Arm 10 0 0.4 '!MovingX'

Drive LidsConveyor 'Lid0 & !LidAtPlace' -Manual 'LIDS CONV.'
Drive BasesConveyor 'Base0 & !BaseAtPlace | Base4 | Base5' -Manual 'BASES CONV.'
Drive ClampLid 'Lid1 | Lid2' -Hold -Manual 'CLAMP LID' -Latched
Drive ClampBase 'Base1 | Base2' -Hold -Manual 'CLAMP BASE' -Latched
Drive RaiseLids ''-Manual 'RAISE LID' -Latched
Drive RaiseBases 'Base3 | Base4 | Base5' -Hold -Manual 'RAISE BASE' -Latched
Drive MoveX 'Arm6 | Arm7 | Arm8 | Arm9' -Hold -Manual 'ARM X' -Latched
Drive MoveZ 'Arm1 | Arm2 | Arm3 | Arm7 | Arm8' -Hold -Manual 'ARM DOWN' -Latched
Drive Grab 'Arm2 | Arm3 | Arm4 | Arm5 | Arm6 | Arm7' -Hold -Manual 'GRAB' -Latched
Act 'Number of finished parts on the display of the panel' 'On' 'Display = Parts'

Lamp Lid2 'LID: NOT READY' 'LID: READY'
Lamp Base2 'BASE: NOT READY' 'BASE: READY'

Describe 'Assembles parts: a two-axis arm puts a lid onto each base.' @(
    'Lids and bases are fed, stopped at their sensors and clamped at the same time as the arm works, so that the next items are ready early.'
    'The arm grips the clamped lid. The clamp opens only when the lid is held, and the arm lifts the lid only when the clamp is open.'
    'The arm holds the lid above the lids conveyor until a base is clamped.'
    'The base with its lid leaves after the arm has gone up and back. The bar is raised for the passage and lowered behind the part.'
    'In a pause the gripper and the clamps keep their state, so nothing falls down.'
) @(
    'The number on the panel is the counter of finished parts. It is cleared with CLEAR COUNTERS on the Setup screen.'
) @(
    'three parts in a row, each base leaves with a lid'
    'STOP while the arm carries a lid, E-STOP, continuation with START'
    'the lid is never lifted out of a closed clamp and never dropped outside a base'
    'manual mode'
)
