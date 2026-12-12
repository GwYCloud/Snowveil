# 1.5.0 界面几何参考

核对日期：2026-12-11。采用 Windows 原生列表视图消息和系统自带的 UI Automation；没有下载第三方 GUI 操作软件、没有注入 Explorer 代码或安装驱动。

- Microsoft `LVM_GETITEMRECT`：`LVIR_BOUNDS` 包含图标和名称，`LVIR_LABEL` 返回文字矩形。桌面名称接雪取后一种，不靠 OCR 或读取图标图片。
  https://learn.microsoft.com/en-us/windows/win32/controls/lvm-getitemrect
- Microsoft `LVM_GETITEMTEXT`：名称仅在后台读取并用于内存中的稳定身份。同名项加出现序号，不记录名称。
  https://learn.microsoft.com/en-us/windows/win32/controls/lvm-getitemtext
- Microsoft UI Automation 缓存：一次获取控件类型、物理边界、离屏状态和运行时标识，减少逐属性的跨进程调用。
  https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/caching-in-ui-automation-clients
- Microsoft UI Automation 线程要求：外部提供程序访问使用独立 MTA 后台线程，不在渲染帧里遍历界面树。
  https://learn.microsoft.com/en-us/dotnet/framework/ui-automation/ui-automation-threading-issues

状态栏当前支持 `msctls_statusbar32` 原生控件及 WinForms 包装类名。自绘控件没有统一的文字/边界契约，未将任意文本或整个应用矩形猜作状态栏。
