# Pick & Place (Basic)

Moves items from the entry conveyor to the exit conveyor with a two-axis arm.

| | |
| :--- | :--- |
| Project | [`Pick and Place (Basic).vlp`](<Pick and Place (Basic).vlp>) |
| Controller | V350-35-R34 + IO-AO6X |
| Factory I/O scene | Pick & Place (Basic) |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The entry conveyor stops the item at its sensor and stays still until the arm has lifted it.
- The arm goes down until it detects the item, grips it and goes up.
- The arm moves over only when the place on the exit conveyor is free. The exit conveyor stands while the item is put down.
- A movement is finished when the moving signal has been off for 0.4 s.
- In a pause the arm keeps its position and the gripper stays closed, so the item does not fall.

| Sequence | Steps |
| :--- | :--- |
| Arm (`MI 42`) | 0 waiting for an item, 1 down to the item, 2 gripping, 3 up with the item, 4 waiting for a free place, 5 to the exit, 6 down, 7 releasing, 8 up, 9 back |

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Step limit [s] | `MI 100` | 30 | 5-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Item at entry | Coil 0 |  |
| `I 1` | Item at exit | Coil 1 |  |
| `I 2` | Moving X | Coil 2 |  |
| `I 3` | Moving Z | Coil 3 |  |
| `I 4` | Item detected | Coil 4 |  |
| `I 5` | Start | Coil 5 |  |
| `I 6` | Reset | Coil 6 |  |
| `I 7` | Stop | Coil 7 | normally closed |
| `I 8` | Emergency stop | Coil 8 | normally closed |
| `I 9` | Auto | Coil 9 |  |
| `I 10` | FACTORY I/O (Running) | Coil 10 |  |
| `O 0` | Entry conveyor | Input 0 |  |
| `O 1` | Exit conveyor | Input 1 |  |
| `O 2` | Move X | Input 2 | 1 = above the exit conveyor |
| `O 3` | Move Z | Input 3 | 1 = down |
| `O 4` | Grab | Input 4 |  |
| `O 5` | Start light | Input 5 |  |
| `O 6` | Reset light | Input 6 |  |
| `O 7` | Stop light | Input 7 |  |
| `MI 0` (AO 0) | Counter | Input Reg 0 | number of moved items |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Arm STEP TIME | `MB 101` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- four items moved, the item is never dropped and the arm travels sideways only when it is up
- STOP while the arm carries an item, continuation with START
- E-STOP while the arm carries an item: START is refused until RESET
- manual mode
