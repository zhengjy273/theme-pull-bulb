---
status: accepted
---

# 选用 C# WPF (.NET 8) 而非 WebView2 或纯 C++ Win32

小组件默认悬停于屏幕右上角（紧邻最大化窗口的最小化/最大化/关闭按钮），且用户后续计划自行替换素材与微调 UI。我们选用 **C# WPF (.NET 8)** 作为主体框架，而非 C++ + WebView2 或纯 Win32/Direct2D。

## Considered Options

- **原生 C++ (Win32 + Direct2D)**：常驻内存最低（~10 MB）、单文件极小，但设置界面和后续 UI/样式二次调整门槛高。
- **原生壳 + WebView2 (HTML/CSS/JS)**：前端动效与样式调整最直观，但 WebView2 透明子窗口在 Win32 上不具备原生像素级鼠标穿透能力，会遮挡屏幕右上角背后窗口的控制按钮，且常驻内存较高（~60–80 MB）。
- **C# WPF (.NET 8)**：原生 `AllowsTransparency` + 空背景画布提供真正的像素级点击穿透，内存居中（~25–40 MB），XAML 声明式 UI 便于后续微调，同时能无缝调用 Win32 注册表、广播消息与系统托盘。

## Consequences

- 需要在开发机安装 `.NET 8 SDK`（运行机已有 `.NET 8 Desktop Runtime` 即可直接运行框架依赖版，或按需发布自包含版）。
- 启用 `UseWindowsForms=true` 仅用于复现系统托盘（`NotifyIcon`）与多显示器工作区查询（`Screen`），避免引入额外第三方 NuGet 包。
