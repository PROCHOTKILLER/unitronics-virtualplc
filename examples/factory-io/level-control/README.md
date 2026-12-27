# Level Control

Holds the level of a tank, or the flow out of it, with a PI controller written in ladder logic.

| | |
| :--- | :--- |
| Project | [`Level Control.vlp`](<Level Control.vlp>) |
| Controller | V350-35-R34 + IO-AI4-AO2 + IO-AO6X |
| Factory I/O scene | Level Control |
| Driver | Modbus TCP/IP Client, `127.0.0.1:502`, all offsets 0, **scale 100** |

Start-up of virtualplc and of the driver is described in the [list of examples](../README.md).

## How it works
- The setpoint comes from the knob on the panel. The panel displays show setpoint and actual value in percent.
- LEVEL mode: the fill valve holds the level while the discharge valve is open by a fixed amount.
- FLOW mode: the discharge valve holds the flow, and the fill valve keeps the tank about half full.
- The controller runs every 0.1 s. It stops integrating when the valve is fully open or closed.
- STOP closes both valves. While stopped, the valves can be opened from the Manual screen.

## Check or set in the real scene
- Gains and integral times on the Setup screen. The defaults are calculated for the tank data in the Factory I/O manual.

## Operation
- START, STOP and RESET work from the panel of the scene and from the HMI.
- STOP pauses the sequence. START continues from the same step.
- An alarm pauses the sequence as well and the Reset light flashes: remove the cause, press RESET, then START.
- RESET acknowledges alarms. RESET held for 3 s while stopped resets the sequence. It is also reset when the scene goes from Edit to Run.
- While the operation is stopped, the actuators can be moved from the Manual screen.

| Setting | Operand | Default | Range | |
| :--- | :--- | ---: | :--- | :--- |
| Discharge [%] | `MI 100` | 300 | 0-1000 | LEVEL mode: opening of the discharge valve. |
| Level gain | `MI 101` | 8 | 1-30 | Percent of valve opening for one percent of deviation. |
| Level Ti [s] | `MI 102` | 20 | 5-300 | Integral time. |
| Flow gain [0.1] | `MI 103` | 3 | 1-20 | As above, in tenths. |
| Flow Ti [s] | `MI 104` | 1 | 1-300 | Integral time. The flow follows the valve at once, so it can be short. |
| Highest SP [%] | `MI 105` | 900 | 100-950 | LEVEL mode: limit for the setpoint knob. |
| Level alarm [%] | `MI 106` | 970 | 500-1000 | The alarm closes the fill valve and opens the discharge valve. |

| Switch | Operand | Default | |
| :--- | :--- | :--- | :--- |
| MODE | `MB 40` | off | LEVEL: the fill valve holds the level. FLOW: the discharge valve holds the flow. |

## I/O map

| Controller | Factory I/O tag | Modbus | |
| :--- | :--- | :--- | :--- |
| `I 0` | Start | Coil 0 |  |
| `I 1` | Reset | Coil 1 |  |
| `I 2` | Stop | Coil 2 | normally closed |
| `I 3` | FACTORY I/O (Running) | Coil 3 |  |
| `O 0` | Start light | Input 0 |  |
| `O 1` | Reset light | Input 1 |  |
| `O 2` | Stop light | Input 2 |  |
| `MI 10` (AI 0) | Level meter | Holding Reg 0 |  |
| `MI 11` (AI 1) | Flow meter | Holding Reg 1 | flow through the discharge valve |
| `MI 12` (AI 2) | Setpoint | Holding Reg 2 |  |
| `MI 0` (AO 0) | Fill valve | Input Reg 0 |  |
| `MI 1` (AO 1) | Discharge valve | Input Reg 1 |  |
| `MI 2` (AO 2) | SP | Input Reg 2 | percent |
| `MI 3` (AO 3) | PV | Input Reg 3 | percent |

## Alarms

| Text on the HMI | Operand |
| :--- | :--- |
| LEVEL TOO HIGH | `MB 100` |

## Tested
Run in virtualplc against a simplified model of the scene ([`test.ps1`](test.ps1)), not in Factory I/O itself:
- level control: rise to the setpoint, change of the setpoint and of the discharge, small overshoot
- flow control and the change between the modes
- STOP, level alarm with draining, manual valves
