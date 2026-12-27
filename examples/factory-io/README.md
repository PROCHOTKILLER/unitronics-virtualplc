# Factory I/O examples

A complete VisiLogic project for each of the 21 scenes that come with Factory I/O. Every project contains the hardware configuration, the ladder logic with comments, the operand descriptions and the HMI screens. The projects run in virtualplc without a controller.

| Scene | What the program does | Controller |
| :--- | :--- | :--- |
| [From A to B](from-a-to-b/README.md) | Moves a box along the conveyor and stops it in front of the sensor | V350-35-R34 |
| [From A to B (Set and Reset)](from-a-to-b-set-and-reset/README.md) | The same with two sensors and a set/reset memory bit | V350-35-R34 |
| [Filling Tank](filling-tank/README.md) | Fills and empties a tank with timed valves | V350-35-R34 |
| [Queue of Items](queue-of-items/README.md) | Collects three boxes and unloads them together | V350-35-R34 |
| [Assembler](assembler/README.md) | Puts a lid onto each base with a two-axis arm | V350-35-R34 |
| [Assembler (Analog)](assembler-analog/README.md) | The same with an arm positioned by 0-10 V signals | V350-35-R34 |
| [Automated Warehouse](automated-warehouse/README.md) | Stacker crane, rack with 54 cells, stock limit, orders and a map of the rack | V350-35-R34 |
| [Buffer Station](buffer-station/README.md) | Collects boxes and releases the batch one box at a time | V350-35-R34 |
| [Converge Station](converge-station/README.md) | Joins two conveyors with two chain transfers | V350-35-T38 |
| [Elevator (Basic)](elevator-basic/README.md) | Two lifts carry pallets over three floors | V570 |
| [Elevator (Advanced)](elevator-advanced/README.md) | A lift collects items that arrive in random order on three floors | V570 |
| [Level Control](level-control/README.md) | Controls the level or the flow with a PI controller written in ladder logic | V350-35-R34 |
| [Palletizer](palletizer/README.md) | Stacks boxes in layers on pallets | V350-35-T38 |
| [Pick & Place (Basic)](pick-and-place-basic/README.md) | Moves items between two conveyors with a two-axis arm | V350-35-R34 |
| [Pick & Place XYZ](pick-and-place-xyz/README.md) | Loads boxes onto pallets with a three-axis arm and taught positions | V350-35-R34 |
| [Production Line](production-line/README.md) | Makes the same number of lids and bases with two machining centers | V350-35-T38 |
| [Separating Station](separating-station/README.md) | Sorts mixed blue and green parts from two lanes | V350-35-R34 |
| [Sorting by Height (Basic)](sorting-by-height-basic/README.md) | Sorts boxes on pallets with a light curtain and a chain transfer | V350-35-R34 |
| [Sorting by Height (Advanced)](sorting-by-height-advanced/README.md) | The same with a turntable | V350-35-T38 |
| [Sorting by Weight](sorting-by-weight/README.md) | Weighs boxes and sorts them with a pop-up wheel sorter | V350-35-R34 |
| [Sorting Station](sorting-station/README.md) | Sorts items by colour and type with a vision sensor | V350-35-R34 |

The analog signals are on the modules IO-AI4-AO2 and IO-AO6X. The README of each example lists the hardware, the I/O map, the settings, the alarms and the steps of the sequences.

## Test status
- **Tested:** every project was run in virtualplc against a simplified model of its scene (`model.cs` and `test.ps1` in each directory). The tests cover normal operation, STOP and E-STOP, jams and alarms, and manual mode where the scene allows it.
- **Not tested:** the projects have not been run in Factory I/O itself, not been compiled with *Build All* in VisiLogic and not been downloaded to a controller. The models are simplified: speeds, positions and sensor polarity follow the scenes and the Factory I/O manual where they are known, the rest is assumed, so timings may need adjustment in the real scene. The section "Check or set in the real scene" of the README names the values to look at, if there are any.
- These are training examples for a simulated plant. They contain no safety functions and must not be used on a real machine.

The Factory I/O scenes are not included. They are part of the Factory I/O installation.

## Getting started
You need a Factory I/O edition with the *Modbus TCP/IP Client* driver. virtualplc is the server, Factory I/O is the client.

1. Start `virtualplc.exe`, load the `.vlp` file of the example and check that the status bar shows `Modbus: 127.0.0.1:502`. The project can also be given on the command line; use the full path:

   ```powershell
   .\virtualplc.exe --Simulation:ProjectPath "C:\Examples\from-a-to-b\From A to B.vlp" --Simulation:RunOnStart true
   ```

2. Open the scene in Factory I/O. It is best to work with a copy (**Save As**).
3. Open **Drivers** and select **Modbus TCP/IP Client**. In **Configuration** set:
   - host `127.0.0.1`, port `502`, slave ID `1`, all offsets `0`
   - *Read Digital* = `Inputs`, *Read Register* = `Input Registers`
   - the scale given in the README of the example
   - at least as many I/O points as the example uses
4. Assign the tags as in the I/O map of the example: a sensor on `I n` goes to `Coil n`, an actuator on `O n` to `Input n`, an analog sensor to `Holding Reg n` and an analog actuator to `Input Reg n`. Assign the tag `FACTORY I/O (Running)` as well, because every program needs it.
5. Connect the driver, switch the controller to RUN and start the scene with **Play**.
6. If the scene has a panel, set the selector to AUTO and press START, there or on the HMI. The programs for scenes without a panel are started as described in their README.

## Common behaviour
- **STOP** pauses the sequence. START continues from the same step.
- **E-STOP and alarms** also pause the sequence, and the Reset light flashes. Release the E-STOP button or remove the cause, press RESET (panel or HMI), then START.
- **RESET held for 3 s** while stopped resets the sequence.
- **Restarting the scene** also resets the sequence, as Factory I/O then starts empty. The Automated Warehouse is the exception: it keeps its map.
- **HMI screens:** `Main` (state, counters, most used settings), `Manual` (single actuators), `Setup` (all settings) and `I/O` (state of all points). The Automated Warehouse also has `Map`.
- **Monitoring:** in the programs with step sequences each step has a time limit (`Step limit`), and the alarm text names the machine that is stuck.

| Subroutine | Content |
| :--- | :--- |
| `01_RESET` | Default settings, reset of the sequence |
| `02_SIGNALS` | Operating mode, scaled analog values, conditions |
| `03_ALARMS` | Alarms and the run permit |
| `04_SEQUENCE` | Steps of the machines |
| `05_OUTPUTS` | Outputs, with the interlocks of automatic and manual mode |
| `06_CELL_MAP` | Automated Warehouse only: the map of the rack |

## Building and testing
Each project is generated from its `project.ps1` with [vlgen](https://github.com/PROCHOTKILLER/visilogic-vlgen). Changes made in VisiLogic are lost when the file is built again. A project file stores the full path it was built or saved at, so before you publish one, build it in a folder without your user name (the script does this by default).

```powershell
.\tools\Build-Examples.ps1 -Vlgen "C:\Tools\vlgen\vlgen.exe" -Example from-a-to-b
.\tools\Test-Examples.ps1 -Virtualplc "C:\Tools\virtualplc\virtualplc.exe" -Example from-a-to-b
```

Without `-Example` the scripts process all examples. The tests start virtualplc on their own ports, so a running copy is not disturbed. They run in real time, so do not load the computer with other work; the line `exchange:` in the log shows whether it kept up. They need Windows PowerShell 5.1; the x64 version of virtualplc also needs the Access Database Engine described in the [main README](../../README.md).

| File | Content |
| :--- | :--- |
| `<example>/project.ps1` | Definition of the project: I/O, settings, sequences, alarms, HMI |
| `<example>/model.cs`, `test.ps1` | Simplified model of the scene and the test |
| `tools/FactoryIoProject.ps1` | Shared part of all projects: operating modes, alarms, HMI screens, README |
| `tools/SceneModel.cs`, `Test-Example.ps1` | Base of the scene models and the test runner |
