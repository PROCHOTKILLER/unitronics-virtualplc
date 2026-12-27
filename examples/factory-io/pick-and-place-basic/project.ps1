New-SceneProject -Scene 'Pick & Place (Basic)' -File 'Pick and Place (Basic).vlp'

Input 0 AtEntry 'Item at entry'
Input 1 AtExit 'Item at exit'
Input 2 MovingX 'Moving X'
Input 3 MovingZ 'Moving Z'
Input 4 Detected 'Item detected'
Input 5 Start 'Start'
Input 6 Reset 'Reset'
Input 7 Stop 'Stop' 'normally closed'
Input 8 Estop 'Emergency stop' 'normally closed'
Input 9 Auto 'Auto'
Input 10 Scene 'FACTORY I/O (Running)'
Output 0 EntryConveyor 'Entry conveyor'
Output 1 ExitConveyor 'Exit conveyor'
Output 2 MoveX 'Move X' '1 = above the exit conveyor'
Output 3 MoveZ 'Move Z' '1 = down'
Output 4 Grab 'Grab'
Output 5 StartLight 'Start light'
Output 6 ResetLight 'Reset light'
Output 7 StopLight 'Stop light'
AnalogOut 0 Display 'Counter' 'number of moved items' -Integer

Counter Moved 'Moved items'
Show 'Moved items' Moved
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

Machine Arm 'Arm' @('0:~waiting for an item', '1:down to the item', '2:gripping', '3:up with the item', '4:~waiting for a free place', '5:to the exit', '6:down', '7:releasing', '8:up', '9:back')

Go-After Arm 0 1 0.2 'AtEntry'
Go Arm 1 2 'Detected'
Go-After Arm 2 3 0.3
Go-After Arm 3 4 0.4 '!MovingZ'
Go Arm 4 5 '!AtExit'
Go-After Arm 5 6 0.4 '!MovingX'
# The sensor of the exit conveyor sees the item as soon as it is down; the moving signal alone may flicker while the item rests on the belt.
Go-After Arm 6 7 0.4 '(AtExit | !MovingZ)'
Go-After Arm 7 8 0.3 -Extra 'Moved++'
Go-After Arm 8 9 0.4 '!MovingZ'
Go-After Arm 9 0 0.4 '!MovingX'

Drive EntryConveyor '!AtEntry & !Arm1 & !Arm2 & !Arm3' -Manual 'ENTRY CONV.'
Drive ExitConveyor '!Arm5 & !Arm6 & !Arm7 & !Arm8' -Manual 'EXIT CONV.'
Drive MoveX 'Arm5 | Arm6 | Arm7 | Arm8' -Hold -Manual 'ARM X' -Latched
Drive MoveZ 'Arm1 | Arm2 | Arm6 | Arm7' -Hold -Manual 'ARM DOWN' -Latched
Drive Grab 'Arm2 | Arm3 | Arm4 | Arm5 | Arm6' -Hold -Manual 'GRAB' -Latched
Act 'Number of moved items on the display of the panel' 'On' 'Display = Moved'

Lamp AtEntry 'ENTRY: EMPTY' 'ENTRY: ITEM'
Lamp AtExit 'EXIT: FREE' 'EXIT: ITEM'

Describe 'Moves items from the entry conveyor to the exit conveyor with a two-axis arm.' @(
    'The entry conveyor stops the item at its sensor and stays still until the arm has lifted it.'
    'The arm goes down until it detects the item, grips it and goes up.'
    'The arm moves over only when the place on the exit conveyor is free. The exit conveyor stands while the item is put down.'
    'A movement is finished when the moving signal has been off for 0.4 s.'
    'In a pause the arm keeps its position and the gripper stays closed, so the item does not fall.'
) @() @(
    'four items moved, the item is never dropped and the arm travels sideways only when it is up'
    'STOP while the arm carries an item, continuation with START'
    'E-STOP while the arm carries an item: START is refused until RESET'
    'manual mode'
)
