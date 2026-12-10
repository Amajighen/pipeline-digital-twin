# Pipeline Digital Twin and SCADA HMI

A software model of a single pipeline pump station (pump, mainline valve, line pack, leak, safety
system) that speaks **Modbus TCP**, paired with an **AdvancedHMI** operator screen. It exists to
practice the pieces of an industrial control system that matter for OT/ICS work: process
simulation, alarm management, leak detection, and a safety layer kept separate from operator control.

> **This is a simulation for learning and demonstration. It is not a safety system, and the
> numbers in it are teaching values, not an engineering design basis.** See
> [Limitations](#limitations).

![High-pressure alarm: valve closed, pressure climbing toward the safety trip](docs/images/high-pressure-alarm.png)

## Contents

- [What it does](#what-it-does)
- [Architecture](#architecture)
- [Screenshots](#screenshots)
- [Quick start](#quick-start)
- [Operating the HMI](#operating-the-hmi)
- [How it was tested](#how-it-was-tested)
- [Design highlights](#design-highlights)
- [Limitations](#limitations)
- [Repository layout](#repository-layout)
- [Documentation](#documentation)
- [Licensing](#licensing)
- [Future work](#future-work)

## What it does

| Area | What is modeled |
|---|---|
| **Hydraulics** | Pump curve, suction and discharge pressure, differential pressure, valve flow that follows the square root of pressure, line-pack storage, metered flow in and out with sensor noise, a delivered-volume totalizer |
| **Valve actuator** | 10-second stroke, torque feedback, open/closed limit switches, and a jammed-valve fault that stops at 85 % |
| **Alarm management** | Four priorities (Diagnostic, Low, High, Critical), acknowledge, deadbanding, rate-of-change alarms, latching for critical events, and a millisecond-resolution sequence-of-events log |
| **Leak detection** | Mass-balance detection: inflow minus outflow minus line-pack change, filtered over 15 s, with set and clear thresholds |
| **Safety system** | A separate loop with its own pressure transmitter: High-High trip at 180 psi, master ESD, pump trip, vent, start lockout, and a reset that is refused while pressure is high |
| **Fault injection** | Switches for a blocked strainer (cavitation), valve obstruction, small leak, and rupture, so each detection path can be demonstrated |

## Architecture

```mermaid
flowchart LR
    subgraph HMI["AdvancedHMI (VB.NET, WinForms)"]
        UI["Meters, lights, buttons"]
        BANNER["Alarm banner<br/>(code-behind)"]
    end

    subgraph TWIN["Digital twin (C# console app, NModbus4 slave)"]
        DS[("Modbus data store<br/>coils, discretes, registers")]
        PROC["Process step<br/>every 250 ms<br/>physics + alarms"]
        CMD["Command scan<br/>every 10 ms<br/>start/stop + fault toggles"]
        SIS["Safety loop<br/>every 20 ms<br/>trip, ESD, reset"]
    end

    UI <-->|"Modbus TCP :502"| DS
    BANNER <-->|"Modbus TCP :502"| DS
    CMD --> DS
    PROC <--> DS
    SIS <--> DS
    SIS -. "pump off, valve closed, vent open" .-> PROC
```

Three threads share one lock around the Modbus data store, so a request from the HMI never
sees a half-written update. Details are in [docs/architecture.md](docs/architecture.md).

## Screenshots

**Normal operation**: pump on, valve open, flows balanced, banner reads NORMAL.

![Normal operation](docs/images/normal-operation.png)

**Safety trip**: the safety loop tripped the pump at 180 psi and is venting the line. The red
banner is Critical, the SIS Tripped light is lit, and the pressure rate is negative.

![SIS High-High trip](docs/images/sis-high-high-trip.png)

**Leak detected by mass balance**: the line is losing product through a rupture. Flow in is 501
bbl/min while flow out is 284, and the leak estimate is climbing toward the true loss.

![Rupture detected by the leak estimate](docs/images/rupture-leak-detected.png)

**Live view**: roughly 12 seconds of normal operation.

![Normal operation, live](docs/images/demo-normal-operation.gif)

## Quick start

### Prerequisites

- Windows with Visual Studio (Community edition is enough)
- The **AdvancedHMI** download (free; see [Licensing](#licensing))
- For the twin: a .NET console project with the **NModbus4** NuGet package (the code uses its
  `Modbus.Data` and `Modbus.Device` namespaces)

### 1. Run the twin

1. Open `PipelineDigitalTwin.sln` in Visual Studio, or run `dotnet build` in `twin/`. The
   NModbus4 package is restored automatically.
2. Build and run. It listens on TCP port 502 (allow it through the Windows firewall if prompted)
   and prints one telemetry line per second:

   ```
   [Twin] Pump:ON  | Valve 50% (cmd 50) | Pdis 104 Psuc 18 dP 86 | Qin 412 Qout 410 bbl/min | Alarms 0 (max P0, unack 0)
   ```

3. Events are written to the console and to `soe_log.csv` next to the executable.

### 2. Run the HMI

1. Open the AdvancedHMI solution, put `hmi/MainForm.vb` in place of the project's `MainForm.vb`,
   and recreate the controls from [docs/hmi-build-guide.md](docs/hmi-build-guide.md).
2. Set `ModbusTCPCom1` to the twin's IP address (`127.0.0.1` on the same machine), port 502, and
   unit ID 1.
3. Start the twin first, then the HMI.

### 3. Verify without the HMI

```
PipelineDigitalTwin.exe --selftest
```

This runs 66 automated checks across 13 scenarios in simulated time (about a second), prints
PASS or FAIL for each, and exits with code 0 only if everything passed. See
[docs/testing.md](docs/testing.md).

## Operating the HMI

| Task | How |
|---|---|
| Start or stop the pump | **Pump Start** / **Pump Stop**. The twin latches the state like a real seal-in circuit. |
| Set the valve | Type a value from 0 to 100 into the valve input box. The valve travels at 10 % per second. |
| Acknowledge alarms | **Acknowledge**. Unacknowledged alarms make the banner flash. |
| Emergency shutdown | **ESD**: pump off, valve driven closed and held, vent open. |
| Recover from a trip | Wait for pressure to fall below 140 psi, press **SIS Reset**, then restart the pump yourself. |

While the safety system is tripped, **Pump Start** is refused, and during an ESD any valve command is
overridden. Reset never restarts the pump on its own.

## How it was tested

- **Automated:** 66 checks pass in the built-in self-test (`--selftest`). They cover start/stop
  latching, valve travel, steady state, alarm deadband and acknowledge, the safety trip, lockout and
  reset, ESD, leak detection (including no false alarms through normal operating changes), valve
  obstruction, cavitation, rupture, and the totalizer. The automated run used a stand-in for the
  Modbus library; the same checks run against the real library when you run `--selftest` in your
  own build.
- **On the HMI** (screenshots above): normal operation, the high-pressure alarm, the safety trip, and
  leak detection by mass balance, plus the Open, Closed, Moving, High Pressure, Running and SIS
  Tripped lights.
- **Not yet verified on the HMI:** the ESD and SIS Reset buttons, the Sim Leak button, and the
  alarm-name list in the banner. The twin side of each is covered by the automated checks.

Full results, and exactly what each check proves, are in [docs/testing.md](docs/testing.md).

## Design highlights

- **Separation of control and safety.** The operator's commands cannot cancel a trip. The HMI can
  press ESD or request a reset, and it cannot write the trip state. The safety loop reads its own
  pressure transmitter value and owns its latches.
- **Reset needs a safe plant.** Reset is accepted only below 140 psi, and it does not restart the
  pump.
- **No false alarms on expected events.** Rate-of-change alarms are inhibited for 30 s after an
  operator action and while the vent is open. The vent flow is counted in the mass balance, so
  venting does not look like a leak.
- **A written pressure basis.** The twin declares a 200 psi maximum operating pressure and derives its
  other levels from it (see below), instead of using unexplained numbers.

| Level | Value | Meaning |
|---|---|---|
| High alarm | 150 psi | Operator warning |
| SIS High-High trip | 180 psi | Pump trips, vent opens |
| Declared maximum operating pressure | 200 psi | Teaching value for this twin |
| Surge ceiling | 220 psi | 110 % of the limit, the figure US hazardous-liquid rules (49 CFR 195.406) use for surges |
| Pump shutoff | 250 psi | Physics of the model: why protection is needed |

## Limitations

This is honest about what it is not:

- **Not a real safety system.** The safety loop is a thread in the same program that shares the same data store
  as the process. It models the architecture and behavior, not the hardware isolation, certification,
  or proof testing a real safety instrumented system has (IEC 61511 / ISA-84).
- **Leak detection is easier than reality.** The twin knows its line compliance exactly. A real system
  tunes it per segment and handles temperature and meter drift (API RP 1130 covers this). Treat it as a
  demonstration of the method.
- **Open-loop pressure.** Pressure follows the operator's pump and valve commands. Real pipelines use
  closed-loop control with override limits.
- **Single station.** No multi-station routing or pigging.
- **Modbus TCP has no authentication or encryption.** That is realistic for the protocol and is a
  security finding in itself, not an oversight.
- **Alarm management is a subset of ISA-18.2.** There is no shelving, rationalization workflow, or
  alarm-rate reporting.
- **The pressure levels are teaching values**, not derived from a pipe design.

More detail, including a comparison against industry practice, is in
[docs/standards-and-limitations.md](docs/standards-and-limitations.md).

## Repository layout

```
.
├── README.md
├── PipelineDigitalTwin.sln    Visual Studio solution for the twin
├── twin/
│   ├── PipelineDigitalTwin.csproj   .NET project (references NModbus4)
│   ├── Program.cs             simulation, Modbus server, alarms, safety loop
│   ├── SelfTest.cs            66 automated checks (run with --selftest)
│   └── LICENSE                MIT
├── hmi/
│   ├── MainForm.vb            operator screen code-behind (alarm banner)
│   └── LICENSE-NOTE.md        how GPL affects publishing the HMI
└── docs/
    ├── architecture.md        threads, locking, physics, data flow
    ├── register-map.md        every Modbus address, scaling, and HMI binding
    ├── hmi-build-guide.md     how to rebuild the operator screen
    ├── alarms.md              every alarm, its thresholds, priorities, and inhibits
    ├── safety-system.md       trip, ESD, lockout, reset
    ├── leak-detection.md      the mass-balance method and its tuning
    ├── testing.md             automated and on-screen results
    ├── standards-and-limitations.md
    └── images/
```

## Documentation

Start with [docs/architecture.md](docs/architecture.md). If you are rebuilding the screen, use
[docs/hmi-build-guide.md](docs/hmi-build-guide.md) with [docs/register-map.md](docs/register-map.md).

## Licensing

- `twin/` is MIT-licensed (see `twin/LICENSE`).
- `hmi/` builds on AdvancedHMI, which is GPL. Read [hmi/LICENSE-NOTE.md](hmi/LICENSE-NOTE.md) before
  publishing the HMI project.

## Future work

- Closed-loop pressure control with override limits
- Multi-station routing and pigging operations
- A DNP3 or secured transport in place of plain Modbus TCP
- Using the twin as a target for OT security exercises: unauthenticated writes, spoofed readings, and
  detection of commands that contradict the process state
- Alarm shelving and an alarm-rate report
