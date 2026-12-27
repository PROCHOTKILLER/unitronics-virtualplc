# Elevator (Advanced)

A lift carries a box to three floors and collects items that arrive in random order.

| | |
| :--- | :--- |
| Project | [`Elevator (Advanced).vlp`](<Elevator (Advanced).vlp>) |
| Controller | V570 with snap-in V200-18-E62B + IO-AO6X |
| Factory I/O scene | Elevator (Advanced) |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The lift takes an empty box at floor 0 and goes to a floor where an item waits. The floors are served in turn.
- The conveyor of the floor feeds one item. It slides over the chute into the box.
- A full box goes down to floor 0 and leaves to the exit. `SEND BOX` on the HMI sends a box away before it is full.
- The lift knows its height from two sensors per floor: only the low one = just below, only the high one = just above, both = level.
- Near the wanted floor it goes slowly. It stops when both sensors see the platform.
- The two sensors on the platform may be on or off in their rest state. The program learns this state after the start.

| Sequence | Steps |
| :--- | :--- |
| Lift (`MI 49`) | 0 to floor 0, 1 clearing the platform, 2 waiting for a box, 3 box under the chutes, 4 waiting for an item, 5 to the floor, 6 item from the conveyor, 7 item falls into the box, 8 down with the box, 9 box to the exit, 10 back to floor 0 |

## Check or set in the real scene
- `Box back`: the box stops at the exit side of the platform. If the items miss it, raise this value until the box stands under the chutes.
- `Fall time`: the item must lie in the box before the lift moves. The default is an estimate.
- After a scene restart the program spends 8 s on clearing the platform before the first box comes in.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Items per box | `MI 100` | 5 | 1-20 |  |
| Fall time [0.1 s] | `MI 101` | 20 | 5-100 | From the end of the conveyor over the chute into the box. |
| Box back [0.1 s] | `MI 102` | 1 | 1-50 | Moves the box back from the exit side of the platform until it stands under the chutes. |
| Step limit [s] | `MI 103` | 30 | 20-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At 1 | Coil 0 | 0 = item at the end of conveyor 1 |
| `I 1` | At 2 | Coil 1 | 0 = item at the end of conveyor 2 |
| `I 2` | At 3 | Coil 2 | 0 = item at the end of conveyor 3 |
| `I 3` | At elevator | Coil 3 | 0 = box in front of the lift |
| `I 4` | At entry | Coil 4 | on the platform; the program learns which state means empty |
| `I 5` | At exit | Coil 5 | on the platform; the program learns which state means empty |
| `I 6` | At 0 (low) | Coil 6 |  |
| `I 7` | At 0 (high) | Coil 7 |  |
| `I 8` | At 1 (low) | Coil 8 |  |
| `I 9` | At 1 (high) | Coil 9 |  |
| `I 10` | At 2 (low) | Coil 10 |  |
| `I 11` | At 2 (high) | Coil 11 |  |
| `I 12` | At 3 (low) | Coil 12 |  |
| `I 13` | At 3 (high) | Coil 13 |  |
| `I 14` | Start | Coil 14 |  |
| `I 15` | Reset | Coil 15 |  |
| `I 16` | Stop | Coil 16 | normally closed |
| `I 17` | Emergency stop | Coil 17 | normally closed |
| `I 18` | Auto | Coil 18 |  |
| `I 19` | FACTORY I/O (Running) | Coil 19 |  |
| `O 0` | Conveyor 0 | Input 0 | brings the boxes |
| `O 1` | Conveyor 1 | Input 1 | items of floor 1 |
| `O 2` | Conveyor 2 | Input 2 | items of floor 2 |
| `O 3` | Conveyor 3 | Input 3 | items of floor 3 |
| `O 4` | Exit conveyor | Input 4 |  |
| `O 5` | Load | Input 5 | platform rollers forward: onto the lift and out of it to the exit |
| `O 6` | Unload | Input 6 | platform rollers backward |
| `O 7` | Up | Input 7 |  |
| `O 8` | Down | Input 8 |  |
| `O 9` | Slow | Input 9 |  |
| `O 10` | Warning light | Input 10 |  |
| `O 11` | Start light | Input 11 |  |
| `O 12` | Reset light | Input 12 |  |
| `O 13` | Stop light | Input 13 |  |
| `O 14` | Floor 1 | Input 14 | lift at floor 1 |
| `O 15` | Floor 2 | Input 15 | lift at floor 2 |
| `O 16` | Floor 3 | Input 16 | lift at floor 3 |
| `O 17` | Green 1 | Input 17 | an item waits |
| `O 18` | Yellow 1 | Input 18 | the lift goes to this floor or takes an item there |
| `O 19` | Red 1 | Input 19 | alarm |
| `O 20` | Green 2 | Input 20 | an item waits |
| `O 21` | Yellow 2 | Input 21 | the lift goes to this floor or takes an item there |
| `O 22` | Red 2 | Input 22 | alarm |
| `O 23` | Green 3 | Input 23 | an item waits |
| `O 24` | Yellow 3 | Input 24 | the lift goes to this floor or takes an item there |
| `O 25` | Red 3 | Input 25 | alarm |
| `MI 0` (AO 0) | Display | Input Reg 0 | items in the box |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Lift STEP TIME | `MB 101` |
| ITEM STAYS ON THE BELT | `MB 102` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- boxes with three items from all floors, both starting positions of the lift (between the floors)
- both polarities of the platform sensors
- STOP while the lift moves with a box, continuation with START
- E-STOP while the lift moves: START is refused until RESET
- a box sent away before it is full
- manual mode, the lift moved away by hand, continuation in automatic mode
