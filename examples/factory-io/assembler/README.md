# Assembler

Assembles parts: a two-axis arm puts a lid onto each base.

| | |
| :--- | :--- |
| Project | [`Assembler.vlp`](<Assembler.vlp>) |
| Controller | V350-35-R34 + IO-AO6X |
| Factory I/O scene | Assembler |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- Lids and bases are fed, stopped at their sensors and clamped at the same time as the arm works, so that the next items are ready early.
- The arm grips the clamped lid. The clamp opens only when the lid is held, and the arm lifts the lid only when the clamp is open.
- The arm holds the lid above the lids conveyor until a base is clamped.
- The base with its lid leaves after the arm has gone up and back. The bar is raised for the passage and lowered behind the part.
- In a pause the gripper and the clamps keep their state, so nothing falls down.

| Sequence | Steps |
| :--- | :--- |
| Lids (`MI 42`) | 0 feeding, 1 clamping, 2 ready for the arm, 3 handing over |
| Bases (`MI 45`) | 0 feeding, 1 clamping, 2 ready for a lid, 3 raising the bar, 4 moving out, 5 part leaving, 6 lowering the bar |
| Arm (`MI 48`) | 0 waiting for a lid, 1 down to the lid, 2 gripping, 3 lid released by the clamp, 4 up with the lid, 5 waiting for a base, 6 to the bases, 7 down to the base, 8 releasing, 9 up, 10 back to the lids |

## Check or set in the real scene
- The number on the panel is the counter of finished parts. It is cleared with CLEAR COUNTERS on the Setup screen.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP and alarms pause the sequence. START continues from the same step.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Step limit [s] | `MI 100` | 30 | 5-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Moving X | Coil 0 |  |
| `I 1` | Moving Z | Coil 1 |  |
| `I 2` | Item detected | Coil 2 |  |
| `I 3` | Lid at place | Coil 3 |  |
| `I 4` | Lid clamped | Coil 4 |  |
| `I 5` | Pos. at limit (lids) | Coil 5 | not used by the program |
| `I 6` | Base at place | Coil 6 |  |
| `I 7` | Base clamped | Coil 7 |  |
| `I 8` | Pos. at limit (bases) | Coil 8 |  |
| `I 9` | Part leaving | Coil 9 |  |
| `I 10` | Start | Coil 10 |  |
| `I 11` | Reset | Coil 11 |  |
| `I 12` | Stop | Coil 12 | normally closed |
| `I 13` | Emergency stop | Coil 13 | normally closed |
| `I 14` | Auto | Coil 14 |  |
| `I 15` | FACTORY I/O (Running) | Coil 15 |  |
| `O 0` | Move X | Input 0 | 1 = above the bases |
| `O 1` | Move Z | Input 1 | 1 = down |
| `O 2` | Grab | Input 2 |  |
| `O 3` | Lids conveyor | Input 3 |  |
| `O 4` | Clamp lid | Input 4 |  |
| `O 5` | Pos. raise (lids) | Input 5 | only from the Manual screen |
| `O 6` | Bases conveyor | Input 6 |  |
| `O 7` | Clamp base | Input 7 |  |
| `O 8` | Pos. raise (bases) | Input 8 |  |
| `O 9` | Start light | Input 9 |  |
| `O 10` | Reset light | Input 10 |  |
| `O 11` | Stop light | Input 11 |  |
| `MI 0` (AO 0) | Counter | Input Reg 0 | number of finished parts |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| Lids STEP TIME | `MB 100` |
| Bases STEP TIME | `MB 101` |
| Arm STEP TIME | `MB 102` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- three parts in a row, each base leaves with a lid
- STOP while the arm carries a lid, E-STOP, continuation with START
- the lid is never lifted out of a closed clamp and never dropped outside a base
- manual mode
