New-SceneProject -Scene 'Elevator (Basic)' -File 'Elevator (Basic).vlp' -Unit 'V-570' -IoConfiguration 'V200-18-E62B'

Input 0 EntryFree 'At entry' '0 = pallet at the sensor'
Input 1 LeftEntry 'At entry left' 'on the platform; the program learns which state means empty'
Input 2 LeftExit 'At exit left' 'on the platform; the program learns which state means empty'
Input 3 InFree0 'At entry 0' '0 = pallet at the sensor'
Input 4 OutFree0 'At exit 0' '0 = pallet at the sensor'
Input 5 RightEntry 'At entry right' 'on the platform; the program learns which state means empty'
Input 6 RightExit 'At exit right' 'on the platform; the program learns which state means empty'
Input 7 ExitFree 'At exit' '0 = pallet at the sensor'
Input 8 InFree1 'At entry 1' '0 = pallet at the sensor'
Input 9 OutFree1 'At exit 1' '0 = pallet at the sensor'
Input 10 InFree2 'At entry 2' '0 = pallet at the sensor'
Input 11 OutFree2 'At exit 2' '0 = pallet at the sensor'
Input 12 LeftLow0 'At left low 0'
Input 13 LeftHigh0 'At left high 0'
Input 14 LeftLow1 'At left low 1'
Input 15 LeftHigh1 'At left high 1'
Input 16 LeftLow2 'At left low 2'
Input 17 LeftHigh2 'At left high 2'
Input 18 RightLow0 'At right low 0'
Input 19 RightHigh0 'At right high 0'
Input 20 RightLow1 'At right low 1'
Input 21 RightHigh1 'At right high 1'
Input 22 RightLow2 'At right low 2'
Input 23 RightHigh2 'At right high 2'
Input 24 Start 'Start'
Input 25 Reset 'Reset'
Input 26 Stop 'Stop' 'normally closed'
Input 27 Estop 'Emergency stop' 'normally closed'
Input 28 Auto 'Auto'
Input 29 Scene 'FACTORY I/O (Running)'
Output 0 EntryConveyor 'Entry conveyor'
Output 1 LeftUnload 'Unload left' 'reverse; only in manual mode'
Output 2 LeftLoad 'Load left' 'forward: onto the lift and out of it to the floor'
Output 3 Conveyor0 'Conveyor 0'
Output 4 RightUnload 'Unload right' 'reverse; only in manual mode'
Output 5 RightLoad 'Load right' 'forward: onto the lift and out of it to the exit'
Output 6 ExitConveyor 'Exit conveyor'
Output 7 LeftUp 'Left up'
Output 8 LeftSlow 'Left slow'
Output 9 LeftDown 'Left down'
Output 10 RightUp 'Right up'
Output 11 RightSlow 'Right slow'
Output 12 RightDown 'Right down'
Output 13 Conveyor1 'Conveyor 1'
Output 14 Conveyor2 'Conveyor 2'
Output 15 LeftWarning 'Left warning'
Output 16 RightWarning 'Right warning'
Output 17 Green0 'Green 0'
Output 18 Yellow0 'Yellow 0'
Output 19 Red0 'Red 0'
Output 20 Green1 'B green'
Output 21 Yellow1 'B yellow'
Output 22 Red1 'B red'
Output 23 Green2 'C green'
Output 24 Yellow2 'C yellow'
Output 25 Red2 'C red'
Output 26 StartLight 'Start light'
Output 27 ResetLight 'Reset light'
Output 28 StopLight 'Stop light'

Counter Pallets 'Pallets at the exit'
Show 'Pallets' Pallets
foreach ($n in 0..2) { Switch-Bit "Use$n" "USE FLOOR $n" $true "The left lift sends pallets to floor $n." }

foreach ($l in 'Left', 'Right') {
    Word "${l}Pos" "$l lift: position (10 = one floor)" 25
    Word "${l}Floor" "$l lift: wanted floor"
    Word "${l}Goal" "$l lift: wanted position" -NoReset
    Word "${l}Next" "$l lift: floor that is checked next"
    Bit "${l}There" "$l lift: at the wanted floor"
    Bit "${l}Near" "$l lift: close to the wanted floor"
    Bit "${l}Move" "$l lift: on its way"
    Bit "${l}NextOk" "$l lift: the checked floor can be used"
    Latch "${l}EntryRest" "$l platform entry sensor: state when empty"
    Latch "${l}ExitRest" "$l platform exit sensor: state when empty"
    Bit "${l}EntryOn" "$l platform: pallet at the entry side"
    Bit "${l}ExitOn" "$l platform: pallet at the exit side"
}
foreach ($n in 0..2) {
    Latch "Floor$n" "Floor $n has a pallet"
    Bit "Free$n" "Floor $n can take a pallet"
    Bit "Wait$n" "A pallet waits at the end of floor $n"
    Lamp "Floor$n" "FLOOR ${n}: EMPTY" "FLOOR ${n}: PALLET"
}
Bit LeftClear 'The pallet has left the entry sensor of the floor'
Latch EntrySeen 'A pallet is passing the entry sensor'
Latch LeftIn 'The pallet has left the entry conveyor'
Show 'Left lift floor' LeftFloor '9'
Show 'Right lift floor' RightFloor '9'
Setting StepLimit 'Step limit [s]' 30 15 240 '999' 'Longest time of one step before the alarm.'

Machine Left 'Left lift' @('0:to floor 0', '1:~clearing the platform', '2:~waiting for a pallet', '3:~waiting for a free floor', '4:to the floor', '5:pallet to the floor', '6:back to floor 0')
Machine Right 'Right lift' @('0:to floor 0', '1:~clearing the platform', '2:~waiting for a pallet', '3:to the floor', '4:pallet onto the platform', '5:down to floor 0', '6:pallet to the exit')

# Position of a lift: 10 per floor. Only the low sensor = just below the floor, only the high one = just above, both = level.
# After a reset the value is 25 (above everything), so the lift first goes down until it finds a floor.
foreach ($l in 'Left', 'Right') {
    Sig "$l lift: no floor found on the way down, so look for it above" "${l}0 & ${l}Time==12" "${l}Pos = -5"
    foreach ($n in 0..2) {
        Sig "$l lift: just below floor $n" "${l}Low$n & !${l}High$n" "${l}Pos = $(10 * $n - 5)"
        Sig "$l lift: just above floor $n" "${l}High$n & !${l}Low$n" "${l}Pos = $(10 * $n + 5)"
        Sig "$l lift: level with floor $n" "${l}Low$n & ${l}High$n" "${l}Pos = $(10 * $n)"
    }
    Sig "$l lift: wanted position" 'On' "${l}Goal = ${l}Floor * 10"
    Sig "$l lift: at the wanted floor" "${l}Pos==${l}Goal" "${l}There"
    Sig "$l lift: a sensor of the wanted floor sees the platform" "($((0..2 | ForEach-Object { "${l}Floor==$_ & ${l}Low$_ | ${l}Floor==$_ & ${l}High$_" }) -join ' | '))" "${l}Near"
    foreach ($s in 'Entry', 'Exit') { Sig "$l platform: $($s.ToLower()) sensor differs from its state when empty" "(${l}$s & !${l}${s}Rest | !${l}$s & ${l}${s}Rest)" "${l}${s}On" }
}

foreach ($n in 0..2) {
    Seq "Floor ${n}: the left lift brings a pallet" "Left5 & LeftFloor==$n" "+Floor$n"
    Seq "Floor ${n}: a pallet was already there at the start" "(Left0 | Left1) & !OutFree$n & !Right4" "+Floor$n"
    Seq "Floor $n can take a pallet" "Use$n & !Floor$n & InFree$n" "Free$n"
    Seq "A pallet waits at the end of floor $n" "Floor$n & !OutFree$n" "Wait$n"
}

# Left lift: from the entry to a free floor, the floors in turn.
Seq 'The pallet has left the entry sensor of the floor' '(LeftFloor==0 & InFree0 | LeftFloor==1 & InFree1 | LeftFloor==2 & InFree2)' 'LeftClear'
Seq 'Left lift: the checked floor is free' '(LeftNext==0 & Free0 | LeftNext==1 & Free1 | LeftNext==2 & Free2)' 'LeftNextOk'
Seq 'A pallet is passing the entry sensor' 'Left2 & !EntryFree' '+EntrySeen'
Seq 'The pallet has left the entry conveyor' 'Left2 & EntrySeen & EntryFree' '+LeftIn'
Seq 'The entry conveyor may bring the next pallet' 'Left3' '-EntrySeen; -LeftIn'
Go-After Left 0 1 0.3 'LeftThere'
Go-After Left 1 2 10 'InFree0 & OutFree0'
foreach ($s in 'Entry', 'Exit') {
    Seq "Learn the empty state of the left $($s.ToLower()) sensor: 1" "Left1T & Left$s" "+Left${s}Rest"
    Seq "Learn the empty state of the left $($s.ToLower()) sensor: 0" "Left1T & !Left$s" "-Left${s}Rest"
}
Go Left 2 3 'LeftExitOn'
Go Left 3 4 'LeftNextOk' 'LeftFloor = LeftNext'
Seq 'Left lift: check the next floor' 'Left3End & !LeftNextOk' 'LeftNext++'
Go-After Left 4 5 0.3 'LeftThere'
Go-After Left 5 6 0.5 '!LeftEntryOn & !LeftExitOn & LeftClear' 'LeftFloor = 0; LeftNext++'
Seq 'Left lift: after the last floor the first one' 'LeftNext>=3' 'LeftNext = 0'
Go-After Left 6 2 0.3 'LeftThere'

# Right lift: from the floors, in turn, to the exit.
Seq 'Right lift: a pallet waits on the checked floor' '(RightNext==0 & Wait0 | RightNext==1 & Wait1 | RightNext==2 & Wait2)' 'RightNextOk'
Go-After Right 0 1 0.3 'RightThere'
Go-After Right 1 2 6 'ExitFree'
foreach ($s in 'Entry', 'Exit') {
    Seq "Learn the empty state of the right $($s.ToLower()) sensor: 1" "Right1T & Right$s" "+Right${s}Rest"
    Seq "Learn the empty state of the right $($s.ToLower()) sensor: 0" "Right1T & !Right$s" "-Right${s}Rest"
}
Go Right 2 3 'RightNextOk' 'RightFloor = RightNext'
Seq 'Right lift: check the next floor' 'Right2End & !RightNextOk' 'RightNext++'
Go-After Right 3 4 0.3 'RightThere'
Add-StepEnd Right 4
foreach ($n in 0..2) { Seq "Floor $n is empty again" "Right4End & RightExitOn & RightFloor==$n" "-Floor$n" }
Go Right 4 5 'RightExitOn' 'RightFloor = 0; RightNext++'
Seq 'Right lift: after the last floor the first one' 'RightNext>=3' 'RightNext = 0'
Go-After Right 5 6 0.3 'RightThere'
Go-After Right 6 2 0.5 '!RightEntryOn & !RightExitOn' 'Pallets++'

# In manual mode a lift may be moved away from its floor, so a step that needs the floor first goes back there.
Seq 'Manual mode: the left lift returns to floor 0' 'Manual & Left2' 'Left = 6'
Seq 'Manual mode: the left lift returns to its floor' 'Manual & Left5' 'Left = 4'
Seq 'Manual mode: the right lift returns to its floor' 'Manual & Right4' 'Right = 3'
Seq 'Manual mode: the right lift returns to floor 0' 'Manual & Right6' 'Right = 5'

Seq 'Left lift: on its way' '(Left0 | Left4 | Left6) & !LeftThere' 'LeftMove'
Seq 'Right lift: on its way' '(Right0 | Right3 | Right5) & !RightThere' 'RightMove'

Drive EntryConveyor 'EntryFree | Left2 & !LeftIn' -Manual 'ENTRY CONV.'
Drive LeftLoad 'Left1 | Left2 & !LeftExitOn | Left5' -Manual 'LEFT LOAD'
Drive LeftUnload '' -Manual 'LEFT UNLOAD' -ManualIf '!HmiLeftLoad'
foreach ($l in 'Left', 'Right') {
    if ($l -eq 'Right') {
        Drive RightLoad 'Right1 | Right4 & !RightExitOn | Right6' -Manual 'RIGHT LOAD'
        Drive RightUnload '' -Manual 'RIGHT UNLOAD' -ManualIf '!HmiRightLoad'
    }
    $text = $l.ToUpper()
    Drive "${l}Up" "${l}Move & ${l}Pos<${l}Goal" -Manual "$text UP"
    Drive "${l}Down" "${l}Move & ${l}Pos>${l}Goal" -Manual "$text DOWN" -ManualIf "!Hmi${l}Up"
    Drive "${l}Slow" "${l}Move & ${l}Near" -Manual "$text SLOW"
    Act "$l warning light flashes while the lift moves" "(${l}Up | ${l}Down) & Second" "${l}Warning"
}
foreach ($n in 0..2) {
    Drive "Conveyor$n" "Floor$n & OutFree$n | Left0 & OutFree$n | Left1 & OutFree$n | Right4 & RightFloor==$n" -Manual "CONVEYOR $n"
    Act "Floor ${n}: green = free" "Running & Free$n" "Green$n"
    Act "Floor ${n}: yellow = pallet" "Floor$n" "Yellow$n"
    Act "Floor ${n}: red = not used or alarm" "(!Use$n | Fault)" "Red$n"
}
Drive ExitConveyor 'On' -Manual 'EXIT CONV.'

Describe 'Two lifts carry pallets over three floors: the left one up, the right one down to the exit.' @(
    'The left lift takes a pallet from the entry and brings it to the next free floor. Each floor holds one pallet.'
    'The right lift takes the pallets from the floors in turn and brings them to the exit. Both lifts work at the same time.'
    'A lift knows its height from two sensors per floor: only the low one = just below, only the high one = just above, both = level.'
    'Near the wanted floor it goes slowly. It stops when both sensors see the platform.'
    'The switches `USE FLOOR` take a floor out of use. A pallet that is already there is still taken away.'
    'The two sensors on each platform may be on or off in their rest state. The program learns this state after the start.'
) @(
    'After a scene restart the program spends about 10 s on clearing the platforms and the floors before the first pallet goes up.'
    'Check that the platform is level with the conveyors when both sensors of a floor are on.'
    'Check that only one pallet at a time gets onto the left platform.'
) @(
    'eight pallets over all three floors, both lifts starting between the floors'
    'both polarities of the platform sensors'
    'STOP while a lift moves with a pallet, continuation with START'
    'E-STOP while a lift moves: START is refused until RESET'
    'one floor out of use'
    'manual mode, a lift moved away by hand, continuation in automatic mode'
)
