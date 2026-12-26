# Unitronics virtualplc

A desktop Soft-PLC and HMI simulator for **Unitronics Vision** controllers (default memory layout: **V350**). It loads VisiLogic projects, runs their ladder logic in a real scan loop, renders the HMI screens with touch and value entry, exposes the controller memory over **PCOM TCP**, and connects its I/O to a simulated plant such as **Factory I/O** over **Modbus TCP**.

> **This is the compatibility branch for Windows 7 SP1 and 8.1.** It builds the same program for **.NET Framework 4.8**, because .NET 10 does not support these systems. On Windows 10 and 11 use the regular version from the [`main`](../../tree/main) branch. Ready-made packages of both are in the same [release](../../releases/latest) under the same version number; the file for this branch is `virtualplc-<version>-net48-x86.zip`.

Version 2 is a complete rewrite in **WPF (MVVM)**. The previous .NET Framework 4.0 line (tags `v0.0.3`–`v0.0.17`) is preserved on the [`legacy/net40`](../../tree/legacy/net40) branch.

![Version](https://img.shields.io/badge/version-v0.4.0-green.svg)
![Platform](https://img.shields.io/badge/platform-Windows%207%20SP1%2B%20x86-lightgrey.svg)
![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4.svg)

> **Status:** early development (`0.x`). Behaviour is verified against VisiLogic projects, but it is not a certified replacement for a real controller — never use it to validate safety functions.

## Features
- **Project import:** `.vlp` (ZIP container) and `.udb` (Jet database) — hardware, subroutines, rungs and LAD elements, operand descriptions, Data Tables with their stored values, HMI displays, display jumps, touch and visibility operands. A schema export (Markdown, structure only, no data values) helps with unsupported tables.
- **Compatibility list:** after a project is loaded, the "Project" tab lists the places that behave differently than on the controller: ladder elements that are skipped, operands of an unknown type or outside the memory layout, operands that the controller model of the project does not have, calls and jumps to missing subroutines and displays, blocks that use missing Data Tables or columns, and simplified HMI elements. Each entry gives the subroutine and rung or the display, and the effect; "Show" opens the rung in the ladder view.
- **Ladder interpreter:** contacts, coils, SET/RESET, timers, counters, comparisons, MOV, indirect addressing, vector operations (fill, copy, find, compare, min/max, with offsets), byte operations, bit and shift operations, bit/number and BCD conversions, integer and floating-point arithmetic and math, formula blocks, linearization, Data Tables (read row, write row, find row also with the "Limit Rows" option, copy rows), the MODBUS blocks of the slave and master side, the Ethernet card and socket blocks, jumps to labels, CALL/RET and Load HMI Display. Rungs follow the order of the code compiled by VisiLogic: contacts use the bit states from before the rung, while blocks and comparisons see the results of the blocks above them. The program is compiled once on load, and unsupported elements and runtime anomalies are reported without stopping the scan.
- **Scan cycle** on a dedicated thread (default 25 ms): plant simulation → Modbus inputs → virtual inputs → input forces → system bits → real-time clock (SI 30–38) → HMI display status (SI 252 current, SI 251 previous, using the controller display numbers) → ladder → output forces → ASCII text refresh → trend samples → HMI display jumps.
- **Retained memory and power loss:** MB, MI, ML, DW, MF, timers, counters and Data Tables are kept in a file per project, as the controller battery does, and restored when the same project is loaded again. The "Power off" button cuts the controller power, as a power failure does: the remaining operands are cleared, and PCOM clients and the masters of the program's MODBUS blocks are disconnected. The same button, now "Power on", switches it back on: a controller that was in RUN returns to RUN, and its first scan sets SB 2 again. RESET clears the whole memory, like *Initialize & Reset* in VisiLogic, and gives the Data Tables the values stored in the project (this effect on the tables is an assumption, not verified on a controller).
- **Live ladder view:** energised wires, contacts, coils and blocks with the current operand values, one subroutine at a time.
- **HMI panel** in the resolution of the project controller (from 128×64 on the V130 through 320×240 on the V350 to 800×600 on the V1040), drawn with the colour palette, fonts and text alignment of the project, including the texts and colours of bit states and register text lists. Elements disappear while their visibility bit is set. It supports touch (minimum 150 ms hold, so a short click is not lost between scans), numeric values with the decimal point defined in the project (`1200` in the `999.9` format is `120.0`), value entry in the same scale with the register range and the entry limits of the project, unit suffixes, and display navigation. ASCII text variables are shown and can be edited, bar graphs use the range, segments and colour zones of the project, and trends record their curves in the scan, follow their Run/Stop bit and switch the front curve on touch. It shows a banner in STOP, where navigation driven by the ladder cannot work.
- **Virtual I/O panel:** the inputs and outputs of the CPU and its expansion modules, read from the project hardware configuration. Digital inputs can be switched or held down like a push button (also for NC contacts). Inputs marked "NC" are remembered with the project and set to 1 when it is loaded or with one button ("NC inputs = 1"). Analog and temperature inputs have a slider and a raw value field with the value in V, mA or degrees, and outputs show their live state and can be forced. A value set by hand takes precedence over the plant model until it is released.
- **Operand table:** built automatically from the project (described operands, ladder operands and HMI operands). It has filters, LAD/HMI usage counts, bit toggling, forcing and register writes.
- **Force table** for bit operands, which take precedence over the ladder and the plant model.
- **PCOM ASCII server** on TCP, `127.0.0.1:20256` by default. It answers in the frame format of the controller (the reply repeats the first two characters of the command), so PCOM clients can be tested without hardware. It reads and writes bits, integers, longs, double words and MF, reads the bits, current and preset values of timers and counters, reads and sets the real-time clock (`RC`/`SC`, kept as an offset, the PC clock is never changed) and the Unit ID (`UG`/`US`, SI 8; the data format of these two commands is an assumption), and handles run, stop, reset (`CCE`, retained memory is kept) and initialize (`CCI`, everything is cleared). `ID` returns the model code of the loaded project for the V350, V570-57-C30 and V290-19-C30, with an assumed OS version; for other models it returns `virtual`.
- **PCOM Binary** on the same port, for messages with the PCOM/TCP header: reading operands of several types with one request (command 77) and reading and writing Data Tables (commands 4 and 68), up to 500 bytes per message. System floats (SF) are not available. The protocol description does not define the answer to a wrong request or to a write, so an error answer (command `0xFF`) and an empty write answer are assumptions.
- **Modbus TCP server** on `127.0.0.1:502` by default, which exposes the controller terminals to an external plant simulation. See [Connecting Factory I/O](#connecting-factory-io).
- **MODBUS slave of the ladder program** on `127.0.0.1:503` by default: the MODBUS Configuration, Scan, ScanEX and Scan 32 blocks (serial and IP) answer external Modbus TCP masters with the operand map of the controller. See [MODBUS blocks of the program](#modbus-blocks-of-the-program).
- **MODBUS master of the ladder program:** the blocks that read and write other slaves send Modbus TCP requests, but only to the slaves that you list in the configuration (none by default), never to the addresses stored in the project.
- **Project profile (JSON):** the memory layout (operand counts of the V120, V130, V230, V260, V280, V290, V350, V430, V530, V560, V570, V700, V1040, V1210, SM35, SM43 and SM70, each count can be overridden), initial values, digital feedback with ON/OFF delays and first-order analog followers. Project-specific behaviour lives in the profile, never in the engine. See [`examples/profile-example.json`](examples/profile-example.json).
- **Interface languages:** English, German and Polish. The program follows the Windows display language and uses English for any other one. See [Interface language](#interface-language).

## Requirements
To run the program:

- **Windows 7 SP1, 8.1, 10 or 11**, 32-bit or 64-bit. Windows 7 without Service Pack 1 and Windows 8.0 are not supported, because .NET Framework 4.8 cannot be installed on them.
- **[.NET Framework 4.8](https://dotnet.microsoft.com/download/dotnet-framework/net48)**. Windows 10 from version 1903 and Windows 11 already contain it. Windows 7 SP1 needs the updates KB4490628 and then KB4474419 first, because the newer packages are signed with SHA-2 only. Do not use .NET Framework 4.8.1: it does not support Windows 7 and 8.1.
- Nothing else for reading VisiLogic projects: the program is always a 32-bit process and uses Microsoft Jet OLEDB 4.0, which ships with Windows. The Access Database Engine (ACE) is not needed.

Microsoft no longer supports Windows 7 and 8.1. Keep such a computer away from the internet, and leave the PCOM and Modbus servers on `127.0.0.1` unless you really need them on the network.

> **Status of the tests:** the unit tests and the start of the program are checked on a current Windows with .NET Framework. A trial run on Windows 7 showed no problems. The program has not been tested on Windows 8.1 yet.

To build it: the **.NET 10 SDK** (only as a build tool) on Windows 10/11, with Visual Studio 2026 or the `dotnet` CLI.

## Build, test and publish
Run the commands from the repository root (it contains a single `*.slnx` solution file):
```powershell
dotnet build
dotnet test

dotnet publish src/VisionSimulator.App -c Release -o publish\virtualplc-net48-x86
```
.NET Framework has no single-file publishing, so the result is a folder. Copy the whole folder: `virtualplc.exe` does not start without the libraries next to it.

In Visual Studio, set `VisionSimulator.App` as the startup project.

**Security updates:** Windows Update services .NET Framework, but not the .NET libraries shipped in the folder (`System.Text.Json`, `Microsoft.Extensions.*` and others). A fix in one of them needs a new version in `Directory.Packages.props` and a new package.

## Configuration
`src/VisionSimulator.App/appsettings.json`, overridden by an optional `appsettings.Local.json` (git-ignored), by environment variables (for example `Pcom__Port`) and by command-line arguments, which take precedence over everything else:

```powershell
# Load a project and switch to RUN straight away
.\virtualplc.exe --Simulation:ProjectPath="C:\Projects\Warehouse.vlp" --Simulation:RunOnStart=true
```

| Key | Default | Meaning |
| :--- | :--- | :--- |
| `Simulation:Language` | — | Interface language: `en`, `de` or `pl`. Empty selects the Windows display language. |
| `Pcom:Enabled` / `Pcom:BindAddress` / `Pcom:Port` | `true` / `127.0.0.1` / `20256` | PCOM server. It has no authentication, so bind to a LAN address only on purpose. |
| `Modbus:Enabled` / `Modbus:BindAddress` / `Modbus:Port` | `true` / `127.0.0.1` / `502` | Modbus TCP server. It has no authentication either, so the same rule applies. |
| `Modbus:AnalogFullScale` | `1000` | Register value at the end of the analog range (10 V or 20 mA). `0` passes the raw operand value. |
| `Modbus:MaxClients` / `Modbus:IdleTimeoutSeconds` | `4` / `0` | Client limit, and the idle time after which a connection is closed (`0` = never). |
| `ProgramModbus:Enabled` / `ProgramModbus:BindAddress` / `ProgramModbus:Port` | `true` / `127.0.0.1` / `503` | Modbus TCP port of the MODBUS blocks of the program. It has no authentication either, so the same rule applies. |
| `ProgramModbus:AnswerTimeoutMs` | `1000` | How long a request waits for the program to execute a Scan block. |
| `ProgramModbus:MaxClients` / `ProgramModbus:IdleTimeoutSeconds` | `4` / `0` | As in the `Modbus` section. |
| `ProgramModbus:Slaves` | empty | Slaves that the MODBUS blocks of the program may read and write. See [Master side](#master-side). |
| `VisiLogicDatabase:Provider` | auto | Empty selects Jet 4.0, the right choice for this version. |
| `VisiLogicDatabase:Password` | VisiLogic default | Override the project database password only if needed. |
| `Simulation:ScanIntervalMs` | `25` | Scan interval in milliseconds. |
| `Simulation:ProfilePath` | — | Project profile JSON. A relative path is resolved from the executable directory, and the memory layout is applied at startup. |
| `Simulation:ProjectPath` | — | VisiLogic project (`.vlp` or `.udb`) loaded at startup. A relative path is resolved from the executable directory. |
| `Simulation:RunOnStart` | `false` | Switches the controller to RUN after `Simulation:ProjectPath` has loaded successfully. |
| `Simulation:RetainMemory` | `true` | Keeps the battery-backed memory of each project in a file. `false` starts every project with cleared memory. |
| `Simulation:RetainedMemoryPath` | — | Directory for the memory files. Empty selects `%LOCALAPPDATA%\virtualplc\memory`. A relative path is resolved from the executable directory. |

### Interface language
The first supported value wins: the `--lang` argument, the `VIRTUALPLC_LANG` environment variable, `Simulation:Language`, the Windows display language, English. An unsupported value is skipped and reported on the "Log" tab.

```powershell
.\virtualplc.exe --lang de
```

Only the interface text changes. Configuration keys, operand names, PCOM and Modbus replies are the same in every language, and numbers and dates follow the Windows regional settings. The texts are in `src/VisionSimulator.Core/Resources/` (`*.resx` English, `*.de.resx`, `*.pl.resx`).

## Connecting Factory I/O
The simulator is the Modbus TCP server and Factory I/O is the client. You need a Factory I/O edition that includes the *Modbus TCP/IP Client* driver.

1. Start `virtualplc.exe`, load the project and check that the status bar shows `Modbus: 127.0.0.1:502`.
2. In Factory I/O open the scene, then the **Drivers** window, and select **Modbus TCP/IP Client**.
3. In **Configuration** keep the defaults: host `127.0.0.1`, port `502`, slave ID `1`, *Read Digital* = `Inputs`, *Read Register* = `Input Registers`, scale `100`, all offsets `0`. Raise the I/O point counts if the project uses more points.
4. Assign the sensors and actuators to the addresses shown in the **Modbus** column of the "Inputs / outputs" tab.
5. Connect, switch the controller to RUN and start the scene.

| Factory I/O | Modbus table (functions) | Controller |
| :--- | :--- | :--- |
| Digital sensor → `Coil n` | Coils (1, 5, 15) | Digital input `I n` |
| Digital actuator ← `Input n` | Discrete inputs (2) | Digital output `O n` |
| Analog sensor → `Holding Reg n` | Holding registers (3, 6, 16) | n-th analog, temperature, counter or load cell input |
| Analog actuator ← `Input Reg n` | Input registers (4) | n-th analog output |

- **Analog scale:** `0..1000` covers the whole signal range, so 0–10 V in Factory I/O with scale 100 matches it directly. For a 4–20 mA input, `0` means 4 mA. A ±10 V signal uses `-1000..1000`. Temperatures are passed in 0.1° and counters in pulses. The analog mapping uses the input resolution selected in the I/O tab.
- **Priority:** plant profile, then Modbus, then a value set by hand in the I/O tab, then a force. Release the input in the I/O tab to give it back to Factory I/O.
- **STOP:** all outputs read as `0`, as on a real controller.
- **Disconnecting** sets the inputs written by that client to `0`, like a broken wire. Normally closed contacts (E-STOP, limit switches) then open.
- There are 64 registers in each table. Registers without an I/O point are accepted and ignored.

This address map covers the I/O terminals only. The operand map of the controller is available on another port, described below.

## MODBUS blocks of the program
### Slave side
When the loaded program uses the MODBUS Configuration and Scan blocks, the simulated controller is a Modbus slave, and an external master (a SCADA system, a gateway or a test client) can connect to `127.0.0.1:503`. The status bar then shows the port as `MODBUS slave`.

- **Answers come from the program**, as in the controller: the Configuration block must have been activated, and a Scan, ScanEX or Scan 32 block must be executed. In STOP, or when the program skips the block, the master runs into its time-out. The reason is written to the "Log" tab.
- **The unit ID** of the request must be the Network ID of the Configuration block. Unit `0` is a broadcast: it is executed, but not answered.
- **Serial configurations** (RS232/RS485) answer on the same TCP port, because the simulator has no serial ports. The port and COM Init settings have no effect.
- **Functions:** 1–6, 8 (loopback, subfunction 0), 15, 16, 23 (up to 125 registers read and 121 written; the write comes first) and 100 for Data Tables (see [Master side](#master-side)).
- **Address map:** the map with hexadecimal addresses for models with the X operands (for example MB `0000`, MI `0000`, ML `7000`) and the older decimal map for the V120, V230, V260, V280, V290 (monochrome) and V530 (for example ML `5100`).
- **32-bit operands:** the address is the area start plus the operand number, and the length counts 16-bit registers (ML 101 = `7065` hexadecimal, length 2). The low register comes first, and SB 102 swaps the two registers.
- **Scan 32:** a 32-bit operand takes two addresses, as SCADA systems expect: ML 0 = `7000`, ML 1 = `7002` hexadecimal. An odd offset gives exception 2. The other areas are the same as in Scan.

### Master side
The blocks Read Coils, Read Inputs, Read Holding Registers, Read Input Registers, Read Floating Point Registers (functions 3 and 4), Force Coil, Force Coils, Preset Holding Register, Preset Holding Registers, Preset Float Registers, Read and Write Data Tables, Read/Write Mix and Loopback Test (serial and IP) send their requests over Modbus TCP. The simulator connects only to the slaves listed in `ProgramModbus:Slaves`, for example in `appsettings.Local.json`:

```json
{
  "ProgramModbus": {
    "Slaves": [
      { "SlaveId": 3, "Host": "127.0.0.1", "Port": 1502 },
      { "SlaveId": 0, "Host": "127.0.0.1", "Port": 1503, "UnitId": 1 }
    ]
  }
}
```

> **Warning:** the program really writes to these addresses. Enter the address of a real device only if you accept that a program under test may change its outputs and settings.

- **`SlaveId`** is the number used by the program. For the MODBUS IP blocks it is the position in the slave list of the Configuration block, counted from 0. The addresses in that list are not used, because they usually belong to real devices.
- **`UnitId`** is the unit number in the frame. Without it, it is the slave ID, and 255 for the MODBUS IP blocks.
- **A slave that is not listed** never answers: the program gets a time-out, and the "Log" tab names the missing ID.
- **Time-out and retries** come from the Configuration block, which must be scanned in every cycle. There are as many attempts as the number of retries plus one. One configuration handles one request at a time; blocks activated in the meantime are ignored.
- **Status messages:** `0` success, `1`–`3` exception of the slave, `2` also an address out of range, `4` time-out of an attempt, `5` no answer to any attempt, `6` an answer that does not match the request, `8` wrong length, `9` slave ID 0 in a serial configuration.
- **Floats:** the length counts 16-bit registers, two for each value, so it must be even. The values read are rounded to whole numbers, unless the target is an MF; the values written are converted from the operands of the master.
- **Data Tables:** the vendor does not publish the frame of these two blocks, so the simulator uses its own one (function 100). They work only between two simulators; a real slave rejects them with exception 1. The addresses count bytes of the whole Data Table area, up to 242 bytes in one request.
- **Read/Write Mix:** works only between two simulators for the same reason (function 101). Up to 500 bytes can go in each direction, with 8 bytes counted for every request, so its frames can be longer than a standard Modbus frame. The slave writes first and then reads; this order is an assumption.
- **Broadcasts** (serial slave ID 0) are not sent.

### Ethernet blocks
Card Init, Socket Init, TCP Connect, TCP Close, Set PLC Name and, for the V700, Read Socket Status only change the socket state that the program sees: SB 141–167, SI 141–148 and SDW 14–21, 37 and 39 on models with 4 sockets, and the result of Read Socket Status on the V700. They open no connection, and the addresses and ports stored in the project are never used.

- **A client socket** is connected after TCP Connect when it belongs to a MODBUS IP Configuration and `ProgramModbus:Slaves` has at least one slave. Otherwise it stays disconnected, and the "Log" tab says why. An unreachable slave still counts as connected; the request then ends with a time-out.
- **A listening MODBUS socket** is connected while a master is connected to the MODBUS port of the program.
- **Errors:** an address, subnet mask or gateway that starts with `0` is rejected and counted in SDW 39, as in the controller.

### Limitations
- The master block Read/Write Multiple Registers is not supported and appears in the compatibility list. The slave side answers function 23.
- Sockets for other protocols (PCOM, UDP Raw, TCP Raw, http, ping) are initialized but never connected, and Read Socket Status knows only the parameters 21, 22, 38, 41 and 42.
- Not verified on a controller: the register order of MF, the effect of SB 102 on writing registers and on the slave side, the result -2 of Find Row for row limits outside the table, the addresses of Scan 32 (taken from the vendor help, which counts registers from 1), the number of attempts, and the difference between Scan and ScanEX, which the simulator treats as the same block.

## Repository layout
| Path | Content |
| :--- | :--- |
| `src/VisionSimulator.Core` | Memory, scan engine and forces, ladder interpreter, HMI model, PCOM and Modbus TCP servers, profiles, VisiLogic project reader |
| `src/VisionSimulator.App` | WPF UI (CommunityToolkit.Mvvm, Generic Host + DI) |
| `compat/` | The .NET 10 members that .NET Framework 4.8 does not have, compiled into the projects. The other sources stay as close to the `test` branch as possible |
| `tests/VisionSimulator.Tests` | xUnit tests of the logic that does not need Jet |
| `examples/` | Sample project profile |

Package versions are managed centrally in `Directory.Packages.props`, and the product version in `Directory.Build.props`.

## Branches
| Branch | Purpose |
| :--- | :--- |
| `main` | Production — accepted releases (solution `Vision PLC-HMI Simulator.slnx`) |
| `test` | Development and acceptance testing (solution `Vision PLC-HMI Simulator Test.slnx`); merged into `main` after acceptance |
| `compatibility/net48` | This branch: the same program for .NET Framework 4.8 (Windows 7 SP1 and 8.1). Changes come from `test` by merge and never go back |
| `legacy/net40` | Previous .NET Framework 4.0 implementation (read-only) |

## Versioning
[SemVer](https://semver.org/). The v2 line starts at `0.2.0`, and every iteration increments PATCH (`0.2.1`, `0.2.2`, …). MINOR is raised only for selected releases, and `1.0.0` marks the first production-accepted release. Each release is tagged `v<version>`.
