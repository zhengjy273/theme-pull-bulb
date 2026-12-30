# Theme Pull Bulb

一个轻量、优雅的 Windows 10/11 桌面常驻拉绳灯泡小组件（C# WPF, .NET 8）。从屏幕顶部垂下一根带真实阻尼摆动与弹性拉扯手感的绳子和小灯泡，轻点或下拉即可一键切换 Windows 亮色/暗色主题，零第三方运行时依赖。

## 功能亮点

- **真实物理拉绳手感**：支持左键下拉越过阈值即时切换、左键轻点自动拉扯动画，以及松手后的阻尼回弹与自然钟摆衰减；静止后自动停止高帧率重绘，空闲 CPU 占用近乎为 0%。
- **像素级透明穿透 & 无焦点干扰**：背景完全透明且鼠标穿透，不遮挡右上角窗口按钮；拉绳时不抢占前台应用焦点，也不出现在任务栏与 `Alt+Tab` 列表中。
- **Windows 主题双向同步**：支持切换 `系统 + 应用`、`仅应用` 或 `仅系统`，并监听系统 `ImmersiveColorSet` 广播——外部修改系统主题时，灯泡、托盘图标与设置窗口自动同步。
- **置顶 / 桌面驻留 / 全屏自动暂隐**：置顶模式下检测到全屏游戏、视频或演示窗口时自动隐藏、退出全屏即刻恢复；关闭置顶后稳定停留在桌面驻留层，按 `Win + D` 依然可见。
- **现代 Win11 实时预览设置窗 & 系统托盘**：所有滑块与开关改动实时预览到桌面灯泡，配置 250ms 防抖保存；设置窗口与标题栏自动跟随系统深浅色。
- **外置 PNG 素材热替换**：无需重新编译即可用自定义透明 PNG 替换亮起/熄灭灯泡外观，且通过内存流加载不锁文件。
- **便携优先 & 零外置音效依赖**：纯代码在内存中合成 45ms 双脉冲机械拉绳“咔嗒”声；默认在程序同目录读写 `config.json`（只读目录自动降级至 `%LocalAppData%\ThemePullBulb\config.json`）。

## 操作手势

| 操作 | 效果 |
| --- | --- |
| **左键轻点灯泡 / 绳子** | 触发自动拉扯动画，切换 Windows 主题并播放咔嗒音效 |
| **左键向下拉扯绳子** | 拉伸量超过触发阈值瞬间切换主题，松手后弹性回弹摆动 |
| **`Alt + 左键拖动` 或 `右键拖动`** | 自由移动挂点（支持跨多显示器），松手后平滑吸附至当前屏幕顶边 |
| **原地短按右键** | 弹出快捷菜单（立即切换主题、置顶、锁定、自启动、复位、设置、退出） |
| **系统托盘左键双击** | 打开实时预览设置窗口 |
| **系统托盘右键** | 打开托盘快捷菜单 |

> 开启 **锁定位置** 后，拖动挪位将被禁用，点击与拉绳切换仍可正常使用。

## 自定义 PNG 素材热替换

1. 在设置窗口中点击 **打开 assets 文件夹**（位于程序同目录 `assets/`）。
2. 放入两张透明背景图片：`bulb_on.png`（亮起态）与 `bulb_off.png`（熄灭态），或在设置中手动指定任意 PNG / JPG / WebP 路径。
3. 勾选 **启用外置 PNG 素材**（或覆盖原文件后点击 **重新加载素材**），桌面灯泡立即热更新。
4. 任一图片缺失或损坏时，对应状态会自动安全回退至内置矢量玻璃灯泡。

## 开发、构建与测试

### 环境要求

- Windows 10 / 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### 常用命令

```powershell
# 构建 Debug / Release
dotnet build ThemePullBulb.sln -c Debug
dotnet build ThemePullBulb.sln -c Release

# 运行应用
dotnet run --project src/ThemePullBulb/ThemePullBulb.csproj

# 运行单元测试（xUnit v3）
dotnet run --project tests/ThemePullBulb.Tests/ThemePullBulb.Tests.csproj

# 发布绿色便携运行版（保留同目录 config.json 与 assets/）
dotnet publish src/ThemePullBulb/ThemePullBulb.csproj -c Release -r win-x64 --no-self-contained -o dist/ThemePullBulb
```

## 设计文档导航

- 领域术语表：[GLOSSARY.md](GLOSSARY.md)
- 产品与技术规格说明书：[docs/spec.md](docs/spec.md)
- 架构决策记录（ADR）：
  - [ADR 0001 — 选用 WPF (.NET 8) 实现像素级透明悬浮窗](docs/adr/0001-wpf-net8-for-pixel-transparent-overlay.md)
  - [ADR 0002 — 使用修饰键与右键拖动重定位并自动吸顶](docs/adr/0002-modifier-and-right-drag-for-repositioning.md)
  - [ADR 0003 — 桌面驻留层与全屏自动暂隐机制](docs/adr/0003-desktop-layer-and-fullscreen-suppression.md)
  - [ADR 0004 — 便携式配置与外置素材热替换方案](docs/adr/0004-portable-config-and-external-asset-hotswap.md)

## 开源协议

本项目基于 [LICENSE](LICENSE)（MIT）开源。
