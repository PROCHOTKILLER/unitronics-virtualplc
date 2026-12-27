# Sorting Station

Reads the colour and type of each item with a vision sensor and sends it to one of three sorters.

| | |
| :--- | :--- |
| Project | [`Sorting Station.vlp`](<Sorting Station.vlp>) |
| Controller | V350-35-R34 + IO-AI4-AO2 + IO-AO6X |
| Factory I/O scene | Sorting Station |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

> **Set the driver scale to 100.** The scene is saved with scale 1. The vision sensor and the counters are integers and are not scaled, so the example also works with scale 1.

## How it works
- The stop blade holds the item under the vision sensor until its code is read.
- A table on the Setup screen gives the sorter for each of the nine item codes.
- Two buttons fill the table: by colour (blue, green, metal) or by type (raw, lid, base).
- The arm of the sorter turns before the blade releases the item.
- There is no sensor behind the blade, so the travel to the sorter is timed. One item at a time is on the exit conveyor.

| Sequence | Steps |
| :--- | :--- |
| Sorting (`MI 53`) | 0 waiting for an item, 1 reading the code, 2 sorter turning, 3 item leaving the blade, 4 travel to the sorter |

## Check or set in the real scene
- The vision sensor in the scene is set to All Numerical (codes 1-9).
- The three travel times. Measure them from the lowering of the blade until the item has left the conveyor, and add about 1 s.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Blue raw to | `MI 100` | 1 | 0-3 | Number of the sorter; 0 = straight to the end. Default: by colour. |
| Blue lid to | `MI 101` | 1 | 0-3 |  |
| Blue base to | `MI 102` | 1 | 0-3 |  |
| Green raw to | `MI 103` | 2 | 0-3 |  |
| Green lid to | `MI 104` | 2 | 0-3 |  |
| Green base to | `MI 105` | 2 | 0-3 |  |
| Metal raw to | `MI 106` | 3 | 0-3 |  |
| Metal lid to | `MI 107` | 3 | 0-3 |  |
| Metal base to | `MI 108` | 3 | 0-3 |  |
| Sorter 1 [0.1 s] | `MI 109` | 25 | 10-150 | Time from the blade until the item has left the conveyor. |
| Sorter 2 [0.1 s] | `MI 110` | 50 | 10-150 | As above. |
| Sorter 3 [0.1 s] | `MI 111` | 75 | 10-150 | As above; also used for items that go to the end. |
| Step limit [s] | `MI 112` | 30 | 20-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At exit | Coil 0 | 1 = no item at the stop blade |
| `I 1` | Start | Coil 1 |  |
| `I 2` | Reset | Coil 2 |  |
| `I 3` | Stop | Coil 3 | normally closed |
| `I 4` | Emergency stop | Coil 4 | normally closed |
| `I 5` | Auto | Coil 5 |  |
| `I 6` | FACTORY I/O (Running) | Coil 6 |  |
| `O 0` | Entry conveyor | Input 0 |  |
| `O 1` | Stop blade | Input 1 | 1 = raised |
| `O 2` | Exit conveyor | Input 2 |  |
| `O 3` | Sorter 1 turn | Input 3 |  |
| `O 4` | Sorter 1 belt | Input 4 |  |
| `O 5` | Sorter 2 turn | Input 5 |  |
| `O 6` | Sorter 2 belt | Input 6 |  |
| `O 7` | Sorter 3 turn | Input 7 |  |
| `O 8` | Sorter 3 belt | Input 8 |  |
| `O 9` | Start light | Input 9 |  |
| `O 10` | Reset light | Input 10 |  |
| `O 11` | Stop light | Input 11 |  |
| `MI 10` (AI 0) | Vision sensor | Holding Reg 0 | part code of the sensor |
| `MI 0` (AO 0) | Counter 1 | Input Reg 0 | items at sorter 1 |
| `MI 1` (AO 1) | Counter 2 | Input Reg 1 | items at sorter 2 |
| `MI 2` (AO 2) | Counter 3 | Input Reg 2 | items at sorter 3 |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Sorting STEP TIME | `MB 101` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- six items sorted by colour, then six by type
- item sent to the end of the conveyor by the table
- STOP during the travel, continuation with START, manual mode
- E-STOP during the travel: START is refused until RESET
