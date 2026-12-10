# HMI build guide

How to rebuild the operator screen in AdvancedHMI (v3.99x, Visual Studio). Every address here comes
from [register-map.md](register-map.md).

## Layout

The screen follows a simple rule: pump things on the left, valve things on the right, readings in
the middle, safety and alarms along the bottom.

```
 Pump                                                                  Valve
 [Pump Start]      Discharge          [torque bar][valve input]     Valve Open %        [Pump Stop]
 [Sim Rupture]     Flow In     Rate Psi/s              Flow Out                          [Sim Leak]
 (Running)         Suction     Leak est                Torque %                          (Closed)
 (Cavitation)      Diff Psi    [Acknowledge]           Totalizer                         (Moving)
 (High Pressure)
 [ESD] (ESD Active)         ======== pipe ========         (SIS Tripped) [SIS Reset]     (Open)
 [ alarm banner: priority color, alarm names, Active n  Unacked n ]
```

Background: dark gray (about RGB 55, 58, 63). Color is for state, not decoration.

## Parts list

| Count | Part | Used for |
|---|---|---|
| 1 | `ModbusTCPCom` (`ModbusTCPCom1`) | The connection. Every control's `ComComponent` points at it. |
| 10 | `DigitalPanelMeter` | Discharge, Suction, Diff, Flow In, Flow Out, Totalizer, Valve Open %, Torque %, Rate, Leak est |
| 8 | `PilotLight` | Running, Cavitation, High Pressure, Open, Closed, Moving, ESD Active, SIS Tripped |
| 6 | `BasicButton` | Pump Start, Pump Stop, ESD, SIS Reset, Sim Leak, Sim Rupture |
| 1 | `MomentaryButton` | Acknowledge |
| 1 | `KeyboardInput` | Valve setpoint |
| 1 | `BarLevel` | Torque bar |
| 1 | `Pipe` | The pipeline drawing. It has **no address**. |
| 4 | `DataSubscriber` | `subPriority`, `subActive`, `subUnacked`, `subMask` (invisible, in the component tray) |
| 1 | `Panel` named `AlarmBanner` | The banner, docked to the bottom |
| several | `Label` | Captions such as PUMP and VALVE |

## Connection

Set these on `ModbusTCPCom1`: the twin's IP address (`127.0.0.1` on the same machine), port 502,
unit ID 1. Start the twin before the HMI.

## Binding each control

Copy a working control, then change its address and caption. Copying keeps the settings that
already work (such as the button output type), so there is less to get wrong.

- **Meters, bar and lights:** put the address in `PLCAddressValue`.
- **Buttons:** put the address in `PLCAddressClick`.
- **Valve input:** the address goes in `PLCAddressWriteValue`.
- **DataSubscribers:** `PLCAddressValue`, plus `ComComponent`.

The full table is at the end of [register-map.md](register-map.md).

### Pushbutton behavior

The Start, Stop, ESD, SIS Reset, Sim Leak and Sim Rupture buttons all write **1 on press and 0 on
release**. That is fine, and it is what the twin expects: it catches the 1 within 10 ms, latches the
state, clears the coil, and ignores the 0.

Pump Start uses `000001` and Pump Stop uses `000004`. Pump Stop must **not** point at `000001`, or it will
write to the start coil and never stop anything.

## The alarm banner (code-behind)

`hmi/MainForm.vb` adds a label inside the `AlarmBanner` panel. Four `DataSubscriber`s feed it:

| Subscriber | Address | What the banner does with it |
|---|---|---|
| `subPriority` | `300012` | Picks the color (red, orange, yellow, blue-gray, or gray for normal) |
| `subActive` | `300013` | Active count |
| `subUnacked` | `300014` | Flashing when above zero |
| `subMask` | `300015` | Which alarm names to list |

The names in the table must match exactly, because the code attaches handlers by name
(`Handles subPriority.DataChanged`). A missing or misnamed subscriber causes the build error
`BC30506: Handles clause requires a WithEvents variable`.

### Installing the code

1. Open `MainForm.vb` in code view.
2. Select everything, delete it, and paste the contents of `hmi/MainForm.vb`.
3. Build. The Error List should be empty.

The file keeps the generated pieces AdvancedHMI needs (`Inherits`, `NotFirstShow`, the visibility
and closing handlers, and the empty `LicenseNote_Click` and `Label7_Click` handlers). If your
designer no longer has `LicenseNote` or `Label7`, delete those two handlers.

## Check it

1. Start the twin, then the HMI.
2. Press **Pump Start**. Running lights and Flow In rises.
3. Type 50 in the valve box. Valve Open % climbs over about 5 seconds, Moving lights, and Discharge
   settles near 105 psi.
4. Set the valve to 0 and watch Discharge climb. At 150 psi High Pressure lights and the banner turns
   orange. At 180 psi the safety loop trips the pump and the banner turns red.
5. Press **Acknowledge**, wait for pressure to fall below 140 psi, press **SIS Reset**, then press
   **Pump Start**.

