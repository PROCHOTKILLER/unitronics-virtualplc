# Converge Station

Joins two conveyors into one with two chain transfers.

| | |
| :--- | :--- |
| Project | [`Converge Station.vlp`](<Converge Station.vlp>) |
| Controller | V350-35-T38 + IO-AO6X |
| Factory I/O scene | Converge Station |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- Each conveyor brings its item to the entry sensor and waits there.
- An item from path 1 drives straight over transfer 1 to the exit.
- An item from path 2 stops on transfer 2, goes sideways to transfer 1 and leaves from there.
- Only one item at a time is on the transfers. The next one starts when the exit sensor is free again.
- When items wait on both paths, the paths take turns.

| Sequence | Steps |
| :--- | :--- |
| Converging (`MI 44`) | 0 waiting for an item, 1 path 1: onto transfer 1, 2 to the exit, 3 item leaving, 4 path 2: onto transfer 2, 5 path 2: item stops, 6 path 2: over to transfer 1 |

## Check or set in the real scene
- The direction of `Transfer left 1` and `Transfer left 2`: from path 2 towards path 1. Check it first from the Manual screen.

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
| ALTERNATE | `MB 41` | on | When items wait on both paths: on = the paths take turns, off = path 1 goes first. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At entry 1 | Coil 0 |  |
| `I 1` | At entry 2 | Coil 1 |  |
| `I 2` | At transfer 1 | Coil 2 |  |
| `I 3` | At transfer 2 | Coil 3 |  |
| `I 4` | At exit | Coil 4 |  |
| `I 5` | Start | Coil 5 |  |
| `I 6` | Reset | Coil 6 |  |
| `I 7` | Stop | Coil 7 | normally closed |
| `I 8` | Emergency stop | Coil 8 | normally closed |
| `I 9` | Auto | Coil 9 |  |
| `I 10` | FACTORY I/O (Running) | Coil 10 |  |
| `O 0` | Conveyor 1 | Input 0 |  |
| `O 1` | Load 1 | Input 1 | transfer 1 forward, to the exit |
| `O 2` | Unload 1 | Input 2 | transfer 1 backward, only from the Manual screen |
| `O 3` | Transfer right 1 | Input 3 | only from the Manual screen |
| `O 4` | Transfer left 1 | Input 4 |  |
| `O 5` | Conveyor 2 | Input 5 |  |
| `O 6` | Load 2 | Input 6 | transfer 2 forward |
| `O 7` | Unload 2 | Input 7 | transfer 2 backward, only from the Manual screen |
| `O 8` | Transfer right 2 | Input 8 | only from the Manual screen |
| `O 9` | Transfer left 2 | Input 9 |  |
| `O 10` | Exit conveyor | Input 10 |  |
| `O 11` | Start light | Input 11 |  |
| `O 12` | Reset light | Input 12 |  |
| `O 13` | Stop light | Input 13 |  |
| `MI 0` (AO 0) | Counter | Input Reg 0 | number of items on the exit conveyor |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Converging STEP TIME | `MB 101` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- items from both paths leave in turns, never two on the transfers
- path 1 first when ALTERNATE is off
- pallets almost as long as the distance between the entry sensor and the transfer sensor
- STOP while an item goes sideways, continuation with START
- E-STOP: START is refused until RESET
- manual mode
