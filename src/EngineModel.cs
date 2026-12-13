using System;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace JetCurveGrapher
{
    /// <summary>
    /// One air-breathing engine mode (a ModuleEngines) plus the stock thrust math, replicated so
    /// it can be evaluated at any Mach number and atmosphere, not only the one the part is in.
    /// </summary>
    public sealed class EngineMode
    {
        public readonly ModuleEngines Engine;
        public readonly string Label;
        public readonly Color Color;

        public EngineMode(ModuleEngines engine, string label, Color color)
        {
            Engine = engine;
            Label = label;
            Color = color;
        }

        /// <summary>
        /// Fuel-flow multiplier as ModuleEngines.ModifyFlow computes it in KSP 1.12.5
        /// (atmCurve × velCurve, then the flowMultCap soft cap, then CLAMP), minus the
        /// thrustCurve term, which depends on propellant fraction rather than flight conditions.
        /// </summary>
        public float FlowMult(double mach, double densityRatio)
        {
            ModuleEngines e = Engine;
            float m = 1f;
            if (e.atmChangeFlow)
            {
                m = (float)densityRatio;
                if (e.useAtmCurve) m = e.atmCurve.Evaluate(m);
            }
            if (e.useVelCurve) m *= e.velCurve.Evaluate((float)mach);
            if (m > e.flowMultCap)
            {
                float over = m - e.flowMultCap;
                m = e.flowMultCap + over / (e.flowMultCapSharpness + over / e.flowMultCap);
            }
            if (m < e.CLAMP) m = e.CLAMP;
            return m;
        }

        /// <summary>
        /// Isp at these conditions over vacuum Isp, at full throttle. maxThrust is defined at
        /// vacuum Isp (maxFuelFlow = maxThrust / (atmosphereCurve(0) · g)), so this is the Isp
        /// part of the thrust ratio. Stock jets have a flat atmosphereCurve, so it is usually 1.
        /// </summary>
        public float IspRatio(double mach, double densityRatio, double pressureAtm)
        {
            ModuleEngines e = Engine;
            float vac = e.atmosphereCurve.Evaluate(0f);
            if (vac <= 0f) return 0f;
            float p = (float)pressureAtm;
            float isp = e.atmosphereCurve.Evaluate(p);
            if (e.useThrottleIspCurve) isp *= e.GetThrottlingMult(p, 1f);
            if (e.useAtmCurveIsp) isp *= e.atmCurveIsp.Evaluate((float)densityRatio);
            if (e.useVelCurveIsp) isp *= e.velCurveIsp.Evaluate((float)mach);
            return isp / vac;
        }

        /// <summary>
        /// Stock flames the engine out when its flow multiplier drops below flameoutBar
        /// (ModuleEngines.CalculateThrust), whatever the intake air supply.
        /// </summary>
        public bool Burns(double mach, double densityRatio)
        {
            return FlowMult(mach, densityRatio) >= Engine.flameoutBar;
        }

        /// <summary>Full-throttle thrust as a multiple of the engine's rated maxThrust.</summary>
        public float ThrustMult(double mach, double densityRatio, double pressureAtm)
        {
            return FlowMult(mach, densityRatio) * Engine.multFlow
                 * IspRatio(mach, densityRatio, pressureAtm) * Engine.multIsp;
        }

        /// <summary>
        /// kN at full throttle with the thrust limiter applied. Stock treats the limiter as a
        /// throttle cap and interpolates fuel flow between minThrust and maxThrust
        /// (GetEngineThrust), so this is what MaxThrustOutputAtm(useThrustLimiter: true) gives.
        /// </summary>
        public float ThrustKN(float mult)
        {
            ModuleEngines e = Engine;
            return mult * Mathf.Lerp(e.minThrust, e.maxThrust, Mathf.Clamp01(e.thrustPercentage / 100f));
        }

        /// <summary>Highest velCurve key time (the curve's useful Mach range), or 0 if unused.</summary>
        public float MaxMach()
        {
            ModuleEngines e = Engine;
            if (!e.useVelCurve || e.velCurve == null || e.velCurve.Curve == null) return 0f;
            float max = 0f;
            Keyframe[] keys = e.velCurve.Curve.keys;
            for (int i = 0; i < keys.Length; i++) max = Mathf.Max(max, keys[i].time);
            return max;
        }
    }

    /// <summary>Which engines get a graph, and how their modes are labelled and coloured.</summary>
    public static class Engines
    {
        // Categorical, fixed order, never cycled: the dataviz skill's dark-mode slots 1-4
        // (blue, orange, aqua, yellow), validated as a set against the graph background
        // #0a0d0f (lightness band, chroma, CVD ΔE ≥ 8, contrast ≥ 3:1). A Panther's Dry is
        // blue and Wet (afterburner) orange. The earlier green/red pair failed deutan CVD.
        static readonly Color[] Palette =
        {
            new Color32(0x33, 0x8C, 0xED, 0xFF),
            new Color32(0xE7, 0x66, 0x24, 0xFF),
            new Color32(0x00, 0xA8, 0x88, 0xFF),
            new Color32(0xD2, 0x8E, 0x05, 0xFF),
        };

        /// <summary>
        /// True for engines whose thrust depends on speed or air density: stock jets and RAPIER
        /// air-breathing mode. Engines driven by SolverEngines (Advanced Jet Engine and friends)
        /// ignore these curves, so they are left out rather than graphed wrongly.
        /// </summary>
        public static bool IsAirBreathing(ModuleEngines e)
        {
            if (e == null || !(e.useVelCurve || e.atmChangeFlow)) return false;
            for (Type t = e.GetType(); t != null && t != typeof(ModuleEngines); t = t.BaseType)
                if (t.Name == "ModuleEnginesSolver") return false;
            return true;
        }

        public static List<EngineMode> ModesOf(Part p)
        {
            var modes = new List<EngineMode>();
            if (p == null) return modes;
            List<ModuleEngines> engines = p.FindModulesImplementing<ModuleEngines>();
            MultiModeEngine mme = p.FindModuleImplementing<MultiModeEngine>();
            for (int i = 0; i < engines.Count; i++)
            {
                ModuleEngines e = engines[i];
                if (!IsAirBreathing(e)) continue;
                modes.Add(new EngineMode(e, LabelFor(e, mme, engines.Count), Palette[modes.Count % Palette.Length]));
            }
            return modes;
        }

        static string LabelFor(ModuleEngines e, MultiModeEngine mme, int engineCount)
        {
            if (mme != null)
            {
                if (e.engineID == mme.primaryEngineID && !string.IsNullOrEmpty(mme.primaryEngineModeDisplayName))
                    return Localizer.Format(mme.primaryEngineModeDisplayName);
                if (e.engineID == mme.secondaryEngineID && !string.IsNullOrEmpty(mme.secondaryEngineModeDisplayName))
                    return Localizer.Format(mme.secondaryEngineModeDisplayName);
            }
            return engineCount == 1 ? "Thrust" : e.engineID;
        }

        /// <summary>Is this mode the one currently selected (always true without a MultiModeEngine)?</summary>
        public static bool IsSelected(EngineMode m)
        {
            MultiModeEngine mme = m.Engine.part.FindModuleImplementing<MultiModeEngine>();
            if (mme == null) return true;
            return (m.Engine.engineID == mme.primaryEngineID) == mme.runningPrimary;
        }
    }

    /// <summary>A body's standard atmosphere at one altitude, in the units ModuleEngines uses.</summary>
    public struct Atmo
    {
        /// <summary>ModuleEngines evaluates atmCurve at density / 1.225 (Kerbin sea level).</summary>
        public const double DensityToRatio = 0.8163265147242933;

        public double Altitude;
        public double PressureKPa;
        public double PressureAtm;
        public double Temperature;
        public double Density;
        public double DensityRatio;
        public double SpeedOfSound;

        /// <summary>
        /// Uses the body's base temperature curve. In flight, stock adds latitude and sun terms,
        /// so the real density can differ from this by a few percent at the same altitude.
        /// </summary>
        public static Atmo At(CelestialBody body, double altitude)
        {
            var a = new Atmo { Altitude = altitude };
            if (body == null || !body.atmosphere || altitude >= body.atmosphereDepth) return a;
            if (altitude < 0) altitude = 0;
            a.PressureKPa = body.GetPressure(altitude);
            a.Temperature = body.GetTemperature(altitude);
            a.Density = body.GetDensity(a.PressureKPa, a.Temperature);
            a.PressureAtm = a.PressureKPa * PhysicsGlobals.KpaToAtmospheres;
            a.DensityRatio = a.Density * DensityToRatio;
            a.SpeedOfSound = body.GetSpeedOfSound(a.PressureKPa, a.Density);
            return a;
        }
    }
}
