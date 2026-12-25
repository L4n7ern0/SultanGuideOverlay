using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SultanGuideOverlay
{
    internal readonly struct GameFocusTarget
    {
        public string NodeUid { get; }
        public string CharacterName { get; }
        public string DisplayName { get; }
        public string Reason { get; }

        public GameFocusTarget(string nodeUid, string characterName, string displayName, string reason)
        {
            NodeUid = nodeUid ?? string.Empty;
            CharacterName = characterName ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            Reason = reason ?? string.Empty;
        }
    }

    /// <summary>
    /// 游戏上下文联动桥接：
    /// 通过 Harmony Patch 监听游戏内点击/查看人物卡、打开/结算仪式、点击/触发事件，
    /// 实时向悬浮攻略导图推送对应的节点或角色线焦点。
    /// </summary>
    internal static class GameContextBridge
    {
        public static event Action<GameFocusTarget> OnFocusRequested;

        public static string LastContextLabel { get; private set; } = string.Empty;
        public static string LastShortTitle { get; private set; } = string.Empty;

        private static string _lastDispatchKey = string.Empty;
        private static float _lastDispatchTime = -10f;

        public static void Initialize(Harmony harmony)
        {
            try
            {
                harmony.PatchAll(typeof(GameContextHarmonyPatches));
                Plugin.LoggerInstance?.LogInfo("GameContextBridge Harmony patches installed (Characters, Rites, Events).");
            }
            catch (Exception ex)
            {
                Plugin.LoggerInstance?.LogWarning($"GameContextBridge failed to install some patches: {ex.Message}");
            }
        }

        public static void FocusRite(int riteId, string fallbackName = "", string reason = "当前仪式")
        {
            if (riteId <= 0) return;
            if (Plugin.AutoFollowEnabled != null && !Plugin.AutoFollowEnabled.Value) return;

            string uid = $"rite:{riteId}";
            var db = MindmapHtmlLoader.Database;
            string display = fallbackName;
            if (db != null)
            {
                if (!db.TryGetNode(uid, out var node))
                {
                    return; // Skip internal/non-mindmap rites
                }
                display = node.Name;
            }
            if (string.IsNullOrEmpty(display)) display = uid;

            Dispatch(uid, string.Empty, display, reason);
        }

        public static void FocusEvent(int eventId, string fallbackName = "", string reason = "当前事件")
        {
            if (eventId <= 0) return;
            if (Plugin.AutoFollowEnabled != null && !Plugin.AutoFollowEnabled.Value) return;

            string uid = $"event:{eventId}";
            var db = MindmapHtmlLoader.Database;
            string display = fallbackName;
            if (db != null)
            {
                if (!db.TryGetNode(uid, out var node))
                {
                    return; // Skip internal/non-mindmap events
                }
                display = node.Name;
            }
            if (string.IsNullOrEmpty(display)) display = uid;

            Dispatch(uid, string.Empty, display, reason);
        }

        public static void FocusEnding(int endingId, string reason = "当前结局")
        {
            if (endingId < 0) return;
            if (Plugin.AutoFollowEnabled != null && !Plugin.AutoFollowEnabled.Value) return;

            string uid = $"over:{endingId}";
            var db = MindmapHtmlLoader.Database;
            string display = uid;
            if (db != null && db.TryGetNode(uid, out var node))
            {
                display = node.Name;
            }
            Dispatch(uid, string.Empty, display, reason);
        }

        public static void FocusCharacterFromCard(Card card, string reason = "当前人物")
        {
            if (card == null) return;
            if (Plugin.AutoFollowEnabled != null && !Plugin.AutoFollowEnabled.Value) return;

            try
            {
                if (!string.Equals(card.Type, "char", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string rawName = card.data != null && !string.IsNullOrWhiteSpace(card.data.name)
                    ? card.data.name.Trim()
                    : (!string.IsNullOrWhiteSpace(card.custom_name) ? card.custom_name.Trim() : string.Empty);

                if (string.IsNullOrEmpty(rawName)) return;

                string resolved = ResolveCharacterName(rawName);
                if (string.IsNullOrEmpty(resolved)) return;

                Dispatch(string.Empty, resolved, resolved, reason);
            }
            catch (Exception ex)
            {
                Plugin.LoggerInstance?.LogWarning($"FocusCharacterFromCard error: {ex.Message}");
            }
        }

        public static void FocusCharacter(string characterName, string reason = "当前人物")
        {
            if (string.IsNullOrWhiteSpace(characterName)) return;
            if (Plugin.AutoFollowEnabled != null && !Plugin.AutoFollowEnabled.Value) return;

            string resolved = ResolveCharacterName(characterName.Trim());
            if (string.IsNullOrEmpty(resolved)) return;
            Dispatch(string.Empty, resolved, resolved, reason);
        }

        private static string ResolveCharacterName(string rawName)
        {
            var db = MindmapHtmlLoader.Database;
            if (db == null) return rawName;

            if (db.CharMap.ContainsKey(rawName))
            {
                return rawName;
            }

            // Fuzzy fallback: e.g. card name contains mindmap character name or vice versa
            for (int i = 0; i < db.Characters.Count; i++)
            {
                string cn = db.Characters[i].Name;
                if (string.IsNullOrEmpty(cn) || cn.Length < 2) continue;
                if (rawName.IndexOf(cn, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cn.IndexOf(rawName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return cn;
                }
            }

            return string.Empty;
        }

        private static void Dispatch(string nodeUid, string charName, string displayName, string reason)
        {
            string key = !string.IsNullOrEmpty(nodeUid) ? nodeUid : $"char:{charName}";
            float now = Time.unscaledTime;
            if (key == _lastDispatchKey && (now - _lastDispatchTime) < 0.35f)
            {
                return; // Deduplicate chained game UI calls (e.g. ShowRite -> RitePanelShowController.Show)
            }

            _lastDispatchKey = key;
            _lastDispatchTime = now;
            LastShortTitle = displayName;
            LastContextLabel = $"{reason}: {displayName}";

            OnFocusRequested?.Invoke(new GameFocusTarget(nodeUid, charName, displayName, reason));
        }
    }

    internal static class GameContextHarmonyPatches
    {
        // 1. 查看角色详情卡
        [HarmonyPatch(typeof(CardInfoNewController), nameof(CardInfoNewController.Show))]
        [HarmonyPostfix]
        private static void Postfix_CardInfoShow(Card card)
        {
            GameContextBridge.FocusCharacterFromCard(card, "查看人物");
        }

        // 2. 点击/选中桌面或手牌中的角色卡
        [HarmonyPatch(typeof(GameController), nameof(GameController.SelectCard))]
        [HarmonyPostfix]
        private static void Postfix_SelectCard(Card card)
        {
            GameContextBridge.FocusCharacterFromCard(card, "选中人物");
        }

        // 3. 打开仪式面板 (GameController.ShowRite)
        [HarmonyPatch(typeof(GameController), nameof(GameController.ShowRite))]
        [HarmonyPostfix]
        private static void Postfix_ShowRite(Rite rite)
        {
            if (rite != null)
            {
                string name = rite.data != null ? (rite.data.name ?? string.Empty) : string.Empty;
                GameContextBridge.FocusRite(rite.id, name, "打开仪式");
            }
        }

        // 4. 仪式界面直接以 Rite 对象打开
        [HarmonyPatch(typeof(RitePanelShowController), nameof(RitePanelShowController.Show), new Type[] { typeof(Rite), typeof(int), typeof(Il2CppSystem.Action) })]
        [HarmonyPostfix]
        private static void Postfix_RitePanelShowByRite(Rite rite)
        {
            if (rite != null)
            {
                string name = rite.data != null ? (rite.data.name ?? string.Empty) : string.Empty;
                GameContextBridge.FocusRite(rite.id, name, "打开仪式");
            }
        }

        // 5. 仪式界面直接以 riteId 打开
        [HarmonyPatch(typeof(RitePanelShowController), nameof(RitePanelShowController.Show), new Type[] { typeof(int), typeof(Il2CppSystem.Collections.Generic.List<Card>), typeof(int), typeof(Il2CppSystem.Action) })]
        [HarmonyPostfix]
        private static void Postfix_RitePanelShowById(int riteId)
        {
            GameContextBridge.FocusRite(riteId, string.Empty, "打开仪式");
        }

        // 6. 仪式结算界面
        [HarmonyPatch(typeof(RiteResultPanelController), nameof(RiteResultPanelController.Settlement))]
        [HarmonyPostfix]
        private static void Postfix_RiteSettlement(Rite rite, bool noShow)
        {
            if (!noShow && rite != null)
            {
                string name = rite.data != null ? (rite.data.name ?? string.Empty) : string.Empty;
                GameContextBridge.FocusRite(rite.id, name, "仪式结算");
            }
        }

        // 7. 点击桌面缓存事件图标 (GameController)
        [HarmonyPatch(typeof(GameController), nameof(GameController.OnCachedEventClicked))]
        [HarmonyPostfix]
        private static void Postfix_OnCachedEventClicked(CachedEventController controller)
        {
            if (controller != null)
            {
                GameContextBridge.FocusEvent(controller.EventId, string.Empty, "打开事件");
            }
        }

        // 8. 点击缓存事件图标组件本身
        [HarmonyPatch(typeof(CachedEventController), nameof(CachedEventController.OnPointerClick))]
        [HarmonyPostfix]
        private static void Postfix_CachedEventPointerClick(CachedEventController __instance, PointerEventData eventData)
        {
            _ = eventData;
            if (__instance != null)
            {
                GameContextBridge.FocusEvent(__instance.EventId, string.Empty, "打开事件");
            }
        }

        // 9. 即时触发型事件 (enable_start_trigger == true)
        [HarmonyPatch(typeof(EventTrigger), nameof(EventTrigger.Add), new Type[] { typeof(int), typeof(bool) })]
        [HarmonyPostfix]
        private static void Postfix_EventTriggerAddById(int id, bool enable_start_trigger)
        {
            if (enable_start_trigger)
            {
                GameContextBridge.FocusEvent(id, string.Empty, "触发事件");
            }
        }

        // 10. 保护原版仪式弹窗：点击右上角攻略按钮、在攻略窗内操作或按 Esc 关闭攻略时，不穿透关闭原版仪式面板
        [HarmonyPatch(typeof(RitePanelShowController), nameof(RitePanelShowController.OnClose))]
        [HarmonyPrefix]
        private static bool Prefix_RitePanelShow_OnClose()
        {
            return !GuideOverlayController.ShouldBlockGamePanelClose();
        }

        [HarmonyPatch(typeof(RitePanelController), nameof(RitePanelController.OnClose))]
        [HarmonyPrefix]
        private static bool Prefix_RitePanel_OnClose()
        {
            return !GuideOverlayController.ShouldBlockGamePanelClose();
        }

        [HarmonyPatch(typeof(PanelBase), nameof(PanelBase.OnCancel))]
        [HarmonyPrefix]
        private static bool Prefix_PanelBase_OnCancel()
        {
            return !GuideOverlayController.ShouldBlockGamePanelClose();
        }
    }
}
