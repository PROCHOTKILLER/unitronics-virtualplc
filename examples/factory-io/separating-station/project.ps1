New-SceneProject -Scene 'Separating Station' -File 'Separating Station.vlp'

Input 0 Sensor1 'Sensor 1'
Input 1 Front1 'Pusher 1 front'
Input 2 Back1 'Pusher 1 back'
Input 3 Passing1 'At pusher 1 exit'
Input 4 Sensor2 'Sensor 2'
Input 5 Front2 'Pusher 2 front'
Input 6 Back2 'Pusher 2 back'
Input 7 Passing2 'At pusher 2 exit'
Input 8 Start 'Start'
Input 9 Reset 'Reset'
Input 10 Stop 'Stop' 'normally closed'
Input 11 Estop 'Emergency stop' 'normally closed'
Input 12 Scene 'FACTORY I/O (Running)'
Output 0 Entry1 'Entry conveyor 1'
Output 1 Pusher1 'Pusher 1' 'pushes from conveyor 1 to conveyor 2'
Output 2 Conveyor1 'Conveyor 1' 'blue parts'
Output 3 Entry2 'Entry conveyor 2'
Output 4 Pusher2 'Pusher 2' 'pushes from conveyor 2 to conveyor 1'
Output 5 Conveyor2 'Conveyor 2' 'green parts'
Output 6 StartLight 'Start light'
Output 7 ResetLight 'Reset light'
Output 8 StopLight 'Stop light'
AnalogIn 0 Vision1 'Vision sensor 1' -Integer -Note 'part code of the sensor'
AnalogIn 1 Vision2 'Vision sensor 2' -Integer -Note 'part code of the sensor'
AnalogOut 0 Display1 'Counter 1' 'blue parts' -Integer
AnalogOut 1 Display2 'Counter 2' 'green parts' -Integer

Word Code1 'Part code on lane 1 (0 = none)'
Word Code2 'Part code on lane 2 (0 = none)'
Word Way1 'Lane 1: time to the pusher [0.1 s]'
Word Way2 'Lane 2: time to the pusher [0.1 s]'
Bit Own1 'Part of lane 1 belongs to lane 1 (blue)'
Bit Own2 'Part of lane 2 belongs to lane 2 (green)'
Bit Other1 'Part of lane 1 belongs to lane 2 (green)'
Bit Other2 'Part of lane 2 belongs to lane 1 (blue)'
Timer Read1 0.3 'Lane 1: part stands under the vision sensor'
Timer Read2 0.3 'Lane 2: part stands under the vision sensor'
Counter Blue 'Blue parts'
Counter Green 'Green parts'

Show 'Blue parts' Blue
Show 'Green parts' Green
Show 'Code on lane 1' Code1
Show 'Code on lane 2' Code2
Setting PushTime 'To pusher [0.1 s]' 6 2 20 -Note 'Travel from sensor 1 or 2 to the middle of the pusher. The part also stops at the pusher exit sensor.'
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

$steps = '0:~feeding', '1:~part at the sensor', '2:straight on', '3:part leaving', '4:to the pusher', '5:pushing', '6:pusher back', '7:over to the other lane', '8:part leaving there'
Machine LaneA 'Lane 1' $steps
Machine LaneB 'Lane 2' $steps

# The vision sensor stands just in front of the capacitive sensor, so its last code belongs to the part that stops there.
Seq 'Lane 1: remember the code of the part' '(LaneA0 | LaneA1) & Vision1>0' 'Code1 = Vision1'
Seq 'Lane 2: remember the code of the part' '(LaneB0 | LaneB1) & Vision2>0' 'Code2 = Vision2'
Seq 'Lane 1: the code is stable' 'LaneA1 & Sensor1' 'Read1'
Seq 'Lane 2: the code is stable' 'LaneB1 & Sensor2' 'Read2'
Seq 'Lane 1: blue part (codes 1-3) stays on lane 1' 'Read1 & Code1>=1 & Code1<=3' 'Own1'
Seq 'Lane 1: green part (codes 4-6) goes to lane 2' 'Read1 & Code1>=4 & Code1<=6' 'Other1'
Seq 'Lane 2: green part (codes 4-6) stays on lane 2' 'Read2 & Code2>=4 & Code2<=6' 'Own2'
Seq 'Lane 2: blue part (codes 1-3) goes to lane 1' 'Read2 & Code2>=1 & Code2<=3' 'Other2'

Go LaneA 0 1 'Sensor1'
# Lane 1 has priority. A part is pushed over only when no part is moving on the other lane.
Go LaneA 1 2 'Own1 & (LaneB0 | LaneB1 | LaneB2 | LaneB3)'
Go LaneA 1 4 'Other1 & (LaneB0 | LaneB1)' 'Way1 = 0'
Go LaneA 2 3 'Passing1'
Go LaneA 3 0 '!Passing1' 'Blue++; Code1 = 0'
Go LaneA 4 5 '(Way1>=PushTime | Passing1)'
Go LaneA 5 6 'Front1'
Go LaneA 6 7 'Back1'
Go LaneA 7 8 'Passing2'
Go LaneA 8 0 '!Passing2' 'Green++; Code1 = 0'
Seq 'Lane 1: travel time to the pusher' 'Running & LaneA4 & ^Tenth' 'Way1++'

Go LaneB 0 1 'Sensor2'
Go LaneB 1 2 'Own2 & !Other1 & (LaneA0 | LaneA1 | LaneA2 | LaneA3)'
Go LaneB 1 4 'Other2 & LaneA0' 'Way2 = 0'
Go LaneB 2 3 'Passing2'
Go LaneB 3 0 '!Passing2' 'Green++; Code2 = 0'
Go LaneB 4 5 '(Way2>=PushTime | Passing2)'
Go LaneB 5 6 'Front2'
Go LaneB 6 7 'Back2'
Go LaneB 7 8 'Passing1'
Go LaneB 8 0 '!Passing1' 'Blue++; Code2 = 0'
Seq 'Lane 2: travel time to the pusher' 'Running & LaneB4 & ^Tenth' 'Way2++'

Alarm Unknown1 'LANE 1: UNKNOWN PART' 'Read1 & (Code1<1 | Code1>6)'
Alarm Unknown2 'LANE 2: UNKNOWN PART' 'Read2 & (Code2<1 | Code2>6)'

Bit Pushing 'A pusher is working'
Act 'A pusher is working: both conveyors stand' '(LaneA5 | LaneA6 | LaneB5 | LaneB6)' 'Pushing'
Drive Entry1 'LaneA0 & !Sensor1 | LaneA2 & Sensor1 | LaneA4 & Sensor1' -Manual 'ENTRY 1'
Drive Entry2 'LaneB0 & !Sensor2 | LaneB2 & Sensor2 | LaneB4 & Sensor2' -Manual 'ENTRY 2'
Drive Conveyor1 '!Pushing' -Manual 'CONVEYOR 1'
Drive Conveyor2 '!Pushing' -Manual 'CONVEYOR 2'
Drive Pusher1 'LaneA5' -Hold -Manual 'PUSHER 1' -ManualIf 'Back2'
Drive Pusher2 'LaneB5' -Hold -Manual 'PUSHER 2' -ManualIf 'Back1'
Act 'Blue parts on the panel' 'On' 'Display1 = Blue'
Act 'Green parts on the panel' 'On' 'Display2 = Green'

Describe 'Sorts blue and green parts that arrive mixed on two lanes: blue to conveyor 1, green to conveyor 2.' @(
    'Each entry conveyor stops its part at the capacitive sensor, under the vision sensor. The program remembers the code of the part.'
    'A part of the right colour drives straight on. Both lanes can do this at the same time.'
    'A part of the other colour stops in front of the pusher and is pushed to the other conveyor, but only while no part is moving there.'
    'Lane 1 has priority when both lanes want to push.'
    'A code outside 1-6 stops the station with an alarm.'
) @(
    'Both vision sensors in the scene are set to All Numerical: 1-3 = blue, 4-6 = green.'
    'Setting `To pusher`: the part has to stop in the middle of the pusher.'
) @(
    'twelve mixed parts, every colour on its own conveyor, no collision of a pushed part'
    'STOP while a pusher is out, E-STOP, continuation with START'
    'alarm for an unknown part and its reset, manual mode'
)
