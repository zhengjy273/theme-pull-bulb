# Theme Pull Bulb Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 构建基于 .NET 8 WPF 的 Windows 桌面拉绳灯泡主题切换小组件，支持物理拉绳/点击切换系统暗色与亮色主题、自由拖动顶部吸附、像素级透明穿透、桌面层抗 Win+D、置顶全屏暂隐、外置 PNG 素材热替换、轻柔开关音效与系统托盘/实时预览设置窗口。

**Architecture:** 采用职责清晰的分层结构：`Models` 与 `Services` 封装配置持久化、Windows 注册表主题切换与监听、开机自启、内存合成音效、外置图片安全热加载及 Win32 窗口层级控制；`Physics` 以纯 C# 独立实现阻尼弹簧与拉绳状态机（零 UI 依赖，100% 单元测试覆盖）；`Controls`、`Windows`、`Tray` 分别负责微拟物灯泡/PNG 渲染画布、透明异形悬浮窗与手势分流、常驻托盘与现代 Win11 实时预览设置窗。

**Tech Stack:** C# 12, .NET 8 (`net8.0-windows`), WPF (`UseWPF=true`), WinForms (`UseWindowsForms=true`, 仅用于 `NotifyIcon` / `Screen`), Win32 P/Invoke (`user32.dll`, `shell32.dll`), xUnit (`ThemePullBulb.Tests`)。

**Spec:** `docs/spec.md`

## Global Constraints

- 目标框架：`net8.0-windows`；应用项目零第三方 NuGet 运行时依赖（仅使用 .NET 8 BCL、WPF、WinForms）。
- 单实例运行：使用命名 Mutex `Global\ThemePullBulb_SingleInstance_v1`。
- 透明穿透：悬浮窗 `AllowsTransparency="True"`、`WindowStyle="None"`、`Background="Transparent"`、`ShowInTaskbar="False"`，画布背景必须为 `null`（透明处穿透鼠标，不挡住右上角窗口按钮），并设置 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`。
- 便携配置：优先程序同目录 `config.json`（临时文件原子替换），只读目录降级 `%LocalAppData%\ThemePullBulb\config.json`；外置图片通过 `BitmapCacheOption.OnLoad` 内存加载不锁文件。
- 数值范围钳制：`RopeLength` ∈ `[40, 300]`（默认 `110`），`RopeThickness` ∈ `[1.5, 8.0]`（默认 `2.5`），`BulbSize` ∈ `[24, 96]`（默认 `44`），`PullTriggerThreshold` = `36.0`，点击位移死区 = `6.0`，右键拖动判定死区 = `4.0`。
- 注册表路径：主题 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`（`AppsUseLightTheme` / `SystemUsesLightTheme`）+ `SendMessageTimeoutW(..., WM_SETTINGCHANGE, 0, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 1000)`；开机自启 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 键名 `ThemePullBulb`。

## Review Focus

1. **损坏或手工改坏的 `config.json`**（非法 JSON、超出范围的负数/超大数值、空字符串）：程序必须安全回退默认值并钳制范围，绝不启动崩溃。（由 Task 1 `ConfigServiceTests` 钉死）
2. **外置 PNG 素材缺失、路径非法或文件损坏**：程序不能抛未处理异常，也不能锁定磁盘文件，应安全回退内置矢量灯泡。（由 Task 1 `AssetResolverServiceTests` 钉死）
3. **拉绳单次拖拽反复跨越阈值抖动 & 极大帧间隔 `dt`（例如系统休眠唤醒）**：单次拉扯必须仅触发一次切换（不可连发），`dt` 必须钳制防弹簧发散 NaN/Infinity。（由 Task 2 `RopePhysicsEngineTests` 钉死）
4. **多显示器热插拔（副屏断开导致保存坐标落在可见屏外）与跨 DPI 吸附**：启动与松手吸附必须验证可见工作区并在越界时安全回落主屏右上角默认位置。（由 Task 3 边界逻辑与代码审查核验）
5. **全屏检测误判桌面或自身窗口导致置顶灯泡永久消失**：必须显式排除 `Progman`、`WorkerW`、`Shell_TrayWnd` 及本进程 HWND，且只检测小组件当前所在显示器。（由 Task 3 `WindowLayerService` 逻辑与审查核验）

---

### Task 1: 解决方案脚手架、配置模型与核心服务层（含 xUnit 单元测试）

**Files:**
- Create: `ThemePullBulb.sln`
- Create: `src/ThemePullBulb/ThemePullBulb.csproj`
- Create: `src/ThemePullBulb/Models/ThemeEnums.cs`
- Create: `src/ThemePullBulb/Models/AppConfig.cs`
- Create: `src/ThemePullBulb/Services/ConfigService.cs`
- Create: `src/ThemePullBulb/Services/WindowsThemeService.cs`
- Create: `src/ThemePullBulb/Services/StartupService.cs`
- Create: `src/ThemePullBulb/Services/SwitchSoundService.cs`
- Create: `src/ThemePullBulb/Services/AssetResolverService.cs`
- Create: `tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj`
- Create: `tests/ThemePullBulb.Tests/ConfigServiceTests.cs`
- Create: `tests/ThemePullBulb.Tests/ThemeStateMappingTests.cs`
- Create: `tests/ThemePullBulb.Tests/SwitchSoundServiceTests.cs`
- Create: `tests/ThemePullBulb.Tests/AssetResolverServiceTests.cs`

**Interfaces:**
- Produces:
  - `enum ThemeMode { Light, Dark }`, `enum ThemeTargetScope { Both, AppsOnly, SystemOnly }`, `enum RopeColorMode { Auto, Custom }`
  - `class AppConfig`（含 `RopeLength`, `RopeThickness`, `BulbSize`, `RopeColorMode`, `CustomRopeColorHex`, `UseCustomAssets`, `CustomBulbOnPath`, `CustomBulbOffPath`, `ThemeTargetScope`, `InvertBulbSemantics`, `AlwaysOnTop`, `HideOnFullscreen`, `LockPosition`, `EnableSound`, `RunAtStartup`, `AnchorX`, `AnchorY`, `HasSavedPosition`, `Normalize()`）
  - `class ConfigService(string? baseDirectory = null, string? fallbackDirectory = null)`：`AppConfig Load()`, `void Save(AppConfig config)`, `string ActiveConfigPath`
  - `static class ThemeStateMapper`：`bool IsBulbLit(ThemeMode mode, bool invertSemantics)`, `ThemeMode ResolveEffectiveMode(ThemeMode appsMode, ThemeMode systemMode, ThemeTargetScope scope)`, `ThemeMode Toggle(ThemeMode current)`
  - `class WindowsThemeService`：`ThemeMode GetCurrentTheme(ThemeTargetScope scope)`, `ThemeMode ToggleTheme(ThemeTargetScope scope)`, `void SetTheme(ThemeMode targetMode, ThemeTargetScope scope)`, `void BroadcastThemeChange()`
  - `class StartupService`：`bool IsEnabled()`, `void SetEnabled(bool enabled, string? executablePath = null)`
  - `class SwitchSoundService`：`byte[] BuildClickWavBytes()`, `void PlayClick()`
  - `class AssetResolverService(string baseDirectory)`：`string? ResolveAssetPath(bool isLit, AppConfig config)`, `BitmapImage? TryLoadBitmap(string? path)`

- [ ] **Step 1: 创建解决方案、应用项目与测试项目脚手架**
  创建 `ThemePullBulb.sln`、`src/ThemePullBulb/ThemePullBulb.csproj`（`WinExe`, `net8.0-windows`, `UseWPF=true`, `UseWindowsForms=true`, `Nullable=enable`, `ImplicitUsings=enable`）和 `tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj`（xUnit）。暂不创建完整 WPF App UI，先确保类库代码可被测试项目编译引用（可用 `<StartupObject>` 或最小占位 `App` 保持可执行项目通过编译）。

- [ ] **Step 2: 编写核心服务层失败测试（RED）**
  在 `tests/ThemePullBulb.Tests/` 中编写：
  - `ConfigServiceTests`：默认值校验、保存并重新加载往返一致、超界值自动钳制（`RopeLength=999 -> 300`, `RopeThickness=0 -> 1.5`, `BulbSize=10 -> 24`）、损坏 JSON 自动回退默认值、只读目录降级回退路径。
  - `ThemeStateMappingTests`：默认亮灭映射（Light->true, Dark->false）、反转亮灭映射（Light->false, Dark->true）、`Both/AppsOnly/SystemOnly` 状态解析与切换反转。
  - `SwitchSoundServiceTests`：合成 WAV 字节数组具备合法 `RIFF`/`WAVE`/`fmt `/`data` 头、长度 > 1000 字节且音频采样含非零波形。
  - `AssetResolverServiceTests`：自定义路径存在时优先返回、未设路径时自动发现 `assets/bulb_on.png` 与 `assets/bulb_off.png`、`UseCustomAssets=false` 时返回 `null`、文件缺失或写入损坏字节时 `TryLoadBitmap` 返回 `null` 不抛异常且加载后可立即删除原文件（证明无文件锁）。

- [ ] **Step 3: 运行测试确认 RED**
  Run: `dotnet test tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj`
  Expected: FAIL（类型尚未实现）。

- [ ] **Step 4: 实现 `Models/` 与 5 个核心服务类（GREEN）**
  逐一实现 `ThemeEnums.cs`、`AppConfig.cs`、`ConfigService.cs`、`WindowsThemeService.cs`、`StartupService.cs`、`SwitchSoundService.cs`、`AssetResolverService.cs`。

- [ ] **Step 5: 运行测试确认 GREEN 并提交**
  Run: `dotnet test tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj`
  Expected: 全部测试 PASS，无编译警告。
  Commit: `feat: add core models, portable config, theme, startup, sound, and asset services`

---

### Task 2: 物理拉绳引擎与状态机（阻尼弹簧 + 阈值单次触发 + 自动拉扯）

**Files:**
- Create: `src/ThemePullBulb/Physics/RopePhysicsEngine.cs`
- Create: `tests/ThemePullBulb.Tests/RopePhysicsEngineTests.cs`

**Interfaces:**
- Consumes: `double restLength`, `double triggerThreshold`（默认 `36.0`）
- Produces:
  - `record struct Vec2(double X, double Y)`
  - `record struct RopeRenderState(Vec2 Anchor, Vec2 ControlPoint, Vec2 BulbCenter, double BulbAngleDegrees, double PullRatio, bool IsDragging, bool IsSettled)`
  - `class RopePhysicsEngine`：
    - `event Action? PullTriggered`
    - `void Configure(double restLength, double triggerThreshold = 36.0, double maxExtraStretch = 72.0)`
    - `void BeginPull(Vec2 pointerLocalToAnchor)`
    - `void UpdatePull(Vec2 pointerLocalToAnchor)`
    - `void EndPull()`
    - `void TriggerAutoPull()`
    - `RopeRenderState Step(double deltaSeconds)`

- [ ] **Step 1: 编写 `RopePhysicsEngineTests` 失败测试（RED）**
  覆盖：
  - 静止状态下 `BulbCenter == (0, restLength)`、`BulbAngleDegrees == 0`、`IsSettled == true`；
  - 向下拉超过 `36.0` 瞬间触发 `PullTriggered` 恰好 1 次；同一次拖拽内上下反复越过 `36.0` 不重复触发；松手后再次下拉可再次触发；
  - 极深下拉被柔和阻尼限制在 `restLength + maxExtraStretch` 附近不发散；
  - 斜拉松手后产生水平摆动并最终阻尼收敛回 `IsSettled == true`；
  - `TriggerAutoPull()` 在持续 `Step(1.0 / 60.0)` 后自动拉过阈值触发恰好 1 次 `PullTriggered` 并回弹收敛；
  - 极端大 `deltaSeconds = 10.0`（模拟休眠唤醒）经过内部步长钳制后所有坐标有限（无 `NaN`/`Infinity`）。

- [ ] **Step 2: 运行测试确认 RED**
  Run: `dotnet test tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj --filter RopePhysicsEngineTests`
  Expected: FAIL。

- [ ] **Step 3: 实现 `src/ThemePullBulb/Physics/RopePhysicsEngine.cs`（GREEN）**
  使用隐式/半隐式阻尼弹簧积分（钳制 `dt <= 0.05`）、二次贝塞尔控制点垂度与惯性弯曲计算、灯泡倾角随水平位移与速度平滑变化、自动拉扯分阶段曲线（ease-out 下拉至触发点下方 -> 触发事件 -> 交由弹簧回弹）。

- [ ] **Step 4: 运行测试确认 GREEN 并提交**
  Run: `dotnet test tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj`
  Expected: 全部测试 PASS，输出干净无警告。
  Commit: `feat: implement rope spring physics engine and pull trigger state machine`

---

### Task 3: 透明悬浮窗、微拟物玻璃灯泡渲染画布与桌面层/全屏暂隐控制

**Files:**
- Create: `src/ThemePullBulb/Controls/PullBulbCanvas.cs`
- Create: `src/ThemePullBulb/Services/WindowLayerService.cs`
- Create: `src/ThemePullBulb/Windows/WidgetWindow.xaml`
- Create: `src/ThemePullBulb/Windows/WidgetWindow.xaml.cs`
- Create: `tests/ThemePullBulb.Tests/WindowBoundsHelperTests.cs`

**Interfaces:**
- Consumes: `AppConfig`, `RopePhysicsEngine`, `AssetResolverService`, `ThemeStateMapper`
- Produces:
  - `static class WindowBoundsHelper`（纯逻辑可单元测试：`CalculateDefaultAnchorX`, `ClampAnchorToScreen`, `IsPointInsideAnyScreen`）
  - `class WindowLayerService`：
    - `void ApplyToolWindowStyle(IntPtr hwnd)`（设置 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`）
    - `void ApplyLayerMode(Window window, bool alwaysOnTop)`
    - `IntPtr HandleWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, bool alwaysOnTop, ref bool handled)`（保持非置顶 `HWND_BOTTOM` 抗 `Win+D`）
    - `bool IsFullscreenCoveringWindowMonitor(IntPtr selfHwnd)`（结合 `SHQueryUserNotificationState` 与前台窗口矩形排除 `Progman`/`WorkerW`/`Shell_TrayWnd`）
  - `class PullBulbCanvas : FrameworkElement`：自绘微拟物玻璃灯泡（螺旋灯座、梨形玻璃泡体、灯丝、亮态暖黄径向光晕、熄灭态磨砂冷灰）或外置 PNG 缩放渲染 + 曲线绳子 + 精确几何命中测试（透明区域返回 `null` 实现像素级穿透）。
  - `class WidgetWindow : Window`：
    - `event Action? ThemeToggleRequested`
    - `event Action? ExternalThemeChanged`
    - `event Action? ContextMenuRequested`
    - `event Action<double, double>? PositionCommitted`
    - `void ApplyConfig(AppConfig config, bool isBulbLit, ThemeMode currentTheme)`
    - `void UpdateVisualState(bool isBulbLit, ThemeMode currentTheme)`
    - `void TriggerAutoPullAnimation()`
    - `void ResetToDefaultPosition()`

- [ ] **Step 1: 为多屏坐标计算与安全边界编写测试（RED）**
  在 `WindowBoundsHelperTests.cs` 测试：主屏默认位置计算（`Right - 160`）、超界坐标回落主屏默认、副屏负坐标夹紧不丢窗。

- [ ] **Step 2: 实现 `WindowBoundsHelper` 与 `WindowLayerService.cs`**
  完成多屏/DPI 安全坐标辅助逻辑、Win32 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`、桌面驻留层消息拦截与全屏暂隐检测（显式排除桌面外壳与自身 HWND）。

- [ ] **Step 3: 实现 `PullBulbCanvas.cs`**
  重写 `OnRender` 与 `HitTestCore`：
  - 仅在绳子路径（带 10px 易点热区）与灯泡圆形/外包区域内命中鼠标，其余透明像素返回 `null` 实现原生点击穿透；
  - 默认微拟物玻璃灯泡（亮起暖黄光晕+发光灯丝，熄灭半透明磨砂冷灰）与外置 PNG 热替换按 `BulbSize` 等比缩放绘制，随 `BulbAngleDegrees` 围绕灯口旋转。

- [ ] **Step 4: 实现 `WidgetWindow.xaml` 与 `WidgetWindow.xaml.cs`**
  - 集成 `CompositionTarget.Rendering`（仅动画活跃或拖拽时驱动物理步进，静止自动停止以实现空闲 ~0% CPU）；
  - 手势分流：
    - 左键按下移动 < `6px` 松开 -> `TriggerAutoPull()`；
    - 左键拖拽 -> `RopePhysicsEngine` 实时拉扯，`PullTriggered` 瞬间回调切换主题并播咔嗒声；
    - `Alt + 左键拖动` 或 `右键拖动`（非锁定且位移 > `4px`）-> 自由拖动窗口，松手平滑动画吸附到当前显示器顶端并触发 `PositionCommitted`；
    - 原地右键轻点（位移 ≤ `4px`）-> 触发 `ContextMenuRequested`；
  - 监听 `WM_SETTINGCHANGE` (`ImmersiveColorSet`) 通知外部主题同步；
  - 500ms 全屏检测定时器（仅 `AlwaysOnTop && HideOnFullscreen` 时运行）。

- [ ] **Step 5: 编译并运行全部测试后提交**
  Run: `dotnet build ThemePullBulb.sln && dotnet test tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj`
  Expected: 0 errors, 0 warnings, 全部测试 PASS。
  Commit: `feat: implement transparent pull-bulb widget window, vector/PNG renderer, and desktop layer control`

---

### Task 4: 系统托盘、现代 Win11 实时预览设置窗口与 App 编排

**Files:**
- Create: `src/ThemePullBulb/Tray/TrayIconManager.cs`
- Create: `src/ThemePullBulb/Windows/SettingsWindow.xaml`
- Create: `src/ThemePullBulb/Windows/SettingsWindow.xaml.cs`
- Modify: `src/ThemePullBulb/App.xaml`
- Modify: `src/ThemePullBulb/App.xaml.cs`
- Create: `assets/README.md`
- Create: `README.md`

**Interfaces:**
- Consumes: Task 1–3 全部服务与 `WidgetWindow`
- Produces:
  - `class TrayIconManager : IDisposable`：动态生成亮/灭状态托盘图标、构建右键菜单（支持托盘右键与悬浮窗原地右键复用）、同步菜单勾选状态。
  - `class SettingsWindow : Window`：实时预览设置窗，包含外观（绳长、绳粗、灯泡大小、绳色模式/自定义色、外置 PNG 亮/灭图选择、打开 `assets` 文件夹、恢复内置默认）、行为（切换范围、反转亮灭语义、置顶、全屏暂隐、锁定位置、音效、开机自启）、操作说明提示与重置默认按钮；根据当前系统明暗模式自动切换亮/暗窗体配色。
  - `App.xaml.cs`：单实例 Mutex 校验、协调 `ConfigService`、`WindowsThemeService`、`StartupService`、`SwitchSoundService`、`WidgetWindow`、`TrayIconManager`、`SettingsWindow` 完整生命周期与防抖配置保存。

- [ ] **Step 1: 实现 `TrayIconManager.cs`**
  使用 `System.Drawing` 动态绘制清晰美观的 32x32 亮/灭灯泡 `Icon`（妥善 `DestroyIcon` 防 GDI 句柄泄漏），创建包含 spec 3.6 全部 7 项的 `ContextMenuStrip`，支持在鼠标处弹出（供悬浮窗原地右键复用）。

- [ ] **Step 2: 实现 `SettingsWindow.xaml` 与 `SettingsWindow.xaml.cs`**
  现代 Win11 风格单页卡片布局（无臃肿依赖，纯 WPF 样式，支持亮/暗自适应背景色与边框色）；所有滑块和开关改动通过事件实时回传 `App` 立即刷新 `WidgetWindow`（实时预览），支持选择 PNG 文件、`Process.Start` 打开 `assets` 目录、一键还原内置默认、恢复全部默认设置。

- [ ] **Step 3: 完善 `App.xaml` / `App.xaml.cs` 编排与文档**
  完成单实例 Mutex、启动同步自启注册表与主题状态、防抖保存 `config.json`、退出时释放托盘图标与 Mutex；编写 `assets/README.md` 与项目 `README.md`（含运行、编译、换素材与操作说明）。

- [ ] **Step 4: 全量编译与测试验证并提交**
  Run: `dotnet build ThemePullBulb.sln -c Release && dotnet test tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj`
  Expected: 0 errors, 0 warnings, 全部测试 PASS。
  Commit: `feat: add system tray icon, live-preview settings window, and app orchestration`

---

### Task 5: 绿色发布构建与真机冒烟验证

**Files:**
- Verify: `e:\Work\Antigravity\theme-pull-bulb` 全量构建、单元测试与可执行产物

- [ ] **Step 1: 运行全量单元测试与 Release 发布**
  Run: `dotnet test tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj -c Release`
  Run: `dotnet publish src/ThemePullBulb/ThemePullBulb.csproj -c Release -r win-x64 --no-self-contained -o dist/ThemePullBulb`
  Expected: 所有单元测试 100% 通过，`dist/ThemePullBulb/ThemePullBulb.exe` 及 `assets/README.md` 生成无报错。

- [ ] **Step 2: 实机冷启动冒烟检查**
  短时启动 `dist/ThemePullBulb/ThemePullBulb.exe`，验证进程存活无崩溃、`config.json` 或窗口正常初始化，检查单实例重复启动自动退出，随后干净关闭进程。

- [ ] **Step 3: 检查 `git status` 与工作区整洁度**
  确认无遗留临时脚本或垃圾文件，工作区根目录无散落文件。
