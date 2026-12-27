New-SceneProject -Scene 'Queue of Items' -File 'Queue of Items.vlp' -NoPanel

Input 0 ItemReady 'Item ready' '0 = box in front of the sensor'
Input 1 AtEntry 'At entry' '0 = box in front of the sensor'
Input 2 AtExit 'At exit' '0 = box in front of the sensor'
Input 3 Scene 'FACTORY I/O (Running)'
Output 0 EntryConveyor 'Entry conveyor'
Output 1 BufferConveyor 'Buffer conveyor'

Bit BoxReady 'Box at the start of the entry conveyor'
Bit BoxEntry 'Box at the entry of the buffer'
Bit EntryFree 'Entry of the buffer free'
Bit BoxExit 'Box at the exit of the buffer'
Bit ExitFree 'Exit of the buffer free'
Word OnEntry 'Boxes on the entry conveyor'
Word InQueue 'Boxes in the queue'
Word Unloaded 'Boxes unloaded from this queue'
Counter Queues 'Completed queues'
Counter Boxes 'Unloaded boxes'
Show 'Boxes in queue' InQueue '9'
Setting QueueSize 'Queue size' 3 1 3 '9' '' -Main
Show 'Queues done' Queues
Show 'Boxes unloaded' Boxes
Setting StepLimit 'Step limit [s]' 30 5 240 '999' 'Longest time of one step before the alarm.'
Start-WithScene

Machine Queue 'Queue' @('0:~waiting for a box', '1:box to the buffer entry', '2:box onto the buffer', '3:gap behind the box', '4:unloading')

Sig 'Box at the start of the entry conveyor' 'Scene & !ItemReady' 'BoxReady'
Sig 'Box at the entry of the buffer' 'Scene & !AtEntry' 'BoxEntry'
Sig 'Entry of the buffer free' 'Scene & AtEntry' 'EntryFree'
Sig 'Box at the exit' 'Scene & !AtExit' 'BoxExit'
Sig 'Exit free' 'Scene & AtExit' 'ExitFree'

Seq 'A box has reached the entry conveyor' '^BoxReady' 'OnEntry++'
Seq 'A box was already there when the sequence started' 'Queue0 & BoxReady & OnEntry==0' 'OnEntry = 1'
Seq 'A box has left the entry conveyor' 'Queue2 & ^EntryFree & OnEntry>0' 'OnEntry--'
Seq 'Unloading: count the boxes that have passed the exit' 'Queue4 & Running & ^ExitFree' 'Unloaded++; Boxes++'

Go Queue 0 1 'OnEntry>0 & InQueue<QueueSize'
Go Queue 1 2 'BoxEntry'
Go Queue 2 3 '!BoxEntry' 'InQueue++'
Go-After Queue 3 0 0.6 'InQueue<QueueSize'
Go Queue 3 4 'InQueue>=QueueSize' 'Unloaded = 0'
Go Queue 4 0 'Unloaded>=InQueue' 'InQueue = 0; Queues++'

Drive EntryConveyor 'Queue1 | Queue2' -Manual 'ENTRY'
Drive BufferConveyor 'Queue2 | Queue3 | Queue4' -Manual 'BUFFER'

Describe 'Collects three boxes on the buffer conveyor and then unloads them together.' @(
    'The entry conveyor brings a box to the buffer. Both conveyors run until the box is on the buffer, then the buffer moves on for 0.6 s to leave a gap.'
    'The gap lets the exit sensor count each box separately.'
    'After the third box the buffer conveyor runs until all boxes have passed the exit.'
    'The operation starts by itself 2 s after the scene goes to Run. This can be switched off on the HMI.'
) @(
    'After RESET held for 3 s the program assumes an empty buffer. Take the boxes away or move them out from the Manual screen.'
) @(
    'three boxes are collected and unloaded, twice in a row'
    'STOP and START while a box is moving onto the buffer'
    'boxes do not touch each other'
)
