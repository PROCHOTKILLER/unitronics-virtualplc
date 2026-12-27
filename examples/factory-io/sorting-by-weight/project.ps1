New-SceneProject -Scene 'Sorting by Weight' -File 'Sorting by Weight.vlp'

Input 0 EntryFree 'At scale entry' '1 = no box'
Input 1 AtScale 'At scale'
Input 2 AtScaleExit 'At scale exit'
Input 3 AtLeft 'At left entry'
Input 4 LeftExitFree 'At exit left' '1 = no box'
Input 5 AtForward 'At forward entry'
Input 6 FrontExitFree 'At exit front' '1 = no box'
Input 7 AtRight 'At right entry'
Input 8 RightExitFree 'At exit right' '1 = no box'
Input 9 Start 'Start'
Input 10 Reset 'Reset'
Input 11 Stop 'Stop' 'normally closed'
Input 12 Auto 'Auto'
Input 13 Scene 'FACTORY I/O (Running)'
Output 0 EntryConveyor 'Entry conveyor'
Output 1 LoadScale 'Load scale'
Output 2 SendLeft 'Send left'
Output 3 LeftConveyor 'Left conveyor'
Output 4 SendRight 'Send right'
Output 5 RightConveyor 'Right conveyor'
Output 6 SendForward 'Send forward' 'raises and drives the wheels in every direction'
Output 7 FrontConveyor 'Front conveyor'
Output 8 StartLight 'Start light'
Output 9 ResetLight 'Reset light'
Output 10 StopLight 'Stop light'
AnalogIn 0 Scale 'Weight' -Note '10 V = 20 kg'
AnalogOut 0 LeftCount 'Left count' -Integer
AnalogOut 1 FrontCount 'Forward count' -Integer
AnalogOut 2 RightCount 'Right count' -Integer
AnalogOut 3 ShowWeight 'Weight' 'display, whole kilograms' -Integer

Word Weight 'Weight on the scale now [0.1 kg]' -NoReset
Word Measured 'Weight of the box [0.1 kg]'
Word Rounded 'Weight of the box for the display' -NoReset
Counter Light 'Light boxes'
Counter Medium 'Medium boxes'
Counter Heavy 'Heavy boxes'
Bit IsLight 'Class: light'
Bit IsMedium 'Class: medium'
Bit IsHeavy 'Class: heavy'
Timer Wheels 0.4 'Wheels turned to the side'
Timer Jam 10 'An exit is occupied'

Show 'Left: light' Light
Show 'Front: medium' Medium
Show 'Right: heavy' Heavy
Show 'Scale now [kg]' Weight '99.9'
Show 'This box [kg]' Measured '99.9'
Setting LightMax 'Light up to [kg]' 90 1 200 '99.9' 'Boxes up to this weight go to the left.' -Main
Setting MediumMax 'Medium to [kg]' 125 1 200 '99.9' 'Boxes up to this weight go straight on, heavier ones to the right.' -Main
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

Sig 'Weight on the scale: 10 V = 20 kg' 'On' 'Weight = lin(Scale, 0, 0, 1000, 200)'
Sig 'An exit is occupied' 'Running & (!LeftExitFree | !FrontExitFree | !RightExitFree)' 'Jam'
Alarm ExitFull 'EXIT BLOCKED' 'Jam'

Machine Sort 'Sorting' @('0:~waiting for a box', '1:onto the scale', '2:weighing', '3:wheels turning', '4:to the exit conveyor', '5:box leaving')

Go Sort 0 1 '!EntryFree'
Go Sort 1 2 'AtScale & EntryFree'
Go-After Sort 2 3 1.2 -Extra 'Measured = Weight'
Seq 'Class: light' 'Measured<=LightMax' 'IsLight'
Seq 'Class: medium' '!IsLight & Measured<=MediumMax' 'IsMedium'
Seq 'Class: heavy' '!IsLight & !IsMedium' 'IsHeavy'
Seq 'Wheels turned to the side' 'Running & Sort3' 'Wheels'
Alarm Empty 'NO WEIGHT MEASURED' 'Wheels & Measured<=2'
Go Sort 3 4 'Wheels & Measured>2'
Go Sort 4 5 '(AtLeft & IsLight | AtForward & IsMedium | AtRight & IsHeavy)'
Go-After Sort 5 0 0.5 '!AtLeft & !AtForward & !AtRight & !AtScaleExit'
Seq 'Counter: light boxes' 'Sort5T & IsLight' 'Light++'
Seq 'Counter: medium boxes' 'Sort5T & IsMedium' 'Medium++'
Seq 'Counter: heavy boxes' 'Sort5T & IsHeavy' 'Heavy++'

Bit Sending 'Wheels work for a box'
Act 'Wheels work for a box' '(Sort3 | Sort4 | Sort5)' 'Sending'
# The next box waits at the scale entry until the previous one has left.
Drive EntryConveyor 'EntryFree | Sort1' -Manual 'ENTRY CONV.'
Drive LoadScale 'Sort1 | Sort4 | Sort5' -Manual 'SCALE'
Drive SendLeft 'Sending & IsLight' -Manual 'SEND LEFT' -ManualIf '!HmiSendRight'
Drive SendRight 'Sending & IsHeavy' -Manual 'SEND RIGHT' -ManualIf '!HmiSendLeft'
Drive SendForward 'Sending' -Manual 'SEND FRONT'
Drive LeftConveyor 'On' -Manual 'LEFT CONV.'
Drive FrontConveyor 'On' -Manual 'FRONT CONV.'
Drive RightConveyor 'On' -Manual 'RIGHT CONV.'
Act 'Light boxes on the panel' 'On' 'LeftCount = Light'
Act 'Medium boxes on the panel' 'On' 'FrontCount = Medium'
Act 'Heavy boxes on the panel' 'On' 'RightCount = Heavy'
Act 'Weight of the box, rounded' 'On' 'Rounded = Measured + 5'
Act 'Weight of the box on the panel [kg]' 'On' 'ShowWeight = Rounded / 10'

Describe 'Weighs each box on a conveyor scale and sends it left, straight on or right with a pop-up wheel sorter.' @(
    'The box stops on the scale. The weight is read after 1.2 s, when the signal is steady.'
    'Light boxes go left, medium ones straight on, heavy ones right. Both limits can be changed on the HMI.'
    'The wheels turn to the side before the scale moves the box onto them.'
    'The next box waits at the entry of the scale until the previous one has left the sorter.'
    'Alarms: no weight measured, exit occupied for more than 10 s.'
) @(
    'The two limits. The defaults separate the 8, 10 and 15 kg boxes of Factory I/O.'
) @(
    'boxes of 8, 10 and 15 kg, each at the right exit'
    'changed limits, STOP while weighing, continuation with START'
    'manual mode'
)
