# Register map

The twin is a Modbus TCP slave: **unit ID 1, port 502**.

## Addressing

| Table | Protocol address | Modicon reference | NModbus4 data store index |
|---|---|---|---|
| Coils (read/write bits) | n | `000001 + n` | n + 1 |
| Discrete inputs (read-only bits) | n | `100001 + n` | n + 1 |
| Input registers (read-only 16-bit) | n | `300001 + n` | n + 1 |
| Holding registers (read/write 16-bit) | n | `400001 + n` | n + 1 |

NModbus4 keeps a dummy element at index 0, so protocol address 0 lives at index 1. The twin code
hides this behind one helper, `Ix(address)`. Every address in this document is the **protocol
address**, and the Modicon reference is the form the HMI controls take.

Confirmed on a working HMI: `4xxxxx` (valve input), `3xxxxx` (meters), and `1xxxxx` (indicator
lights) all work in AdvancedHMI's address properties.

## Coils (commands from the HMI)

| Addr | HMI ref | Name | Behavior |
|---|---|---|---|
| 0 | `000001` | Pump start | Pulse. Latches the pump on. Cleared by the twin. Refused while the safety system is tripped. |
| 1 | `000002` | Alarm acknowledge | Pulse. Acknowledges every alarm. Cleared by the twin. |
| 2 | `000003` | Totalizer reset | Pulse. Zeroes the delivered-volume counter. Cleared by the twin. |
| 3 | `000004` | Pump stop | Pulse. Latches the pump off. Wins over a simultaneous start. |
| 4 | `000005` | Master ESD | Pulse. Latches ESD: pump off, valve forced closed, vent open. |
| 5 | `000006` | SIS reset | Pulse. Accepted only below 140 psi and only if something is tripped. |
| 10 | `000011` | Sim fault: strainer | Toggle. Blocked suction strainer (cavitation). |
| 11 | `000012` | Sim fault: obstruction | Toggle. Valve jams at 85 %. |
| 12 | `000013` | Sim fault: rupture | Toggle. Large leak. |
| 13 | `000014` | Sim fault: small leak | Toggle. Small leak. |

"Pulse" means the HMI writes 1 and the twin clears it. The coils are scanned every 10 ms.

## Holding registers

| Addr | HMI ref | Name | Range |
|---|---|---|---|
| 0 | `400001` | Valve position command | 0 to 100 %. Forced to 0 while an ESD is active. |

## Input registers (read-only)

| Addr | HMI ref | Name | Unit | Notes |
|---|---|---|---|---|
| 0 | `300001` | Discharge pressure | psi | |
| 1 | `300002` | Suction pressure | psi | |
| 2 | `300003` | Differential pressure | psi | Discharge minus suction, never negative |
| 3 | `300004` | Flow in | bbl/min | Pump-side meter, about 0.5 % noise |
| 4 | `300005` | Flow out | bbl/min | Delivery-side meter, about 0.5 % noise |
| 5 | `300006` | Mass flow | kg/s | Coriolis on the pump discharge |
| 6 | `300007` | Totalizer, low word | bbl | 32-bit value = register 7 x 65536 + register 6 |
| 7 | `300008` | Totalizer, high word | bbl | |
| 8 | `300009` | Valve actual position | % | |
| 9 | `300010` | Valve actuator torque | % of rated | |
| 10 | `300011` | Pressure rate of change | 0.1 psi/s | **Signed** 16-bit, 3 s window. 10 means 1.0 psi/s. |
| 11 | `300012` | Highest active alarm priority | 0 to 4 | 0 none, 1 Diagnostic, 2 Low, 3 High, 4 Critical |
| 12 | `300013` | Active alarm count | | |
| 13 | `300014` | Unacknowledged alarm count | | Includes alarms that returned to normal but were never acknowledged |
| 14 | `300015` | Active-alarm bitmask | | Bit n set means the alarm on discrete input n is active |
| 15 | `300016` | Estimated unaccounted loss | bbl/min | Filtered mass-balance imbalance, never negative |
| 16 | `300017` | Safety pressure transmitter | psi | The safety loop's own reading |

A meter on `300001` that reads like the suction value, or a banner that never lists alarm names,
points to a wrong address on that control.

## Discrete inputs (read-only)

### Alarms (bit n of the bitmask in input register 14 matches discrete input n)

| Addr | HMI ref | Alarm | Priority |
|---|---|---|---|
| 0 | `100001` | HighPressure | High |
| 1 | `100002` | LowSuctionPressure | High |
| 2 | `100003` | PumpDeadHead | Low |
| 3 | `100004` | ValveObstruction | High |
| 4 | `100005` | ValveTravelTimeout | Diagnostic |
| 5 | `100006` | RapidPressureDrop | Critical (latched) |
| 6 | `100007` | RapidPressureRise | High |
| 7 | `100008` | LeakSuspected | High |
| 8 | `100009` | SisHighHighTrip | Critical (latched) |
| 9 | `100010` | EsdActive | Critical (latched) |

Thresholds and inhibits for each are in [alarms.md](alarms.md).

### Status

| Addr | HMI ref | Meaning |
|---|---|---|
| 16 | `100017` | Pump running |
| 17 | `100018` | Valve fully open (limit switch) |
| 18 | `100019` | Valve fully closed (limit switch) |
| 19 | `100020` | Valve moving |
| 20 | `100021` | Pump cavitating |
| 21 | `100022` | Fault active: strainer |
| 22 | `100023` | Fault active: valve obstruction |
| 23 | `100024` | Fault active: rupture |
| 24 | `100025` | Fault active: small leak |
| 25 | `100026` | Safety system: High-High trip |
| 26 | `100027` | Safety system: ESD latched |
| 27 | `100028` | Vent open |
| 28 | `100029` | Start permissive (nothing tripped) |

## HMI control bindings

| Control on the screen | Type | Property | Address |
|---|---|---|---|
| Discharge Psi | DigitalPanelMeter | `PLCAddressValue` | `300001` |
| Suction Psi | DigitalPanelMeter | `PLCAddressValue` | `300002` |
| Diff Psi | DigitalPanelMeter | `PLCAddressValue` | `300003` |
| Flow In bbl/min | DigitalPanelMeter | `PLCAddressValue` | `300004` |
| Flow Out bbl/min | DigitalPanelMeter | `PLCAddressValue` | `300005` |
| Totalizer bbl | DigitalPanelMeter | `PLCAddressValue` | `300007` (low word only, wraps at 65,535) |
| Valve Open % | DigitalPanelMeter | `PLCAddressValue` | `300009` |
| Torque % | DigitalPanelMeter | `PLCAddressValue` | `300010` |
| Rate Psi/s | DigitalPanelMeter | `PLCAddressValue` | `300011` (tenths of psi/s, signed) |
| Leak est bbl/min | DigitalPanelMeter | `PLCAddressValue` | `300016` |
| Torque bar | BarLevel | `PLCAddressValue` | `300010` |
| Running | PilotLight | `PLCAddressValue` | `100017` |
| Cavitation | PilotLight | `PLCAddressValue` | `100021` |
| High Pressure | PilotLight | `PLCAddressValue` | `100001` |
| Open / Closed / Moving | PilotLight | `PLCAddressValue` | `100018` / `100019` / `100020` |
| SIS Tripped / ESD Active | PilotLight | `PLCAddressValue` | `100026` / `100027` |
| Pump Start | BasicButton | `PLCAddressClick` | `000001` |
| Pump Stop | BasicButton | `PLCAddressClick` | `000004` |
| Acknowledge | MomentaryButton | `PLCAddressClick` | `000002` |
| ESD | BasicButton | `PLCAddressClick` | `000005` |
| SIS Reset | BasicButton | `PLCAddressClick` | `000006` |
| Sim Leak / Sim Rupture | BasicButton | `PLCAddressClick` | `000014` / `000013` |
| Valve setpoint | KeyboardInput | `PLCAddressWriteValue` | `400001` |
| `subPriority` | DataSubscriber | `PLCAddressValue` | `300012` |
| `subActive` | DataSubscriber | `PLCAddressValue` | `300013` |
| `subUnacked` | DataSubscriber | `PLCAddressValue` | `300014` |
| `subMask` | DataSubscriber | `PLCAddressValue` | `300015` |

All of them also need `ComComponent` set to `ModbusTCPCom1`. The `Pipe` control and the labels have
no address.
