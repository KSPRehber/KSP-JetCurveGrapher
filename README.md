# Jet Curve Grapher

**See exactly how much thrust your jet makes at any speed and altitude, and where it will
flame out.** One click in an engine's right-click menu opens its thrust curves. That works in
the SPH/VAB while you design and in flight while you fly.

![The Curves page in flight: the Panther's Dry and Wet thrust against Mach and altitude, live markers, a hover tooltip and the intake air line](docs/images/live-curves.png)

A Kerbal Space Program 1.12 mod. No dependencies, no ModuleManager, nothing written to your
craft or save files.

## What it does

Click **Show thrust curve** in the part action window of any air-breathing engine.

![The J-404 Panther's part action window with the Show thrust curve button](docs/images/paw-button.png)

### Curves

Two graphs side by side: thrust **against Mach number** at the altitude set by the slider under
it, and **against altitude** at the Mach number set by its slider. Multi-mode engines show
every mode, so the Panther's Dry and Wet curves sit on the same axes. Past the flameout point
the curve is drawn faintly: the thrust law still gives a number there, but the engine makes none.

Hover anywhere on a graph and a tooltip at the cursor lists every mode's value at that point.

![The Curves page in the SPH, in kN, with the hover tooltip](docs/images/curves.png)

The **Multiplier / Thrust (kN)** switch changes what both pages plot:

- **Multiplier:** thrust as a multiple of the engine's rated thrust.
- **Thrust (kN):** real kilonewtons at full throttle, with your thrust limiter applied. Drag the
  limiter and the graphs follow.

### Envelope

The whole operating range of one mode on one chart: Mach across, altitude up, colour for thrust.

- **Contour lines** join points of equal thrust.
- **The grey region** is where the engine flames out.
- **The dashed line** marks the Mach number above which the engine starts to overheat.

![The Envelope page: the Panther's Wet mode as a heatmap with contours, the flameout region and the heat limit](docs/images/envelope.png)

### Live (in flight)

Tick **Live** and the window follows your vessel:

- **The curves** are redrawn for the air you're actually in.
- **A marker** on each curve shows where every mode is right now. The running mode's marker is
  the larger one.
- **On the envelope** you're a dot with a trail of the last two minutes.
- **The mode switch** follows the engine: toggle the Panther to Wet and the envelope switches with it.
- **The readout** compares the predicted thrust with what the engine is actually making, and
  stays on those live numbers while you hover.

![Live on the Envelope page: the vessel's dot and trail, the mode following the engine, and the intake air line](docs/images/live-envelope.png)

**Intake air.** A line under the readout shows:

- how much air your intakes deliver right now;
- how much this engine needs for full thrust at your current speed and altitude (plus the total
  for all running jets, since they share the air);
- whether that's enough.

If it's short, full throttle makes only that share of the graph's thrust. The line also shows
how much air the engine is actually getting, the same figure as **Prop. Requirement Met** in the
engine's menu. Units are U/s, as the stock menus count them.

### Any atmosphere

Pick any planet or moon with an atmosphere from the **Body** button and type to search. Bodies
without oxygen are marked, because jets get no intake air there.

## Which engines

Every stock air-breathing engine:

| Engine | Modes graphed |
|---|---|
| J-20 "Juno" Basic Jet Engine | one |
| J-33 "Wheesley" Turbofan Engine | one |
| J-404 "Panther" Afterburning Turbofan | Dry and Wet |
| J-X4 "Whiplash" Turbo Ramjet Engine | one |
| J-90 "Goliath" Turbofan Engine | one |
| CR-7 R.A.P.I.E.R. Engine | air-breathing (closed cycle is a rocket, so it's left out) |

Modded engines work too, provided they're stock `ModuleEngines` / `ModuleEnginesFX` whose
thrust depends on speed or air density (`useVelCurve` or `atmChangeFlow`). Mode switching is
read from stock's `MultiModeEngine`. Engines built on **SolverEngines** (Advanced Jet Engine and
friends) compute thrust their own way, so they don't get a button rather than get a wrong graph.

## How it works

### The thrust model

The graphs aren't drawn from the raw curves in the part config. The mod reproduces, line for
line, the maths stock `ModuleEngines` runs every physics frame (decompiled from KSP 1.12.5):

```
ρr     = air density / 1.225                            (density relative to Kerbin sea level)
flow   = atmCurve(ρr) × velCurve(Mach)
if flow > cap:  flow = cap + over / (sharpness + over / cap)    (over = flow − cap; cap = flowMultCap)
flow   = max(flow, CLAMP)
thrust / maxThrust = flow × multFlow × Isp(pressure) / Isp(vacuum) × multIsp
kN     = multiplier × lerp(minThrust, maxThrust, thrust limiter)
flameout when flow < flameoutBar
```

That soft cap is why the Panther's afterburner peaks around **1.7×** at sea level, even though
its raw `velCurve` climbs to 3.63 at Mach 2.5. Graphs drawn from the config alone get this wrong.

**Air.** Curves away from your vessel use each body's standard atmosphere: pressure,
temperature, density and speed of sound from `CelestialBody`. In Live, the Mach graph and the
markers use the real air around the part.

**Intake air.** Supply is the sum of every intake's flow. Need is the engine's fuel-flow request
at full throttle, converted to units of air the way stock does it.

**Checked against the game.** A developer build includes a self-test. It compares every
plotted value with stock's own `ModifyFlow` and `MaxThrustOutputAtm`, and all six stock jets
match to rounding error (about 10⁻⁷). In flight, with full intake air, the predicted thrust
matched the engine's own Thrust readout to within 0.03% (one physics frame of lag while
accelerating) between 3 and 22 km and Mach 0.8 and 2.3, in both of the Panther's modes and with
the limiter at 50%. The intake line's need matched what stock asks for, and its supply-to-need
ratio matched Prop. Requirement Met.

### Drawing

Everything is uGUI inside a stock `PopupDialog`, so the window looks and behaves like KSP's own
dialogs. There's no IMGUI.

- **Line graphs:** 161 samples per curve. A small custom `MaskableGraphic` turns each segment
  into a quad for crisp 2 px lines. Past flameout the curve is redrawn at 30% opacity.
- **Envelope:** the thrust law is evaluated on a 121 × 91 grid and written into a texture with
  bilinear filtering.
  - **Colour:** one blue ramp, dark for low thrust and light for high. Flameout cells are
    neutral grey, so they never read as a value.
  - **Lines:** contours come from marching squares at round levels (1, 2, 2.5 or 5 × 10ⁿ). The
    flameout boundary is the same algorithm run on the fuel-flow field at `flameoutBar`.
  - **Label:** "flameout" sits at the deepest point of the grey region, found with a two-pass
    chamfer distance transform.
- **Axes:** tick steps are round numbers. The value axis grows at once but shrinks only when the
  data falls well below it, so Live doesn't make it jitter.
- **Colour:** the mode colours are a categorical palette checked for colour-vision deficiency
  against the dark plot background. Text always stays in the text colour; a coloured key beside
  a label carries identity.
- **The button:** it's added at runtime from `GameEvents.onPartActionUICreate` as an event on
  the engine module. No new PartModule and no config patch, so there's nothing to save and the
  mod is safe to remove.

## Install

Extract the release zip (`JetCurveGrapher-<version>.zip`) into your KSP folder. It contains
`GameData/JetCurveGrapher/`. Built for KSP 1.12 (tested on 1.12.5).

## Build

Needs Mono's `csc` and a KSP install for the reference assemblies.

```bash
KSP_DIR="/path/to/Kerbal Space Program" ./build.sh     # → GameData/JetCurveGrapher/Plugins/JetCurveGrapher.dll
KSP_DIR="/path/to/Kerbal Space Program" ./release.sh   # → release/JetCurveGrapher-<version>.zip
```

`release.sh` makes a fresh release build, refuses one containing developer-only code, and zips the
DLL with this README and the licence. The version comes from `src/AssemblyInfo.cs`.

## Limitations

- **Standard atmosphere.** The altitude graph and the envelope use each body's standard
  atmosphere. Real air in flight also varies with latitude and time of day, so a live marker can
  sit slightly off the altitude curve. The Mach graph in Live uses the real air, so its markers
  sit exactly on the curve.
- **Graphs show full-throttle, steady-state thrust.** Intake starvation, engine spool-up and
  throttle setting all lower the real number. The live readout and the intake line show those
  effects; the curves don't.
- **Intake air is live only.** The intake line needs a vessel in flight with Live on. Graphs and
  the editor don't predict intake supply.
- **Several jets.** In the intake line, other engines are counted from the game's previous physics
  frame, so two windows' totals can differ by a fraction of a percent while you accelerate. Shutting
  down one of several jets hasn't been tested.
- **Modded engines are graphed with the stock maths.** A `ModuleEngines` subclass that changes the
  thrust law gets the stock curve, not its own. Stock `thrustCurve` (thrust against remaining
  propellant) is ignored. With a thrust limiter on, `throttleIspCurve` is evaluated at full throttle.
  No stock jet uses either curve.
- **Mode switching** is followed only through stock `MultiModeEngine`.
- KSP 1.12.x only.

## License

MIT. See [LICENSE](LICENSE).
