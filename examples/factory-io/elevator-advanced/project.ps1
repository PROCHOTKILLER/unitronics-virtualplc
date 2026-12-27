New-SceneProject -Scene 'Elevator (Advanced)' -File 'Elevator (Advanced).vlp' -Unit 'V-570' -IoConfiguration 'V200-18-E62B'

Input 0 ItemFree1 'At 1' '0 = item at the end of conveyor 1'
Input 1 ItemFree2 'At 2' '0 = item at the end of conveyor 2'
Input 2 ItemFree3 'At 3' '0 = item at the end of conveyor 3'
Input 3 BoxFree 'At elevator' '0 = box in front of the lift'
Input 4 PlatformEntry 'At entry' 'on the platform; the program learns which state means empty'
Input 5 PlatformExit 'At exit' 'on the platform; the program learns which state means empty'
Input 6 Low0 'At 0 (low)'
Input 7 High0 'At 0 (high)'
Input 8 Low1 'At 1 (low)'
Input 9 High1 'At 1 (high)'
Input 10 Low2 'At 2 (low)'
Input 11 High2 'At 2 (high)'
Input 12 Low3 'At 3 (low)'
Input 13 High3 'At 3 (high)'
Input 14 Start 'Start'
Input 15 Reset 'Reset'
Input 16 Stop 'Stop' 'normally closed'
Input 17 Estop 'Emergency stop' 'normally closed'
Input 18 Auto 'Auto'
Input 19 Scene 'FACTORY I/O (Running)'
Output 0 Conveyor0 'Conveyor 0' 'brings the boxes'
Output 1 Conveyor1 'Conveyor 1' 'items of floor 1'
Output 2 Conveyor2 'Conveyor 2' 'items of floor 2'
Output 3 Conveyor3 'Conveyor 3' 'items of floor 3'
Output 4 ExitConveyor 'Exit conveyor'
Output 5 Load 'Load' 'platform rollers forward: onto the lift and out of it to the exit'
Output 6 Unload 'Unload' 'platform rollers backward'
Output 7 LiftUp 'Up'
Output 8 LiftDown 'Down'
Output 9 LiftSlow 'Slow'
Output 10 WarningLight 'Warning light'
Output 11 StartLight 'Start light'
Output 12 ResetLight 'Reset light'
Output 13 StopLight 'Stop light'
Output 14 FloorLamp1 'Floor 1' 'lift at floor 1'
Output 15 FloorLamp2 'Floor 2' 'lift at floor 2'
Output 16 FloorLamp3 'Floor 3' 'lift at floor 3'
foreach ($n in 1..3) {
    $first = 14 + 3 * $n
    Output $first "Green$n" "Green $n" 'an item waits'
    Output ($first + 1) "Yellow$n" "Yellow $n" 'the lift goes to this floor or takes an item there'
    Output ($first + 2) "Red$n" "Red $n" 'alarm'
}
AnalogOut 0 Display 'Display' 'items in the box' -Integer

Counter Items 'Collected items'
Counter Boxes 'Finished boxes'
Word InBox 'Items in the box'
Word LiftPos 'Lift: position (10 = one floor)' 35
Word LiftFloor 'Lift: wanted floor'
Word LiftGoal 'Lift: wanted position' -NoReset
Word LiftNext 'Lift: floor that is checked next' 1
Word Tenths 'Time of the short steps [0.1 s]'
Bit LiftThere 'Lift: at the wanted floor'
Bit LiftNear 'Lift: close to the wanted floor'
Bit LiftMove 'Lift: on its way'
Bit LiftNextOk 'Lift: an item waits on the checked floor'
Bit Fed 'The item has left the conveyor of the floor'
Bit Done 'The box is full or is sent away'
Bit EntryOn 'Platform: box at the entry side'
Bit ExitOn 'Platform: box at the exit side'
Latch EntryRest 'Platform entry sensor: state when empty'
Latch ExitRest 'Platform exit sensor: state when empty'
Latch BoxSeen 'A box is passing the sensor in front of the lift'
Latch BoxIn 'The box has left the entry conveyor'
Latch SendReq 'The box is sent away before it is full'
Timer NotFed 4 'The item does not leave the conveyor'

Show 'Items' Items
Show 'Boxes' Boxes
Show 'Items in the box' InBox '99'
Show 'Lift: next floor' LiftFloor '9'
Command SendBox 'SEND BOX' 'HMI: send the box away before it is full'
Setting PerBox 'Items per box' 5 1 20 '99' -Main
Setting FallTime 'Fall time [0.1 s]' 20 5 100 -Note 'From the end of the conveyor over the chute into the box.'
Setting BackTime 'Box back [0.1 s]' 1 1 50 -Note 'Moves the box back from the exit side of the platform until it stands under the chutes.'
Setting StepLimit 'Step limit [s]' 30 20 240 '999' 'Longest time of one step before the alarm.'

Machine Lift 'Lift' @('0:to floor 0', '1:~clearing the platform', '2:~waiting for a box', '3:box under the chutes', '4:~waiting for an item', '5:to the floor',
    '6:item from the conveyor', '7:item falls into the box', '8:down with the box', '9:box to the exit', '10:back to floor 0')

# Position of the lift: 10 per floor. Only the low sensor = just below the floor, only the high one = just above, both = level.
# The sensors of floors 0 and 1 are close together, so the level positions are written last.
# After a reset the value is 35 (above everything), so the lift first goes down until it finds a floor.
Sig 'Lift: no floor found on the way down, so look for it above' 'Lift0 & LiftTime==14' 'LiftPos = -5'
foreach ($n in 0..3) {
    Sig "Lift: just below floor $n" "Low$n & !High$n" "LiftPos = $(10 * $n - 5)"
    Sig "Lift: just above floor $n" "High$n & !Low$n" "LiftPos = $(10 * $n + 5)"
}
foreach ($n in 0..3) { Sig "Lift: level with floor $n" "Low$n & High$n" "LiftPos = $(10 * $n)" }
Sig 'Lift: wanted position' 'On' 'LiftGoal = LiftFloor * 10'
Sig 'Lift: at the wanted floor' 'LiftPos==LiftGoal' 'LiftThere'
Sig 'Lift: a sensor of the wanted floor sees the platform' "($((0..3 | ForEach-Object { "LiftFloor==$_ & Low$_ | LiftFloor==$_ & High$_" }) -join ' | '))" 'LiftNear'
foreach ($s in 'Entry', 'Exit') { Sig "Platform: $($s.ToLower()) sensor differs from its state when empty" "(Platform$s & !${s}Rest | !Platform$s & ${s}Rest)" "${s}On" }

Seq 'Time of the short steps: start' '(Lift2 | Lift6)' 'Tenths = 0'
Seq 'Time of the short steps' 'Running & (Lift3 | Lift7) & ^Tenth' 'Tenths++'
Seq 'An item waits on the checked floor' '(LiftNext==1 & !ItemFree1 | LiftNext==2 & !ItemFree2 | LiftNext==3 & !ItemFree3)' 'LiftNextOk'
Seq 'The item has left the conveyor of the floor' '(LiftFloor==1 & ItemFree1 | LiftFloor==2 & ItemFree2 | LiftFloor==3 & ItemFree3)' 'Fed'
Seq 'SEND BOX: only for a box with items' '^SendBox & InBox>0' '+SendReq'
Seq 'The box is full or is sent away' '(InBox>=PerBox | SendReq)' 'Done'
Seq 'A box is passing the sensor in front of the lift' 'Lift2 & !BoxFree' '+BoxSeen'
Seq 'The box has left the entry conveyor' 'Lift2 & BoxSeen & BoxFree' '+BoxIn'
Seq 'The entry conveyor may bring the next box' '(Lift0 | Lift4)' '-BoxSeen; -BoxIn'

Go-After Lift 0 1 0.3 'LiftThere'
Go-After Lift 1 2 8
foreach ($s in 'Entry', 'Exit') {
    Seq "Learn the empty state of the $($s.ToLower()) sensor: 1" "Lift1T & Platform$s" "+${s}Rest"
    Seq "Learn the empty state of the $($s.ToLower()) sensor: 0" "Lift1T & !Platform$s" "-${s}Rest"
}
Go Lift 2 3 'ExitOn'
Go Lift 3 4 'Tenths>=BackTime'
Go Lift 4 5 'LiftNextOk & !Done' 'LiftFloor = LiftNext'
Go Lift 4 8 'Done' 'LiftFloor = 0'
Seq 'Lift: check the next floor' 'Lift4End & !LiftNextOk & !Done' 'LiftNext++'
Go-After Lift 5 6 0.3 'LiftThere'
Go-After Lift 6 7 0.1 'Fed'
Go Lift 7 4 'Tenths>=FallTime' 'InBox++; Items++; LiftNext++'
Seq 'Lift: after the last floor the first one' 'LiftNext>=4' 'LiftNext = 1'
Go-After Lift 8 9 0.3 'LiftThere'
Go-After Lift 9 2 0.5 '!EntryOn & !ExitOn' 'InBox = 0; -SendReq; Boxes++'
Go-After Lift 10 2 0.3 'LiftThere'

# In manual mode the lift may be moved away from its floor, so a step that needs the floor first goes back there.
Seq 'Manual mode: the lift returns to floor 0' 'Manual & Lift2' 'Lift = 10'
Seq 'Manual mode: the lift returns to its floor' 'Manual & Lift6' 'Lift = 5'
Seq 'Manual mode: the lift returns to floor 0 with the box' 'Manual & Lift9' 'Lift = 8'

Seq 'Lift: on its way' '(Lift0 | Lift5 | Lift8 | Lift10) & !LiftThere' 'LiftMove'

Sig 'The item does not leave the conveyor' 'Running & Lift6' 'NotFed'
Alarm ItemStuck 'ITEM STAYS ON THE BELT' 'NotFed'

Drive Conveyor0 'BoxFree | Lift2 & !BoxIn' -Manual 'CONVEYOR 0'
foreach ($n in 1..3) { Drive "Conveyor$n" "ItemFree$n | Lift6 & LiftFloor==$n" -Manual "CONVEYOR $n" }
Drive ExitConveyor 'On' -Manual 'EXIT CONV.'
Drive Load 'Lift1 | Lift2 & !ExitOn | Lift9' -Manual 'LOAD'
Drive Unload 'Lift3' -Manual 'UNLOAD' -ManualIf '!HmiLoad'
Drive LiftUp 'LiftMove & LiftPos<LiftGoal' -Manual 'LIFT UP'
Drive LiftDown 'LiftMove & LiftPos>LiftGoal' -Manual 'LIFT DOWN' -ManualIf '!HmiLiftUp'
Drive LiftSlow 'LiftMove & LiftNear' -Manual 'LIFT SLOW'
Act 'Warning light flashes while the lift moves' '(LiftUp | LiftDown) & Second' 'WarningLight'
foreach ($n in 1..3) {
    Act "The lift is at floor $n" "LiftPos==$(10 * $n)" "FloorLamp$n"
    Act "Floor ${n}: green = an item waits" "!ItemFree$n" "Green$n"
    Act "Floor ${n}: yellow = the lift comes or takes an item" "LiftFloor==$n & (Lift5 | Lift6 | Lift7)" "Yellow$n"
    Act "Floor ${n}: red = alarm" 'Fault' "Red$n"
}
Act 'Items in the box on the display of the panel' 'On' 'Display = InBox'

Describe 'A lift carries a box to three floors and collects items that arrive in random order.' @(
    'The lift takes an empty box at floor 0 and goes to a floor where an item waits. The floors are served in turn.'
    'The conveyor of the floor feeds one item. It slides over the chute into the box.'
    'A full box goes down to floor 0 and leaves to the exit. `SEND BOX` on the HMI sends a box away before it is full.'
    'The lift knows its height from two sensors per floor: only the low one = just below, only the high one = just above, both = level.'
    'Near the wanted floor it goes slowly. It stops when both sensors see the platform.'
    'The two sensors on the platform may be on or off in their rest state. The program learns this state after the start.'
) @(
    '`Box back`: the box stops at the exit side of the platform. If the items miss it, raise this value until the box stands under the chutes.'
    '`Fall time`: the item must lie in the box before the lift moves. The default is an estimate.'
    'After a scene restart the program spends 8 s on clearing the platform before the first box comes in.'
) @(
    'boxes with three items from all floors, both starting positions of the lift (between the floors)'
    'both polarities of the platform sensors'
    'STOP while the lift moves with a box, continuation with START'
    'E-STOP while the lift moves: START is refused until RESET'
    'a box sent away before it is full'
    'manual mode, the lift moved away by hand, continuation in automatic mode'
)
