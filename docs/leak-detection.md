# Leak detection

Computational pipeline monitoring by **mass balance**: what went into the line should equal what
came out plus what the line itself absorbed. Whatever is left is loss.

## The calculation (every 250 ms)

```
line-pack flow = (P_now - P_before) / dt / compliance          bbl/min the line absorbed
imbalance      = flow_in - flow_out - vent_flow - line-pack flow
filtered       = filtered + (imbalance - filtered) x dt / 15 s
```

- `flow_in` and `flow_out` are the noisy meter readings (about 0.5 % noise each).
- `vent_flow` is the safety vent, treated as a known, metered outflow so a controlled
  depressurization does not look like a leak.
- `compliance` is 0.01 psi/s per bbl/min, the same constant the physics uses.

## Alarm

| | Value |
|---|---|
| Raises | filtered loss above 25 bbl/min |
| Clears | filtered loss below 15 bbl/min |
| Averaging time | 15 s |
| Published estimate | input register 15 (`300016`), never negative |

25 bbl/min is about 5 % of the pump's rated flow. A leak smaller than that never alarms.

## What it catches that rate of change does not

| Event | Rate-of-change alarm | Mass balance |
|---|---|---|
| Rupture | Yes, pressure drops fast | Yes |
| Small leak (about 55 bbl/min at 50 % valve) | No, pressure sinks too slowly | Yes, within about 10 s in the self-test |
| Pump stop or valve change | Inhibited | No false alarm (checked in the self-test) |

The rupture screenshot (`docs/images/rupture-leak-detected.png`) shows the estimate at 198 bbl/min
and still rising toward the true loss of about 215, while flow in (501) clearly exceeds flow out (284).

## Why this is easier than a real system

The twin knows its line compliance exactly, has no temperature effects, no meter drift, and no
slack-line behavior. A real system tunes compliance per pipe segment, compensates for temperature and
density, and uses statistical methods and long baselines (API RP 1130 describes the approach, and
US operators of hazardous-liquid lines are subject to leak-detection requirements under 49 CFR
195.444). Treat this as a clear demonstration of the method, not a validated detector.

## Tuning

| Want | Change | Effect |
|---|---|---|
| Detect smaller leaks | lower `LeakSetBblMin` | More sensitive, more false-alarm risk |
| Faster detection | lower `ImbalanceFilterSeconds` | Noisier estimate |
| More meter noise | the `0.005` factor in `Step` | Needs a higher threshold or a longer filter |

After any change, run `--selftest`. Scenario 9 proves there are no false alarms through normal
operating changes.
