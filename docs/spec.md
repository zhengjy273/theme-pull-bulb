# Theme Pull Bulb — 产品与技术规格说明书 (Spec)

> 状态：已达成共识（2026-12-30）
> 领域术语见 [GLOSSARY.md](../GLOSSARY.md)；关键架构权衡见 `docs/adr/`。

## 1. 目标与边界

构建一个轻量、优雅的 Windows 11 桌面常驻小组件（C# WPF, .NET 8）：一根从屏幕顶部垂下的绳子与末端小灯泡，通过下拉或点击快捷切换 Windows 暗色/亮色主题，配备常驻系统托盘与实时预览设置窗口。

## 2. 全局约束 (Global Constraints)

- **运行环境**：Windows 10/11 (x64)，`.NET 8` (`net8.0-windows`)，`UseWPF=true`、`UseWindowsForms=true`（仅用于 `NotifyIcon` 与 `Screen`），零第三方 NuGet 运行时依赖。
- **单实例运行**：通过命名 Mutex（`Global\ThemePullBulb_SingleInstance_v1`）防止多开；重复启动时静默退出。
- **透明穿透**：悬浮窗 `WindowStyle="None"`、`AllowsTransparency="True"`、`Background="Transparent"`、`ShowInTaskbar="False"`；绘制画布背景必须为 `null`（透明区域完全穿透鼠标，绝不遮挡屏幕右上角最大化窗口的最小化/最大化/关闭按钮）。
- **无焦点干扰**：悬浮窗使用 `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`，不出现在任务栏与 `Alt+Tab` 列表中，拉绳时不抢占其他前台窗口焦点。
- **便携优先**：默认读取与写入程序同目录 `config.json`（原子写入临时文件再替换）；若程序目录无写权限，自动降级至 `%LocalAppData%\ThemePullBulb\config.json`。外置素材默认扫描程序同目录 `assets\bulb_on.png` 与 `assets\bulb_off.png`，且必须通过内存流加载（`BitmapCacheOption.OnLoad`）不锁文件。

## 3. 功能规格

### 3.1 Windows 主题切换与双向同步
- 注册表路径：`HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`
  - `AppsUseLightTheme`（`DWORD`: `1`=Light, `0`=Dark）
  - `SystemUsesLightTheme`（`DWORD`: `1`=Light, `0`=Dark）
- **切换范围 (`ThemeTargetScope`)**：
  - `Both`（默认）：同时写入 `AppsUseLightTheme` 与 `SystemUsesLightTheme`；读取当前主题状态时以 `AppsUseLightTheme` 为主（若不存在则回退 `SystemUsesLightTheme`，默认 `Light`）。
  - `AppsOnly`：仅切换 `AppsUseLightTheme`，保持 `SystemUsesLightTheme` 不变。
  - `SystemOnly`：仅切换 `SystemUsesLightTheme`，保持 `AppsUseLightTheme` 不变。
- **系统广播**：写入后使用 `SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, 0, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 1000, ...)` 通知系统与已打开应用实时生效。
- **外部监听**：悬浮窗监听 `WM_SETTINGCHANGE`（参数为 `ImmersiveColorSet`），当外部更改系统主题时自动重读注册表并同步灯泡视觉状态与托盘图标。
- **亮灭语义**：
  - 默认（`InvertBulbSemantics = false`）：`Light` -> 灯泡亮起（`isLit = true`）；`Dark` -> 灯泡熄灭（`isLit = false`）。
  - 反转（`InvertBulbSemantics = true`）：`Dark` -> 灯泡亮起；`Light` -> 灯泡熄灭。

### 3.2 物理拉绳与交互手势
- **左键轻点（位移 < 6px）**：触发 **自动拉扯（Auto Pull）** 动画——绳子平滑下拉超过触发阈值，瞬间触发主题切换与咔嗒音效，随后弹性回弹并轻微摆动。
- **左键拖拽拉绳**：
  - 绳子呈平滑二次贝塞尔曲线，灯泡随拉动方向自然偏移并微倾旋转；
  - 当向下拉伸量 `pullDistance >= PullTriggerThreshold`（默认 `36px`）的**瞬间**，立即触发一次主题切换 + 轻柔机械咔嗒音效（单次拖拽仅触发一次，拉着不动或继续拉不重复触发）；
  - 最大弹性拉伸有柔和阻尼上限（默认额外 `72px`），松手后通过阻尼弹簧模型回弹并带自然衰减的钟摆晃动，静止后停止高帧率重绘以节省 CPU（空闲 CPU ~0%）。
- **自由拖动位置 & 自动吸附顶端**：
  - 当 `LockPosition == false` 时，支持 `Alt + 左键拖动` 或 `右键拖动`（移动 > `4px` 进入移动态）自由拖动组件到屏幕任意位置（含跨多显示器）；
  - 松手后平滑动画吸附到当前光标/组件所在显示器的屏幕顶部边缘（`Top = monitorBounds.Top`），水平坐标夹紧在安全边距内防止丢失；
  - 若 `LockPosition == true`，禁用位置拖动；
  - 原地短按右键（位移 ≤ `4px`）弹出与系统托盘一致的快捷菜单。
- **默认位置与多屏兜底**：
  - 首次启动或“复位到默认位置”时，停靠在主屏右上角偏左处：`AnchorX = PrimaryScreenRightDip - 160`（避开最大化窗口 X 按钮），`Top = PrimaryScreenTopDip`。
  - 启动时若保存的 `AnchorX/AnchorY` 不在任何当前活动显示器范围内（例如拔掉了副屏），自动复位到主屏默认位置。

### 3.3 视觉外观与外置素材热替换
- **默认内置外观（微拟物矢量玻璃灯泡）**：
  - 顶部极简小底座 + 柔和曲线绳子（粗细、长度、颜色均可调；默认“自动适配”模式在深色/浅色主题下自动选择对比度清晰的优雅绳色，也可自定义颜色）；
  - 灯头金属螺旋灯座 + 梨形玻璃泡体 + 内部精致灯丝；
  - **亮起态**：暖黄灯丝发亮 + 泡体柔和渐变高亮 + 径向暖黄光晕（Bloom/RadialGradient）；
  - **熄灭态**：半透明磨砂冷灰玻璃泡体 + 暗态细灯丝，清晰可见但毫不刺眼。
- **外置素材热替换**：
  - 支持 `UseCustomAssets` 开关 + 指定 `CustomBulbOnPath`、`CustomBulbOffPath`；
  - 若启用自定义素材且路径为空，自动尝试程序同目录 `assets\bulb_on.png` 与 `assets\bulb_off.png`；
  - 任一图片缺失或损坏时，该状态安全回退内置矢量灯泡；
  - 自定义 PNG 按 `BulbSize` 等比例缩放居中挂接在绳子末端，随物理摆动一同微倾旋转。

### 3.4 开关音效
- 纯代码在内存中合成一段短促清脆柔和的双脉冲机械拉绳“咔嗒”声（WAV PCM 16-bit, 44.1kHz, ~45ms，零外部音频文件依赖），通过 `SoundPlayer` 异步播放。
- 默认开启（`EnableSound = true`），设置中可一键关闭。

### 3.5 窗口层级与全屏暂隐
- **置顶开启 (`AlwaysOnTop = true`)**：窗口保持 `Topmost = true`；若同时开启 `HideOnFullscreen = true`（默认开启），每 500ms 检测一次当前组件所在显示器是否存在全屏窗口（结合 `SHQueryUserNotificationState` 与前台窗口矩形比对，排除 `Progman`、`WorkerW`、`Shell_TrayWnd` 及本进程窗口），进入全屏时隐藏悬浮窗，退出全屏立即恢复。
- **置顶关闭 (`AlwaysOnTop = false`)**：窗口置于桌面底端（`HWND_BOTTOM`），通过 `WM_WINDOWPOSCHANGING` 维持贴底且拦截 `Win + D` 引起的最小化/隐藏，使其稳定留在桌面壁纸之上。

### 3.6 常驻系统托盘与实时预览设置窗
- **系统托盘图标**：根据当前灯泡亮灭态动态绘制 32x32 清晰小灯泡图标，悬停显示当前主题与操作提示；左键单击可快速切换主题，双击打开设置窗口，右键弹出菜单。
- **右键菜单项**（托盘与原地右键灯泡共享）：
  1. 立即切换主题（显示当前状态，如“切换到暗色模式 / 切换到亮色模式”）
  2. 置顶显示（勾选）
  3. 锁定位置（勾选）
  4. 开机自启动（勾选）
  5. 复位到右上角默认位置
  6. 打开设置…
  7. 退出
- **实时预览设置窗口**（现代 Win11 简洁圆角风格，自适应当前系统明暗配色，所有滑块与开关改动即时反映到桌面灯泡并自动防抖保存）：
  - **外观**：绳子长度（`40`–`300 px`，默认 `110`）、绳子粗细（`1.5`–`8.0 px`，默认 `2.5`）、灯泡大小（`24`–`96 px`，默认 `44`）、绳子配色模式（自动适配 / 自定义颜色）、使用外置 PNG 素材开关 + 亮起图/熄灭图文件选择 + 打开 `assets` 文件夹 + 恢复内置默认；
  - **行为**：主题切换范围（系统+应用 / 仅应用 / 仅系统）、反转灯泡亮灭语义、置顶显示、全屏自动暂隐、锁定位置、拉绳“咔嗒”音效、开机自启动（写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`）；
  - **底部操作提示**：提示“`Alt + 左键` 或 `右键拖动` 可自由移动位置并自动吸附顶端”、恢复默认设置按钮。
