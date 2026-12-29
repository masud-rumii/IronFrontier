using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Resolution-independent inward-pointing translucent polygon backing for MinimalDynamic
    /// numeric readouts (IF-011 owner cosmetic preference).
    ///   - pointRight = true  (left reload countdown): tapers to a point on its RIGHT edge (pointing inward).
    ///   - pointRight = false (right distance label):  tapers to a point on its LEFT edge (pointing inward).
    /// Zero external assets; zero per-frame allocations; rebuilds only on rect/flag changes.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class InwardPointerPillGraphic : Graphic
    {
        [SerializeField] private bool pointRight = true;
        [SerializeField] private float tipWidth = 7f;
        [SerializeField] private float outerChamfer = 2.5f;
        [SerializeField] private float borderThickness = 1.0f;
        [SerializeField] private Color borderColor = new Color(0.95f, 0.97f, 1.00f, 0.22f);

        private Rect _lastRect;
        private bool _lastPointRight;

        public bool PointRight => pointRight;
        public float TipWidth => tipWidth;

        public void SetDirection(bool shouldPointRight)
        {
            if (pointRight == shouldPointRight) return;
            pointRight = shouldPointRight;
            SetVerticesDirty();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            if (_lastRect != rectTransform.rect || _lastPointRight != pointRight)
            {
                SetVerticesDirty();
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            _lastRect = r;
            _lastPointRight = pointRight;
            if (r.width <= 4f || r.height <= 4f) return;

            float halfH = r.height * 0.5f;
            float tip = Mathf.Clamp(tipWidth, 2f, r.width * 0.35f);
            float ch = Mathf.Clamp(outerChamfer, 0f, Mathf.Min(halfH * 0.4f, r.width * 0.15f));
            float dir = pointRight ? 1f : -1f;
            float xOuter = pointRight ? r.xMin : r.xMax;
            float xTip = pointRight ? r.xMax : r.xMin;
            float xShoulder = xTip - dir * tip;
            float xChamf = xOuter + dir * ch;
            float yMid = r.center.y;
            float yTop = r.yMax;
            float yBot = r.yMin;

            // 7-vertex convex polygon (CCW when pointRight=true, reversed safely via winding-agnostic AddPolygon)
            Vector2 p0 = new Vector2(xChamf, yTop);
            Vector2 p1 = new Vector2(xShoulder, yTop);
            Vector2 p2 = new Vector2(xTip, yMid);
            Vector2 p3 = new Vector2(xShoulder, yBot);
            Vector2 p4 = new Vector2(xChamf, yBot);
            Vector2 p5 = new Vector2(xOuter, yBot + ch);
            Vector2 p6 = new Vector2(xOuter, yTop - ch);

            Color32 fill = color;
            int centerIdx = vh.currentVertCount;
            vh.AddVert(new Vector3(r.center.x, yMid, 0f), fill, Vector2.zero);
            vh.AddVert(new Vector3(p0.x, p0.y, 0f), fill, Vector2.zero);
            vh.AddVert(new Vector3(p1.x, p1.y, 0f), fill, Vector2.zero);
            vh.AddVert(new Vector3(p2.x, p2.y, 0f), fill, Vector2.zero);
            vh.AddVert(new Vector3(p3.x, p3.y, 0f), fill, Vector2.zero);
            vh.AddVert(new Vector3(p4.x, p4.y, 0f), fill, Vector2.zero);
            vh.AddVert(new Vector3(p5.x, p5.y, 0f), fill, Vector2.zero);
            vh.AddVert(new Vector3(p6.x, p6.y, 0f), fill, Vector2.zero);

            for (int i = 0; i < 7; i++)
            {
                int a = centerIdx + 1 + i;
                int b = centerIdx + 1 + ((i + 1) % 7);
                if (pointRight)
                {
                    vh.AddTriangle(centerIdx, b, a);
                }
                else
                {
                    vh.AddTriangle(centerIdx, a, b);
                }
            }

            if (borderThickness > 0.1f && borderColor.a > 0.01f)
            {
                Color32 bCol = borderColor;
                float bw = borderThickness * 0.5f;
                AddEdge(vh, p0, p1, bw, bCol);
                AddEdge(vh, p1, p2, bw, bCol);
                AddEdge(vh, p2, p3, bw, bCol);
                AddEdge(vh, p3, p4, bw, bCol);
                AddEdge(vh, p4, p5, bw, bCol);
                AddEdge(vh, p5, p6, bw, bCol);
                AddEdge(vh, p6, p0, bw, bCol);
            }
        }

        private static void AddEdge(VertexHelper vh, Vector2 a, Vector2 b, float halfW, Color32 col)
        {
            Vector2 d = b - a;
            float len = d.magnitude;
            if (len < 0.001f) return;
            Vector2 n = new Vector2(-d.y / len, d.x / len) * halfW;
            int idx = vh.currentVertCount;
            vh.AddVert(a - n, col, Vector2.zero);
            vh.AddVert(b - n, col, Vector2.zero);
            vh.AddVert(b + n, col, Vector2.zero);
            vh.AddVert(a + n, col, Vector2.zero);
            vh.AddTriangle(idx + 0, idx + 1, idx + 2);
            vh.AddTriangle(idx + 0, idx + 2, idx + 3);
        }
    }
}
