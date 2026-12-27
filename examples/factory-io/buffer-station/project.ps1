New-SceneProject -Scene 'Buffer Station' -File 'Buffer Station.vlp'

Input 0 Entry 'At buffer entry'
Input 1 BladeFree 'At buffer exit' '1 = no box'
Input 2 ExitFree 'At exit' '1 = no box'
Input 3 Start 'Start'
Input 4 Reset 'Reset'
Input 5 Stop 'Stop' 'normally closed'
Input 6 Auto 'Auto'
Input 7 Estop 'Emergency stop' 'normally closed'
Input 8 Scene 'FACTORY I/O (Running)'
Output 0 Blade 'Stop blade' '1 = raised'
Output 1 StartLight 'Start light'
Output 2 ResetLight 'Reset light'
Output 3 StopLight 'Stop light'
AnalogIn 0 Knob 'Buffer Vel.'
AnalogOut 0 BufferSpeed 'Buffer conveyor'
AnalogOut 1 ExitSpeed 'Exit conveyor'
AnalogOut 2 Display 'Counter' 'boxes in the buffer' -Integer

$P.Docs.Scale = 'The scene is saved with scale 1, which would limit the conveyors and the speed knob to whole volts.'

Word Stock 'Boxes in the buffer'
Word ToRelease 'Boxes of this batch still to release'
Counter Released 'Released boxes'

Show 'In the buffer' Stock
Show 'Still to release' ToRelease
Show 'Released boxes' Released
Show 'Speed knob [V]' Knob '99.99'
Setting BatchSize 'Boxes in batch' 5 1 5 -Main -Note 'The buffer releases its boxes when it holds this many.'
Setting ReleaseSpeed 'Release speed [V]' 200 50 500 '99.99' 'Buffer conveyor while boxes are released. Too fast: two boxes leave together.'
Setting ExitVolts 'Exit speed [V]' 1000 300 1000 '99.99' 'Exit conveyor; it has to be clearly faster than the release speed.'
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'

Machine Buffer 'Buffer' @('0:~filling', '1:closing up', '2:releasing a box', '3:gap behind the box', '4:raising the blade', '5:box to the exit', '6:box leaving', '7:next box to the blade')

Seq 'A box has entered the buffer' '^Entry' 'Stock++'

Seq 'The number of boxes in the buffer does not go below 0' 'Stock<0' 'Stock = 0'

# Boxes that touch each other pass the entry sensor as one. A queue that reaches back to the entry means a full buffer.
Go Buffer 0 1 'Stock>=BatchSize & !Entry' 'ToRelease = BatchSize'
Timer QueueFull 3 'Queue reaches back to the buffer entry'
Seq 'The queue reaches back to the entry sensor' 'Running & Buffer0 & Entry & !BladeFree & Knob>=100' 'QueueFull'
Seq 'Full buffer: at least one whole batch is there' 'QueueFull & Stock<BatchSize' 'Stock = BatchSize'
Go Buffer 0 1 'QueueFull' 'ToRelease = BatchSize'
Go-After Buffer 1 2 2.5 '!BladeFree'
Go Buffer 2 3 'BladeFree' 'Stock--; ToRelease--; Released++'
Go-After Buffer 3 4 0.15
Go-After Buffer 4 5 0.4
Go Buffer 5 6 '!ExitFree'
Go Buffer 6 7 'ExitFree & ToRelease>0'
Go Buffer 6 0 'ExitFree & ToRelease<=0'
Go-After Buffer 7 2 0.5 '!BladeFree'

Drive Blade '!Manual & !Buffer2 & !Buffer3' -Hold -Manual 'BLADE' -Latched -Comment 'Stop blade: down only for the box that is being released'
Command ManBuffer 'BUFFER CONV' 'HMI manual: buffer conveyor' -OnManual
Command ManExit 'EXIT CONV' 'HMI manual: exit conveyor' -OnManual
Act 'Buffer conveyor stands by default' 'On' 'BufferSpeed = 0'
Act 'Buffer conveyor: filling at the speed of the knob' 'Running & Buffer0' 'BufferSpeed = Knob'
Act 'Buffer conveyor: closing up and releasing at a fixed speed' 'Running & (Buffer1 | Buffer2 | Buffer7)' 'BufferSpeed = ReleaseSpeed'
Act 'Buffer conveyor: manual' 'Manual & ManBuffer' 'BufferSpeed = ReleaseSpeed'
Act 'Exit conveyor stands by default' 'On' 'ExitSpeed = 0'
Act 'Exit conveyor' '(Running | Manual & ManExit)' 'ExitSpeed = ExitVolts'
Act 'Number of boxes in the buffer on the display of the panel' 'On' 'Display = Stock'

Bit KnobZero 'Speed knob at zero'
Sig 'The speed knob is at zero, so the buffer cannot fill' 'Knob<20' 'KnobZero'
Lamp KnobZero 'SPEED KNOB: OK' 'SPEED KNOB: AT ZERO' 'Red'

Describe 'Collects boxes in front of a stop blade and releases the batch one box at a time.' @(
    'The buffer fills at the speed set with the knob on the panel. Boxes are counted at the buffer entry.'
    'When the batch is complete, the conveyor lets the boxes close up to the blade.'
    'For each box the blade goes down. The fast exit conveyor pulls the box away from the next one. The buffer conveyor stops as soon as the sensor in front of the blade sees the gap, and the blade comes up.'
    'The next box is released when the previous one has passed the exit sensor.'
    'Boxes that enter during the release belong to the next batch.'
    'A queue that reaches back to the entry sensor for 3 s also starts a release, because boxes that touch each other cannot be counted.'
) @(
    'The speed knob: at zero the buffer does not fill. The HMI shows it in red.'
    'If two boxes leave together, lower the release speed.'
    'After RESET held for 3 s the program assumes an empty buffer. Remove the boxes or restart the scene.'
) @(
    'two batches; boxes pass the exit one by one and the blade never comes up under a box'
    'STOP during a release, continuation with START'
    'E-STOP: START is refused until RESET'
    'speed knob at zero, manual mode'
)
