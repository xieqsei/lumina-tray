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

加入定时调整、闲置检测、快捷键列表等新功能后再次实测（Release 版、30 秒待机采样）：工作集 **112 MB**、CPU 累计 62 ms（**≈0.21%**）、单进程 23 线程 —— 与初版基本持平。

---

## 功能

**已实现**

- 托盘常驻：左键唤出亮度面板，右键菜单（面板 / 重新检测 / 关闭显示器 / 设置 / 退出）
- 每台显示器的 **亮度**（VCP 0x10）、**对比度**（VCP 0x12）、**音量**（VCP 0x62），按显示器能力自动显隐
- **全部显示器**联动滑杆（各自按自身量程钳制）
- 笔记本内置屏走 **WMI** 通道（`WmiMonitorBrightnessMethods`），与 DDC 自动择优
- **三层回退**：DDC → WMI → 显卡 gamma 软件调光。只写不读（write-only）的显示器不再被判成“不支持”，DDC 与 WMI 都不可用时自动接管
- 显示器热插拔 / 分辨率变化自动重新枚举，睡眠唤醒后自动重读
- 单实例：重复启动会唤醒已有实例的面板（`--settings` 则直接打开设置）
- 命令行诊断工具 `luminatray`（`list` / `set` / `bench`），不启动 UI 也能验证 DDC 通路

**设置窗口**（左侧图标导航栏，默认折叠，可展开为带文字的宽栏；Windows 11 Fluent 风格）

| 分区 | 内容 |
| --- | --- |
| 通用 | 开机启动、启动时恢复亮度、锁屏禁用、语言（跟随系统/中/英）、主题（跟随系统/浅色/深色）、**窗口背景（云母 / 亚克力）**、托盘图标三套、分析（本分支不收集）、疑难解答（DDC/DMI/WMI/扩展探测开关）、自动应用亮度、重置设置 |
| 显示器设置 | 每台显示器卡片（型号、分辨率、编号、通信方式、当前/最大亮度）、亮度更新速度、隐藏显示器、隐藏不活动内置屏、重命名、上下调整顺序、平衡亮度（每台最小/最大值） |
| DDC/CI 功能 | 每台显示器的亮度 / 对比度 / 音量开关、禁用该显示器的 DDC/CI、检查当前值、电源状态信号（待机 4 / 关机 5 / 最适配 6，VCP 0xD6） |
| 定时调整 | 任意数量的时间点（固定时间，或**太阳位置**：黎明 / 日出 / 太阳正午 / 黄金时刻 / 日落开始 / 日落 / 黄昏 / 夜晚，可加分钟偏移）、设置每台显示器亮度、平滑过渡、过渡速度、启动时检测、经纬度（可自动获取）与当日日出日落、闲置检测（闲置时长 + 闲置亮度） |
| 快捷键 | 快捷键列表（七种行为：亮度加/减、设为指定值、循环多个值、开关面板、打开设置、关闭显示器），录制改键、亮度级别步进、分开调整各屏、滚轮调亮度（幅度/反转）、关闭显示器行为（无 / 软件 / 硬件 DDC / 两者） |
| 更新 | 版本号、自动检查更新、更新通道（稳定/测试）、检查更新、源代码仓库 |

**快捷键与系统联动**

- 全局快捷键可录制任意组合键（默认 `Ctrl+Alt+↑` / `Ctrl+Alt+↓`），支持一条快捷键绑定多种行为
- 鼠标悬停托盘图标时滚轮直接调节亮度（可调幅度、可反转）
- 锁屏 / 切换用户会话时暂停显示器访问（避免多用户环境冲突）
- 软件熄屏（广播 `SC_MONITORPOWER`）与硬件熄屏（VCP 0xD6）可选，也可两者都发

**尚未实现（与原版的差距）**

- HDR 专项处理、色温 / 伽马曲线 / LUT
- 环境光传感器联动
- 全屏时 / 媒体播放时跳过闲置检测（设置里已占位并标注「不支持」）
- 自定义 VCP 码、输入源切换
- 每显示器规则文件（`monitor-rules.json`）
- 多语言（当前仅中/英）、自动下载安装更新、MSIX 商店包

这些不是遗漏，是明确的范围取舍：先把「低占用 + 稳定 DDC 控制」做扎实。

---

## 后台占用是怎么压下来的

不是靠调 GC 或加分页，而是结构上就没有常驻活动：

| 手段 | 说明 |
| --- | --- |
| **零轮询** | 显示器变化由 `WM_DISPLAYCHANGE` 广播驱动，睡眠唤醒由 `WM_POWERBROADCAST` 驱动；没有常驻轮询。定时调整只有一个 20 秒的低频定时器（只读一次本地时间，不碰硬件） |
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
  LuminaTray.Core/    DDC/CI 与 WMI 亮度、显示器枚举、能力缓存、写入合并队列、定时调整、太阳位置、闲置检测（不依赖 UI）
  LuminaTray.App/     WinUI 3 外壳：托盘、亮度面板、设置窗口、全局快捷键
  LuminaTray.Cli/     命令行诊断工具 luminatray
tools/
  make-tray-icons.ps1 生成托盘图标（sun / outline / badge 三套 × 浅色/深色）与 app.ico
  dev-run.ps1         一键「停进程 → 构建 → 启动」，可指定设置页与 Release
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

- **DDC/CI 依赖显示器自身支持**：部分显示器关闭 DDC/CI、或经 KVM / 扩展坞转接后会不可用。此时若 DDC 与 WMI 都不通，会自动回退到 gamma 软件调光（面板标「软件调光」）。
- **软件调光是压输出信号，不是改背光**：gamma 回退可调任何显示器，但会损失对比度（黑位抬升）、不省电，HDR 开启时会被系统忽略；需要真实背光调节仍得让显示器支持 DDC/CI。
- **内置屏 WMI 通道未在笔记本上实测**：代码路径已实现（探测 + 读写），台式机上 WMI 类不存在会自动跳过；笔记本用户建议先用 CLI `list` 确认。
- **音量 VCP 0x62 的语义因厂商而异**：有的显示器是 0–100，有的是 0–255，界面按显示器返回的量程显示百分比。
- **开机恢复亮度会真的写一次 DDC**：如果显示器启动较慢，首次写入可能落在显示器就绪之前，表现为该次未生效，下次唤醒会重试。

---

## 致谢

- [Twinkle Tray](https://github.com/xanderfrangos/twinkle-tray)（Xander Frangos，MIT）：产品形态、交互与 DDC 行为的重要参考。
- DDC/CI 互操作基于 Windows 自带的 `dxva2.dll`（`GetPhysicalMonitorsFromHMONITOR` / `GetMonitorBrightness` / `SetVCPFeature`）。

## 许可证

MIT，见 [LICENSE](LICENSE)。
