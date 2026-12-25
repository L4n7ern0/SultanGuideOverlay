using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SultanGuideOverlay
{
    internal static class OverlayTheme
    {
        // Sultan's Game authentic warm parchment, umber & antique gold palette (matching FateShopOrganizer)
        public static readonly Color WindowBgTint = Color.white; // baked into chamfered plaque sprite
        public static readonly Color PanelDark = new(0.105f, 0.082f, 0.062f, 0.96f);
        public static readonly Color PanelSubtle = new(0.135f, 0.105f, 0.078f, 0.95f);
        public static readonly Color CanvasBg = new(0.082f, 0.064f, 0.048f, 0.96f);
        public static readonly Color InputBg = new(0.070f, 0.054f, 0.040f, 0.98f);

        public static readonly Color RowIdleBg = new(0.135f, 0.105f, 0.078f, 0.85f);
        public static readonly Color RowHoverBg = new(0.210f, 0.162f, 0.108f, 0.94f);
        public static readonly Color RowSelectedBg = new(0.365f, 0.275f, 0.135f, 0.95f);

        public static readonly Color TabActiveBg = new(0.355f, 0.268f, 0.135f, 0.96f);
        public static readonly Color TabIdleBg = new(0.125f, 0.096f, 0.070f, 0.94f);

        public static readonly Color GoldRim = new(0.76f, 0.63f, 0.39f, 0.94f);
        public static readonly Color GoldBright = new(0.95f, 0.84f, 0.56f, 1.0f);
        public static readonly Color GoldMuted = new(0.58f, 0.47f, 0.28f, 0.72f);
        public static readonly Color HairlineDivider = new(0.58f, 0.47f, 0.28f, 0.36f);

        public static readonly Color TextParchment = new(0.90f, 0.85f, 0.75f, 1.0f);
        public static readonly Color TextMuted = new(0.68f, 0.61f, 0.49f, 1.0f);
        public static readonly Color TextGold = new(0.95f, 0.84f, 0.56f, 1.0f);

        // Restrained mineral & parchment semantic accents (never garish neon)
        public static readonly Color AccentRiteLine = new(0.32f, 0.62f, 0.56f, 0.92f);
        public static readonly Color AccentRiteText = new(0.58f, 0.84f, 0.78f, 1.0f);

        public static readonly Color AccentEventLine = new(0.74f, 0.54f, 0.25f, 0.92f);
        public static readonly Color AccentEventText = new(0.92f, 0.76f, 0.45f, 1.0f);

        public static readonly Color AccentOverLine = new(0.74f, 0.28f, 0.32f, 0.92f);
        public static readonly Color AccentOverText = new(0.92f, 0.58f, 0.60f, 1.0f);

        public static readonly Color AccentPrereqLine = new(0.58f, 0.44f, 0.72f, 0.90f);
        public static readonly Color AccentPrereqText = new(0.80f, 0.70f, 0.90f, 1.0f);

        public static readonly Color AccentCharLine = new(0.78f, 0.65f, 0.39f, 0.94f);
        public static readonly Color AccentCharText = new(0.95f, 0.84f, 0.56f, 1.0f);

        private static TMP_FontAsset _cachedFont;
        private static Sprite _ornatePlaqueSprite;
        private static Sprite _hairlineFrameSprite;
        private static Sprite _diamondSprite;
        private static readonly Dictionary<uint, Sprite> _cardFrameCache = new();

        public static TMP_FontAsset ResolveGameFont()
        {
            if (_cachedFont != null) return _cachedFont;

            try
            {
                var allTexts = UnityEngine.Object.FindObjectsOfType<TMP_Text>(true);
                if (allTexts != null)
                {
                    TMP_FontAsset fallback = null;
                    for (int i = 0; i < allTexts.Length; i++)
                    {
                        var t = allTexts[i];
                        if (t == null || t.font == null) continue;
                        if (fallback == null) fallback = t.font;

                        string fname = t.font.name ?? string.Empty;
                        if (!fname.Contains("LiberationSans"))
                        {
                            _cachedFont = t.font;
                            return _cachedFont;
                        }
                    }
                    if (fallback != null)
                    {
                        _cachedFont = fallback;
                        return _cachedFont;
                    }
                }
            }
            catch
            {
                // Ignore early boot scan errors
            }

            return TMP_Settings.defaultFontAsset;
        }

        public static Color GetNodeBorderColor(string nodeType) => nodeType switch
        {
            "rite" => AccentRiteLine,
            "event" => AccentEventLine,
            "over" => AccentOverLine,
            _ => GoldRim
        };

        public static Color GetNodeTextColor(string nodeType) => nodeType switch
        {
            "rite" => AccentRiteText,
            "event" => AccentEventText,
            "over" => AccentOverText,
            _ => TextGold
        };

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static float ChamferRectSdf(float px, float py, float halfW, float halfH, float chamfer)
        {
            float ax = Mathf.Abs(px) - halfW;
            float ay = Mathf.Abs(py) - halfH;
            float boxD = Mathf.Max(ax, ay);
            float diagD = ((Mathf.Abs(px) - (halfW - chamfer)) + (Mathf.Abs(py) - (halfH - chamfer))) * 0.70710678f;
            return Mathf.Max(boxD, diagD);
        }

        private static Color BlendOver(Color dst, Color src)
        {
            float outA = src.a + dst.a * (1f - src.a);
            if (outA <= 0.0001f) return new Color(0f, 0f, 0f, 0f);
            float r = (src.r * src.a + dst.r * dst.a * (1f - src.a)) / outA;
            float g = (src.g * src.a + dst.g * dst.a * (1f - src.a)) / outA;
            float b = (src.b * src.a + dst.b * dst.a * (1f - src.a)) / outA;
            return new Color(r, g, b, outA);
        }

        /// <summary>
        /// Sultan's Game ornate chamfered antique-gold double-rim plaque (matching FateShopOrganizer).
        /// </summary>
        public static Sprite GetOrCreateOrnatePlaqueSprite()
        {
            if (_ornatePlaqueSprite != null) return _ornatePlaqueSprite;

            const int size = 96;
            const float half = (size - 1) * 0.5f;
            const float margin = 4.0f;
            const float halfBox = half - margin;
            const float chamfer = 9.0f;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            Color fillTop = new(0.112f, 0.084f, 0.058f, 0.99f);
            Color fillBot = new(0.072f, 0.052f, 0.036f, 0.995f);
            Color goldTop = new(0.78f, 0.66f, 0.41f, 0.96f);
            Color goldBot = new(0.50f, 0.40f, 0.23f, 0.94f);
            Color grooveCol = new(0.08f, 0.058f, 0.038f, 0.96f);
            Color innerHairline = new(0.60f, 0.49f, 0.29f, 0.54f);
            Color cornerStudCol = new(0.84f, 0.72f, 0.46f, 0.90f);

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                float py = y - half;
                Color fillBase = Color.Lerp(fillBot, fillTop, v);
                Color rimBase = Color.Lerp(goldBot, goldTop, v);

                for (int x = 0; x < size; x++)
                {
                    float px = x - half;
                    float d = ChamferRectSdf(px, py, halfBox, halfBox, chamfer);
                    Color col = new(0f, 0f, 0f, 0f);

                    if (d > -0.5f && d < 4.0f)
                    {
                        float shadowA = (1f - SmoothStep(0f, 3.8f, d)) * 0.58f;
                        col = new Color(0.02f, 0.015f, 0.01f, shadowA);
                    }

                    if (d < 0.8f)
                    {
                        float insideMask = 1f - SmoothStep(-0.7f, 0.6f, d);
                        float edgeDarken = SmoothStep(-14f, -4.5f, d) * 0.18f;
                        Color inner = new(
                            fillBase.r * (1f - edgeDarken),
                            fillBase.g * (1f - edgeDarken),
                            fillBase.b * (1f - edgeDarken),
                            fillBase.a);

                        float innerLine = 1f - SmoothStep(0.0f, 0.85f, Mathf.Abs(d + 4.9f));
                        if (innerLine > 0.001f)
                        {
                            inner = BlendOver(inner, new Color(innerHairline.r, innerHairline.g, innerHairline.b, innerHairline.a * innerLine));
                        }

                        float grooveMask = SmoothStep(-4.3f, -3.5f, d) * (1f - SmoothStep(-2.5f, -1.8f, d));
                        if (grooveMask > 0.001f)
                        {
                            inner = Color.Lerp(inner, grooveCol, grooveMask * 0.85f);
                        }

                        float rimMask = SmoothStep(-2.4f, -1.6f, d);
                        if (rimMask > 0.001f)
                        {
                            float topGlint = (py > 0f) ? SmoothStep(-1.4f, -0.3f, d) * 0.16f : 0f;
                            Color rim = new(
                                Mathf.Clamp01(rimBase.r + topGlint),
                                Mathf.Clamp01(rimBase.g + topGlint * 0.9f),
                                Mathf.Clamp01(rimBase.b + topGlint * 0.6f),
                                rimBase.a);
                            inner = Color.Lerp(inner, rim, rimMask);
                        }

                        float studOffset = halfBox - chamfer - 2.6f;
                        float sdx = Mathf.Abs(Mathf.Abs(px) - studOffset);
                        float sdy = Mathf.Abs(Mathf.Abs(py) - studOffset);
                        float studD = (sdx + sdy) - 2.2f;
                        if (studD < 0.8f && d < -3.2f)
                        {
                            float studA = (1f - SmoothStep(-0.6f, 0.7f, studD)) * cornerStudCol.a;
                            inner = BlendOver(inner, new Color(cornerStudCol.r, cornerStudCol.g, cornerStudCol.b, studA));
                        }

                        inner.a *= insideMask;
                        col = BlendOver(col, inner);
                    }

                    tex.SetPixel(x, y, col);
                }
            }

            tex.Apply(false, true);
            _ornatePlaqueSprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                new Vector4(24f, 24f, 24f, 24f));
            return _ornatePlaqueSprite;
        }

        /// <summary>
        /// Crisp 1px antique-gold hairline framed dark box (matching the dropdown & button frame in vanilla UI).
        /// </summary>
        public static Sprite GetOrCreateHairlineFrameSprite()
        {
            if (_hairlineFrameSprite != null) return _hairlineFrameSprite;
            _hairlineFrameSprite = BuildHairlineBoxSprite(
                fillTop: new Color(0.145f, 0.112f, 0.080f, 0.96f),
                fillBot: new Color(0.105f, 0.080f, 0.056f, 0.97f),
                borderCol: GoldRim,
                leftBarCol: null
            );
            return _hairlineFrameSprite;
        }

        /// <summary>
        /// Mindmap node card sprite with crisp gold hairline + subtle 3px semantic left accent bar.
        /// </summary>
        public static Sprite GetOrCreateNodeCardSprite(Color borderCol, Color leftBarCol, bool highlighted)
        {
            uint key = ((uint)(borderCol.r * 255) << 24)
                     ^ ((uint)(borderCol.g * 255) << 16)
                     ^ ((uint)(leftBarCol.r * 255) << 8)
                     ^ ((uint)(leftBarCol.b * 255))
                     ^ (highlighted ? 0x1u : 0x0u);

            if (_cardFrameCache.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            Color fillTop = highlighted ? new Color(0.22f, 0.17f, 0.10f, 0.98f) : new Color(0.145f, 0.114f, 0.084f, 0.96f);
            Color fillBot = highlighted ? new Color(0.15f, 0.115f, 0.072f, 0.98f) : new Color(0.108f, 0.084f, 0.062f, 0.97f);

            var sprite = BuildHairlineBoxSprite(fillTop, fillBot, borderCol, leftBarCol);
            _cardFrameCache[key] = sprite;
            return sprite;
        }

        private static Sprite BuildHairlineBoxSprite(Color fillTop, Color fillBot, Color borderCol, Color? leftBarCol)
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                Color fill = Color.Lerp(fillBot, fillTop, v);
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = x == 0 || y == 0 || x == size - 1 || y == size - 1;
                    Color c;
                    if (isBorder)
                    {
                        c = borderCol;
                    }
                    else if (leftBarCol.HasValue && x >= 1 && x <= 3)
                    {
                        c = leftBarCol.Value;
                    }
                    else
                    {
                        c = fill;
                    }
                    tex.SetPixel(x, y, c);
                }
            }

            tex.Apply(false, true);
            return Sprite.Create(
                tex,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                new Vector4(6f, 4f, 4f, 4f));
        }

        /// <summary>
        /// Golden diamond indicator sprite (matching the active ◆ marker in FateShopOrganizer).
        /// </summary>
        public static Sprite GetOrCreateDiamondSprite()
        {
            if (_diamondSprite != null) return _diamondSprite;

            const int size = 24;
            const float c = (size - 1) * 0.5f;
            const float radius = 8.5f;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Abs(x - c) + Mathf.Abs(y - c) - radius;
                    if (d < 1.0f)
                    {
                        float a = 1f - SmoothStep(-0.6f, 0.9f, d);
                        float sheen = Mathf.Clamp01((y - c) / radius) * 0.14f;
                        tex.SetPixel(x, y, new Color(
                            Mathf.Clamp01(GoldBright.r + sheen),
                            Mathf.Clamp01(GoldBright.g + sheen * 0.8f),
                            Mathf.Clamp01(GoldBright.b + sheen * 0.5f),
                            a));
                    }
                    else
                    {
                        tex.SetPixel(x, y, new Color(0f, 0f, 0f, 0f));
                    }
                }
            }

            tex.Apply(false, true);
            _diamondSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            return _diamondSprite;
        }

        /// <summary>
        /// 将游戏原生 TMP 静态字库中缺失的 Unicode 符号（如 ≥、≤、≠、→、〔〕、罗马数字等）
        /// 统一替换为字库必然包含的清晰字符，避免渲染出缺字方块（□）。
        /// </summary>
        public static string SanitizeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;

            // Fast-path: check if any replaceable symbol exists before allocating
            bool needsReplace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '\u2022')
                {
                    if (c == '\u2265' || c == '\u2264' || c == '\u2260' || c == '\u2248' ||
                        c == '\u2192' || c == '\u2190' || c == '\u21D2' || c == '\u2212' ||
                        c == '\u2022' || c == '\u25A0' || c == '\u3014' || c == '\u3015' ||
                        c == '\u2642' || c == '\u2640' ||
                        (c >= '\u2160' && c <= '\u216B'))
                    {
                        needsReplace = true;
                        break;
                    }
                }
            }

            if (!needsReplace) return text;

            var sb = new System.Text.StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '\u2265': sb.Append(">="); break;       // ≥
                    case '\u2264': sb.Append("<="); break;       // ≤
                    case '\u2260': sb.Append("!="); break;       // ≠
                    case '\u2248': sb.Append("~="); break;       // ≈
                    case '\u2192': sb.Append("->"); break;       // →
                    case '\u2190': sb.Append("<-"); break;       // ←
                    case '\u21D2': sb.Append("=>"); break;       // ⇒
                    case '\u2212': sb.Append('-'); break;        // −
                    case '\u2022': sb.Append('·'); break;        // •
                    case '\u25A0': sb.Append('◆'); break;       // ■
                    case '\u3014': sb.Append('['); break;        // 〔
                    case '\u3015': sb.Append(']'); break;        // 〕
                    case '\u2642': sb.Append("(男)"); break;     // ♂
                    case '\u2640': sb.Append("(女)"); break;     // ♀
                    case '\u2160': sb.Append("I"); break;        // Ⅰ
                    case '\u2161': sb.Append("II"); break;       // Ⅱ
                    case '\u2162': sb.Append("III"); break;      // Ⅲ
                    case '\u2163': sb.Append("IV"); break;       // Ⅳ
                    case '\u2164': sb.Append("V"); break;        // Ⅴ
                    case '\u2165': sb.Append("VI"); break;       // Ⅵ
                    case '\u2166': sb.Append("VII"); break;      // Ⅶ
                    case '\u2167': sb.Append("VIII"); break;     // Ⅷ
                    case '\u2168': sb.Append("IX"); break;       // Ⅸ
                    case '\u2169': sb.Append("X"); break;        // Ⅹ
                    case '\u216A': sb.Append("XI"); break;       // Ⅺ
                    case '\u216B': sb.Append("XII"); break;      // Ⅻ
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        public static void AddDivider(Transform parent, string name = "GoldDivider")
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = HairlineDivider;
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 1f;
            le.minHeight = 1f;
            le.flexibleHeight = 0f;
        }
    }
}
