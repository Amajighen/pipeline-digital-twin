# Standards and limitations

This project is a **teaching model**. It is built to behave like the real thing in structure, and
it makes no claim to be compliant with anything. Status is my own judgment call.

| Area | Standard or practice | What the twin does | Real-world practice | Status |
|---|---|---|---|---|
| Alarm priorities, acknowledge, deadband, latching | ISA-18.2 | Four priorities, acknowledge, deadband, latched critical alarms | Same structure | Aligned |
| Alarm rationalization, shelving, rate reporting | ISA-18.2 | None | A large part of ISA-18.2 in practice | Gap |
| Sequence of events | Industry practice | Millisecond timestamps from the PC clock | Timestamps from the field device on a synchronized clock | Partial |
| Safety separated from control | IEC 61511 / ISA-84 | Separate loop, own state and transmitter value, operator cannot cancel a trip | Separate certified hardware and network | Partial |
| Safety integrity | IEC 61511 | One transmitter, no voting, no SIL calculation, no proof tests | Redundant sensing, SIL targets, proof-test intervals | Not modeled |
| Pressure limits | 49 CFR 195.406 (US hazardous liquids) | A declared 200 psi limit, 110 % surge ceiling, trip at 90 % | Limits derived from pipe design and test pressure, surge studies | Partial |
| Leak detection | API RP 1130, 49 CFR 195.444 | Filtered mass balance plus rate of change | Tuned statistical methods, validated against tests | Partial |
| Pressure control | Industry practice | Open loop: the operator commands pump and valve | Closed-loop control with override limits | Gap |
| Protocol security | Industry practice | Modbus TCP, no authentication or encryption | Secured or authenticated transports, segmentation | Gap (and instructive) |
| HMI design | ISA-101 | Dark gray base, color for alarm priority | Muted palette, color only for abnormal states | Partial |

## What is deliberately not here

Multi-station routing, pigging, temperature and viscosity effects, compressible gas flow, redundant
transmitters, bypass management, operator authorization levels, and a historian with trend
storage.

## Fluid

The model uses crude oil constants (density 850 kg/m³, liquid-like flow equations). A natural gas
pipeline is regulated under a different part of the US rules and behaves differently
(compressible, with different relief requirements). Changing the fluid means changing the physics,
not just the labels.

## Using the numbers

Every pressure, flow rate and threshold is a teaching value. Do not take any of them as a
design basis, and do not use this program to protect real equipment.
