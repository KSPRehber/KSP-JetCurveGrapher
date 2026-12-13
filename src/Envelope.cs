using System.Collections.Generic;
using UnityEngine;

namespace JetCurveGrapher
{
    /// <summary>
    /// The whole thrust(Mach, altitude) surface of one engine mode (multiplier or kN, as the
    /// window shows) as a heatmap: a texture
    /// coloured on a one-hue sequential ramp, iso-thrust contours, and the flameout region
    /// (fuel-flow multiplier below the engine's flameoutBar) in neutral grey with its boundary.
    /// Depends only on body, mode, ranges and units, so it is recomputed only when one changes.
    /// </summary>
    public sealed class Envelope
    {
        /// <summary>Grid nodes along Mach and altitude. Node (0,0) is Mach 0 at sea level.</summary>
        public const int Cols = 121, Rows = 91;

        /// <summary>The dataviz skill's blue ramp, steps 700 → 100: dark (≈0, recedes into the dark surface) to light (max).</summary>
        static readonly Color32[] RampStops =
        {
            Hex(0x0e3d7e), Hex(0x0f4a96), Hex(0x1757ac), Hex(0x1b64be), Hex(0x2370cd), Hex(0x257de0), Hex(0x338ced),
            Hex(0x519ced), Hex(0x6aabf1), Hex(0x84b9f3), Hex(0x9dc8f7), Hex(0xb6d5f8), Hex(0xcce3fd),
        };
        /// <summary>Neutral grey: "nothing here", not a value on the ramp.</summary>
        public static readonly Color32 FlameoutColor = Hex(0x383838);

        readonly GraphWindow w;
        readonly float[] thrust = new float[Cols * Rows];
        readonly float[] flow = new float[Cols * Rows];
        readonly Color32[] pixels = new Color32[Cols * Rows];

        public Texture2D Texture { get; private set; }
        public Texture2D RampTexture { get; private set; }
        public float VMax { get; private set; }
        public readonly List<float> Levels = new List<float>();
        /// <summary>Contour segments, normalized plot coordinates, pairs.</summary>
        public readonly List<Vector2> Contours = new List<Vector2>();
        public readonly List<Vector2> FlameoutEdge = new List<Vector2>();
        /// <summary>Normalized spot deepest inside the flameout region, or NaN if it is too thin to label.</summary>
        public Vector2 FlameoutLabelAt { get; private set; }
        public int FlameoutNodes { get; private set; }
        public int Version { get; private set; }
        /// <summary>(Mach, km) under the pointer, or NaN. Set by the view each frame.</summary>
        public Vector2 Hover = new Vector2(float.NaN, float.NaN);

        bool valid;
        CelestialBody body;
        int mode = -1;
        float machMax, altMax, scale;

        public Envelope(GraphWindow window)
        {
            w = window;
            VMax = 1f;
            FlameoutLabelAt = new Vector2(float.NaN, float.NaN);
        }

        public EngineMode Mode { get { return w.Modes[Mathf.Clamp(w.EnvelopeMode, 0, w.Modes.Count - 1)]; } }

        public void Refresh()
        {
            if (w.NoDataReason != null) { valid = false; return; }
            float s = w.Scale(Mode);
            if (valid && body == w.Body && mode == w.EnvelopeMode && machMax == w.MachMax && altMax == w.AltMaxKm && scale == s) return;
            body = w.Body; mode = w.EnvelopeMode; machMax = w.MachMax; altMax = w.AltMaxKm; scale = s;
            Compute();
            valid = true;
        }

        public void Invalidate() { valid = false; }

        /// <summary>The plotted value (units shown) at grid node (i, j).</summary>
        public float NodeValue(int i, int j) { return thrust[j * Cols + i]; }

        /// <summary>Mach and altitude in km of grid node (i, j).</summary>
        public Vector2 NodeAt(int i, int j) { return new Vector2(machMax * i / (Cols - 1), altMax * j / (Rows - 1)); }

        /// <summary>Thrust multiplier of a mode at a point, for hover readouts (always the multiplier).</summary>
        public static float At(EngineMode m, CelestialBody body, float mach, float altKm)
        {
            Atmo a = Atmo.At(body, altKm * 1000.0);
            return m.ThrustMult(mach, a.DensityRatio, a.PressureAtm);
        }

        void Compute()
        {
            EngineMode m = Mode;
            float bar = m.Engine.flameoutBar;
            float max = 0f;
            int flameouts = 0;
            for (int j = 0; j < Rows; j++)
            {
                Atmo a = Atmo.At(body, altMax * 1000.0 * j / (Rows - 1));
                for (int i = 0; i < Cols; i++)
                {
                    double mach = machMax * (double)i / (Cols - 1);
                    int k = j * Cols + i;
                    flow[k] = m.FlowMult(mach, a.DensityRatio);
                    thrust[k] = m.ThrustMult(mach, a.DensityRatio, a.PressureAtm) * scale;
                    if (flow[k] < bar) flameouts++;
                    else max = Mathf.Max(max, thrust[k]);
                }
            }
            FlameoutNodes = flameouts;
            VMax = Ticks.NiceCeil(Mathf.Max(max, w.MinAxisTop(m)));

            Levels.Clear();
            float step = Ticks.NiceStep(VMax, 5);
            for (float v = step; v < VMax - step * 0.01f; v += step) Levels.Add(v);

            if (Texture == null)
            {
                Texture = new Texture2D(Cols, Rows, TextureFormat.RGBA32, false);
                Texture.wrapMode = TextureWrapMode.Clamp;
                Texture.filterMode = FilterMode.Bilinear;
            }
            for (int k = 0; k < pixels.Length; k++)
                pixels[k] = flow[k] < bar ? FlameoutColor : Ramp(thrust[k] / VMax);
            Texture.SetPixels32(pixels);
            Texture.Apply(false);

            if (RampTexture == null)
            {
                RampTexture = new Texture2D(1, 128, TextureFormat.RGBA32, false);
                RampTexture.wrapMode = TextureWrapMode.Clamp;
                var ramp = new Color32[128];
                for (int i = 0; i < ramp.Length; i++) ramp[i] = Ramp(i / 127f);
                RampTexture.SetPixels32(ramp);
                RampTexture.Apply(false);
            }

            Contours.Clear();
            foreach (float level in Levels) March(thrust, level, Contours);
            FlameoutEdge.Clear();
            if (flameouts > 0) March(flow, bar, FlameoutEdge);
            FlameoutLabelAt = DeepestFlameout(bar);
            Version++;
        }

        public static Color32 Ramp(float t)
        {
            if (float.IsNaN(t)) t = 0f;
            float x = Mathf.Clamp01(t) * (RampStops.Length - 1);
            int i = Mathf.Min((int)x, RampStops.Length - 2);
            return Color32.Lerp(RampStops[i], RampStops[i + 1], x - i);
        }

        /// <summary>
        /// Marching squares over the node grid: appends the iso-line at `level` as segment pairs
        /// in normalized coordinates. Saddles are resolved by the cell-centre average.
        /// </summary>
        static void March(float[] f, float level, List<Vector2> segs)
        {
            for (int j = 0; j < Rows - 1; j++)
                for (int i = 0; i < Cols - 1; i++)
                {
                    float a = f[j * Cols + i], b = f[j * Cols + i + 1];
                    float c = f[(j + 1) * Cols + i + 1], d = f[(j + 1) * Cols + i];
                    int idx = (a >= level ? 1 : 0) | (b >= level ? 2 : 0) | (c >= level ? 4 : 0) | (d >= level ? 8 : 0);
                    if (idx == 0 || idx == 15) continue;
                    Vector2 bot = N(i + T(a, b, level), j), right = N(i + 1, j + T(b, c, level));
                    Vector2 top = N(i + T(d, c, level), j + 1), left = N(i, j + T(a, d, level));
                    bool centreAbove = (a + b + c + d) * 0.25f >= level;
                    switch (idx)
                    {
                        case 1: case 14: Seg(segs, left, bot); break;
                        case 2: case 13: Seg(segs, bot, right); break;
                        case 3: case 12: Seg(segs, left, right); break;
                        case 4: case 11: Seg(segs, right, top); break;
                        case 6: case 9: Seg(segs, bot, top); break;
                        case 7: case 8: Seg(segs, left, top); break;
                        case 5:
                            if (centreAbove) { Seg(segs, left, top); Seg(segs, bot, right); }
                            else { Seg(segs, left, bot); Seg(segs, right, top); }
                            break;
                        case 10:
                            if (centreAbove) { Seg(segs, left, bot); Seg(segs, right, top); }
                            else { Seg(segs, bot, right); Seg(segs, left, top); }
                            break;
                    }
                }
        }

        static float T(float p, float q, float level)
        {
            float d = q - p;
            return Mathf.Abs(d) < 1e-9f ? 0.5f : Mathf.Clamp01((level - p) / d);
        }

        static Vector2 N(float i, float j) { return new Vector2(i / (Cols - 1), j / (Rows - 1)); }

        static void Seg(List<Vector2> segs, Vector2 a, Vector2 b) { segs.Add(a); segs.Add(b); }

        /// <summary>
        /// Two-pass chamfer distance from every flameout node to the nearest burning node; the
        /// deepest one is where the "flameout" label goes, if the region is wide enough for it.
        /// </summary>
        Vector2 DeepestFlameout(float bar)
        {
            var nan = new Vector2(float.NaN, float.NaN);
            if (FlameoutNodes == 0) return nan;
            const int Far = 1 << 20;
            var dist = new int[Cols * Rows];
            for (int k = 0; k < dist.Length; k++) dist[k] = flow[k] < bar ? Far : 0;
            for (int j = 0; j < Rows; j++)
                for (int i = 0; i < Cols; i++)
                {
                    int k = j * Cols + i;
                    if (dist[k] == 0) continue;
                    if (i > 0) dist[k] = Mathf.Min(dist[k], dist[k - 1] + 1);
                    if (j > 0) dist[k] = Mathf.Min(dist[k], dist[k - Cols] + 1);
                }
            int best = -1, bestD = 0;
            for (int j = Rows - 1; j >= 0; j--)
                for (int i = Cols - 1; i >= 0; i--)
                {
                    int k = j * Cols + i;
                    if (dist[k] == 0) continue;
                    if (i < Cols - 1) dist[k] = Mathf.Min(dist[k], dist[k + 1] + 1);
                    if (j < Rows - 1) dist[k] = Mathf.Min(dist[k], dist[k + Cols] + 1);
                    // Ignore distance "to the edge" being infinite: cap by distance to the plot border too,
                    // so the label never hugs a border.
                    int border = Mathf.Min(Mathf.Min(i, Cols - 1 - i), Mathf.Min(j, Rows - 1 - j));
                    int d = Mathf.Min(dist[k], border + 1);
                    if (d > bestD) { bestD = d; best = k; }
                }
            if (best < 0 || bestD < 5) return nan;
            return N(best % Cols, best / Cols);
        }

        static Color32 Hex(int rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }
    }
}
