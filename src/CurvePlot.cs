using System.Collections.Generic;
using UnityEngine;

namespace JetCurveGrapher
{
    public enum Axis { Mach, Altitude }

    /// <summary>
    /// One line graph: thrust of every mode against Mach (at one air density) or against
    /// altitude (at one Mach number), as a multiplier or in kN (GraphWindow.Scale). Each is a
    /// slice of thrust(Mach, density); in Live mode the slice follows the vessel.
    /// </summary>
    public sealed class CurvePlot
    {
        public const int Samples = 161;

        public readonly Axis Axis;
        readonly GraphWindow w;

        /// <summary>Per mode: (x, thrust) in axis units: multiplier or kN, as the window shows. Rebuilt in place.</summary>
        public readonly List<Vector2>[] Curves;
        /// <summary>Per mode, per sample: does the engine still burn there (flow ≥ flameoutBar)?</summary>
        public readonly List<bool>[] Burning;
        public float YMax { get; private set; }
        public int Version { get; private set; }
        /// <summary>Data-space x under the pointer, or NaN. Set by the view each frame.</summary>
        public float HoverX = float.NaN;

        // The conditions the curves were computed for (also used for hover values).
        public double DensityRatio { get; private set; }
        public double PressureAtm { get; private set; }
        public double SpeedOfSound { get; private set; }
        public double AtMach { get; private set; }

        public CurvePlot(GraphWindow window, Axis axis)
        {
            w = window;
            Axis = axis;
            Curves = new List<Vector2>[w.Modes.Count];
            Burning = new List<bool>[w.Modes.Count];
            for (int i = 0; i < Curves.Length; i++)
            {
                Curves[i] = new List<Vector2>(Samples);
                Burning[i] = new List<bool>(Samples);
            }
            YMax = 1f;
        }

        public float XMax { get { return Axis == Axis.Mach ? w.MachMax : w.AltMaxKm; } }

        public void ResetScale() { YMax = 1f; }

        public void Recompute()
        {
            Version++;
            foreach (List<Vector2> c in Curves) c.Clear();
            foreach (List<bool> b in Burning) b.Clear();
            if (w.NoDataReason != null) return;

            float yMax = 0f, yFloor = 0f;
            var scale = new float[w.Modes.Count];
            for (int m = 0; m < scale.Length; m++)
            {
                scale[m] = w.Scale(w.Modes[m]);
                yFloor = Mathf.Max(yFloor, w.MinAxisTop(w.Modes[m]));
            }
            if (Axis == Axis.Mach)
            {
                if (w.Live)
                {
                    // The real air around the part, not the standard atmosphere at this
                    // altitude, so the live marker sits exactly on the curve.
                    DensityRatio = w.Part.atmDensity * Atmo.DensityToRatio;
                    PressureAtm = w.Part.staticPressureAtm;
                    SpeedOfSound = w.Part.vessel.speedOfSound;
                }
                else
                {
                    Atmo a = Atmo.At(w.Body, w.AltitudeKm * 1000.0);
                    DensityRatio = a.DensityRatio;
                    PressureAtm = a.PressureAtm;
                    SpeedOfSound = a.SpeedOfSound;
                }
                for (int m = 0; m < w.Modes.Count; m++)
                    for (int i = 0; i < Samples; i++)
                    {
                        float x = w.MachMax * i / (Samples - 1);
                        float y = w.Modes[m].ThrustMult(x, DensityRatio, PressureAtm) * scale[m];
                        Curves[m].Add(new Vector2(x, y));
                        Burning[m].Add(w.Modes[m].Burns(x, DensityRatio));
                        yMax = Mathf.Max(yMax, y);
                    }
            }
            else
            {
                AtMach = w.Mach;
                for (int i = 0; i < Samples; i++)
                {
                    float x = w.AltMaxKm * i / (Samples - 1);
                    Atmo a = Atmo.At(w.Body, x * 1000.0);
                    for (int m = 0; m < w.Modes.Count; m++)
                    {
                        float y = w.Modes[m].ThrustMult(AtMach, a.DensityRatio, a.PressureAtm) * scale[m];
                        Curves[m].Add(new Vector2(x, y));
                        Burning[m].Add(w.Modes[m].Burns(AtMach, a.DensityRatio));
                        yMax = Mathf.Max(yMax, y);
                    }
                }
            }

            // Grow at once; shrink only when the curves fall well below the axis (no jitter in Live).
            float want = Ticks.NiceCeil(Mathf.Max(yMax, yFloor) * 1.05f);
            if (want > YMax || want < YMax * 0.6f) YMax = want;
        }

        /// <summary>Thrust multiplier (whatever the units shown) at a data-space x under the conditions the curves use.</summary>
        public float ValueAt(EngineMode m, float x)
        {
            if (Axis == Axis.Mach) return m.ThrustMult(x, DensityRatio, PressureAtm);
            Atmo a = Atmo.At(w.Body, x * 1000.0);
            return m.ThrustMult(AtMach, a.DensityRatio, a.PressureAtm);
        }

        public bool BurnsAt(EngineMode m, float x)
        {
            if (Axis == Axis.Mach) return m.Burns(x, DensityRatio);
            return m.Burns(AtMach, Atmo.At(w.Body, x * 1000.0).DensityRatio);
        }

        /// <summary>Live only: where this mode is right now, in data space (y in the units shown).</summary>
        public bool LivePoint(EngineMode m, out Vector2 p)
        {
            p = Vector2.zero;
            float y;
            if (!w.LiveNow(m, out y)) return false;
            p = new Vector2(Axis == Axis.Mach ? (float)w.Part.machNumber : (float)(w.Part.vessel.altitude / 1000.0), y * w.Scale(m));
            return true;
        }
    }

    /// <summary>Axis tick arithmetic.</summary>
    public static class Ticks
    {
        /// <summary>1, 2, 2.5 or 5 × 10^k: the spacing for about `approxTicks` ticks over `range`.</summary>
        public static float NiceStep(float range, int approxTicks)
        {
            if (range <= 0f) return 1f;
            float raw = range / approxTicks;
            float mag = Mathf.Pow(10f, Mathf.Floor(Mathf.Log10(raw)));
            float n = raw / mag;
            float step = n < 1.5f ? 1f : n < 2.25f ? 2f : n < 3.5f ? 2.5f : n < 7.5f ? 5f : 10f;
            return step * mag;
        }

        public static float NiceCeil(float v)
        {
            float step = NiceStep(v, 4);
            return Mathf.Ceil(v / step - 1e-4f) * step;
        }
    }
}
