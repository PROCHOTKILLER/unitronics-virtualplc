# Separating Station

Sorts blue and green parts that arrive mixed on two lanes: blue to conveyor 1, green to conveyor 2.

| | |
| :--- | :--- |
| Project | [`Separating Station.vlp`](<Separating Station.vlp>) |
| Controller | V350-35-R34 + IO-AI4-AO2 + IO-AO6X |
| Factory I/O scene | Separating Station |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- Each entry conveyor stops its part at the capacitive sensor, under the vision sensor. The program remembers the code of the part.
- A part of the right colour drives straight on. Both lanes can do this at the same time.
- A part of the other colour stops in front of the pusher and is pushed to the other conveyor, but only while no part is moving there.
- Lane 1 has priority when both lanes want to push.
- A code outside 1-6 stops the station with an alarm.

| Sequence | Steps |
| :--- | :--- |
| Lane 1 (`MI 52`) | 0 feeding, 1 part at the sensor, 2 straight on, 3 part leaving, 4 to the pusher, 5 pushing, 6 pusher back, 7 over to the other lane, 8 part leaving there |
| Lane 2 (`MI 55`) | 0 feeding, 1 part at the sensor, 2 straight on, 3 part leaving, 4 to the pusher, 5 pushing, 6 pusher back, 7 over to the other lane, 8 part leaving there |

## Check or set in the real scene
- Both vision sensors in the scene are set to All Numerical: 1-3 = blue, 4-6 = green.
- Setting `To pusher`: the part has to stop in the middle of the pusher.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP and alarms pause the sequence. START continues from the same step.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- While the operation is stopped, the actuators can be moved from the Manual screen.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| To pusher [0.1 s] | `MI 100` | 6 | 2-20 | Travel from sensor 1 or 2 to the middle of the pusher. The part also stops at the pusher exit sensor. |
| Step limit [s] | `MI 101` | 30 | 5-240 | Longest time of one step before the alarm. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Sensor 1 | Coil 0 |  |
| `I 1` | Pusher 1 front | Coil 1 |  |
| `I 2` | Pusher 1 back | Coil 2 |  |
| `I 3` | At pusher 1 exit | Coil 3 |  |
| `I 4` | Sensor 2 | Coil 4 |  |
| `I 5` | Pusher 2 front | Coil 5 |  |
| `I 6` | Pusher 2 back | Coil 6 |  |
| `I 7` | At pusher 2 exit | Coil 7 |  |
| `I 8` | Start | Coil 8 |  |
| `I 9` | Reset | Coil 9 |  |
| `I 10` | Stop | Coil 10 | normally closed |
| `I 11` | Emergency stop | Coil 11 | normally closed |
| `I 12` | FACTORY I/O (Running) | Coil 12 |  |
| `O 0` | Entry conveyor 1 | Input 0 |  |
| `O 1` | Pusher 1 | Input 1 | pushes from conveyor 1 to conveyor 2 |
| `O 2` | Conveyor 1 | Input 2 | blue parts |
| `O 3` | Entry conveyor 2 | Input 3 |  |
| `O 4` | Pusher 2 | Input 4 | pushes from conveyor 2 to conveyor 1 |
| `O 5` | Conveyor 2 | Input 5 | green parts |
| `O 6` | Start light | Input 6 |  |
| `O 7` | Reset light | Input 7 |  |
| `O 8` | Stop light | Input 8 |  |
| `MI 10` (AI 0) | Vision sensor 1 | Holding Reg 0 | part code of the sensor |
| `MI 11` (AI 1) | Vision sensor 2 | Holding Reg 1 | part code of the sensor |
| `MI 0` (AO 0) | Counter 1 | Input Reg 0 | blue parts |
| `MI 1` (AO 1) | Counter 2 | Input Reg 1 | green parts |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| Lane 1 STEP TIME | `MB 100` |
| Lane 2 STEP TIME | `MB 101` |
| LANE 1: UNKNOWN PART | `MB 102` |
| LANE 2: UNKNOWN PART | `MB 103` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- twelve mixed parts, every colour on its own conveyor, no collision of a pushed part
- STOP while a pusher is out, E-STOP, continuation with START
- alarm for an unknown part and its reset, manual mode
