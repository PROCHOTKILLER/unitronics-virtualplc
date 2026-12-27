# Sorting by Height (Advanced)

Sorts boxes on pallets by height with a light curtain and a turntable.

| | |
| :--- | :--- |
| Project | [`Sorting by Height (Advanced).vlp`](<Sorting by Height (Advanced).vlp>) |
| Controller | V350-35-T38 + IO-AO6X |
| Factory I/O scene | Sorting by Height (Advanced) |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- Several pallets travel between the light curtain and the turntable. The program keeps the height of each box in a queue.
- The feeder keeps a gap between two pallets, so that the sensors see each pallet separately.
- The turntable takes a pallet, turns by 90 degrees and rolls it to the left or to the right.
- The HMI selects the side for the high boxes.
- If a pallet arrives at the wrong side, the station stops with an alarm. Change the switch `LOAD ROLLS`, press RESET and START: the pallet rolls back to the right side.
- Alarms: pallet without a box, wrong side, exit occupied for more than 10 s.

| Sequence | Steps |
| :--- | :--- |
| Turntable (`MI 49`) | 0 waiting for a pallet, 1 onto the table, 2 turning, 3 to the exit conveyor, 4 leaving the table, 5 turning back |

## Check or set in the real scene
- Switch `LOAD ROLLS`: the direction of the turntable rollers after the turn was not checked in the real scene.
- A sequence reset clears the queue. Restart the scene, or take the pallets off the entry conveyor.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Gap [0.1 s] | `MI 100` | 12 | 5-40 | Run of the entry conveyor between two pallets; keeps them apart. |
| Step limit [s] | `MI 101` | 30 | 5-240 | Longest time of one step before the alarm. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| HIGH BOXES | `MB 47` | off | Side for the high boxes; the low ones go to the other side. |
| LOAD ROLLS | `MB 48` | off | Side to which the output `Load` moves a pallet when the table is turned by 90 degrees. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At entry | Coil 0 |  |
| `I 1` | Low box | Coil 1 |  |
| `I 2` | High box | Coil 2 |  |
| `I 3` | At turntable entry | Coil 3 |  |
| `I 4` | At load position | Coil 4 |  |
| `I 5` | At unload position | Coil 5 |  |
| `I 6` | At front | Coil 6 | pallet at the front end of the turntable |
| `I 7` | At right entry | Coil 7 |  |
| `I 8` | At left entry | Coil 8 |  |
| `I 9` | At right exit | Coil 9 |  |
| `I 10` | At left exit | Coil 10 |  |
| `I 11` | Start | Coil 11 |  |
| `I 12` | Reset | Coil 12 |  |
| `I 13` | Stop | Coil 13 | normally closed |
| `I 14` | Emergency stop | Coil 14 | normally closed |
| `I 15` | Auto | Coil 15 |  |
| `I 16` | FACTORY I/O (Running) | Coil 16 |  |
| `O 0` | Feeder conveyor | Input 0 |  |
| `O 1` | Entry conveyor | Input 1 |  |
| `O 2` | Load | Input 2 | turntable rollers forward |
| `O 3` | Unload | Input 3 | turntable rollers backward |
| `O 4` | Turn | Input 4 | 1 = 90 degrees |
| `O 5` | Left conveyor | Input 5 |  |
| `O 6` | Right conveyor | Input 6 |  |
| `O 7` | Green indicator | Input 7 |  |
| `O 8` | Yellow indicator | Input 8 |  |
| `O 9` | Red indicator | Input 9 |  |
| `O 10` | Start light | Input 10 |  |
| `O 11` | Reset light | Input 11 |  |
| `O 12` | Stop light | Input 12 |  |
| `MI 0` (AO 0) | Counter | Input Reg 0 | sorted boxes |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Turntable STEP TIME | `MB 101` |
| PALLET WITHOUT A BOX | `MB 102` |
| WRONG SIDE: LOAD ROLLS | `MB 103` |
| LEFT EXIT BLOCKED | `MB 104` |
| RIGHT EXIT BLOCKED | `MB 105` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- eight boxes of both heights with up to four pallets in the queue, each at the right exit
- wrong direction of the rollers: alarm, correction with the switch, the pallet still reaches the right exit
- STOP while the table turns, continuation with START, manual mode
- E-STOP: START is refused until RESET
