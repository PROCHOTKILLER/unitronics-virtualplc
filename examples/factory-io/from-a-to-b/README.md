# From A to B

Moves a box along the conveyor and stops it in front of the sensor.

| | |
| :--- | :--- |
| Project | [`From A to B.vlp`](<From A to B.vlp>) |
| Controller | V350-35-R34 |
| Factory I/O scene | From A to B |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The conveyor runs until the box interrupts the beam of the sensor.
- When the box is taken away, the conveyor runs again and waits for the next one.
- The operation starts by itself 2 s after the scene goes to Run. This can be switched off on the HMI.

## Operation
- The scene has no START button. Use START, STOP and RESET on the HMI.
- STOP and alarms pause the sequence. START continues from the same step.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- While the operation is stopped, the actuators can be moved from the Manual screen.

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| AUTO START | `MB 42` | on | Start by itself 2 s after the scene goes to Run. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Sensor | Coil 0 | 0 = box in front of the sensor |
| `I 1` | FACTORY I/O (Running) | Coil 1 |  |
| `O 0` | Conveyor | Input 0 |  |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- the box stops at the sensor and is counted once
- STOP and START in the middle of the transport
- the conveyor starts again after the box is taken away
