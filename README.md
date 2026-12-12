# Snowveil

给 Windows 桌面加一层雪。雪落在每个窗口露出来的上沿、桌面图标名称、任务栏和状态栏上；拖窗口时积雪跟着走，甩出去会落到别的窗沿继续堆。

独立小程序：不注入 Explorer、不装驱动、不改系统文件。常驻托盘，没有主窗口。

*A snow overlay for Windows 10/11: snow piles up on window edges, follows windows when you drag them, and falls off when you shake them.*

[![build](https://github.com/GwYCloud/Snowveil/actions/workflows/build.yml/badge.svg)](https://github.com/GwYCloud/Snowveil/actions/workflows/build.yml)

![设置窗口](docs/images/settings.png)

## 特性

**接雪面**

- 每个窗口露出来的那段上沿。被更高窗口压住的部分不接雪，雪也不会画进窗口里面
- 窗口两侧：横移的侧边会扫开沿途其他窗沿的积雪
- 桌面图标名称，取文字矩形上沿，飘雪可以穿过名称继续下落，同时留下小份积雪
- 任务栏与通知区域、标准状态栏（`msctls_statusbar32`）
- 鼠标穿透的窗口（桌面歌词那类）不接雪，按住 Shift 取消穿透后才开始堆

**拖动与物理**

- 慢拖带着积雪走，上抬顶雪，下移时交接给先碰到的下方窗沿
- 快拖先剪切、再按局部黏附强度分批脱落，保留原动量抛出抛物线，能被另一个窗口接住
- 窗口关闭或最小化时，雪在 0–1.8 秒内错峰松开落下
- 积雪到参考高度后以两侧坡肩滑落为主，不会兜成矩形

**鼠标**

- 划过带风，越快快风越大，停手后风逐渐消失；只吹露出的雪，隔着窗口不生效
- 点击爆散附近的空中雪花和积雪，短推力脉冲叠在原有速度上
- 按住右键在雪堆上滚可以搓雪球
- 默认关闭，不拦截任何鼠标操作

**外观与预设**

- 16 种原创手绘雪花与冰晶（10 种白雪花 + 6 种浅冰蓝叶片与冰晶），可调混合比例，图案预先缓存，不在每帧生成图片
- 省电 / 均衡 / 丰雪 / 暴雪四档预设，也可自定义密度、大小、速度、融化时间、雪堆高度、风力、风向（0–360°，0° 向右）
- 全屏游戏和视频播放时自动隐藏

## 下载与安装

不想自己编译：[Releases](https://github.com/GwYCloud/Snowveil/releases) 里有现成的安装包 `Snowveil-Setup-*.exe`，自包含单文件，不需要另外装 .NET 运行时。

安装包默认装到当前用户目录 `%LOCALAPPDATA%\Programs\Snowveil`，不需要管理员权限，安装时可以改路径；升级时沿用上一次的安装位置。

安装包没有代码签名，Windows SmartScreen 可能提示「未知发布者」，选「更多信息 → 仍要运行」。

## 系统要求

- Windows 10 / 11，x64
- 跑发布版单文件 exe：不需要另外装运行时（自包含发布）
- 自己编译：.NET 9 SDK

## 编译与运行

```powershell
dotnet build ZenSnow.csproj -c Release

dotnet publish ZenSnow.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o publish

.\publish\Snowveil.exe
```

启动后没有主窗口，只在任务栏托盘出现一个雪花图标。`.\publish\Snowveil.exe --settings` 直接打开设置面板。

要出安装包：装好 Inno Setup 6，然后运行 `.\Build-Installer.ps1`，脚本会发布并调用 `Snowveil.iss` 生成 `Snowveil-Setup-*.exe`。

## 快捷键与托盘

| 操作 | 效果 |
|---|---|
| 双击托盘图标 | 显示 / 隐藏雪花 |
| 右键托盘图标 | 打开设置菜单 |
| `Ctrl+Alt+F9` | 显示 / 隐藏（托盘被挡住时用） |
| `Ctrl+Alt+F10` | 退出 |

托盘菜单可以改雪花数量、下落速度、大小、形态、积雪厚度、融化时间、风力风向、帧率，以及各接雪面和鼠标效果的开关。改动立即生效。

## 配置文件

默认写在程序目录下的 `data\settings.json`，字段和设置面板一一对应。

- 程序目录写不进去时（例如装进 Program Files 又没给写权限），自动退到 `%LOCALAPPDATA%\Snowveil\settings.json`，不会悄悄丢设置
- 读取时按顺序找：程序目录 → `%LOCALAPPDATA%\Snowveil` → 两个旧位置 `%APPDATA%\Snowveil`、`%APPDATA%\ZenSnow`
- 两处都写不进去时，托盘会弹一次提示，设置面板底部的状态行也会写明失败原因，不会假装保存成功

「风吹向」和「风力」改完约 150ms 自动保存并应用；其他项目要点「应用并保存」才写入。

## 代码结构

| 文件 | 作用 |
|---|---|
| `ZenSnow.csproj` | 项目文件（net9.0-windows，WinForms + WPF 引用，Vortice 用于 GPU 路径） |
| `Program.cs` | 入口、单实例、命令行开关、异常日志 |
| `SnowSettings.cs` | 设置模型与 JSON 持久化 |
| `Native.cs` | 全部 Win32 声明 |
| `OverlayWindow.cs` | 分层窗口、渲染循环、全屏检测、显示重建 |
| `OverlayWindow.*.cs` | 性能预算、平滑精灵、优化自检 |
| `SnowField.cs` | 粒子系统、落点采集、每帧物理 |
| `SnowField.*.cs` | 窗口碰撞与拖动、鼠标风、雪球、雪崩滑落、桌面图标与系统界面接雪 |
| `ShellSurfaceScanner.cs` | 任务栏、图标名称、状态栏的几何采集（UI Automation + 原生消息） |
| `GpuRenderer.cs` | DirectComposition / Direct2D 渲染路径（保留，当前未启用） |
| `TrayApp.cs` | 托盘菜单、开机自启、托盘图标 |
| `SettingsWindow.cs` | 设置面板 |
| `SettingsWinter*`、`WinterMenuRenderer.cs` | 设置面板的插画、滚动与配色 |
| `SnowflakeArtwork.cs` | 16 种手绘雪花与冰晶的绘制、图鉴与导出 |
| `*Checks.cs` | 各模块的确定性回归检查（`--self-test` 跑的就是这些） |
| `Assets/` | 图标、手绘雪花 SVG 原稿与 PNG |

## 自检命令

编译后的 exe 带一组不需要人工看着的诊断开关，结果写 `debug.log`，失败退出码为 1：

| 命令 | 内容 |
|---|---|
| `--self-test` | 全部回归检查 |
| `--motion-check` | 20 秒真实窗口移动与爆散，记录平均帧率、P95 帧间隔、物理与绘制耗时 |
| `--physics-window-check` | 两个临时窗口，四组实窗物理检查 |
| `--input-check` | 独立进程坐标命中、模拟唤醒、10 次显示重建的 GDI 资源检查 |
| `--simulation-check` | 700 片雪、216000 帧的加速物理模拟 |
| `--smoke-test` | 20 秒移动 / 隐藏测试，结束自动退出，记录帧率、CPU、内存和鼠标穿透结果 |
| `--gpu-probe` | 无窗口验证 GPU 表面创建与 BeginDraw / EndDraw / Commit |
| `--export-snowflakes <目录>` | 从同一组绘制路径重新导出 16 种雪花 |
| `--preview` | 测试结束保留预览窗口，方便肉眼看 |

调试落点：设环境变量 `ZENSNOW_DIAG=1` 再启动，会往 `debug.log` 写落点表和雪花分布。

## 实现要点

- 铺一层 `WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE` 的分层窗口盖住整个虚拟屏幕，GDI 绘制，鼠标完全穿透；显示后和平时维护时校验窗口样式，异常就立即隐藏雪层
- 每帧实测窗口矩形，并记录前后位置推速度；物理子步不超过 1/120 秒，一帧最多拆 12 步，长帧限幅，掉帧不会让雪瞬移
- 落点是事件驱动的：窗口出现、隐藏、销毁、前台变化触发重采集，平时 400ms 兜底
- 表面几何在独立后台线程采集（UI Automation 缓存、`LVM_GETITEMRECT` / `LVM_GETITEMTEXT`），不在渲染帧里走界面树；图标名称只在内存里做身份匹配，不写日志
- 空气阻力用 `dv/dt = a - k*v` 解析积分，速度连续衰减，不在终端速度处硬截断
- 帧间隔由高精度可等待定时器控制，工作量超出预算才让步，不强行降帧
- 手绘雪花按形状、旋转和亚像素相位预先算成掩码缓存，首次用到时生成一次，之后每帧只做 alpha 混合，不在渲染循环里重画图案
- GPU 路径（DirectComposition + Direct2D）代码在，但当前普通启动不会走：早先的版本在真实使用中拦截了跨进程鼠标输入，所以暂时只用 GDI。相关取舍记在 [DEVLOG.md](DEVLOG.md)

参考文档：[PHYSICS-REFERENCES.md](PHYSICS-REFERENCES.md)、[SHELL-REFERENCES.md](SHELL-REFERENCES.md)。没有引入 Box2D 之类的物理运行时，也没注入任何第三方进程。

## 已知限制

- 多显示器按整个虚拟屏幕铺开，每屏独立底边；负坐标和非矩形布局做了几何模拟，不同 DPI 和热插拔还没在实体多屏上验证
- 全屏判断遍历所有可见的顶层窗口，任意一个铺满它所在的显示器就当作全屏，不只看前台；桌面、任务栏、点击穿透窗口和装饰层不算。各种全屏应用还没逐一验证
- 锁屏和 UAC 安全桌面不处理
- 只认标准状态栏控件，自绘状态栏需要另行适配
- 桌面图标落点默认关：图标就在屏幕最上排，打开后雪几乎停在屏幕顶部
- 程序集名已经是 `Snowveil`，命名空间、配置字段和目录名仍沿用历史内部名 `ZenSnow`，没有改，免得老配置和老快捷方式失效

## 截图

| 设置面板 | 16 种手绘雪花 |
|---|---|
| ![](docs/images/settings.png) | ![](Assets/Snowflakes/snowflakes-review.png) |

## 卸载

先在托盘菜单取消「开机自启」并退出，再用安装目录里的卸载程序，或从 Windows 设置的应用列表卸载。

卸载程序不会递归删除配置：程序目录里的 `data\settings.json` 还在；如果曾经回退到用户目录，还会留下 `%LOCALAPPDATA%\Snowveil\settings.json`。旧版本留下的 `%APPDATA%\ZenSnow`、`%APPDATA%\Snowveil` 里的配置也可以一起删。

## 版本

`ZenSnow.csproj` 里的版本号是 `1.2.1`。`DEVLOG.md` 里 1.3–1.7.8 的改动已经并进代码，但版本号一直没跟着回填，所以托盘和设置窗口显示的还是 `1.2`。

## 开发记录

[DEVLOG.md](DEVLOG.md) 是开发过程中的原始记录，按版本从新到旧排，保留了当时的实现细节和本机部署情况，没有逐条校对。想理解这个项目怎么长起来的可以翻它，入门还是看上面。

## 许可

[MIT](LICENSE)，署名「轨外有云（GwYCloud）」。

图标和 16 种手绘雪花都是本项目自己的手绘素材，SVG 原稿在 `Assets/` 下，可随 MIT 一起使用。
