# Palletizer

Stacks boxes in layers on pallets.

| | |
| :--- | :--- |
| Project | [`Palletizer.vlp`](<Palletizer.vlp>) |
| Controller | V350-35-T38 |
| Factory I/O scene | Palletizer |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The boxes are counted into rows. A full row goes to the end of the load belt and is pushed onto the plate.
- When a layer is complete, it is clamped, the plate opens and the layer drops onto the pallet. Then the elevator goes one step down and the plate closes.
- New rows are collected at the same time as the pallet moves.
- A finished pallet goes down and leaves; the next pallet comes in.
- Boxes per row, rows per layer and layers are set on the HMI.
- The sensors `Pallet loaded` and `Plate limit` may be on or off in their rest state. The program learns this state after the start.

| Sequence | Steps |
| :--- | :--- |
| Boxes (`MI 47`) | 0 collecting a row, 1 row to the end of the belt, 2 waiting for the plate, 3 pushing, 4 pusher back |
| Stack (`MI 50`) | 0 clearing the elevator, 1 pallet onto the elevator, 2 up to the plate, 3 waiting for a layer, 4 clamping, 5 plate opens, 6 layer onto the pallet, 7 one step down, 8 plate closes, 9 down, 10 pallet out, 11 pallet leaves |

## Check or set in the real scene
- First run after a scene restart: the sequence spends 8 s on clearing the elevator before the first pallet comes in.
- Adjust the row settings to the size of the boxes, and `Row time` so that the last box of a row reaches the end of the load belt.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Boxes per row | `MI 100` | 3 | 1-9 |  |
| Rows per layer | `MI 101` | 2 | 1-9 |  |
| Layers | `MI 102` | 3 | 1-7 |  |
| Row time [0.1 s] | `MI 103` | 20 | 5-100 | Run of the load belt after the last box of a row; the row must reach the end of the belt. |
| Step limit [s] | `MI 104` | 30 | 5-240 | Longest time of one step before the alarm. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| TURN BOXES | `MB 51` | off | Turns every box in front of the load belt. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Pallet at entry | Coil 0 | 0 = pallet at the sensor |
| `I 1` | Pallet at exit | Coil 1 | 0 = pallet at the sensor |
| `I 2` | Pallet loaded | Coil 2 | the program learns which state means empty |
| `I 3` | Box at entry | Coil 3 | 0 = box at the sensor |
| `I 4` | Pusher limit | Coil 4 | pusher in front or at the back |
| `I 5` | Plate limit | Coil 5 | the program learns which state means closed |
| `I 6` | Clamped | Coil 6 |  |
| `I 7` | Elevator moving | Coil 7 |  |
| `I 8` | Start | Coil 8 |  |
| `I 9` | Reset | Coil 9 |  |
| `I 10` | Stop | Coil 10 | normally closed |
| `I 11` | Emergency stop | Coil 11 | normally closed |
| `I 12` | Auto | Coil 12 |  |
| `I 13` | FACTORY I/O (Running) | Coil 13 |  |
| `O 0` | Pallet feeder | Input 0 |  |
| `O 1` | Load pallet | Input 1 | chain of the elevator |
| `O 2` | Exit conveyor | Input 2 |  |
| `O 3` | Move to limit | Input 3 | the elevator moves to its end, not one step |
| `O 4` | Elevator up | Input 4 |  |
| `O 5` | Elevator down | Input 5 |  |
| `O 6` | Box feeder | Input 6 |  |
| `O 7` | Turn | Input 7 |  |
| `O 8` | Push | Input 8 |  |
| `O 9` | Load belt | Input 9 |  |
| `O 10` | Clamp | Input 10 |  |
| `O 11` | Open plate | Input 11 |  |
| `O 12` | Warning light | Input 12 |  |
| `O 13` | Start light | Input 13 |  |
| `O 14` | Reset light | Input 14 |  |
| `O 15` | Stop light | Input 15 |  |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Boxes STEP TIME | `MB 101` |
| Stack STEP TIME | `MB 102` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- two pallets, each with two layers of two rows of three boxes
- both polarities of the sensors `Pallet loaded` and `Plate limit`
- STOP while the pusher moves, continuation with START
- E-STOP during the lift: START is refused until RESET
- manual mode
