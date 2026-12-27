New-SceneProject -Scene 'Pick & Place XYZ' -File 'Pick and Place XYZ.vlp'

Input 0 PalletFree 'Box at place' '0 = pallet at the place position'
Input 1 PartFree 'Part at place' '0 = box at the pick position'
Input 2 Detected 'Detected' 'box under the gripper'
Input 3 TurnLimit 'C limit'
Input 4 Start 'Start'
Input 5 Reset 'Reset'
Input 6 Stop 'Stop' 'normally closed'
Input 7 Estop 'Emergency stop' 'normally closed'
Input 8 Auto 'Auto'
Input 9 Scene 'FACTORY I/O (Running)'
Output 0 PalletConveyor 'Box conveyor' 'carries the pallets'
Output 1 PartConveyor 'Part conveyor' 'carries the boxes'
Output 2 ExitConveyor 'Exit conveyor'
Output 3 TurnGripper 'C +'
Output 4 Grab 'Grab'
Output 5 GreenLamp 'Exit green'
Output 6 YellowLamp 'Exit yellow'
Output 7 RedLamp 'Exit red'
Output 8 StartLight 'Start light'
Output 9 ResetLight 'Reset light'
Output 10 StopLight 'Stop light'
AnalogIn 0 PosX 'X'
AnalogIn 1 PosY 'Y'
AnalogIn 2 PosZ 'Z'
AnalogOut 0 SpX 'SP X'
AnalogOut 1 SpY 'SP Y'
AnalogOut 2 SpZ 'SP Z' '0 V = up'
AnalogOut 3 Display 'Counter' 'moved boxes' -Integer

Counter Boxes 'Moved boxes'
Counter Pallets 'Finished pallets'
Word Placed 'Boxes on the pallet'
Word PerLayer 'Boxes in one layer' -NoReset
Word PerPallet 'Boxes on a full pallet' -NoReset
Word Column 'Next place: column' -NoReset
Word Row 'Next place: row' -NoReset
Word Layer 'Next place: layer' -NoReset
Word GoalX 'Next place X [0.01 V]' -NoReset
Word GoalY 'Next place Y [0.01 V]' -NoReset
Word GoalZ 'Next place Z [0.01 V]' -NoReset
Word Offset 'Next place: working value' -NoReset
Word ErrorX 'X minus its setpoint [0.01 V]' -NoReset
Word ErrorY 'Y minus its setpoint [0.01 V]' -NoReset
Word ErrorZ 'Z minus its setpoint [0.01 V]' -NoReset
Bit InX 'X is at its setpoint'
Bit InY 'Y is at its setpoint'
Bit InZ 'Z is at its setpoint'
Bit InXY 'X and Y are at their setpoints'
Bit Up 'The gripper is up'
Bit Halted 'Automatic operation is not running'
Timer NoBoxTime 2 'Gripper at the pick height without a box'

Show 'Moved boxes' Boxes
Show 'Pallets' Pallets
Setting Columns 'Columns (X)' 1 1 2 '9' 'Boxes on a pallet along X.' -Main
Setting Rows 'Rows (Y)' 2 1 3 '9' 'Boxes on a pallet along Y.' -Main
Setting Layers 'Layers' 1 1 2 '9' 'Boxes on top of each other.' -Main
Switch-Bit TurnBox 'TURN BOX' $false 'Turns the gripper by 90 degrees on the way to the pallet.'
Show 'X [V]' PosX '99.99'
Show 'Y [V]' PosY '99.99'
Show 'Z [V]' PosZ '99.99'
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'
Setting PickX 'Pick X [V]' 830 1 1000 '99.99' 'Can be taught with TEACH PICK.'
Setting PickY 'Pick Y [V]' 550 1 1000 '99.99' 'Can be taught with TEACH PICK.'
Setting PickZ 'Pick Z [V]' 530 1 1000 '99.99' 'Can be taught with TEACH PICK.'
Setting PlaceX 'Place X [V]' 310 1 1000 '99.99' 'First box; can be taught with TEACH PLACE.'
Setting PlaceY 'Place Y [V]' 380 1 1000 '99.99' 'First box; can be taught with TEACH PLACE.'
Setting PlaceZ 'Place Z [V]' 1000 1 1000 '99.99' 'First layer; can be taught with TEACH PLACE.'
Setting StepX 'Pitch X [V]' 350 1 500 '99.99' 'Distance between two columns.'
Setting StepY 'Pitch Y [V]' 290 1 500 '99.99' 'Distance between two rows.'
Setting StepZ 'Pitch Z [V]' 500 1 500 '99.99' 'Height of one box.'

Sig 'X: deviation' 'On' 'ErrorX = PosX - SpX'
Sig 'Y: deviation' 'On' 'ErrorY = PosY - SpY'
Sig 'Z: deviation' 'On' 'ErrorZ = PosZ - SpZ'
Sig 'X is at its setpoint' 'ErrorX>=-5 & ErrorX<=5' 'InX'
Sig 'Y is at its setpoint' 'ErrorY>=-5 & ErrorY<=5' 'InY'
Sig 'Z is at its setpoint' 'ErrorZ>=-5 & ErrorZ<=5' 'InZ'
Sig 'X and Y are at their setpoints' 'InX & InY' 'InXY'
Sig 'The gripper is up' 'PosZ<=10' 'Up'

Machine Arm 'Arm' @('0:~waiting for a box', '1:down to the box', '2:gripping', '3:up with the box', '4:~waiting for a pallet', '5:above the pallet', '6:down', '7:releasing', '8:up')
Machine Pallet 'Pallet' @('0:~pallet to the place', '1:~loading', '2:pallet out')

Seq 'Boxes in one layer' 'On' 'PerLayer = Columns * Rows'
Seq 'Boxes on a full pallet' 'On' 'PerPallet = PerLayer * Layers'
Seq 'Next place: column' 'On' 'Column = Placed % Columns'
Seq 'Next place: row' 'On' 'Offset = Placed / Columns; Row = Offset % Rows'
Seq 'Next place: layer' 'On' 'Layer = Placed / PerLayer'
Seq 'Next place: X' 'On' 'Offset = Column * StepX; GoalX = PlaceX + Offset'
Seq 'Next place: Y' 'On' 'Offset = Row * StepY; GoalY = PlaceY + Offset'
Seq 'Next place: Z, every layer is higher' 'On' 'Offset = Layer * StepZ; GoalZ = PlaceZ - Offset'

Go-After Arm 0 1 0.2 '!PartFree & InXY & Up'
Go-After Arm 1 2 0.2 'Detected'
Go-After Arm 2 3 1
Go Arm 3 4 'Up'
Go Arm 4 5 'Pallet1 & Placed<PerPallet'
Go-After Arm 5 6 0.5 'InXY & Up & (!TurnBox | TurnLimit)'
Go-After Arm 6 7 0.2 'InZ'
Go-After Arm 7 8 0.3 -Extra 'Placed++; Boxes++'
Go Arm 8 0 'Up'
# In manual mode the arm may be moved away, so a started way down begins again from above.
Seq 'Manual mode: fetch the box again from above' 'Manual & (Arm1 | Arm2)' 'Arm = 0'
Seq 'Manual mode: approach the place again from above' 'Manual & Arm6' 'Arm = 5'

Go-After Pallet 0 1 0.2 '!PalletFree'
Go Pallet 1 2 'Placed>=PerPallet & !Arm5 & !Arm6 & !Arm7 & !Arm8'
Go-After Pallet 2 0 0.5 'PalletFree' 'Placed = 0; Pallets++'

Sig 'Gripper at the pick height without a box' 'Running & Arm1 & InZ & !Detected' 'NoBoxTime'
Alarm NoBox 'NO BOX: TEACH PICK' 'NoBoxTime'

Drive PartConveyor 'PartFree & !Arm1 & !Arm2 & !Arm3' -Manual 'PART CONV.'
Drive PalletConveyor 'Pallet0 & PalletFree | Pallet2' -Manual 'PALLET CONV.'
Drive ExitConveyor 'On' -Manual 'EXIT CONV.'
Drive Grab 'Arm2 | Arm3 | Arm4 | Arm5 | Arm6' -Hold -Manual 'GRAB' -Latched
Drive TurnGripper 'Arm5 & TurnBox | Arm6 & TurnBox | Arm7 & TurnBox' -Hold -Manual 'TURN' -Latched

Act 'Automatic operation is not running' '!Running' 'Halted'
Act 'A pause stops the arm where it is' '^Halted' 'SpX = PosX; SpY = PosY; SpZ = PosZ'
Act 'Scene started again: the arm is at its zero position' '^Scene' 'SpX = 0; SpY = 0; SpZ = 0'
Act 'Above the pick position; sideways only with the gripper up' 'Running & Up & (Arm0 | Arm4)' 'SpX = PickX; SpY = PickY'
Act 'Above the next place; sideways only with the gripper up' 'Running & Up & Arm5' 'SpX = GoalX; SpY = GoalY'
Act 'Gripper up' 'Running & (Arm0 | Arm3 | Arm4 | Arm5 | Arm8)' 'SpZ = 0'
Act 'Gripper down to the box' 'Running & (Arm1 | Arm2)' 'SpZ = PickZ'
Act 'Gripper down to the pallet' 'Running & Arm6' 'SpZ = GoalZ'

# Teaching: move the arm by hand, then store its position.
Command JogXMinus 'X -' 'HMI manual: X minus' -OnManual
Command JogXPlus 'X +' 'HMI manual: X plus' -OnManual
Command TeachPick 'TEACH PICK' 'HMI manual: store the pick position' -OnManual
Command JogYMinus 'Y -' 'HMI manual: Y minus' -OnManual
Command JogYPlus 'Y +' 'HMI manual: Y plus' -OnManual
Command TeachPlace 'TEACH PLACE' 'HMI manual: store the first place' -OnManual
Command JogUp 'Z UP' 'HMI manual: Z up' -OnManual
Command JogDown 'Z DOWN' 'HMI manual: Z down' -OnManual
foreach ($jog in @(@('JogXMinus', 'SpX', '-'), @('JogXPlus', 'SpX', '+'), @('JogYMinus', 'SpY', '-'), @('JogYPlus', 'SpY', '+'), @('JogUp', 'SpZ', '-'), @('JogDown', 'SpZ', '+'))) {
    Act "Manual: $($jog[1]) $($jog[2]) 0.05 V every 100 ms" "Manual & $($jog[0]) & ^Tenth" "$($jog[1]) = $($jog[1]) $($jog[2]) 5"
}
Act 'Teach the pick position' 'Manual & ^TeachPick' 'PickX = PosX; PickY = PosY; PickZ = PosZ'
Act 'Teach the first place' 'Manual & ^TeachPlace' 'PlaceX = PosX; PlaceY = PosY; PlaceZ = PosZ'
foreach ($taught in 'PickX', 'PickY', 'PickZ', 'PlaceX', 'PlaceY', 'PlaceZ') { Act "$taught`: 0 is stored as the lowest valid value" "$taught<1" "$taught = 1" }

Act 'Stack light: running' 'Running' 'GreenLamp'
Act 'Stack light: stopped' '!Running & !Fault' 'YellowLamp'
Act 'Stack light: alarm' 'Fault' 'RedLamp'
Act 'Moved boxes on the display of the panel' 'On' 'Display = Boxes'

$P.Docs.Scale = 'The scene has the driver scale 1. The axis positions are voltages and need scale 100 (0-10 V = 0-1000).'
Describe 'Loads boxes onto pallets with a three-axis arm. The pallet pattern and the positions are set on the HMI; the positions can also be taught by hand.' @(
    'The arm waits above the pick position, takes a box and puts it at the next free place of the pallet.'
    'The pattern has columns along X, rows along Y and layers. The program computes every place from the first one and the three pitches.'
    'A full pallet leaves, and the next one comes in while the arm already fetches a box.'
    'The arm moves sideways only when the gripper is up.'
    'In a pause the arm stops where it is and the gripper stays closed.'
) @(
    'The default positions fit the scene as it is delivered: one column, two rows, one or two layers. The pallet of the scene has no room for a second column.'
    'To change a position: selector to MANUAL, screen Manual, move the gripper down onto a box at the pick position, press TEACH PICK. Then do the same for the first place on a pallet with TEACH PLACE.'
    'The first place is the one with the lowest X and Y voltage; the pitches give the other places.'
    'If the gripper reaches the pick height without a box, the alarm `NO BOX: TEACH PICK` stops the arm.'
) @(
    'a pallet with two boxes at the default positions'
    'alarm for a wrong pick position, teaching of both positions with the jog commands'
    'a pallet with two rows and two layers, every box at its computed place'
    'STOP while the arm carries a box, E-STOP: START is refused until RESET'
)
