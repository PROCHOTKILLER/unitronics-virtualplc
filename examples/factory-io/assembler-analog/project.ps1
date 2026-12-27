New-SceneProject -Scene 'Assembler (Analog)' -File 'Assembler (Analog).vlp'

Input 0 Detected 'Item detected'
Input 1 LidAtPlace 'Lid at place'
Input 2 BaseAtPlace 'Base at place'
Input 3 PartLeaving 'Part leaving'
Input 4 Start 'Start'
Input 5 Reset 'Reset'
Input 6 Stop 'Stop' 'normally closed'
Input 7 Estop 'Emergency stop' 'normally closed'
Input 8 Auto 'Auto'
Input 9 Scene 'FACTORY I/O (Running)'
Output 0 LidsConveyor1 'Lids conveyor 1'
Output 1 Blade1 'Stop blade 1' '1 = raised'
Output 2 LidsConveyor2 'Lids conveyor 2' 'only from the Manual screen'
Output 3 BasesConveyor1 'Bases conveyor 1'
Output 4 Blade2 'Stop blade 2' '1 = raised'
Output 5 BasesConveyor2 'Bases conveyor 2'
Output 6 Grab 'Grab'
Output 7 StartLight 'Start light'
Output 8 ResetLight 'Reset light'
Output 9 StopLight 'Stop light'
AnalogIn 0 X 'X'
AnalogIn 1 Z 'Z'
AnalogOut 0 SetX 'Set X'
AnalogOut 1 SetZ 'Set Z'
AnalogOut 2 Display 'Counter' 'number of finished parts' -Integer

Word XSeen 'Reference for the motion detection X' -NoReset
Word ZSeen 'Reference for the motion detection Z' -NoReset
Word XChange 'X minus reference' -NoReset
Word ZChange 'Z minus reference' -NoReset
Bit ArmMoved 'Arm position has changed'
Bit ArmAtBases 'Arm X: 1 = bases 0 = lids'
Bit ArmDown 'Arm Z: 1 = down'
Timer LidSettled 0.5 'Lid stands at the blade'
Timer BaseSettled 0.5 'Base stands at the blade'
Counter Parts 'Finished parts'

Show 'Finished parts' Parts
Show 'X position [V]' X '99.99'
Show 'Z position [V]' Z '99.99'
Setting XLids 'X lids [V]' 110 10 1000 '99.99' 'Position of the arm above the lids; not at the end of the stroke.'
Setting XBases 'X bases [V]' 885 10 1000 '99.99' 'Position of the arm above the bases.'
Setting ZLids 'Z at lids [V]' 900 100 1000 '99.99' 'How far down the arm goes to take a lid.'
Setting ZBases 'Z at bases [V]' 1000 100 1000 '99.99' 'How far down the arm goes to put a lid onto a base.'
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

Machine Base 'Bases' @('0:~feeding', '1:~ready for a lid', '2:moving out', '3:part leaving', '4:raising the blade')
Machine Arm 'Arm' @('0:~waiting for a lid', '1:down to the lid', '2:gripping', '3:up with the lid', '4:~waiting for a base', '5:to the bases', '6:down to the base', '7:releasing', '8:up', '9:back to the lids')

Sig 'Motion detection: distance from the reference X' 'On' 'XChange = X - XSeen'
Sig 'Motion detection: distance from the reference Z' 'On' 'ZChange = Z - ZSeen'
Sig 'The arm moves when a position changes by more than 0.03 V' '(XChange>3 | XChange<-3 | ZChange>3 | ZChange<-3)' 'ArmMoved'
Sig 'New reference after a movement' 'ArmMoved' 'XSeen = X; ZSeen = Z'
Sig 'A lid stands at the blade' 'LidAtPlace & !Arm3' 'LidSettled'
Sig 'A base stands at the blade' 'BaseAtPlace & Base0' 'BaseSettled'

Go Base 0 1 'BaseSettled'
Go Base 1 2 'Arm9'
Go Base 2 3 'PartLeaving'
Go Base 3 4 '!PartLeaving' 'Parts++'
Go-After Base 4 0 0.5

Go Arm 0 1 'LidSettled'
Go-After Arm 1 2 0.4 'Detected & !ArmMoved'
Go-After Arm 2 3 0.3
Go-After Arm 3 4 0.4 '!ArmMoved & Z<=20'
Go Arm 4 5 'Base1'
Go-After Arm 5 6 0.4 '!ArmMoved'
Go-After Arm 6 7 0.4 '!ArmMoved'
Go-After Arm 7 8 0.3
Go-After Arm 8 9 0.4 '!ArmMoved & Z<=20'
Go-After Arm 9 0 0.4 '!ArmMoved'

Timer NoLidTime 3 'Arm is down and detects no lid'
Alm 'Arm is down and detects no lid' 'Running & Arm1 & !ArmMoved & !Detected' 'NoLidTime'
Alarm NoLid 'NO LID UNDER THE ARM' 'NoLidTime'
Seq 'No lid under the arm: the arm tries again after RESET and START' 'NoLid' 'Arm = 0'

Drive LidsConveyor1 '!LidSettled & !Arm1 & !Arm2 & !Arm3' -Manual 'LIDS CONV.1'
Drive LidsConveyor2 ''-Manual 'LIDS CONV.2'
Drive Blade1 '!Manual' -Hold -Manual 'BLADE 1' -Latched -Comment 'Stop blade 1 stays up in automatic mode: lids leave only with the arm'
Drive BasesConveyor1 'Base0 | Base2 | Base3 & BaseAtPlace' -Manual 'BASES CONV.1'
Drive BasesConveyor2 'Base2 | Base3 | Base4' -Manual 'BASES CONV.2'
Drive Blade2 '!Manual & !Base2 & !Base3' -Hold -Manual 'BLADE 2' -Latched -Comment 'Stop blade 2 goes down only for a finished part'
Drive ArmAtBases 'Arm5 | Arm6 | Arm7 | Arm8' -Hold -Manual 'TO BASES' -Latched
Drive ArmDown 'Arm1 | Arm2 | Arm6 | Arm7' -Hold -Manual 'ARM DOWN' -Latched
Drive Grab 'Arm2 | Arm3 | Arm4 | Arm5 | Arm6' -Hold -Manual 'GRAB' -Latched
Act 'Arm above the lids' '!ArmAtBases' 'SetX = XLids'
Act 'Arm above the bases' 'ArmAtBases' 'SetX = XBases'
Act 'Arm up' '!ArmDown' 'SetZ = 0'
Act 'Arm down to a lid' 'ArmDown & !ArmAtBases' 'SetZ = ZLids'
Act 'Arm down to a base' 'ArmDown & ArmAtBases' 'SetZ = ZBases'
Act 'Number of finished parts on the display of the panel' 'On' 'Display = Parts'

Lamp LidSettled 'LID: NOT READY' 'LID: READY'
Lamp Base1 'BASE: NOT READY' 'BASE: READY'

Describe 'Assembles parts with a two-axis arm that is positioned with 0-10 V signals.' @(
    'Lids and bases stop at raised blades. The conveyor runs for another 0.5 s after the sensor, so that each item touches the blade and always stands in the same place.'
    'The arm goes to positions set on the HMI. A movement is finished when the measured position has not changed for 0.4 s, so the arm may also stop earlier on an item.'
    'A lid is gripped only when the arm reports an item under the gripper. Without an item, the alarm `NO LID UNDER THE ARM` stops the operation after 3 s.'
    'When the arm is back above the lids, blade 2 goes down, the part leaves and the blade comes up behind it.'
    'In a pause the arm keeps its target position and the gripper stays closed.'
) @(
    'The four arm positions are set for the original scene. Correct them when the scene was changed or when the lid does not sit in the middle of the base.'
    'Positions can be tried in manual mode: change the setting and use TO BASES and ARM DOWN.'
) @(
    'three parts in a row, each base leaves with a lid'
    'STOP while the arm carries a lid, continuation with START'
    'E-STOP: START is refused until RESET, with RESET and START from the HMI'
    'a wrong X position above the lids: alarm, correction, RESET, START'
    'the arm travels sideways only when it is up, the lid is never dropped outside a base'
    'manual mode'
)
