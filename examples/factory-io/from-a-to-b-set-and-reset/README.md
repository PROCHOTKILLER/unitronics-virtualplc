# From A to B (Set and Reset)

Moves a box from sensor A to sensor B with a set/reset memory bit.

| | |
| :--- | :--- |
| Project | [`From A to B (Set and Reset).vlp`](<From A to B (Set and Reset).vlp>) |
| Controller | V350-35-R34 |
| Factory I/O scene | From A to B (Set and Reset) |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- A box at A sets the transport bit, a box at B resets it. The bit keeps the conveyor running while the box is between the sensors.
- The reset has priority: while a box stands at B, the next box waits at A.
- The operation starts by itself 2 s after the scene goes to Run. This can be switched off on the HMI.

## Operation
- The scene has no START button. Use START, STOP and RESET on the HMI.
- STOP and alarms pause the sequence. START continues from the same step.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- While the operation is stopped, the actuators can be moved from the Manual screen.

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| AUTO START | `MB 44` | on | Start by itself 2 s after the scene goes to Run. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Sensor A | Coil 0 | 0 = box in front of the sensor |
| `I 1` | Sensor B | Coil 1 | 0 = box in front of the sensor |
| `I 2` | FACTORY I/O (Running) | Coil 2 |  |
| `O 0` | Conveyor | Input 0 |  |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- the box leaves A, stops at B and is counted once
- STOP and START while the box is between the sensors
- the next box waits at A until B is free
