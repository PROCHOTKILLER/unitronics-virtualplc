# Filling Tank

Fills and empties a tank with timed valves.

| | |
| :--- | :--- |
| Project | [`Filling Tank.vlp`](<Filling Tank.vlp>) |
| Controller | V350-35-R34 |
| Factory I/O scene | Filling Tank |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- FILL opens the fill valve for the set time, DISCHARGE opens the discharge valve for the set time. The valves are never open together.
- The scene has no level sensor, so the program adds up the filling time. A tank that is already full is not filled again.
- The other button changes the direction immediately. After an interrupted discharge the program still assumes the old level, so the tank cannot overflow.
- AUTO CYCLE fills and discharges in turn.
- STOP closes both valves and START continues with the remaining time.

| Sequence | Steps |
| :--- | :--- |
| Tank (`MI 43`) | 0 waiting, 1 filling, 2 discharging |

## Check or set in the real scene
- Set the drain time so that the tank is really empty at the end of the discharge.
- RESET held for 3 s sets the assumed level to zero. Do it only with an empty tank.

## Operation
- The scene has no START button. Use START, STOP and RESET on the HMI.
- STOP and alarms pause the sequence. START continues from the same step.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- While the operation is stopped, the actuators can be moved from the Manual screen.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Fill time [s] | `MI 100` | 300 | 10-360 | The tank is full after about 38 s. |
| Drain time [s] | `MI 101` | 500 | 10-900 | Emptying slows down with the level. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| AUTO CYCLE | `MB 42` | off | Fill and discharge in turn without the buttons. |
| AUTO START | `MB 44` | on | Start by itself 2 s after the scene goes to Run. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Fill | Coil 0 |  |
| `I 1` | Discharge | Coil 1 | normally closed: 0 = pressed |
| `I 2` | FACTORY I/O (Running) | Coil 2 |  |
| `O 0` | Fill valve | Input 0 |  |
| `O 1` | Filling | Input 1 |  |
| `O 2` | Discharge valve | Input 2 |  |
| `O 3` | Discharging | Input 3 |  |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- the tank fills for the set time and does not overflow, also when FILL is pressed again
- STOP keeps the remaining time
- the direction changes during filling
- the valves are never open together, the automatic cycle repeats
