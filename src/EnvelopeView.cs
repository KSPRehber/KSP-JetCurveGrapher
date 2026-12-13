using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCurveGrapher
{
    /// <summary>
    /// The envelope page: Mach across, altitude up, colour = thrust of one mode (multiplier or kN),
    /// with iso-thrust contours, the flameout region and its edge, the Mach heat limit, a
    /// colour bar, a hover crosshair, and in Live mode the vessel as a dot with its trail.
    /// </summary>
    public sealed class EnvelopeView : PlotView
    {
        static readonly Color ContourColor = new Color(1f, 1f, 1f, 0.28f);
        static readonly Color EdgeColor = new Color(1f, 1f, 1f, 0.85f);

        Envelope env;
        RawImage heat, colorBar;
        LineGraphic contours, flameEdge, heatLimit, trail, crossV, crossH, barTicks;
        RectTransform dot;
        TextMeshProUGUI flameLabel, heatLabel, barTitle, flameLegend;
        readonly List<TextMeshProUGUI> barLabels = new List<TextMeshProUGUI>();
        int drawnTrail = -1;
        List<Color> keys;

        protected override Vector4 Padding { get { return new Vector4(50f, 34f, 96f, 10f); } }

        protected override int DataVersion
        {
            get { return env.Version * 2 + (owner.NoDataReason == null ? 0 : 1); }
        }

        protected override void BuildBeneathGrid()
        {
            env = owner.Envelope;
            heat = Child("Heatmap", plot).gameObject.AddComponent<RawImage>();
            Stretch(heat.rectTransform, Vector2.zero, Vector2.zero);
            heat.raycastTarget = false;
            // Grid nodes sit on the plot edges: inset half a texel so node (0,0) is the corner.
            heat.uvRect = new Rect(0.5f / Envelope.Cols, 0.5f / Envelope.Rows,
                (Envelope.Cols - 1f) / Envelope.Cols, (Envelope.Rows - 1f) / Envelope.Rows);
        }

        protected override void BuildContent()
        {
            xTitle.text = "Mach number";
            yTitle.text = "Altitude (km)";

            contours = Line("Contours", ContourColor, 1f);
            flameEdge = Line("Flameout edge", EdgeColor, 1.5f);
            heatLimit = Line("Heat limit", new Color(1f, 1f, 1f, 0.55f), 1f);
            trail = Line("Trail", new Color(1f, 1f, 1f, 0.6f), 1.5f);
            crossV = Line("Cursor V", new Color(1f, 1f, 1f, 0.5f), 1f);
            crossH = Line("Cursor H", new Color(1f, 1f, 1f, 0.5f), 1f);
            dot = Marker(Color.white, Background);
            if (owner.Modes.Count > 1)
            {
                keys = new List<Color>();
                foreach (EngineMode m in owner.Modes) keys.Add(m.Color);
            }

            flameLabel = Label(plot, 12f, TextAlignmentOptions.Center);
            flameLabel.text = "flameout";
            heatLabel = Label(plot, 11f, TextAlignmentOptions.TopLeft);
            heatLabel.text = "heat limit";

            // Colour bar to the right of the plot.
            Vector4 pad = Padding;
            colorBar = Child("Colour bar", transform).gameObject.AddComponent<RawImage>();
            colorBar.raycastTarget = false;
            RectTransform cb = colorBar.rectTransform;
            cb.anchorMin = new Vector2(1f, 0f);
            cb.anchorMax = new Vector2(1f, 1f);
            cb.pivot = new Vector2(0f, 0.5f);
            cb.offsetMin = new Vector2(-pad.z + 14f, pad.y);
            cb.offsetMax = new Vector2(-pad.z + 26f, -pad.w);
            barTicks = Line("Ticks", new Color(0.04f, 0.05f, 0.06f, 0.9f), 1f, cb);
            barTitle = Label(transform, 12f, TextAlignmentOptions.Center);
            Place(barTitle.rectTransform, new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-10f, (pad.y - pad.w) * 0.5f), new Vector2(200f, 14f));
            barTitle.rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f);

            // Legend for the grey region, under the colour bar.
            Image sw = Swatch(transform, Envelope.FlameoutColor);
            Place(sw.rectTransform, new Vector2(1f, 0f), new Vector2(0f, 0.5f), new Vector2(-pad.z + 14f, 17f), new Vector2(12f, 12f));
            flameLegend = Label(transform, 11f, TextAlignmentOptions.Left);
            flameLegend.text = "flameout";
            Place(flameLegend.rectTransform, new Vector2(1f, 0f), new Vector2(0f, 0.5f), new Vector2(-pad.z + 30f, 17f), new Vector2(64f, 14f));
        }

        protected override void OnDisable()
        {
            if (env != null) env.Hover = new Vector2(float.NaN, float.NaN);
        }

        protected override void Draw()
        {
            bool has = owner.NoDataReason == null && env.Texture != null;
            heat.enabled = has;
            heat.texture = has ? env.Texture : null;
            colorBar.texture = env.RampTexture;
            colorBar.enabled = has && env.RampTexture != null;
            barTitle.text = owner.ValueTitle;
            DrawAxes(owner.MachMax, 6, "0.##", owner.AltMaxKm, 5, "0.#");

            if (!has)
            {
                contours.Clear(); flameEdge.Clear(); heatLimit.Clear();
                flameLabel.gameObject.SetActive(false);
                heatLabel.gameObject.SetActive(false);
                HideFrom(barLabels, 0);
                barTicks.Clear();
                return;
            }

            contours.SetSegments(env.Contours);
            flameEdge.SetSegments(env.FlameoutEdge);

            bool label = !float.IsNaN(env.FlameoutLabelAt.x);
            flameLabel.gameObject.SetActive(label);
            if (label)
                Place(flameLabel.rectTransform, env.FlameoutLabelAt, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(70f, 14f));

            // Above machLimit the engine heats up ((mach − machLimit) · density · machHeatMult).
            float limit = env.Mode.Engine.machLimit;
            bool showLimit = limit > 0f && limit < owner.MachMax;
            heatLabel.gameObject.SetActive(showLimit);
            if (showLimit)
            {
                float nx = limit / owner.MachMax;
                scratch.Clear();
                const int Dashes = 28;
                for (int i = 0; i < Dashes; i++)
                {
                    scratch.Add(new Vector2(nx, (float)i / Dashes));
                    scratch.Add(new Vector2(nx, (i + 0.55f) / Dashes));
                }
                heatLimit.SetSegments(scratch);
                Place(heatLabel.rectTransform, new Vector2(nx, 1f), new Vector2(0f, 1f), new Vector2(4f, -3f), new Vector2(70f, 14f));
            }
            else heatLimit.Clear();

            // Colour bar: ticks at 0, every contour level and the top.
            var values = new List<float> { 0f };
            values.AddRange(env.Levels);
            values.Add(env.VMax);
            var ticks = new List<Vector2>();
            for (int i = 0; i < values.Count; i++)
            {
                float t = values[i] / env.VMax;
                if (i > 0 && i < values.Count - 1) { ticks.Add(new Vector2(0f, t)); ticks.Add(new Vector2(1f, t)); }
                TextMeshProUGUI l = PooledBarLabel(i);
                l.text = GraphWindow.F(values[i], "0.##");
                Place(l.rectTransform, new Vector2(1f, t), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(40f, 14f));
            }
            HideFrom(barLabels, values.Count);
            barTicks.SetSegments(ticks);
            drawnTrail = -1;
        }

        TextMeshProUGUI PooledBarLabel(int i)
        {
            while (barLabels.Count <= i) barLabels.Add(Label(colorBar.rectTransform, 11f, TextAlignmentOptions.Left));
            TextMeshProUGUI l = barLabels[i];
            if (!l.gameObject.activeSelf) l.gameObject.SetActive(true);
            return l;
        }

        protected override void PerFrame()
        {
            bool has = owner.NoDataReason == null;
            Vector2 n;
            if (has && PointerInPlot(out n))
            {
                env.Hover = new Vector2(n.x * owner.MachMax, n.y * owner.AltMaxKm);
                Vertical(crossV, n.x);
                scratch.Clear();
                scratch.Add(new Vector2(0f, n.y));
                scratch.Add(new Vector2(1f, n.y));
                crossH.SetSegments(scratch);
                owner.EnvelopeTip(env.Hover.x, env.Hover.y, tipText);
                ShowTip(n, keys);
            }
            else
            {
                env.Hover = new Vector2(float.NaN, float.NaN);
                crossV.Clear();
                crossH.Clear();
                HideTip();
            }

            // The vessel and where it has been.
            bool live = has && owner.Live && owner.Part != null && owner.Part.vessel != null;
            if (live && drawnTrail != owner.TrailVersion)
            {
                drawnTrail = owner.TrailVersion;
                scratch.Clear();
                foreach (Vector2 p in owner.Trail)
                    scratch.Add(new Vector2(p.x / owner.MachMax, Mathf.Clamp01(p.y / owner.AltMaxKm)));
                trail.SetPolyline(scratch);
            }
            else if (!live) { trail.Clear(); drawnTrail = -1; }

            bool showDot = false;
            if (live)
            {
                float mach = (float)owner.Part.machNumber, alt = (float)(owner.Part.vessel.altitude / 1000.0);
                showDot = mach >= 0f && mach <= owner.MachMax && alt >= 0f && alt <= owner.AltMaxKm;
                if (showDot)
                {
                    Rect r = plot.rect;
                    dot.anchoredPosition = new Vector2(mach / owner.MachMax * r.width, alt / owner.AltMaxKm * r.height);
                    dot.sizeDelta = new Vector2(12f, 12f);
                }
            }
            if (dot.gameObject.activeSelf != showDot) dot.gameObject.SetActive(showDot);
        }
    }
}
