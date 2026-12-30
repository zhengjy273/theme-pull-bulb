---
status: accepted
---

# 采用便携同目录配置与外置 PNG 素材热替换

用户计划在程序交付后再挑选灯泡图片素材并持续调整外观。我们将 `config.json` 与 `assets/` 目录默认放在可执行文件同目录，采用内存流方式（`BitmapCacheOption.OnLoad`）加载外置亮/灭 PNG 图片，使其既能无重新编译热替换，又不会锁定磁盘文件。

## Considered Options

- **写入 `%AppData%` + 编译内嵌资源**：符合传统安装型软件规范，但用户换素材或迁移设置不够直观，每次换图需改代码重编。
- **便携同目录 `config.json` + `assets/` 热加载（缺失自动回退内置矢量灯泡）**：开箱即用、拷贝即走、替换素材后无需重编译即可实时缩放生效。

## Consequences

- 若程序目录不可写（极少数受保护路径场景），配置保存需安全降级回退到 `%LocalAppData%\ThemePullBulb\config.json` 避免崩溃。
- 外置 PNG 文件缺失、损坏或非图片格式时必须静默安全回退至内置矢量灯泡，绝不阻塞启动或弹窗报错。
