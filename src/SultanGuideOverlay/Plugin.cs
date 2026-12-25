using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine.InputSystem;

namespace SultanGuideOverlay
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BasePlugin
    {
        public const string PluginGuid = "local.SultanGuideOverlay";
        public const string PluginName = "SultanGuideOverlay";
        public const string PluginVersion = "1.0.0";

        internal static ManualLogSource LoggerInstance;

        internal static ConfigEntry<Key> ToggleKey;
        internal static ConfigEntry<Key> ReloadKey;
        internal static ConfigEntry<bool> ShowCornerButton;
        internal static ConfigEntry<bool> StartVisible;
        internal static ConfigEntry<float> WindowWidth;
        internal static ConfigEntry<float> WindowHeight;
        internal static ConfigEntry<float> BackgroundAlpha;
        internal static ConfigEntry<int> MaxListItems;
        internal static ConfigEntry<string> MindmapHtmlPath;
        internal static ConfigEntry<bool> AutoFollowEnabled;
        internal static ConfigEntry<bool> AutoOpenOnGameAction;

        public override void Load()
        {
            LoggerInstance = Log;

            ToggleKey = Config.Bind(
                "Hotkeys",
                "ToggleKey",
                Key.F8,
                "显示/隐藏悬浮攻略窗口的快捷键"
            );
            ReloadKey = Config.Bind(
                "Hotkeys",
                "ReloadKey",
                Key.F9,
                "热重载思维导图 HTML 数据的快捷键"
            );
            ShowCornerButton = Config.Bind(
                "Overlay",
                "ShowCornerButton",
                true,
                "在屏幕右上角显示常驻悬浮按钮（攻略）"
            );
            StartVisible = Config.Bind(
                "Overlay",
                "StartVisible",
                false,
                "启动游戏时是否默认展开攻略窗口"
            );
            WindowWidth = Config.Bind(
                "Overlay",
                "WindowWidth",
                1480f,
                "悬浮攻略窗口默认宽度（基于 1920x1080 参考分辨率）"
            );
            WindowHeight = Config.Bind(
                "Overlay",
                "WindowHeight",
                840f,
                "悬浮攻略窗口默认高度（基于 1920x1080 参考分辨率）"
            );
            BackgroundAlpha = Config.Bind(
                "Overlay",
                "BackgroundAlpha",
                0.94f,
                "悬浮攻略窗口背景不透明度 (0.5 - 1.0)"
            );
            MaxListItems = Config.Bind(
                "Overlay",
                "MaxListItems",
                80,
                "左侧列表单次最多渲染的条目数（防止长列表卡顿）"
            );
            MindmapHtmlPath = Config.Bind(
                "Data",
                "MindmapHtmlPath",
                "",
                "思维导图 HTML 路径（留空则自动查找游戏目录下 SultanGuideTools\\output\\sultan_mindmap.html）"
            );
            AutoFollowEnabled = Config.Bind(
                "Link",
                "AutoFollowEnabled",
                true,
                "点击人物或打开仪式/事件时，自动在攻略导图中跳转到对应条目"
            );
            AutoOpenOnGameAction = Config.Bind(
                "Link",
                "AutoOpenOnGameAction",
                false,
                "触发联动跳转时是否自动弹出悬浮攻略窗口（默认关闭：静默定位并在右上角按钮显示当前目标，按 F8 或点击按钮即可直接查看）"
            );

            try
            {
                var harmony = new Harmony(PluginGuid);
                GameContextBridge.Initialize(harmony);

                MindmapHtmlLoader.BeginLoadAsync();
                AddComponent<GuideOverlayController>();

                Log.LogInfo($"{PluginName} {PluginVersion} loaded. Toggle={ToggleKey.Value}, Reload={ReloadKey.Value}");
            }
            catch (Exception ex)
            {
                Log.LogError($"Failed to initialize {PluginName}: {ex}");
            }
        }
    }
}
