# Safety system

A separate loop that protects the line when the operator cannot or does not. It keeps its own
state and its own pressure reading, and the operator's screen can only watch it, press ESD, or ask
for a reset.

## Pressure levels

| Level | Value | Basis |
|---|---|---|
| High alarm | 150 psi | Operator warning (75 % of the declared limit) |
| **High-High trip** | **180 psi** | 90 % of the declared limit, leaving room for overshoot |
| Declared maximum operating pressure | 200 psi | A value declared for this twin, not derived from a pipe design |
| Surge ceiling | 220 psi | 110 % of the declared limit |
| Pump shutoff | 250 psi | Physics of the pump model |

The 110 % figure follows the surge rule in US hazardous-liquid pipeline regulation (49 CFR
195.406): pressure during surges may not exceed 110 % of the operating limit, which means the trip
point must sit low enough that the rise during shutdown stays under it. The 180 psi value is not a
standard number. It is a teaching choice with a stated basis.

## What triggers it and what happens

| Trigger | Pump | Valve | Vent |
|---|---|---|---|
| Pressure reaches 180 psi (High-High) | Forced off | Stays under operator control | Opens to relieve pressure |
| Master ESD pressed | Forced off | Forced closed and held | Opens to relieve pressure |

A High-High trip deliberately does **not** close the valve. Pressure is already too high, and closing
the outlet would trap it. An ESD also isolates the line, which is why it closes the valve.

## While tripped

- **Pump Start** is refused and logged.
- During an ESD, the valve command register is forced to 0 within 20 ms of any write, and the
  actuator drives closed.
- The start permissive (`100029`) is off.
- The Critical alarm is latched until acknowledged.

## Reset

A reset pulse is accepted only if something is tripped **and** the safety transmitter reads below
140 psi. Otherwise it is refused and logged with the pressure. An accepted reset:

- clears the trip or ESD and closes the vent,
- **does not restart the pump**, because the operator must start it deliberately,
- leaves the valve command at 0 after an ESD, so the operator must set it again.

## Sequence from a real run

With the pump on and the valve closed:

```
Pressure rises            150 psi  HighPressure alarm raised (orange banner)
                          180 psi  SIS HIGH-HIGH TRIP: pump off, vent open (red banner)
Pressure peaks            about 181 psi (one safety scan of delay)
Vent drains the line      pressure falls while the rate shows negative
Below 140 psi             SIS Reset accepted; pump stays off until restarted
```

The HMI screenshot of this state is `docs/images/sis-high-high-trip.png`.

## Why it is separated

The operator's commands cannot cancel a trip, and the safety loop does not trust the process
loop's variables except its own transmitter value. In industry this separation is the point of
IEC 61511 and ISA-84, and it is the reason attacks on safety controllers (the TRITON malware that
targeted a Triconex controller is the best-known case) matter so much.

## Honest limits

- It is a thread in the same program, sharing the Modbus data store. A real safety system runs on
  separate certified hardware with its own network.
- One transmitter, no voting (a real system would use 2oo3 or similar), no proof-test intervals, no
  SIL calculation.
- The HMI can still write coils directly, because Modbus has no authentication. The twin only
  honors the ESD and reset coils, and nothing else can change the trip state, but an unauthenticated
  writer could press ESD. That is a good thing to demonstrate in a security exercise.
