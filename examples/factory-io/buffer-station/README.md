# Buffer Station

Collects boxes in front of a stop blade and releases the batch one box at a time.

| | |
| :--- | :--- |
| Project | [`Buffer Station.vlp`](<Buffer Station.vlp>) |
| Controller | V350-35-R34 + IO-AI4-AO2 + IO-AO6X |
| Factory I/O scene | Buffer Station |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

> **Set the driver scale to 100.** The scene is saved with scale 1, which would limit the conveyors and the speed knob to whole volts.

## How it works
- The buffer fills at the speed set with the knob on the panel. Boxes are counted at the buffer entry.
- When the batch is complete, the conveyor lets the boxes close up to the blade.
- For each box the blade goes down. The fast exit conveyor pulls the box away from the next one. The buffer conveyor stops as soon as the sensor in front of the blade sees the gap, and the blade comes up.
- The next box is released when the previous one has passed the exit sensor.
- Boxes that enter during the release belong to the next batch.
- A queue that reaches back to the entry sensor for 3 s also starts a release, because boxes that touch each other cannot be counted.

| Sequence | Steps |
| :--- | :--- |
| Buffer (`MI 47`) | 0 filling, 1 closing up, 2 releasing a box, 3 gap behind the box, 4 raising the blade, 5 box to the exit, 6 box leaving, 7 next box to the blade |

## Check or set in the real scene
- The speed knob: at zero the buffer does not fill. The HMI shows it in red.
- If two boxes leave together, lower the release speed.
- After RESET held for 3 s the program assumes an empty buffer. Remove the boxes or restart the scene.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- The E-STOP is an alarm: release the button, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- With the selector outside AUTO, the actuators can be moved from the Manual screen. Hold RESET first when the sequence was interrupted, otherwise clamps and grippers keep their state.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Boxes in batch | `MI 100` | 5 | 1-5 | The buffer releases its boxes when it holds this many. |
| Release speed [V] | `MI 101` | 200 | 50-500 | Buffer conveyor while boxes are released. Too fast: two boxes leave together. |
| Exit speed [V] | `MI 102` | 1000 | 300-1000 | Exit conveyor; it has to be clearly faster than the release speed. |
| Step limit [s] | `MI 103` | 30 | 5-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | At buffer entry | Coil 0 |  |
| `I 1` | At buffer exit | Coil 1 | 1 = no box |
| `I 2` | At exit | Coil 2 | 1 = no box |
| `I 3` | Start | Coil 3 |  |
| `I 4` | Reset | Coil 4 |  |
| `I 5` | Stop | Coil 5 | normally closed |
| `I 6` | Auto | Coil 6 |  |
| `I 7` | Emergency stop | Coil 7 | normally closed |
| `I 8` | FACTORY I/O (Running) | Coil 8 |  |
| `O 0` | Stop blade | Input 0 | 1 = raised |
| `O 1` | Start light | Input 1 |  |
| `O 2` | Reset light | Input 2 |  |
| `O 3` | Stop light | Input 3 |  |
| `MI 10` (AI 0) | Buffer Vel. | Holding Reg 0 |  |
| `MI 0` (AO 0) | Buffer conveyor | Input Reg 0 |  |
| `MI 1` (AO 1) | Exit conveyor | Input Reg 1 |  |
| `MI 2` (AO 2) | Counter | Input Reg 2 | boxes in the buffer |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| EMERGENCY STOP | `MB 100` |
| Buffer STEP TIME | `MB 101` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- two batches; boxes pass the exit one by one and the blade never comes up under a box
- STOP during a release, continuation with START
- E-STOP: START is refused until RESET
- speed knob at zero, manual mode
