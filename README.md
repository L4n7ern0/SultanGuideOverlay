# SultanGuideOverlay

基于 **BepInEx 6 IL2CPP** 搭建的《苏丹的游戏》游戏内悬浮攻略导图 Mod（当前版本：`v1.0.0`），直接解析 `SultanGuideTools/output/sultan_mindmap.html` 内置的完整数据（角色线、仪式、事件、结局、命运商店、前置条件与后续分支）。

## 核心特性

- **原版烫金视觉风格（`OverlayTheme.cs`）**：倒角双层古金边框、深褐羊皮纸渐变底色、1px 细金框、暖青铜选中态与金色菱形 `◆` 标记，自动复用游戏原生 `TMP_FontAsset` 中文字体，并自动清洗 `≥` / `≤` / `→` 等字库缺失符号。
- **三栏交互式思维导图（`GuideOverlayController.cs` + `MindmapCanvasRenderer.cs`）**：
  - 左栏：实时关键词搜索、5 分类标签（角色 / 仪式 / 事件 / 结局 / 命运）与来源筛选（全部 / 原版 / Mod）。
  - 中栏：正交折线可视化思维导图画布（「左侧前置与上游 → 中央焦点牌 → 右侧两级后续分支」），支持拖拽平移、滚轮缩放、点击节点居中跳转与历史返回。
  - 右栏：剧情文本、触发条件、攻略提示 / 未来视、主要效果与事件选项详情。
- **异步解析与热重载（`MindmapHtmlLoader.cs`）**：后台线程流式读取 `sultan_mindmap.html`，启动零卡顿；支持游戏内 `F9` 热重载与一键浏览器打开完整导图。
- **上下文联动扩展骨架（`GameContextBridge.cs`）**：预留 `FocusRite` / `FocusEvent` / `FocusEnding` / `FocusCharacter` 接口，便于后续接入游戏内自动定位。

## 编译与部署

```powershell
powershell -ExecutionPolicy Bypass -File "D:\SteamLibrary\steamapps\common\Sultan's Game\SultanGuideOverlay\scripts\deploy.ps1"
```

部署产物：`BepInEx\plugins\SultanGuideOverlay\SultanGuideOverlay.dll`。

## 默认快捷键

- `F8`：打开 / 关闭悬浮攻略窗口（也可点击右上角 `◆ 攻略 (F8)` 悬浮按钮）
- `F9`：热重载 `sultan_mindmap.html` 数据
- `Esc`：关闭悬浮窗（搜索框未聚焦时）
- 拖动顶部标题栏：自由调整窗口位置

## 覆盖式初始化推送（始终保留单一初始提交）

```powershell
powershell -ExecutionPolicy Bypass -File "D:\SteamLibrary\steamapps\common\Sultan's Game\SultanGuideOverlay\scripts\publish_init.ps1"
```
