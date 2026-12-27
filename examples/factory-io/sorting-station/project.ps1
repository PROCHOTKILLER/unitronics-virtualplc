New-SceneProject -Scene 'Sorting Station' -File 'Sorting Station.vlp'

Input 0 BladeFree 'At exit' '1 = no item at the stop blade'
Input 1 Start 'Start'
Input 2 Reset 'Reset'
Input 3 Stop 'Stop' 'normally closed'
Input 4 Estop 'Emergency stop' 'normally closed'
Input 5 Auto 'Auto'
Input 6 Scene 'FACTORY I/O (Running)'
Output 0 EntryConveyor 'Entry conveyor'
Output 1 Blade 'Stop blade' '1 = raised'
Output 2 ExitConveyor 'Exit conveyor'
Output 3 Turn1 'Sorter 1 turn'
Output 4 Belt1 'Sorter 1 belt'
Output 5 Turn2 'Sorter 2 turn'
Output 6 Belt2 'Sorter 2 belt'
Output 7 Turn3 'Sorter 3 turn'
Output 8 Belt3 'Sorter 3 belt'
Output 9 StartLight 'Start light'
Output 10 ResetLight 'Reset light'
Output 11 StopLight 'Stop light'
AnalogIn 0 Vision 'Vision sensor' -Integer -Note 'part code of the sensor'
AnalogOut 0 Display1 'Counter 1' 'items at sorter 1' -Integer
AnalogOut 1 Display2 'Counter 2' 'items at sorter 2' -Integer
AnalogOut 2 Display3 'Counter 3' 'items at sorter 3' -Integer

Word Code 'Code of the item (1-9)'
Word Way 'Sorter for the item (0 = to the end)'
Word Travel 'Travel time since the blade [0.1 s]'
Word TravelTime 'Travel time for this item [0.1 s]'
Counter Sorted1 'Items at sorter 1'
Counter Sorted2 'Items at sorter 2'
Counter Sorted3 'Items at sorter 3'
Counter Straight 'Items to the end of the conveyor'

Show 'Sorter 1' Sorted1
Show 'Sorter 2' Sorted2
Show 'Sorter 3' Sorted3
Show 'Not sorted' Straight
Show 'Item code' Code '9'
Show 'Goes to sorter' Way '9'
Command ByColour 'SORT BY COLOUR' 'HMI: preset by colour'
Command ByType 'SORT BY TYPE' 'HMI: preset by type'

Setting Way1 'Blue raw to' 1 0 3 -Note 'Number of the sorter; 0 = straight to the end. Default: by colour.'
Setting Way2 'Blue lid to' 1 0 3
Setting Way3 'Blue base to' 1 0 3
Setting Way4 'Green raw to' 2 0 3
Setting Way5 'Green lid to' 2 0 3
Setting Way6 'Green base to' 2 0 3
Setting Way7 'Metal raw to' 3 0 3
Setting Way8 'Metal lid to' 3 0 3
Setting Way9 'Metal base to' 3 0 3
Setting Time1 'Sorter 1 [0.1 s]' 25 10 150 -Note 'Time from the blade until the item has left the conveyor.'
Setting Time2 'Sorter 2 [0.1 s]' 50 10 150 -Note 'As above.'
Setting Time3 'Sorter 3 [0.1 s]' 75 10 150 -Note 'As above; also used for items that go to the end.'
Setting StepLimit 'Step limit [s]' 30 20 240 '999' 'Longest time of one step before the alarm.'

Seq 'Preset: blue to 1' '^ByColour' 'Way1 = 1; Way2 = 1; Way3 = 1'
Seq 'Preset: green to 2' '^ByColour' 'Way4 = 2; Way5 = 2; Way6 = 2'
Seq 'Preset: metal to 3' '^ByColour' 'Way7 = 3; Way8 = 3; Way9 = 3'
Seq 'Preset: raw material to 1' '^ByType' 'Way1 = 1; Way4 = 1; Way7 = 1'
Seq 'Preset: lids to 2' '^ByType' 'Way2 = 2; Way5 = 2; Way8 = 2'
Seq 'Preset: bases to 3' '^ByType' 'Way3 = 3; Way6 = 3; Way9 = 3'

Machine Sort 'Sorting' @('0:~waiting for an item', '1:reading the code', '2:sorter turning', '3:item leaving the blade', '4:travel to the sorter')

Go-After Sort 0 1 0.4 '!BladeFree'
Go-After Sort 1 2 0.5 'Vision>0' 'Code = Vision; Travel = 0'
Seq 'An item with an unknown code goes to the end' 'Sort2' 'Way = 0; TravelTime = Time3'
foreach ($n in 1..9) { Seq "Table: sorter for code $n" "Sort2 & Code==$n" "Way = Way$n" }
Seq 'Travel time to sorter 1' 'Way==1' 'TravelTime = Time1'
Seq 'Travel time to sorter 2' 'Way==2' 'TravelTime = Time2'
Seq 'Travel time to sorter 3' 'Way==3' 'TravelTime = Time3'
Go-After Sort 2 3 0.5
# The sensor stands 0.25 m in front of the blade, so the blade stays down a little longer.
Go-After Sort 3 4 0.6 'BladeFree'
Seq 'Travel time' 'Running & Sort4 & ^Tenth' 'Travel++'
# The enabling bit of step 4 is computed before the counters, so each item is counted in one scan only.
Add-StepEnd Sort 4
Seq 'Sorter 1: item delivered' 'Sort4End & Travel>=TravelTime & Way==1' 'Sorted1++'
Seq 'Sorter 2: item delivered' 'Sort4End & Travel>=TravelTime & Way==2' 'Sorted2++'
Seq 'Sorter 3: item delivered' 'Sort4End & Travel>=TravelTime & Way==3' 'Sorted3++'
Seq 'End of the conveyor: item delivered' 'Sort4End & Travel>=TravelTime & Way==0' 'Straight++'
Go Sort 4 0 'Travel>=TravelTime'

Bit Sorting 'An item is on its way to a sorter'
Act 'An item is on its way to a sorter' '(Sort2 | Sort3 | Sort4)' 'Sorting'
Drive EntryConveyor 'BladeFree | Sort0 | Sort3' -Manual 'ENTRY CONV.'
Drive ExitConveyor 'On' -Manual 'EXIT CONV.'
Drive Blade '!Manual & !Sort3' -Hold -Manual 'BLADE' -Latched
foreach ($n in 1..3) {
    Drive "Turn$n" "Sorting & Way==$n" -Hold -Manual "SORTER $n" -Latched
    Act "Output: Sorter $n belt" "(Running & Turn$n | Manual & Turn$n)" "Belt$n"
}
Act 'Items at sorter 1 on the panel' 'On' 'Display1 = Sorted1'
Act 'Items at sorter 2 on the panel' 'On' 'Display2 = Sorted2'
Act 'Items at sorter 3 on the panel' 'On' 'Display3 = Sorted3'

$P.Docs.Scale = 'The scene is saved with scale 1. The vision sensor and the counters are integers and are not scaled, so the example also works with scale 1.'

Describe 'Reads the colour and type of each item with a vision sensor and sends it to one of three sorters.' @(
    'The stop blade holds the item under the vision sensor until its code is read.'
    'A table on the Setup screen gives the sorter for each of the nine item codes.'
    'Two buttons fill the table: by colour (blue, green, metal) or by type (raw, lid, base).'
    'The arm of the sorter turns before the blade releases the item.'
    'There is no sensor behind the blade, so the travel to the sorter is timed. One item at a time is on the exit conveyor.'
) @(
    'The vision sensor in the scene is set to All Numerical (codes 1-9).'
    'The three travel times. Measure them from the lowering of the blade until the item has left the conveyor, and add about 1 s.'
) @(
    'six items sorted by colour, then six by type'
    'item sent to the end of the conveyor by the table'
    'STOP during the travel, continuation with START, manual mode'
    'E-STOP during the travel: START is refused until RESET'
)
