New-SceneProject -Scene 'Production Line' -File 'Production Line.vlp' -IoConfiguration 'V350-35-T38' -NoPanel

Input 0 LidsEntryFree 'Lids at entry' '1 = no raw material at the sensor'
Input 1 LidsBusy 'Lids center (busy)'
Input 2 LidsError 'Lids center (has error)'
Input 3 LidsExitFree 'Lids at exit' '1 = no lid at the sensor'
Input 4 BasesEntryFree 'Bases at entry' '1 = no raw material at the sensor'
Input 5 BasesBusy 'Bases center (busy)'
Input 6 BasesError 'Bases center (has error)'
Input 7 BasesExitFree 'Bases at exit' '1 = no base at the sensor'
Input 8 Scene 'FACTORY I/O (Running)'
Output 0 LidsRaw 'Lids raw conveyor'
Output 1 LidsProduct 'Lids center (produce lids)' 'always 1; the scene also forces this value'
Output 2 LidsStart 'Lids center (start)'
Output 3 LidsReset 'Lids center (reset)'
Output 4 LidsStop 'Lids center (stop)'
Output 5 LidsExit1 'Lids exit conveyor 1'
Output 6 LidsExit2 'Lids exit conveyor 2'
Output 7 BasesRaw 'Bases raw conveyor'
Output 8 BasesProduct 'Bases center (produce lids)' 'always 0 = bases'
Output 9 BasesStart 'Bases center (start)'
Output 10 BasesReset 'Bases center (reset)'
Output 11 BasesStop 'Bases center (stop)'
Output 12 BasesExit1 'Bases exit conveyor 1'
Output 13 BasesExit2 'Bases exit conveyor 2'
Output 14 ExitConveyor 'Exit conveyor'
AnalogOut 0 LidsDisplay 'Lids counter' -Integer
AnalogOut 1 BasesDisplay 'Bases counter' -Integer

Counter Lids 'Finished lids'
Counter Bases 'Finished bases'
Word Ahead 'Lids more than bases' -NoReset
Bit OrderLids 'The ordered number of lids is made'
Bit OrderBases 'The ordered number of bases is made'
Bit OrderDone 'The order is finished'
Latch LidOut 'The lid has reached the exit sensor'
Latch BaseOut 'The base has reached the exit sensor'
Latch CentersReady 'Both centers were reset after the scene start'
Timer ResetTime 1 'Reset of both centers'

Show 'Lids' Lids
Show 'Bases' Bases
Setting Order 'Sets to make' 0 0 999 -Main -Note 'Number of lids and of bases; 0 = without an end. Clear the counters for a new order.'
Setting MaxAhead 'Max. ahead' 1 1 5 '9' 'The line that has made this many parts more than the other one waits.'
Setting StepLimit 'Step limit [s]' 60 20 240 '999' 'Longest time of one step before the alarm.'
Lamp OrderDone 'ORDER: OPEN' 'ORDER: FINISHED'
Start-WithScene
Permit 'CentersReady'

Seq 'Reset of both centers after the scene start' 'Scene & !CentersReady' 'ResetTime'
Seq 'Both centers are ready' 'ResetTime' '+CentersReady'
Seq 'Lids more than bases' 'On' 'Ahead = Lids - Bases'
Seq 'The ordered number of lids is made' 'Order>0 & Lids>=Order' 'OrderLids'
Seq 'The ordered number of bases is made' 'Order>0 & Bases>=Order' 'OrderBases'
Seq 'The order is finished' 'OrderLids & OrderBases' 'OrderDone'
Word Behind 'Bases more than lids' -NoReset
Seq 'Bases more than lids' 'On' 'Behind = Bases - Lids'

$steps = '0:~waiting for its turn', '1:~raw material to the sensor', '2:raw material into the center', '3:waiting for the robot', '4:machining', '5:part to the exit'
Machine LineL 'Lids' $steps
Machine LineB 'Bases' $steps

Seq 'Lids: the part has reached the exit sensor' '!LidsExitFree & (LineL4 | LineL5)' '+LidOut'
Go LineL 0 1 '!OrderLids & Ahead<MaxAhead & !LidsBusy' '-LidOut'
Go LineL 1 2 '!LidsEntryFree'
Go-After LineL 2 3 0.4 'LidsEntryFree'
Go LineL 3 4 'LidsBusy'
Go-After LineL 4 5 0.3 '!LidsBusy'
Go LineL 5 0 'LidOut' 'Lids++'

Seq 'Bases: the part has reached the exit sensor' '!BasesExitFree & (LineB4 | LineB5)' '+BaseOut'
Go LineB 0 1 '!OrderBases & Behind<MaxAhead & !BasesBusy' '-BaseOut'
Go LineB 1 2 '!BasesEntryFree'
Go-After LineB 2 3 0.4 'BasesEntryFree'
Go LineB 3 4 'BasesBusy'
Go-After LineB 4 5 0.3 '!BasesBusy'
Go LineB 5 0 'BaseOut' 'Bases++'

# RESET after a center alarm resets that center, so its line begins again.
Seq 'Lids: the line begins again after a center error' '^ResetReq & !Running & LidsError' 'LineL = 0'
Seq 'Bases: the line begins again after a center error' '^ResetReq & !Running & BasesError' 'LineB = 0'

Alarm LidsFault 'LIDS: WRONG ITEM' 'Running & LidsError'
Alarm BasesFault 'BASES: WRONG ITEM' 'Running & BasesError'

Drive LidsRaw 'LineL1 | LineL2' -Manual 'LIDS RAW'
Drive BasesRaw 'LineB1 | LineB2' -Manual 'BASES RAW'
Act 'Lids center makes lids' 'On' 'LidsProduct'
Act 'Bases center makes bases' '!On' 'BasesProduct'
Act 'Output: Lids center (start)' 'Running' 'LidsStart'
Act 'Output: Lids center (stop)' '!Running' 'LidsStop'
Act 'Output: Lids center (reset)' '(!CentersReady | ResetReq & !Running & LidsError)' 'LidsReset'
Act 'Output: Bases center (start)' 'Running' 'BasesStart'
Act 'Output: Bases center (stop)' '!Running' 'BasesStop'
Act 'Output: Bases center (reset)' '(!CentersReady | ResetReq & !Running & BasesError)' 'BasesReset'
Drive LidsExit1 'On' -Manual 'LIDS EXIT 1'
Drive LidsExit2 'On' -Manual 'LIDS EXIT 2'
Drive BasesExit1 'On' -Manual 'BASES EXIT 1'
Drive BasesExit2 'On' -Manual 'BASES EXIT 2'
Drive ExitConveyor 'On' -Manual 'EXIT CONV.'
Act 'Lids on the display' 'On' 'LidsDisplay = Lids'
Act 'Bases on the display' 'On' 'BasesDisplay = Bases'

Describe 'Makes the same number of lids and bases with two machining centers.' @(
    'Each line gives one piece of raw material to its center, waits until the part is at the exit and counts it.'
    'Bases take less time than lids. The line that is ahead waits, so the two numbers never differ by more than the setting `Max. ahead`.'
    'With an order quantity, both lines stop at this number.'
    'Both centers are reset once after the scene start, and stopped while the program is paused.'
    'A wrong item in a center stops the station with an alarm. RESET also resets that center, and its line begins again.'
) @(
    'The value `Lids center (produce lids)` is forced in the scene; leave it at 1.'
) @(
    'order of four sets: exactly four lids and four bases, never more than one part apart'
    'STOP during machining, continuation with START'
    'alarm for a wrong item and its reset, manual mode'
)
