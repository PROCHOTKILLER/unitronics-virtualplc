New-SceneProject -Scene 'Automated Warehouse' -File 'Automated Warehouse.vlp' -DriverScale 1 -KeepOnRestart

Input 0 AtEntry 'At Entry' '0 = pallet'
Input 1 AtLoad 'At Load' '0 = pallet in front of the crane'
Input 2 AtLeft 'At Left' 'forks fully out to the conveyors in front'
Input 3 AtMiddle 'At Middle' 'forks in'
Input 4 AtRight 'At Right' 'forks fully out to the rack'
Input 5 AtUnload 'At Unload' '0 = pallet'
Input 6 AtExit 'At Exit' '0 = pallet'
Input 7 MovingX 'Moving X'
Input 8 MovingZ 'Moving Z' 'also on while the lift of the platform moves'
Input 9 Start 'Start'
Input 10 Reset 'Reset'
Input 11 Stop 'Stop' 'normally closed'
Input 12 Estop 'Emergency stop' 'normally closed'
Input 13 Auto 'Auto'
Input 14 Scene 'FACTORY I/O (Running)'
Output 0 EntryConveyor 'Entry Conveyor'
Output 1 LoadConveyor 'Load Conveyor'
Output 2 ForksLeft 'Forks Left' 'without a signal the forks return to the middle'
Output 3 ForksRight 'Forks Right' 'without a signal the forks return to the middle'
Output 4 Lift 'Lift'
Output 5 UnloadConveyor 'Unload Conveyor'
Output 6 ExitConveyor 'Exit Conveyor'
Output 7 StartLight 'Start light'
Output 8 ResetLight 'Reset light'
Output 9 StopLight 'Stop light'
AnalogOut 0 Target 'Target Position' '1-54 = cell, 55 = rest position at the conveyors, 0 = stop' -Integer

CellMap 54 9

Counter Stored 'Stored pallets'
Counter Delivered 'Delivered pallets'
Word Occupied 'Pallets in the rack'
Word Cell 'Cell of the current cycle'
Word StoreCell 'Next cell for storing' 1
Word FetchCell 'Next cell for retrieving' 1
Word OrderTo 'Cell of the order from the HMI'
foreach ($name in 'Store', 'Fetch', 'Order') {
    foreach ($g in 1..6) { Bit "$name$g" "$name cell: occupied and in level $g" }
    Bit "${name}Used" "$name cell: occupied"
}
Bit WantOrder 'Next cycle: retrieve the ordered cell'
Bit WantFetch 'Next cycle: retrieve the oldest pallet'
Bit WantStore 'Next cycle: store the pallet at Load'
Bit ExitFree 'The exit conveyors are free'
Latch CellStored 'Map: the pallet is in the cell'
Latch CellTaken 'Map: the pallet has left the cell'
Latch Loaded 'A pallet is on the platform'
Latch Exiting 'Exit conveyors carry a pallet away'
Latch ExitSeen 'The pallet has reached the end of the exit'
Latch Ordered 'An order from the HMI waits'
Latch OrderEmpty 'The ordered cell is empty'
Latch ManGo 'Manual: the crane goes to the entered position'
Timer LoadSettled 0.5 'The pallet at Load stands still'
Timer ExitGone 1 'The pallet has left the exit'
Timer ExitTime 40 'Longest time of a pallet on the exit conveyors'
Timer BadTravel 0.2 'The crane moves with the forks out'

Show 'Pallets in rack' Occupied '99'
Show 'Crane: step' Crane '99'
Show 'Stored' Stored
Show 'Crane: cell' Cell '99'
Show 'Delivered' Delivered
Setting StockLimit 'Stock limit' 10 1 54 '99' 'From this number of pallets on, each new pallet is preceded by the retrieval of the oldest one.' -Main
Switch-Bit Intake 'INTAKE' $true 'Stores arriving pallets. When it is off, the rack is emptied.'
Switch-Bit Outgoing 'OUTPUT' $true 'Allows retrieval.'
Command Abort 'ABORT CYCLE' 'HMI: abort the cycle while stopped'
Lamp Loaded 'PLATFORM EMPTY' 'PALLET ON PLATFORM'
On-MapScreen {
    Setting OrderCell 'Cell to retrieve' 1 1 54 '99' 'For the button RETRIEVE on the map screen.' -Main
    Command Retrieve 'RETRIEVE' 'HMI: retrieve the entered cell'
    Lamp Ordered 'NO ORDER' 'ORDER ACTIVE'
    Lamp OrderEmpty '-' 'THIS CELL IS EMPTY' 'Red'
}
Setting StepLimit 'Step limit [s]' 30 15 240 '999' 'Longest time of one step before the alarm.'
Setting ManCell 'Manual: position' 55 0 55 '99' 'For the button GO TO on the Manual screen: 1-54 = cell, 55 = rest position.'

Machine Crane 'Crane' @('0:~waiting at rest', '10:to Load', '11:forks out to Load', '12:lift up with the pallet', '13:forks in', '14:to the cell',
    '15:forks out into the cell', '16:lift down', '17:forks in', '30:to the cell', '31:forks out into the cell', '32:lift up with the pallet', '33:forks in',
    '34:~to rest and waiting for a free exit', '35:forks out to Unload', '36:lift down', '37:forks in')

# Three pointers are compared with the map: the next cell for storing, the next one for retrieving and the ordered one.
foreach ($name in 'Store', 'Fetch', 'Order') {
    $word = if ($name -eq 'Order') { 'OrderTo' } else { "${name}Cell" }
    foreach ($g in 1..6) {
        Sig "$name cell: occupied and in level $g" "($((1..9 | ForEach-Object { $n = 9 * ($g - 1) + $_; "$word==$n & Cell$n" }) -join ' | '))" "$name$g"
    }
    Sig "$name cell: occupied" "($((1..6 | ForEach-Object { "$name$_" }) -join ' | '))" "${name}Used"
}
Sig 'The pallet at Load stands still' '!AtLoad' 'LoadSettled'
Sig 'The exit conveyors are free' 'AtUnload & AtExit & !Exiting' 'ExitFree'
Sig 'The crane moves with the forks out' 'MovingX & !AtMiddle' 'BadTravel'
Sig 'Longest time of a pallet on the exit conveyors' 'Running & Exiting' 'ExitTime'

Alarm ForksOut 'TRAVEL WITH FORKS OUT' 'BadTravel'
Alm 'Acknowledging the exit alarm ends the transport; it starts again when a pallet still stands there' '^ResetReq & ExitLate' '-Exiting; -ExitSeen'
Alarm ExitLate 'NO PALLET AT EXIT' 'ExitTime'

# Pointers move by one cell per scan until they stand on a free or on an occupied cell.
Seq 'Store pointer: the cell is occupied, try the next one' 'StoreUsed & Occupied<54' 'StoreCell++'
Seq 'Store pointer: valid range' '(StoreCell<1 | StoreCell>54)' 'StoreCell = 1'
Seq 'Retrieve pointer: the cell is empty, try the next one' '!FetchUsed & Occupied>0' 'FetchCell++'
Seq 'Retrieve pointer: valid range' '(FetchCell<1 | FetchCell>54)' 'FetchCell = 1'

# The kind of the next cycle; only one of the three bits is on.
Seq 'Next cycle: retrieve the ordered cell' 'Ordered & OrderUsed & Outgoing' 'WantOrder'
Seq 'Next cycle: retrieve the oldest pallet' '!WantOrder & Outgoing & FetchUsed & (!Intake | Occupied>=StockLimit | Occupied>=54)' 'WantFetch'
Seq 'Next cycle: store the pallet at Load' '!WantOrder & !WantFetch & Intake & LoadSettled & !StoreUsed & Occupied<54' 'WantStore'

Go Crane 0 10 'WantStore' 'Cell = StoreCell'
Go Crane 0 30 'WantOrder' 'Cell = OrderTo; -Ordered'
Go Crane 0 30 'WantFetch' 'Cell = FetchCell'
$still = '!MovingX & !MovingZ'
Go-After Crane 10 11 0.8 "$still & AtMiddle"
Go Crane 11 12 'AtLeft'
Go-After Crane 12 13 0.8 $still '+Loaded'
Go Crane 13 14 'AtMiddle'
Go-After Crane 14 15 0.8 "$still & AtMiddle"
Go Crane 15 16 'AtRight'
Go-After Crane 16 17 0.8 $still '-Loaded'
Go Crane 17 0 'AtMiddle' '+CellStored; Stored++; Occupied++'
Go-After Crane 30 31 0.8 "$still & AtMiddle"
Go Crane 31 32 'AtRight'
Go-After Crane 32 33 0.8 $still '+Loaded'
Go Crane 33 34 'AtMiddle' '+CellTaken; Occupied--'
Go-After Crane 34 35 0.8 "$still & AtMiddle & ExitFree"
Go Crane 35 36 'AtRight'
Go-After Crane 36 37 0.8 $still '-Loaded'
Go Crane 37 0 'AtMiddle' '+Exiting'
Seq 'ABORT CYCLE: only while stopped; take the pallet off the platform by hand' '^Abort & !Running' 'Crane = 0; -Loaded'

Seq 'Order: the cell is empty' 'Ordered & !OrderUsed' '-Ordered; +OrderEmpty'
Seq 'Order from the HMI' '^Retrieve' 'OrderTo = OrderCell; +Ordered; -OrderEmpty'
Seq 'RESET clears the message about the empty cell' '^ResetReq' '-OrderEmpty'

Seq 'Exit: a pallet that stands there without a transport is carried away' 'Running & (!AtUnload | !AtExit) & !Crane35 & !Crane36 & !Crane37' '+Exiting'
Seq 'Exit: the pallet has reached the end' 'Exiting & !AtExit' '+ExitSeen'
Seq 'Exit: the pallet has left the end' 'Running & Exiting & ExitSeen & AtExit' 'ExitGone'
Seq 'Exit: transport finished' 'ExitGone' '-Exiting; -ExitSeen; Delivered++'

Drive EntryConveyor 'Intake & AtLoad & !Crane11 & !Crane12 & !Crane13' -Manual 'ENTRY CONV.'
Drive LoadConveyor 'Intake & AtLoad & !Crane11 & !Crane12 & !Crane13' -Manual 'LOAD CONV.' -ManualIf 'AtLoad & AtMiddle'
Drive ForksLeft 'Crane11 | Crane12' -Hold -Manual 'FORKS LEFT' -ManualIf '!ForksRight & !MovingX'
Drive ForksRight 'Crane15 | Crane16 | Crane31 | Crane32 | Crane35 | Crane36' -Hold -Manual 'FORKS RIGHT' -ManualIf '!ForksLeft & !MovingX'
Drive Lift 'Crane12 | Crane13 | Crane14 | Crane15 | Crane32 | Crane33 | Crane34 | Crane35' -Hold -Manual 'LIFT UP' -Latched
Drive UnloadConveyor 'Exiting' -Manual 'UNLOAD C.' -ManualIf 'AtMiddle'
Drive ExitConveyor 'Exiting' -Manual 'EXIT CONV.'

Command GoTo 'GO TO' 'HMI manual: crane to the entered position' -OnManual
Act 'Manual: GO TO starts the crane' 'Manual & ^GoTo & AtMiddle' '+ManGo'
Act 'Manual: the crane stops when the mode changes' '!Manual' '-ManGo'
Act 'Target: rest position at the conveyors' 'On' 'Target = 55'
Act 'Target: cell of the cycle' '(Crane14 | Crane15 | Crane16 | Crane17 | Crane30 | Crane31 | Crane32 | Crane33)' 'Target = Cell'
Act 'Target: stop while the operation is paused' '!Running' 'Target = 0'
Act 'Target: position entered for manual mode' 'Manual & ManGo' 'Target = ManCell'
Act 'Target: the crane never moves with the forks out' '!AtMiddle' 'Target = 0'

foreach ($n in 1..54) {
    Map "Cell ${n}: pallet stored" "CellStored & Cell==$n" "+Cell$n"
    Map "Cell ${n}: pallet taken" "CellTaken & Cell==$n" "-Cell$n"
}
Map 'The map is up to date' 'On' '-CellStored; -CellTaken'

Describe 'A stacker crane stores pallets in a rack with 54 cells and retrieves them, with a map of the occupied cells.' @(
    'A pallet that stands at Load is stored in the next free cell.'
    'When the rack holds as many pallets as the stock limit, the oldest pallet is retrieved before the next one is stored. With `INTAKE` off the rack is emptied.'
    'The Map screen shows the rack. `RETRIEVE` fetches the pallet of the entered cell; an empty cell is refused.'
    'A retrieved pallet waits on the crane until the exit is free. The exit conveyors run until the pallet has left.'
    'The crane gets the target 0 (stop) in a pause and always when the forks are not in the middle. The forks and the lift keep their position in a pause.'
    '`ABORT CYCLE` works while stopped and ends the cycle of the crane. Take the pallet off the platform first.'
) @(
    'The map only knows what the program itself has stored. Pallets moved by hand, or removed by Edit mode, are not noticed.'
    'The travel through all 54 cells takes several minutes. Raise the time scale of Factory I/O to see the full rack sooner.'
) @(
    'storing, retrieving the oldest pallet at the stock limit, order from the map screen, order of an empty cell'
    'STOP while the crane carries a pallet, E-STOP: START is refused until RESET'
    'a jam of the forks with the step time alarm, ABORT CYCLE'
    'restart of the scene connection with a pallet on the crane: the cycle and the map are kept'
    'manual mode: forks, lift and travel to a cell'
    'RESET held for 3 s empties the map'
    'full rack: no more pallets are taken; a jam of the exit gives the alarm'
)
