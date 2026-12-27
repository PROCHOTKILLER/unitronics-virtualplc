# Sorting by Height (Basic)

Sorts boxes on pallets by height with a light curtain and a chain transfer.

| | |
| :--- | :--- |
| Project | [`Sorting by Height (Basic).vlp`](<Sorting by Height (Basic).vlp>) |
| Controller | V350-35-R34 + IO-AO6X |
| Factory I/O scene | Sorting by Height (Basic) |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- While the pallet passes the light curtain, the program remembers whether the upper beam was interrupted.
- The pallet stops on the transfer when the sensor `Loaded` sees it, and goes sideways to its exit.
- The next pallet waits in front of the light curtain until the transfer is free.
- The HMI selects the side for the high boxes.
- Alarms: pallet without a box, exit occupied for more than 10 s.

| Sequence | Steps |
| :--- | :--- |
| Sorting (`MI 44`) | 0 waiting for a pallet, 1 onto the transfer, 2 to the left, 3 leaving to the left, 4 to the right, 5 leaving to the right |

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

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| HIGH BOXES | `MB 43` | off | Side for the high boxes; the low ones go to the other side. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | High sensor | Coil 0 |  |
| `I 1` | Low sensor | Coil 1 |  |
| `I 2` | Pallet sensor | Coil 2 |  |
| `I 3` | Loaded | Coil 3 |  |
| `I 4` | At left entry | Coil 4 | 1 = no pallet |
| `I 5` | At left exit | Coil 5 | 1 = no pallet |
| `I 6` | At right entry | Coil 6 | 1 = no pallet |
| `I 7` | At right exit | Coil 7 | 1 = no pallet |
| `I 8` | Start | Coil 8 |  |
| `I 9` | Reset | Coil 9 |  |
| `I 10` | Stop | Coil 10 | normally closed |
| `I 11` | Emergency stop | Coil 11 | normally closed |
| `I 12` | Auto | Coil 12 |  |
| `I 13` | FACTORY I/O (Running) | Coil 13 |  |
| `O 0` | Conveyor entry | Input 0 |  |
| `O 1` | Load | Input 1 | transfer: rollers forward |
| `O 2` | Unload | Input 2 | transfer: rollers backward, only from the Manual screen |
| `O 3` | Transf. left | Input 3 |  |
| `O 4` | Transf. right | Input 4 |  |
| `O 5` | Conveyor left | Input 5 |  |
| `O 6` | Conveyor right | Input 6 |  |
| `O 7` | Start light | Input 7 |  |
| `O 8` | Reset light | Input 8 |  |
| `O 9` | Stop light | Input 9 |  |
| `MI 0` (AO 0) | Counter | Input Reg 0 | sorted boxes |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| PALLET WITHOUT A BOX | `MB 101` |
| LEFT EXIT BLOCKED | `MB 102` |
| RIGHT EXIT BLOCKED | `MB 103` |
| Sorting STEP TIME | `MB 104` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- six boxes of both heights, each at the right exit
- change of the side for the high boxes
- STOP on the transfer, continuation with START, manual mode
- E-STOP: START is refused until RESET
