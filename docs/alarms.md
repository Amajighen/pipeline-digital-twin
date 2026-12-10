# Alarm management

The alarm engine follows the structure of ISA-18.2: a priority on every alarm, acknowledgement,
deadbanding, latching for critical events, and inhibits for expected conditions.

## Priorities

| Value | Name | Banner color |
|---|---|---|
| 4 | Critical | Red |
| 3 | High | Orange |
| 2 | Low | Yellow |
| 1 | Diagnostic | Blue-gray |
| 0 | none | Gray, reads NORMAL |

## Alarm list

Each alarm has a **set** condition and a different **reset** condition. The gap between them is
the deadband, which stops an alarm chattering when a value hovers at its limit.

| Alarm (discrete input) | Priority | Raises when | Clears when | Latched | Inhibited when |
|---|---|---|---|---|---|
| HighPressure (0) | High | pressure >= 150 psi | pressure < 145 psi | no | |
| LowSuctionPressure (1) | High | pump running and suction < 10 psi | pump stopped or suction > 13 psi | no | |
| PumpDeadHead (2) | Low | pump running, flow out < 25 bbl/min, pressure > 120 psi | pump stopped, or flow out > 40, or pressure < 110 | no | |
| ValveObstruction (3) | High | valve stalled with torque >= 95 % | no longer stalled | no | |
| ValveTravelTimeout (4) | Diagnostic | valve more than 2 % off its command for 15 s | back within 2 % | no | |
| RapidPressureDrop (5) | Critical | pressure fell 10 psi or more in 3 s | change back above -5 psi per 3 s **and acknowledged** | **yes** | see below |
| RapidPressureRise (6) | High | pressure rose 10 psi or more in 3 s | change back below +5 psi per 3 s | no | see below |
| LeakSuspected (7) | High | filtered mass-balance loss > 25 bbl/min | loss < 15 bbl/min | no | |
| SisHighHighTrip (8) | Critical | safety loop tripped on pressure | trip reset **and acknowledged** | **yes** | |
| EsdActive (9) | Critical | ESD latched | ESD reset **and acknowledged** | **yes** | |

### Rate-of-change inhibits

The two rate alarms are suppressed:

- for 30 s after the operator starts or stops the pump or changes the valve command,
- for 30 s after any safety-system trip or reset,
- while the safety vent is open (depressurizing is expected), and
- until a full 3-second history exists after power-on.

Without these, a normal pump stop with an open valve looks exactly like a rupture. The cost is
that a rupture within 30 s of an operator action is not caught by rate of change. The leak alarm
still catches it.

## Acknowledge and return-to-normal

- **Acknowledge** (coil 1) acknowledges every alarm at once.
- An alarm that clears before it is acknowledged still counts in the unacknowledged count, and
  the banner reads **RETURNED TO NORMAL - press Acknowledge** until you do.
- Unacknowledged alarms make the banner **flash**; acknowledged ones are solid.
- Latched alarms stay active after the cause has gone until you acknowledge them.

## What the HMI receives

| Register | Meaning |
|---|---|
| `300012` | Highest active priority (0 to 4) |
| `300013` | Active alarm count |
| `300014` | Unacknowledged count |
| `300015` | Bitmask: bit n = alarm on discrete input n. Values: 1 HighPressure, 2 LowSuction, 4 DeadHead, 8 Obstruction, 16 TravelTimeout, 32 RapidDrop, 64 RapidRise, 128 Leak, 256 SisTrip, 512 Esd |

Example: bitmask 5 means HighPressure (1) and PumpDeadHead (4) are active.

## Every alarm event is logged

Raises, returns to normal, operator actions, fault changes and safety actions go to the console
and `soe_log.csv`, one line each, with millisecond timestamps.

## Not implemented

Shelving, alarm rationalization records, alarm-rate (flood) reporting, and per-operator
acknowledgement. See [standards-and-limitations.md](standards-and-limitations.md).
