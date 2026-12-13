using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace JetCurveGrapher
{
    /// <summary>
    /// uGUI has no line primitive: this Graphic turns points into thin quads. Points are
    /// normalized (0..1 across the RectTransform), so the lines stay sharp at any UI scale and
    /// follow the rect if it resizes. Either a polyline (strip) or independent segment pairs.
    /// </summary>
    public sealed class LineGraphic : MaskableGraphic
    {
        public float Thickness = 2f;

        readonly List<Vector2> points = new List<Vector2>();
        bool strip;

        protected override void Awake()
        {
            base.Awake();
            raycastTarget = false;
        }

        /// <summary>A connected line through the points; NaN points break it.</summary>
        public void SetPolyline(List<Vector2> normalized)
        {
            points.Clear();
            points.AddRange(normalized);
            strip = true;
            SetVerticesDirty();
        }

        /// <summary>Independent segments: points [0]-[1], [2]-[3], …</summary>
        public void SetSegments(List<Vector2> normalizedPairs)
        {
            points.Clear();
            points.AddRange(normalizedPairs);
            strip = false;
            SetVerticesDirty();
        }

        /// <summary>Removes every point; a no-op when already empty, so it is cheap per frame.</summary>
        public void Clear()
        {
            if (points.Count == 0) return;
            points.Clear();
            SetVerticesDirty();
        }

        public int PointCount { get { return points.Count; } }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            int step = strip ? 1 : 2;
            for (int i = 0; i + 1 < points.Count; i += step)
            {
                Vector2 a = points[i], b = points[i + 1];
                if (float.IsNaN(a.y) || float.IsNaN(b.y)) continue;
                AddQuad(vh, Map(r, a), Map(r, b));
            }
        }

        static Vector2 Map(Rect r, Vector2 n)
        {
            return new Vector2(r.xMin + n.x * r.width, r.yMin + n.y * r.height);
        }

        void AddQuad(VertexHelper vh, Vector2 a, Vector2 b)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return;
            d /= len;
            Vector2 n = new Vector2(-d.y, d.x) * (Thickness * 0.5f);
            // In a polyline, overlap neighbours by half the thickness so joints have no notch.
            Vector2 e = strip ? d * (Thickness * 0.5f) : Vector2.zero;

            int i = vh.currentVertCount;
            UIVertex v = UIVertex.simpleVert;
            v.color = color;
            v.position = a - e - n; vh.AddVert(v);
            v.position = a - e + n; vh.AddVert(v);
            v.position = b + e + n; vh.AddVert(v);
            v.position = b + e - n; vh.AddVert(v);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i + 2, i + 3, i);
        }
    }
}
