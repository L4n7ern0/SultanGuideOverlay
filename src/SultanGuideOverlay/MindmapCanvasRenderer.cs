using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SultanGuideOverlay
{
    /// <summary>
    /// 交互式游戏内思维导图画布渲染器：
    /// 采用「左侧前置/上游 -> 中央焦点牌 -> 右侧多级后续分支」的飞书风格正交折线（Elbow）布局，
    /// 全部使用原生 UGUI 控件与烫金配色绘制，支持拖拽平移、滚轮缩放与点击节点居中跳转。
    /// </summary>
    internal sealed class MindmapCanvasRenderer
    {
        private readonly RectTransform _stageRt;
        private readonly Func<TMP_FontAsset> _getFont;
        private readonly Action<string> _onSelectNode;
        private readonly Action<string> _onSelectCharacter;

        private const float CardW = 224f;
        private const float CenterCardW = 252f;
        private const float CardH = 74f;
        private const float CenterCardH = 92f;
        private const float SubCardW = 198f;
        private const float SubCardH = 56f;
        private const float ColGap = 86f;
        private const float RowGap = 16f;
        private const float SubRowGap = 10f;
        private const float LineThickness = 2f;

        private sealed class UpstreamItem
        {
            public string FromUid;
            public string Tag;
            public string Detail;
            public bool IsPrereq;
        }

        public MindmapCanvasRenderer(
            RectTransform stageRt,
            Func<TMP_FontAsset> getFont,
            Action<string> onSelectNode,
            Action<string> onSelectCharacter)
        {
            _stageRt = stageRt;
            _getFont = getFont;
            _onSelectNode = onSelectNode;
            _onSelectCharacter = onSelectCharacter;
        }

        public void Clear()
        {
            if (_stageRt == null) return;
            for (int i = _stageRt.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(_stageRt.GetChild(i).gameObject);
            }
        }

        public void RenderEmpty(string title, string subtitle)
        {
            Clear();
            var card = CreatePlaqueCard(
                "EmptyHint",
                Vector2.zero,
                new Vector2(460f, 130f),
                title,
                subtitle,
                OverlayTheme.TextGold,
                OverlayTheme.GoldRim,
                isCenter: true,
                onClick: null);
            _ = card;
        }

        public void RenderNodeGraph(MindmapDatabase db, MindmapNode centerNode, SourceFilterMode filter)
        {
            Clear();
            if (db == null || centerNode == null) return;

            // 1. Collect Upstream items (Prereqs + Incoming edges, deduplicated by FromUid)
            var upstreams = new List<UpstreamItem>();
            var seenUp = new HashSet<string>(StringComparer.Ordinal);

            if (db.PreInMap.TryGetValue(centerNode.Uid, out var preList))
            {
                for (int i = 0; i < preList.Count && upstreams.Count < 10; i++)
                {
                    var p = preList[i];
                    if (string.IsNullOrEmpty(p.From) || p.From == centerNode.Uid) continue;
                    if (!seenUp.Add($"pre:{p.From}:{p.Via}")) continue;
                    if (db.TryGetNode(p.From, out var fn) && !MindmapDatabase.MatchesSource(fn, filter)) continue;

                    string tag = string.IsNullOrEmpty(p.Via) ? MindmapDatabase.TranslateRel(p.Rel) : p.Via;
                    upstreams.Add(new UpstreamItem
                    {
                        FromUid = p.From,
                        Tag = $"前置 · {Truncate(tag, 18)}",
                        Detail = p.Choice,
                        IsPrereq = true
                    });
                }
            }

            if (db.InMap.TryGetValue(centerNode.Uid, out var inList))
            {
                for (int i = 0; i < inList.Count && upstreams.Count < 14; i++)
                {
                    var e = inList[i];
                    if (string.IsNullOrEmpty(e.From) || e.From == centerNode.Uid) continue;
                    if (!seenUp.Add($"in:{e.From}:{e.Choice}")) continue;
                    if (db.TryGetNode(e.From, out var fn) && !MindmapDatabase.MatchesSource(fn, filter)) continue;

                    string tag = MindmapDatabase.TranslateRel(e.Rel);
                    if (!string.IsNullOrEmpty(e.Choice)) tag += $" · {Truncate(e.Choice, 14)}";
                    upstreams.Add(new UpstreamItem
                    {
                        FromUid = e.From,
                        Tag = tag,
                        Detail = e.Condition,
                        IsPrereq = false
                    });
                }
            }

            // 2. Collect Downstream Depth-1 edges & Depth-2 children
            var outEdges = new List<MindmapEdge>();
            if (db.OutMap.TryGetValue(centerNode.Uid, out var rawOut))
            {
                var seenOut = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rawOut.Count && outEdges.Count < 14; i++)
                {
                    var e = rawOut[i];
                    if (string.IsNullOrEmpty(e.To) || e.To == centerNode.Uid) continue;
                    if (!seenOut.Add($"{e.To}:{e.Choice}")) continue;
                    if (db.TryGetNode(e.To, out var tn) && !MindmapDatabase.MatchesSource(tn, filter)) continue;
                    outEdges.Add(e);
                }
            }

            var depth2Map = new Dictionary<int, List<MindmapEdge>>();
            for (int i = 0; i < outEdges.Count; i++)
            {
                string d1Uid = outEdges[i].To;
                if (db.OutMap.TryGetValue(d1Uid, out var rawD2) && rawD2.Count > 0)
                {
                    var list = new List<MindmapEdge>();
                    var seenD2 = new HashSet<string>(StringComparer.Ordinal);
                    for (int j = 0; j < rawD2.Count && list.Count < 4; j++)
                    {
                        var e2 = rawD2[j];
                        if (string.IsNullOrEmpty(e2.To) || e2.To == centerNode.Uid || e2.To == d1Uid) continue;
                        if (!seenD2.Add(e2.To)) continue;
                        if (db.TryGetNode(e2.To, out var tn2) && !MindmapDatabase.MatchesSource(tn2, filter)) continue;
                        list.Add(e2);
                    }
                    if (list.Count > 0) depth2Map[i] = list;
                }
            }

            // 3. Create layer containers (Lines behind Nodes)
            var linesLayer = CreateLayer("LinesLayer");
            var nodesLayer = CreateLayer("NodesLayer");

            // 4. Center Focus Node Plaque at (0, 0)
            string centerTitle = $"[{centerNode.TypeLabel}] {centerNode.Name}";
            string centerSub = $"{centerNode.Uid} · {centerNode.PrimaryCharacter} · {centerNode.SourceLabel}";
            if (centerNode.Tips.Count > 0)
            {
                centerSub += $"\n{Truncate(centerNode.Tips[0], 28)}";
            }
            CreatePlaqueCard(
                "CenterNode",
                Vector2.zero,
                new Vector2(CenterCardW, CenterCardH),
                centerTitle,
                centerSub,
                OverlayTheme.TextGold,
                OverlayTheme.GetNodeBorderColor(centerNode.Type),
                isCenter: true,
                onClick: null,
                parentOverride: nodesLayer);

            // 5. Render Upstream Column (left of center)
            if (upstreams.Count > 0)
            {
                float upX = -(CenterCardW * 0.5f + ColGap + CardW * 0.5f);
                float totalUpH = upstreams.Count * CardH + (upstreams.Count - 1) * RowGap;
                float startY = totalUpH * 0.5f - CardH * 0.5f;
                float busX = -(CenterCardW * 0.5f + ColGap * 0.45f);

                for (int i = 0; i < upstreams.Count; i++)
                {
                    var item = upstreams[i];
                    float y = startY - i * (CardH + RowGap);
                    db.TryGetNode(item.FromUid, out var fn);

                    string title = fn != null ? $"[{fn.TypeLabel}] {Truncate(fn.Name, 15)}" : item.FromUid;
                    string sub = item.Tag;
                    Color lineCol = item.IsPrereq
                        ? OverlayTheme.AccentPrereqLine
                        : (fn != null ? OverlayTheme.GetNodeBorderColor(fn.Type) : OverlayTheme.GoldMuted);
                    Color leftBar = item.IsPrereq
                        ? OverlayTheme.AccentPrereqLine
                        : (fn != null ? OverlayTheme.GetNodeBorderColor(fn.Type) : OverlayTheme.GoldRim);

                    string capturedUid = item.FromUid;
                    CreateNodeCard(
                        nodesLayer,
                        $"Up_{i}",
                        new Vector2(upX, y),
                        new Vector2(CardW, CardH),
                        title,
                        sub,
                        leftBar,
                        () => _onSelectNode?.Invoke(capturedUid));

                    DrawElbowConnector(
                        linesLayer,
                        new Vector2(upX + CardW * 0.5f, y),
                        new Vector2(-CenterCardW * 0.5f, 0f),
                        busX,
                        lineCol);
                }

                AddColumnHeader(nodesLayer, new Vector2(upX, startY + CardH * 0.5f + 22f), $"前置 / 上游 ({upstreams.Count})");
            }

            // 6. Render Downstream Tree (right of center, depth 1 + depth 2)
            if (outEdges.Count > 0)
            {
                float d1X = CenterCardW * 0.5f + ColGap + CardW * 0.5f;
                float d2X = d1X + CardW * 0.5f + ColGap * 0.85f + SubCardW * 0.5f;
                float bus1X = CenterCardW * 0.5f + ColGap * 0.45f;
                float bus2X = d1X + CardW * 0.5f + ColGap * 0.40f;

                // Measure subtree height for each Depth-1 branch so Depth-2 never overlaps
                var blockHeights = new float[outEdges.Count];
                float totalDownH = 0f;
                for (int i = 0; i < outEdges.Count; i++)
                {
                    float h = CardH;
                    if (depth2Map.TryGetValue(i, out var d2List))
                    {
                        float d2H = d2List.Count * SubCardH + (d2List.Count - 1) * SubRowGap;
                        if (d2H > h) h = d2H;
                    }
                    blockHeights[i] = h;
                    totalDownH += h + (i > 0 ? RowGap : 0f);
                }

                float cursorY = totalDownH * 0.5f;
                float topHeaderY = cursorY + 22f;

                for (int i = 0; i < outEdges.Count; i++)
                {
                    var e = outEdges[i];
                    float bh = blockHeights[i];
                    float y = cursorY - bh * 0.5f;
                    cursorY -= bh + RowGap;

                    db.TryGetNode(e.To, out var tn);
                    string title = tn != null ? $"[{tn.TypeLabel}] {Truncate(tn.Name, 15)}" : e.To;
                    string sub = MindmapDatabase.TranslateRel(e.Rel);
                    if (!string.IsNullOrEmpty(e.Choice)) sub += $" · {Truncate(e.Choice, 14)}";
                    else if (!string.IsNullOrEmpty(e.Condition)) sub += $" · {Truncate(e.Condition, 14)}";

                    Color accent = tn != null ? OverlayTheme.GetNodeBorderColor(tn.Type) : OverlayTheme.GoldRim;
                    string capturedUid = e.To;

                    CreateNodeCard(
                        nodesLayer,
                        $"Down1_{i}",
                        new Vector2(d1X, y),
                        new Vector2(CardW, CardH),
                        title,
                        sub,
                        accent,
                        () => _onSelectNode?.Invoke(capturedUid));

                    DrawElbowConnector(
                        linesLayer,
                        new Vector2(CenterCardW * 0.5f, 0f),
                        new Vector2(d1X - CardW * 0.5f, y),
                        bus1X,
                        accent);

                    // Depth-2 sub-branches
                    if (depth2Map.TryGetValue(i, out var d2List))
                    {
                        float d2Total = d2List.Count * SubCardH + (d2List.Count - 1) * SubRowGap;
                        float d2StartY = y + d2Total * 0.5f - SubCardH * 0.5f;

                        for (int j = 0; j < d2List.Count; j++)
                        {
                            var e2 = d2List[j];
                            float y2 = d2StartY - j * (SubCardH + SubRowGap);
                            db.TryGetNode(e2.To, out var tn2);

                            string t2 = tn2 != null ? $"[{tn2.TypeLabel}] {Truncate(tn2.Name, 13)}" : e2.To;
                            string s2 = !string.IsNullOrEmpty(e2.Choice)
                                ? Truncate(e2.Choice, 16)
                                : MindmapDatabase.TranslateRel(e2.Rel);

                            Color accent2 = tn2 != null ? OverlayTheme.GetNodeBorderColor(tn2.Type) : OverlayTheme.GoldMuted;
                            string captured2 = e2.To;

                            CreateNodeCard(
                                nodesLayer,
                                $"Down2_{i}_{j}",
                                new Vector2(d2X, y2),
                                new Vector2(SubCardW, SubCardH),
                                t2,
                                s2,
                                accent2,
                                () => _onSelectNode?.Invoke(captured2));

                            DrawElbowConnector(
                                linesLayer,
                                new Vector2(d1X + CardW * 0.5f, y),
                                new Vector2(d2X - SubCardW * 0.5f, y2),
                                bus2X,
                                accent2);
                        }
                    }
                }

                AddColumnHeader(nodesLayer, new Vector2(d1X, topHeaderY), $"后续分支 ({outEdges.Count})");
            }
        }

        public void RenderCharacterGraph(MindmapDatabase db, MindmapCharacter ch, SourceFilterMode filter)
        {
            Clear();
            if (db == null || ch == null) return;

            var linesLayer = CreateLayer("LinesLayer");
            var nodesLayer = CreateLayer("NodesLayer");

            var rites = new List<MindmapNode>();
            var events = new List<MindmapNode>();
            var endings = new List<MindmapNode>();

            for (int i = 0; i < ch.NodeUids.Count; i++)
            {
                if (!db.TryGetNode(ch.NodeUids[i], out var n)) continue;
                if (!MindmapDatabase.MatchesSource(n, filter)) continue;
                if (n.Type == "rite" && rites.Count < 8) rites.Add(n);
                else if (n.Type == "event" && events.Count < 8) events.Add(n);
                else if (n.Type == "over" && endings.Count < 6) endings.Add(n);
            }

            // Root Character Plaque at left-center (-260, 0)
            Vector2 rootPos = new(-260f, 0f);
            string title = string.IsNullOrEmpty(ch.Title) ? ch.Name : $"{ch.Name} · {ch.Title}";
            string sub = $"仪式 {ch.RiteCount}  ·  事件 {ch.EventCount}  ·  结局 {ch.OverCount}\n点击右侧任意节点展开完整导图";
            CreatePlaqueCard(
                "CharRoot",
                rootPos,
                new Vector2(246f, 92f),
                title,
                sub,
                OverlayTheme.TextGold,
                OverlayTheme.AccentCharLine,
                isCenter: true,
                onClick: null,
                parentOverride: nodesLayer);

            var groups = new List<(string Label, Color Accent, List<MindmapNode> Items)>();
            if (rites.Count > 0) groups.Add(($"核心仪式 ({ch.RiteCount})", OverlayTheme.AccentRiteLine, rites));
            if (events.Count > 0) groups.Add(($"关联事件 ({ch.EventCount})", OverlayTheme.AccentEventLine, events));
            if (endings.Count > 0) groups.Add(($"关联结局 ({ch.OverCount})", OverlayTheme.AccentOverLine, endings));

            if (groups.Count == 0) return;

            float groupX = 18f;
            float leafX = 290f;
            float bus1X = rootPos.x + 123f + 42f;
            float bus2X = groupX + 78f + 36f;

            var groupHeights = new float[groups.Count];
            float totalH = 0f;
            for (int g = 0; g < groups.Count; g++)
            {
                int cnt = groups[g].Items.Count;
                float gh = Mathf.Max(SubCardH, cnt * SubCardH + (cnt - 1) * SubRowGap);
                groupHeights[g] = gh;
                totalH += gh + (g > 0 ? 28f : 0f);
            }

            float cursorY = totalH * 0.5f;
            for (int g = 0; g < groups.Count; g++)
            {
                var grp = groups[g];
                float gh = groupHeights[g];
                float gy = cursorY - gh * 0.5f;
                cursorY -= gh + 28f;

                // Group pill node
                CreateNodeCard(
                    nodesLayer,
                    $"Grp_{g}",
                    new Vector2(groupX, gy),
                    new Vector2(156f, 48f),
                    grp.Label,
                    "点击右侧节点查看链路",
                    grp.Accent,
                    null);

                DrawElbowConnector(
                    linesLayer,
                    new Vector2(rootPos.x + 123f, rootPos.y),
                    new Vector2(groupX - 78f, gy),
                    bus1X,
                    grp.Accent);

                float leafStartY = gy + (grp.Items.Count * SubCardH + (grp.Items.Count - 1) * SubRowGap) * 0.5f - SubCardH * 0.5f;
                for (int i = 0; i < grp.Items.Count; i++)
                {
                    var n = grp.Items[i];
                    float ly = leafStartY - i * (SubCardH + SubRowGap);
                    string capturedUid = n.Uid;

                    CreateNodeCard(
                        nodesLayer,
                        $"CharLeaf_{g}_{i}",
                        new Vector2(leafX, ly),
                        new Vector2(228f, SubCardH),
                        Truncate(n.Name, 16),
                        $"{n.Uid} · {n.SourceLabel}",
                        grp.Accent,
                        () => _onSelectNode?.Invoke(capturedUid));

                    DrawElbowConnector(
                        linesLayer,
                        new Vector2(groupX + 78f, gy),
                        new Vector2(leafX - 114f, ly),
                        bus2X,
                        grp.Accent);
                }
            }
        }

        private RectTransform CreateLayer(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_stageRt, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            return rt;
        }

        private void AddColumnHeader(Transform parent, Vector2 pos, string text)
        {
            var go = new GameObject("ColHeader");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(220f, 24f);

            var tmp = go.AddComponent<TextMeshProUGUI>();
            var font = _getFont?.Invoke();
            if (font != null) tmp.font = font;
            tmp.text = $"◆ {text}";
            tmp.fontSize = 13f;
            tmp.color = OverlayTheme.TextGold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.fontStyle = FontStyles.Bold;
            tmp.richText = false;
        }

        private GameObject CreatePlaqueCard(
            string name,
            Vector2 pos,
            Vector2 size,
            string title,
            string subtitle,
            Color titleColor,
            Color accent,
            bool isCenter,
            Action onClick,
            Transform parentOverride = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parentOverride ?? _stageRt, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            img.sprite = OverlayTheme.GetOrCreateOrnatePlaqueSprite();
            img.type = Image.Type.Sliced;
            img.color = Color.white;

            if (onClick != null)
            {
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;
                btn.onClick.AddListener((UnityAction)(() => onClick()));
            }

            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(16, 16, 12, 12);
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var t1 = CreateTmp(go.transform, "Title", title, isCenter ? 16f : 14f, titleColor, TextAlignmentOptions.Center, FontStyles.Bold);
            t1.enableWordWrapping = true;

            if (!string.IsNullOrEmpty(subtitle))
            {
                var t2 = CreateTmp(go.transform, "Sub", subtitle, 12f, OverlayTheme.TextParchment, TextAlignmentOptions.Center, FontStyles.Normal);
                t2.enableWordWrapping = true;
            }

            _ = accent;
            return go;
        }

        private void CreateNodeCard(
            Transform parent,
            string name,
            Vector2 pos,
            Vector2 size,
            string title,
            string subtitle,
            Color accentColor,
            Action onClick)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = go.AddComponent<Image>();
            img.sprite = OverlayTheme.GetOrCreateNodeCardSprite(OverlayTheme.GoldMuted, accentColor, highlighted: false);
            img.type = Image.Type.Sliced;
            img.color = Color.white;

            if (onClick != null)
            {
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;
                var colors = btn.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.16f, 1.12f, 1.02f, 1f);
                colors.pressedColor = new Color(0.92f, 0.86f, 0.72f, 1f);
                btn.colors = colors;
                btn.onClick.AddListener((UnityAction)(() => onClick()));
            }

            var vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 8, 6, 6);
            vlg.spacing = 2f;
            vlg.childAlignment = TextAnchor.MiddleLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var t1 = CreateTmp(go.transform, "Title", title, 13.5f, OverlayTheme.TextParchment, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            t1.enableWordWrapping = true;

            if (!string.IsNullOrEmpty(subtitle))
            {
                var t2 = CreateTmp(go.transform, "Sub", subtitle, 11.5f, OverlayTheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
                t2.enableWordWrapping = true;
            }
        }

        private void DrawElbowConnector(Transform parent, Vector2 start, Vector2 end, float busX, Color color)
        {
            Color lineCol = new(color.r, color.g, color.b, 0.72f);

            // Segment 1: Horizontal start.x -> busX at start.y
            DrawSegment(parent, new Vector2(start.x, start.y), new Vector2(busX, start.y), lineCol);
            // Segment 2: Vertical start.y -> end.y at busX
            DrawSegment(parent, new Vector2(busX, start.y), new Vector2(busX, end.y), lineCol);
            // Segment 3: Horizontal busX -> end.x at end.y
            DrawSegment(parent, new Vector2(busX, end.y), new Vector2(end.x, end.y), lineCol);

            // Crisp golden diamond anchor dot at end point
            var dotGo = new GameObject("AnchorDot");
            dotGo.transform.SetParent(parent, false);
            var dotRt = dotGo.AddComponent<RectTransform>();
            dotRt.anchoredPosition = end;
            dotRt.sizeDelta = new Vector2(7f, 7f);
            var dotImg = dotGo.AddComponent<Image>();
            dotImg.sprite = OverlayTheme.GetOrCreateDiamondSprite();
            dotImg.color = color;
            dotImg.raycastTarget = false;
        }

        private static void DrawSegment(Transform parent, Vector2 a, Vector2 b, Color color)
        {
            float dx = Mathf.Abs(b.x - a.x);
            float dy = Mathf.Abs(b.y - a.y);
            if (dx < 0.5f && dy < 0.5f) return;

            var go = new GameObject("EdgeSeg");
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = (a + b) * 0.5f;
            rt.sizeDelta = dx >= dy
                ? new Vector2(dx + LineThickness, LineThickness)
                : new Vector2(LineThickness, dy + LineThickness);

            var img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private TextMeshProUGUI CreateTmp(Transform parent, string name, string text, float fontSize, Color color, TextAlignmentOptions align, FontStyles style)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            var font = _getFont?.Invoke();
            if (font != null) tmp.font = font;
            tmp.text = OverlayTheme.SanitizeText(text);
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.fontStyle = style;
            tmp.richText = false;
            return tmp;
        }

        private static string Truncate(string s, int maxChars)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= maxChars) return s ?? string.Empty;
            return s.Substring(0, maxChars - 1) + "…";
        }
    }
}
