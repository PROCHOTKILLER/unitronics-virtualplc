# Queue of Items

Collects three boxes on the buffer conveyor and then unloads them together.

| | |
| :--- | :--- |
| Project | [`Queue of Items.vlp`](<Queue of Items.vlp>) |
| Controller | V350-35-R34 |
| Factory I/O scene | Queue of Items |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The entry conveyor brings a box to the buffer. Both conveyors run until the box is on the buffer, then the buffer moves on for 0.6 s to leave a gap.
- The gap lets the exit sensor count each box separately.
- After the third box the buffer conveyor runs until all boxes have passed the exit.
- The operation starts by itself 2 s after the scene goes to Run. This can be switched off on the HMI.

| Sequence | Steps |
| :--- | :--- |
| Queue (`MI 45`) | 0 waiting for a box, 1 box to the buffer entry, 2 box onto the buffer, 3 gap behind the box, 4 unloading |

## Check or set in the real scene
- After RESET held for 3 s the program assumes an empty buffer. Take the boxes away or move them out from the Manual screen.

## Operation
- The scene has no START button. Use START, STOP and RESET on the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well: remove the cause, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- While the operation is stopped, the actuators can be moved from the Manual screen.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Queue size | `MI 100` | 3 | 1-3 |  |
| Step limit [s] | `MI 101` | 30 | 5-240 | Longest time of one step before the alarm. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| AUTO START | `MB 46` | on | Start by itself 2 s after the scene goes to Run. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Item ready | Coil 0 | 0 = box in front of the sensor |
| `I 1` | At entry | Coil 1 | 0 = box in front of the sensor |
| `I 2` | At exit | Coil 2 | 0 = box in front of the sensor |
| `I 3` | FACTORY I/O (Running) | Coil 3 |  |
| `O 0` | Entry conveyor | Input 0 |  |
| `O 1` | Buffer conveyor | Input 1 |  |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| Queue STEP TIME | `MB 100` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- three boxes are collected and unloaded, twice in a row
- STOP and START while a box is moving onto the buffer
- boxes do not touch each other
