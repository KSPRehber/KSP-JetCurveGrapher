using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace JetCurveGrapher
{
    public enum Page { Curves, Envelope }

    /// <summary>
    /// One window for one part. Page 1 (Curves): thrust against Mach and against altitude side
    /// by side. Page 2 (Envelope): thrust over Mach × altitude as a heatmap. Holds the shared
    /// state (body, conditions, Live) and the readout; the drawing is CurveView / EnvelopeView.
    /// </summary>
    public sealed class GraphWindow
    {
        const float GraphW = 383f, GraphH = 250f, Gap = 4f;
        const float FullW = GraphW * 2f + Gap;
        const int TrailMax = 480;              // 2 minutes at 4 samples a second
        const float TrailInterval = 0.25f;

        public readonly Part Part;
        public readonly List<EngineMode> Modes;
        public readonly CurvePlot MachPlot, AltPlot;
        public readonly Envelope Envelope;
        public readonly BodyPicker Picker;

        public Page Page = Page.Curves;
        /// <summary>Flight only: conditions and body follow the vessel; markers show where the engines are.</summary>
        public bool Live { get; private set; }
        public CelestialBody Body { get; private set; }
        /// <summary>Altitude the Mach graph is drawn at (follows the vessel when Live).</summary>
        public double AltitudeKm;
        /// <summary>Mach the altitude graph is drawn at (follows the vessel when Live).</summary>
        public double Mach;
        /// <summary>Index into Modes of the mode the envelope shows (follows the running mode when Live).</summary>
        public int EnvelopeMode;
        /// <summary>Graphs show thrust in kN (rated thrust × thrust limiter) instead of the multiplier.</summary>
        public bool ShowKN { get; private set; }

        public float MachMax { get; private set; }
        public float AltMaxKm { get; private set; }
        public string NoDataReason { get; private set; }
        public bool Closed { get; private set; }

        /// <summary>Live: (Mach, km) every quarter second, oldest first.</summary>
        public readonly List<Vector2> Trail = new List<Vector2>();
        public int TrailVersion { get; private set; }

        PopupDialog popup;
        CelestialBody rangeBody;
        bool dirty = true;
        float lastCompute, lastTrail;
        int lastTickFrame = -1;
        float[] drawnScales;

        public GraphWindow(Part part)
        {
            Part = part;
            Modes = Engines.ModesOf(part);
            MachPlot = new CurvePlot(this, Axis.Mach);
            AltPlot = new CurvePlot(this, Axis.Altitude);
            Envelope = new Envelope(this);
            Picker = new BodyPicker(this);

            Live = InFlight;
            Body = InFlight ? part.vessel.mainBody : FlightGlobals.GetHomeBody();
            EnvelopeMode = Math.Max(0, RunningMode());

            float mm = 0f;
            foreach (EngineMode m in Modes) mm = Mathf.Max(mm, m.MaxMach());
            MachMax = mm > 0f ? Mathf.Ceil(mm * 2f) / 2f : 3f;
        }

        public bool InFlight
        {
            get { return HighLogic.LoadedSceneIsFlight && Part != null && Part.vessel != null; }
        }

        public string Title
        {
            get { return "Thrust curve: " + (Part != null && Part.partInfo != null ? Part.partInfo.title : "?"); }
        }

        public string BodyName { get { return Body != null ? BodyPicker.Name(Body) : "?"; } }

        // ---------------------------------------------------------------- dialog

        public void Spawn(int stackIndex)
        {
            var top = new DialogGUIHorizontalLayout(false, false, 4f, new RectOffset(), TextAnchor.MiddleLeft,
                new DialogGUIToggleButton(() => Page == Page.Curves, "Curves", on => { if (on) Page = Page.Curves; }, 100f, 26f),
                new DialogGUIToggleButton(() => Page == Page.Envelope, "Envelope", on => { if (on) Page = Page.Envelope; }, 100f, 26f),
                new DialogGUISpace(16f),
                new DialogGUIToggleButton(() => !ShowKN, "Multiplier", on => { if (on) SetShowKN(false); }, 90f, 26f),
                new DialogGUIToggleButton(() => ShowKN, "Thrust (kN)", on => { if (on) SetShowKN(true); }, 100f, 26f),
                new DialogGUIFlexibleSpace());
            if (InFlight)
                top.AddChild(new DialogGUIToggle(() => Live, "Live", SetLive, 70f, 26f));
            var bodyButton = new DialogGUIButton(() => "Body: " + BodyName, Picker.Toggle, 150f, 26f, false);
            bodyButton.OptionInteractableCondition = () => !Live;
            top.AddChild(bodyButton);

            // Page 1: the two slices side by side, each with the slider for its fixed condition.
            var altSlider = new DialogGUISlider(() => Ratio(AltitudeKm, AltMaxKm), 0f, 1f, false, GraphW - 130f, 20f,
                v => { AltitudeKm = v * AltMaxKm; dirty = true; });
            altSlider.OptionInteractableCondition = () => !Live;
            var machSlider = new DialogGUISlider(() => Ratio(Mach, MachMax), 0f, 1f, false, GraphW - 130f, 20f,
                v => { Mach = v * MachMax; dirty = true; });
            machSlider.OptionInteractableCondition = () => !Live;

            var machColumn = new DialogGUIVerticalLayout(false, false, 2f, new RectOffset(), TextAnchor.UpperLeft,
                new DialogGUIPlot<CurveView>(this, GraphW, GraphH, v => v.Axis = Axis.Mach),
                new DialogGUIHorizontalLayout(false, false, 6f, new RectOffset(), TextAnchor.MiddleLeft,
                    new DialogGUILabel(() => "at altitude " + F(AltitudeKm, "0.0") + " km", 124f), altSlider));
            var altColumn = new DialogGUIVerticalLayout(false, false, 2f, new RectOffset(), TextAnchor.UpperLeft,
                new DialogGUIPlot<CurveView>(this, GraphW, GraphH, v => v.Axis = Axis.Altitude),
                new DialogGUIHorizontalLayout(false, false, 6f, new RectOffset(), TextAnchor.MiddleLeft,
                    new DialogGUILabel(() => "at Mach " + F(Mach, "0.00"), 124f), machSlider));
            var curvesPage = new DialogGUIHorizontalLayout(false, false, Gap, new RectOffset(), TextAnchor.UpperLeft, machColumn, altColumn);
            curvesPage.OptionEnabledCondition = () => Page == Page.Curves;

            // Page 2: the envelope, with a mode switch for multi-mode engines. Live follows the
            // running mode, so the switch only shows it then.
            var modeRow = new DialogGUIHorizontalLayout(false, false, 4f, new RectOffset(), TextAnchor.MiddleLeft);
            if (Modes.Count > 1)
            {
                modeRow.AddChild(new DialogGUILabel("Mode", 44f));
                for (int i = 0; i < Modes.Count; i++)
                {
                    int index = i;
                    var modeButton = new DialogGUIToggleButton(() => EnvelopeMode == index, Modes[i].Label,
                        on => { if (on && !Live) EnvelopeMode = index; }, 90f, 24f);
                    modeButton.OptionInteractableCondition = () => !Live;
                    modeRow.AddChild(modeButton);
                }
                modeRow.AddChild(new DialogGUILabel(() => Live ? "following the engine: " + Envelope.Mode.Label : "", 220f));
            }
            modeRow.AddChild(new DialogGUIFlexibleSpace());
            modeRow.AddChild(new DialogGUILabel(() => "contours every " + F(Ticks.NiceStep(Envelope.VMax, 5), "0.##") + UnitSuffix, 160f));
            var envelopePage = new DialogGUIVerticalLayout(false, false, 2f, new RectOffset(), TextAnchor.UpperLeft,
                modeRow,
                new DialogGUIPlot<EnvelopeView>(this, FullW, GraphH));
            envelopePage.OptionEnabledCondition = () => Page == Page.Envelope;

            var bottom = new DialogGUIHorizontalLayout(false, false, 4f, new RectOffset(), TextAnchor.MiddleLeft,
                new DialogGUIFlexibleSpace(), new DialogGUIButton("Close", Close, 90f, 26f, false));

            var layout = new DialogGUIVerticalLayout(false, false, 4f, new RectOffset(4, 4, 4, 4), TextAnchor.UpperLeft,
                top, curvesPage, envelopePage,
                new DialogGUILabel(Readout, FullW, 52f));
            if (InFlight) layout.AddChild(new DialogGUILabel(IntakeNotice, FullW, 36f));
            layout.AddChild(bottom);

            float offset = 0.02f * (stackIndex % 5);
            var dialog = new MultiOptionDialog("JetCurveGrapher_" + Part.GetInstanceID(), "", Title, HighLogic.UISkin,
                new Rect(0.5f + offset, 0.5f - offset, FullW + 30f, 440f), layout);
            popup = PopupDialog.SpawnPopupDialog(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), dialog, false, HighLogic.UISkin, false);
        }

        public void Close()
        {
            if (Closed) return;
            Closed = true;
            Picker.Close();
            PopupDialog p = popup;
            popup = null;
            if (p != null) p.Dismiss();
            if (JetCurveGrapherAddon.Instance != null) JetCurveGrapherAddon.Instance.Forget(this);
        }

        /// <summary>The dialog went away without Close (scene change, PopupDialog.ClearPopUps).</summary>
        internal void OnViewDestroyed()
        {
            popup = null;
            Close();
        }

        // ---------------------------------------------------------------- state changes

        public void SetLive(bool on)
        {
            Live = on && InFlight;
            if (Live)
            {
                Picker.Close();
                SetBody(Part.vessel.mainBody);
            }
            dirty = true;
        }

        public void SetBody(CelestialBody body)
        {
            if (body == null || body == Body) return;
            Body = body;
            MachPlot.ResetScale();
            AltPlot.ResetScale();
            Trail.Clear();
            TrailVersion++;
            dirty = true;
        }

        public void SetShowKN(bool on)
        {
            if (on == ShowKN) return;
            ShowKN = on;
            MachPlot.ResetScale();
            AltPlot.ResetScale();
            dirty = true;
        }

        public void MarkDirty() { dirty = true; }

        /// <summary>Runs this frame's tick again, so a change is visible to the caller at once.</summary>
        public void RefreshNow()
        {
            lastTickFrame = -1;
            Tick();
        }

        // ---------------------------------------------------------------- per frame

        /// <summary>Called by every visible view each frame; does its work once per frame.</summary>
        public void Tick()
        {
            if (Closed || Time.frameCount == lastTickFrame) return;
            lastTickFrame = Time.frameCount;
            if (Part == null) { Close(); return; }   // part deleted (editor) or destroyed (flight)
            if (Live && !InFlight) Live = false;
            if (Live)
            {
                if (Body != Part.vessel.mainBody) SetBody(Part.vessel.mainBody);
                int running = RunningMode();
                if (running >= 0) EnvelopeMode = running;   // none: a RAPIER in closed cycle keeps the last one
                if (Time.unscaledTime - lastCompute > 0.1f) dirty = true;
                SampleTrail();
            }
            if (ScalesChanged())
            {
                // A limiter change is deliberate, not Live jitter: fit the axes to it at once.
                MachPlot.ResetScale();
                AltPlot.ResetScale();
                dirty = true;
            }
            if (dirty)
            {
                Recompute();
                dirty = false;
                lastCompute = Time.unscaledTime;
            }
            Envelope.Refresh();
        }

        void Recompute()
        {
            NoDataReason = null;
            if (Modes.Count == 0) NoDataReason = "No air-breathing engine on this part";
            else if (Body == null || !Body.atmosphere) NoDataReason = BodyName + " has no atmosphere";
            else if (rangeBody != Body)
            {
                AltMaxKm = AltitudeRangeKm(Body);
                rangeBody = Body;
                if (!Live) AltitudeKm = Math.Min(AltitudeKm, AltMaxKm);
            }
            if (Live)
            {
                AltitudeKm = Part.vessel.altitude / 1000.0;
                Mach = Part.machNumber;
            }
            MachPlot.Recompute();
            AltPlot.Recompute();
        }

        void SampleTrail()
        {
            if (Time.unscaledTime - lastTrail < TrailInterval) return;
            lastTrail = Time.unscaledTime;
            var p = new Vector2((float)Part.machNumber, (float)(Part.vessel.altitude / 1000.0));
            if (Trail.Count > 0 && (Trail[Trail.Count - 1] - p).sqrMagnitude < 1e-6f) return;
            Trail.Add(p);
            if (Trail.Count > TrailMax) Trail.RemoveAt(0);
            TrailVersion++;
        }

        /// <summary>
        /// Top of the altitude axis: a little above the highest altitude where any mode, at any
        /// Mach, still burns (fuel-flow multiplier at or above its flameoutBar). Rounded up to 5 km.
        /// </summary>
        float AltitudeRangeKm(CelestialBody body)
        {
            double depth = body.atmosphereDepth;
            double last = 0;
            const int altSteps = 240, machSteps = 48;
            for (int i = 0; i <= altSteps; i++)
            {
                double alt = depth * i / altSteps;
                Atmo a = Atmo.At(body, alt);
                bool burns = false;
                foreach (EngineMode m in Modes)
                    for (int j = 0; j <= machSteps && !burns; j++)
                        burns = m.Burns(MachMax * j / machSteps, a.DensityRatio);
                if (burns) last = alt;
            }
            double km = Math.Ceiling(last * 1.1 / 5000.0) * 5.0;
            return (float)Math.Max(5.0, Math.Min(km, Math.Ceiling(depth / 1000.0)));
        }

        // ---------------------------------------------------------------- values

        /// <summary>Index into Modes of the mode the engine is running, or -1 if none of them is.</summary>
        public int RunningMode()
        {
            for (int i = 0; i < Modes.Count; i++)
                if (Engines.IsSelected(Modes[i])) return i;
            return -1;
        }

        /// <summary>What the graphs plot per unit of thrust multiplier: 1, or kN at full throttle.</summary>
        public float Scale(EngineMode m)
        {
            return ShowKN ? m.ThrustKN(1f) : 1f;
        }

        /// <summary>The smallest top a graph's value axis may have, in the units shown.</summary>
        public float MinAxisTop(EngineMode m)
        {
            return 0.25f * Mathf.Max(Scale(m), 1f);
        }

        public string ValueTitle { get { return ShowKN ? "Thrust (kN)" : "Thrust multiplier"; } }
        public string UnitSuffix { get { return ShowKN ? " kN" : "×"; } }

        /// <summary>In kN, the thrust limiter is part of the scale: redraw when it moves.</summary>
        bool ScalesChanged()
        {
            if (drawnScales == null) drawnScales = new float[Modes.Count];
            bool changed = false;
            for (int i = 0; i < Modes.Count; i++)
            {
                float s = Scale(Modes[i]);
                if (s != drawnScales[i]) { drawnScales[i] = s; changed = true; }
            }
            return changed;
        }

        /// <summary>Live: the model's multiplier for this mode at the part's real conditions.</summary>
        public bool LiveNow(EngineMode m, out float mult)
        {
            mult = 0f;
            if (!Live || Part == null || Part.vessel == null) return false;
            mult = m.ThrustMult(Part.machNumber, Part.atmDensity * Atmo.DensityToRatio, Part.staticPressureAtm);
            return true;
        }

        public string Readout()
        {
            if (NoDataReason != null) return NoDataReason;
            var sb = new StringBuilder();
            sb.Append(Live ? "Live on " : "On ").Append(BodyName).Append(". ");
            if (Page == Page.Curves)
                sb.Append("Mach graph at ").Append(F(AltitudeKm, "0.0")).Append(" km (air ")
                  .Append(F(MachPlot.DensityRatio / Atmo.DensityToRatio, "0.000")).Append(" kg/m³); altitude graph at Mach ")
                  .Append(F(Mach, "0.00")).Append('.');
            else
                sb.Append(Envelope.Mode.Label == "Thrust" ? "" : Envelope.Mode.Label + " mode. ")
                  .Append("Grey: flameout (fuel-flow multiplier below ").Append(F(Envelope.Mode.Engine.flameoutBar, "0.0##")).Append(").");
            sb.Append('\n');

            // Live keeps the line on where the engines are now; the tooltip at the pointer
            // carries hover values. Otherwise the line repeats the hover values.
            if (Live)
            {
                sb.Append("Now Mach ").Append(F(Part.machNumber, "0.00")).Append(", ")
                  .Append(F(Part.vessel.altitude / 1000.0, "0.0")).Append(" km: ");
                foreach (EngineMode m in Modes)
                {
                    float y;
                    LiveNow(m, out y);
                    ModuleEngines e = m.Engine;
                    AppendMode(sb, m, y, e.EngineIgnited && Engines.IsSelected(m) ? e.finalThrust : float.NaN);
                }
            }
            else if (!float.IsNaN(MachPlot.HoverX)) sb.Append(HoverReadout(Axis.Mach, MachPlot.HoverX));
            else if (!float.IsNaN(AltPlot.HoverX)) sb.Append(HoverReadout(Axis.Altitude, AltPlot.HoverX));
            else if (!float.IsNaN(Envelope.Hover.x)) sb.Append(EnvelopeReadout(Envelope.Hover.x, Envelope.Hover.y));
            else sb.Append("Hover over a graph to read values.");
            return sb.ToString();
        }

        /// <summary>The readout line for a hover at data-space x on one of the line graphs.</summary>
        public string HoverReadout(Axis axis, float x)
        {
            CurvePlot plot = axis == Axis.Mach ? MachPlot : AltPlot;
            var sb = new StringBuilder();
            sb.Append(axis == Axis.Mach
                ? "Mach " + F(x, "0.00") + " (" + F(x * plot.SpeedOfSound, "0") + " m/s) at " + F(AltitudeKm, "0.0") + " km: "
                : F(x, "0.0") + " km at Mach " + F(plot.AtMach, "0.00") + ": ");
            foreach (EngineMode m in Modes) AppendMode(sb, m, plot.ValueAt(m, x), float.NaN, !plot.BurnsAt(m, x));
            return sb.ToString();
        }

        /// <summary>The readout line for a hover on the envelope (every mode at that point).</summary>
        public string EnvelopeReadout(float mach, float altKm)
        {
            var sb = new StringBuilder();
            sb.Append("Mach ").Append(F(mach, "0.00")).Append(", ").Append(F(altKm, "0.0")).Append(" km: ");
            foreach (EngineMode m in Modes)
            {
                bool burns = m.Burns(mach, Atmo.At(Body, altKm * 1000.0).DensityRatio);
                AppendMode(sb, m, Envelope.At(m, Body, mach, altKm), float.NaN, !burns);
            }
            return sb.ToString();
        }

        /// <summary>Tooltip content for a hover at data-space x on a line graph: header, then one row per mode.</summary>
        public void HoverTip(Axis axis, float x, List<string> lines)
        {
            CurvePlot plot = axis == Axis.Mach ? MachPlot : AltPlot;
            lines.Clear();
            lines.Add(axis == Axis.Mach
                ? "Mach " + F(x, "0.00") + Dim("  " + F(x * plot.SpeedOfSound, "0") + " m/s")
                : F(x, "0.0") + " km" + Dim("  at Mach " + F(plot.AtMach, "0.00")));
            foreach (EngineMode m in Modes) lines.Add(TipRow(m, plot.ValueAt(m, x), !plot.BurnsAt(m, x)));
        }

        /// <summary>Tooltip content for a hover on the envelope: every mode at that point.</summary>
        public void EnvelopeTip(float mach, float altKm, List<string> lines)
        {
            lines.Clear();
            lines.Add("Mach " + F(mach, "0.00") + Dim("  at ") + F(altKm, "0.0") + " km");
            double dr = Atmo.At(Body, altKm * 1000.0).DensityRatio;
            foreach (EngineMode m in Modes) lines.Add(TipRow(m, Envelope.At(m, Body, mach, altKm), !m.Burns(mach, dr)));
        }

        /// <summary>
        /// One tooltip row: the value in the units shown leads in bold, the other unit and the
        /// mode name follow in the secondary ink (the reader already has the series, wants the number).
        /// </summary>
        string TipRow(EngineMode m, float mult, bool flameout)
        {
            string name = Modes.Count > 1 ? Dim("  <noparse>" + m.Label + "</noparse>") : "";
            if (flameout) return "<b>flameout</b>" + name;
            string x = F(mult, "0.00") + "×", kn = F(m.ThrustKN(mult), "0.#") + " kN";
            return ShowKN ? "<b>" + kn + "</b>" + Dim("  " + x) + name
                          : "<b>" + x + "</b>" + Dim("  " + kn) + name;
        }

        static string Dim(string s)
        {
            return "<color=" + PlotView.TextSecondaryHex + ">" + s + "</color>";
        }

        /// <summary>
        /// One mode's values. The coloured square carries identity; the text stays in the
        /// label colour (text never wears the series colour).
        /// </summary>
        void AppendMode(StringBuilder sb, EngineMode m, float mult, float actualKN, bool flameout = false)
        {
            sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(m.Color)).Append(">■</color> ");
            if (Modes.Count > 1) sb.Append(m.Label).Append(' ');
            if (flameout) sb.Append("flameout");
            else
            {
                sb.Append(F(mult, "0.00")).Append("× ").Append(F(m.ThrustKN(mult), "0.#")).Append(" kN");
                if (!float.IsNaN(actualKN)) sb.Append(" (engine now ").Append(F(actualKN, "0.#")).Append(" kN)");
            }
            sb.Append("    ");
        }

        // ---------------------------------------------------------------- intake air (flight)

        public const string AirName = "IntakeAir";

        /// <summary>The vessel's intake air right now, in units per second as stock counts them.</summary>
        public struct AirState
        {
            /// <summary>Σ airFlow of the vessel's IntakeAir intakes (what their PAWs show as Flow).</summary>
            public float Supply;
            public int Intakes;
            /// <summary>This part's running mode at full throttle (limiter applied), at the part's conditions now.</summary>
            public float Need;
            /// <summary>Need summed over every ignited air-breathing engine on the vessel (this one counted even if not ignited).</summary>
            public float NeedAll;
            public int Jets;
            /// <summary>The running mode, or null if none of this part's modes uses intake air now.</summary>
            public EngineMode Mode;
        }

        readonly List<ModuleResourceIntake> intakes = new List<ModuleResourceIntake>();
        readonly List<ModuleEngines> airEngines = new List<ModuleEngines>();
        Vessel scannedVessel;
        int scannedParts = -1;

        public static Propellant AirOf(ModuleEngines e)
        {
            if (e == null || e.propellants == null) return null;
            for (int i = 0; i < e.propellants.Count; i++)
                if (e.propellants[i].name == AirName) return e.propellants[i];
            return null;
        }

        /// <summary>
        /// Intake air an engine asks for per second at full throttle with the limiter, at flow
        /// multiplier `flowMult`: stock's RequiredPropellantMass (maxFuelFlow × throttle ×
        /// flowMultiplier × multFlow × FuelUsage) converted to units of air (÷ mixture density × the
        /// air ratio, as CheckDeprived does). The limiter's throttle goes through throttleMin as in UpdateThrottle.
        /// </summary>
        public static float AirNeed(ModuleEngines e, float flowMult)
        {
            Propellant p = AirOf(e);
            if (p == null) return 0f;
            float throttle = Mathf.Lerp(e.throttleMin, 1f, Mathf.Clamp01(e.thrustPercentage / 100f));
            float usage = e.vessel != null ? e.vessel.VesselValues.FuelUsage.value : 1f;
            if (usage == 0f) usage = 1f;
            return (float)(e.maxFuelFlow * throttle * flowMult * e.multFlow * usage * e.mixtureDensityRecip * p.ratio);
        }

        /// <summary>Live only: intake supply and full-throttle need for the vessel now.</summary>
        public bool AirNow(out AirState s)
        {
            s = new AirState();
            if (!Live || Part == null || Part.vessel == null) return false;
            Vessel v = Part.vessel;
            if (v != scannedVessel || v.parts.Count != scannedParts)
            {
                scannedVessel = v;
                scannedParts = v.parts.Count;
                intakes.Clear();
                airEngines.Clear();
                foreach (Part p in v.parts)
                {
                    foreach (ModuleResourceIntake i in p.FindModulesImplementing<ModuleResourceIntake>())
                        if (i.resourceName == AirName) intakes.Add(i);
                    foreach (ModuleEngines e in p.FindModulesImplementing<ModuleEngines>())
                        if (AirOf(e) != null) airEngines.Add(e);
                }
            }
            foreach (ModuleResourceIntake i in intakes) s.Supply += i.airFlow;
            s.Intakes = intakes.Count;

            int running = RunningMode();
            if (running >= 0 && AirOf(Modes[running].Engine) != null)
            {
                s.Mode = Modes[running];
                s.Need = AirNeed(s.Mode.Engine, s.Mode.FlowMult(Part.machNumber, Part.atmDensity * Atmo.DensityToRatio));
                s.NeedAll = s.Need;
                s.Jets = 1;
            }
            foreach (ModuleEngines e in airEngines)
            {
                if (s.Mode != null && e == s.Mode.Engine) continue;
                if (!e.EngineIgnited || e.flameout) continue;
                s.NeedAll += AirNeed(e, e.flowMultiplier);
                s.Jets++;
            }
            return true;
        }

        /// <summary>The intake-air line under the readout (flight only).</summary>
        public string IntakeNotice()
        {
            AirState s;
            if (!AirNow(out s)) return "Intake air: turn on Live to see the supply and what full thrust needs now.";
            var sb = new StringBuilder("Intake air: ");
            sb.Append(s.Intakes == 0 ? "no intakes on this vessel" : F(s.Supply, "0.00") + " U/s from " + s.Intakes + (s.Intakes == 1 ? " intake" : " intakes"));
            if (s.Mode == null)
            {
                sb.Append(". This engine doesn't use intake air in its current mode.");
                return sb.ToString();
            }
            sb.Append(". Full throttle needs ").Append(F(s.Need, "0.00")).Append(" U/s");
            if (s.Jets > 1) sb.Append(" (all ").Append(s.Jets).Append(" running jets: ").Append(F(s.NeedAll, "0.00")).Append(" U/s)");
            if (s.NeedAll > 1e-6f)
            {
                float pct = 100f * s.Supply / s.NeedAll;
                if (pct >= 200f) sb.Append(": enough, ").Append(F(pct / 100f, "0.#")).Append("× the need.");
                else if (pct >= 99.95f) sb.Append(": enough, ").Append(F(pct, "0")).Append("%.");
                else sb.Append(": short, ").Append(F(pct, "0")).Append("%, so full throttle makes about ")
                       .Append(F(pct, "0")).Append("% of the graph's thrust.");
            }
            else sb.Append('.');
            ModuleEngines e = s.Mode.Engine;
            if (e.EngineIgnited)
                sb.Append("\nThis engine is getting ").Append(F(e.propellantReqMet, "0.#")).Append("% of the air it asks for now");
            else
                sb.Append("\nThis engine is not running");
            sb.Append(" (the engine's Prop. Requirement Met).");
            return sb.ToString();
        }

        // ---------------------------------------------------------------- helpers

        static float Ratio(double v, double max)
        {
            return max > 0 ? Mathf.Clamp01((float)(v / max)) : 0f;
        }

        internal static string F(double v, string fmt)
        {
            return v.ToString(fmt, CultureInfo.InvariantCulture);
        }
    }
}
