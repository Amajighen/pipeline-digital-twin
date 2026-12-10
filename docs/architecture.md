# Architecture

## Components

| Part | Technology | Job |
|---|---|---|
| Digital twin | C# console app, NModbus4 | Simulates the station and serves its state as a Modbus TCP slave (unit 1, port 502) |
| Operator screen | VB.NET WinForms with AdvancedHMI | Shows readings and sends commands over Modbus TCP |
| Self-test | `SelfTest.cs`, inside the twin | Drives the real simulation code and checks the result registers |

The two programs share nothing except the Modbus register map ([register-map.md](register-map.md)).
You can replace either one: any Modbus master can drive the twin, and the HMI would work against a
real device that exposed the same registers.

## Threads and locking

The twin runs three loops. All of them take the same lock, `dataStore.SyncRoot`, which NModbus4
also takes while it answers a request. That keeps every read and write of the register set atomic.

| Loop | Period | Reads | Writes |
|---|---|---|---|
| Process step (`Step`) | 250 ms | Pump latch, valve command, fault flags, safety state | All process state, alarm states, every published register |
| Command scan (`ProcessCommands`) | 10 ms | Start, stop and fault-toggle coils | Clears those coils, updates the pump latch and fault flags |
| Safety loop (`RunSafety`) | 20 ms | Safety pressure transmitter, ESD and reset coils | Clears those coils, owns the trip state, drops the pump latch, forces the valve command to 0 during ESD |

The command and safety loops run much faster than the process step so a short button press is
never missed. An HMI button writes 1 on press and 0 on release, which can be a fraction of a
second. A 250 ms scan could miss it entirely.

## Order of work inside one process step

1. Read operator inputs (pump latch, valve command, fault flags) and apply the ESD override
2. Log operator actions and fault changes; start the 30 s rate-of-change inhibit if the pump or
   valve was commanded
3. **Valve actuator**: move toward the command at 10 %/s; apply the obstruction fault; compute
   torque and limit switches
4. **Hydraulics**: suction with a 1 s lag, cavitation state, pump flow, valve flow, leak and vent
   flow, then update line pressure
5. Publish the safety loop's pressure transmitter value
6. Metered flows with noise, mass flow, totalizer
7. **Mass-balance leak detection** (see [leak-detection.md](leak-detection.md))
8. Pressure change over the last 3 seconds for the rate-of-change alarms
9. Evaluate every alarm, compute the highest priority and the counts
10. Publish registers and discrete inputs; print one telemetry line per second

## Process model

All flows are in barrels per minute (bbl/min) and pressures in psi. Crude oil is the stand-in
fluid (density 850 kg/m³). The same code would model a gas pipeline only after the compressibility
and flow equations were changed.

### Pump

```
head = max(0, 1 - (P / 250)^2)                      250 psi is the shutoff pressure
Qin  = 500 x head                                   pump running
Qin  = 500 x 0.6 x head                             while cavitating
Qin  = 0                                            pump off or tripped
```

### Suction and cavitation

```
suction_target = 20 - k x Qin              k = 0.005 normally, 0.05 with a blocked strainer
suction follows the target with a 1 s first-order lag
cavitation starts when the pump runs and suction < 8 psi
cavitation ends when suction > 11 psi or the pump stops
```

### Valve, leak and vent flows

```
Qvalve = 80 x (position / 100) x sqrt(P)
Qleak  = (60 if rupture) + (6 if small leak) x sqrt(P)
Qvent  = 40 x sqrt(P)                      only while the safety vent is open
```

### Line pressure

```
dP/dt  = 0.01 x (Qin - Qvalve - Qleak - Qvent)     psi per second
```

The 0.01 psi/s per bbl/min is the model's line compliance. Pressure cannot go below 0.

### Resulting behavior at steady state

With the pump on, the pressure settles where pump flow equals valve flow. Roughly:

| Valve | Settles near |
|---|---|
| 100 % | 37 psi |
| 50 % | 105 psi |
| 34 % | 146 psi |
| 30 % | 158 psi |
| 0 % | climbs toward the 250 psi shutoff (the safety trip stops it first) |

### Valve actuator

- Travels at 10 % per second toward the command (full stroke 10 s)
- Torque: 100 % when stalled, `20 + 0.2 x pressure` while moving, 2 % when idle
- Obstruction fault: the valve cannot cross 85 % in either direction
- Limit switches: open at 99.99 % or more, closed at 0.01 % or less

## Command semantics

Industrial start/stop pushbuttons are momentary, and the logic behind them holds the state
("seal-in"). The twin works the same way:

- A pulse on the **start** coil latches the pump on. The twin clears the coil itself.
- A pulse on the **stop** coil latches it off. If both arrive together, stop wins.
- Fault coils **toggle**: one pulse switches the fault on, the next switches it off.
- The valve command is a plain holding register (0 to 100).

This replaced an earlier design where the pump ran only while the start coil was held at 1. That
design failed with a momentary button, which writes 1 on press and 0 on release, so the pump
started and stopped at once.

## Data scaling

All registers are 16-bit. Pressures, flows, positions and the leak estimate are whole engineering
units. The rate of change is a **signed** value in tenths of psi per second. The totalizer is a
32-bit value split across two registers. See [register-map.md](register-map.md).

## Design decisions and trade-offs

| Decision | Why | Cost |
|---|---|---|
| Simulated physics instead of random numbers | Alarms, leak detection and trips need values that respond consistently to commands | The model is simple and only roughly resembles a real line |
| Square-root valve flow with a pump curve | Pressure settles at an equilibrium and partial closure raises it, like the real thing | Harder to reason about than a linear model |
| Fast command and safety scans | Short pushbutton presses must not be missed | Two extra threads |
| Safety loop owns its own state | Operator commands must not be able to cancel a trip | Still a thread in the same process, not separate hardware |
| Rate-of-change inhibit after operator actions | A normal pump stop would otherwise look like a rupture | A real rupture in the 30 s after an operator action is missed by that alarm (mass balance still catches it) |
| Self-test inside the executable | Anyone can verify behavior without the HMI | Makes `Program` expose a few internal methods |
