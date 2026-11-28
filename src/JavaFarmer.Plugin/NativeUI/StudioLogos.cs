// Procedural High-DPI Anti-Aliased Studio Logo Generator for JavaFarmer.Plugin
// Renders unmistakable Visual Studio Code, RStudio, and Beekeeper Studio logos as crisp
// 128x128 RGBA Texture2D/Sprite assets with zero external image dependencies.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace JavaFarmer.Plugin.NativeUI
{
    public static class StudioLogos
    {
        private const int DefaultSize = 128;

        private static readonly Dictionary<StudioScreenKind, Sprite> spriteCache =
            new Dictionary<StudioScreenKind, Sprite>();
        private static readonly Dictionary<StudioScreenKind, Texture2D> textureCache =
            new Dictionary<StudioScreenKind, Texture2D>();

        public static Sprite GetSprite(StudioScreenKind kind)
        {
            if (kind == StudioScreenKind.None) return null;
            if (spriteCache.TryGetValue(kind, out var existing) && existing != null)
                return existing;

            byte[] rgba = RenderLogoRgba32(kind, DefaultSize);
            var tex = new Texture2D(DefaultSize, DefaultSize, TextureFormat.RGBA32, false);
            tex.name = "JavaFarmer_Logo_" + kind;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.LoadRawTextureData(rgba);
            tex.Apply(false, false);

            var sprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, DefaultSize, DefaultSize),
                new Vector2(0.5f, 0.5f),
                100f);
            sprite.name = "JavaFarmer_Sprite_" + kind;

            textureCache[kind] = tex;
            spriteCache[kind] = sprite;
            return sprite;
        }

        public static void DisposeCache()
        {
            foreach (var s in spriteCache.Values)
            {
                if (s != null) UnityEngine.Object.Destroy(s);
            }
            foreach (var t in textureCache.Values)
            {
                if (t != null) UnityEngine.Object.Destroy(t);
            }
            spriteCache.Clear();
            textureCache.Clear();
        }

        /// <summary>
        /// Pure CPU SDF rasterizer returning bottom-to-top RGBA32 bytes (Unity Texture2D layout).
        /// Fully testable outside Unity's graphics context.
        /// </summary>
        public static byte[] RenderLogoRgba32(StudioScreenKind kind, int size = DefaultSize)
        {
            if (size < 8) size = 8;
            if (size > 512) size = 512;

            byte[] buf = new byte[size * size * 4];
            float inv = 1f / size;
            float aa = 1.35f * inv;

            for (int py = 0; py < size; py++)
            {
                // Unity textures are bottom-to-top; invert v so y=0 is top, y=1 is bottom for intuitive geometry
                float y = 1f - (py + 0.5f) * inv;
                for (int px = 0; px < size; px++)
                {
                    float x = (px + 0.5f) * inv;
                    float r = 0f, g = 0f, b = 0f, a = 0f;

                    switch (kind)
                    {
                        case StudioScreenKind.VSCode:
                            SampleVsCodeLogo(x, y, aa, out r, out g, out b, out a);
                            break;
                        case StudioScreenKind.RStudio:
                            SampleRStudioLogo(x, y, aa, out r, out g, out b, out a);
                            break;
                        case StudioScreenKind.Beekeeper:
                            SampleBeekeeperLogo(x, y, aa, out r, out g, out b, out a);
                            break;
                    }

                    int idx = (py * size + px) * 4;
                    buf[idx + 0] = ToByte(r);
                    buf[idx + 1] = ToByte(g);
                    buf[idx + 2] = ToByte(b);
                    buf[idx + 3] = ToByte(a);
                }
            }

            return buf;
        }

        // ------------------------------------------------------------------ VS Code Blue Ribbon Logo
        private static void SampleVsCodeLogo(float x, float y, float aa, out float r, out float g, out float b, out float a)
        {
            r = g = b = a = 0f;

            // Classic Visual Studio Code ribbon geometry (y=0 top, y=1 bottom):
            // 1. Back lower-left to top-right ribbon (#0065A9)
            float dBack = SdSegment(x, y, 0.17f, 0.67f, 0.77f, 0.16f) - 0.082f;
            // 2. Front top-left to bottom-right ribbon (#007ACC)
            float dMid = SdSegment(x, y, 0.17f, 0.33f, 0.77f, 0.84f) - 0.082f;
            // 3. Bright right vertical spine (#1F9CF0)
            float dSpine = SdSegment(x, y, 0.77f, 0.17f, 0.77f, 0.83f) - 0.098f;
            // 4. Inner right bevel highlight (#38B2FF) along the spine
            float dShine = SdSegment(x, y, 0.80f, 0.21f, 0.80f, 0.79f) - 0.040f;

            // Subtle outer bounding clip so the left tips stay sharp and well-proportioned
            float clipLeft = 0.09f - x;
            dBack = Math.Max(dBack, clipLeft);
            dMid = Math.Max(dMid, clipLeft);

            // Compose back-to-front with smooth anti-aliasing
            BlendOver(ref r, ref g, ref b, ref a, 0.00f, 0.40f, 0.68f, Coverage(dBack, aa));
            BlendOver(ref r, ref g, ref b, ref a, 0.00f, 0.49f, 0.82f, Coverage(dMid, aa));
            BlendOver(ref r, ref g, ref b, ref a, 0.12f, 0.62f, 0.95f, Coverage(dSpine, aa));
            BlendOver(ref r, ref g, ref b, ref a, 0.28f, 0.74f, 1.00f, Coverage(dShine, aa) * 0.45f);
        }

        // ------------------------------------------------------------------ RStudio Sky-Blue Disc + White 'R'
        private static void SampleRStudioLogo(float x, float y, float aa, out float r, out float g, out float b, out float a)
        {
            r = g = b = a = 0f;

            float dx = x - 0.50f;
            float dy = y - 0.50f;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);

            // Outer soft ring (#4E8AC7) + classic RStudio sky-blue circle (#75AADB)
            float dCircle = dist - 0.44f;
            float dInner = dist - 0.405f;
            BlendOver(ref r, ref g, ref b, ref a, 0.30f, 0.54f, 0.78f, Coverage(dCircle, aa));
            BlendOver(ref r, ref g, ref b, ref a, 0.46f, 0.67f, 0.86f, Coverage(dInner, aa));

            // Crisp bold white geometric 'R' centered inside the disc (y=0 top, y=1 bottom)
            float stem = SdSegment(x, y, 0.35f, 0.27f, 0.35f, 0.73f) - 0.044f;
            float topBar = SdSegment(x, y, 0.31f, 0.27f, 0.52f, 0.27f) - 0.036f;
            float midBar = SdSegment(x, y, 0.35f, 0.51f, 0.52f, 0.51f) - 0.035f;

            // Smooth semi-circular right bowl of 'R' centered at (0.52, 0.39), radius 0.12
            float bx = x - 0.52f;
            float by = y - 0.39f;
            float bowlRing = Math.Abs((float)Math.Sqrt(bx * bx + by * by) - 0.12f) - 0.036f;
            float bowl = Math.Max(bowlRing, 0.515f - x);

            // Sweeping diagonal leg of 'R' + clean bottom serifs
            float leg = SdSegment(x, y, 0.48f, 0.51f, 0.67f, 0.73f) - 0.042f;
            float footLeft = SdSegment(x, y, 0.29f, 0.73f, 0.41f, 0.73f) - 0.024f;
            float footRight = SdSegment(x, y, 0.62f, 0.73f, 0.72f, 0.73f) - 0.024f;

            float dR = Min7(stem, topBar, midBar, bowl, leg, footLeft, footRight);
            BlendOver(ref r, ref g, ref b, ref a, 1.00f, 1.00f, 1.00f, Coverage(dR, aa));
        }

        // ------------------------------------------------------------------ Beekeeper Studio Golden Hexagon + Bee
        private static void SampleBeekeeperLogo(float x, float y, float aa, out float r, out float g, out float b, out float a)
        {
            r = g = b = a = 0f;

            // Pointy-top golden hexagon badge (classic Beekeeper Studio amber-gold)
            float dHexOuter = SdHexagon(x - 0.50f, y - 0.50f, 0.41f) - 0.035f;
            float dHexInner = SdHexagon(x - 0.50f, y - 0.50f, 0.37f) - 0.025f;

            // Subtle warm gradient across the hexagon
            float grad = Clamp01((0.95f - y) * 0.9f);
            float hr = 0.94f + 0.05f * grad;
            float hg = 0.60f + 0.22f * grad;
            float hb = 0.09f + 0.12f * grad;

            BlendOver(ref r, ref g, ref b, ref a, 0.18f, 0.14f, 0.08f, Coverage(dHexOuter, aa));
            BlendOver(ref r, ref g, ref b, ref a, hr, hg, hb, Coverage(dHexInner, aa));

            // Light translucent bee wings (left & right ovals angled upward)
            float dWingL = SdRotatedEllipse(x - 0.33f, y - 0.42f, 0.13f, 0.075f, -0.45f);
            float dWingR = SdRotatedEllipse(x - 0.67f, y - 0.42f, 0.13f, 0.075f, 0.45f);
            float dWings = Math.Min(dWingL, dWingR);
            BlendOver(ref r, ref g, ref b, ref a, 1.00f, 0.97f, 0.86f, Coverage(dWings, aa) * 0.92f);

            // Dark bee body (head + oval abdomen + twin antennae + stinger tip)
            float dHead = (float)Math.Sqrt((x - 0.50f) * (x - 0.50f) + (y - 0.33f) * (y - 0.33f)) - 0.085f;
            float dBody = SdRotatedEllipse(x - 0.50f, y - 0.56f, 0.135f, 0.195f, 0f);
            float dAntL = SdSegment(x, y, 0.46f, 0.27f, 0.39f, 0.19f) - 0.018f;
            float dAntR = SdSegment(x, y, 0.54f, 0.27f, 0.61f, 0.19f) - 0.018f;
            float dBee = Math.Min(Math.Min(dHead, dBody), Math.Min(dAntL, dAntR));
            BlendOver(ref r, ref g, ref b, ref a, 0.13f, 0.13f, 0.15f, Coverage(dBee, aa));

            // Two crisp golden stripes clipped inside the bee's abdomen
            float stripe1 = Math.Max(dBody + 0.015f, Math.Abs(y - 0.495f) - 0.028f);
            float stripe2 = Math.Max(dBody + 0.015f, Math.Abs(y - 0.615f) - 0.028f);
            float dStripes = Math.Min(stripe1, stripe2);
            BlendOver(ref r, ref g, ref b, ref a, 0.99f, 0.80f, 0.22f, Coverage(dStripes, aa));
        }

        // ------------------------------------------------------------------ SDF Math Helpers

        private static float SdSegment(float px, float py, float ax, float ay, float bx, float by)
        {
            float pax = px - ax, pay = py - ay;
            float bax = bx - ax, bay = by - ay;
            float denom = bax * bax + bay * bay;
            float h = denom > 1e-6f ? Clamp01((pax * bax + pay * bay) / denom) : 0f;
            float dx = pax - bax * h;
            float dy = pay - bay * h;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static float SdHexagon(float px, float py, float radius)
        {
            // Pointy-top regular hexagon SDF (Inigo Quilez)
            const float kx = -0.866025404f;
            const float ky = 0.5f;
            const float kz = 0.577350269f;
            px = Math.Abs(px);
            py = Math.Abs(py);
            float dot = 2f * Math.Min(kx * px + ky * py, 0f);
            px -= dot * kx;
            py -= dot * ky;
            float clampedX = Math.Max(-kz * radius, Math.Min(kz * radius, px));
            px -= clampedX;
            py -= radius;
            float len = (float)Math.Sqrt(px * px + py * py);
            return py < 0f ? -len : len;
        }

        private static float SdRotatedEllipse(float px, float py, float rx, float ry, float angleRad)
        {
            float c = (float)Math.Cos(angleRad);
            float s = (float)Math.Sin(angleRad);
            float x = px * c - py * s;
            float y = px * s + py * c;
            float nx = x / rx;
            float ny = y / ry;
            float k = (float)Math.Sqrt(nx * nx + ny * ny);
            return (k - 1f) * Math.Min(rx, ry);
        }

        private static float Coverage(float dist, float aa)
        {
            if (dist <= -aa) return 1f;
            if (dist >= aa) return 0f;
            float t = (aa - dist) / (2f * aa);
            return t * t * (3f - 2f * t);
        }

        private static void BlendOver(ref float dstR, ref float dstG, ref float dstB, ref float dstA,
            float srcR, float srcG, float srcB, float srcA)
        {
            if (srcA <= 0.0001f) return;
            float outA = srcA + dstA * (1f - srcA);
            if (outA <= 0.0001f)
            {
                dstR = dstG = dstB = dstA = 0f;
                return;
            }
            dstR = (srcR * srcA + dstR * dstA * (1f - srcA)) / outA;
            dstG = (srcG * srcA + dstG * dstA * (1f - srcA)) / outA;
            dstB = (srcB * srcA + dstB * dstA * (1f - srcA)) / outA;
            dstA = outA;
        }

        private static float Min7(float a, float b, float c, float d, float e, float f, float g)
        {
            float m = Math.Min(a, b);
            m = Math.Min(m, c);
            m = Math.Min(m, d);
            m = Math.Min(m, e);
            m = Math.Min(m, f);
            return Math.Min(m, g);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        private static byte ToByte(float v) => (byte)Math.Round(Clamp01(v) * 255f);
    }
}
