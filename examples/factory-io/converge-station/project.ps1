New-SceneProject -Scene 'Converge Station' -File 'Converge Station.vlp' -IoConfiguration 'V350-35-T38'

Input 0 AtEntry1 'At entry 1'
Input 1 AtEntry2 'At entry 2'
Input 2 AtTransfer1 'At transfer 1'
Input 3 AtTransfer2 'At transfer 2'
Input 4 AtExit 'At exit'
Input 5 Start 'Start'
Input 6 Reset 'Reset'
Input 7 Stop 'Stop' 'normally closed'
Input 8 Estop 'Emergency stop' 'normally closed'
Input 9 Auto 'Auto'
Input 10 Scene 'FACTORY I/O (Running)'
Output 0 Conveyor1 'Conveyor 1'
Output 1 Load1 'Load 1' 'transfer 1 forward, to the exit'
Output 2 Unload1 'Unload 1' 'transfer 1 backward, only from the Manual screen'
Output 3 Right1 'Transfer right 1' 'only from the Manual screen'
Output 4 Left1 'Transfer left 1'
Output 5 Conveyor2 'Conveyor 2'
Output 6 Load2 'Load 2' 'transfer 2 forward'
Output 7 Unload2 'Unload 2' 'transfer 2 backward, only from the Manual screen'
Output 8 Right2 'Transfer right 2' 'only from the Manual screen'
Output 9 Left2 'Transfer left 2'
Output 10 ExitConveyor 'Exit conveyor'
Output 11 StartLight 'Start light'
Output 12 ResetLight 'Reset light'
Output 13 StopLight 'Stop light'
AnalogOut 0 Display 'Counter' 'number of items on the exit conveyor' -Integer

Latch Last2 'The last item came from path 2'
Word Total 'Items from both paths' -NoReset
Counter Path1 'Items from path 1'
Counter Path2 'Items from path 2'

Show 'From path 1' Path1
Show 'From path 2' Path2
Switch-Bit Alternate 'ALTERNATE' $true 'When items wait on both paths: on = the paths take turns, off = path 1 goes first.'
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

Machine Merge 'Converging' @('0:~waiting for an item', '1:path 1: onto transfer 1', '2:to the exit', '3:item leaving', '4:path 2: onto transfer 2', '5:path 2: item stops', '6:path 2: over to transfer 1')

# The choice is made in its own rung, because the first transition changes Last2 before the second one is solved.
Bit FirstTurn 'Path 1 is next'
Seq 'Path 1 is next' 'AtEntry1 & (!AtEntry2 | Last2 | !Alternate)' 'FirstTurn'
Go Merge 0 1 'FirstTurn' '-Last2; Path1++'
Go Merge 0 4 'AtEntry2 & !FirstTurn' '+Last2; Path2++'
Go Merge 1 2 '!AtEntry1'
Go Merge 2 3 'AtExit'
Go-After Merge 3 0 0.3 '!AtExit'
# A long item can reach the sensor of the transfer while it still covers the entry sensor.
Go Merge 4 5 '(!AtEntry2 | AtTransfer2)'
Go Merge 5 6 'AtTransfer2'
Go-After Merge 6 2 0.3 'AtTransfer1'

Drive Conveyor1 '!AtEntry1 | Merge1' -Manual 'CONVEYOR 1'
Drive Conveyor2 '!AtEntry2 | Merge4 & !AtTransfer2' -Manual 'CONVEYOR 2'
Drive Load1 'Merge1 | Merge2 | Merge3' -Manual 'LOAD 1'
Drive Load2 'Merge4 & !AtTransfer2 | Merge5 & !AtTransfer2' -Manual 'LOAD 2'
Drive Left1 'Merge6' -Manual 'LEFT 1'
Drive Left2 'Merge6' -Manual 'LEFT 2'
Drive Unload1 '' -Manual 'UNLOAD 1' -ManualIf '!Load1'
Drive Unload2 '' -Manual 'UNLOAD 2' -ManualIf '!Load2'
Drive Right1 '' -Manual 'RIGHT 1' -ManualIf '!Left1'
Drive Right2 '' -Manual 'RIGHT 2' -ManualIf '!Left2'
Drive ExitConveyor 'On' -Manual 'EXIT CONV.'
Act 'Items from both paths' 'On' 'Total = Path1 + Path2'
Act 'Number of items on the display of the panel' 'On' 'Display = Total'
Show 'Total' Total

Lamp AtEntry1 'PATH 1: EMPTY' 'PATH 1: ITEM WAITING'
Lamp AtEntry2 'PATH 2: EMPTY' 'PATH 2: ITEM WAITING'

Describe 'Joins two conveyors into one with two chain transfers.' @(
    'Each conveyor brings its item to the entry sensor and waits there.'
    'An item from path 1 drives straight over transfer 1 to the exit.'
    'An item from path 2 stops on transfer 2, goes sideways to transfer 1 and leaves from there.'
    'Only one item at a time is on the transfers. The next one starts when the exit sensor is free again.'
    'When items wait on both paths, the paths take turns.'
) @(
    'The direction of `Transfer left 1` and `Transfer left 2`: from path 2 towards path 1. Check it first from the Manual screen.'
) @(
    'items from both paths leave in turns, never two on the transfers'
    'path 1 first when ALTERNATE is off'
    'pallets almost as long as the distance between the entry sensor and the transfer sensor'
    'STOP while an item goes sideways, continuation with START'
    'E-STOP: START is refused until RESET'
    'manual mode'
)
