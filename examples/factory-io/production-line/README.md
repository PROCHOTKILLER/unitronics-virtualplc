# Production Line

Makes the same number of lids and bases with two machining centers.

| | |
| :--- | :--- |
| Project | [`Production Line.vlp`](<Production Line.vlp>) |
| Controller | V350-35-T38 + IO-AO6X |
| Factory I/O scene | Production Line |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- Each line gives one piece of raw material to its center, waits until the part is at the exit and counts it.
- Bases take less time than lids. The line that is ahead waits, so the two numbers never differ by more than the setting `Max. ahead`.
- With an order quantity, both lines stop at this number.
- Both centers are reset once after the scene start, and stopped while the program is paused.
- A wrong item in a center stops the station with an alarm. RESET also resets that center, and its line begins again.

| Sequence | Steps |
| :--- | :--- |
| Lids (`MI 46`) | 0 waiting for its turn, 1 raw material to the sensor, 2 raw material into the center, 3 waiting for the robot, 4 machining, 5 part to the exit |
| Bases (`MI 49`) | 0 waiting for its turn, 1 raw material to the sensor, 2 raw material into the center, 3 waiting for the robot, 4 machining, 5 part to the exit |

## Check or set in the real scene
- The value `Lids center (produce lids)` is forced in the scene; leave it at 1.

## Operation
- The scene has no START button. Use START, STOP and RESET on the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well: remove the cause, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- While the operation is stopped, the actuators can be moved from the Manual screen.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Sets to make | `MI 100` | 0 | 0-999 | Number of lids and of bases; 0 = without an end. Clear the counters for a new order. |
| Max. ahead | `MI 101` | 1 | 1-5 | The line that has made this many parts more than the other one waits. |
| Step limit [s] | `MI 102` | 60 | 20-240 | Longest time of one step before the alarm. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| AUTO START | `MB 47` | on | Start by itself 2 s after the scene goes to Run. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Lids at entry | Coil 0 | 1 = no raw material at the sensor |
| `I 1` | Lids center (busy) | Coil 1 |  |
| `I 2` | Lids center (has error) | Coil 2 |  |
| `I 3` | Lids at exit | Coil 3 | 1 = no lid at the sensor |
| `I 4` | Bases at entry | Coil 4 | 1 = no raw material at the sensor |
| `I 5` | Bases center (busy) | Coil 5 |  |
| `I 6` | Bases center (has error) | Coil 6 |  |
| `I 7` | Bases at exit | Coil 7 | 1 = no base at the sensor |
| `I 8` | FACTORY I/O (Running) | Coil 8 |  |
| `O 0` | Lids raw conveyor | Input 0 |  |
| `O 1` | Lids center (produce lids) | Input 1 | always 1; the scene also forces this value |
| `O 2` | Lids center (start) | Input 2 |  |
| `O 3` | Lids center (reset) | Input 3 |  |
| `O 4` | Lids center (stop) | Input 4 |  |
| `O 5` | Lids exit conveyor 1 | Input 5 |  |
| `O 6` | Lids exit conveyor 2 | Input 6 |  |
| `O 7` | Bases raw conveyor | Input 7 |  |
| `O 8` | Bases center (produce lids) | Input 8 | always 0 = bases |
| `O 9` | Bases center (start) | Input 9 |  |
| `O 10` | Bases center (reset) | Input 10 |  |
| `O 11` | Bases center (stop) | Input 11 |  |
| `O 12` | Bases exit conveyor 1 | Input 12 |  |
| `O 13` | Bases exit conveyor 2 | Input 13 |  |
| `O 14` | Exit conveyor | Input 14 |  |
| `MI 0` (AO 0) | Lids counter | Input Reg 0 |  |
| `MI 1` (AO 1) | Bases counter | Input Reg 1 |  |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| Lids STEP TIME | `MB 100` |
| Bases STEP TIME | `MB 101` |
| LIDS: WRONG ITEM | `MB 102` |
| BASES: WRONG ITEM | `MB 103` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- order of four sets: exactly four lids and four bases, never more than one part apart
- STOP during machining, continuation with START
- alarm for a wrong item and its reset, manual mode
