New-SceneProject -Scene 'Filling Tank' -File 'Filling Tank.vlp' -NoPanel

Input 0 Fill 'Fill'
Input 1 Discharge 'Discharge' 'normally closed: 0 = pressed'
Input 2 Scene 'FACTORY I/O (Running)'
Output 0 FillValve 'Fill valve'
Output 1 Filling 'Filling'
Output 2 DrainValve 'Discharge valve'
Output 3 Discharging 'Discharging'

Bit FillReq 'Request to fill (panel or HMI)'
Bit DrainReq 'Request to discharge (panel or HMI)'
Word Level 'Filling time in the tank [0.1 s]'
Word Elapsed 'Discharging time [0.1 s]'
Counter Cycles 'Completed discharges'
Setting FillTime 'Fill time [s]' 300 10 360 '99.9' 'The tank is full after about 38 s.' -Main
Setting DrainTime 'Drain time [s]' 500 10 900 '99.9' 'Emptying slows down with the level.' -Main
Show 'In the tank [s]' Level '99.9'
Show 'Cycles' Cycles
Switch-Bit AutoCycle 'AUTO CYCLE' $false 'Fill and discharge in turn without the buttons.'
Start-WithScene
Command HmiFill 'FILL' 'HMI: fill'
Command HmiDrain 'DISCHARGE' 'HMI: discharge'

Machine Tank 'Tank' @('0:~waiting', '1:~filling', '2:~discharging')

Sig 'Request to fill' '(Fill | HmiFill)' 'FillReq'
Sig 'Request to discharge; the scene button is a normally closed contact' '(!Discharge | HmiDrain)' 'DrainReq'
Seq 'Discharging time starts from zero' '!Tank2' 'Elapsed = 0'
Seq 'Discharging time' '^Tenth & Running & Tank2' 'Elapsed++'
Seq 'Filling time collected in the tank' '^Tenth & Running & Tank1' 'Level++'

Go Tank 0 1 '(FillReq | AutoCycle) & Level<FillTime'
Go Tank 0 2 'AutoCycle & Level>=FillTime'
Go Tank 0 2 'DrainReq'
Go Tank 1 0 'Level>=FillTime'
Go Tank 1 2 '^DrainReq'
Go Tank 2 1 '^FillReq & Level<FillTime'
Go Tank 2 0 'Elapsed>=DrainTime' 'Level = 0; Cycles++'

Drive FillValve 'Tank1' -Manual 'FILL' -ManualIf '!HmiDrainValve'
Drive DrainValve 'Tank2' -Manual 'DISCHARGE' -ManualIf '!HmiFillValve'
Act 'Lamp in the Fill button' 'FillValve' 'Filling'
Act 'Lamp in the Discharge button' 'DrainValve' 'Discharging'

Lamp FillValve 'FILL VALVE CLOSED' 'FILLING'
Lamp DrainValve 'DISCHARGE VALVE CLOSED' 'DISCHARGING'

Describe 'Fills and empties a tank with timed valves.' @(
    'FILL opens the fill valve for the set time, DISCHARGE opens the discharge valve for the set time. The valves are never open together.'
    'The scene has no level sensor, so the program adds up the filling time. A tank that is already full is not filled again.'
    'The other button changes the direction immediately. After an interrupted discharge the program still assumes the old level, so the tank cannot overflow.'
    'AUTO CYCLE fills and discharges in turn.'
    'STOP closes both valves and START continues with the remaining time.'
) @(
    'Set the drain time so that the tank is really empty at the end of the discharge.'
    'RESET held for 3 s sets the assumed level to zero. Do it only with an empty tank.'
) @(
    'the tank fills for the set time and does not overflow, also when FILL is pressed again'
    'STOP keeps the remaining time'
    'the direction changes during filling'
    'the valves are never open together, the automatic cycle repeats'
)
