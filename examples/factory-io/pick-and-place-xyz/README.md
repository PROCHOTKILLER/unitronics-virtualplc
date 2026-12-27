# Pick & Place XYZ

Loads boxes onto pallets with a three-axis arm. The positions are taught by hand, and the pallet pattern is set on the HMI.

| | |
| :--- | :--- |
| Project | [`Pick and Place XYZ.vlp`](<Pick and Place XYZ.vlp>) |
| Controller | V350-35-R34 + IO-AI4-AO2 + IO-AO6X |
| Factory I/O scene | Pick & Place XYZ |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

> **Set the driver scale to 100.** The scene has the driver scale 1. The axis positions are voltages and need scale 100 (0-10 V = 0-1000).

## How it works
- The arm waits above the pick position, takes a box and puts it at the next free place of the pallet.
- The pattern has columns along X, rows along Y and layers. The program computes every place from the first one and the three pitches.
- A full pallet leaves, and the next one comes in while the arm already fetches a box.
- The arm moves sideways only when the gripper is up.
- In a pause the arm stops where it is and the gripper stays closed.

| Sequence | Steps |
| :--- | :--- |
| Arm (`MI 62`) | 0 waiting for a box, 1 down to the box, 2 gripping, 3 up with the box, 4 waiting for a pallet, 5 above the pallet, 6 down, 7 releasing, 8 up |
| Pallet (`MI 65`) | 0 pallet to the place, 1 loading, 2 pallet out |

## Check or set in the real scene
- **The positions must be taught before the first start.** The defaults are only estimates from the geometry of the scene.
- Selector to MANUAL, screen Manual: move the gripper down onto a box at the pick position, press TEACH PICK. Then do the same for the first place on a pallet with TEACH PLACE.
- With more than one column or row, teach the place with the lowest X and Y voltage and set the pitches.
- If the gripper reaches the pick height without a box, the alarm `NO BOX: TEACH PICK` stops the arm.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP and alarms pause the sequence. START continues from the same step.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Columns (X) | `MI 100` | 1 | 1-5 | Boxes on a pallet along X. |
| Rows (Y) | `MI 101` | 1 | 1-5 | Boxes on a pallet along Y. |
| Layers | `MI 102` | 1 | 1-5 | Boxes on top of each other. |
| Step limit [s] | `MI 103` | 30 | 5-240 | Longest time of one step before the alarm. |
| Pick X [V] | `MI 104` | 150 | 1-1000 | Taught with TEACH PICK. |
| Pick Y [V] | `MI 105` | 500 | 1-1000 | Taught with TEACH PICK. |
| Pick Z [V] | `MI 106` | 800 | 1-1000 | Taught with TEACH PICK. |
| Place X [V] | `MI 107` | 680 | 1-1000 | First box; taught with TEACH PLACE. |
| Place Y [V] | `MI 108` | 500 | 1-1000 | First box; taught with TEACH PLACE. |
| Place Z [V] | `MI 109` | 800 | 1-1000 | First layer; taught with TEACH PLACE. |
| Pitch X [V] | `MI 110` | 150 | 1-500 | Distance between two columns. |
| Pitch Y [V] | `MI 111` | 250 | 1-500 | Distance between two rows. |
| Pitch Z [V] | `MI 112` | 200 | 1-500 | Height of one box. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| TURN BOX | `MB 46` | off | Turns the gripper by 90 degrees on the way to the pallet. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Box at place | Coil 0 | 0 = pallet at the place position |
| `I 1` | Part at place | Coil 1 | 0 = box at the pick position |
| `I 2` | Detected | Coil 2 | box under the gripper |
| `I 3` | C limit | Coil 3 |  |
| `I 4` | Start | Coil 4 |  |
| `I 5` | Reset | Coil 5 |  |
| `I 6` | Stop | Coil 6 | normally closed |
| `I 7` | Emergency stop | Coil 7 | normally closed |
| `I 8` | Auto | Coil 8 |  |
| `I 9` | FACTORY I/O (Running) | Coil 9 |  |
| `O 0` | Box conveyor | Input 0 | carries the pallets |
| `O 1` | Part conveyor | Input 1 | carries the boxes |
| `O 2` | Exit conveyor | Input 2 |  |
| `O 3` | C + | Input 3 |  |
| `O 4` | Grab | Input 4 |  |
| `O 5` | Exit green | Input 5 |  |
| `O 6` | Exit yellow | Input 6 |  |
| `O 7` | Exit red | Input 7 |  |
| `O 8` | Start light | Input 8 |  |
| `O 9` | Reset light | Input 9 |  |
| `O 10` | Stop light | Input 10 |  |
| `MI 10` (AI 0) | X | Holding Reg 0 |  |
| `MI 11` (AI 1) | Y | Holding Reg 1 |  |
| `MI 12` (AI 2) | Z | Holding Reg 2 |  |
| `MI 0` (AO 0) | SP X | Input Reg 0 |  |
| `MI 1` (AO 1) | SP Y | Input Reg 1 |  |
| `MI 2` (AO 2) | SP Z | Input Reg 2 | 0 V = up |
| `MI 3` (AO 3) | Counter | Input Reg 3 | moved boxes |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| Arm STEP TIME | `MB 100` |
| Pallet STEP TIME | `MB 101` |
| NO BOX: TEACH PICK | `MB 102` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- teaching of both positions with the jog commands
- two pallets with two columns and two layers, every box at its computed place
- alarm for a wrong pick position, STOP and E-STOP while the arm carries a box, continuation with START
