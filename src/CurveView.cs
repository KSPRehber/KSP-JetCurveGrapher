using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCurveGrapher
{
    /// <summary>
    /// A line graph of one CurvePlot: one 2px line per engine mode, a legend plus direct labels
    /// at each curve's peak (identity never by colour alone), a hover crosshair, and in Live
    /// mode a marker per mode where the engine is now (the running mode's marker is larger).
    /// </summary>
    public sealed class CurveView : PlotView
    {
        public Axis Axis;

        CurvePlot data;
        LineGraphic[] curves, dimCurves;
        RectTransform[] markers;
        TextMeshProUGUI[] peakLabels;
        LineGraphic cursor, nowLine;
        List<Color> keys;

        protected override int DataVersion { get { return data.Version; } }

        protected override void BuildContent()
        {
            data = Axis == Axis.Mach ? owner.MachPlot : owner.AltPlot;
            xTitle.text = Axis == Axis.Mach ? "Mach number" : "Altitude (km)";

            nowLine = Line("Now", new Color(1f, 1f, 1f, 0.22f), 1f);
            int n = owner.Modes.Count;
            curves = new LineGraphic[n];
            dimCurves = new LineGraphic[n];
            markers = new RectTransform[n];
            peakLabels = new TextMeshProUGUI[n];
            for (int i = 0; i < n; i++)
            {
                Color c = owner.Modes[i].Color;
                dimCurves[i] = Line("Flameout " + owner.Modes[i].Label, new Color(c.r, c.g, c.b, 0.3f), 2f);
                curves[i] = Line("Curve " + owner.Modes[i].Label, c, 2f);
            }
            cursor = Line("Cursor", new Color(1f, 1f, 1f, 0.5f), 1f);
            for (int i = 0; i < n; i++) markers[i] = Marker(owner.Modes[i].Color, Background);

            if (n > 1)
            {
                keys = new List<Color>();
                foreach (EngineMode m in owner.Modes) keys.Add(m.Color);
                BuildLegend();
                for (int i = 0; i < n; i++)
                {
                    peakLabels[i] = Label(plot, 12f, TextAlignmentOptions.Bottom);
                    peakLabels[i].text = owner.Modes[i].Label;
                }
            }
        }

        protected override void OnDisable()
        {
            if (data != null) data.HoverX = float.NaN;
        }

        protected override void Draw()
        {
            float xMax = data.XMax, yMax = data.YMax;
            bool mach = Axis == Axis.Mach;
            yTitle.text = owner.ValueTitle;
            DrawAxes(xMax, mach ? 5 : 4, mach ? "0.##" : "0.#", yMax, 4, "0.##");

            // Where the engine would flame out the curve is drawn faint: the number is what the
            // thrust law gives, but a real engine there makes no thrust at all.
            var dim = new List<Vector2>();
            for (int m = 0; m < curves.Length; m++)
            {
                scratch.Clear();
                dim.Clear();
                if (owner.NoDataReason == null)
                {
                    List<Vector2> pts = data.Curves[m];
                    List<bool> burn = data.Burning[m];
                    for (int i = 0; i < pts.Count; i++)
                    {
                        var p = new Vector2(pts[i].x / xMax, Mathf.Clamp01(pts[i].y / yMax));
                        var gap = new Vector2(p.x, float.NaN);
                        bool nearOut = !burn[i] || (i > 0 && !burn[i - 1]) || (i + 1 < pts.Count && !burn[i + 1]);
                        scratch.Add(burn[i] ? p : gap);
                        dim.Add(nearOut ? p : gap);
                    }
                }
                curves[m].SetPolyline(scratch);
                dimCurves[m].SetPolyline(dim);
            }
            PlacePeakLabels(xMax, yMax);
        }

        /// <summary>Each mode's name just above its curve's highest point; if two collide, the lower one goes beneath its peak.</summary>
        void PlacePeakLabels(float xMax, float yMax)
        {
            if (peakLabels.Length == 0 || peakLabels[0] == null) return;
            Rect r = plot.rect;
            var pos = new Vector2[peakLabels.Length];
            for (int m = 0; m < peakLabels.Length; m++)
            {
                bool show = owner.NoDataReason == null && data.Curves[m].Count > 0;
                peakLabels[m].gameObject.SetActive(show);
                if (!show) continue;
                Vector2 best = data.Curves[m][0];
                foreach (Vector2 p in data.Curves[m]) if (p.y > best.y) best = p;
                pos[m] = new Vector2(best.x / xMax * r.width, Mathf.Clamp01(best.y / yMax) * r.height);
            }
            const float W = 60f, H = 14f;
            for (int m = 0; m < peakLabels.Length; m++)
            {
                if (!peakLabels[m].gameObject.activeSelf) continue;
                bool below = false;
                for (int o = 0; o < peakLabels.Length; o++)
                    if (o != m && peakLabels[o].gameObject.activeSelf
                        && Mathf.Abs(pos[o].x - pos[m].x) < W && Mathf.Abs(pos[o].y - pos[m].y) < H + 4f
                        && pos[m].y < pos[o].y)
                        below = true;
                // Keep the label inside the plot horizontally and vertically.
                float x = Mathf.Clamp(pos[m].x, W * 0.5f, r.width - W * 0.5f);
                float y = below ? pos[m].y - 4f : Mathf.Min(pos[m].y + 3f, r.height - H);
                RectTransform rt = peakLabels[m].rectTransform;
                rt.anchorMin = rt.anchorMax = Vector2.zero;
                rt.pivot = new Vector2(0.5f, below ? 1f : 0f);
                rt.anchoredPosition = new Vector2(x, y);
                rt.sizeDelta = new Vector2(W, H);
                peakLabels[m].alignment = below ? TextAlignmentOptions.Top : TextAlignmentOptions.Bottom;
            }
        }

        protected override void PerFrame()
        {
            // Hover crosshair
            Vector2 n;
            if (owner.NoDataReason == null && PointerInPlot(out n))
            {
                data.HoverX = n.x * data.XMax;
                Vertical(cursor, n.x);
                owner.HoverTip(Axis, data.HoverX, tipText);
                ShowTip(n, keys);
            }
            else
            {
                data.HoverX = float.NaN;
                cursor.Clear();
                HideTip();
            }

            // Live markers
            Rect r = plot.rect;
            float nowX = float.NaN;
            for (int m = 0; m < markers.Length; m++)
            {
                Vector2 p = Vector2.zero;
                bool show = owner.NoDataReason == null && data.LivePoint(owner.Modes[m], out p)
                            && p.x >= 0f && p.x <= data.XMax;
                if (show)
                {
                    nowX = p.x / data.XMax;
                    markers[m].anchoredPosition = new Vector2(nowX * r.width, Mathf.Clamp01(p.y / data.YMax) * r.height);
                    float s = Engines.IsSelected(owner.Modes[m]) ? 13f : 9f;
                    markers[m].sizeDelta = new Vector2(s, s);
                }
                if (markers[m].gameObject.activeSelf != show) markers[m].gameObject.SetActive(show);
            }
            if (float.IsNaN(nowX)) nowLine.Clear();
            else Vertical(nowLine, nowX);
        }

        void BuildLegend()
        {
            Vector4 pad = Padding;
            float x = 0f;
            for (int i = owner.Modes.Count - 1; i >= 0; i--)
            {
                TextMeshProUGUI l = Label(transform, 13f, TextAlignmentOptions.Right);
                l.text = owner.Modes[i].Label;
                float w = Mathf.Max(24f, l.preferredWidth + 2f);
                Place(l.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-pad.z - x, -5f), new Vector2(w, 16f));
                x += w + 4f;
                Image sw = Swatch(transform, owner.Modes[i].Color);
                Place(sw.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 0.5f), new Vector2(-pad.z - x, -13f), new Vector2(16f, 2f));
                x += 16f + 12f;
            }
        }
    }
}
