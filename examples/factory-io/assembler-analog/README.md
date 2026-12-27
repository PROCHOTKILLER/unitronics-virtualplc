# Assembler (Analog)

Assembles parts with a two-axis arm that is positioned with 0-10 V signals.

| | |
| :--- | :--- |
| Project | [`Assembler (Analog).vlp`](<Assembler (Analog).vlp>) |
| Controller | V350-35-R34 + IO-AI4-AO2 + IO-AO6X |
| Factory I/O scene | Assembler (Analog) |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- Lids and bases stop at raised blades. The conveyor runs for another 0.5 s after the sensor, so that each item touches the blade and always stands in the same place.
- The arm goes to positions set on the HMI. A movement is finished when the measured position has not changed for 0.4 s, so the arm may also stop earlier on an item.
- A lid is gripped only when the arm reports an item under the gripper. Without an item, the alarm `NO LID UNDER THE ARM` stops the operation after 3 s.
- When the arm is back above the lids, blade 2 goes down, the part leaves and the blade comes up behind it.
- In a pause the arm keeps its target position and the gripper stays closed.

| Sequence | Steps |
| :--- | :--- |
| Bases (`MI 50`) | 0 feeding, 1 ready for a lid, 2 moving out, 3 part leaving, 4 raising the blade |
| Arm (`MI 53`) | 0 waiting for a lid, 1 down to the lid, 2 gripping, 3 up with the lid, 4 waiting for a base, 5 to the bases, 6 down to the base, 7 releasing, 8 up, 9 back to the lids |

## Check or set in the real scene
- The four arm positions are set for the original scene. Correct them when the scene was changed or when the lid does not sit in the middle of the base.
- Positions can be tried in manual mode: change the setting and use TO BASES and ARM DOWN.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| X lids [V] | `MI 100` | 110 | 10-1000 | Position of the arm above the lids; not at the end of the stroke. |
| X bases [V] | `MI 101` | 885 | 10-1000 | Position of the arm above the bases. |
| Z at lids [V] | `MI 102` | 900 | 100-1000 | How far down the arm goes to take a lid. |
| Z at bases [V] | `MI 103` | 1000 | 100-1000 | How far down the arm goes to put a lid onto a base. |
| Step limit [s] | `MI 104` | 30 | 5-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Item detected | Coil 0 |  |
| `I 1` | Lid at place | Coil 1 |  |
| `I 2` | Base at place | Coil 2 |  |
| `I 3` | Part leaving | Coil 3 |  |
| `I 4` | Start | Coil 4 |  |
| `I 5` | Reset | Coil 5 |  |
| `I 6` | Stop | Coil 6 | normally closed |
| `I 7` | Emergency stop | Coil 7 | normally closed |
| `I 8` | Auto | Coil 8 |  |
| `I 9` | FACTORY I/O (Running) | Coil 9 |  |
| `O 0` | Lids conveyor 1 | Input 0 |  |
| `O 1` | Stop blade 1 | Input 1 | 1 = raised |
| `O 2` | Lids conveyor 2 | Input 2 | only from the Manual screen |
| `O 3` | Bases conveyor 1 | Input 3 |  |
| `O 4` | Stop blade 2 | Input 4 | 1 = raised |
| `O 5` | Bases conveyor 2 | Input 5 |  |
| `O 6` | Grab | Input 6 |  |
| `O 7` | Start light | Input 7 |  |
| `O 8` | Reset light | Input 8 |  |
| `O 9` | Stop light | Input 9 |  |
| `MI 10` (AI 0) | X | Holding Reg 0 |  |
| `MI 11` (AI 1) | Z | Holding Reg 1 |  |
| `MI 0` (AO 0) | Set X | Input Reg 0 |  |
| `MI 1` (AO 1) | Set Z | Input Reg 1 |  |
| `MI 2` (AO 2) | Counter | Input Reg 2 | number of finished parts |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Bases STEP TIME | `MB 101` |
| Arm STEP TIME | `MB 102` |
| NO LID UNDER THE ARM | `MB 103` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- three parts in a row, each base leaves with a lid
- STOP while the arm carries a lid, continuation with START
- E-STOP: START is refused until RESET, with RESET and START from the HMI
- a wrong X position above the lids: alarm, correction, RESET, START
- the arm travels sideways only when it is up, the lid is never dropped outside a base
- manual mode
