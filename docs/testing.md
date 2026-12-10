# Testing

Three kinds of evidence, with different strengths. They are kept separate so you can see what
each one proves.

## 1. Automated self-test (66 checks, 13 scenarios)

```
PipelineDigitalTwin.exe --selftest
```

It drives the real simulation code the way the HMI does (pulses on coils, a valve value in the
holding register), advances **simulated** time, and reads the result registers. The run takes about a
second and the exit code is 0 only if every check passes.

| # | Scenario | Checks |
|---|---|---|
| 1 | Power-on state | 4 |
| 2 | Start/stop pushbuttons (seal-in) | 5 |
| 3 | Valve actuator travel | 4 |
| 4 | Steady state at valve 50 % | 5 |
| 5 | High-pressure alarm, deadband, acknowledge | 7 |
| 6 | Safety High-High trip, lockout, reset | 12 |
| 7 | Master ESD | 8 |
| 8 | Leak detection | 5 |
| 9 | No false leak alarms through normal changes | 1 |
| 10 | Valve obstruction | 5 |
| 11 | Blocked strainer and cavitation | 4 |
| 12 | Rupture and the latched critical alarm | 4 |
| 13 | Totalizer | 2 |

The development run used a stand-in for NModbus4 (the real package could not be installed in the
sandbox). The checks exercise the twin's own code, but run `--selftest` in your build to see it pass
against the real library.

### Output of the development run

```

```

## 2. On the HMI (screenshots in `docs/images`)

| Screenshot | What it shows | Consistency check |
|---|---|---|
| `normal-operation.png` | Pump on, valve 100 %, banner NORMAL | Discharge 37 matches the model (37.3 at a fully open valve). Flow in 490 and out 492 agree. Diff 20 is discharge minus suction. |
| `high-pressure-alarm.png` | Valve 0 %, pressure 177 and rising 2.6 psi/s, banner HIGH with 3 active, High Pressure lit | Flow in 253 matches the pump curve at 177 psi (about 250). |
| `sis-high-high-trip.png` | After the trip: pump off, Discharge 8 and falling at -4.1 psi/s, SIS Tripped lit, red CRITICAL banner | Flow out 231 matches the open valve at 8 psi (about 226 to 230). A negative rate displays correctly. |
| `rupture-leak-detected.png` | Flow in 501 vs flow out 284, leak estimate 198, banner HIGH with 1 active | Flow out matches 13 psi through a fully open valve (about 284 to 288). Estimate is still rising toward about 215. |

Visible on these screens: Running, Open, Closed, Moving, High Pressure and SIS Tripped lights,
the red, orange and gray banner states, and the live meters.

## 3. Not yet verified on the HMI

| Item | Why it is unverified | Covered elsewhere |
|---|---|---|
| ESD and SIS Reset buttons | Not pressed in any capture | Automated scenarios 6 and 7 |
| Sim Leak button | The live recording shows the cursor on it but no leak develops: flows stay balanced and the estimate stays 0 | Automated scenario 8 |
| Alarm **names** in the banner | Not shown in the captured screenshots | Pending HMI verification |
| Strainer and obstruction faults | No buttons on the screen | Automated scenarios 10 and 11 |

## Manual HMI test plan

1. **Normal:** start the pump, set the valve to 50. Expect Discharge near 105, flows within a few
   percent, banner NORMAL.
2. **High pressure:** set the valve to 30. Expect Discharge near 158, High Pressure lit, orange banner
   flashing. Press Acknowledge: it stops flashing.
3. **Trip:** set the valve to 0. Expect the trip at about 180, the pump off, SIS Tripped lit, red banner.
4. **Recovery:** wait for pressure below 140, press SIS Reset, press Pump Start.
5. **ESD:** with the valve at 50, press ESD. Expect the pump off, the valve closing to 0, ESD Active
   lit. Type a valve value: it is ignored. Reset, then set the valve again.
6. **Leak:** valve 50, pump on, press Sim Leak. Expect the estimate to climb toward 55 and the
   banner to list LeakSuspected within about 10 to 20 s. Press it again to repair.
7. **Rupture:** valve 50, press Sim Rupture. Expect a red RapidPressureDrop banner that stays until
   acknowledged.
