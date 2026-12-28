using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Resolution-independent procedural curved arc graphic for TacticalAimHud.
    /// Generates a smooth anti-aliased quad-strip mesh along a circular arc with zero
    /// runtime GC allocations. Rebuilds vertices only when visual parameters change.
    /// Angles are degrees measured counter-clockwise from +X (0 = right, 90 = up, 180 = left).
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TacticalArcGraphic : Graphic
    {
        [SerializeField] private float radius = 86f;
        [SerializeField] private float thickness = 4f;
        [SerializeField] private float startAngleDeg = -48f;
        [SerializeField] private float endAngleDeg = 48f;
        [SerializeField] [Range(0f, 1f)] private float fill01 = 1f;
        [SerializeField] [Range(6, 72)] private int segments = 36;
        [SerializeField] private bool invertFillDirection;

        public float Radius => radius;
        public float Thickness => thickness;
        public float StartAngleDeg => startAngleDeg;
        public float EndAngleDeg => endAngleDeg;
        public float Fill01 => fill01;

        public void SetArc(float newRadius, float newThickness, float newStartDeg, float newEndDeg, int newSegments = 36, bool invert = false)
        {
            bool dirty =
                Mathf.Abs(radius - newRadius) > 0.01f ||
                Mathf.Abs(thickness - newThickness) > 0.01f ||
                Mathf.Abs(startAngleDeg - newStartDeg) > 0.05f ||
                Mathf.Abs(endAngleDeg - newEndDeg) > 0.05f ||
                segments != newSegments ||
                invertFillDirection != invert;

            if (!dirty) return;
            radius = newRadius;
            thickness = Mathf.Max(0.5f, newThickness);
            startAngleDeg = newStartDeg;
            endAngleDeg = newEndDeg;
            segments = Mathf.Clamp(newSegments, 6, 72);
            invertFillDirection = invert;
            SetVerticesDirty();
        }

        public void SetFill(float value01)
        {
            float clamped = Mathf.Clamp01(value01);
            if (Mathf.Abs(fill01 - clamped) <= 0.001f) return;
            fill01 = clamped;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (fill01 <= 0.001f || radius <= 0.5f || thickness <= 0.1f) return;

            float totalSpan = endAngleDeg - startAngleDeg;
            if (Mathf.Abs(totalSpan) <= 0.01f) return;

            float activeStart = invertFillDirection ? endAngleDeg : startAngleDeg;
            float activeEnd = invertFillDirection
                ? endAngleDeg - totalSpan * fill01
                : startAngleDeg + totalSpan * fill01;
            if (activeEnd < activeStart)
            {
                float tmp = activeStart;
                activeStart = activeEnd;
                activeEnd = tmp;
            }

            int segCount = Mathf.Max(3, Mathf.RoundToInt(segments * fill01));
            float innerR = Mathf.Max(0.5f, radius - thickness * 0.5f);
            float outerR = radius + thickness * 0.5f;
            const float feather = 0.85f;
            Color32 solid = color;
            Color32 clear = new Color32(solid.r, solid.g, solid.b, 0);

            float innerFeatherR = Mathf.Max(0f, innerR - feather);
            float outerFeatherR = outerR + feather;

            for (int i = 0; i <= segCount; i++)
            {
                float t = (float)i / segCount;
                float rad = Mathf.Lerp(activeStart, activeEnd, t) * Mathf.Deg2Rad;
                float cx = Mathf.Cos(rad);
                float sy = Mathf.Sin(rad);

                // 4 vertices per ring sample: inner-AA, inner-solid, outer-solid, outer-AA
                vh.AddVert(new Vector3(cx * innerFeatherR, sy * innerFeatherR, 0f), clear, Vector2.zero);
                vh.AddVert(new Vector3(cx * innerR, sy * innerR, 0f), solid, Vector2.zero);
                vh.AddVert(new Vector3(cx * outerR, sy * outerR, 0f), solid, Vector2.zero);
                vh.AddVert(new Vector3(cx * outerFeatherR, sy * outerFeatherR, 0f), clear, Vector2.zero);
            }

            for (int i = 0; i < segCount; i++)
            {
                int b = i * 4;
                int n = b + 4;
                // Inner feather band
                vh.AddTriangle(b + 0, b + 1, n + 1);
                vh.AddTriangle(b + 0, n + 1, n + 0);
                // Core solid band
                vh.AddTriangle(b + 1, b + 2, n + 2);
                vh.AddTriangle(b + 1, n + 2, n + 1);
                // Outer feather band
                vh.AddTriangle(b + 2, b + 3, n + 3);
                vh.AddTriangle(b + 2, n + 3, n + 2);
            }
        }
    }
}
