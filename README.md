# Lumina Tray

**Twinkle Tray 的 WinUI 3 复刻分支** —— 同一套 DDC/CI 显示器亮度控制思路，用 C# + WinUI 3 重写，重点是把后台常驻开销压到最低。

原版 [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray) 基于 Electron，功能齐全但常驻代价不小。这个分支不追求功能对齐，而是把「托盘常驻的亮度调节」这件事用原生技术栈做到足够轻。

> 本项目为独立重写实现：界面与交互参考 Twinkle Tray，代码不经 Electron/Node 继承。原项目为 MIT 许可，本仓库同样以 MIT 发布并在 `LICENSE` 中保留原始版权声明。

---

## 同机实测：后台占用对比

同一台机器、同一时间段、都不打开面板（待机 20 秒采样）：

| 指标 | Twinkle Tray 1.17.2（Electron） | Lumina Tray（WinUI 3） |
| --- | --- | --- |
| 进程数 | 5 | **1** |
| 合计工作集 | 1315 MB | **112 MB** |
| 私有内存 | — | 75 MB |
| 待机 CPU（20s 累计） | 94 ms（≈0.47% 单核） | **31 ms（≈0.16% 单核）** |
| 冷启动到托盘可用 | 秒级 | **约 110 ms** |
| 首次枚举 + 读取 2 台亮度 | — | 137–156 ms |

测试机：RTX 4060 台式机，双 Dell P2422H（DisplayPort + HDMI），Windows 11，100% 缩放。

> 数字来自实际运行采样，不是估算。原版含 WebView2 渲染进程，本身的架构决定了内存量级；这里不是「优化参数」调出来的差距，而是换了技术栈。

---

## 功能

**已实现**

- 托盘常驻：左键唤出亮度面板，右键菜单（面板 / 重新检测 / 设置 / 退出）
- 每台显示器的 **亮度**（VCP 0x10）、**对比度**（VCP 0x12）、**音量**（VCP 0x62），按显示器能力自动显隐
- **全部显示器**联动滑杆（各自按自身量程钳制）
- 笔记本内置屏走 **WMI** 通道（`WmiMonitorBrightnessMethods`），与 DDC 自动择优
- 全局快捷键（默认 `Ctrl+Alt+↑` / `Ctrl+Alt+↓`），可在设置里录制改键
- 开机自动启动、启动时恢复上次亮度、快捷键步进、主题（跟随系统/浅色/深色）、中英界面
- 单实例：重复启动会唤醒已有实例的面板（`--settings` 则直接打开设置）
- 显示器热插拔 / 分辨率变化自动重新枚举，睡眠唤醒后自动重读
- 命令行诊断工具 `luminatray`（`list` / `set` / `bench`），不启动 UI 也能验证 DDC 通路

**尚未实现（与原版的差距）**

- 定时 / 日出日落自动调节、环境光传感器联动
- HDR 专项处理、色温/伽马曲线
- 输入源切换、电源模式、自定义 VCP 码
- 每显示器自定义名称与规则文件（`monitor-rules.json`）
- 多语言（当前仅中/英）、自动更新、MSIX 商店包

这些不是遗漏，是明确的范围取舍：先把「低占用 + 稳定 DDC 控制」做扎实。

---

## 后台占用是怎么压下来的

不是靠调 GC 或加分页，而是结构上就没有常驻活动：

| 手段 | 说明 |
| --- | --- |
| **零轮询** | 显示器变化由 `WM_DISPLAYCHANGE` 广播驱动，睡眠唤醒由 `WM_POWERBROADCAST` 驱动；没有任何定时器在跑 |
| **单后台线程** | DDC 读写全部串行化到一条 `BelowNormal` 优先级的线程，该线程阻塞在 `Channel` 上等待，空闲时不吃 CPU |
| **写入合并** | 拖动滑块会在几十毫秒内产生几十次值变化，合并器只保留「最新值」，静默 40 ms 后写最后一帧 —— 一次拖拽通常只产生 1~3 次真实 I²C 往返 |
| **能力缓存** | 每台显示器的能力探测结果按硬件 ID 持久化，第二次启动不再逐台探测（探测是慢的 DDC 往返） |
| **句柄即时释放** | 面板关闭就把 DDC 物理句柄还给系统，待机时不持有任何显示器硬件资源 |
| **懒创建 + 原生托盘** | 窗口按需创建；托盘图标直接用 `Shell_NotifyIcon`，不引入第三方托盘库，也不额外起 XAML 宿主 |
| **WMI 一次性短路** | 探测一次不存在就永久跳过，不反复查询 |
| **UI 线程不碰 DDC** | 所有可能阻塞几十到几百毫秒的调用都在后台线程，UI 永远不卡顿 |

线程模型与实现细节见 [`docs/architecture.md`](docs/architecture.md)。

---

## 仓库结构

```
src/
  LuminaTray.Core/    DDC/CI 与 WMI 亮度、显示器枚举、能力缓存、写入合并队列（不依赖 UI）
  LuminaTray.App/     WinUI 3 外壳：托盘、亮度面板、设置窗口、全局快捷键
  LuminaTray.Cli/     命令行诊断工具 luminatray
tools/
  make-icons.ps1      生成托盘图标（浅色/深色两套）与 app.ico
docs/
  architecture.md     线程模型、DDC 细节、已知限制
scripts/
  publish.ps1         发布单文件夹版本
```

分层的好处：`LuminaTray.Core` 可以在没有 UI 的情况下用 CLI 直接验证真实硬件行为，这也是本次开发时用来确认 DDC 通路的手段。

---

## 构建与运行

需要 **.NET 8 SDK**（Windows）。Windows App SDK 走 NuGet 自包含，无需预装运行时。

```powershell
dotnet build src\LuminaTray.App\LuminaTray.App.csproj -c Release
.\src\LuminaTray.App\bin\Release\net8.0-windows10.0.19041.0\win-x64\LuminaTray.exe
```

发布成可直接拷走的单文件夹版本：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
# 产物在 publish\ 下
```

命令行诊断（不启动 UI，直接读硬件）：

```powershell
dotnet run --project src\LuminaTray.Cli -- list --extended
dotnet run --project src\LuminaTray.Cli -- set DELA1C5 brightness 60
dotnet run --project src\LuminaTray.Cli -- bench
```

> 目标框架固定为 `win-x64`。换 ARM64 需要把 `LuminaTray.App.csproj` 里的 `RuntimeIdentifier` 改成 `win-arm64` 并 `-p:Platform=ARM64`。

---

## 配置与日志位置

| 内容 | 路径 |
| --- | --- |
| 设置（含上次亮度、快捷键、主题） | `%APPDATA%\LuminaTray\settings.json` |
| 显示器能力缓存 | `%LOCALAPPDATA%\LuminaTray\capabilities.json` |
| 运行日志（含启动耗时、DDC 失败原因） | `%LOCALAPPDATA%\LuminaTray\lumina.log` |

排查「面板里某台显示器显示 DDC 不可用」时，先看日志里该显示器的错误行，再用 CLI `list --extended` 复现。

---

## 已知限制

- **DDC/CI 依赖显示器自身支持**：部分显示器关闭 DDC/CI、或经 KVM / 扩展坞转接后会不可用，此时面板会明确标注而不是静默失效。
- **内置屏 WMI 通道未在笔记本上实测**：代码路径已实现（探测 + 读写），台式机上 WMI 类不存在会自动跳过；笔记本用户建议先用 CLI `list` 确认。
- **音量 VCP 0x62 的语义因厂商而异**：有的显示器是 0–100，有的是 0–255，界面按显示器返回的量程显示百分比。
- **开机恢复亮度会真的写一次 DDC**：如果显示器启动较慢，首次写入可能落在显示器就绪之前，表现为该次未生效，下次唤醒会重试。

---

## 致谢

- [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray)（Xander Frangos，MIT）：产品形态、交互与 DDC 行为的重要参考。
- DDC/CI 互操作基于 Windows 自带的 `dxva2.dll`（`GetPhysicalMonitorsFromHMONITOR` / `GetMonitorBrightness` / `SetVCPFeature`）。

## 许可证

MIT，见 [LICENSE](LICENSE)。
