# Elevator (Basic)

Two lifts carry pallets over three floors: the left one up, the right one down to the exit.

| | |
| :--- | :--- |
| Project | [`Elevator (Basic).vlp`](<Elevator (Basic).vlp>) |
| Controller | V570 with snap-in V200-18-E62B |
| Factory I/O scene | Elevator (Basic) |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The left lift takes a pallet from the entry and brings it to the next free floor. Each floor holds one pallet.
- The right lift takes the pallets from the floors in turn and brings them to the exit. Both lifts work at the same time.
- A lift knows its height from two sensors per floor: only the low one = just below, only the high one = just above, both = level.
- Near the wanted floor it goes slowly. It stops when both sensors see the platform.
- The switches `USE FLOOR` take a floor out of use. A pallet that is already there is still taken away.
- The two sensors on each platform may be on or off in their rest state. The program learns this state after the start.

| Sequence | Steps |
| :--- | :--- |
| Left lift (`MI 49`) | 0 to floor 0, 1 clearing the platform, 2 waiting for a pallet, 3 waiting for a free floor, 4 to the floor, 5 pallet to the floor, 6 back to floor 0 |
| Right lift (`MI 52`) | 0 to floor 0, 1 clearing the platform, 2 waiting for a pallet, 3 to the floor, 4 pallet onto the platform, 5 down to floor 0, 6 pallet to the exit |

## Check or set in the real scene
- After a scene restart the program spends about 10 s on clearing the platforms and the floors before the first pallet goes up.
- Check that the platform is level with the conveyors when both sensors of a floor are on.
- Check that only one pallet at a time gets onto the left platform.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Step limit [s] | `MI 100` | 30 | 15-240 | Longest time of one step before the alarm. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| USE FLOOR 0 | `MB 40` | on | The left lift sends pallets to floor 0. |
| USE FLOOR 1 | `MB 41` | on | The left lift sends pallets to floor 1. |
| USE FLOOR 2 | `MB 42` | on | The left lift sends pallets to floor 2. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At entry | Coil 0 | 0 = pallet at the sensor |
| `I 1` | At entry left | Coil 1 | on the platform; the program learns which state means empty |
| `I 2` | At exit left | Coil 2 | on the platform; the program learns which state means empty |
| `I 3` | At entry 0 | Coil 3 | 0 = pallet at the sensor |
| `I 4` | At exit 0 | Coil 4 | 0 = pallet at the sensor |
| `I 5` | At entry right | Coil 5 | on the platform; the program learns which state means empty |
| `I 6` | At exit right | Coil 6 | on the platform; the program learns which state means empty |
| `I 7` | At exit | Coil 7 | 0 = pallet at the sensor |
| `I 8` | At entry 1 | Coil 8 | 0 = pallet at the sensor |
| `I 9` | At exit 1 | Coil 9 | 0 = pallet at the sensor |
| `I 10` | At entry 2 | Coil 10 | 0 = pallet at the sensor |
| `I 11` | At exit 2 | Coil 11 | 0 = pallet at the sensor |
| `I 12` | At left low 0 | Coil 12 |  |
| `I 13` | At left high 0 | Coil 13 |  |
| `I 14` | At left low 1 | Coil 14 |  |
| `I 15` | At left high 1 | Coil 15 |  |
| `I 16` | At left low 2 | Coil 16 |  |
| `I 17` | At left high 2 | Coil 17 |  |
| `I 18` | At right low 0 | Coil 18 |  |
| `I 19` | At right high 0 | Coil 19 |  |
| `I 20` | At right low 1 | Coil 20 |  |
| `I 21` | At right high 1 | Coil 21 |  |
| `I 22` | At right low 2 | Coil 22 |  |
| `I 23` | At right high 2 | Coil 23 |  |
| `I 24` | Start | Coil 24 |  |
| `I 25` | Reset | Coil 25 |  |
| `I 26` | Stop | Coil 26 | normally closed |
| `I 27` | Emergency stop | Coil 27 | normally closed |
| `I 28` | Auto | Coil 28 |  |
| `I 29` | FACTORY I/O (Running) | Coil 29 |  |
| `O 0` | Entry conveyor | Input 0 |  |
| `O 1` | Unload left | Input 1 | reverse; only in manual mode |
| `O 2` | Load left | Input 2 | forward: onto the lift and out of it to the floor |
| `O 3` | Conveyor 0 | Input 3 |  |
| `O 4` | Unload right | Input 4 | reverse; only in manual mode |
| `O 5` | Load right | Input 5 | forward: onto the lift and out of it to the exit |
| `O 6` | Exit conveyor | Input 6 |  |
| `O 7` | Left up | Input 7 |  |
| `O 8` | Left slow | Input 8 |  |
| `O 9` | Left down | Input 9 |  |
| `O 10` | Right up | Input 10 |  |
| `O 11` | Right slow | Input 11 |  |
| `O 12` | Right down | Input 12 |  |
| `O 13` | Conveyor 1 | Input 13 |  |
| `O 14` | Conveyor 2 | Input 14 |  |
| `O 15` | Left warning | Input 15 |  |
| `O 16` | Right warning | Input 16 |  |
| `O 17` | Green 0 | Input 17 |  |
| `O 18` | Yellow 0 | Input 18 |  |
| `O 19` | Red 0 | Input 19 |  |
| `O 20` | B green | Input 20 |  |
| `O 21` | B yellow | Input 21 |  |
| `O 22` | B red | Input 22 |  |
| `O 23` | C green | Input 23 |  |
| `O 24` | C yellow | Input 24 |  |
| `O 25` | C red | Input 25 |  |
| `O 26` | Start light | Input 26 |  |
| `O 27` | Reset light | Input 27 |  |
| `O 28` | Stop light | Input 28 |  |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Left lift STEP TIME | `MB 101` |
| Right lift STEP TIME | `MB 102` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- eight pallets over all three floors, both lifts starting between the floors
- both polarities of the platform sensors
- STOP while a lift moves with a pallet, continuation with START
- E-STOP while a lift moves: START is refused until RESET
- one floor out of use
- manual mode, a lift moved away by hand, continuation in automatic mode
