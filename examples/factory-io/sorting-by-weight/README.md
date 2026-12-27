# Sorting by Weight

Weighs each box on a conveyor scale and sends it left, straight on or right with a pop-up wheel sorter.

| | |
| :--- | :--- |
| Project | [`Sorting by Weight.vlp`](<Sorting by Weight.vlp>) |
| Controller | V350-35-R34 + IO-AI4-AO2 + IO-AO6X |
| Factory I/O scene | Sorting by Weight |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The box stops on the scale. The weight is read after 1.2 s, when the signal is steady.
- Light boxes go left, medium ones straight on, heavy ones right. Both limits can be changed on the HMI.
- The wheels turn to the side before the scale moves the box onto them.
- The next box waits at the entry of the scale until the previous one has left the sorter.
- Alarms: no weight measured, exit occupied for more than 10 s.

| Sequence | Steps |
| :--- | :--- |
| Sorting (`MI 51`) | 0 waiting for a box, 1 onto the scale, 2 weighing, 3 wheels turning, 4 to the exit conveyor, 5 box leaving |

## Check or set in the real scene
- The two limits. The defaults separate the 8, 10 and 15 kg boxes of Factory I/O.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Light up to [kg] | `MI 100` | 90 | 1-200 | Boxes up to this weight go to the left. |
| Medium to [kg] | `MI 101` | 125 | 1-200 | Boxes up to this weight go straight on, heavier ones to the right. |
| Step limit [s] | `MI 102` | 30 | 5-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At scale entry | Coil 0 | 1 = no box |
| `I 1` | At scale | Coil 1 |  |
| `I 2` | At scale exit | Coil 2 |  |
| `I 3` | At left entry | Coil 3 |  |
| `I 4` | At exit left | Coil 4 | 1 = no box |
| `I 5` | At forward entry | Coil 5 |  |
| `I 6` | At exit front | Coil 6 | 1 = no box |
| `I 7` | At right entry | Coil 7 |  |
| `I 8` | At exit right | Coil 8 | 1 = no box |
| `I 9` | Start | Coil 9 |  |
| `I 10` | Reset | Coil 10 |  |
| `I 11` | Stop | Coil 11 | normally closed |
| `I 12` | Auto | Coil 12 |  |
| `I 13` | FACTORY I/O (Running) | Coil 13 |  |
| `O 0` | Entry conveyor | Input 0 |  |
| `O 1` | Load scale | Input 1 |  |
| `O 2` | Send left | Input 2 |  |
| `O 3` | Left conveyor | Input 3 |  |
| `O 4` | Send right | Input 4 |  |
| `O 5` | Right conveyor | Input 5 |  |
| `O 6` | Send forward | Input 6 | raises and drives the wheels in every direction |
| `O 7` | Front conveyor | Input 7 |  |
| `O 8` | Start light | Input 8 |  |
| `O 9` | Reset light | Input 9 |  |
| `O 10` | Stop light | Input 10 |  |
| `MI 10` (AI 0) | Weight | Holding Reg 0 | 10 V = 20 kg |
| `MI 0` (AO 0) | Left count | Input Reg 0 |  |
| `MI 1` (AO 1) | Forward count | Input Reg 1 |  |
| `MI 2` (AO 2) | Right count | Input Reg 2 |  |
| `MI 3` (AO 3) | Weight | Input Reg 3 | display, whole kilograms |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EXIT BLOCKED | `MB 100` |
| Sorting STEP TIME | `MB 101` |
| NO WEIGHT MEASURED | `MB 102` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- boxes of 8, 10 and 15 kg, each at the right exit
- changed limits, STOP while weighing, continuation with START
- manual mode
