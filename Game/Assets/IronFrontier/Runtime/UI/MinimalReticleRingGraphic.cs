using UnityEngine;
using UnityEngine.UI;

namespace IronFrontier.UI
{
    /// <summary>
    /// Resolution-independent procedural reticle ring graphic for TacticalAimHud's MinimalDynamic style.
    /// Renders an original, compact vector indicator with zero external assets and zero steady-state GC:
    ///   - 36-48 evenly spaced individual illuminated circular dots (default 40, starting at 12 o'clock clockwise).
    ///   - Contrasting solid muted orange/red arc covering the remaining reload portion during reload.
    ///   - Four distinct white internal crosshair marks (N/E/S/W) with subtle dark outlines.
    ///   - Smooth anti-aliased edges and subtle dark outlines behind every element.
    /// Rebuilds vertices only when progress, colors, dot count, or flags change past epsilon.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MinimalReticleRingGraphic : Graphic
    {
        public const int MinDotCount = 36;
        public const int MaxDotCount = 48;
        public const int DefaultDotCount = 40;

        public static readonly Color DefaultRemainingArcColor = new Color(0.86f, 0.34f, 0.20f, 0.92f);
        private static readonly Color OutlineColor = new Color(0.02f, 0.03f, 0.04f, 0.68f);
        private static readonly Color InnerMarkColor = new Color(0.97f, 0.98f, 1.00f, 0.95f);

        private const int DotSides = 10;
        private const float RingRadiusDefault = 24.5f;
        private const float DotRadiusDefault = 1.40f;
        private const float DotOutlinePad = 0.85f;
        private const float ArcHalfWidth = 1.35f;
        private const float ArcFeather = 0.70f;
        private const float TickInnerOffset = 11.2f;
        private const float TickOuterOffset = 4.8f;
        private const float TickHalfWidth = 0.85f;
        private const float TickOutlinePad = 0.75f;

        [SerializeField] private float ringRadius = RingRadiusDefault;
        [SerializeField] private float dotRadius = DotRadiusDefault;
        [SerializeField] [Range(MinDotCount, MaxDotCount)] private int dotCount = DefaultDotCount;
        [SerializeField] [Range(0f, 1f)] private float progress01 = 1f;
        [SerializeField] private bool showRemainingArc;
        [SerializeField] private bool showInnerTicks = true;
        [SerializeField] private Color dotColor = new Color(0.38f, 0.86f, 0.48f, 0.92f);
        [SerializeField] private Color remainingArcColor = DefaultRemainingArcColor;

        public int DotCount => dotCount;
        public float RingRadius => ringRadius;
        public float Progress01 => progress01;
        public bool ShowRemainingArc => showRemainingArc;
        public bool ShowInnerTicks => showInnerTicks;
        public Color DotColor => dotColor;
        public Color RemainingArcColor => remainingArcColor;

        /// <summary>
        /// Pure dot-count partitioning helper shared with EditMode tests.
        /// Maps progress01 in [0..1] across dotCount evenly spaced dots starting at 12 o'clock clockwise.
        /// Returns fully illuminated dots, partial frontier dot alpha [0..1], and whether a remaining arc spans [progress01..1].
        /// </summary>
        public static void EvaluateReloadSegments(
            float rawProgress01,
            int totalDots,
            bool isReloading,
            out int fullLitDots,
            out float frontierDotAlpha,
            out float remainingSpan01)
        {
            int clampedDots = Mathf.Clamp(totalDots, MinDotCount, MaxDotCount);
            if (!isReloading)
            {
                fullLitDots = clampedDots;
                frontierDotAlpha = 0f;
                remainingSpan01 = 0f;
                return;
            }

            float p = Mathf.Clamp01(rawProgress01);
            float scaled = p * clampedDots;
            fullLitDots = Mathf.Clamp(Mathf.FloorToInt(scaled), 0, clampedDots);
            frontierDotAlpha = fullLitDots < clampedDots ? Mathf.Clamp01(scaled - fullLitDots) : 0f;
            remainingSpan01 = Mathf.Clamp01(1f - p);
        }

        public void SetGeometry(float newRadius, float newDotRadius, int newDotCount)
        {
            int clampedDots = Mathf.Clamp(newDotCount, MinDotCount, MaxDotCount);
            float clampedR = Mathf.Max(8f, newRadius);
            float clampedDot = Mathf.Max(0.6f, newDotRadius);
            if (Mathf.Abs(ringRadius - clampedR) <= 0.01f &&
                Mathf.Abs(dotRadius - clampedDot) <= 0.01f &&
                dotCount == clampedDots)
            {
                return;
            }
            ringRadius = clampedR;
            dotRadius = clampedDot;
            dotCount = clampedDots;
            SetVerticesDirty();
        }

        public void SetState(float newProgress01, Color newDotColor, Color newRemainingArcColor, bool newShowRemainingArc, bool newShowInnerTicks = true)
        {
            float clampedP = Mathf.Clamp01(newProgress01);
            bool dirty =
                Mathf.Abs(progress01 - clampedP) > 0.0005f ||
                showRemainingArc != newShowRemainingArc ||
                showInnerTicks != newShowInnerTicks ||
                !ColorsClose(dotColor, newDotColor) ||
                !ColorsClose(remainingArcColor, newRemainingArcColor);

            if (!dirty) return;
            progress01 = clampedP;
            dotColor = newDotColor;
            remainingArcColor = newRemainingArcColor;
            showRemainingArc = newShowRemainingArc;
            showInnerTicks = newShowInnerTicks;
            SetVerticesDirty();
        }

        private static bool ColorsClose(in Color a, in Color b)
        {
            return Mathf.Abs(a.r - b.r) <= 0.003f &&
                   Mathf.Abs(a.g - b.g) <= 0.003f &&
                   Mathf.Abs(a.b - b.b) <= 0.003f &&
                   Mathf.Abs(a.a - b.a) <= 0.003f;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (ringRadius <= 2f) return;

            int count = Mathf.Clamp(dotCount, MinDotCount, MaxDotCount);
            EvaluateReloadSegments(progress01, count, showRemainingArc, out int fullLitDots, out float frontierAlpha, out float remSpan01);

            Color32 outlineCol = OutlineColor;
            Color32 arcCol = remainingArcColor;
            Color32 arcClear = new Color32(arcCol.r, arcCol.g, arcCol.b, 0);
            Color32 outlineClear = new Color32(outlineCol.r, outlineCol.g, outlineCol.b, 0);
            Color32 baseDotCol = dotColor;

            // 1. Contrasting solid remaining arc (from current progress clockwise to 12 o'clock).
            //    Animation assumption: starts at 12 o'clock (+90 deg) and sweeps clockwise as reload progresses.
            if (showRemainingArc && remSpan01 > 0.005f)
            {
                float startDeg = 90f - progress01 * 360f;
                float endDeg = -270f; // 12 o'clock after one full clockwise revolution
                int arcSegs = Mathf.Max(4, Mathf.RoundToInt(48f * remSpan01));

                // Dark backing feather for high legibility against bright sky/terrain
                AddArcStrip(vh, ringRadius, ArcHalfWidth + 0.85f, ArcFeather, startDeg, endDeg, arcSegs, outlineCol, outlineClear);
                // Solid contrasting muted orange/red remaining arc
                AddArcStrip(vh, ringRadius, ArcHalfWidth, ArcFeather, startDeg, endDeg, arcSegs, arcCol, arcClear);
            }

            // 2. Individual evenly spaced illuminated dots around the completed/ready arc.
            float stepRad = (Mathf.PI * 2f) / count;
            float outlineR = dotRadius + DotOutlinePad;
            for (int i = 0; i < count; i++)
            {
                float dotAlphaScale;
                if (i < fullLitDots)
                {
                    dotAlphaScale = 1f;
                }
                else if (i == fullLitDots && frontierAlpha > 0.05f && showRemainingArc)
                {
                    dotAlphaScale = frontierAlpha;
                }
                else
                {
                    continue;
                }

                float angle = Mathf.PI * 0.5f - (i + 0.5f) * stepRad;
                float cx = Mathf.Cos(angle) * ringRadius;
                float cy = Mathf.Sin(angle) * ringRadius;

                Color32 oCol = outlineCol;
                oCol.a = (byte)Mathf.RoundToInt(outlineCol.a * dotAlphaScale);
                AddDisk(vh, cx, cy, outlineR, oCol, DotSides);

                Color32 dCol = baseDotCol;
                dCol.a = (byte)Mathf.RoundToInt(baseDotCol.a * dotAlphaScale);
                AddDisk(vh, cx, cy, dotRadius, dCol, DotSides);
            }

            // 3. Four distinct white internal crosshair marks (N, E, S, W) with subtle dark outlines.
            if (showInnerTicks)
            {
                float innerR = Mathf.Max(2f, ringRadius - TickInnerOffset);
                float outerR = Mathf.Max(innerR + 2f, ringRadius - TickOuterOffset);
                Color32 tickCol = InnerMarkColor;
                for (int k = 0; k < 4; k++)
                {
                    float rad = (90f - k * 90f) * Mathf.Deg2Rad;
                    float dirX = Mathf.Cos(rad);
                    float dirY = Mathf.Sin(rad);
                    float perpX = -dirY;
                    float perpY = dirX;

                    AddAlignedRect(vh, dirX, dirY, perpX, perpY, innerR - TickOutlinePad, outerR + TickOutlinePad, TickHalfWidth + TickOutlinePad, outlineCol);
                    AddAlignedRect(vh, dirX, dirY, perpX, perpY, innerR, outerR, TickHalfWidth, tickCol);
                }
            }
        }

        private static void AddDisk(VertexHelper vh, float cx, float cy, float radius, Color32 col, int sides)
        {
            int centerIdx = vh.currentVertCount;
            vh.AddVert(new Vector3(cx, cy, 0f), col, Vector2.zero);
            float step = (Mathf.PI * 2f) / sides;
            for (int i = 0; i < sides; i++)
            {
                float a = i * step;
                vh.AddVert(new Vector3(cx + Mathf.Cos(a) * radius, cy + Mathf.Sin(a) * radius, 0f), col, Vector2.zero);
            }
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                vh.AddTriangle(centerIdx, centerIdx + 1 + next, centerIdx + 1 + i);
            }
        }

        private static void AddArcStrip(
            VertexHelper vh,
            float radius,
            float halfWidth,
            float feather,
            float startDeg,
            float endDeg,
            int segs,
            Color32 solid,
            Color32 clear)
        {
            int baseVert = vh.currentVertCount;
            float innerR = Mathf.Max(0.5f, radius - halfWidth);
            float outerR = radius + halfWidth;
            float innerFR = Mathf.Max(0f, innerR - feather);
            float outerFR = outerR + feather;

            for (int i = 0; i <= segs; i++)
            {
                float t = (float)i / segs;
                float rad = Mathf.Lerp(startDeg, endDeg, t) * Mathf.Deg2Rad;
                float cx = Mathf.Cos(rad);
                float sy = Mathf.Sin(rad);
                vh.AddVert(new Vector3(cx * innerFR, sy * innerFR, 0f), clear, Vector2.zero);
                vh.AddVert(new Vector3(cx * innerR, sy * innerR, 0f), solid, Vector2.zero);
                vh.AddVert(new Vector3(cx * outerR, sy * outerR, 0f), solid, Vector2.zero);
                vh.AddVert(new Vector3(cx * outerFR, sy * outerFR, 0f), clear, Vector2.zero);
            }

            for (int i = 0; i < segs; i++)
            {
                int b = baseVert + i * 4;
                int n = b + 4;
                vh.AddTriangle(b + 0, b + 1, n + 1);
                vh.AddTriangle(b + 0, n + 1, n + 0);
                vh.AddTriangle(b + 1, b + 2, n + 2);
                vh.AddTriangle(b + 1, n + 2, n + 1);
                vh.AddTriangle(b + 2, b + 3, n + 3);
                vh.AddTriangle(b + 2, n + 3, n + 2);
            }
        }

        private static void AddAlignedRect(
            VertexHelper vh,
            float dirX,
            float dirY,
            float perpX,
            float perpY,
            float startR,
            float endR,
            float halfW,
            Color32 col)
        {
            int b = vh.currentVertCount;
            vh.AddVert(new Vector3(dirX * startR - perpX * halfW, dirY * startR - perpY * halfW, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(dirX * endR - perpX * halfW, dirY * endR - perpY * halfW, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(dirX * endR + perpX * halfW, dirY * endR + perpY * halfW, 0f), col, Vector2.zero);
            vh.AddVert(new Vector3(dirX * startR + perpX * halfW, dirY * startR + perpY * halfW, 0f), col, Vector2.zero);
            vh.AddTriangle(b + 0, b + 1, b + 2);
            vh.AddTriangle(b + 0, b + 2, b + 3);
        }
    }
}
