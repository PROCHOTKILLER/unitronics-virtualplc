# Automated Warehouse

A stacker crane stores pallets in a rack with 54 cells and retrieves them, with a map of the occupied cells.

| | |
| :--- | :--- |
| Project | [`Automated Warehouse.vlp`](<Automated Warehouse.vlp>) |
| Controller | V350-35-R34 + IO-AO6X |
| Factory I/O scene | Automated Warehouse |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 1** |
| |  |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- A pallet that stands at Load is stored in the next free cell.
- When the rack holds as many pallets as the stock limit, the oldest pallet is retrieved before the next one is stored. With `INTAKE` off the rack is emptied.
- The Map screen shows the rack. `RETRIEVE` fetches the pallet of the entered cell; an empty cell is refused.
- A retrieved pallet waits on the crane until the exit is free. The exit conveyors run until the pallet has left.
- The crane gets the target 0 (stop) in a pause and always when the forks are not in the middle. The forks and the lift keep their position in a pause.
- `ABORT CYCLE` works while stopped and ends the cycle of the crane. Take the pallet off the platform first.

| Sequence | Steps |
| :--- | :--- |
| Crane (`MI 48`) | 0 waiting at rest, 10 to Load, 11 forks out to Load, 12 lift up with the pallet, 13 forks in, 14 to the cell, 15 forks out into the cell, 16 lift down, 17 forks in, 30 to the cell, 31 forks out into the cell, 32 lift up with the pallet, 33 forks in, 34 to rest and waiting for a free exit, 35 forks out to Unload, 36 lift down, 37 forks in |

## Check or set in the real scene
- The map only knows what the program itself has stored. Pallets moved by hand, or removed by Edit mode, are not noticed.
- The travel through all 54 cells takes several minutes. Raise the time scale of Factory I/O to see the full rack sooner.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence and empties the map of the rack.
- The sequence and the map are kept when the scene or the controller is restarted. **After the scene was in Edit mode, hold RESET for 3 s**, as Factory I/O then starts with empty racks.
- The button `Map` on the Main screen opens the rack: one field per cell, `MB 400` = cell 1 up to `MB 453` = cell 54.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Stock limit | `MI 100` | 10 | 1-54 | From this number of pallets on, each new pallet is preceded by the retrieval of the oldest one. |
| Cell to retrieve | `MI 101` | 1 | 1-54 | For the button RETRIEVE on the map screen. |
| Step limit [s] | `MI 102` | 30 | 15-240 | Longest time of one step before the alarm. |
| Manual: position | `MI 103` | 55 | 0-55 | For the button GO TO on the Manual screen: 1-54 = cell, 55 = rest position. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| INTAKE | `MB 73` | on | Stores arriving pallets. When it is off, the rack is emptied. |
| OUTPUT | `MB 74` | on | Allows retrieval. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At Entry | Coil 0 | 0 = pallet |
| `I 1` | At Load | Coil 1 | 0 = pallet in front of the crane |
| `I 2` | At Left | Coil 2 | forks fully out to the conveyors in front |
| `I 3` | At Middle | Coil 3 | forks in |
| `I 4` | At Right | Coil 4 | forks fully out to the rack |
| `I 5` | At Unload | Coil 5 | 0 = pallet |
| `I 6` | At Exit | Coil 6 | 0 = pallet |
| `I 7` | Moving X | Coil 7 |  |
| `I 8` | Moving Z | Coil 8 | also on while the lift of the platform moves |
| `I 9` | Start | Coil 9 |  |
| `I 10` | Reset | Coil 10 |  |
| `I 11` | Stop | Coil 11 | normally closed |
| `I 12` | Emergency stop | Coil 12 | normally closed |
| `I 13` | Auto | Coil 13 |  |
| `I 14` | FACTORY I/O (Running) | Coil 14 |  |
| `O 0` | Entry Conveyor | Input 0 |  |
| `O 1` | Load Conveyor | Input 1 |  |
| `O 2` | Forks Left | Input 2 | without a signal the forks return to the middle |
| `O 3` | Forks Right | Input 3 | without a signal the forks return to the middle |
| `O 4` | Lift | Input 4 |  |
| `O 5` | Unload Conveyor | Input 5 |  |
| `O 6` | Exit Conveyor | Input 6 |  |
| `O 7` | Start light | Input 7 |  |
| `O 8` | Reset light | Input 8 |  |
| `O 9` | Stop light | Input 9 |  |
| `MI 0` (AO 0) | Target Position | Input Reg 0 | 1-54 = cell, 55 = rest position at the conveyors, 0 = stop |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Crane STEP TIME | `MB 101` |
| TRAVEL WITH FORKS OUT | `MB 102` |
| NO PALLET AT EXIT | `MB 103` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- storing, retrieving the oldest pallet at the stock limit, order from the map screen, order of an empty cell
- STOP while the crane carries a pallet, E-STOP: START is refused until RESET
- a jam of the forks with the step time alarm, ABORT CYCLE
- restart of the scene connection with a pallet on the crane: the cycle and the map are kept
- manual mode: forks, lift and travel to a cell
- RESET held for 3 s empties the map
- full rack: no more pallets are taken; a jam of the exit gives the alarm
