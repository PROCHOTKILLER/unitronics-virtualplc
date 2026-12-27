New-SceneProject -Scene 'Palletizer' -File 'Palletizer.vlp' -IoConfiguration 'V350-35-T38'

Input 0 EntryFree 'Pallet at entry' '0 = pallet at the sensor'
Input 1 ExitFree 'Pallet at exit' '0 = pallet at the sensor'
Input 2 PalletSensor 'Pallet loaded' 'the program learns which state means empty'
Input 3 BoxFree 'Box at entry' '0 = box at the sensor'
Input 4 PusherLimit 'Pusher limit' 'pusher in front or at the back'
Input 5 PlateLimit 'Plate limit' 'the program learns which state means closed'
Input 6 Clamped 'Clamped'
Input 7 Moving 'Elevator moving'
Input 8 Start 'Start'
Input 9 Reset 'Reset'
Input 10 Stop 'Stop' 'normally closed'
Input 11 Estop 'Emergency stop' 'normally closed'
Input 12 Auto 'Auto'
Input 13 Scene 'FACTORY I/O (Running)'
Output 0 PalletFeeder 'Pallet feeder'
Output 1 LoadPallet 'Load pallet' 'chain of the elevator'
Output 2 ExitConveyor 'Exit conveyor'
Output 3 ToLimit 'Move to limit' 'the elevator moves to its end, not one step'
Output 4 ElevatorUp 'Elevator up'
Output 5 ElevatorDown 'Elevator down'
Output 6 BoxFeeder 'Box feeder'
Output 7 Turn 'Turn'
Output 8 Push 'Push'
Output 9 LoadBelt 'Load belt'
Output 10 Clamp 'Clamp'
Output 11 OpenPlate 'Open plate'
Output 12 WarningLight 'Warning light'
Output 13 StartLight 'Start light'
Output 14 ResetLight 'Reset light'
Output 15 StopLight 'Stop light'

Counter Boxes 'Boxes on pallets'
Counter Pallets 'Finished pallets'
Word InRow 'Boxes in the row on the load belt'
Word RowRun 'Run of the load belt after the row [0.1 s]'
Word RowsOn 'Rows on the plate'
Word Layer 'Layers on the pallet'
Word PerLayer 'Boxes in one layer' -NoReset
Latch BoxSeen 'A box is passing the entry sensor'
Latch PusherLeft 'The pusher has left its end position'
Latch PalletSeen 'A pallet is passing the entry sensor'
Latch PalletIn 'The pallet has left the feeder'
Latch EmptyState 'State of Pallet loaded when it is empty'
Latch ClosedState 'State of Plate limit when it is closed'
Latch StepSeen 'The elevator has started its step'
Latch PlateMoved 'The plate has left its closed position'
Bit Loaded 'Pallet at the front end of the elevator'
Bit PlateOpen 'The plate is not closed'
Bit LayerBusy 'The plate is in use for a finished layer'
Timer PlateRest 4 'The plate has been closed for 4 s'

Show 'Boxes' Boxes
Show 'Pallets' Pallets
Show 'Rows on plate' RowsOn '9'
Show 'Layers on pallet' Layer '9'
Setting PerRow 'Boxes per row' 3 1 9 '9' -Main
Setting RowsPerLayer 'Rows per layer' 2 1 9 '9' -Main
Setting Layers 'Layers' 3 1 7 '9' -Main
Setting RowTime 'Row time [0.1 s]' 20 5 100 -Main -Note 'Run of the load belt after the last box of a row; the row must reach the end of the belt.'
Switch-Bit TurnBoxes 'TURN BOXES' $false 'Turns every box in front of the load belt.'
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

Machine Rows 'Boxes' @('0:~collecting a row', '1:row to the end of the belt', '2:~waiting for the plate', '3:pushing', '4:pusher back')
Machine Stack 'Stack' @('0:clearing the elevator', '1:~pallet onto the elevator', '2:up to the plate', '3:~waiting for a layer', '4:clamping', '5:plate opens', '6:layer onto the pallet',
    '7:one step down', '8:plate closes', '9:down', '10:pallet out', '11:pallet leaves')

# Two sensors can be wired either way, so the program stores their state in a known situation and compares with it.
Seq 'Plate closed for 4 s' 'Scene & !OpenPlate' 'PlateRest'
Seq 'Learn the closed state of the plate: 1' 'PlateRest & PlateLimit' '+ClosedState'
Seq 'Learn the closed state of the plate: 0' 'PlateRest & !PlateLimit' '-ClosedState'
Seq 'The plate is not closed' '(PlateLimit & !ClosedState | !PlateLimit & ClosedState)' 'PlateOpen'
Seq 'Pallet at the front end of the elevator' '(PalletSensor & !EmptyState | !PalletSensor & EmptyState)' 'Loaded'
Seq 'Boxes in one layer' 'On' 'PerLayer = PerRow * RowsPerLayer'
Seq 'The plate is in use for a finished layer' '(Stack4 | Stack5 | Stack6 | Stack7 | Stack8)' 'LayerBusy'

Seq 'A box is at the entry sensor' '!BoxFree' '+BoxSeen'
Seq 'A box has passed the entry sensor' 'BoxSeen & BoxFree & Rows0' 'InRow++; -BoxSeen'
Seq 'Run of the load belt after the row' 'Rows0' 'RowRun = 0'
Seq 'Run of the load belt after the row: count' 'Running & Rows1 & ^Tenth' 'RowRun++'
Seq 'The pusher is still in its end position' 'Rows2' '-PusherLeft'
Seq 'The pusher has left its end position' '!PusherLimit & (Rows3 | Rows4)' '+PusherLeft'
Go Rows 0 1 'InRow>=PerRow'
Go Rows 1 2 'RowRun>=RowTime'
Go Rows 2 3 'RowsOn<RowsPerLayer & !LayerBusy & !PlateOpen'
Go-After Rows 3 4 0.3 'PusherLimit & PusherLeft' '-PusherLeft'
Go-After Rows 4 0 0.2 'PusherLimit & PusherLeft' 'RowsOn++; InRow = 0'

Seq 'The feeder brings one pallet: at the sensor' 'Stack1 & !EntryFree' '+PalletSeen'
Seq 'The feeder brings one pallet: past the sensor' 'Stack1 & PalletSeen & EntryFree' '+PalletIn'
Seq 'The feeder brings one pallet: ready for the next one' 'Stack2' '-PalletSeen; -PalletIn'
Seq 'The elevator has not started its step' 'Stack6' '-StepSeen'
Seq 'The elevator has started its step' 'Stack7 & Moving' '+StepSeen'
Go-After Stack 0 1 8 '!Moving & ExitFree'
Seq 'Learn the empty state of the elevator: 1' 'Stack0T & PalletSensor' '+EmptyState'
Seq 'Learn the empty state of the elevator: 0' 'Stack0T & !PalletSensor' '-EmptyState'
Go-After Stack 1 2 0.2 'Loaded'
Go-After Stack 2 3 0.7 '!Moving'
Go Stack 3 4 'Layer<Layers & RowsOn>=RowsPerLayer'
Go Stack 3 9 'Layer>=Layers'
Go-After Stack 4 5 0.3 'Clamped'
# The plate limit may have the same state at both ends, so the program looks for a change and then waits for the end of the movement.
Seq 'The plate has not opened yet' 'Stack4' '-PlateMoved'
Seq 'The plate has left its closed position' 'Stack5 & PlateOpen' '+PlateMoved'
Go-After Stack 5 6 1.5 'PlateMoved'
Go-After Stack 6 7 0.5
Go-After Stack 7 8 0.5 'StepSeen & !Moving' 'Layer++; Boxes = Boxes + PerLayer'
Go-After Stack 8 3 1 '!PlateOpen' 'RowsOn = 0'
Go-After Stack 9 10 0.7 '!Moving'
Go Stack 10 11 '!ExitFree'
Go-After Stack 11 1 0.5 'ExitFree & !Loaded' 'Layer = 0; Pallets++'

Drive PalletFeeder 'Stack1 & !PalletIn' -Manual 'PALLET FEED'
Drive LoadPallet 'Stack0 & !Moving | Stack1 | Stack10 | Stack11' -Manual 'LOAD PALLET'
Drive ExitConveyor 'On' -Manual 'EXIT CONV.'
Drive ToLimit 'Stack0 | Stack2 | Stack9' -Manual 'TO LIMIT'
Drive ElevatorUp 'Stack2' -Manual 'ELEV. UP'
Drive ElevatorDown 'Stack0 | Stack7 & !StepSeen | Stack9' -Manual 'ELEV. DOWN' -ManualIf '!HmiElevatorUp'
# After the last box of a row the feeder only pushes it onto the belt; the next box stops at the sensor at the latest.
Drive BoxFeeder 'Rows0 | Rows1 & RowRun<4 & BoxFree' -Manual 'BOX FEEDER'
Drive LoadBelt 'Rows0 | Rows1' -Manual 'LOAD BELT'
Drive Turn 'Rows0 & TurnBoxes | Rows1 & TurnBoxes' -Hold -Manual 'TURN' -Latched
Drive Push 'Rows3' -Hold -Manual 'PUSH' -Latched
Drive Clamp 'Stack4 | Stack5' -Hold -Manual 'CLAMP' -Latched
Drive OpenPlate 'Stack5 | Stack6 | Stack7' -Hold -Manual 'OPEN PLATE' -Latched
Act 'Warning light flashes while the elevator moves' 'Moving & Second' 'WarningLight'

Describe 'Stacks boxes in layers on pallets.' @(
    'The boxes are counted into rows. A full row goes to the end of the load belt and is pushed onto the plate.'
    'When a layer is complete, it is clamped, the plate opens and the layer drops onto the pallet. Then the elevator goes one step down and the plate closes.'
    'New rows are collected at the same time as the pallet moves.'
    'A finished pallet goes down and leaves; the next pallet comes in.'
    'Boxes per row, rows per layer and layers are set on the HMI.'
    'The sensors `Pallet loaded` and `Plate limit` may be on or off in their rest state. The program learns this state after the start.'
) @(
    'First run after a scene restart: the sequence spends 8 s on clearing the elevator before the first pallet comes in.'
    'Adjust the row settings to the size of the boxes, and `Row time` so that the last box of a row reaches the end of the load belt.'
) @(
    'two pallets, each with two layers of two rows of three boxes'
    'both polarities of the sensors `Pallet loaded` and `Plate limit`'
    'STOP while the pusher moves, continuation with START'
    'E-STOP during the lift: START is refused until RESET'
    'manual mode'
)
