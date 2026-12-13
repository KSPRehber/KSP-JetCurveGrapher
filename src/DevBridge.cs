#if JCG_AGENT_BRIDGE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace JetCurveGrapher.Dev
{
    /// <summary>
    /// KSP Agent Bridge extension, dev builds only (DEV=1 ./build.sh): /kab/ext/jcg/...
    /// Parts are addressed by {index} into GET /engines, or by {name} (first part with that
    /// part name). See CLAUDE.md for the routes.
    /// </summary>
    public static class AgentBridgeHost
    {
        public const string AgentBridgePrefix = "jcg";

        public static object AgentBridgeDispatch(string method, string path, IDictionary<string, object> body)
        {
            switch (method + " " + path)
            {
                case "GET /status": return Status();
                case "GET /engines": return EngineList();
                case "POST /load-craft": return LoadCraft(body);
                case "POST /paw": return WithPart(body, p => { UIPartActionController.Instance.SpawnPartActionWindow(p); return Ok(); });
                case "POST /add-button": return WithPart(body, p => Ok("added", JetCurveGrapherAddon.AddButton(p)));
                case "POST /open": return WithAddon(body, (a, p) => { a.Open(p); return Ok(); });
                case "POST /toggle": return WithAddon(body, (a, p) => { a.Toggle(p); return Ok("open", a.IsOpen(p)); });
                case "POST /close": return WithAddon(body, (a, p) => { GraphWindow w = a.WindowFor(p); if (w != null) w.Close(); return Ok(); });
                case "POST /set": return WithWindow(body, Set);
                case "GET /curve":
                case "POST /curve": return WithWindow(body, Curve);
                case "GET /envelope":
                case "POST /envelope": return WithWindow(body, EnvelopeInfo);
                case "POST /readout": return WithWindow(body, ReadoutAt);
                case "POST /picker": return WithWindow(body, PickerRoute);
                case "GET /selftest":
                case "POST /selftest": return WithPart(body, SelfTest);
                case "GET /live":
                case "POST /live": return WithPart(body, Live);
                case "POST /click-button": return WithPart(body, ClickButton);
                case "POST /mode-event": return WithPart(body, ModeEvent);
                case "POST /hover": return WithWindow(body, Hover);
                case "GET /tooltip":
                case "POST /tooltip": return WithWindow(body, TooltipInfo);
                case "POST /place": return Place(body);
                case "GET /check-units":
                case "POST /check-units": return WithWindow(body, CheckUnits);
            }
            return null;
        }

        /// <summary>
        /// Clicks the thrust-curve button in the part's open PAW through UIPartActionButton.OnClick,
        /// the same handler a mouse click runs (symmetry forwarding included). The bridge's
        /// ui-click cannot reach it: PAW event buttons are not listed as uGUI Selectables.
        /// </summary>
        static object ClickButton(Part p)
        {
            UIPartActionWindow paw = UIPartActionController.Instance != null ? UIPartActionController.Instance.GetItem(p, false) : null;
            if (paw == null) return Refuse("no PAW open for " + p.partInfo.name + " (POST /paw first)");
            foreach (UIPartActionButton b in paw.GetComponentsInChildren<UIPartActionButton>(true))
                if (b.Evt != null && b.Evt.name == JetCurveGrapherAddon.EventName)
                {
                    b.OnClick();
                    JetCurveGrapherAddon a = JetCurveGrapherAddon.Instance;
                    return Ok("open", a != null && a.IsOpen(p));
                }
            return Refuse("the PAW has no thrust-curve button");
        }

        // ---------------------------------------------------------------- reads

        static object Status()
        {
            JetCurveGrapherAddon a = JetCurveGrapherAddon.Instance;
            var windows = new List<object>();
            if (a != null)
                foreach (GraphWindow w in a.Windows) windows.Add(WindowInfo(w));
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "scene", HighLogic.LoadedScene.ToString() },
                { "addon", a != null },
                { "engineParts", ShipEngineParts().Count },
                { "windows", windows },
            };
        }

        static object EngineList()
        {
            var list = new List<object>();
            List<Part> parts = ShipEngineParts();
            JetCurveGrapherAddon a = JetCurveGrapherAddon.Instance;
            for (int i = 0; i < parts.Count; i++)
            {
                Part p = parts[i];
                PartModule host = JetCurveGrapherAddon.ButtonHost(p);
                var modes = new List<object>();
                foreach (EngineMode m in Engines.ModesOf(p))
                {
                    ModuleEngines e = m.Engine;
                    modes.Add(new Dictionary<string, object>
                    {
                        { "label", m.Label }, { "engineID", e.engineID }, { "type", e.GetType().Name },
                        { "maxThrust", e.maxThrust }, { "useVelCurve", e.useVelCurve }, { "useAtmCurve", e.useAtmCurve },
                        { "atmChangeFlow", e.atmChangeFlow }, { "flowMultCap", e.flowMultCap }, { "maxMach", m.MaxMach() },
                        { "selected", Engines.IsSelected(m) }, { "ignited", e.EngineIgnited },
                    });
                }
                BaseEvent evt = host != null && host.Events.Contains(JetCurveGrapherAddon.EventName) ? host.Events[JetCurveGrapherAddon.EventName] : null;
                list.Add(new Dictionary<string, object>
                {
                    { "index", i }, { "name", p.partInfo.name }, { "title", p.partInfo.title },
                    { "persistentId", p.persistentId }, { "host", host != null ? host.GetType().Name : null },
                    { "button", evt != null }, { "buttonLabel", evt != null ? evt.guiName : null },
                    { "open", a != null && a.IsOpen(p) }, { "modes", modes },
                });
            }
            return list;
        }

        static Dictionary<string, object> WindowInfo(GraphWindow w)
        {
            var modes = new List<object>();
            foreach (EngineMode m in w.Modes) modes.Add(m.Label);
            return new Dictionary<string, object>
            {
                { "part", w.Part != null ? w.Part.partInfo.name : null }, { "title", w.Title },
                { "page", w.Page.ToString() }, { "live", w.Live }, { "body", w.Body != null ? w.Body.bodyName : null },
                { "altitudeKm", w.AltitudeKm }, { "mach", w.Mach },
                { "machMax", w.MachMax }, { "altMaxKm", w.AltMaxKm }, { "noData", w.NoDataReason },
                { "machPlot", PlotInfo(w.MachPlot) }, { "altPlot", PlotInfo(w.AltPlot) },
                { "envelopeMode", w.Modes.Count > 0 ? w.Envelope.Mode.Label : null },
                { "runningMode", w.RunningMode() >= 0 ? w.Modes[w.RunningMode()].Label : null },
                { "units", w.ShowKN ? "kN" : "mult" }, { "valueTitle", w.ValueTitle },
                { "trailPoints", w.Trail.Count }, { "pickerOpen", w.Picker.IsOpen },
                { "readout", w.Readout() }, { "modes", modes },
            };
        }

        static Dictionary<string, object> PlotInfo(CurvePlot p)
        {
            return new Dictionary<string, object>
            {
                { "xMax", p.XMax }, { "yMax", p.YMax }, { "version", p.Version },
                { "hoverX", float.IsNaN(p.HoverX) ? (object)null : p.HoverX },
            };
        }

        /// <summary>{plot: "mach"|"altitude"}: the sampled curves that graph is drawing.</summary>
        static object Curve(GraphWindow w, IDictionary<string, object> body)
        {
            CurvePlot plot = Str(body, "plot") == "altitude" ? w.AltPlot : w.MachPlot;
            var curves = new List<object>();
            for (int m = 0; m < w.Modes.Count; m++)
            {
                var xs = new List<object>();
                var ys = new List<object>();
                foreach (Vector2 p in plot.Curves[m]) { xs.Add(p.x); ys.Add(p.y); }
                curves.Add(new Dictionary<string, object> { { "label", w.Modes[m].Label }, { "x", xs }, { "y", ys } });
            }
            Dictionary<string, object> r = WindowInfo(w);
            r["ok"] = true;
            r["axis"] = plot.Axis.ToString();
            r["curves"] = curves;
            return r;
        }

        static object EnvelopeInfo(GraphWindow w, IDictionary<string, object> body)
        {
            Envelope e = w.Envelope;
            var levels = new List<object>();
            foreach (float l in e.Levels) levels.Add(l);
            return new Dictionary<string, object>
            {
                { "ok", true }, { "mode", e.Mode.Label }, { "units", w.ShowKN ? "kN" : "mult" },
                { "scale", w.Scale(e.Mode) }, { "vMax", e.VMax }, { "levels", levels },
                { "contourSegments", e.Contours.Count / 2 }, { "flameoutEdgeSegments", e.FlameoutEdge.Count / 2 },
                { "flameoutNodes", e.FlameoutNodes }, { "gridNodes", Envelope.Cols * Envelope.Rows },
                { "flameoutLabelAt", float.IsNaN(e.FlameoutLabelAt.x) ? null : new List<object> { e.FlameoutLabelAt.x, e.FlameoutLabelAt.y } },
                { "machLimit", e.Mode.Engine.machLimit }, { "version", e.Version },
                { "hover", float.IsNaN(e.Hover.x) ? null : new List<object> { e.Hover.x, e.Hover.y } },
            };
        }

        /// <summary>
        /// The readout line a hover would show, without moving the pointer:
        /// {plot: "mach"|"altitude", x} or {plot: "envelope", mach, altitudeKm}.
        /// </summary>
        static object ReadoutAt(GraphWindow w, IDictionary<string, object> body)
        {
            string plot = Str(body, "plot");
            string line;
            if (plot == "mach") line = w.HoverReadout(Axis.Mach, (float)Num(body, "x"));
            else if (plot == "altitude") line = w.HoverReadout(Axis.Altitude, (float)Num(body, "x"));
            else if (plot == "envelope") line = w.EnvelopeReadout((float)Num(body, "mach"), (float)Num(body, "altitudeKm"));
            else return Refuse("plot must be mach, altitude or envelope");
            return Ok("line", line);
        }

        /// <summary>{action: "open"|"close"|"search"|"submit", text?}: drives the body picker.</summary>
        static object PickerRoute(GraphWindow w, IDictionary<string, object> body)
        {
            BodyPicker p = w.Picker;
            switch (Str(body, "action"))
            {
                case "open": p.Open(); break;
                case "close": p.Close(); break;
                case "search":
                    if (!p.IsOpen) return Refuse("picker is not open");
                    p.Search(Str(body, "text"));
                    break;
                case "submit":
                    if (!p.IsOpen) return Refuse("picker is not open");
                    if (!p.PickFirst()) return Refuse("no body matches '" + p.Query + "'");
                    w.RefreshNow();
                    break;
                default: return Refuse("action must be open, close, search or submit");
            }
            var r = Ok("open", p.IsOpen);
            r["query"] = p.Query;
            r["visible"] = p.IsOpen ? p.VisibleNames() : new List<string>();
            r["body"] = w.Body != null ? w.Body.bodyName : null;
            r["keyboardLocked"] = InputLockManager.lockStack.ContainsKey("JetCurveGrapher_BodySearch_" + w.Part.GetInstanceID());
            return r;
        }

        // ---------------------------------------------------------------- commands

        static object LoadCraft(IDictionary<string, object> body)
        {
            if (!HighLogic.LoadedSceneIsEditor) return Refuse("not in an editor");
            string path = Str(body, "path");
            if (string.IsNullOrEmpty(path)) return Refuse("path is required");
            if (!System.IO.File.Exists(path)) return Refuse("no file at " + path);
            EditorLogic.LoadShipFromFile(path);
            return Ok();
        }

        /// <summary>Any of {page: curves|envelope, live, body, altitudeKm, mach, envelopeMode (index), units: mult|kN}.</summary>
        static object Set(GraphWindow w, IDictionary<string, object> body)
        {
            if (body.ContainsKey("page"))
            {
                string page = Str(body, "page");
                if (page == "curves") w.Page = Page.Curves;
                else if (page == "envelope") w.Page = Page.Envelope;
                else return Refuse("page must be curves or envelope");
            }
            if (body.ContainsKey("envelopeMode"))
            {
                int i = (int)Num(body, "envelopeMode");
                if (i < 0 || i >= w.Modes.Count) return Refuse("envelopeMode out of range");
                w.EnvelopeMode = i;
            }
            if (body.ContainsKey("units"))
            {
                string units = Str(body, "units");
                if (units == "kN") w.SetShowKN(true);
                else if (units == "mult") w.SetShowKN(false);
                else return Refuse("units must be mult or kN");
            }
            if (body.ContainsKey("limiter"))
            {
                // What the PAW slider does: BaseField.SetValue on every engine module of the part.
                float pct = (float)Num(body, "limiter");
                foreach (EngineMode m in w.Modes) m.Engine.Fields["thrustPercentage"].SetValue(pct, m.Engine);
            }
            if (body.ContainsKey("live")) w.SetLive(Bool(body, "live"));
            if (body.ContainsKey("body"))
            {
                string name = Str(body, "body");
                CelestialBody b = FlightGlobals.Bodies.Find(x => x.bodyName == name);
                if (b == null) return Refuse("no body " + name);
                w.SetBody(b);
            }
            if (body.ContainsKey("altitudeKm")) w.AltitudeKm = Num(body, "altitudeKm");
            if (body.ContainsKey("mach")) w.Mach = Num(body, "mach");
            w.MarkDirty();
            w.RefreshNow();
            return Ok("window", WindowInfo(w));
        }

        /// <summary>
        /// Checks the replicated thrust math against stock's own code on this part's engines:
        /// FlowMult against the protected ModuleEngines.ModifyFlow (reflection), and
        /// ThrustMult × maxThrust against MaxThrustOutputAtm. Both read part.machNumber /
        /// part.atmDensity, so those are set for each sample and restored afterwards.
        /// </summary>
        static object SelfTest(Part p)
        {
            MethodInfo modifyFlow = typeof(ModuleEngines).GetMethod("ModifyFlow", BindingFlags.Instance | BindingFlags.NonPublic);
            if (modifyFlow == null) return Refuse("ModuleEngines.ModifyFlow not found");
            CelestialBody home = FlightGlobals.GetHomeBody();

            double savedMach = p.machNumber, savedDensity = p.atmDensity, savedPressure = p.staticPressureAtm;
            var results = new List<object>();
            try
            {
                foreach (EngineMode m in Engines.ModesOf(p))
                {
                    ModuleEngines e = m.Engine;
                    double maxFlowErr = 0, maxThrustErr = 0, maxThrustRelErr = 0;
                    int n = 0;
                    float machMax = Mathf.Max(1f, m.MaxMach()) * 1.1f;
                    for (int ai = 0; ai <= 20; ai++)
                    {
                        Atmo a = Atmo.At(home, home.atmosphereDepth * 0.6 * ai / 20.0);
                        for (int mi = 0; mi <= 40; mi++, n++)
                        {
                            double mach = machMax * mi / 40.0;
                            p.machNumber = mach;
                            p.atmDensity = a.Density;
                            p.staticPressureAtm = a.PressureAtm;

                            float stockFlow = (float)modifyFlow.Invoke(e, null);
                            float ours = m.FlowMult(mach, a.DensityRatio);
                            maxFlowErr = Math.Max(maxFlowErr, Math.Abs(stockFlow - ours));

                            float stockThrust = e.MaxThrustOutputAtm(true, false, (float)a.PressureAtm, a.Temperature, a.Density);
                            float ourThrust = m.ThrustMult(mach, a.DensityRatio, a.PressureAtm) * e.maxThrust;
                            double err = Math.Abs(stockThrust - ourThrust);
                            maxThrustErr = Math.Max(maxThrustErr, err);
                            if (stockThrust > 0.01f) maxThrustRelErr = Math.Max(maxThrustRelErr, err / stockThrust);
                        }
                    }
                    results.Add(new Dictionary<string, object>
                    {
                        { "label", m.Label }, { "samples", n }, { "maxFlowAbsErr", maxFlowErr },
                        { "maxThrustAbsErrKN", maxThrustErr }, { "maxThrustRelErr", maxThrustRelErr },
                        { "pass", maxFlowErr < 1e-5 && maxThrustRelErr < 1e-4 },
                    });
                }
            }
            finally
            {
                p.machNumber = savedMach;
                p.atmDensity = savedDensity;
                p.staticPressureAtm = savedPressure;
            }
            bool pass = results.Count > 0;
            foreach (object o in results) pass &= (bool)((Dictionary<string, object>)o)["pass"];
            return new Dictionary<string, object> { { "ok", true }, { "pass", pass }, { "part", p.partInfo.name }, { "modes", results } };
        }

        /// <summary>
        /// Every value the window plots, in the units it shows, against stock's own
        /// MaxThrustOutputAtm at the same conditions (thrust limiter on in kN; divided by
        /// maxThrust for the multiplier). Mach and altitude graphs at every sample, the envelope
        /// at every grid node, and in Live the markers. Sets part.machNumber / atmDensity per
        /// sample (ModifyFlow reads them) and restores them.
        /// </summary>
        static object CheckUnits(GraphWindow w, IDictionary<string, object> body)
        {
            w.RefreshNow();
            Part p = w.Part;
            double savedMach = p.machNumber, savedDensity = p.atmDensity, savedPressure = p.staticPressureAtm;
            bool kN = w.ShowKN;
            var modes = new List<object>();
            double worst = 0;
            int samples = 0;
            try
            {
                Func<EngineMode, double, double, double, double> stock = (m, mach, density, pressureAtm) =>
                {
                    p.machNumber = mach;
                    p.atmDensity = density;
                    p.staticPressureAtm = pressureAtm;
                    ModuleEngines e = m.Engine;
                    float t = e.MaxThrustOutputAtm(true, kN, (float)pressureAtm, 288.0, density);
                    return kN ? t : t / e.maxThrust;
                };
                for (int mi = 0; mi < w.Modes.Count; mi++)
                {
                    EngineMode m = w.Modes[mi];
                    double machErr = 0, altErr = 0, envErr = 0, ref1 = 0;
                    foreach (Vector2 pt in w.MachPlot.Curves[mi])
                    {
                        double s = stock(m, pt.x, w.MachPlot.DensityRatio / Atmo.DensityToRatio, w.MachPlot.PressureAtm);
                        machErr = Math.Max(machErr, Math.Abs(s - pt.y));
                        ref1 = Math.Max(ref1, Math.Abs(s));
                        samples++;
                    }
                    foreach (Vector2 pt in w.AltPlot.Curves[mi])
                    {
                        Atmo a = Atmo.At(w.Body, pt.x * 1000.0);
                        double s = stock(m, w.AltPlot.AtMach, a.Density, a.PressureAtm);
                        altErr = Math.Max(altErr, Math.Abs(s - pt.y));
                        samples++;
                    }
                    bool envMode = mi == Mathf.Clamp(w.EnvelopeMode, 0, w.Modes.Count - 1);
                    if (envMode)
                        for (int j = 0; j < Envelope.Rows; j++)
                            for (int i = 0; i < Envelope.Cols; i++)
                            {
                                Vector2 n = w.Envelope.NodeAt(i, j);
                                Atmo a = Atmo.At(w.Body, n.y * 1000.0);
                                double s = stock(m, n.x, a.Density, a.PressureAtm);
                                envErr = Math.Max(envErr, Math.Abs(s - w.Envelope.NodeValue(i, j)));
                                samples++;
                            }
                    double tol = Math.Max(ref1, 1e-6);
                    worst = Math.Max(worst, Math.Max(machErr, Math.Max(altErr, envErr)) / tol);
                    modes.Add(new Dictionary<string, object>
                    {
                        { "label", m.Label }, { "maxMachGraphErr", machErr }, { "maxAltGraphErr", altErr },
                        { "envelopeChecked", envMode }, { "maxEnvelopeErr", envErr },
                        { "machGraphPeak", ref1 }, { "limiterPct", m.Engine.thrustPercentage },
                        { "minThrust", m.Engine.minThrust }, { "maxThrust", m.Engine.maxThrust },
                        { "scale", w.Scale(m) },
                    });
                }
            }
            finally
            {
                p.machNumber = savedMach;
                p.atmDensity = savedDensity;
                p.staticPressureAtm = savedPressure;
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "units", kN ? "kN" : "mult" }, { "samples", samples },
                { "worstRelErr", worst }, { "pass", worst < 1e-5 },
                { "envelopeMode", w.Envelope.Mode.Label }, { "envelopeVMax", w.Envelope.VMax },
                { "machYMax", w.MachPlot.YMax }, { "altYMax", w.AltPlot.YMax }, { "modes", modes },
            };
        }

        static List<PlotView> ViewsOf(GraphWindow w)
        {
            var list = new List<PlotView>();
            foreach (PlotView v in UnityEngine.Object.FindObjectsOfType<PlotView>())
                if (v.Owner == w) list.Add(v);
            return list;
        }

        static string ViewName(PlotView v)
        {
            CurveView c = v as CurveView;
            return c != null ? (c.Axis == Axis.Mach ? "mach" : "altitude") : "envelope";
        }

        /// <summary>
        /// {plot: mach|altitude|envelope, nx, ny}: a simulated pointer at that normalized plot
        /// position, read instead of the mouse (the real pointer never moves); {clear: true}
        /// removes it from every view. Visible views only. Read the result with /tooltip a frame later.
        /// </summary>
        static object Hover(GraphWindow w, IDictionary<string, object> body)
        {
            bool clear = Bool(body, "clear");
            string plot = Str(body, "plot");
            int set = 0;
            foreach (PlotView v in ViewsOf(w))
            {
                if (clear) { v.DebugPointer = null; continue; }
                if (ViewName(v) != plot) { v.DebugPointer = null; continue; }
                v.DebugPointer = new Vector2((float)Num(body, "nx"), (float)Num(body, "ny"));
                set++;
            }
            if (!clear && set == 0) return Refuse("no visible " + plot + " view (is its page shown?)");
            return Ok("views", set);
        }

        /// <summary>Each visible view's tooltip: shown, text, rect (view coordinates, origin bottom-left), view size; and the readout.</summary>
        static object TooltipInfo(GraphWindow w, IDictionary<string, object> body)
        {
            var views = new List<object>();
            foreach (PlotView v in ViewsOf(w))
            {
                Rect r = v.TipRect;
                Vector2 size = v.ViewSize;
                views.Add(new Dictionary<string, object>
                {
                    { "plot", ViewName(v) }, { "shown", v.TipShown }, { "text", v.TipText },
                    { "rect", new List<object> { r.x, r.y, r.width, r.height } },
                    { "view", new List<object> { size.x, size.y } },
                    { "inside", r.xMin >= 0 && r.yMin >= 0 && r.xMax <= size.x && r.yMax <= size.y },
                    { "pointer", v.DebugPointer.HasValue ? new List<object> { v.DebugPointer.Value.x, v.DebugPointer.Value.y } : null },
                });
            }
            var d = Ok("views", views);
            d["readout"] = w.Readout();
            d["live"] = w.Live;
            return d;
        }

        /// <summary>Presses the part's MultiModeEngine "Toggle Mode" button (the PAW event).</summary>
        static object ModeEvent(Part p)
        {
            MultiModeEngine mme = p.FindModuleImplementing<MultiModeEngine>();
            if (mme == null) return Refuse(p.partInfo.name + " has no MultiModeEngine");
            mme.Events["ModeEvent"].Invoke();
            return Ok("runningPrimary", mme.runningPrimary);
        }

        /// <summary>
        /// Flight, dev only: {altitudeKm, mach}. Moves the active vessel straight up to that
        /// altitude, flying level along its nose at that Mach (standard-atmosphere speed of
        /// sound), so the live readout can be checked away from the runway.
        /// </summary>
        static object Place(IDictionary<string, object> body)
        {
            Vessel v = FlightGlobals.ActiveVessel;
            if (!HighLogic.LoadedSceneIsFlight || v == null) return Refuse("not in flight");
            CelestialBody b = v.mainBody;
            double alt = Num(body, "altitudeKm") * 1000.0;
            if (alt <= 0 || alt >= b.atmosphereDepth) return Refuse("altitudeKm must be inside the atmosphere");
            Atmo a = Atmo.At(b, alt);
            double speed = Num(body, "mach") * a.SpeedOfSound;
            Vector3d pos = b.GetWorldSurfacePosition(v.latitude, v.longitude, alt);
            Vector3d up = (pos - b.position).normalized;
            Vector3d fwd = Vector3d.Exclude(up, (Vector3d)v.transform.up).normalized;
            Vector3d vel = fwd * speed;
            if (!FlightGlobals.RefFrameIsRotating) vel += b.getRFrmVel(pos);
            vel -= Krakensbane.GetFrameVelocity();
            v.IgnoreGForces(240);
            v.SetPosition(pos);
            v.SetWorldVelocity(vel);
            return Ok("speed", speed);
        }

        /// <summary>Flight: our model at the part's real conditions next to stock's live numbers.</summary>
        static object Live(Part p)
        {
            if (!HighLogic.LoadedSceneIsFlight) return Refuse("not in flight");
            var modes = new List<object>();
            double dr = p.atmDensity * Atmo.DensityToRatio;
            foreach (EngineMode m in Engines.ModesOf(p))
            {
                ModuleEngines e = m.Engine;
                modes.Add(new Dictionary<string, object>
                {
                    { "label", m.Label }, { "selected", Engines.IsSelected(m) }, { "ignited", e.EngineIgnited },
                    { "modelFlowMult", m.FlowMult(p.machNumber, dr) }, { "stockFlowMultiplier", e.flowMultiplier },
                    { "modelThrustMult", m.ThrustMult(p.machNumber, dr, p.staticPressureAtm) },
                    { "modelKN", m.ThrustKN(m.ThrustMult(p.machNumber, dr, p.staticPressureAtm)) },
                    { "finalThrust", e.finalThrust }, { "pawThrust", e.Fields["finalThrust"].GetStringValue(e, true) },
                    { "currentThrottle", e.currentThrottle }, { "requestedThrottle", e.requestedThrottle },
                    { "propellantReqMet", e.propellantReqMet }, { "limiterPct", e.thrustPercentage },
                });
                JetCurveGrapherAddon a = JetCurveGrapherAddon.Instance;
                GraphWindow w = a != null ? a.WindowFor(p) : null;
                if (w != null)
                {
                    var d = (Dictionary<string, object>)modes[modes.Count - 1];
                    Vector2 mp, ap;
                    d["window"] = new Dictionary<string, object>
                    {
                        { "units", w.ShowKN ? "kN" : "mult" }, { "live", w.Live },
                        { "envelopeMode", w.Envelope.Mode.Label }, { "runningMode", w.RunningMode() >= 0 ? w.Modes[w.RunningMode()].Label : null },
                        { "machMarkerY", w.MachPlot.LivePoint(m, out mp) ? (object)mp.y : null },
                        { "altMarkerY", w.AltPlot.LivePoint(m, out ap) ? (object)ap.y : null },
                    };
                }
            }
            var air = new Dictionary<string, object>();
            JetCurveGrapherAddon addon = JetCurveGrapherAddon.Instance;
            GraphWindow win = addon != null ? addon.WindowFor(p) : null;
            GraphWindow.AirState s;
            if (win != null && win.AirNow(out s))
            {
                var flows = new List<object>();
                foreach (Part q in p.vessel.parts)
                    foreach (ModuleResourceIntake i in q.FindModulesImplementing<ModuleResourceIntake>())
                        flows.Add(new Dictionary<string, object> { { "part", q.partInfo.name }, { "airFlow", i.airFlow }, { "pawFlow", i.Fields["airFlow"].GetStringValue(i, true) }, { "enabled", i.intakeEnabled } });
                air["supply"] = s.Supply; air["intakes"] = s.Intakes; air["need"] = s.Need;
                air["needAll"] = s.NeedAll; air["jets"] = s.Jets; air["mode"] = s.Mode != null ? s.Mode.Label : null;
                air["intakeFlows"] = flows;
                air["notice"] = win.IntakeNotice();
                if (s.Mode != null)
                {
                    ModuleEngines e = s.Mode.Engine;
                    Propellant prop = GraphWindow.AirOf(e);
                    // What stock asked for this physics frame, per second (at the current throttle).
                    air["stockRequirementPerSec"] = prop.currentRequirement / TimeWarp.fixedDeltaTime;
                    air["stockReceivedPerSec"] = prop.currentAmount / TimeWarp.fixedDeltaTime;
                    air["needAtStockFlowMult"] = GraphWindow.AirNeed(e, e.flowMultiplier);
                    air["propellantReqMet"] = e.propellantReqMet;
                    air["currentThrottle"] = e.currentThrottle;
                    double vesselAir, vesselAirMax;
                    p.GetConnectedResourceTotals(PartResourceLibrary.Instance.GetDefinition(GraphWindow.AirName).id, out vesselAir, out vesselAirMax);
                    air["storedAir"] = vesselAir; air["storedAirMax"] = vesselAirMax;
                }
            }
            return new Dictionary<string, object>
            {
                { "ok", true }, { "mach", p.machNumber }, { "altitude", p.vessel.altitude }, { "air", air },
                { "atmDensity", p.atmDensity }, { "staticPressureAtm", p.staticPressureAtm }, { "modes", modes },
            };
        }

        // ---------------------------------------------------------------- part / window lookup

        static List<Part> ShipEngineParts()
        {
            List<Part> all = null;
            if (HighLogic.LoadedSceneIsEditor && EditorLogic.fetch != null && EditorLogic.fetch.ship != null)
                all = EditorLogic.fetch.ship.parts;
            else if (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null)
                all = FlightGlobals.ActiveVessel.parts;
            var engines = new List<Part>();
            if (all != null)
                foreach (Part p in all)
                    if (JetCurveGrapherAddon.ButtonHost(p) != null) engines.Add(p);
            return engines;
        }

        static Part FindPart(IDictionary<string, object> body, out string why)
        {
            why = null;
            List<Part> parts = ShipEngineParts();
            if (parts.Count == 0) { why = "no air-breathing engine parts in the current ship"; return null; }
            if (body.ContainsKey("name"))
            {
                string name = Str(body, "name");
                Part p = parts.Find(x => x.partInfo.name == name);
                if (p == null) why = "no engine part named " + name;
                return p;
            }
            int i = body.ContainsKey("index") ? (int)Num(body, "index") : 0;
            if (i < 0 || i >= parts.Count) { why = "index out of range (0.." + (parts.Count - 1) + ")"; return null; }
            return parts[i];
        }

        static object WithPart(IDictionary<string, object> body, Func<Part, object> f)
        {
            string why;
            Part p = FindPart(body, out why);
            return p == null ? Refuse(why) : f(p);
        }

        static object WithAddon(IDictionary<string, object> body, Func<JetCurveGrapherAddon, Part, object> f)
        {
            JetCurveGrapherAddon a = JetCurveGrapherAddon.Instance;
            if (a == null) return Refuse("addon not running (not in an editor or flight)");
            return WithPart(body, p => f(a, p));
        }

        static object WithWindow(IDictionary<string, object> body, Func<GraphWindow, IDictionary<string, object>, object> f)
        {
            return WithAddon(body, (a, p) =>
            {
                GraphWindow w = a.WindowFor(p);
                return w == null ? Refuse("no graph window open for " + p.partInfo.name) : f(w, body);
            });
        }

        // ---------------------------------------------------------------- JSON helpers

        static Dictionary<string, object> Ok(string key = null, object value = null)
        {
            var d = new Dictionary<string, object> { { "ok", true } };
            if (key != null) d[key] = value;
            return d;
        }

        static Dictionary<string, object> Refuse(string why)
        {
            return new Dictionary<string, object> { { "ok", false }, { "reason", why } };
        }

        static string Str(IDictionary<string, object> b, string k)
        {
            object o;
            return b.TryGetValue(k, out o) && o != null ? o.ToString() : null;
        }

        static double Num(IDictionary<string, object> b, string k)
        {
            object o;
            if (!b.TryGetValue(k, out o) || o == null) return 0;
            return Convert.ToDouble(o, CultureInfo.InvariantCulture);
        }

        static bool Bool(IDictionary<string, object> b, string k)
        {
            object o;
            if (!b.TryGetValue(k, out o) || o == null) return false;
            if (o is bool) return (bool)o;
            string s = o.ToString();
            return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }
    }
}
#endif
