using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace JetCurveGrapher
{
    /// <summary>A PopupDialog element that hosts a PlotView of type T on its own GameObject.</summary>
    public sealed class DialogGUIPlot<T> : DialogGUIBase where T : PlotView
    {
        readonly GraphWindow owner;
        readonly Action<T> setup;

        public DialogGUIPlot(GraphWindow owner, float width, float height, Action<T> setup = null)
        {
            this.owner = owner;
            this.setup = setup;
            size = new Vector2(width, height);
            flexibleHeight = false;
        }

        public override GameObject Create(ref Stack<Transform> layouts, UISkinDef skin)
        {
            uiItem = new GameObject(typeof(T).Name, typeof(RectTransform));
            uiItem.transform.SetParent(layouts.Peek(), false);
            uiItem.layer = layouts.Peek().gameObject.layer;
            SetupTransformAndLayout();
            T view = uiItem.AddComponent<T>();
            if (setup != null) setup(view);
            view.Build(owner, skin);
            return base.Create(ref layouts, skin);
        }
    }

    /// <summary>
    /// The frame every graph shares: background, plot rect, recessive grid and frame, tick
    /// labels, axis titles, a pointer test and a "no data" message. Subclasses draw the data.
    /// </summary>
    public abstract class PlotView : MonoBehaviour
    {
        public static readonly Color Background = new Color(0.04f, 0.05f, 0.06f, 0.85f);   // #0a0d0f
        public static readonly Color GridColor = new Color(1f, 1f, 1f, 0.08f);
        public static readonly Color FrameColor = new Color(1f, 1f, 1f, 0.40f);
        public static readonly Color TextColor = new Color(0.80f, 0.82f, 0.84f, 1f);
        /// <summary>Secondary text ink (names and units that follow a value), as rich-text hex.</summary>
        public const string TextSecondaryHex = "#9AA0A6";
        static readonly Color TipFill = new Color(0.08f, 0.10f, 0.12f, 0.96f);
        static readonly Color TipBorder = new Color(1f, 1f, 1f, 0.22f);
        const float TipPad = 6f, TipRowH = 15f, TipKeyW = 12f, TipGap = 14f;

        protected GraphWindow owner;
        protected UISkinDef skin;
        protected RectTransform plot;
        protected LineGraphic grid, frame;
        protected TextMeshProUGUI xTitle, yTitle, message;
        readonly List<TextMeshProUGUI> xLabels = new List<TextMeshProUGUI>();
        readonly List<TextMeshProUGUI> yLabels = new List<TextMeshProUGUI>();
        protected readonly List<Vector2> scratch = new List<Vector2>();
        int drawnVersion = -1;

        // The hover tooltip: a header and one row per mode, keyed by a short stroke of its colour.
        RectTransform tip;
        TextMeshProUGUI tipHeader;
        readonly List<TextMeshProUGUI> tipRows = new List<TextMeshProUGUI>();
        readonly List<Image> tipKeys = new List<Image>();
        protected readonly List<string> tipText = new List<string>();
        string shownTip;

        /// <summary>left, bottom, right, top, in pixels around the plot rect.</summary>
        protected virtual Vector4 Padding { get { return new Vector4(46f, 34f, 12f, 26f); } }
        protected abstract int DataVersion { get; }
        protected abstract void BuildContent();
        protected abstract void Draw();
        protected abstract void PerFrame();

        public RectTransform PlotRect { get { return plot; } }
        public GraphWindow Owner { get { return owner; } }

        public void Build(GraphWindow owner, UISkinDef skin)
        {
            this.owner = owner;
            this.skin = skin;

            Image bg = Child("Background", transform).gameObject.AddComponent<Image>();
            Stretch(bg.rectTransform, Vector2.zero, Vector2.zero);
            bg.color = Background;
            bg.raycastTarget = false;

            Vector4 pad = Padding;
            plot = Child("Plot", transform);
            Stretch(plot, new Vector2(pad.x, pad.y), new Vector2(-pad.z, -pad.w));

            BuildBeneathGrid();
            grid = Line("Grid", GridColor, 1f);
            frame = Line("Frame", FrameColor, 1f);
            frame.SetSegments(new List<Vector2> { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(0f, 1f) });

            xTitle = Label(transform, 13f, TextAlignmentOptions.Bottom);
            Place(xTitle.rectTransform, new Vector2(0f, 0f), new Vector2(0.5f, 0f), new Vector2(pad.x + 0f, 2f), new Vector2(240f, 16f));
            yTitle = Label(transform, 13f, TextAlignmentOptions.Center);
            Place(yTitle.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(10f, (pad.y - pad.w) * 0.5f), new Vector2(240f, 16f));
            yTitle.rectTransform.localEulerAngles = new Vector3(0f, 0f, 90f);

            BuildContent();

            message = Label(plot, 15f, TextAlignmentOptions.Center);
            Stretch(message.rectTransform, Vector2.zero, Vector2.zero);

            // Last child, so it draws over everything in the view.
            tip = Child("Tooltip", transform);
            tip.anchorMin = tip.anchorMax = Vector2.zero;
            tip.pivot = Vector2.zero;
            Image border = tip.gameObject.AddComponent<Image>();
            border.color = TipBorder;
            border.raycastTarget = false;
            RectTransform fill = Child("Fill", tip);
            Stretch(fill, new Vector2(1f, 1f), new Vector2(-1f, -1f));
            Image f = fill.gameObject.AddComponent<Image>();
            f.color = TipFill;
            f.raycastTarget = false;
            tipHeader = Label(tip, 12f, TextAlignmentOptions.Left);
            tipHeader.richText = true;
            tip.gameObject.SetActive(false);
        }

        /// <summary>For content that must sit under the grid (the heatmap).</summary>
        protected virtual void BuildBeneathGrid() { }

        void Update()
        {
            if (owner == null) return;
            owner.Tick();
            if (owner.Closed) return;
            // Centre the x title under the plot (its rect is known only after layout).
            xTitle.rectTransform.anchoredPosition = new Vector2(Padding.x + plot.rect.width * 0.5f, 2f);
            message.text = owner.NoDataReason ?? "";
            if (drawnVersion != DataVersion)
            {
                drawnVersion = DataVersion;
                Draw();
            }
            PerFrame();
        }

        protected virtual void OnDisable() { }

        void OnDestroy()
        {
            if (owner != null) owner.OnViewDestroyed();
        }

        // ---------------------------------------------------------------- axes

        protected void DrawAxes(float xMax, int xTicks, string xFmt, float yMax, int yTicks, string yFmt, bool gridLines = true)
        {
            var segs = new List<Vector2>();
            float xStep = Ticks.NiceStep(xMax, xTicks);
            int xi = 0;
            for (float x = 0f; x <= xMax + xStep * 1e-3f; x += xStep, xi++)
            {
                float nx = x / xMax;
                if (gridLines && xi > 0) { segs.Add(new Vector2(nx, 0f)); segs.Add(new Vector2(nx, 1f)); }
                TextMeshProUGUI l = Pooled(xLabels, xi, TextAlignmentOptions.Top);
                l.text = GraphWindow.F(x, xFmt);
                Place(l.rectTransform, new Vector2(nx, 0f), new Vector2(0.5f, 1f), new Vector2(0f, -3f), new Vector2(48f, 14f));
            }
            HideFrom(xLabels, xi);

            float yStep = Ticks.NiceStep(yMax, yTicks);
            int yi = 0;
            for (float y = 0f; y <= yMax + yStep * 1e-3f; y += yStep, yi++)
            {
                float ny = y / yMax;
                if (gridLines && yi > 0) { segs.Add(new Vector2(0f, ny)); segs.Add(new Vector2(1f, ny)); }
                TextMeshProUGUI l = Pooled(yLabels, yi, TextAlignmentOptions.Right);
                l.text = GraphWindow.F(y, yFmt);
                Place(l.rectTransform, new Vector2(0f, ny), new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(40f, 14f));
            }
            HideFrom(yLabels, yi);
            grid.SetSegments(segs);
        }

#if JCG_AGENT_BRIDGE
        /// <summary>Dev builds: a normalized plot position used instead of the mouse.</summary>
        internal Vector2? DebugPointer;
        internal bool TipShown { get { return tip != null && tip.gameObject.activeSelf; } }
        internal string TipText { get { return shownTip; } }
        internal Rect TipRect { get { return new Rect(tip.anchoredPosition, tip.sizeDelta); } }
        internal Vector2 ViewSize { get { return ((RectTransform)transform).rect.size; } }
#endif

        /// <summary>Pointer position in normalized plot coordinates, if it is over the plot.</summary>
        protected bool PointerInPlot(out Vector2 n)
        {
            n = Vector2.zero;
#if JCG_AGENT_BRIDGE
            if (DebugPointer.HasValue) { n = DebugPointer.Value; return true; }
#endif
            Camera cam = UICamera();
            Vector2 local;
            if (!RectTransformUtility.RectangleContainsScreenPoint(plot, Input.mousePosition, cam)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(plot, Input.mousePosition, cam, out local))
                return false;
            Rect r = plot.rect;
            n = new Vector2(Mathf.Clamp01((local.x - r.xMin) / r.width), Mathf.Clamp01((local.y - r.yMin) / r.height));
            return true;
        }

        /// <summary>
        /// Shows the tooltip next to the pointer at normalized plot position n: tipText[0] is the
        /// header, the rest one row per mode. keys gives each row's colour, or null for no keys
        /// (a single mode). It sits up and to the right of the pointer, flipping to stay in the view.
        /// </summary>
        protected void ShowTip(Vector2 n, List<Color> keys)
        {
            int rows = tipText.Count - 1;
            string all = string.Join("\n", tipText.ToArray());
            float textX = TipPad + (keys != null ? TipKeyW + 5f : 0f);
            if (all != shownTip)
            {
                shownTip = all;
                while (tipRows.Count < rows)
                {
                    TextMeshProUGUI l = Label(tip, 12f, TextAlignmentOptions.Left);
                    l.richText = true;
                    tipRows.Add(l);
                    tipKeys.Add(Swatch(tip, Color.white));
                }
                float w = tipHeader.GetPreferredValues(tipText[0]).x + 2f * TipPad;
                float h = TipPad * 2f + TipRowH * (rows + 1);
                tipHeader.text = tipText[0];
                Place(tipHeader.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(TipPad, -TipPad), new Vector2(400f, TipRowH));
                for (int i = 0; i < tipRows.Count; i++)
                {
                    bool on = i < rows;
                    tipRows[i].gameObject.SetActive(on);
                    tipKeys[i].gameObject.SetActive(on && keys != null);
                    if (!on) continue;
                    float y = -TipPad - TipRowH * (i + 1);
                    tipRows[i].text = tipText[i + 1];
                    Place(tipRows[i].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(textX, y), new Vector2(400f, TipRowH));
                    w = Mathf.Max(w, textX + tipRows[i].GetPreferredValues(tipText[i + 1]).x + TipPad);
                    if (keys != null)
                    {
                        tipKeys[i].color = keys[i];
                        Place(tipKeys[i].rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(TipPad, y - TipRowH * 0.5f), new Vector2(TipKeyW, 2f));
                    }
                }
                tip.sizeDelta = new Vector2(Mathf.Ceil(w), h);
            }

            Vector4 pad = Padding;
            Rect r = plot.rect;
            Vector2 view = ((RectTransform)transform).rect.size;
            Vector2 size = tip.sizeDelta;
            var cursor = new Vector2(pad.x + n.x * r.width, pad.y + n.y * r.height);
            float x = cursor.x + TipGap, yPos = cursor.y + TipGap;
            if (x + size.x > view.x - 2f) x = cursor.x - TipGap - size.x;
            if (yPos + size.y > view.y - 2f) yPos = cursor.y - TipGap - size.y;
            tip.anchoredPosition = new Vector2(Mathf.Clamp(x, 2f, Mathf.Max(2f, view.x - size.x - 2f)),
                                               Mathf.Clamp(yPos, 2f, Mathf.Max(2f, view.y - size.y - 2f)));
            if (!tip.gameObject.activeSelf) tip.gameObject.SetActive(true);
        }

        protected void HideTip()
        {
            if (tip != null && tip.gameObject.activeSelf) tip.gameObject.SetActive(false);
        }

        protected void Vertical(LineGraphic line, float nx)
        {
            scratch.Clear();
            scratch.Add(new Vector2(nx, 0f));
            scratch.Add(new Vector2(nx, 1f));
            line.SetSegments(scratch);
        }

        // ---------------------------------------------------------------- building blocks

        protected LineGraphic Line(string name, Color color, float thickness, Transform parent = null)
        {
            RectTransform rt = Child(name, parent ?? plot);
            Stretch(rt, Vector2.zero, Vector2.zero);
            LineGraphic g = rt.gameObject.AddComponent<LineGraphic>();
            g.color = color;
            g.Thickness = thickness;
            return g;
        }

        /// <summary>A diamond marker with a light ring (the 2px surface ring for overlapping marks).</summary>
        protected RectTransform Marker(Color fillColor, Color ringColor)
        {
            RectTransform outer = Child("Marker", plot);
            outer.anchorMin = outer.anchorMax = Vector2.zero;
            outer.pivot = new Vector2(0.5f, 0.5f);
            outer.localEulerAngles = new Vector3(0f, 0f, 45f);
            Image ring = outer.gameObject.AddComponent<Image>();
            ring.color = ringColor;
            ring.raycastTarget = false;
            RectTransform inner = Child("Fill", outer);
            Stretch(inner, new Vector2(2f, 2f), new Vector2(-2f, -2f));
            Image fill = inner.gameObject.AddComponent<Image>();
            fill.color = fillColor;
            fill.raycastTarget = false;
            outer.gameObject.SetActive(false);
            return outer;
        }

        protected Image Swatch(Transform parent, Color color)
        {
            Image img = Child("Swatch", parent).gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        TextMeshProUGUI Pooled(List<TextMeshProUGUI> pool, int i, TextAlignmentOptions align)
        {
            while (pool.Count <= i) pool.Add(Label(plot, 12f, align));
            TextMeshProUGUI l = pool[i];
            if (!l.gameObject.activeSelf) l.gameObject.SetActive(true);
            return l;
        }

        protected static void HideFrom(List<TextMeshProUGUI> pool, int first)
        {
            for (int i = first; i < pool.Count; i++)
                if (pool[i].gameObject.activeSelf) pool[i].gameObject.SetActive(false);
        }

        protected TextMeshProUGUI Label(Transform parent, float fontSize, TextAlignmentOptions align)
        {
            GameObject go = Instantiate(UISkinManager.GetPrefab("UITextPrefab"));
            go.SetActive(true);
            go.transform.SetParent(parent, false);
            go.layer = parent.gameObject.layer;
            // The prefab may carry layout components; this text is placed by hand.
            LayoutElement le = go.GetComponent<LayoutElement>();
            if (le != null) le.ignoreLayout = true;
            TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
            DialogGUIBase.SetUpTextObject(t, "", skin.label, skin);
            t.fontSize = fontSize;
            t.enableAutoSizing = false;
            t.alignment = align;
            t.color = TextColor;
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        protected static RectTransform Child(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        protected static void Stretch(RectTransform rt, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }

        protected static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        Camera UICamera()
        {
            Canvas c = GetComponentInParent<Canvas>();
            if (c == null) return null;
            c = c.rootCanvas;
            return c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
        }
    }
}
